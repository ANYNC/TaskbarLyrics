using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.Core.Services;

public sealed partial class LyricResolutionCoordinator
{
    private static readonly TimeSpan OfficialLookupTimeout = TimeSpan.FromMilliseconds(1500);
    private readonly Func<TrackInfo, CancellationToken, Task<string?>>? _officialSongIdReader;

    private async Task<ResolvedLyrics?> TryResolveOfficialAsync(
        TrackInfo track,
        LyricSearchPlan searchPlan,
        LyricSourceSelection selection,
        string requestId,
        CancellationToken cancellationToken)
    {
        if (_officialSongIdReader is not { } readSongId ||
            !LyricSourceRoutingPolicy.TryGetOfficialProvider(track.SourceApp, out var official))
        {
            return null;
        }

        var provider = selection.Order.FirstOrDefault(id =>
            _sources.ContainsKey(id.Value) && string.Equals(
                id == KnownLyricProviders.QQMusicV2 ? KnownLyricProviders.QQMusic.Value : id.Value,
                official, StringComparison.OrdinalIgnoreCase));
        if (provider.Value is null)
        {
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(OfficialLookupTimeout);
        var token = timeout.Token;
        try
        {
            var songId = await readSongId(track, token);
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(songId))
            {
                return null;
            }

            var directSelection = new LyricSourceSelection(
                [provider], $"{selection.CacheContext}|official-v1:{provider.Value}:{songId}");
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
                    return null;
                }
            }

            var confirmedId = await readSongId(track, token);
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(confirmedId))
            {
                return null;
            }
            if (!string.Equals(songId, confirmedId, StringComparison.Ordinal))
            {
                return null;
            }
            if (!fromCache)
            {
                TryStoreAutomaticResolution(track, lyrics, directSelection);
            }
            return lyrics;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            Log.Diagnostic("LYRIC_PIPELINE", $"Request='{requestId}' OfficialLookup='{exception.GetType().Name}'.");
            return null;
        }
    }
}
