using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using TaskbarLyrics.Core.Models;

namespace TaskbarLyrics.App;

internal readonly record struct QqMusicFavoriteObservation(long Account, long SongId, FavoriteStatus Status);

internal sealed class QqMusicPlaylistIndex(string databasePath)
{
    private static readonly char[] ArtistSeparators = ['/', ',', '，', '、'];
    private readonly object _gate = new();
    private (FileStamp Stamp, TrackInfo Track, QqMusicFavoriteObservation Observation)? _lastRead;

    internal static QqMusicPlaylistIndex CreateDefault() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tencent", "QQMusic", "qmlist64.db"));

    internal QqMusicFavoriteObservation? Read(TrackInfo track, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (ReadCommittedStamp() is not { } stamp) return null;
                if (_lastRead is { } prior && prior.Stamp == stamp && prior.Track == track) return prior.Observation;

                var result = PlayerPlaylistSnapshot.Read<QqMusicFavoriteObservation>(databasePath, QqMusicPlaylistDatabase.TryDecode,
                    connection => ReadFavorite(connection, track, cancellationToken), cancellationToken);
                if (result is not { } observation || ReadCommittedStamp() != stamp) return null;

                _lastRead = (stamp, track, observation);
                return observation;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
            {
                return null;
            }
        }
    }

    private FileStamp? ReadCommittedStamp()
    {
        var file = new FileInfo(databasePath);
        if (!file.Exists || HasPendingPages(databasePath + "-journal") || HasPendingPages(databasePath + "-wal")) return null;
        return new(file.LastWriteTimeUtc, file.Length);
    }

    private static bool HasPendingPages(string path)
    {
        var file = new FileInfo(path);
        return file.Exists && file.Length != 0;
    }

    private static QqMusicFavoriteObservation? ReadFavorite(SqliteConnection connection, TrackInfo track,
        CancellationToken cancellationToken)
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

        var hasSongId = !string.IsNullOrWhiteSpace(track.SongId);
        command.CommandText = """
            SELECT dwSigID, nWebID, wcsAuthor, wcsAlbum, nDuration FROM SongInfo
            WHERE bySongType = 1 AND nWebID > 0 AND
            """;
        if (hasSongId)
        {
            if (!long.TryParse(track.SongId, NumberStyles.None, CultureInfo.InvariantCulture, out var songId) || songId <= 0)
                return null;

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
            if (!hasSongId && !MatchesMetadata(track, songs)) continue;
            if (songs.GetValue(0) is not long localId || localId <= 0 || songs.GetValue(1) is not long webId)
                return null;
            if (resolvedId is { } prior && prior != webId) return null;
            resolvedId = webId;
            liked |= favorites.Contains(localId);
        }

        return resolvedId is { } id ? new(account, id, liked ? FavoriteStatus.Liked : FavoriteStatus.NotLiked) : null;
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

    private readonly record struct FileStamp(DateTime LastWriteTime, long Length);
}
