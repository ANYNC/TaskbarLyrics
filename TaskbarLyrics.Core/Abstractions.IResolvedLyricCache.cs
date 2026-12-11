using TaskbarLyrics.Core.Models;

namespace TaskbarLyrics.Core.Abstractions;

/// <summary>
/// Stores the final lyric resolution for a normalized title-and-artist identity.
/// </summary>
public interface IResolvedLyricCache
{
    ValueTask PrepareAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

    bool TryGet(TrackInfo track, out ResolvedLyrics? resolvedLyrics);

    bool Store(TrackInfo track, ResolvedLyrics resolvedLyrics);

    ResolvedLyricCacheStoreResult StoreWithResult(TrackInfo track, ResolvedLyrics resolvedLyrics) =>
        new(Store(track, resolvedLyrics), null);

    void Clear();
}

public readonly record struct ResolvedLyricCacheStoreResult(bool IsSaved, string? FailureReason);
