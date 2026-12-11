using System.Text.Json;
using TaskbarLyrics.Core.Abstractions;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;
using static TaskbarLyrics.Core.Services.ResolvedLyricCacheRecords;

namespace TaskbarLyrics.Core.Services;

/// <summary>
/// Persists final lyric resolutions by normalized title and artist.
/// </summary>
public sealed class JsonResolvedLyricCache : IContextualResolvedLyricCache, IDisposable
{
    public const int CurrentVersion = 2;
    public const string DefaultFileName = "resolved-lyrics-v1.json";
    public const string LegacyFileName = "user-lyric-bindings-v1.json";

    private readonly string _filePath;
    private readonly string _legacyFilePath;
    private readonly object _gate = new();
    private Dictionary<string, ResolvedLyricCacheEntry>? _entries;
    private readonly HashSet<string> _diskEntries = new(StringComparer.Ordinal);
    private bool _loadAttempted;
    private bool _disposed;

    public JsonResolvedLyricCache()
        : this(GetDefaultFilePath())
    {
    }

    public JsonResolvedLyricCache(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Resolved lyric cache path cannot be empty.", nameof(filePath));
        }

        _filePath = Path.GetFullPath(filePath);
        _legacyFilePath = GetLegacyFilePath(_filePath);
    }

    public static JsonResolvedLyricCache CreateDefault() =>
        new(GetDefaultFilePath());

    public bool TryGet(TrackInfo track, out ResolvedLyrics? resolvedLyrics)
        => TryGetCore(track, null, out resolvedLyrics);

    public bool TryGet(TrackInfo track, string context, out ResolvedLyrics? resolvedLyrics)
        => TryGetCore(track, context, out resolvedLyrics);

    private bool TryGetCore(TrackInfo track, string? context, out ResolvedLyrics? resolvedLyrics)
    {
        resolvedLyrics = null;
        if (track is null || !TryCreateCacheKey(track.Title, track.Artist, context, out var key))
        {
            return false;
        }

        lock (_gate)
        {
            if (_disposed || !EnsureLoaded() || !_entries!.TryGetValue(key, out var entry))
            {
                return false;
            }

            var acquisition = _diskEntries.Remove(key)
                ? LyricAcquisitionKind.DiskCache
                : LyricAcquisitionKind.MemoryCache;
            if (!TryCreateResolvedLyrics(entry, acquisition, out resolvedLyrics))
            {
                RemoveInvalidEntry(key);
                resolvedLyrics = null;
                return false;
            }

            return true;
        }
    }

    public bool Store(TrackInfo track, ResolvedLyrics resolvedLyrics)
        => StoreCore(track, resolvedLyrics, null).IsSaved;

    public bool Store(TrackInfo track, ResolvedLyrics resolvedLyrics, string context)
        => StoreCore(track, resolvedLyrics, context).IsSaved;

    public ResolvedLyricCacheStoreResult StoreWithResult(TrackInfo track, ResolvedLyrics resolvedLyrics)
        => StoreCore(track, resolvedLyrics, null);

    public ResolvedLyricCacheStoreResult StoreWithResult(
        TrackInfo track,
        ResolvedLyrics resolvedLyrics,
        string context) => StoreCore(track, resolvedLyrics, context);

    private ResolvedLyricCacheStoreResult StoreCore(TrackInfo track, ResolvedLyrics resolvedLyrics, string? context)
    {
        var validation = PrepareStore(track, resolvedLyrics, context, out var key, out var entry);
        if (!validation.IsSaved)
        {
            return validation;
        }

        lock (_gate)
        {
            if (_disposed || !EnsureLoaded())
            {
                return new(false, "歌词缓存当前不可用，请重启应用后重试。");
            }

            var updatedEntries = new Dictionary<string, ResolvedLyricCacheEntry>(_entries!, StringComparer.Ordinal)
            {
                [key] = entry
            };
            if (!PersistEntries(updatedEntries))
            {
                return new(false, "缓存文件写入失败，请检查用户数据目录和磁盘空间。");
            }

            _entries = updatedEntries;
            _diskEntries.Remove(key);
            return new(true, null);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _entries = new Dictionary<string, ResolvedLyricCacheEntry>(StringComparer.Ordinal);
            _diskEntries.Clear();
            _loadAttempted = true;
            DeleteFile(_filePath, "resolved lyric cache");
            if (!string.Equals(_legacyFilePath, _filePath, StringComparison.OrdinalIgnoreCase))
            {
                DeleteFile(_legacyFilePath, "legacy user lyric binding cache");
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _entries = null;
            _diskEntries.Clear();
        }
    }

    private static string GetDefaultFilePath()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TaskbarLyrics",
            "database");
        return Path.Combine(directory, DefaultFileName);
    }

    private static string GetLegacyFilePath(string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);
        return string.IsNullOrWhiteSpace(directory)
            ? Path.GetFullPath(LegacyFileName)
            : Path.Combine(directory, LegacyFileName);
    }

    private bool EnsureLoaded()
    {
        if (_loadAttempted)
        {
            return _entries is not null;
        }

        _loadAttempted = true;
        if (!File.Exists(_filePath))
        {
            return TryLoadLegacyOrInitializeEmpty();
        }

        try
        {
            ResolvedLyricCacheEnvelope? envelope;
            using (var stream = new FileStream(
                       _filePath,
                       FileMode.Open,
                       FileAccess.Read,
                       FileShare.Read,
                       4096,
                       FileOptions.SequentialScan))
            {
                envelope = JsonSerializer.Deserialize<ResolvedLyricCacheEnvelope>(stream, SerializerOptions);
            }

            if (envelope is null ||
                (envelope.Version != CurrentVersion && envelope.Version != 1) ||
                envelope.Entries is null)
            {
                return MarkLoadFailure("version or structure is invalid");
            }

            var validEntries = new Dictionary<string, ResolvedLyricCacheEntry>(StringComparer.Ordinal);
            var invalidCount = 0;
            foreach (var pair in envelope.Entries)
            {
                if (!IsValidEntry(pair.Key, pair.Value))
                {
                    invalidCount++;
                    continue;
                }

                validEntries[pair.Key] = pair.Value!;
            }

            _entries = validEntries;
            _diskEntries.Clear();
            foreach (var key in validEntries.Keys)
            {
                _diskEntries.Add(key);
            }
            if (invalidCount > 0 && !PersistEntries(validEntries))
            {
                Log.Warn($"Invalid records in resolved lyric cache '{_filePath}' could not be removed from disk.");
            }

            return true;
        }
        catch (FileNotFoundException)
        {
            return TryLoadLegacyOrInitializeEmpty();
        }
        catch (Exception exception) when (IsPersistenceFailure(exception))
        {
            return MarkLoadFailure(exception.Message);
        }
    }

    private bool TryLoadLegacyOrInitializeEmpty()
    {
        if (!File.Exists(_legacyFilePath))
        {
            _entries = new Dictionary<string, ResolvedLyricCacheEntry>(StringComparer.Ordinal);
            return true;
        }

        if (!TryReadLegacyEntries(out var migratedEntries))
        {
            return MarkLoadFailure("legacy cache migration failed");
        }

        if (!PersistEntries(migratedEntries))
        {
            return MarkLoadFailure("legacy cache migration could not be persisted");
        }

        _entries = migratedEntries;
        _diskEntries.Clear();
        foreach (var key in migratedEntries.Keys)
        {
            _diskEntries.Add(key);
        }
        DeleteFile(_legacyFilePath, "legacy user lyric binding cache after migration");
        return true;
    }

    private bool TryReadLegacyEntries(
        out Dictionary<string, ResolvedLyricCacheEntry> migratedEntries)
    {
        migratedEntries = new Dictionary<string, ResolvedLyricCacheEntry>(StringComparer.Ordinal);
        try
        {
            using var stream = new FileStream(
                _legacyFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                4096,
                FileOptions.SequentialScan);
            var envelope = JsonSerializer.Deserialize<LegacyStoreEnvelope>(stream, SerializerOptions);
            if (envelope is null ||
                envelope.Version != 1 ||
                envelope.Bindings is null)
            {
                return false;
            }

            foreach (var binding in envelope.Bindings)
            {
                if (!TryConvertLegacyBinding(binding, out var key, out var entry))
                {
                    migratedEntries = new Dictionary<string, ResolvedLyricCacheEntry>(StringComparer.Ordinal);
                    return false;
                }

                // The old store appended newer selections, so assignment order
                // intentionally gives the last record precedence.
                migratedEntries[key] = entry!;
            }

            return true;
        }
        catch (Exception exception) when (IsPersistenceFailure(exception))
        {
            Log.Warn($"Failed to read legacy user lyric bindings '{_legacyFilePath}': {exception.Message}");
            return false;
        }
    }

    private bool PersistEntries(IReadOnlyDictionary<string, ResolvedLyricCacheEntry> entries)
    {
        string? temporaryPath = null;
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            temporaryPath = _filePath + $".{Guid.NewGuid():N}.tmp";
            using (var stream = new FileStream(
                       temporaryPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       4096,
                       FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(
                    stream,
                    new ResolvedLyricCacheEnvelope(CurrentVersion, entries),
                    SerializerOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, _filePath, overwrite: true);
            temporaryPath = null;
            return true;
        }
        catch (Exception exception) when (IsPersistenceFailure(exception))
        {
            Log.Warn($"Failed to persist resolved lyric cache '{_filePath}': {exception.Message}");
            return false;
        }
        finally
        {
            if (temporaryPath is not null)
            {
                DeleteFile(temporaryPath, "resolved lyric cache temporary file");
            }
        }
    }

    private void RemoveInvalidEntry(string key)
    {
        if (_entries is null || !_entries.Remove(key))
        {
            return;
        }

        if (!PersistEntries(_entries))
        {
            Log.Warn($"Invalid record '{key}' in resolved lyric cache '{_filePath}' could not be removed from disk.");
        }
    }

    private bool MarkLoadFailure(string detail)
    {
        _entries = null;
        Log.Warn($"Failed to read resolved lyric cache '{_filePath}': {detail}");
        return false;
    }

    private static void DeleteFile(string filePath, string description)
    {
        try
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Failed to delete {description} '{filePath}': {exception.Message}");
        }
    }

    private static bool IsPersistenceFailure(Exception exception) =>
        exception is IOException or
        UnauthorizedAccessException or
        JsonException or
        NotSupportedException or
        InvalidOperationException or
        ArgumentException;
}
