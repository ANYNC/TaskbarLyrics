using System.Diagnostics;
using System.Linq;
using System.Text;
using TaskbarLyrics.Core.Abstractions;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace TaskbarLyrics.App;

internal static class CoverIdentity
{
    public static string FromTrack(TrackInfo? track)
    {
        return track is null
            ? string.Empty
            : FromMetadata(track.SourceApp, track.SongId, track.Title, track.Artist, track.Album);
    }

    public static string FromMetadata(
        string? sourceApp,
        string? songId,
        string? title,
        string? artist,
        string? album)
    {
        var normalizedSource = Normalize(sourceApp);
        var normalizedSongId = Normalize(songId);
        return !string.IsNullOrEmpty(normalizedSongId)
            ? Compose("song", normalizedSource, normalizedSongId)
            : Compose(
                "metadata",
                normalizedSource,
                Normalize(title),
                Normalize(artist),
                Normalize(album));
    }

    private static string Compose(string scope, params string[] parts)
    {
        var builder = new StringBuilder(scope);
        foreach (var part in parts)
        {
            builder.Append('|').Append(part.Length).Append(':').Append(part);
        }

        return builder.ToString();
    }

    private static string Normalize(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}

internal sealed class CoverVisualTransitionState
{
    internal static readonly TimeSpan DefaultRetention = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// Players can report a new track several hundred milliseconds before publishing its artwork.
    /// </summary>
    internal static readonly TimeSpan DefaultFallbackSettleDelay = TimeSpan.FromMilliseconds(800);

    private readonly TimeSpan _retention;
    private readonly TimeSpan _fallbackSettleDelay;
    private readonly Func<DateTimeOffset> _utcNow;
    private DateTimeOffset _transitionDeadlineUtc;
    private DateTimeOffset _fallbackSettleDeadlineUtc;

    internal CoverVisualTransitionState()
        : this(DefaultRetention, DefaultFallbackSettleDelay, () => DateTimeOffset.UtcNow)
    {
    }

    internal CoverVisualTransitionState(TimeSpan retention, Func<DateTimeOffset> utcNow)
        : this(retention, DefaultFallbackSettleDelay, utcNow)
    {
    }

    internal CoverVisualTransitionState(
        TimeSpan retention,
        TimeSpan fallbackSettleDelay,
        Func<DateTimeOffset> utcNow)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(retention, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(fallbackSettleDelay, TimeSpan.Zero);

        _retention = retention;
        _fallbackSettleDelay = fallbackSettleDelay;
        _utcNow = utcNow ?? throw new ArgumentNullException(nameof(utcNow));
    }

    internal string RequestedIdentity { get; private set; } = string.Empty;

    internal string VisualIdentity { get; private set; } = string.Empty;
    internal string ArtworkHash { get; private set; } = string.Empty;
    private byte[]? _artworkBytes;

    internal bool AcceptArtwork(string identity, byte[] bytes)
    {
        var hash = ReferenceEquals(bytes, _artworkBytes) ? ArtworkHash : CoverContentHash.Compute(bytes);
        var changed = !IsVisualFor(identity) || hash != ArtworkHash;
        VisualIdentity = identity;
        ArtworkHash = hash;
        _artworkBytes = bytes;
        return changed;
    }

    internal bool Begin(string? identity)
    {
        var normalizedIdentity = (identity ?? string.Empty).Trim();
        if (string.Equals(RequestedIdentity, normalizedIdentity, StringComparison.Ordinal))
        {
            return false;
        }

        RequestedIdentity = normalizedIdentity;
        var now = _utcNow();
        _transitionDeadlineUtc = string.IsNullOrEmpty(normalizedIdentity)
            ? now
            : now + _retention;
        _fallbackSettleDeadlineUtc = string.IsNullOrEmpty(normalizedIdentity)
            ? now
            : now + _fallbackSettleDelay;
        return true;
    }

    internal bool IsVisualFor(string? identity)
    {
        return string.Equals(VisualIdentity, identity ?? string.Empty, StringComparison.Ordinal);
    }

    internal bool ShouldRetainPreviousVisual()
    {
        return !string.IsNullOrEmpty(RequestedIdentity) &&
               !IsVisualFor(RequestedIdentity) &&
               _utcNow() < _transitionDeadlineUtc;
    }

    /// <summary>
    /// True right after a track change while its artwork may still be arriving. The caller holds the
    /// previous visual instead of switching to the fallback icon, so a late cover cannot flash the
    /// fallback in and immediately replace it.
    /// </summary>
    internal bool ShouldDebounceFallback()
    {
        return VisualIdentity.Length > 0 &&
               !string.IsNullOrEmpty(RequestedIdentity) &&
               !IsVisualFor(RequestedIdentity) &&
               _utcNow() < _fallbackSettleDeadlineUtc;
    }

    internal void MarkVisual(string? identity)
    {
        VisualIdentity = (identity ?? string.Empty).Trim();
        ArtworkHash = string.Empty;
        _artworkBytes = null;
    }
}

public sealed partial class SmtcMusicSessionProvider : IMusicSessionProvider, IMediaPlaybackController, IPlayerRecognitionController, IDisposable
{
    private static readonly string[] DefaultEnabledSources = PlayerSourceIdentity.BuiltInOrder.Where(source => source != "Browser").ToArray();
    private static readonly string[] DefaultRecognitionOrder = PlayerSourceIdentity.BuiltInOrder.ToArray();
    private readonly SemaphoreSlim _managerLock = new(1, 1);
    private readonly TimelinePositionStrategyRegistry _timelineStrategyRegistry = TimelinePositionStrategyRegistry.CreateDefault();
    private readonly KugouTimelineReader _kugouTimelineReader = KugouTimelineReader.CreateDefault();
    private readonly KugouPlayerMemoryTimeline _kugouPlayerMemoryTimeline = new();
    private readonly ActiveSessionCache<GlobalSystemMediaTransportControlsSession> _activeSessionCache = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private SmtcTimelineDiagnostics? _lastTimelineDiagnostics;
    private string? _currentLyricSourceApp;
    private int _currentPlayerLyricOffsetMilliseconds;
    private int _currentTrackLyricOffsetMilliseconds;
    private string[] _recognitionOrder = DefaultRecognitionOrder;
    private HashSet<string> _enabledSources = new(DefaultEnabledSources, StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _configuredCustomSources = new(StringComparer.OrdinalIgnoreCase);
    private string _lastQqMetadataDiagnosticsKey = string.Empty;
    private readonly CoverRefreshCache _coverCache = new();
    private int _coverReadSequence;
    private string _lastCoverThumbnailDiagnosticsKey = string.Empty;
    private string _lastMediaPropertiesErrorKey = string.Empty;
    private DateTimeOffset _nextMediaPropertiesErrorLogUtc;
    private string _lastPlaybackStateRefreshErrorKey = string.Empty;
    private DateTimeOffset _nextPlaybackStateRefreshErrorLogUtc;
    private string _lastSessionReadErrorKey = string.Empty;
    private DateTimeOffset _nextSessionReadErrorLogUtc;
    private int _isDisposed;

    public void SetRecognitionOrder(
        IReadOnlyList<string>? order,
        IReadOnlyCollection<string>? enabledSources = null,
        IReadOnlyCollection<string>? customSources = null)
    {
        _enabledSources = enabledSources is null
            ? new HashSet<string>(DefaultEnabledSources, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(enabledSources, StringComparer.OrdinalIgnoreCase);
        _configuredCustomSources = customSources is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(customSources, StringComparer.OrdinalIgnoreCase);
        var normalized = NormalizeRecognitionOrder(order, _enabledSources);
        _recognitionOrder = normalized.ToArray();
        _activeSessionCache.Clear();
        _timelineStrategyRegistry.Reset();
        _kugouTimelineReader.Reset();
        _kugouPlayerMemoryTimeline.Reset();
    }

    public SmtcTimelineDiagnostics? GetLastTimelineDiagnostics()
    {
        return _lastTimelineDiagnostics;
    }

    internal PlaybackSnapshot RefreshPlaybackState(PlaybackSnapshot snapshot)
    {
        var session = _activeSessionCache.Current;
        if (session is null)
        {
            return snapshot;
        }

        try
        {
            var playbackInfo = session.GetPlaybackInfo();
            var isPlaying = playbackInfo?.PlaybackStatus ==
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            return ApplyLatestPlaybackState(snapshot, isPlaying);
        }
        catch (Exception exception)
        {
            var nowUtc = DateTimeOffset.UtcNow;
            var errorKey = $"{exception.GetType().FullName}|{exception.HResult:X8}";
            if (!string.Equals(
                    errorKey,
                    _lastPlaybackStateRefreshErrorKey,
                    StringComparison.Ordinal) ||
                nowUtc >= _nextPlaybackStateRefreshErrorLogUtc)
            {
                _lastPlaybackStateRefreshErrorKey = errorKey;
                _nextPlaybackStateRefreshErrorLogUtc = nowUtc.AddSeconds(30);
                Log.Diagnostic(
                    "SMTC",
                    $"PlaybackStateRefreshFailed Exception='{exception.GetType().Name}' " +
                    $"HResult=0x{exception.HResult:X8}");
            }

            return snapshot;
        }
    }

    internal static PlaybackSnapshot ApplyLatestPlaybackState(
        PlaybackSnapshot snapshot,
        bool isPlaying)
    {
        return snapshot.IsPlaying == isPlaying
            ? snapshot
            : snapshot with { IsPlaying = isPlaying };
    }

    public void SetCurrentLyricSource(string? sourceApp)
    {
        _currentLyricSourceApp = sourceApp;
    }

    public string GetCurrentLyricSource()
    {
        return _currentLyricSourceApp ?? string.Empty;
    }

    public void SetCurrentLyricOffsets(int playerOffsetMilliseconds, int trackOffsetMilliseconds)
    {
        Volatile.Write(ref _currentPlayerLyricOffsetMilliseconds, playerOffsetMilliseconds);
        Volatile.Write(ref _currentTrackLyricOffsetMilliseconds, trackOffsetMilliseconds);
    }

    public LyricOffsetDiagnostics GetCurrentLyricOffsets()
    {
        var playerOffset = Volatile.Read(ref _currentPlayerLyricOffsetMilliseconds);
        var trackOffset = Volatile.Read(ref _currentTrackLyricOffsetMilliseconds);
        return new LyricOffsetDiagnostics(playerOffset, trackOffset, playerOffset + trackOffset);
    }

    public async Task TryControlAsync(MediaHotkeyAction action, CancellationToken cancellationToken)
    {
        try
        {
            var manager = await GetManagerAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var session = manager is null ? null : SelectSessionForControl(manager);
            if (session is null)
            {
                return;
            }

            switch (action)
            {
                case MediaHotkeyAction.TogglePlayPause:
                    var playback = session.GetPlaybackInfo();
                    cancellationToken.ThrowIfCancellationRequested();
                    if (playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    {
                        await session.TryPauseAsync();
                    }
                    else
                    {
                        await session.TryPlayAsync();
                    }
                    break;
                case MediaHotkeyAction.PreviousTrack:
                    cancellationToken.ThrowIfCancellationRequested();
                    await session.TrySkipPreviousAsync();
                    break;
                case MediaHotkeyAction.NextTrack:
                    cancellationToken.ThrowIfCancellationRequested();
                    await session.TrySkipNextAsync();
                    break;
                case MediaHotkeyAction.SeekBackward:
                    await TrySeekAsync(session, TimeSpan.FromSeconds(-5), cancellationToken);
                    break;
                case MediaHotkeyAction.SeekForward:
                    await TrySeekAsync(session, TimeSpan.FromSeconds(5), cancellationToken);
                    break;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            Log.Warn($"SMTC media hotkey command failed: {exception}");
        }
    }

    public Task ExecuteAsync(MediaHotkeyAction action, CancellationToken cancellationToken) =>
        TryControlAsync(action, cancellationToken);

    public async Task SeekToAsync(TimeSpan position, CancellationToken cancellationToken)
    {
        try
        {
            var manager = await GetManagerAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var session = manager is null ? null : SelectSessionForControl(manager);
            if (session?.GetPlaybackInfo()?.Controls?.IsPlaybackPositionEnabled != true)
            {
                return;
            }

            var timeline = session.GetTimelineProperties();
            if (timeline is null || timeline.EndTime <= timeline.StartTime)
            {
                return;
            }

            var target = TimeSpan.FromTicks(Math.Clamp(position.Ticks, timeline.StartTime.Ticks, timeline.EndTime.Ticks));
            cancellationToken.ThrowIfCancellationRequested();
            if (await session.TryChangePlaybackPositionAsync(target.Ticks))
                _timelineStrategyRegistry.NotifySeek(session.SourceAppUserModelId, target, timeline.LastUpdatedTime);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            Log.Warn($"SMTC seek command failed: {exception}");
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
        {
            return;
        }

        _activeSessionCache.Clear();
        _manager = null;
        _kugouTimelineReader.Dispose();
        _kugouPlayerMemoryTimeline.Dispose();
        _coverCache.Dispose();
        _managerLock.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task TrySeekAsync(
        GlobalSystemMediaTransportControlsSession session,
        TimeSpan offset,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var timeline = session.GetTimelineProperties();
        var playback = session.GetPlaybackInfo();
        if (ResolveSource(session.SourceAppUserModelId) == "Kugou" &&
            (timeline is null || playback?.Controls?.IsPlaybackPositionEnabled != true ||
             KugouTimelineSample.NeedsSupplement(timeline.StartTime, timeline.EndTime, timeline.Position, timeline.LastUpdatedTime))) return;
        if (timeline is null) return;
        var current = ComputeExtrapolatedPosition(
            timeline,
            playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
            DateTimeOffset.UtcNow,
            out _);
        var target = current + offset;
        if (target < timeline.StartTime)
        {
            target = timeline.StartTime;
        }
        else if (timeline.EndTime > timeline.StartTime && target > timeline.EndTime)
        {
            target = timeline.EndTime;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (await session.TryChangePlaybackPositionAsync(target.Ticks))
            _timelineStrategyRegistry.NotifySeek(session.SourceAppUserModelId, target, timeline.LastUpdatedTime);
    }

    public Task<PlaybackSnapshot> GetCurrentAsync(CancellationToken cancellationToken = default) =>
        SmtcSessionReadBoundary.ReadAsync(
            ReadCurrentSnapshotAsync,
            () =>
            {
                _activeSessionCache.Clear();
                _manager = null;
                return BuildNoPlaybackSnapshot();
            },
            LogSessionReadUnavailable,
            cancellationToken);

    private void LogSessionReadUnavailable(Exception? exception)
    {
        var nowUtc = DateTimeOffset.UtcNow;
        var errorKey = exception is null ? "missing-timeline" : $"{exception.GetType().Name}|{exception.HResult:X8}";
        if (_lastSessionReadErrorKey == errorKey && nowUtc < _nextSessionReadErrorLogUtc) return;
        _lastSessionReadErrorKey = errorKey;
        _nextSessionReadErrorLogUtc = nowUtc.AddSeconds(30);
        Log.Diagnostic("SMTC", $"SessionReadUnavailable Reason='{errorKey}' Action='no-playback'.");
    }

    private async Task<PlaybackSnapshot?> ReadCurrentSnapshotAsync(CancellationToken cancellationToken)
    {
        var manager = await GetManagerAsync(cancellationToken);
        if (manager is null)
        {
            _activeSessionCache.Clear();
            return BuildNoPlaybackSnapshot();
        }

        var session = SelectSession(manager);
        var previousRevision = _activeSessionCache.Revision;
        _activeSessionCache.Remember(session);
        var sessionRevision = _activeSessionCache.Revision;
        if (previousRevision != sessionRevision)
        {
            _kugouTimelineReader.Reset();
            _kugouPlayerMemoryTimeline.Reset();
        }
        if (session is null)
        {
            return BuildNoPlaybackSnapshot();
        }

        var sourceAppUserModelId = session.SourceAppUserModelId ?? string.Empty;
        var rawSource = ResolveSource(sourceAppUserModelId);
        var sourceApp = rawSource;
        var isKugou = sourceApp.Equals("Kugou", StringComparison.OrdinalIgnoreCase);
        var playbackInfo = session.GetPlaybackInfo();
        var timeline = SmtcSessionReadBoundary.ReadTimeline(session.GetTimelineProperties, canSupplement: isKugou);
        if (timeline is null && !isKugou) return null;
        var nowUtc = DateTimeOffset.UtcNow;

        var isPlaying = playbackInfo?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var position = timeline?.Position ?? TimeSpan.Zero;
        var timelineUpdated = timeline?.LastUpdatedTime ?? DateTimeOffset.MinValue;
        var duration = timeline?.EndTime ?? TimeSpan.Zero;
        var lastUpdateAge = TimeSpan.Zero;
        var needsKugouTimeline = isKugou && (timeline is null || KugouTimelineSample.NeedsSupplement(
            timeline.StartTime, duration, position, timelineUpdated));
        var extrapolatedPosition = position;
        if (timeline is not null && !needsKugouTimeline)
            extrapolatedPosition = ComputeExtrapolatedPosition(timeline, isPlaying, nowUtc, out lastUpdateAge);
        else if (position < TimeSpan.Zero || position.TotalSeconds > KugouTimelineSample.MaximumDurationSeconds)
            extrapolatedPosition = TimeSpan.Zero;

        string title = string.Empty;
        string artist = string.Empty;
        string album = string.Empty;
        byte[]? coverImageBytes = null;
        bool isCoverLoading = false;
        string? songId = null;

        try
        {
            var media = await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken);
            title = media?.Title?.Trim() ?? string.Empty;
            artist = media?.Artist?.Trim() ?? string.Empty;
            album = media?.AlbumTitle?.Trim() ?? string.Empty;

            if (media?.Genres != null)
            {
                if (sourceApp.Equals("Netease", StringComparison.OrdinalIgnoreCase))
                {
                    songId = ExtractTaggedSongId(media.Genres, "NCM-");
                }
                else if (sourceApp.Equals("QQMusic", StringComparison.OrdinalIgnoreCase))
                {
                    songId = ExtractTaggedSongId(media.Genres, "QQ-");
                }
            }

            (coverImageBytes, isCoverLoading) = GetCoverBytes(
                sourceApp,
                title,
                artist,
                album,
                songId,
                media?.Thumbnail);

            // 从 Genres 流派元数据列表中解析播放器写入的 SongId (例如网易云 NCM-, QQ音乐 QQ-)
            if (media?.Genres != null && sourceApp.Equals("QQMusic", StringComparison.OrdinalIgnoreCase))
            {
                var genresText = string.Join(" | ", media.Genres);
                var diagnosticsKey = $"{title}|{artist}|{album}|{songId}|{genresText}";
                if (!string.Equals(_lastQqMetadataDiagnosticsKey, diagnosticsKey, StringComparison.Ordinal))
                {
                    _lastQqMetadataDiagnosticsKey = diagnosticsKey;
                    Log.Debug($"SMTC QQMusic metadata: Album='{album}', SongId='{songId ?? string.Empty}', Genres='{genresText}'");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Keep fallback chain alive.
            var errorKey = $"{sourceApp}|{ex.GetType().FullName}|{ex.HResult:X8}|{ex.Message}";
            if (!string.Equals(errorKey, _lastMediaPropertiesErrorKey, StringComparison.Ordinal) ||
                nowUtc >= _nextMediaPropertiesErrorLogUtc)
            {
                _lastMediaPropertiesErrorKey = errorKey;
                _nextMediaPropertiesErrorLogUtc = nowUtc.AddSeconds(30);
                Log.Diagnostic(
                    "COVER-SMTC",
                    $"MediaPropertiesFailed Source='{ToLogValue(sourceApp)}' Exception='{ex.GetType().Name}' " +
                    $"HResult=0x{ex.HResult:X8} Message='{ToLogValue(ex.Message)}'");
            }
        }

        KugouTimelineSample? kugouSample = null;
        var kugouFromMemory = false;
        if (isKugou)
        {
            var validDuration = timeline is not null && duration > timeline.StartTime &&
                duration.TotalSeconds <= KugouTimelineSample.MaximumDurationSeconds;
            (kugouSample, kugouFromMemory) = await ReadKugouTimelineAsync(title, artist,
                validDuration ? duration : TimeSpan.Zero, isPlaying, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (sessionRevision != _activeSessionCache.Revision) return new PlaybackSnapshot(false, TimeSpan.Zero, null);
            duration = kugouSample?.Duration ?? (validDuration ? duration : TimeSpan.Zero);
        }
        else
        {
            _kugouTimelineReader.Reset();
            _kugouPlayerMemoryTimeline.Reset();
        }

        title = NormalizeMediaTitle(title);
        artist = NormalizeMediaArtist(artist);

        var trackId = $"{sourceApp}|{title}|{artist}";
        var track = new TrackInfo(trackId, title, artist, album, sourceApp, duration, songId);
        var diagnostics = new SmtcTimelineDiagnostics(
            CapturedAtUtc: nowUtc,
            SourceAppUserModelId: sourceAppUserModelId,
            NormalizedSource: rawSource,
            ResolvedSource: sourceApp,
            IsPlaying: isPlaying,
            RawPosition: position,
            LastUpdatedTimeUtc: timelineUpdated,
            LastUpdateAge: lastUpdateAge,
            ExtrapolatedPosition: extrapolatedPosition,
            SelectedPosition: position,
            StrategyName: string.Empty,
            Title: title,
            Artist: artist,
            IsFallbackSnapshot: false);
        var selection = (kugouFromMemory || needsKugouTimeline) && kugouSample?.Position is { } kugouPosition
            ? (StrategyName: kugouFromMemory ? "KugouPlayerMemoryTimeline" : "KugouLocalFileTimeline", Position: kugouPosition)
            : _timelineStrategyRegistry.Select(diagnostics);
        diagnostics = diagnostics with
        {
            SelectedPosition = selection.Position,
            StrategyName = selection.StrategyName
        };
        PublishDiagnostics(diagnostics);
        return new PlaybackSnapshot(
            IsPlaying: isPlaying,
            Position: selection.Position,
            Track: track,
            CoverImageBytes: coverImageBytes,
            RawPosition: position,
            ExtrapolatedPosition: extrapolatedPosition,
            IsCoverLoading: isCoverLoading,
            SourceAppUserModelId: sourceAppUserModelId,
            CanSeek: playbackInfo?.Controls?.IsPlaybackPositionEnabled == true &&
                (!isKugou || !needsKugouTimeline))
        {
            SessionRevision = sessionRevision,
            NativeTrackId = kugouSample?.MixSongId,
            Order = GetPlaybackOrder(playbackInfo?.AutoRepeatMode, playbackInfo?.IsShuffleActive == true),
            CanChangeOrder = playbackInfo?.Controls?.IsRepeatEnabled == true &&
                (playbackInfo.IsShuffleActive != true || playbackInfo.Controls.IsShuffleEnabled),
            CanChangeShuffle = playbackInfo?.Controls?.IsShuffleEnabled == true
        };
    }

    private async Task<(KugouTimelineSample? Sample, bool FromMemory)> ReadKugouTimelineAsync(string title, string artist,
        TimeSpan nativeDuration, bool isPlaying, CancellationToken cancellationToken)
    {
        var memory = await _kugouPlayerMemoryTimeline.ReadAsync(title, artist, cancellationToken);
        if (memory is { MixSongId: not null }) return (memory, true);

        var file = await _kugouTimelineReader.ReadAsync(title, artist, nativeDuration, isPlaying, cancellationToken);
        return memory is { } live ? (live with { MixSongId = file?.MixSongId }, true) : (file, false);
    }

    private PlaybackSnapshot BuildNoPlaybackSnapshot()
    {
        _kugouTimelineReader.Reset();
        _kugouPlayerMemoryTimeline.Reset();
        _coverCache.Reset();
        PublishFallbackDiagnostics(string.Empty, string.Empty, string.Empty, string.Empty);
        return new PlaybackSnapshot(false, TimeSpan.Zero, null);
    }

    private static TimeSpan ComputeExtrapolatedPosition(
        GlobalSystemMediaTransportControlsSessionTimelineProperties timeline,
        bool isPlaying,
        DateTimeOffset nowUtc,
        out TimeSpan lastUpdateAge)
    {
        lastUpdateAge = nowUtc - timeline.LastUpdatedTime;
        if (lastUpdateAge < TimeSpan.Zero)
        {
            lastUpdateAge = TimeSpan.Zero;
        }

        if (!isPlaying)
        {
            return timeline.Position;
        }

        return timeline.Position + lastUpdateAge;
    }

    private void PublishDiagnostics(SmtcTimelineDiagnostics diagnostics)
    {
        _lastTimelineDiagnostics = diagnostics;
    }

    private void PublishFallbackDiagnostics(
        string sourceAppUserModelId,
        string resolvedSource,
        string title,
        string artist)
    {
        _timelineStrategyRegistry.Reset();
        PublishDiagnostics(new SmtcTimelineDiagnostics(
            CapturedAtUtc: DateTimeOffset.UtcNow,
            SourceAppUserModelId: sourceAppUserModelId,
            NormalizedSource: string.Empty,
            ResolvedSource: resolvedSource,
            IsPlaying: false,
            RawPosition: TimeSpan.Zero,
            LastUpdatedTimeUtc: DateTimeOffset.UtcNow,
            LastUpdateAge: TimeSpan.Zero,
            ExtrapolatedPosition: TimeSpan.Zero,
            SelectedPosition: TimeSpan.Zero,
            StrategyName: "Fallback",
            Title: title,
            Artist: artist,
            IsFallbackSnapshot: true));
    }

    private GlobalSystemMediaTransportControlsSession? SelectSession(
        GlobalSystemMediaTransportControlsSessionManager manager)
    {
        return SelectSession(manager.GetSessions());
    }

    private GlobalSystemMediaTransportControlsSession? SelectSessionForControl(
        GlobalSystemMediaTransportControlsSessionManager manager)
    {
        var sessions = manager.GetSessions();
        var activeSession = _activeSessionCache.FindIn(sessions);
        if (activeSession is not null)
        {
            return activeSession;
        }

        var selectedSession = SelectSession(sessions);
        _activeSessionCache.Remember(selectedSession);
        return selectedSession;
    }

    private GlobalSystemMediaTransportControlsSession? SelectSession(
        IEnumerable<GlobalSystemMediaTransportControlsSession>? sessions)
    {
        sessions = sessions?.Where(session => session is not null).ToArray();
        if (sessions is not null)
        {
            var supportedPlaying = sessions
                .Select(candidate => new
                {
                    Session = candidate,
                    Source = ResolveSource(candidate.SourceAppUserModelId)
                })
                .Where(x =>
                    CanUseSource(x.Session.SourceAppUserModelId) &&
                    IsSupportedSource(x.Source) &&
                    IsSessionPlaying(x.Session))
                .OrderBy(x => GetRecognitionPriority(x.Source))
                .FirstOrDefault();
            if (supportedPlaying is not null)
            {
                return supportedPlaying.Session;
            }

            foreach (var candidate in sessions)
            {
                if (!CanUseGenericSession(candidate.SourceAppUserModelId))
                {
                    continue;
                }

                var playback = candidate.GetPlaybackInfo();
                if (playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    return candidate;
                }
            }

            var supportedAny = sessions
                .Select(candidate => new
                {
                    Session = candidate,
                    Source = ResolveSource(candidate.SourceAppUserModelId)
                })
                .Where(x =>
                    CanUseSource(x.Session.SourceAppUserModelId) &&
                    IsSupportedSource(x.Source))
                .OrderBy(x => GetRecognitionPriority(x.Source))
                .FirstOrDefault();
            if (supportedAny is not null)
            {
                return supportedAny.Session;
            }

            foreach (var candidate in sessions)
            {
                if (CanUseGenericSession(candidate.SourceAppUserModelId))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private async Task<GlobalSystemMediaTransportControlsSessionManager?> GetManagerAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _isDisposed) != 0)
        {
            return null;
        }

        if (_manager is not null)
        {
            return _manager;
        }

        try
        {
            await _managerLock.WaitAsync(cancellationToken);
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _isDisposed) != 0)
        {
            return null;
        }

        try
        {
            if (Volatile.Read(ref _isDisposed) != 0)
            {
                return null;
            }

            if (_manager is not null)
            {
                return _manager;
            }

            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(cancellationToken);
            return _manager;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
        finally
        {
            try
            {
                _managerLock.Release();
            }
            catch (ObjectDisposedException) when (Volatile.Read(ref _isDisposed) != 0)
            {
                // Shutdown can race an in-flight manager request; its result is no longer needed.
            }
        }
    }

    internal static string NormalizeSource(string? sourceAppUserModelId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppUserModelId)) return string.Empty;
        if (PlayerSourceIdentity.NormalizeAdditional(sourceAppUserModelId) is { } additional) return additional;
        if (sourceAppUserModelId.Contains("spotify", StringComparison.OrdinalIgnoreCase))
        {
            return "Spotify";
        }

        if (sourceAppUserModelId.Contains("cloudmusic", StringComparison.OrdinalIgnoreCase) ||
            sourceAppUserModelId.Contains("netease", StringComparison.OrdinalIgnoreCase) ||
            sourceAppUserModelId.Contains("163music", StringComparison.OrdinalIgnoreCase) ||
            sourceAppUserModelId.Contains("music.163", StringComparison.OrdinalIgnoreCase) ||
            sourceAppUserModelId.Contains("wyy", StringComparison.OrdinalIgnoreCase))
        {
            return "Netease";
        }

        if (sourceAppUserModelId.Contains("qqmusic", StringComparison.OrdinalIgnoreCase))
        {
            return "QQMusic";
        }

        if (sourceAppUserModelId.Contains("kugou", StringComparison.OrdinalIgnoreCase))
        {
            return "Kugou";
        }

        if (IsBrowserSource(sourceAppUserModelId)) return "Browser";

        return sourceAppUserModelId;
    }

    private string ResolveSource(string? sourceAppUserModelId) =>
        sourceAppUserModelId is not null && _configuredCustomSources.Contains(sourceAppUserModelId)
            ? sourceAppUserModelId
            : NormalizeSource(sourceAppUserModelId);

    private bool IsSupportedSource(string sourceApp)
    {
        return _enabledSources.Contains(sourceApp);
    }

    internal static bool IsBlockedSystemSource(string sourceAppUserModelId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppUserModelId))
        {
            return false;
        }

        return sourceAppUserModelId.Contains("explorer", StringComparison.OrdinalIgnoreCase) ||
               sourceAppUserModelId.Contains("shellexperiencehost", StringComparison.OrdinalIgnoreCase) ||
               sourceAppUserModelId.Contains("searchhost", StringComparison.OrdinalIgnoreCase) ||
               sourceAppUserModelId.Contains("startmenuexperiencehost", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBrowserSource(string sourceAppUserModelId)
    {
        return sourceAppUserModelId.Contains("msedge", StringComparison.OrdinalIgnoreCase) ||
               sourceAppUserModelId.Contains("microsoftedge", StringComparison.OrdinalIgnoreCase) ||
               sourceAppUserModelId.Contains("chrome", StringComparison.OrdinalIgnoreCase) ||
               sourceAppUserModelId.Contains("firefox", StringComparison.OrdinalIgnoreCase) ||
               sourceAppUserModelId.Contains("opera", StringComparison.OrdinalIgnoreCase) ||
               sourceAppUserModelId.Contains("brave", StringComparison.OrdinalIgnoreCase) ||
               sourceAppUserModelId.Contains("arc", StringComparison.OrdinalIgnoreCase) ||
               sourceAppUserModelId.Contains("vivaldi", StringComparison.OrdinalIgnoreCase) ||
               FirefoxAppUserModelIds.Contains(sourceAppUserModelId);
    }

    internal bool CanUseSource(string? sourceAppUserModelId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppUserModelId)) return false;
        if (IsBlockedSystemSource(sourceAppUserModelId)) return false;
        if (_configuredCustomSources.Contains(sourceAppUserModelId)) return _enabledSources.Contains(sourceAppUserModelId);
        if (PlayerSourceIdentity.NormalizeAdditional(sourceAppUserModelId) is { } additional) return _enabledSources.Contains(additional);
        if (!IsBrowserSource(sourceAppUserModelId)) return true;
        return _enabledSources.Contains("Browser");
    }

    private bool CanUseGenericSession(string sourceAppUserModelId)
    {
        return CanUseSource(sourceAppUserModelId) &&
               !IsDisabledKnownSource(sourceAppUserModelId);
    }

    private bool IsDisabledKnownSource(string sourceAppUserModelId)
    {
        var normalized = ResolveSource(sourceAppUserModelId);
        return (IsKnownSource(normalized) || _configuredCustomSources.Contains(normalized)) &&
               !_enabledSources.Contains(normalized);
    }

    private static bool IsKnownSource(string sourceApp)
    {
        return DefaultRecognitionOrder.Contains(sourceApp, StringComparer.OrdinalIgnoreCase);
    }

    private int GetRecognitionPriority(string source)
    {
        for (var i = 0; i < _recognitionOrder.Length; i++)
        {
            if (string.Equals(_recognitionOrder[i], source, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    private static bool IsSessionPlaying(GlobalSystemMediaTransportControlsSession session)
    {
        var playback = session.GetPlaybackInfo();
        return playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
    }

    private static List<string> NormalizeRecognitionOrder(
        IReadOnlyList<string>? order,
        HashSet<string> enabledSources)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (order is not null)
        {
            foreach (var item in order)
            {
                var normalized = NormalizeRecognitionSource(item);
                if (!string.IsNullOrWhiteSpace(normalized) &&
                    enabledSources.Contains(normalized) &&
                    seen.Add(normalized))
                {
                    result.Add(normalized);
                }
            }
        }

        foreach (var source in DefaultRecognitionOrder)
        {
            if (enabledSources.Contains(source) && seen.Add(source))
            {
                var browser = result.IndexOf("Browser");
                if (browser >= 0 && source != "Browser") result.Insert(browser, source);
                else result.Add(source);
            }
        }

        foreach (var source in enabledSources)
        {
            if (seen.Add(source)) result.Add(source);
        }

        return result;
    }

    private static string NormalizeRecognitionSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return string.Empty;
        }

        if (source.Contains("qqmusic", StringComparison.OrdinalIgnoreCase))
        {
            return "QQMusic";
        }

        if (source.Contains("netease", StringComparison.OrdinalIgnoreCase) ||
            source.Contains("cloudmusic", StringComparison.OrdinalIgnoreCase))
        {
            return "Netease";
        }

        if (source.Contains("spotify", StringComparison.OrdinalIgnoreCase))
        {
            return "Spotify";
        }

        if (source.Contains("kugou", StringComparison.OrdinalIgnoreCase))
        {
            return "Kugou";
        }

        return source.Trim();
    }


    private static async Task<CoverReadResult> ReadCoverBytesAsync(
        IRandomAccessStreamReference? thumbnail,
        CancellationToken cancellationToken)
    {
        if (thumbnail is null)
        {
            return new CoverReadResult(null, string.Empty, "Thumbnail reference is null", null, 0, 0);
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var stream = await thumbnail.OpenReadAsync().AsTask(cancellationToken);
            var contentType = stream.ContentType ?? string.Empty;
            if (stream.Size == 0)
            {
                return new CoverReadResult(null, contentType, "Thumbnail stream is empty", null, 0, stopwatch.ElapsedMilliseconds);
            }

            if (stream.Size > uint.MaxValue)
            {
                return new CoverReadResult(null, contentType, $"Thumbnail stream is too large ({stream.Size} bytes)", null, 0, stopwatch.ElapsedMilliseconds);
            }

            using var input = stream.GetInputStreamAt(0);
            using var dataReader = new DataReader(input);
            var size = (uint)stream.Size;
            var loadedSize = await dataReader.LoadAsync(size).AsTask(cancellationToken);
            if (loadedSize != size)
            {
                return new CoverReadResult(
                    null,
                    contentType,
                    $"Thumbnail stream was only partially loaded ({loadedSize}/{size} bytes)",
                    null,
                    loadedSize,
                    stopwatch.ElapsedMilliseconds);
            }

            var bytes = new byte[size];
            dataReader.ReadBytes(bytes);
            return new CoverReadResult(bytes, contentType, string.Empty, null, loadedSize, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            return new CoverReadResult(null, string.Empty, ex.Message, ex, 0, stopwatch.ElapsedMilliseconds);
        }
    }

    private (byte[]? Bytes, bool IsLoading) GetCoverBytes(
        string sourceApp,
        string title,
        string artist,
        string album,
        string? songId,
        IRandomAccessStreamReference? thumbnail)
    {
        var metadataKey = CoverIdentity.FromMetadata(sourceApp, songId, title, artist, album);
        // A player may briefly reuse its previous SongId while publishing a new title or album.
        var refreshMetadataKey = CoverIdentity.FromMetadata(sourceApp, null, title, artist, album);
        var thumbnailState = thumbnail is null ? "Missing" : "Provided";
        var thumbnailDiagnosticsKey = $"{metadataKey}|{refreshMetadataKey}|{thumbnailState}";
        if (!string.Equals(thumbnailDiagnosticsKey, _lastCoverThumbnailDiagnosticsKey, StringComparison.Ordinal))
        {
            _lastCoverThumbnailDiagnosticsKey = thumbnailDiagnosticsKey;
            Log.Diagnostic("COVER-SMTC", $"Thumbnail{thumbnailState} Track='{ToLogValue(metadataKey)}'");
        }

        return _coverCache.GetCover(metadataKey, refreshMetadataKey, thumbnail is null
            ? null
            : cancellationToken => ReadCoverForCacheAsync(metadataKey, thumbnail, cancellationToken));
    }

    private async Task<byte[]?> ReadCoverForCacheAsync(
        string metadataKey,
        IRandomAccessStreamReference thumbnail,
        CancellationToken cancellationToken)
    {
        var readSequence = Interlocked.Increment(ref _coverReadSequence);
        Log.Diagnostic(
            "COVER-SMTC",
            $"ReadStarted Sequence={readSequence} Track='{ToLogValue(metadataKey)}'");

        var result = await ReadCoverBytesAsync(thumbnail, cancellationToken).ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested)
        {
            Log.Diagnostic("COVER-SMTC", $"ReadDiscarded Sequence={readSequence} Reason='Cancelled or expired' Track='{ToLogValue(metadataKey)}'");
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (result.Bytes is { Length: > 0 } bytes)
        {
            Log.Diagnostic(
                "COVER-SMTC",
                $"ReadSucceeded Sequence={readSequence} Track='{ToLogValue(metadataKey)}' Bytes={bytes.Length} " +
                $"ContentType='{ToLogValue(result.ContentType)}' Signature='{GetByteSignature(bytes)}' " +
                $"ElapsedMs={result.ElapsedMilliseconds}");
            return bytes;
        }

        var exceptionText = result.Exception is null
            ? string.Empty
            : $" Exception='{result.Exception.GetType().Name}' HResult=0x{result.Exception.HResult:X8}";
        Log.Diagnostic(
            "COVER-SMTC",
            $"ReadFailed Sequence={readSequence} Track='{ToLogValue(metadataKey)}' " +
            $"ContentType='{ToLogValue(result.ContentType)}' LoadedBytes={result.LoadedBytes} " +
            $"Reason='{ToLogValue(result.FailureReason)}'{exceptionText} ElapsedMs={result.ElapsedMilliseconds}");
        return null;
    }

    private static string GetByteSignature(byte[] bytes)
    {
        return Convert.ToHexString(bytes.AsSpan(0, Math.Min(bytes.Length, 12)));
    }

    private static string ToLogValue(string? value)
    {
        var normalized = (value ?? string.Empty)
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();
        return normalized.Length <= 240 ? normalized : normalized[..240];
    }

    private sealed record CoverReadResult(
        byte[]? Bytes,
        string ContentType,
        string FailureReason,
        Exception? Exception,
        uint LoadedBytes,
        long ElapsedMilliseconds);

}
