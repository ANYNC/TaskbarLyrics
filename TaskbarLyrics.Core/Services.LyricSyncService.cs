using TaskbarLyrics.Core.Abstractions;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.Core.Services;

public sealed class LyricSyncService : IDisposable
{
    public const string SearchingText = "正在检索歌词...";
    public const string NoLyricsText = "暂未找到歌词";
    private static readonly TimeSpan StartupLineGuardPositionThreshold = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan DefaultMetadataStabilizationDelay = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan[] NetworkRetryDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];

    private readonly ILyricResolutionCoordinator _coordinator;
    private readonly Func<string?, TimeSpan> _getPlayerLeadTime;
    private readonly Func<TrackInfo?, string?, TimeSpan> _getTrackLeadTime;
    private readonly TimeSpan _metadataStabilizationDelay;
    private readonly TimeProvider _timeProvider;
    private TrackInfo? _currentTrack;
    private string? _currentTrackId;
    private LyricDocument? _currentDocument;
    private bool _currentDocumentHasTranslation;
    private string? _currentLyricSourceApp;
    private LyricAcquisitionKind _currentLyricAcquisition = LyricAcquisitionKind.Unknown;
    private TimeSpan? _resolutionElapsed;
    private DateTimeOffset? _currentLyricResolvedAtUtc;
    private LyricMatchPath _matchPath;
    private OfficialLyricFallbackReason _officialFallbackReason;
    private LyricLookupTrigger _lookupTrigger;
    private TimeSpan? _firstMatchDuration;
    private int _lookupCount;
    private int _networkRetryCount;
    private string? _requestId;
    private OfficialTrackIdentity? _officialIdentity;
    private LyricContentDiagnostics? _contentDiagnostics;
    private bool _isUpdating;
    private CancellationTokenSource? _searchCts;
    private Task? _searchTask;
    private bool _isDisposed;
    private bool _durationCorrectionConsumed;
    private int _lastEmittedLineIndex = -1;
    private int? _activeLineIndex;
    private TimeSpan? _activeLineTimestamp;
    private int _totalLines;
    private long _documentLoadedTicks;
    private TimeSpan? _lastSearchDuration;

    public string? CurrentLyricSourceApp => _currentLyricSourceApp;
    public LyricAcquisitionKind CurrentLyricAcquisition => _currentLyricAcquisition;
    public LyricPlaybackDiagnostics GetDiagnostics() => new(
        _currentLyricSourceApp, _currentLyricAcquisition, _matchPath, _officialFallbackReason, _currentTrack?.Duration,
        _firstMatchDuration, _lookupTrigger, _resolutionElapsed, _currentLyricResolvedAtUtc,
        _lookupCount, _networkRetryCount, _requestId, _officialIdentity, _contentDiagnostics)
    {
        ActiveLineIndex = _activeLineIndex,
        TotalLines = _totalLines,
        ActiveLineTimestamp = _activeLineTimestamp
    };

    private void ResetLookupDetails()
    {
        _contentDiagnostics = null;
        _officialIdentity = null;
        _requestId = null;
        _networkRetryCount = 0;
    }

    private void RecordContent(ResolvedLyrics resolved)
    {
        resolved.Diagnostics.TryGetValue("queryVariant", out var variant);
        resolved.Diagnostics.TryGetValue("identityScore", out var score);
        _contentDiagnostics = new(resolved.CandidateId, resolved.Content.Format, resolved.Content.TimingKind,
            _currentDocumentHasTranslation, variant, _matchPath == LyricMatchPath.KeywordSearch ? score : null,
            resolved.Content.TimingProvenance, resolved.Content.IsPureMusic);
    }

    public LyricSyncService(
        ILyricResolutionCoordinator coordinator,
        Func<string?, TimeSpan>? getPlayerLeadTime = null,
        Func<TrackInfo?, string?, TimeSpan>? getTrackLeadTime = null,
        TimeSpan? metadataStabilizationDelay = null,
        TimeProvider? timeProvider = null)
    {
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _getPlayerLeadTime = getPlayerLeadTime ?? (_ => TimeSpan.Zero);
        _getTrackLeadTime = getTrackLeadTime ?? ((_, _) => TimeSpan.Zero);
        _metadataStabilizationDelay = metadataStabilizationDelay ?? DefaultMetadataStabilizationDelay;
        _timeProvider = timeProvider ?? TimeProvider.System;
        if (_metadataStabilizationDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(metadataStabilizationDelay),
                "Metadata stabilization delay cannot be negative.");
        }
    }

    public void Reset()
    {
        CancelPendingSearch();
        _currentTrack = null;
        _currentTrackId = null;
        _currentDocument = null;
        _currentDocumentHasTranslation = false;
        _currentLyricSourceApp = null;
        _currentLyricAcquisition = LyricAcquisitionKind.Unknown;
        _resolutionElapsed = null;
        _currentLyricResolvedAtUtc = null;
        _matchPath = LyricMatchPath.None;
        _officialFallbackReason = OfficialLyricFallbackReason.None;
        ResetLookupDetails();
        _lookupCount = 0;
        _lookupTrigger = LyricLookupTrigger.None;
        _firstMatchDuration = null;
        _lastSearchDuration = null;
        _durationCorrectionConsumed = false;
        _lastEmittedLineIndex = -1;
        _activeLineIndex = null;
        _activeLineTimestamp = null;
        _totalLines = 0;
    }

    public Task<LyricDisplayFrame> GetDisplayFrameAsync(PlaybackSnapshot snapshot)
    {
        if (snapshot.Track == null)
        {
            Reset();
            return Task.FromResult(new LyricDisplayFrame("", "", "", 0, -1));
        }

        var trackId = BuildStableTrackIdentity(snapshot.Track);
        if (trackId != _currentTrackId)
        {
            _currentTrack = snapshot.Track;
            _currentTrackId = trackId;
            _currentDocument = null;
            _currentDocumentHasTranslation = false;
            _currentLyricSourceApp = null;
            _currentLyricAcquisition = LyricAcquisitionKind.Searching;
            _lookupCount = 0;
            _firstMatchDuration = null;
            _lastSearchDuration = null;
            _durationCorrectionConsumed = false;
            _lastEmittedLineIndex = -1;
            _activeLineIndex = null;
            _activeLineTimestamp = null;
            _totalLines = 0;
            StartLyricsUpdate(trackId, LyricLookupTrigger.TrackChanged);
        }
        else
        {
            _currentTrack = snapshot.Track;
            if (ShouldCorrectDuration(snapshot.Track.Duration))
            {
                _durationCorrectionConsumed = true;
                _currentDocument = null;
                _currentDocumentHasTranslation = false;
                _currentLyricSourceApp = null;
                _currentLyricAcquisition = LyricAcquisitionKind.Searching;
                _lastEmittedLineIndex = -1;
                _activeLineIndex = null;
                _activeLineTimestamp = null;
                _totalLines = 0;
                var trigger = _lastSearchDuration == TimeSpan.Zero
                    ? LyricLookupTrigger.DurationReported : LyricLookupTrigger.DurationCorrected;
                StartLyricsUpdate(trackId, trigger);
            }
        }

        if (_currentDocument == null || _currentDocument.Lines.Count == 0)
        {
            return Task.FromResult(new LyricDisplayFrame(
                _isUpdating ? SearchingText : NoLyricsText,
                "",
                _currentTrack?.Title ?? "",
                0, -1));
        }

        // Both offsets shift the playback position; lyric timestamps stay immutable.
        var sourceLead = _getPlayerLeadTime(_currentTrack?.SourceApp);
        var trackLead = _getTrackLeadTime(_currentTrack, _currentLyricSourceApp);
        var position = snapshot.Position + sourceLead + trackLead;

        var lines = _currentDocument.Lines;
        var currentIdx = FindCurrentLineIndex(lines, position);

        // Grace period: for the first 300ms after lyrics load, SMTC position
        // is often stale or over-extrapolated (residual from the previous track).
        // Force lineIndex to 0 to avoid showing the wrong starting line.
        var msSinceLoad = Environment.TickCount64 - _documentLoadedTicks;
        if (msSinceLoad < 300 &&
            _lastEmittedLineIndex < 0 &&
            position <= StartupLineGuardPositionThreshold)
        {
            currentIdx = currentIdx < 0 ? -1 : 0;
        }

        if (currentIdx >= 0)
        {
            _lastEmittedLineIndex = currentIdx;
            _activeLineIndex = currentIdx;
            _activeLineTimestamp = lines[currentIdx].Timestamp;
        }
        else
        {
            _activeLineIndex = null;
            _activeLineTimestamp = null;
        }
        _totalLines = lines.Count;

        var displayIdx = currentIdx < 0 ? 0 : currentIdx;

        if (displayIdx == 0 && currentIdx == -1)
        {
            // If before first line, show the first line as prepared current
            var firstLine = lines[0];
            var firstText = firstLine.Text;
            var nextTxt = lines.Count > 1 ? lines[1].Text : "";

            return Task.FromResult(new LyricDisplayFrame(
                firstText,
                nextTxt,
                _currentTrack?.Title ?? "",
                0,
                0,
                _currentDocument.IsPureMusic,
                CalculateWordScanProgress(firstLine, position, firstLine.Text.Length),
                firstLine.Translation,
                lines.Count > 1 ? lines[1].Translation : null,
                _currentDocumentHasTranslation));
        }

        var currentLine = lines[displayIdx];
        var nextLine = (displayIdx + 1 < lines.Count) ? lines[displayIdx + 1] : null;

        var currentText = currentLine.Text;
        var nextText = nextLine?.Text ?? "";

        // Calculate progress within line for syllable animation
        double progress = 0;
        if (nextLine != null)
        {
            var duration = nextLine.Timestamp - currentLine.Timestamp;
            var elapsed = position - currentLine.Timestamp;
            if (duration > TimeSpan.Zero)
            {
                progress = Math.Clamp(elapsed.TotalMilliseconds / duration.TotalMilliseconds, 0, 1);
            }
        }

        return Task.FromResult(new LyricDisplayFrame(
            currentText,
            nextText,
            _currentTrack?.Title ?? "",
            progress,
            displayIdx,
            _currentDocument.IsPureMusic,
            CalculateWordScanProgress(currentLine, position, currentLine.Text.Length),
            currentLine.Translation,
            nextLine?.Translation,
            _currentDocumentHasTranslation
        ));
    }

    public bool TryApplyResolvedLyrics(TrackInfo track, ResolvedLyrics resolved)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(resolved);
        if (_isDisposed ||
            _currentTrackId is null ||
            !string.Equals(
                _currentTrackId,
                BuildStableTrackIdentity(track),
                StringComparison.Ordinal) ||
            resolved.Content.Lines.Count == 0)
        {
            return false;
        }

        var document = ResolvedLyricsCompatibilityProjector.ToLyricDocument(
            resolved,
            includeInformationLines: false);
        if (document.Lines.Count == 0)
        {
            return false;
        }

        CancelPendingSearch();
        _currentTrack = track;
        _currentDocument = document;
        _currentDocumentHasTranslation = document.Lines.Any(
            line => !string.IsNullOrWhiteSpace(line.Translation));
        _currentLyricSourceApp = resolved.ProviderId.Value;
        _currentLyricAcquisition = resolved.Acquisition;
        _resolutionElapsed = null;
        _currentLyricResolvedAtUtc = _timeProvider.GetUtcNow();
        _matchPath = LyricMatchPath.ManualSelection;
        _officialFallbackReason = OfficialLyricFallbackReason.None;
        _lookupTrigger = LyricLookupTrigger.ManualSelection;
        ResetLookupDetails();
        RecordContent(resolved);
        _documentLoadedTicks = Environment.TickCount64;
        _lastEmittedLineIndex = -1;
        _lastSearchDuration = NormalizeDuration(track.Duration);
        _durationCorrectionConsumed = true;
        return true;
    }

    private void StartLyricsUpdate(string trackId, LyricLookupTrigger trigger)
    {
        CancelPendingSearch();
        _resolutionElapsed = null;
        _currentLyricResolvedAtUtc = null;
        _matchPath = LyricMatchPath.None;
        _officialFallbackReason = OfficialLyricFallbackReason.None;
        ResetLookupDetails();
        _lookupTrigger = trigger;
        _searchCts = new CancellationTokenSource();
        var cts = _searchCts;
        _isUpdating = true;
        _searchTask = UpdateLyricsAsync(trackId, cts);
    }

    private async Task UpdateLyricsAsync(string trackId, CancellationTokenSource cts)
    {
        TrackInfo? searchTrack = null;
        long? startedAt = null;
        try
        {
            await Task.Delay(_metadataStabilizationDelay, cts.Token);
            if (!ReferenceEquals(_searchCts, cts) ||
                _currentTrackId != trackId ||
                _currentTrack is not { } track)
            {
                return;
            }

            searchTrack = track;
            _lastSearchDuration = NormalizeDuration(track.Duration);
            _firstMatchDuration ??= _lastSearchDuration;
            _lookupCount++;
            startedAt = _timeProvider.GetTimestamp();
            var result = await _coordinator.ResolveWithResultAsync(track, cts.Token);
            for (var retry = 0; result.Lyrics is null &&
                result.Status == LyricResolutionStatus.TransientFailure && retry < NetworkRetryDelays.Length; retry++)
            {
                if (cts.IsCancellationRequested || !ReferenceEquals(_searchCts, cts) || _currentTrackId != trackId) return;
                var delay = NetworkRetryDelays[retry];
                Log.Diagnostic("LYRIC_RETRY", $"Track='{trackId}' Attempt='{retry + 1}' DelayMs='{delay.TotalMilliseconds}' Reason='{result.Status}'.");
                await Task.Delay(delay, _timeProvider, cts.Token);
                if (cts.IsCancellationRequested || !ReferenceEquals(_searchCts, cts) || _currentTrackId != trackId) return;
                // Use current metadata, including any duration that stabilized while waiting.
                if (_currentTrack is not { } retryTrack) return;
                _networkRetryCount++;
                track = retryTrack;
                _lastSearchDuration = NormalizeDuration(track.Duration);
                result = await _coordinator.ResolveWithResultAsync(track, cts.Token);
            }
            var resolved = result.Lyrics;
            if (resolved is null)
                Log.Diagnostic("LYRIC_RETRY", $"Track='{trackId}' State='Completed' Outcome='{result.Status}'.");

            if (cts.IsCancellationRequested || !ReferenceEquals(_searchCts, cts)) return;
            _requestId = result.RequestId;
            _officialIdentity = result.OfficialIdentity;
            _matchPath = result.Path;
            _officialFallbackReason = result.OfficialFallbackReason;
            var document = resolved is null
                ? null
                : ResolvedLyricsCompatibilityProjector.ToLyricDocument(
                    resolved,
                    includeInformationLines: false);
            if (resolved is not null &&
                document is { Lines.Count: > 0 } &&
                ReferenceEquals(_searchCts, cts) &&
                _currentTrackId == trackId)
            {
                // A confirmed official match already identifies the recording independently of the timeline duration.
                _durationCorrectionConsumed |= result.Path == LyricMatchPath.OfficialDirect;
                _currentDocument = document;
                _currentDocumentHasTranslation = document.Lines.Any(
                    line => !string.IsNullOrWhiteSpace(line.Translation));
                _currentLyricSourceApp = resolved.ProviderId.Value;
                _currentLyricAcquisition = resolved.Acquisition;
                RecordContent(resolved);
                _documentLoadedTicks = Environment.TickCount64;
                _lastEmittedLineIndex = -1;
            }
            else if (ReferenceEquals(_searchCts, cts) && _currentTrackId == trackId)
            {
                _currentLyricAcquisition = LyricAcquisitionKind.NotFound;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // A newer track replaced this request.
        }
        catch (Exception exception)
        {
            Log.Warn($"Lyrics update failed for '{searchTrack?.Title}' - '{searchTrack?.Artist}': {exception}");
            if (!cts.IsCancellationRequested && ReferenceEquals(_searchCts, cts) && _currentTrackId == trackId)
            {
                _currentLyricAcquisition = LyricAcquisitionKind.NotFound;
            }
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts))
            {
                if (startedAt is { } timestamp)
                {
                    _resolutionElapsed = _timeProvider.GetElapsedTime(timestamp);
                    _currentLyricResolvedAtUtc = _timeProvider.GetUtcNow();
                }
                _searchCts = null;
                _isUpdating = false;
            }

            cts.Dispose();
        }
    }

    private bool ShouldCorrectDuration(TimeSpan latestDuration)
    {
        if (_durationCorrectionConsumed || _lastSearchDuration is not { } searchedDuration)
        {
            return false;
        }

        var normalizedLatestDuration = NormalizeDuration(latestDuration);
        if (normalizedLatestDuration <= TimeSpan.Zero)
        {
            return false;
        }

        return searchedDuration <= TimeSpan.Zero ||
               (normalizedLatestDuration - searchedDuration).Duration() >=
               LyricMatchingPolicy.DurationConflictThreshold;
    }

    private static TimeSpan NormalizeDuration(TimeSpan duration)
    {
        return duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
    }

    public static string BuildStableTrackIdentity(TrackInfo track)
    {
        // Keep the visible-song identity stable while SMTC fills SongId and Duration.
        // A material Duration correction is handled separately and at most once.
        return $"{NormalizeIdentityPart(track.SourceApp)}|{NormalizeIdentityPart(track.Title)}|{NormalizeIdentityPart(track.Artist)}";
    }

    private static string NormalizeIdentityPart(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim().ToUpperInvariant();
    }

    private static double? CalculateWordScanProgress(
        LyricLine line,
        TimeSpan position,
        int displayTextLength)
    {
        if (line.Syllables is not { Count: > 0 } syllables)
        {
            return null;
        }

        var elapsed = position - line.Timestamp;
        double scannedTextLength = 0;
        var textSearchIndex = 0;
        var hasUsableSyllable = false;
        var lastUsableSyllableEnd = TimeSpan.Zero;
        foreach (var syllable in syllables)
        {
            var syllableText = syllable.Text;
            if (string.IsNullOrEmpty(syllableText))
            {
                continue;
            }

            var syllableTextLength = syllableText.Length;

            var syllableTextIndex = line.Text.IndexOf(
                syllableText,
                textSearchIndex,
                StringComparison.Ordinal);
            if (syllableTextIndex < 0)
            {
                syllableTextIndex = Math.Min(textSearchIndex, line.Text.Length);
            }

            syllableTextLength = Math.Min(
                syllableTextLength,
                line.Text.Length - syllableTextIndex);
            if (syllableTextLength <= 0)
            {
                continue;
            }

            hasUsableSyllable = true;
            lastUsableSyllableEnd = syllable.RelativeOffset +
                (syllable.Duration > TimeSpan.Zero ? syllable.Duration : TimeSpan.Zero);

            if (elapsed <= syllable.RelativeOffset)
            {
                break;
            }

            if (syllable.Duration <= TimeSpan.Zero)
            {
                scannedTextLength = syllableTextIndex + syllableTextLength;
                textSearchIndex = syllableTextIndex + syllableTextLength;
                continue;
            }

            var syllableProgress = Math.Clamp(
                (elapsed - syllable.RelativeOffset).TotalMilliseconds /
                syllable.Duration.TotalMilliseconds,
                0,
                1);
            scannedTextLength = syllableTextIndex + (syllableTextLength * syllableProgress);
            if (syllableProgress < 1)
            {
                break;
            }

            textSearchIndex = syllableTextIndex + syllableTextLength;
        }

        if (!hasUsableSyllable)
        {
            return null;
        }

        if (scannedTextLength >= textSearchIndex &&
            textSearchIndex > 0 &&
            elapsed >= lastUsableSyllableEnd)
        {
            return 1;
        }

        return Math.Clamp(scannedTextLength / Math.Max(1, displayTextLength), 0, 1);
    }

    private static int FindCurrentLineIndex(IReadOnlyList<LyricLine> lines, TimeSpan position)
    {
        var currentIdx = -1;
        TimeSpan? currentTimestamp = null;
        for (var i = 0; i < lines.Count; i++)
        {
            var timestamp = lines[i].Timestamp;
            if (timestamp > position)
            {
                break;
            }

            if (currentTimestamp != timestamp)
            {
                currentTimestamp = timestamp;
                currentIdx = i;
            }
        }

        return currentIdx;
    }

    private void CancelPendingSearch()
    {
        var cts = _searchCts;
        _searchCts = null;
        _isUpdating = false;
        cts?.Cancel();
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        CancelPendingSearch();
        _coordinator.Dispose();
    }

}
