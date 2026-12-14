using TaskbarLyrics.Core.Abstractions;
using TaskbarLyrics.Core.Models;
using static TaskbarLyrics.Core.Services.ResolvedLyricCacheRecords;

namespace TaskbarLyrics.Core.Services;

/// <summary>
/// Stores final lyric selections on disk and keeps recently used selections in memory.
/// </summary>
public sealed class SqliteLyricCache : IContextualResolvedLyricCache, IDisposable
{
    private readonly LyricCacheDatabase _database;

    public SqliteLyricCache(string directory)
    {
        _database = new LyricCacheDatabase(Path.GetFullPath(directory));
    }

    public static ILyricPipelineCache Pipeline => NoOpLyricPipelineCache.Instance;

    public static SqliteLyricCache CreateDefault() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TaskbarLyrics", "database"));

    public ValueTask PrepareAsync(CancellationToken cancellationToken) =>
        _database.PrepareAsync(cancellationToken);

    public bool TryGet(TrackInfo track, out ResolvedLyrics? resolvedLyrics) =>
        TryGetCore(track, null, out resolvedLyrics);

    public bool TryGet(TrackInfo track, string context, out ResolvedLyrics? resolvedLyrics) =>
        TryGetCore(track, context, out resolvedLyrics);

    private bool TryGetCore(TrackInfo track, string? context, out ResolvedLyrics? lyrics)
    {
        lyrics = null;
        if (track is null || !TryCreateCacheKey(track.Title, track.Artist, context, out var key) ||
            !_database.TryGet(key, out var entry, out var acquisition))
        {
            return false;
        }

        if (entry is not null && IsValidEntry(key, entry) && TryCreateResolvedLyrics(entry, acquisition, out lyrics))
        {
            return true;
        }

        _database.Remove(key);
        return false;
    }

    public bool Store(TrackInfo track, ResolvedLyrics resolvedLyrics) =>
        StoreCore(track, resolvedLyrics, null).IsSaved;

    public bool Store(TrackInfo track, ResolvedLyrics resolvedLyrics, string context) =>
        StoreCore(track, resolvedLyrics, context).IsSaved;

    public ResolvedLyricCacheStoreResult StoreWithResult(TrackInfo track, ResolvedLyrics resolvedLyrics) =>
        StoreCore(track, resolvedLyrics, null);

    public ResolvedLyricCacheStoreResult StoreWithResult(TrackInfo track, ResolvedLyrics resolvedLyrics, string context) =>
        StoreCore(track, resolvedLyrics, context);

    private ResolvedLyricCacheStoreResult StoreCore(TrackInfo track, ResolvedLyrics lyrics, string? context)
    {
        var validation = PrepareStore(track, lyrics, context, out var key, out var entry);
        if (!validation.IsSaved)
        {
            return validation;
        }

        return _database.Store(key, entry)
            ? new(true, null)
            : new(false, "缓存文件写入失败，请检查用户数据目录和磁盘空间。");
    }

    public void Clear() => _database.Clear();

    public void Dispose() => _database.Dispose();
}
