using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TaskbarLyrics.Core.Models;

namespace TaskbarLyrics.App;

internal readonly record struct QqMusicFavoriteObservation(long Account, long SongId, FavoriteStatus Status);

internal sealed class QqMusicPlaylistIndex(string databasePath, TimeProvider? timeProvider = null)
{
    private static readonly char[] ArtistSeparators = ['/', ',', '，', '、'];
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(5);
    private readonly object _gate = new();
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private CachedPlaylist? _cached;

    internal static QqMusicPlaylistIndex CreateDefault() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tencent", "QQMusic", "qmlist64.db"));

    internal QqMusicFavoriteObservation? TryPeek(TrackInfo track) => Volatile.Read(ref _cached)?.Lookup(track);

    internal QqMusicFavoriteObservation? ReadForNativeTrack(TrackInfo track, long? verifiedNativeId,
        TimeSpan? maximumVerificationAge, CancellationToken cancellationToken) =>
        verifiedNativeId is > 0 ? Read(track, cancellationToken, maximumVerificationAge, verifiedNativeId) : null;

    internal QqMusicFavoriteObservation? Read(TrackInfo track, CancellationToken cancellationToken, TimeSpan? maximumVerificationAge = null,
        long? verifiedNativeId = null)
    {
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (ReadCommittedStamp() is not { } stamp) return ForgetPlaylist();
                var prior = _cached;
                var reusable = prior is not null && prior.Stamp == stamp &&
                    _clock.GetElapsedTime(prior.VerifiedAt) < (maximumVerificationAge ?? RefreshInterval) ? prior : null;
                if (reusable?.Lookup(track, verifiedNativeId) is { } hit) return hit;

                var result = ReadLocalIndex<(FavoriteIds Favorites, QqMusicFavoriteObservation? Observation)>(
                    connection =>
                    {
                        var favorites = reusable?.Favorites ?? ReadFavoriteIds(connection, cancellationToken);
                        return favorites is null ? null : (favorites, favorites.LookupNative(verifiedNativeId) ??
                            ReadFavorite(connection, track, verifiedNativeId, favorites, cancellationToken));
                    }, cancellationToken);
                if (result is not { } read || ReadCommittedStamp() != stamp) return ForgetPlaylist();

                cancellationToken.ThrowIfCancellationRequested();
                Volatile.Write(ref _cached, new CachedPlaylist(stamp, reusable?.VerifiedAt ?? _clock.GetTimestamp(),
                    read.Favorites, track, verifiedNativeId, read.Observation));
                return read.Observation;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
            {
                return ForgetPlaylist();
            }
        }
    }

    private T? ReadLocalIndex<T>(Func<SqliteConnection, T?> query, CancellationToken token) where T : struct =>
        PlayerPlaylistSnapshot.Read(databasePath, QqMusicPlaylistDatabase.TryDecode, query, token);

    internal PlaybackQueue? ReadQueue(CancellationToken token)
    {
        if (ReadCommittedStamp() is not { } stamp) return null;
        var queue = ReadLocalIndex<PlaybackQueue>(db => PlaybackQueueReader.FromQq(db, token), token);
        return ReadCommittedStamp() == stamp ? queue : null;
    }

    private QqMusicFavoriteObservation? ForgetPlaylist()
    {
        Volatile.Write(ref _cached, null);
        return null;
    }

    private FileStamp? ReadCommittedStamp()
    {
        var file = new FileInfo(databasePath);
        if (!file.Exists || HasPendingPages(databasePath + "-journal") || HasPendingPages(databasePath + "-wal")) return null;
        return new(file.LastWriteTimeUtc, file.CreationTimeUtc, file.Length);
    }

    private static bool HasPendingPages(string path)
    {
        var file = new FileInfo(path);
        return file.Exists && file.Length != 0;
    }

    private static FavoriteIds? ReadFavoriteIds(SqliteConnection connection, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Cat_nUser, Cat_textSongs FROM Cat
            WHERE Cat_nCatID = 1 AND Cat_nType = 0
              AND Cat_strCatName IN ('我喜欢', '我喜歡', '我喜欢的音乐', '我喜歡的音樂', '我喜欢的歌曲', '我喜歡的歌曲')
            """;

        long account;
        HashSet<long> favorites;
        using (var rows = command.ExecuteReader())
        {
            if (!rows.Read() || rows.GetValue(0) is not long owner || owner <= 0 ||
                rows.GetValue(1) is not string items || rows.Read() ||
                ParseFavoriteIds(items.AsSpan(), cancellationToken) is not { } parsed) return null;

            account = owner;
            favorites = parsed;
        }

        var webIds = new HashSet<long>();
        var mappedLocalIds = new HashSet<long>();
        if (favorites.Count > 0)
        {
            command.CommandText = """
                SELECT dwSigID, nWebID FROM SongInfo
                WHERE bySongType = 1 AND typeof(nWebID) = 'integer' AND nWebID > 0
                  AND dwSigID IN (SELECT value FROM json_each($favorites))
                """;
            command.Parameters.AddWithValue("$favorites", JsonSerializer.Serialize(favorites));
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                mappedLocalIds.Add(rows.GetInt64(0));
                webIds.Add(rows.GetInt64(1));
            }
        }
        return new(account, favorites, webIds, mappedLocalIds.Count == favorites.Count);
    }

    private static QqMusicFavoriteObservation? ReadFavorite(SqliteConnection connection, TrackInfo track,
        long? verifiedNativeId, FavoriteIds favorites, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT dwSigID, nWebID, wcsAuthor, wcsAlbum, nDuration FROM SongInfo
            WHERE bySongType = 1 AND nWebID > 0 AND
            """;
        if (verifiedNativeId is { } songId)
        {
            if (songId <= 0) return null;
            command.CommandText += " nWebID = $songId";
            command.Parameters.AddWithValue("$songId", songId);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(track.Title) || string.IsNullOrWhiteSpace(track.Artist)) return null;
            command.CommandText += " trim(wcsTitle) = $title COLLATE NOCASE";
            command.Parameters.AddWithValue("$title", track.Title.Trim());
        }

        long? resolvedId = null;
        var liked = false;
        using var songs = command.ExecuteReader();
        while (songs.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (verifiedNativeId is null && !MatchesMetadata(track, songs)) continue;
            if (songs.GetValue(0) is not long localId || localId <= 0 || songs.GetValue(1) is not long webId)
                return null;
            if (resolvedId is { } prior && prior != webId) return null;
            resolvedId = webId;
            liked |= favorites.LocalIds.Contains(localId);
        }

        return resolvedId is { } id ? new(favorites.Account, id, liked ? FavoriteStatus.Liked : FavoriteStatus.NotLiked) : null;
    }

    private static HashSet<long>? ParseFavoriteIds(ReadOnlySpan<char> items, CancellationToken cancellationToken)
    {
        var result = new HashSet<long>();
        if (items.IsEmpty) return result;

        foreach (var range in items.Split(','))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!long.TryParse(items[range].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
                return null;
            result.Add(id);
        }
        return result;
    }

    private static bool MatchesMetadata(TrackInfo track, SqliteDataReader row)
    {
        if (row.GetValue(2) is not string artist || !ArtistsMatch(track.Artist, artist)) return false;
        if (!string.IsNullOrWhiteSpace(track.Album) &&
            (row.GetValue(3) is not string album || !track.Album.Trim().Equals(album.Trim(), StringComparison.OrdinalIgnoreCase)))
            return false;

        return track.Duration <= TimeSpan.Zero ||
            (row.GetValue(4) is long seconds && seconds > 0 && Math.Abs(track.Duration.TotalSeconds - seconds) <= 2);
    }

    internal static bool ArtistsMatch(string? expected, string? candidate) =>
        NormalizeArtists(expected).SequenceEqual(NormalizeArtists(candidate), StringComparer.OrdinalIgnoreCase);

    private static string[] NormalizeArtists(string? artist) =>
        artist?.Split(ArtistSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    private sealed record FavoriteIds(long Account, HashSet<long> LocalIds, HashSet<long> WebIds, bool HasCompleteWebIds)
    {
        internal QqMusicFavoriteObservation? LookupNative(long? nativeId)
        {
            if (nativeId is not { } id || id <= 0) return null;
            if (WebIds.Contains(id)) return new(Account, id, FavoriteStatus.Liked);
            return HasCompleteWebIds ? new(Account, id, FavoriteStatus.NotLiked) : null;
        }
    }

    // Published sets are immutable after construction.
    private sealed record CachedPlaylist(FileStamp Stamp, long VerifiedAt, FavoriteIds Favorites,
        TrackInfo LastTrack, long? LastNativeId, QqMusicFavoriteObservation? LastObservation)
    {
        internal QqMusicFavoriteObservation? Lookup(TrackInfo track, long? verifiedNativeId = null) =>
            Favorites.LookupNative(verifiedNativeId) ??
            (LastTrack == track && LastNativeId == verifiedNativeId ? LastObservation : null);
    }

    private readonly record struct FileStamp(DateTime LastWriteTime, DateTime CreationTime, long Length);
}
