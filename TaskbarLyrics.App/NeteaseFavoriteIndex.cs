using System.Buffers.Binary;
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
    private DateTimeOffset _nextLocate;
    private int _locateFailureCount;
    private DateTime? _databaseCreatedUtc;
    private uint? _lastChangeCounter;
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
        uint? headerChangeCounter = null;
        if (!locating && _playlistId is not null && _indexedSongs is not null &&
            TryReadNonWalChangeCounter(out var currentChangeCounter))
        {
            if (_lastChangeCounter == currentChangeCounter)
                return EvaluateSongStatus(songId);
            headerChangeCounter = currentChangeCounter;
        }
        else if (TryReadNonWalChangeCounter(out var preReadChangeCounter))
        {
            headerChangeCounter = preReadChangeCounter;
        }

        try
        {
            using var db = new SqliteConnection(_connectionString);
            db.Open();
            if (locating)
            {
                var playlist = LocatePlaylist(db);
                if (playlist.Id != _playlistId) ForgetIndex();
                _playlistId = playlist.Id;
                _snapshotSongs = playlist.Songs;
                _locateFailureCount = 0;
                _nextLocate = _clock.GetUtcNow().AddSeconds(_playlistId is null ? 5 : 30);
                locating = false;
            }
            if (_playlistId is null) return FavoriteStatus.Unknown;

            using var read = db.CreateCommand();
            read.CommandText = "SELECT jsonStr FROM playlistTrackIds WHERE id = $id LIMIT 2";
            read.Parameters.AddWithValue("$id", _playlistId);
            using var row = read.ExecuteReader();
            if (!row.Read() || row.IsDBNull(0))
            {
                _lastChangeCounter = null;
                return FavoriteStatus.Unknown;
            }
            var json = row.GetString(0);
            if (row.Read())
            {
                _lastChangeCounter = null;
                return FavoriteStatus.Unknown;
            }
            if (json != _lastIndexJson)
            {
                _lastIndexJson = json;
                var previous = _indexedSongs;
                _indexedSongs = null;
                _indexedSongs = ParseIndex(json, _playlistId);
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
                _lastChangeCounter = null;
                Volatile.Write(ref _cachedLookup, null);
                return FavoriteStatus.Unknown;
            }
            Volatile.Write(ref _cachedLookup, new CachedLookup(_indexedSongs, _snapshotSongs, _observedRemovals));
            _lastChangeCounter = headerChangeCounter is { } pre &&
                TryReadNonWalChangeCounter(out var post) && pre == post ? post : null;
            return EvaluateSongStatus(songId);
        }
        catch (Exception ex) when (ex is SqliteException or JsonException or InvalidOperationException)
        {
            _lastChangeCounter = null;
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
        _lastChangeCounter = null;
        _lastIndexJson = null;
        _indexedSongs = null;
        _snapshotSongs = null;
        _observedRemovals = [];
        Volatile.Write(ref _cachedLookup, null);
        _nextLocate = default;
    }

    private sealed record CachedLookup(HashSet<long> IndexedSongs, HashSet<long>? SnapshotSongs, HashSet<long> ObservedRemovals);

    private static (string? Id, HashSet<long>? Songs) LocatePlaylist(SqliteConnection db)
    {
        using var locate = db.CreateCommand();
        locate.CommandText = """
            WITH details AS MATERIALIZED (
                SELECT rowid AS cacheRow, CASE WHEN json_valid(jsonStr) THEN json_extract(jsonStr, '$.cache') END AS payload
                FROM requestCache
                WHERE id LIKE '%playlist%detail%' AND instr(jsonStr, 'specialType') > 0
            ), favorites AS MATERIALIZED (
                SELECT cacheRow, CAST(json_extract(payload, '$.playlist.id') AS TEXT) AS id,
                    json_extract(payload, '$.playlist.trackUpdateTime') AS trackUpdateTime,
                    json_extract(payload, '$.playlist.updateTime') AS updateTime
                FROM details
                WHERE CASE WHEN json_valid(payload) THEN json_extract(payload, '$.playlist.specialType') END = 5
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
