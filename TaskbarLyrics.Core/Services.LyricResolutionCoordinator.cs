using System.Diagnostics;
using TaskbarLyrics.Core.Abstractions;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.Core.Services;

public sealed partial class LyricResolutionCoordinator : ILyricResolutionCoordinator
{
    private const string NormalizationVersion = "2";

    private readonly Dictionary<string, ILyricSource> _sources;
    private readonly IReadOnlyList<ILyricPayloadDecoder> _decoders;
    private readonly ILyricPayloadParser[] _parsers;
    private readonly IReadOnlyDictionary<string, SemaphoreSlim> _sourceGates;
    private readonly ILyricMappingResolver _mappingResolver;
    private readonly ILyricPipelineCache _cache;
    private readonly LyricProviderTrustPolicy _trustPolicy;
    private readonly Func<TrackInfo, LyricSourceSelection>? _sourceSelectionResolver;
    private readonly ILyricProvider? _localProvider;
    private readonly IResolvedLyricCache? _resolvedLyricCache;
    private readonly ILyricResolutionTraceSink? _traceSink;
    private readonly bool _completeAllSourcesForTrace;
    private readonly TimeSpan _sourceTimeout;
    private readonly int _minimumAcceptedMatchScore;
    private readonly int _immediateAcceptanceScore;
    private readonly SemaphoreSlim _localGate = new(1, 1);
    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private int _activeOperations;
    private int _activeSourceBatches;
    private int _isDisposed;
    private int _resourcesDisposed;

    public IReadOnlyList<LyricProviderId> ProviderTrustOrder => _trustPolicy.Order;

    public LyricResolutionCoordinator(
        IEnumerable<ILyricSource> sources,
        IEnumerable<ILyricPayloadDecoder> decoders,
        IEnumerable<ILyricPayloadParser> parsers,
        ILyricPipelineCache cache,
        ILyricMappingResolver? mappingResolver = null,
        ILyricProvider? localProvider = null,
        LyricProviderTrustPolicy? trustPolicy = null,
        TimeSpan? sourceTimeout = null,
        ILyricResolutionTraceSink? traceSink = null,
        bool completeAllSourcesForTrace = false,
        IResolvedLyricCache? resolvedLyricCache = null,
        Func<TrackInfo, LyricSourceSelection>? sourceSelectionResolver = null,
        int minimumAcceptedMatchScore = LyricMatchingPolicy.MinimumAcceptedMatchScore,
        int immediateAcceptanceScore = LyricMatchingPolicy.ImmediateAcceptanceScore,
        Func<TrackInfo, CancellationToken, Task<OfficialTrackIdentity?>>? officialSongIdReader = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(decoders);
        ArgumentNullException.ThrowIfNull(parsers);
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));

        var sourceArray = sources.ToArray();
        var duplicate = sourceArray
            .GroupBy(source => source.ProviderId.Value, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"Duplicate lyric source '{duplicate.Key}'.", nameof(sources));
        }

        _sources = sourceArray.ToDictionary(
            source => source.ProviderId.Value,
            StringComparer.OrdinalIgnoreCase);
        _decoders = decoders.ToArray();
        _parsers = parsers.ToArray();
        if (_parsers.Length == 0)
        {
            throw new ArgumentException("At least one lyric parser is required.", nameof(parsers));
        }

        _sourceGates = _sources.Keys.ToDictionary(
            providerId => providerId,
            _ => new SemaphoreSlim(1, 1),
            StringComparer.OrdinalIgnoreCase);
        _mappingResolver = mappingResolver ?? new SongSearchMapResolver();
        _localProvider = localProvider;
        _resolvedLyricCache = resolvedLyricCache;
        _traceSink = traceSink;
        _completeAllSourcesForTrace = completeAllSourcesForTrace;
        _trustPolicy = trustPolicy ?? LyricProviderTrustPolicy.CreateDefault(sourceArray.Select(source => source.ProviderId));
        _sourceSelectionResolver = sourceSelectionResolver;
        _officialSongIdReader = officialSongIdReader;
        (_minimumAcceptedMatchScore, _immediateAcceptanceScore) = LyricMatchingPolicy.NormalizeScoreThresholds(
            minimumAcceptedMatchScore,
            immediateAcceptanceScore);
        _sourceTimeout = sourceTimeout ?? LyricMatchingPolicy.OnlineSourceTimeout;
        if (_sourceTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceTimeout), "Source timeout must be positive.");
        }
    }

    public async Task<ResolvedLyrics?> ResolveAsync(
        TrackInfo track,
        CancellationToken cancellationToken = default) =>
        (await ResolveWithResultAsync(track, cancellationToken)).Lyrics;

    public async Task<LyricResolutionResult> ResolveWithResultAsync(
        TrackInfo track,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (!TryEnterOperation())
        {
            return new(null, LyricResolutionStatus.Unavailable);
        }

        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _lifetimeCancellation.Token);
        var requestId = Guid.NewGuid().ToString("N");
        Log.Diagnostic(
            "LYRIC_PIPELINE",
            $"Request='{requestId}' Track='{track.Id}' State='Started'.");
        try
        {
            var token = linkedCancellation.Token;
            var selection = _sourceSelectionResolver?.Invoke(track) ?? new LyricSourceSelection(_trustPolicy.Order, null);
            if (selection.PreferOfficialDirect is not null)
            {
                selection = selection with { CacheContext = $"{selection.CacheContext}|keyword-v1" };
            }
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(track.Title) ||
                string.Equals(track.Title, "Unknown Title", StringComparison.OrdinalIgnoreCase))
            {
                LogSelection(requestId, null);
                return LyricResolutionResult.FromLyrics(null);
            }

            if (_resolvedLyricCache is not null)
            {
                await _resolvedLyricCache.PrepareAsync(token);
            }

            var directFirst = selection.PreferOfficialDirect == true && _officialSongIdReader is not null &&
                !_completeAllSourcesForTrace;
            if (TryGetCachedLyrics(track, selection, out var cachedLyrics, out var cacheContext,
                includeAutomatic: !directFirst))
            {
                cachedLyrics = await RefreshCachedQqLyricsAsync(track, cachedLyrics!, cacheContext, token);
                LogSelection(requestId, cachedLyrics);
                return LyricResolutionResult.FromLyrics(cachedLyrics) with
                {
                    RequestId = requestId,
                    Path = cacheContext == LyricSourceSelection.ManualCacheContext
                        ? LyricMatchPath.RememberedSelection : LyricMatchPath.KeywordSearch
                };
            }

            var mapping = _mappingResolver.Resolve(track);
            var mappedTrack = track with
            {
                Title = mapping.Title,
                Artist = mapping.Artist,
                Album = string.IsNullOrWhiteSpace(mapping.Album) ? track.Album : mapping.Album,
                SongId = selection.PreferOfficialDirect is null ? track.SongId : null
            };
            var searchPlan = LyricSearchPlanner.CreatePlan(TrackIdentity.FromTrackInfo(mappedTrack));
            Trace(sink => sink.RequestPrepared(new LyricResolutionRequestTrace(
                requestId,
                track,
                mappedTrack,
                searchPlan,
                mapping.IsPureMusic,
                mapping.PreferredProvider)));
            if (mapping.IsPureMusic)
            {
                var pureMusic = CreateMappedPureMusic(mappedTrack);
                LogSelection(requestId, pureMusic);
                return LyricResolutionResult.FromLyrics(pureMusic) with { RequestId = requestId, Path = LyricMatchPath.SongMapping };
            }

            if (!string.IsNullOrWhiteSpace(mapping.PreferredProvider) &&
                selection.Order.Any(provider => string.Equals(provider.Value, mapping.PreferredProvider, StringComparison.OrdinalIgnoreCase)))
            {
                await _cache.PrepareAsync(token);
                var preferred = await ResolvePreferredAsync(
                    mappedTrack,
                    searchPlan,
                    mapping.PreferredProvider,
                    requestId,
                    token);
                TryStoreAutomaticResolution(track, preferred.Lyrics, selection);
                LogSelection(requestId, preferred.Lyrics);
                return preferred with { RequestId = requestId, Path = LyricMatchPath.SongMapping };
            }

            var local = await ResolveLocalAsync(mappedTrack, token);
            if (local is not null)
            {
                LogSelection(requestId, local);
                return LyricResolutionResult.FromLyrics(local) with { RequestId = requestId, Path = LyricMatchPath.LocalFile };
            }

            OfficialTrackIdentity? identity = null;
            var fallback = OfficialLyricFallbackReason.None;
            if (directFirst)
            {
                if (mappedTrack.Title == track.Title && mappedTrack.Artist == track.Artist && mappedTrack.Album == track.Album)
                {
                    var (official, reason, attemptedIdentity) = await TryResolveOfficialAsync(track, searchPlan, selection, requestId, token);
                    identity = attemptedIdentity;
                    if (official is not null)
                    {
                        LogSelection(requestId, official);
                        return LyricResolutionResult.FromLyrics(official) with
                        {
                            Path = LyricMatchPath.OfficialDirect,
                            OfficialIdentity = identity,
                            RequestId = requestId
                        };
                    }
                    fallback = reason;
                }

                if (TryGetCachedLyrics(track, selection, out cachedLyrics, out cacheContext, includeManual: false))
                {
                    cachedLyrics = await RefreshCachedQqLyricsAsync(track, cachedLyrics!, cacheContext, token);
                    LogSelection(requestId, cachedLyrics);
                    return LyricResolutionResult.FromLyrics(cachedLyrics) with
                    {
                        RequestId = requestId,
                        Path = LyricMatchPath.KeywordSearch,
                        OfficialIdentity = identity,
                        OfficialFallbackReason = fallback
                    };
                }
            }

            if (selection.Order.Count > 0)
            {
                await _cache.PrepareAsync(token);
            }
            var online = await ResolveOnlineAsync(mappedTrack, searchPlan, requestId, selection.Order, token);
            TryStoreAutomaticResolution(track, online.Lyrics, selection);
            LogSelection(requestId, online.Lyrics);
            return online with
            {
                RequestId = requestId,
                Path = selection.Order.Count > 0 ? LyricMatchPath.KeywordSearch : LyricMatchPath.None,
                OfficialIdentity = identity,
                OfficialFallbackReason = fallback
            };
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            Log.Diagnostic("LYRIC_PIPELINE", $"Request='{requestId}' State='Disposed'.");
            return new(null, LyricResolutionStatus.Unavailable);
        }
        catch (OperationCanceledException)
        {
            Log.Diagnostic("LYRIC_PIPELINE", $"Request='{requestId}' State='Cancelled'.");
            throw;
        }
        finally
        {
            ExitOperation();
        }
    }

    private bool TryGetCachedLyrics(
        TrackInfo track,
        LyricSourceSelection selection,
        out ResolvedLyrics? resolvedLyrics,
        out string? cacheContext,
        bool includeAutomatic = true,
        bool includeManual = true)
    {
        resolvedLyrics = null;
        cacheContext = selection.CacheContext;
        if (_resolvedLyricCache is null)
        {
            return false;
        }

        try
        {
            if (includeManual && _resolvedLyricCache is IContextualResolvedLyricCache manualCache &&
                manualCache.TryGet(track, LyricSourceSelection.ManualCacheContext, out resolvedLyrics) &&
                resolvedLyrics is not null)
            {
                cacheContext = LyricSourceSelection.ManualCacheContext;
                return true;
            }

            if (!includeAutomatic)
            {
                return false;
            }

            var found = selection.CacheContext is null
                ? _resolvedLyricCache.TryGet(track, out resolvedLyrics)
                : _resolvedLyricCache is IContextualResolvedLyricCache contextual &&
                    contextual.TryGet(track, selection.CacheContext, out resolvedLyrics);
            if (!found || resolvedLyrics is null)
            {
                return false;
            }
            var cachedProvider = resolvedLyrics.ProviderId;
            return selection.Order.Any(provider => provider == cachedProvider);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.Warn($"Resolved lyric cache lookup failed: {exception.Message}");
            return false;
        }
    }

    private async Task<ResolvedLyrics> RefreshCachedQqLyricsAsync(
        TrackInfo track, ResolvedLyrics cached, string? cacheContext, CancellationToken cancellationToken)
    {
        if (!QqMusicContentRevision.NeedsRefresh(cached.ProviderId, cached.Content.Format, cached.Diagnostics))
            return cached;
        var identity = TrackIdentity.FromTrackInfo(track);
        var candidate = new SourceTrackCandidate(cached.ProviderId, cached.CandidateId, identity.Title,
            identity.Artists, identity.Album, identity.Duration, "cached-candidate", new Dictionary<string, string>());
        try
        {
            var refreshed = await ResolveCandidateAsync(track, candidate, cancellationToken);
            if (refreshed is null || QqMusicContentRevision.NeedsRefresh(refreshed.ProviderId, refreshed.Content.Format, refreshed.Diagnostics))
                return cached;
            // Preserve the manually chosen candidate and its context even when automatic sources are disabled.
            try
            {
                var stored = cacheContext is not null && _resolvedLyricCache is IContextualResolvedLyricCache contextual
                    ? contextual.Store(track, refreshed, cacheContext)
                    : _resolvedLyricCache?.Store(track, refreshed) == true;
                if (!stored) Log.Warn("Refreshed QQ lyrics could not be saved; using the refreshed content for this session.");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Log.Warn($"Refreshed QQ lyric cache write failed: {exception.Message}");
            }
            return refreshed;
        }
        catch (Exception exception) when (exception is HttpRequestException or QqMusicApiException or
            QqMusicV2ApiException or FormatException or ArgumentException)
        {
            Log.Warn($"QQ cached lyric refresh failed. Candidate='{cached.CandidateId}' Error='{exception.Message}'");
            return cached;
        }
    }

    private void TryStoreAutomaticResolution(
        TrackInfo track,
        ResolvedLyrics? resolvedLyrics,
        LyricSourceSelection selection)
    {
        if (_resolvedLyricCache is null ||
            resolvedLyrics is null ||
            !TryGetIdentityScore(resolvedLyrics, out var score) ||
            score < _minimumAcceptedMatchScore)
        {
            return;
        }

        try
        {
            var stored = selection.CacheContext is null
                ? _resolvedLyricCache.Store(track, resolvedLyrics)
                : _resolvedLyricCache is IContextualResolvedLyricCache contextual &&
                    contextual.Store(track, resolvedLyrics, selection.CacheContext);
            if (!stored)
            {
                Log.Warn("Resolved lyric cache rejected an automatic lyric selection.");
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.Warn($"Resolved lyric cache store failed: {exception.Message}");
        }
    }

    public async Task<ResolvedLyrics?> ResolveCandidateAsync(
        TrackInfo track,
        SourceTrackCandidate candidate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(candidate);
        if (!TryEnterOperation())
        {
            return null;
        }

        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _lifetimeCancellation.Token);
        var requestId = Guid.NewGuid().ToString("N");
        try
        {
            linkedCancellation.Token.ThrowIfCancellationRequested();
            if (!_sources.TryGetValue(candidate.ProviderId.Value, out var source))
            {
                return null;
            }

            await _cache.PrepareAsync(linkedCancellation.Token);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(linkedCancellation.Token);
            timeout.CancelAfter(_sourceTimeout);
            var gate = _sourceGates[source.ProviderId.Value];
            await gate.WaitAsync(timeout.Token);
            try
            {
                var evaluation = LyricIdentityEvaluator.Evaluate(
                    TrackIdentity.FromTrackInfo(track),
                    candidate,
                    _minimumAcceptedMatchScore,
                    _immediateAcceptanceScore);
                var resolution = await ResolveCandidateAsync(
                    source,
                    new CandidateAdmission(candidate, evaluation),
                    requestId,
                    timeout.Token);
                return resolution.Lyrics;
            }
            finally
            {
                gate.Release();
            }
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            ExitOperation();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
        {
            return;
        }

        _lifetimeCancellation.Cancel();
        TryDisposeResources();
    }

    private async Task<LyricResolutionResult> ResolvePreferredAsync(
        TrackInfo track,
        LyricSearchPlan searchPlan,
        string providerName,
        string requestId,
        CancellationToken cancellationToken)
    {
        if (!_sources.TryGetValue(providerName, out var source))
        {
            Log.Warn($"Mapped preferred lyric provider '{providerName}' is not registered.");
            return new(null, LyricResolutionStatus.Unavailable);
        }

        var outcome = await ResolveSourceWithTraceAsync(
            source,
            track,
            searchPlan,
            requestId,
            cancellationToken);
        return SummarizeOutcomes([outcome]);
    }

    private async Task<ResolvedLyrics?> ResolveLocalAsync(
        TrackInfo track,
        CancellationToken cancellationToken)
    {
        if (_localProvider is null || !await _localGate.WaitAsync(0, cancellationToken))
        {
            return null;
        }

        try
        {
            var result = await _localProvider.GetLyricsWithDiagnosticsAsync(track, cancellationToken);
            if (result.Document is null || result.Document.Lines.Count == 0)
            {
                return null;
            }

            return new ResolvedLyrics(
                LyricDocumentSemanticProjector.ToParsedLyrics(result.Document),
                KnownLyricProviders.Local,
                BuildLocalCandidateId(track),
                result.Acquisition,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["source"] = "local"
                });
        }
        finally
        {
            _localGate.Release();
        }
    }

    private async Task<LyricResolutionResult> ResolveOnlineAsync(
        TrackInfo track,
        LyricSearchPlan searchPlan,
        string requestId,
        IReadOnlyList<LyricProviderId> trustOrder,
        CancellationToken cancellationToken)
    {
        if (trustOrder.Count == 0)
        {
            return LyricResolutionResult.FromLyrics(null);
        }

        using var batchCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var tasks = trustOrder.ToDictionary(
            providerId => providerId.Value,
            providerId => ResolveSourceWithTraceAsync(
                _sources[providerId.Value],
                track,
                searchPlan,
                requestId,
                batchCancellation.Token),
            StringComparer.OrdinalIgnoreCase);
        TrackSourceBatch(tasks.Values);

        var primaryProviderId = trustOrder[0];

        if (!_completeAllSourcesForTrace)
        {
            var primaryOutcome = await tasks[primaryProviderId.Value];
            if (primaryOutcome.State == LyricSourceTerminalState.Succeeded &&
                primaryOutcome.Lyrics is not null &&
                TryGetIdentityScore(primaryOutcome.Lyrics, out var primaryScore) &&
                primaryScore >= _immediateAcceptanceScore)
            {
                batchCancellation.Cancel();
                return LyricResolutionResult.FromLyrics(primaryOutcome.Lyrics);
            }
        }

        var outcomes = new List<(LyricProviderId ProviderId, SourceOutcome Outcome)>();
        var completedOutcomes = new List<SourceOutcome>();
        foreach (var providerId in trustOrder)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outcome = tasks[providerId.Value];
            if (!outcome.IsCompleted)
            {
                await outcome;
            }
            completedOutcomes.Add(outcome.Result);
            if (outcome.Result is { State: LyricSourceTerminalState.Succeeded, Lyrics: not null } result)
            {
                outcomes.Add((providerId, outcome.Result));
            }
        }

        if (outcomes.Count == 0)
        {
            return SummarizeOutcomes(completedOutcomes);
        }

        return LyricResolutionResult.FromLyrics(SelectBestOutcome(outcomes, trustOrder, _immediateAcceptanceScore));
    }

    private static LyricResolutionResult SummarizeOutcomes(IReadOnlyList<SourceOutcome> outcomes)
    {
        var succeeded = outcomes.FirstOrDefault(outcome => outcome.Lyrics is not null);
        if (succeeded is not null) return LyricResolutionResult.FromLyrics(succeeded.Lyrics);
        var status = outcomes.Any(outcome => outcome.IsTransientFailure)
            ? LyricResolutionStatus.TransientFailure
            : outcomes.Any(outcome => outcome.State is LyricSourceTerminalState.Failed or LyricSourceTerminalState.InvalidContent)
                ? LyricResolutionStatus.Failed
                : LyricResolutionStatus.NotFound;
        return new(null, status);
    }

    private static ResolvedLyrics SelectBestOutcome(
        IReadOnlyList<(LyricProviderId ProviderId, SourceOutcome Outcome)> outcomes,
        IReadOnlyList<LyricProviderId> trustOrder,
        int immediateAcceptanceScore)
    {
        var trustOrderArray = trustOrder.ToArray();

        var highConfidence = outcomes
            .Where(entry => TryGetIdentityScore(entry.Outcome.Lyrics!, out var score) &&
                            score >= immediateAcceptanceScore)
            .ToArray();

        var pool = highConfidence.Length > 0 ? highConfidence : outcomes;

        return pool
            .OrderBy(entry => Array.IndexOf(trustOrderArray, entry.ProviderId))
            .ThenByDescending(entry => TryGetIdentityScore(entry.Outcome.Lyrics!, out var score) ? score : 0)
            .First()
            .Outcome.Lyrics!;
    }

    private static bool TryGetIdentityScore(ResolvedLyrics lyrics, out int score)
    {
        score = 0;
        return lyrics.Diagnostics.TryGetValue("identityScore", out var value) &&
               int.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out score);
    }

    private async Task<SourceOutcome> ResolveSourceWithTraceAsync(
        ILyricSource source,
        TrackInfo track,
        LyricSearchPlan searchPlan,
        string requestId,
        CancellationToken cancellationToken)
    {
        try
        {
            var outcome = await ResolveSourceAsync(source, track, searchPlan, requestId, cancellationToken);
            LogOutcome(requestId, outcome);
            return outcome;
        }
        catch (OperationCanceledException)
        {
            LogOutcome(requestId, new SourceOutcome(
                source.ProviderId,
                LyricSourceTerminalState.Canceled,
                null,
                "request-canceled"));
            throw;
        }
    }

    private async Task<SourceOutcome> ResolveSourceAsync(
        ILyricSource source,
        TrackInfo track,
        LyricSearchPlan searchPlan,
        string requestId,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_sourceTimeout);
        var token = timeout.Token;
        var gate = _sourceGates[source.ProviderId.Value];
        try
        {
            if (!await gate.WaitAsync(0, token))
            {
                return new SourceOutcome(source.ProviderId, LyricSourceTerminalState.Disabled, null, "provider-busy");
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            return new SourceOutcome(source.ProviderId, LyricSourceTerminalState.TimedOut, null, "gate-timeout");
        }

        try
        {
            var identity = searchPlan.OriginalTrack;
            var candidates = await source.SearchAsync(searchPlan, token);
            if (candidates.Count == 0)
            {
                return new SourceOutcome(source.ProviderId, LyricSourceTerminalState.NoLyrics, null, "no-candidates");
            }

            var evaluated = candidates
                .Select(candidate => new CandidateAdmission(
                    candidate,
                    LyricIdentityEvaluator.Evaluate(
                        identity,
                        candidate,
                        _minimumAcceptedMatchScore,
                        _immediateAcceptanceScore)))
                .ToArray();
            foreach (var admission in evaluated)
            {
                LogCandidateEvaluation(requestId, admission);
            }

            var admitted = evaluated
                .Where(admission => admission.Evaluation.IsAdmitted)
                .OrderByDescending(admission => admission.Evaluation.Score)
                .ToArray();
            if (admitted.Length == 0)
            {
                return new SourceOutcome(source.ProviderId, LyricSourceTerminalState.IdentityRejected, null, "all-candidates-rejected");
            }

            var sawInvalidContent = false;
            foreach (var admission in admitted)
            {
                token.ThrowIfCancellationRequested();
                var resolved = await ResolveCandidateAsync(source, admission, requestId, token);
                if (resolved.Lyrics is not null)
                {
                    return new SourceOutcome(source.ProviderId, LyricSourceTerminalState.Succeeded, resolved.Lyrics, null);
                }

                sawInvalidContent |= resolved.InvalidContent;
            }

            return new SourceOutcome(
                source.ProviderId,
                sawInvalidContent ? LyricSourceTerminalState.InvalidContent : LyricSourceTerminalState.NoLyrics,
                null,
                sawInvalidContent ? "candidate-content-invalid" : "candidate-has-no-lyrics");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            return new SourceOutcome(source.ProviderId, LyricSourceTerminalState.TimedOut, null, "source-timeout", true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new SourceOutcome(source.ProviderId, LyricSourceTerminalState.TimedOut, null, "request-timeout", true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Log.Warn($"Lyric request '{requestId}' source '{source.ProviderId}' failed: {exception.Message}");
            return new SourceOutcome(source.ProviderId, LyricSourceTerminalState.Failed, null,
                exception.GetType().Name, LyricTransientFailurePolicy.IsTransient(exception));
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<CandidateResolution> ResolveCandidateAsync(
        ILyricSource source,
        CandidateAdmission admission,
        string requestId,
        CancellationToken cancellationToken)
    {
        var candidate = admission.Candidate;
        var stopwatch = Stopwatch.StartNew();
        // Reparse QQ data after adapting upstream XML and instantaneous timing behavior.
        var normalizationVersion = KnownLyricProviders.IsQqMusic(source.ProviderId)
            ? NormalizationVersion + "-qq-" + QqMusicContentRevision.Current
            : NormalizationVersion;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fromCache = _cache.TryGetRaw(source.ProviderId, candidate.CandidateId,
                out var rawPayload, out var acquisition);
            if (!fromCache)
            {
                rawPayload = await source.FetchAsync(candidate, cancellationToken).ConfigureAwait(false);
                acquisition = LyricAcquisitionKind.Remote;
            }
            if (fromCache && rawPayload is { Format: LyricPayloadFormat.Lrc } stale &&
                QqMusicContentRevision.NeedsRefresh(stale.ProviderId, stale.Format, stale.Diagnostics))
            {
                try
                {
                    var refreshed = await source.FetchAsync(candidate, cancellationToken).ConfigureAwait(false);
                    if (refreshed is not null)
                    {
                        rawPayload = refreshed;
                        fromCache = false;
                        acquisition = LyricAcquisitionKind.Remote;
                    }
                }
                catch (Exception exception) when (exception is HttpRequestException or QqMusicApiException or
                    QqMusicV2ApiException or FormatException)
                {
                    Log.Warn($"QQ raw lyric refresh failed; retaining cached lyrics. Candidate='{candidate.CandidateId}' Error='{exception.Message}'");
                }
            }
            if (rawPayload is null)
            {
                return CandidateResolution.NoLyrics;
            }

            ParsedLyrics? parsed;
            try
            {
                if (rawPayload.ProviderId != source.ProviderId ||
                    !string.Equals(rawPayload.CandidateId, candidate.CandidateId, StringComparison.Ordinal))
                {
                    throw new FormatException("Lyric payload identity does not match the candidate.");
                }

                var parser = _parsers.FirstOrDefault(candidateParser => candidateParser.CanParse(rawPayload.Format)) ??
                             throw new NotSupportedException("No parser is registered for this lyric payload.");
                var parserId = parser.GetType().FullName ?? parser.GetType().Name;
                var parserVersion = parser.GetType().Assembly.GetName().Version?.ToString() ?? "0";
                if (!_cache.TryGetParsed(rawPayload, parserId, parserVersion, normalizationVersion,
                        out parsed, out var parsedAcquisition))
                {
                    var decoded = await DecodeAsync(rawPayload, cancellationToken).ConfigureAwait(false);
                    if (decoded.ProviderId != source.ProviderId ||
                        !string.Equals(decoded.CandidateId, candidate.CandidateId, StringComparison.Ordinal))
                    {
                        throw new FormatException("Decoded lyric identity does not match the candidate.");
                    }

                    parsed = await parser.ParseAsync(decoded, cancellationToken).ConfigureAwait(false);
                    if (parsed.Lines.Count == 0 && !parsed.IsPureMusic)
                    {
                        throw new FormatException("Lyric payload has no usable lines.");
                    }

                    if (!fromCache)
                    {
                        _cache.StoreRaw(rawPayload, DateTimeOffset.UtcNow);
                    }

                    _cache.StoreParsed(rawPayload, parsed, parserId, parserVersion, normalizationVersion);
                }
                else
                {
                    acquisition = parsedAcquisition;
                    if (parsed is null || (parsed.Lines.Count == 0 && !parsed.IsPureMusic))
                    {
                        throw new FormatException("Cached lyrics have no usable lines.");
                    }
                }
            }
            catch (Exception exception) when (exception is FormatException or NotSupportedException or ArgumentException)
            {
                _cache.Invalidate(source.ProviderId, candidate.CandidateId);
                Log.Warn($"Lyric payload rejected. Request='{requestId}' Provider='{source.ProviderId}' Candidate='{candidate.CandidateId}' Format='{rawPayload.Format}' Error='{exception.Message}'");
                if (fromCache && attempt == 0)
                {
                    continue;
                }

                return CandidateResolution.Invalid;
            }

            var diagnostics = new Dictionary<string, string>(rawPayload.Diagnostics, StringComparer.Ordinal)
            {
                ["requestId"] = requestId,
                ["queryVariant"] = candidate.QueryVariantId,
                ["identityScore"] = admission.Evaluation.Score.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["format"] = rawPayload.Format.ToString(),
                ["elapsedMs"] = stopwatch.ElapsedMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
            };
            if (KnownLyricProviders.IsQqMusic(source.ProviderId) && rawPayload.Format == LyricPayloadFormat.Qrc)
                diagnostics[QqMusicContentRevision.DiagnosticKey] = QqMusicContentRevision.Current;
            return new CandidateResolution(
                new ResolvedLyrics(parsed!, source.ProviderId, candidate.CandidateId, acquisition, diagnostics), false);
        }

        return CandidateResolution.Invalid;
    }

    private async Task<DecodedLyricPayload> DecodeAsync(
        RawLyricPayload payload,
        CancellationToken cancellationToken)
    {
        if (!payload.IsEncrypted &&
            (!KnownLyricProviders.IsQqMusic(payload.ProviderId) ||
             !LyricifyPayloadDecoder.IsQqHexPayload(payload.ProviderId, payload.TranslationLyrics)))
        {
            return new DecodedLyricPayload(
                payload.ProviderId,
                payload.CandidateId,
                payload.Format,
                payload.OriginalLyrics,
                payload.TranslationLyrics,
                payload.IsPureMusic,
                payload.Diagnostics);
        }

        var decoder = _decoders.FirstOrDefault(candidate => candidate.CanDecode(payload.Format));
        if (decoder is null)
        {
            throw new NotSupportedException($"No decoder is registered for encrypted {payload.Format} payloads.");
        }

        return await decoder.DecodeAsync(payload, cancellationToken);
    }

    private static ResolvedLyrics CreateMappedPureMusic(TrackInfo track)
    {
        var content = new ParsedLyrics(
            [new ParsedLyricLine(TimeSpan.Zero, null, "🎶🎶🎶")],
            LyricTimingKind.Unsynced,
            LyricTimingProvenance.Unknown,
            LyricPayloadFormat.PlainText,
            isPureMusic: true);
        return new ResolvedLyrics(
            content,
            KnownLyricProviders.Local,
            $"mapping:{track.Id}",
            LyricAcquisitionKind.SongMapping,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["source"] = "mapping"
            });
    }

    private static string BuildLocalCandidateId(TrackInfo track) =>
        $"local:{(string.IsNullOrWhiteSpace(track.SongId) ? track.Id : track.SongId)}";

    private void LogCandidateEvaluation(string requestId, CandidateAdmission admission)
    {
        Log.Diagnostic(
            "LYRIC_PIPELINE",
            $"Request='{requestId}' Provider='{admission.Candidate.ProviderId}' Candidate='{admission.Candidate.CandidateId}' QueryVariant='{admission.Candidate.QueryVariantId}' IdentityAdmitted='{admission.Evaluation.IsAdmitted}' IdentityScore='{admission.Evaluation.Score}'.");
        Trace(sink => sink.CandidateEvaluated(new LyricResolutionCandidateTrace(
            requestId,
            admission.Candidate,
            admission.Evaluation)));
    }

    private void LogOutcome(string requestId, SourceOutcome outcome)
    {
        Log.Diagnostic(
            "LYRIC_PIPELINE",
            $"Request='{requestId}' Provider='{outcome.ProviderId}' TerminalState='{outcome.State}' Detail='{outcome.Detail ?? "none"}' Retryable='{outcome.IsTransientFailure}' Selected='{outcome.Lyrics is not null}'.");
        Trace(sink => sink.SourceCompleted(new LyricResolutionSourceTrace(
            requestId,
            outcome.ProviderId,
            outcome.State,
            outcome.Detail)));
    }

    private void LogSelection(string requestId, ResolvedLyrics? lyrics)
    {
        Trace(sink => sink.SelectionCompleted(new LyricResolutionSelectionTrace(requestId, lyrics)));
        if (lyrics is null)
        {
            Log.Diagnostic("LYRIC_PIPELINE", $"Request='{requestId}' Selection='None'.");
            return;
        }

        lyrics.Diagnostics.TryGetValue("queryVariant", out var queryVariant);
        lyrics.Diagnostics.TryGetValue("identityScore", out var identityScore);
        Log.Diagnostic(
            "LYRIC_PIPELINE",
            $"Request='{requestId}' Selection='Accepted' Provider='{lyrics.ProviderId}' Candidate='{lyrics.CandidateId}' QueryVariant='{queryVariant ?? "none"}' IdentityScore='{identityScore ?? "none"}' Format='{lyrics.Content.Format}' TimingProvenance='{lyrics.Content.TimingProvenance}' CacheAcquisition='{lyrics.Acquisition}'.");
    }

    private void Trace(Action<ILyricResolutionTraceSink> write)
    {
        if (_traceSink is null)
        {
            return;
        }

        try
        {
            write(_traceSink);
        }
        catch (Exception exception)
        {
            Log.Warn($"Lyric resolution trace sink failed: {exception.Message}");
        }
    }

    private void TrackSourceBatch(IEnumerable<Task<SourceOutcome>> tasks)
    {
        Interlocked.Increment(ref _activeSourceBatches);
        _ = ObserveSourceBatchAsync(tasks.ToArray());
    }

    private async Task ObserveSourceBatchAsync(IReadOnlyCollection<Task<SourceOutcome>> tasks)
    {
        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException)
        {
            // Selection and track replacement cancel lower-priority work by design.
        }
        catch (Exception exception)
        {
            Log.Error($"Late lyric source work failed: {exception}");
        }
        finally
        {
            Interlocked.Decrement(ref _activeSourceBatches);
            TryDisposeResources();
        }
    }

    private bool TryEnterOperation()
    {
        if (Volatile.Read(ref _isDisposed) != 0)
        {
            return false;
        }

        Interlocked.Increment(ref _activeOperations);
        if (Volatile.Read(ref _isDisposed) == 0)
        {
            return true;
        }

        ExitOperation();
        return false;
    }

    private void ExitOperation()
    {
        Interlocked.Decrement(ref _activeOperations);
        TryDisposeResources();
    }

    private void TryDisposeResources()
    {
        if (Volatile.Read(ref _isDisposed) == 0 ||
            Volatile.Read(ref _activeOperations) != 0 ||
            Volatile.Read(ref _activeSourceBatches) != 0 ||
            Interlocked.Exchange(ref _resourcesDisposed, 1) != 0)
        {
            return;
        }

        if (_localProvider is IDisposable localDisposable)
        {
            localDisposable.Dispose();
        }

        foreach (var disposable in _sources.Values.OfType<IDisposable>())
        {
            disposable.Dispose();
        }

        foreach (var gate in _sourceGates.Values)
        {
            gate.Dispose();
        }

        _localGate.Dispose();
        _lifetimeCancellation.Dispose();
    }

    private sealed record CandidateAdmission(
        SourceTrackCandidate Candidate,
        LyricCandidateEvaluation Evaluation);

    private sealed record SourceOutcome(
        LyricProviderId ProviderId,
        LyricSourceTerminalState State,
        ResolvedLyrics? Lyrics,
        string? Detail,
        bool IsTransientFailure = false);

    private sealed record CandidateResolution(ResolvedLyrics? Lyrics, bool InvalidContent)
    {
        public static CandidateResolution NoLyrics { get; } = new(null, false);
        public static CandidateResolution Invalid { get; } = new(null, true);
    }
}
