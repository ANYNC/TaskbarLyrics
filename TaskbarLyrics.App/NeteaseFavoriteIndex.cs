using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace TaskbarLyrics.App;

// Reads are serialized via _readLock; TryPeek is lock-free. Connections live only for the duration of each read.
internal sealed class NeteaseFavoriteIndex(string databasePath, TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly Lock _readLock = new();
    private readonly string _walPath = databasePath + "-wal";
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Mode = SqliteOpenMode.ReadOnly,
        Pooling = false,
        DefaultTimeout = 1
    }.ToString();
    private string? _playlistId;
    private AccountBinding? _account;
    private DateTimeOffset _nextLocate;
    private int _locateFailureCount;
    private DateTime? _databaseCreatedUtc;
    private uint? _lastChangeCounter;
    private uint? _lastLocateChangeCounter;
    private string? _lastIndexJson;
    private HashSet<long>? _indexedSongs;
    private HashSet<long>? _snapshotSongs;
    private HashSet<long> _observedRemovals = [];
    private CachedLookup? _cachedLookup;

    internal static NeteaseFavoriteIndex CreateDefault() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetEase", "CloudMusic", "Library", "webdb.dat"));

    internal bool TryPeek(long songId, out FavoriteStatus status)
    {
        status = FavoriteStatus.Unknown;
        if (songId <= 0) return false;
        var cached = Volatile.Read(ref _cachedLookup);
        if (cached is null) return false;
        status = EvaluateSongStatus(songId, cached.IndexedSongs, cached.SnapshotSongs, cached.ObservedRemovals);
        return true;
    }

    internal FavoriteStatus Read(long songId)
    {
        if (songId <= 0) return FavoriteStatus.Unknown;
        lock (_readLock)
        {
            return ReadLocked(songId);
        }
    }

    private FavoriteStatus ReadLocked(long songId)
    {
        var file = new FileInfo(databasePath);
        if (!file.Exists)
        {
            ForgetIndex();
            return FavoriteStatus.Unknown;
        }
        if (_databaseCreatedUtc != file.CreationTimeUtc)
        {
            ForgetIndex();
            _databaseCreatedUtc = file.CreationTimeUtc;
        }

        var now = _clock.GetUtcNow();
        if (_playlistId is null && now < _nextLocate) return FavoriteStatus.Unknown;

        var locating = now >= _nextLocate;
        uint? headerChangeCounter = TryReadNonWalChangeCounter(out var currentChangeCounter) ? currentChangeCounter : null;
        // A track refresh may have read changes that the last playlist lookup has not seen yet.
        if (_indexedSongs is not null && headerChangeCounter is { } current && _lastChangeCounter == current &&
            (!locating || _lastLocateChangeCounter == current))
            return EvaluateSongStatus(songId);

        try
        {
            using var db = new SqliteConnection(_connectionString);
            db.Open();
            using var transaction = db.BeginTransaction(deferred: true);
            var account = ReadAccount(db, transaction);
            if (account != _account)
            {
                ForgetIndex();
                _account = account;
                locating = true;
            }
            var located = locating;
            if (locating)
            {
                var playlist = account switch
                {
                    { UserId: null } => default,
                    { PlaylistId: { } id } => (Id: id, Songs: (HashSet<long>?)null),
                    _ => LocateCachedPlaylist(db, transaction, account?.UserId)
                };
                if (playlist.Id != _playlistId) ForgetIndex();
                _playlistId = playlist.Id;
                _snapshotSongs = playlist.Songs;
                _locateFailureCount = 0;
                _nextLocate = _clock.GetUtcNow().AddSeconds(_playlistId is null ? 5 : 30);
                locating = false;
            }
            if (_playlistId is null) return FavoriteStatus.Unknown;

            using var read = db.CreateCommand();
            read.Transaction = transaction;
            read.CommandText = "SELECT jsonStr FROM playlistTrackIds WHERE id = $id LIMIT 2";
            read.Parameters.AddWithValue("$id", _playlistId);
            using var row = read.ExecuteReader();
            if (!row.Read() || row.IsDBNull(0))
            {
                InvalidateLookup();
                return FavoriteStatus.Unknown;
            }
            var json = row.GetString(0);
            if (row.Read())
            {
                InvalidateLookup();
                return FavoriteStatus.Unknown;
            }
            if (json != _lastIndexJson)
            {
                var previous = _indexedSongs;
                _indexedSongs = ParseIndex(json, _playlistId);
                _lastIndexJson = json;
                if (previous is not null && _indexedSongs is not null)
                {
                    var nextRemovals = new HashSet<long>(_observedRemovals);
                    foreach (var removed in previous)
                    {
                        if (!_indexedSongs.Contains(removed)) nextRemovals.Add(removed);
                    }
                    nextRemovals.ExceptWith(_indexedSongs);
                    _observedRemovals = nextRemovals;
                }
            }
            if (_indexedSongs is null)
            {
                InvalidateLookup();
                return FavoriteStatus.Unknown;
            }
            Volatile.Write(ref _cachedLookup, new CachedLookup(_indexedSongs, _snapshotSongs, _observedRemovals));
            _lastChangeCounter = headerChangeCounter is { } pre &&
                TryReadNonWalChangeCounter(out var post) && pre == post ? post : null;
            if (located) _lastLocateChangeCounter = _lastChangeCounter;
            return EvaluateSongStatus(songId);
        }
        catch (Exception ex) when (ex is SqliteException or JsonException or InvalidOperationException)
        {
            InvalidateLookup();
            if (locating)
            {
                var failures = ++_locateFailureCount;
                ForgetIndex();
                _locateFailureCount = failures;
                _nextLocate = _clock.GetUtcNow().AddSeconds(failures == 1 ? 1 : 5);
            }
            return FavoriteStatus.Unknown;
        }
    }

    private FavoriteStatus EvaluateSongStatus(long songId) =>
        EvaluateSongStatus(songId, _indexedSongs!, _snapshotSongs, _observedRemovals);

    private static FavoriteStatus EvaluateSongStatus(
        long songId,
        HashSet<long> indexedSongs,
        HashSet<long>? snapshotSongs,
        HashSet<long> observedRemovals)
    {
        if (indexedSongs.Contains(songId)) return FavoriteStatus.Liked;
        // A saved playlist snapshot can disagree with the index until NetEase refreshes it.
        if (snapshotSongs?.Contains(songId) == true && !observedRemovals.Contains(songId)) return FavoriteStatus.Unknown;
        return FavoriteStatus.NotLiked;
    }

    private bool TryReadNonWalChangeCounter(out uint changeCounter)
    {
        changeCounter = 0;
        if (File.Exists(_walPath)) return false;
        try
        {
            using var stream = new FileStream(databasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> header = stackalloc byte[28];
            if (stream.Read(header) < header.Length) return false;
            // SQLite format header: bytes 18 and 19 are write/read format versions (1 = rollback journal, 2 = WAL).
            if (header[18] != 1 || header[19] != 1) return false;
            var counter = BinaryPrimitives.ReadUInt32BigEndian(header.Slice(24, 4));
            if (counter == 0) return false;
            changeCounter = counter;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void ForgetIndex()
    {
        _playlistId = null;
        _lastLocateChangeCounter = null;
        _lastIndexJson = null;
        _indexedSongs = null;
        _snapshotSongs = null;
        _observedRemovals = [];
        InvalidateLookup();
        _nextLocate = default;
    }

    private void InvalidateLookup()
    {
        _lastChangeCounter = null;
        Volatile.Write(ref _cachedLookup, null);
    }

    private readonly record struct AccountBinding(string? UserId, string? PlaylistId);

    private sealed record CachedLookup(HashSet<long> IndexedSongs, HashSet<long>? SnapshotSongs, HashSet<long> ObservedRemovals);

    private static AccountBinding? ReadAccount(SqliteConnection db, SqliteTransaction transaction)
    {
        using var read = db.CreateCommand();
        read.Transaction = transaction;
        read.CommandText = "SELECT 1 FROM sqlite_schema WHERE type = 'table' AND name = 'persistentModel'";
        if (read.ExecuteScalar() is null) return null;

        read.CommandText = """
            SELECT host.jsonStr, resource.jsonStr
            FROM persistentModel AS host
            LEFT JOIN persistentModel AS resource ON resource.uniKey = 'async:hostResource'
            WHERE host.uniKey = 'host'
            """;
        using var row = read.ExecuteReader();
        if (!row.Read()) return null;

        using var host = ReadModel(row, 0);
        var hostData = GetProperty(host?.RootElement ?? default, "data");
        if (GetProperty(hostData, "isAnonymous").ValueKind == JsonValueKind.True)
            return new AccountBinding(null, null);
        if (!TryReadId(GetProperty(hostData, "uid"), out var uid)) return null;

        var userId = uid.ToString(CultureInfo.InvariantCulture);
        using var resource = ReadModel(row, 1);
        var resourceData = GetProperty(resource?.RootElement ?? default, "data");
        var playlists = GetProperty(resourceData, "createPlaylist");
        if (!TryReadId(GetProperty(resourceData, "starPlaylistId"), out var starPlaylistId) ||
            playlists.ValueKind != JsonValueKind.Array)
            return new AccountBinding(userId, null);

        // After an account switch the host row can be newer than the resource row.
        foreach (var playlist in playlists.EnumerateArray())
        {
            if (TryReadId(GetProperty(playlist, "id"), out var id) && id == starPlaylistId &&
                TryReadId(GetProperty(playlist, "userId"), out var owner) && owner == uid &&
                TryReadId(GetProperty(playlist, "specialType"), out var type) && type == 5)
                return new AccountBinding(userId, id.ToString(CultureInfo.InvariantCulture));
        }

        return new AccountBinding(userId, null);
    }

    private static JsonDocument? ReadModel(SqliteDataReader row, int ordinal)
    {
        if (row.IsDBNull(ordinal)) return null;
        try
        {
            return JsonDocument.Parse(row.GetString(ordinal));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement GetProperty(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static (string? Id, HashSet<long>? Songs) LocateCachedPlaylist(
        SqliteConnection db, SqliteTransaction transaction, string? userId)
    {
        using var locate = db.CreateCommand();
        locate.Transaction = transaction;
        locate.Parameters.AddWithValue("$userId", (object?)userId ?? DBNull.Value);
        locate.CommandText = """
            WITH details AS MATERIALIZED (
                SELECT rowid AS cacheRow, CASE WHEN json_valid(jsonStr) THEN json_extract(jsonStr, '$.cache') END AS payload,
                    rtrim(id, '-0123456789') AS request
                FROM requestCache
                WHERE id LIKE '%playlist%detail%' AND instr(jsonStr, 'specialType') > 0
            ), playlists AS (
                SELECT cacheRow, CAST(json_extract(payload, '$.playlist.id') AS TEXT) AS id,
                    CAST(json_extract(payload, '$.playlist.userId') AS TEXT) AS owner,
                    CASE WHEN json_valid(request) THEN CAST(json_extract(request, '$.uid') AS TEXT) END AS requester,
                    json_extract(payload, '$.playlist.trackUpdateTime') AS trackUpdateTime,
                    json_extract(payload, '$.playlist.updateTime') AS updateTime
                FROM details
                WHERE CASE WHEN json_valid(payload) THEN json_extract(payload, '$.playlist.specialType') END = 5
            ), favorites AS MATERIALIZED (
                SELECT id, cacheRow, trackUpdateTime, updateTime
                FROM playlists
                WHERE EXISTS (SELECT 1 FROM playlistTrackIds WHERE playlistTrackIds.id = playlists.id)
                    AND CASE
                        WHEN $userId IS NOT NULL THEN owner = $userId
                        WHEN requester IS NOT NULL THEN owner = requester
                        ELSE 1
                    END
            ), ranked AS (
                SELECT id, cacheRow,
                    row_number() OVER (PARTITION BY id ORDER BY trackUpdateTime DESC, updateTime DESC, cacheRow DESC) AS rank
                FROM favorites
            ), latest AS MATERIALIZED (
                SELECT ranked.id, json_extract(requestCache.jsonStr, '$.cache') AS payload
                FROM ranked JOIN requestCache ON requestCache.rowid = ranked.cacheRow
                WHERE rank = 1
                LIMIT 2
            )
            SELECT id, CASE WHEN json_type(payload, '$.playlist.trackIds') = 'array'
                THEN json_extract(payload, '$.playlist.trackIds') END FROM latest
            """;
        using var rows = locate.ExecuteReader();
        if (!rows.Read() || rows.IsDBNull(0)) return default;
        var id = rows.GetString(0);
        var tracks = rows.IsDBNull(1) ? null : rows.GetString(1);
        if (rows.Read() || !long.TryParse(id, out var parsed) || parsed <= 0) return default;
        if (tracks is null) return (id, null);
        using var snapshot = JsonDocument.Parse(tracks);
        return (id, ParseSongIds(snapshot.RootElement));
    }

    private static HashSet<long>? ParseIndex(string json, string playlistId)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("trackIds", out var tracks) || tracks.ValueKind != JsonValueKind.Array) return null;
        if (root.TryGetProperty("id", out var owner) &&
            (!TryReadId(owner, out var actual) || !long.TryParse(playlistId, out var expected) || actual != expected)) return null;
        var result = ParseSongIds(tracks);
        if (root.TryGetProperty("trackCount", out var count) &&
            (count.ValueKind != JsonValueKind.Number || !count.TryGetInt32(out var expectedCount) || result?.Count != expectedCount)) return null;
        return result;
    }

    private static HashSet<long>? ParseSongIds(JsonElement tracks)
    {
        if (tracks.ValueKind != JsonValueKind.Array) return null;
        var result = new HashSet<long>();
        foreach (var item in tracks.EnumerateArray())
        {
            var id = item;
            if (item.ValueKind == JsonValueKind.Object && !item.TryGetProperty("id", out id)) return null;
            if (!TryReadId(id, out var value) || !result.Add(value)) return null;
        }
        return result;
    }

    private static bool TryReadId(JsonElement value, out long id)
    {
        id = 0;
        return (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out id) ||
                value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), out id)) && id > 0;
    }
}
