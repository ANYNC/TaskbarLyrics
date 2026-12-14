using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.Core.Services;

internal sealed class LyricCacheDatabase(string directory) : IDisposable
{
    internal const string FileName = "lyrics-cache-v2.db";
    private const int SchemaVersion = 1;
    private const int RetiredRawKind = 1;
    private const int RetiredParsedKind = 2;
    private const int ResolvedKind = 3;
    private const int MaxMemoryEntries = 32;
    private const long MaxEstimatedMemoryBytes = 16 * 1024 * 1024;

    private readonly object _gate = new();
    private readonly LegacyLyricCacheImport _legacy = new(directory);
    private readonly Dictionary<string, LinkedListNode<MemoryEntry>> _memory = new(StringComparer.Ordinal);
    private readonly LinkedList<MemoryEntry> _recency = [];
    private long _estimatedMemoryBytes;
    private bool _ready;
    private bool _invalidLegacy;
    private SqliteConnection? _connection;
    private bool _disposed;

    internal ValueTask PrepareAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _ready))
        {
            return ValueTask.CompletedTask;
        }

        return new ValueTask(Task.Run(() => Prepare(cancellationToken), cancellationToken));
    }

    private void Prepare(CancellationToken cancellationToken)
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
                EnsureImported(Open(), cancellationToken);
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                Log.Warn($"Failed to prepare resolved lyric cache: {exception.Message}");
            }
        }
    }

    internal bool TryGet(string key, out ResolvedLyricCacheEntry? value, out LyricAcquisitionKind acquisition)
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

            if (_memory.TryGetValue(cacheKey, out var cached))
            {
                _recency.Remove(cached);
                _recency.AddFirst(cached);
                value = cached.Value.Record;
                acquisition = LyricAcquisitionKind.MemoryCache;
                return true;
            }

            try
            {
                var connection = Open();
                if (!EnsureImported(connection))
                {
                    return false;
                }

                using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT cache_entry.metadata, lyric_content.payload
                    FROM cache_entry LEFT JOIN lyric_content ON lyric_content.id = cache_entry.content_id
                    WHERE cache_entry.kind = $kind AND cache_entry.cache_key = $key
                    """;
                BindKey(command, cacheKey);
                using var reader = command.ExecuteReader();
                if (!reader.Read())
                {
                    return false;
                }

                var metadata = reader.GetFieldValue<byte[]>(0);
                var content = reader.IsDBNull(1) ? null : reader.GetFieldValue<byte[]>(1);
                value = Deserialize(metadata, content);
                Remember(cacheKey, value, EstimateBytes(metadata, content));
                acquisition = LyricAcquisitionKind.DiskCache;
                return true;
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                Log.Warn($"Failed to read resolved lyric cache: {exception.Message}");
                return false;
            }
        }
    }

    internal bool Store(string key, ResolvedLyricCacheEntry value)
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
                if (!EnsureImported(connection))
                {
                    return false;
                }

                using var transaction = connection.BeginTransaction();
                var estimatedBytes = Upsert(transaction, cacheKey, value);
                transaction.Commit();
                Remember(cacheKey, value, estimatedBytes);
                return true;
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                Log.Warn($"Failed to write resolved lyric cache: {exception.Message}");
                return false;
            }
        }
    }

    internal void Remove(string key)
    {
        var cacheKey = key.ToUpperInvariant();
        lock (_gate)
        {
            Forget(cacheKey);
            if (_disposed)
            {
                return;
            }

            try
            {
                var connection = Open();
                if (!EnsureImported(connection))
                {
                    return;
                }

                using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM cache_entry WHERE kind = $kind AND cache_key = $key";
                BindKey(command, cacheKey);
                command.ExecuteNonQuery();
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                Log.Warn($"Failed to remove an invalid resolved lyric cache entry: {exception.Message}");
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
                MarkImported(transaction, ResolvedKind);
                MarkImported(transaction, RetiredRawKind);

                transaction.Commit();
                _memory.Clear();
                _recency.Clear();
                _estimatedMemoryBytes = 0;
                _invalidLegacy = false;
                Volatile.Write(ref _ready, true);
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
            var removedCandidateEntries = false;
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
                command.CommandText = "DELETE FROM cache_entry WHERE kind IN ($raw, $parsed)";
                command.Parameters.AddWithValue("$raw", RetiredRawKind);
                command.Parameters.AddWithValue("$parsed", RetiredParsedKind);
                removedCandidateEntries = command.ExecuteNonQuery() > 0;
            }
            else
            {
                throw new NotSupportedException($"Unsupported lyric cache database version {version}.");
            }

            transaction.Commit();
            _connection = connection;
            if (removedCandidateEntries)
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

    private bool EnsureImported(SqliteConnection connection, CancellationToken cancellationToken = default)
    {
        if (_ready)
        {
            return !_invalidLegacy;
        }

        try
        {
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT 1 FROM legacy_import WHERE kind = $kind";
            command.Parameters.AddWithValue("$kind", ResolvedKind);
            if (command.ExecuteScalar() is null)
            {
                _legacy.ImportResolved((key, entry) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Upsert(transaction, key.ToUpperInvariant(), entry);
                });
                cancellationToken.ThrowIfCancellationRequested();
                MarkImported(transaction, ResolvedKind);
            }

            transaction.Commit();
            Volatile.Write(ref _ready, true);
            return true;
        }
        catch (JsonException exception)
        {
            _invalidLegacy = true;
            Volatile.Write(ref _ready, true);
            Log.Warn($"Could not migrate resolved lyrics. The original JSON was retained: {exception.Message}");
            return false;
        }
    }

    private static void MarkImported(SqliteTransaction transaction, int kind)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT OR IGNORE INTO legacy_import(kind) VALUES ($kind)";
        command.Parameters.AddWithValue("$kind", kind);
        command.ExecuteNonQuery();
    }

    private static long Upsert(SqliteTransaction transaction, string key, ResolvedLyricCacheEntry entry)
    {
        var metadata = JsonSerializer.SerializeToUtf8Bytes(entry with { Content = null });
        var contentBytes = entry.Content is null ? null : JsonSerializer.SerializeToUtf8Bytes(entry.Content);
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
        BindKey(upsert, key);
        upsert.Parameters.AddWithValue("$metadata", metadata);
        upsert.Parameters.Add("$content", SqliteType.Blob).Value = (object?)contentId ?? DBNull.Value;
        upsert.ExecuteNonQuery();
        return EstimateBytes(metadata, contentBytes);
    }

    private static ResolvedLyricCacheEntry Deserialize(byte[] metadata, byte[]? contentBytes)
    {
        var entry = JsonSerializer.Deserialize<ResolvedLyricCacheEntry>(metadata) ?? throw new JsonException("Missing cache metadata.");
        if (contentBytes is null)
        {
            return entry;
        }

        var content = JsonSerializer.Deserialize<ParsedLyrics>(contentBytes) ?? throw new JsonException("Missing cached lyrics.");
        return entry with { Content = content };
    }

    private static void BindKey(SqliteCommand command, string key)
    {
        command.Parameters.AddWithValue("$kind", ResolvedKind);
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
