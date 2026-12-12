using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace TaskbarLyrics.App;

internal readonly record struct KugouFavoriteReading(long? AccountId, FavoriteStatus Status);

internal sealed class KugouFavoriteIndex(string profileDirectory, TimeProvider? timeProvider = null)
{
    private const int MaximumDatabaseBytes = 32 * 1024 * 1024;
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(5);
    private const FileShare ReadSharing = FileShare.ReadWrite | FileShare.Delete;
    private readonly string _settingsPath = Path.Combine(profileDirectory, "KuGou.ini");
    private readonly string _databasePath = Path.Combine(profileDirectory, "playlistV3.db");
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly Lock _readLock = new();
    private Snapshot? _snapshot;

    internal static KugouFavoriteIndex CreateDefault() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KuGou8"));

    internal bool TryPeek(uint mixSongId, out KugouFavoriteReading reading)
    {
        var snapshot = Volatile.Read(ref _snapshot);
        reading = mixSongId == 0 || snapshot is null ? default : snapshot.Lookup(mixSongId);
        return reading.Status != FavoriteStatus.Unknown;
    }

    internal KugouFavoriteReading Read(uint mixSongId, CancellationToken cancellationToken, TimeSpan? maximumVerificationAge = null)
    {
        lock (_readLock)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (mixSongId == 0) return default;

            long? account = null;
            try
            {
                var settings = FileVersion.Read(_settingsPath);
                var database = FileVersion.Read(_databasePath);
                var cached = _snapshot;
                if (cached is not null && cached.Settings == settings && cached.Database == database &&
                    _clock.GetElapsedTime(cached.VerifiedAt) < (maximumVerificationAge ?? RefreshInterval))
                    return cached.Lookup(mixSongId);

                account = ReadAccount(_settingsPath);
                if (cached is not null && cached.AccountId != account) Volatile.Write(ref _snapshot, null);
                if (account is { } userId && database.Length is >= 512 and <= MaximumDatabaseBytes)
                {
                    var index = ReadIndex(userId, (int)database.Length, cached, cancellationToken);
                    var accountAfterRead = ReadAccount(_settingsPath);
                    if (accountAfterRead == userId && index is not null && settings == FileVersion.Read(_settingsPath) &&
                        database == FileVersion.Read(_databasePath))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var snapshot = new Snapshot(userId, settings, database, index, _clock.GetTimestamp());
                        Volatile.Write(ref _snapshot, snapshot);
                        return snapshot.Lookup(mixSongId);
                    }
                    account = accountAfterRead;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or CryptographicException) { }

            Volatile.Write(ref _snapshot, null);
            return new(account, FavoriteStatus.Unknown);
        }
    }

    private PlaylistIndex? ReadIndex(long account, int length, Snapshot? cached, CancellationToken cancellationToken)
    {
        using var stream = File.Open(_databasePath, FileMode.Open, FileAccess.Read, ReadSharing);
        if (stream.Length != length) return null;
        if (cached?.AccountId == account)
        {
            var fingerprint = ReadFingerprint(stream, length, cancellationToken);
            if (stream.Length != length) return null;
            if (fingerprint.AsSpan().SequenceEqual(cached.Index.Fingerprint)) return cached.Index;
            stream.Position = 0;
        }

        var bytes = new byte[length];
        try
        {
            stream.ReadExactly(bytes);
            cancellationToken.ThrowIfCancellationRequested();
            if (stream.Length != length) return null;
            var fingerprint = SHA256.HashData(bytes);
            return KugouPlaylistDatabase.TryDecode(bytes, cancellationToken)
                ? ReadPlaylist(bytes, account, fingerprint, cancellationToken) : null;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static byte[] ReadFingerprint(Stream stream, int length, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> buffer = stackalloc byte[8192];
        try
        {
            while (length > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var chunk = buffer[..Math.Min(length, buffer.Length)];
                stream.ReadExactly(chunk);
                hash.AppendData(chunk);
                length -= chunk.Length;
            }
            return hash.GetHashAndReset();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    private static long? ReadAccount(string settingsPath)
    {
        using var stream = File.Open(settingsPath, FileMode.Open, FileAccess.Read, ReadSharing);
        if (stream.Length > 1024 * 1024) return null;
        using var reader = new StreamReader(stream, Encoding.Unicode, detectEncodingFromByteOrderMarks: true);
        var isCollectSection = false;
        long? account = null;
        while (reader.ReadLine() is { } raw)
        {
            var line = raw.AsSpan().Trim();
            if (line.StartsWith("[", StringComparison.Ordinal))
                isCollectSection = line.Equals("[Collect]", StringComparison.OrdinalIgnoreCase);
            var separator = line.IndexOf('=');
            if (!isCollectSection || separator < 0 ||
                !line[..separator].Trim().Equals("LastUserId", StringComparison.OrdinalIgnoreCase)) continue;

            if (account.HasValue || !long.TryParse(line[(separator + 1)..].Trim(), NumberStyles.None,
                CultureInfo.InvariantCulture, out var id) || id <= 0) return null;
            account = id;
        }
        return account;
    }

    private static PlaylistIndex? ReadPlaylist(byte[] snapshot, long account, byte[] fingerprint, CancellationToken cancellationToken)
    {
        var pinned = GCHandle.Alloc(snapshot, GCHandleType.Pinned);
        try
        {
            using var connection = new SqliteConnection("Data Source=:memory:;Pooling=False");
            connection.Open();
            var handle = connection.Handle!;
            var result = raw.sqlite3_deserialize(handle, "main", pinned.AddrOfPinnedObject(), snapshot.Length, snapshot.Length,
                raw.SQLITE_DESERIALIZE_READONLY);
            SqliteException.ThrowExceptionForRC(result, handle);

            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA trusted_schema=OFF; PRAGMA query_only=ON;";
            command.ExecuteNonQuery();
            command.CommandText = """
                SELECT CloudListID FROM CloudListTable
                WHERE UserID = $account AND CloudListType = 1 AND ServerListType = 1
                  AND CloudListName IN ('我喜欢', '我喜歡');
                """;
            command.Parameters.AddWithValue("$account", account);

            long listId;
            using (var reader = command.ExecuteReader())
            {
                if (!reader.Read() || reader.GetValue(0) is not long id || id <= 0 || reader.Read())
                    return null;
                listId = id;
            }

            var tableName = "CloudList_" + listId.ToString(CultureInfo.InvariantCulture);
            command.Parameters.Clear();
            command.CommandText = "SELECT 1 FROM sqlite_schema WHERE type='table' AND name=$table;";
            command.Parameters.AddWithValue("$table", tableName);
            if (command.ExecuteScalar() is null) return null;

            command.Parameters.Clear();
            command.CommandText = $"PRAGMA quick_check('{tableName}');";
            if (!Equals(command.ExecuteScalar(), "ok")) return null;

            command.CommandText = $"SELECT MixSongID FROM \"{tableName}\" WHERE MixSongID BETWEEN 1 AND 4294967295;";
            using var songs = command.ExecuteReader();
            var ids = new HashSet<uint>();
            while (songs.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (songs.GetValue(0) is long id) ids.Add((uint)id);
            }
            return new(fingerprint, ids);
        }
        finally { pinned.Free(); }
    }

    private sealed record PlaylistIndex(byte[] Fingerprint, HashSet<uint> SongIds);

    // The index owns its set and never mutates it after publication.
    private sealed record Snapshot(long AccountId, FileVersion Settings, FileVersion Database, PlaylistIndex Index, long VerifiedAt)
    {
        internal KugouFavoriteReading Lookup(uint id) =>
            new(AccountId, Index.SongIds.Contains(id) ? FavoriteStatus.Liked : FavoriteStatus.NotLiked);
    }

    private readonly record struct FileVersion(long Length, DateTime LastWriteUtc, DateTime CreationUtc)
    {
        internal static FileVersion Read(string path)
        {
            var file = new FileInfo(path);
            return new(file.Length, file.LastWriteTimeUtc, file.CreationTimeUtc);
        }
    }
}
