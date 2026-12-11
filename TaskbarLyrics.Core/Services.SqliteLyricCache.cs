using TaskbarLyrics.Core.Abstractions;
using TaskbarLyrics.Core.Models;
using static TaskbarLyrics.Core.Services.ResolvedLyricCacheRecords;

namespace TaskbarLyrics.Core.Services;

/// <summary>
/// Owns the persistent raw and resolved collections and the resolved memory cache.
/// </summary>
public sealed class SqliteLyricCache : IContextualResolvedLyricCache, IDisposable
{
    private readonly LyricCacheDatabase _database;

    public SqliteLyricCache(string directory)
    {
        _database = new LyricCacheDatabase(Path.GetFullPath(directory));
        Pipeline = new LyricPipelineCache(
            new RawStore(_database),
            token => _database.PrepareAsync(LyricCacheKind.Raw, token));
    }

    public ILyricPipelineCache Pipeline { get; }

    public static SqliteLyricCache CreateDefault() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TaskbarLyrics", "database"));

    public ValueTask PrepareAsync(CancellationToken cancellationToken) =>
        _database.PrepareAsync(LyricCacheKind.Resolved, cancellationToken);

    public bool TryGet(TrackInfo track, out ResolvedLyrics? resolvedLyrics) =>
        TryGetCore(track, null, out resolvedLyrics);

    public bool TryGet(TrackInfo track, string context, out ResolvedLyrics? resolvedLyrics) =>
        TryGetCore(track, context, out resolvedLyrics);

    private bool TryGetCore(TrackInfo track, string? context, out ResolvedLyrics? lyrics)
    {
        lyrics = null;
        if (track is null || !TryCreateCacheKey(track.Title, track.Artist, context, out var key) ||
            !_database.TryGet<ResolvedLyricCacheEntry>(LyricCacheKind.Resolved, key, out var entry, out var acquisition))
        {
            return false;
        }

        if (entry is not null && IsValidEntry(key, entry) && TryCreateResolvedLyrics(entry, acquisition, out lyrics))
        {
            return true;
        }

        _database.Remove(LyricCacheKind.Resolved, key);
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

        return _database.Store(LyricCacheKind.Resolved, key, entry)
            ? new(true, null)
            : new(false, "缓存文件写入失败，请检查用户数据目录和磁盘空间。");
    }

    public void Clear() => _database.Clear();

    public void Dispose() => _database.Dispose();

    private sealed class RawStore(LyricCacheDatabase database) : ILyricCacheStore<RawLyricCacheEnvelope>
    {
        public bool TryGet(string key, out RawLyricCacheEnvelope? payload, out LyricAcquisitionKind acquisition) =>
            database.TryGet(LyricCacheKind.Raw, key, out payload, out acquisition);

        public void Store(string key, RawLyricCacheEnvelope payload) => database.Store(LyricCacheKind.Raw, key, payload);

        public void Remove(string key) => database.Remove(LyricCacheKind.Raw, key);

        public void Clear() => database.Clear();
    }
}
