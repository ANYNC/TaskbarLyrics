using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.Core.Services;

internal enum LyricCacheKind
{
    Raw = 1,
    Resolved = 3
}

internal sealed class LyricCacheDatabase(string directory) : IDisposable
{
    internal const string FileName = "lyrics-cache-v2.db";
    private const int SchemaVersion = 1;
    private const int RetiredParsedKind = 2;
    private const int MaxMemoryEntries = 32;
    private const long MaxEstimatedMemoryBytes = 16 * 1024 * 1024;

    private readonly object _gate = new();
    private readonly LegacyLyricCacheImport _legacy = new(directory);
    private readonly Dictionary<string, LinkedListNode<MemoryEntry>> _memory = new(StringComparer.Ordinal);
    private readonly LinkedList<MemoryEntry> _recency = [];
    private long _estimatedMemoryBytes;
    private int _readyKinds;
    private int _invalidKinds;
    private SqliteConnection? _connection;
    private bool _disposed;

    internal ValueTask PrepareAsync(LyricCacheKind kind, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if ((Volatile.Read(ref _readyKinds) & KindBit(kind)) != 0)
        {
            return ValueTask.CompletedTask;
        }

        return new ValueTask(Task.Run(() => Prepare(kind, cancellationToken), cancellationToken));
    }

    private void Prepare(LyricCacheKind kind, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                EnsureImported(Open(), kind, cancellationToken);
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                Log.Warn($"Failed to prepare {kind} lyric cache: {exception.Message}");
            }
        }
    }

    internal bool TryGet<T>(
        LyricCacheKind kind, string key, out T? value, out LyricAcquisitionKind acquisition) where T : class
    {
        var cacheKey = key.ToUpperInvariant();
        lock (_gate)
        {
            value = null;
            acquisition = LyricAcquisitionKind.Unknown;
            if (_disposed)
            {
                return false;
            }

            if (kind == LyricCacheKind.Resolved && _memory.TryGetValue(cacheKey, out var cached) &&
                cached.Value.Record is T cachedValue)
            {
                _recency.Remove(cached);
                _recency.AddFirst(cached);
                value = cachedValue;
                acquisition = LyricAcquisitionKind.MemoryCache;
                return true;
            }

            try
            {
                var connection = Open();
                if (!EnsureImported(connection, kind))
                {
                    return false;
                }

                using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT cache_entry.metadata, lyric_content.payload
                    FROM cache_entry LEFT JOIN lyric_content ON lyric_content.id = cache_entry.content_id
                    WHERE cache_entry.kind = $kind AND cache_entry.cache_key = $key
                    """;
                BindKey(command, kind, cacheKey);
                using var reader = command.ExecuteReader();
                if (!reader.Read())
                {
                    return false;
                }

                var metadata = reader.GetFieldValue<byte[]>(0);
                var content = reader.IsDBNull(1) ? null : reader.GetFieldValue<byte[]>(1);
                value = Deserialize<T>(metadata, content);
                if (value is ResolvedLyricCacheEntry resolved)
                {
                    Remember(cacheKey, resolved, EstimateBytes(metadata, content));
                }
                acquisition = LyricAcquisitionKind.DiskCache;
                return true;
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                Log.Warn($"Failed to read {kind} lyric cache: {exception.Message}");
                return false;
            }
        }
    }

    internal bool Store<T>(LyricCacheKind kind, string key, T value) where T : class
    {
        var cacheKey = key.ToUpperInvariant();
        lock (_gate)
        {
            if (_disposed)
            {
                return false;
            }

            try
            {
                var connection = Open();
                if (!EnsureImported(connection, kind))
                {
                    return false;
                }

                using var transaction = connection.BeginTransaction();
                var estimatedBytes = Upsert(transaction, kind, cacheKey, value);
                transaction.Commit();
                if (value is ResolvedLyricCacheEntry resolved)
                {
                    Remember(cacheKey, resolved, estimatedBytes);
                }
                return true;
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                Log.Warn($"Failed to write {kind} lyric cache: {exception.Message}");
                return false;
            }
        }
    }

    internal void Remove(LyricCacheKind kind, string key)
    {
        var cacheKey = key.ToUpperInvariant();
        lock (_gate)
        {
            if (kind == LyricCacheKind.Resolved)
            {
                Forget(cacheKey);
            }
            if (_disposed)
            {
                return;
            }

            try
            {
                var connection = Open();
                if (!EnsureImported(connection, kind))
                {
                    return;
                }

                using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM cache_entry WHERE kind = $kind AND cache_key = $key";
                BindKey(command, kind, cacheKey);
                command.ExecuteNonQuery();
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                Log.Warn($"Failed to remove an invalid {kind} lyric cache entry: {exception.Message}");
            }
        }
    }

    internal void Clear()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                var connection = Open();
                using var transaction = connection.BeginTransaction();
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "DELETE FROM cache_entry; DELETE FROM lyric_content;";
                command.ExecuteNonQuery();
                foreach (var kind in Enum.GetValues<LyricCacheKind>())
                {
                    MarkImported(transaction, kind);
                }

                transaction.Commit();
                _memory.Clear();
                _recency.Clear();
                _estimatedMemoryBytes = 0;
                _invalidKinds = 0;
                foreach (var kind in Enum.GetValues<LyricCacheKind>())
                {
                    MarkReady(kind);
                }
                _legacy.DeleteSources();
                Compact(connection);
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                Log.Warn($"Failed to clear lyric cache: {exception.Message}");
            }
        }
    }

    private static void Compact(SqliteConnection connection)
    {
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "VACUUM";
            command.ExecuteNonQuery();
        }
        catch (SqliteException exception)
        {
            Log.Warn($"Could not reclaim unused lyric cache space: {exception.Message}");
        }
    }

    private SqliteConnection Open()
    {
        if (_connection is not null)
        {
            return _connection;
        }

        Directory.CreateDirectory(directory);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, FileName),
            ForeignKeys = true,
            Pooling = false,
            DefaultTimeout = 2
        }.ToString());
        try
        {
            connection.Open();
            using var tuning = connection.CreateCommand();
            tuning.CommandText = "PRAGMA cache_size = -4096";
            tuning.ExecuteNonQuery();

            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "PRAGMA user_version";
            var version = (long)command.ExecuteScalar()!;
            var removedParsedEntries = false;
            if (version == 0)
            {
                command.CommandText = $$"""
                    CREATE TABLE lyric_content (id BLOB PRIMARY KEY, payload BLOB NOT NULL) WITHOUT ROWID;
                    CREATE TABLE cache_entry (
                        kind INTEGER NOT NULL,
                        cache_key TEXT NOT NULL,
                        metadata BLOB NOT NULL,
                        content_id BLOB REFERENCES lyric_content(id),
                        PRIMARY KEY (kind, cache_key)
                    ) WITHOUT ROWID;
                    CREATE INDEX cache_entry_content ON cache_entry(content_id) WHERE content_id IS NOT NULL;
                    CREATE TABLE legacy_import (kind INTEGER PRIMARY KEY);
                    CREATE TRIGGER prune_deleted_content AFTER DELETE ON cache_entry
                        WHEN OLD.content_id IS NOT NULL
                    BEGIN
                        DELETE FROM lyric_content WHERE id = OLD.content_id
                            AND NOT EXISTS (SELECT 1 FROM cache_entry WHERE content_id = OLD.content_id);
                    END;
                    CREATE TRIGGER prune_replaced_content AFTER UPDATE OF content_id ON cache_entry
                        WHEN OLD.content_id IS NOT NULL AND OLD.content_id IS NOT NEW.content_id
                    BEGIN
                        DELETE FROM lyric_content WHERE id = OLD.content_id
                            AND NOT EXISTS (SELECT 1 FROM cache_entry WHERE content_id = OLD.content_id);
                    END;
                    PRAGMA user_version = {{SchemaVersion}};
                    """;
                command.ExecuteNonQuery();
            }
            else if (version == SchemaVersion)
            {
                // Keep the compatible layout. The delete trigger retains documents still referenced by resolved rows.
                command.CommandText = "DELETE FROM cache_entry WHERE kind = $kind";
                command.Parameters.AddWithValue("$kind", RetiredParsedKind);
                removedParsedEntries = command.ExecuteNonQuery() > 0;
            }
            else
            {
                throw new NotSupportedException($"Unsupported lyric cache database version {version}.");
            }

            transaction.Commit();
            _connection = connection;
            if (removedParsedEntries)
            {
                Compact(connection);
            }
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private bool EnsureImported(
        SqliteConnection connection, LyricCacheKind kind, CancellationToken cancellationToken = default)
    {
        if ((_readyKinds & KindBit(kind)) != 0)
        {
            return (_invalidKinds & KindBit(kind)) == 0;
        }

        try
        {
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT 1 FROM legacy_import WHERE kind = $kind";
            command.Parameters.AddWithValue("$kind", (int)kind);
            if (command.ExecuteScalar() is null)
            {
                _legacy.Import(kind, (key, entry) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Upsert(transaction, kind, key.ToUpperInvariant(), entry);
                });
                cancellationToken.ThrowIfCancellationRequested();
                MarkImported(transaction, kind);
            }

            transaction.Commit();
            MarkReady(kind);
            return true;
        }
        catch (JsonException exception)
        {
            _invalidKinds |= KindBit(kind);
            MarkReady(kind);
            Log.Warn($"Could not migrate {kind} lyrics. The original JSON was retained: {exception.Message}");
            return false;
        }
    }

    private static int KindBit(LyricCacheKind kind) => 1 << (int)kind;

    private void MarkReady(LyricCacheKind kind) => Volatile.Write(ref _readyKinds, _readyKinds | KindBit(kind));

    private static void MarkImported(SqliteTransaction transaction, LyricCacheKind kind)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT OR IGNORE INTO legacy_import(kind) VALUES ($kind)";
        command.Parameters.AddWithValue("$kind", (int)kind);
        command.ExecuteNonQuery();
    }

    private static long Upsert(SqliteTransaction transaction, LyricCacheKind kind, string key, object payload)
    {
        var (metadata, content) = payload switch
        {
            ResolvedLyricCacheEntry resolved => (JsonSerializer.SerializeToUtf8Bytes(resolved with { Content = null }), resolved.Content),
            _ => (JsonSerializer.SerializeToUtf8Bytes(payload), null)
        };
        var contentBytes = content is null ? null : JsonSerializer.SerializeToUtf8Bytes(content);
        byte[]? contentId = null;
        if (contentBytes is not null)
        {
            contentId = SHA256.HashData(contentBytes);
            using var insertContent = transaction.Connection!.CreateCommand();
            insertContent.Transaction = transaction;
            insertContent.CommandText = "INSERT OR IGNORE INTO lyric_content(id, payload) VALUES ($id, $payload)";
            insertContent.Parameters.AddWithValue("$id", contentId);
            insertContent.Parameters.AddWithValue("$payload", contentBytes);
            insertContent.ExecuteNonQuery();
        }

        using var upsert = transaction.Connection!.CreateCommand();
        upsert.Transaction = transaction;
        upsert.CommandText = """
            INSERT INTO cache_entry(kind, cache_key, metadata, content_id)
            VALUES ($kind, $key, $metadata, $content)
            ON CONFLICT(kind, cache_key) DO UPDATE SET metadata = excluded.metadata, content_id = excluded.content_id
            """;
        BindKey(upsert, kind, key);
        upsert.Parameters.AddWithValue("$metadata", metadata);
        upsert.Parameters.Add("$content", SqliteType.Blob).Value = (object?)contentId ?? DBNull.Value;
        upsert.ExecuteNonQuery();
        return EstimateBytes(metadata, contentBytes);
    }

    private static T Deserialize<T>(byte[] metadata, byte[]? contentBytes) where T : class
    {
        var payload = JsonSerializer.Deserialize<T>(metadata) ?? throw new JsonException("Missing cache metadata.");
        if (contentBytes is null)
        {
            return payload;
        }

        var content = JsonSerializer.Deserialize<ParsedLyrics>(contentBytes) ?? throw new JsonException("Missing cached lyrics.");
        if (payload is ResolvedLyricCacheEntry resolved && (resolved with { Content = content }) is T entry)
        {
            return entry;
        }

        throw new JsonException("Unexpected lyric content reference.");
    }

    private static void BindKey(SqliteCommand command, LyricCacheKind kind, string key)
    {
        command.Parameters.AddWithValue("$kind", (int)kind);
        command.Parameters.AddWithValue("$key", key);
    }

    // The budget includes an allowance for strings, collections, and objects above the encoded size.
    private static long EstimateBytes(byte[] metadata, byte[]? content) =>
        4L * (metadata.LongLength + (content?.LongLength ?? 0L));

    private void Remember(string key, ResolvedLyricCacheEntry record, long estimatedBytes)
    {
        Forget(key);
        if (estimatedBytes > MaxEstimatedMemoryBytes)
        {
            return;
        }

        while (_memory.Count >= MaxMemoryEntries || _estimatedMemoryBytes + estimatedBytes > MaxEstimatedMemoryBytes)
        {
            Forget(_recency.Last!.Value.Key);
        }

        _memory[key] = _recency.AddFirst(new MemoryEntry(key, record, estimatedBytes));
        _estimatedMemoryBytes += estimatedBytes;
    }

    private void Forget(string key)
    {
        if (_memory.Remove(key, out var node))
        {
            _recency.Remove(node);
            _estimatedMemoryBytes -= node.Value.EstimatedBytes;
        }
    }

    private static bool IsStorageFailure(Exception exception) =>
        exception is SqliteException or IOException or UnauthorizedAccessException or
            JsonException or NotSupportedException or InvalidOperationException or ArgumentException;

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _memory.Clear();
            _recency.Clear();
            _estimatedMemoryBytes = 0;
            _connection?.Dispose();
            _connection = null;
        }
    }

    private sealed record MemoryEntry(string Key, ResolvedLyricCacheEntry Record, long EstimatedBytes);
}
