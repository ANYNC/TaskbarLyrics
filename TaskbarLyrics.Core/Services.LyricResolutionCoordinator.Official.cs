using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.Core.Services;

public sealed partial class LyricResolutionCoordinator
{
    private static readonly TimeSpan OfficialLookupTimeout = TimeSpan.FromMilliseconds(1500);
    private readonly Func<TrackInfo, CancellationToken, Task<OfficialTrackIdentity?>>? _officialSongIdReader;

    private async Task<(ResolvedLyrics? Lyrics, OfficialLyricFallbackReason Reason, OfficialTrackIdentity? Identity)> TryResolveOfficialAsync(
        TrackInfo track,
        LyricSearchPlan searchPlan,
        LyricSourceSelection selection,
        string requestId,
        CancellationToken cancellationToken)
    {
        OfficialTrackIdentity? identity = null;
        if (_officialSongIdReader is not { } readSongId ||
            !LyricSourceRoutingPolicy.TryGetOfficialProvider(track.SourceApp, out var official))
        {
            return (null, OfficialLyricFallbackReason.IdentifierUnavailable, identity);
        }

        var provider = selection.Order.FirstOrDefault(id =>
            _sources.ContainsKey(id.Value) && string.Equals(
                id == KnownLyricProviders.QQMusicV2 ? KnownLyricProviders.QQMusic.Value : id.Value,
                official, StringComparison.OrdinalIgnoreCase));
        if (provider.Value is null)
        {
            return (null, OfficialLyricFallbackReason.SourceDisabled, identity);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(OfficialLookupTimeout);
        var token = timeout.Token;
        try
        {
            identity = await readSongId(track, token);
            var songId = identity?.LyricId;
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(songId))
            {
                return (null, OfficialLyricFallbackReason.IdentifierUnavailable, identity);
            }

            var directSelection = new LyricSourceSelection(
                [provider], FormattableString.Invariant(
                    $"official-v2:{provider.Value}:{songId}|minScore={_minimumAcceptedMatchScore},prefScore={_immediateAcceptanceScore}"));
            var fromCache = TryGetCachedLyrics(track, directSelection, out var lyrics, out _, includeManual: false);
            if (!fromCache)
            {
                await _cache.PrepareAsync(token);
                var plan = new LyricSearchPlan(searchPlan.OriginalTrack with { SongId = songId }, searchPlan.Variants);
                var outcome = await ResolveSourceWithTraceAsync(_sources[provider.Value], track, plan, requestId, token);
                token.ThrowIfCancellationRequested();
                lyrics = outcome.Lyrics;
                if (lyrics is null)
                {
                    return (null, outcome.State switch
                    {
                        LyricSourceTerminalState.TimedOut => OfficialLyricFallbackReason.TimedOut,
                        LyricSourceTerminalState.Failed or LyricSourceTerminalState.Disabled => OfficialLyricFallbackReason.RequestFailed,
                        _ => OfficialLyricFallbackReason.NoUsableLyrics
                    }, identity);
                }
            }

            var confirmedId = (await readSongId(track, token))?.LyricId;
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(confirmedId))
            {
                return (null, OfficialLyricFallbackReason.IdentifierUnavailable, identity);
            }
            if (!string.Equals(songId, confirmedId, StringComparison.Ordinal))
            {
                return (null, OfficialLyricFallbackReason.IdentifierChanged, identity);
            }
            if (!fromCache)
            {
                TryStoreAutomaticResolution(track, lyrics, directSelection);
            }
            return (lyrics, OfficialLyricFallbackReason.None, identity);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            return (null, OfficialLyricFallbackReason.TimedOut, identity);
        }
        catch (Exception exception)
        {
            Log.Diagnostic("LYRIC_PIPELINE", $"Request='{requestId}' OfficialLookup='{exception.GetType().Name}'.");
            return (null, OfficialLyricFallbackReason.RequestFailed, identity);
        }
    }
}
