using System.IO;
using Microsoft.Data.Sqlite;
using TaskbarLyrics.Core.Models;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class QqMusicFavoriteReaderTests : IDisposable
{
    private const long SongId = 8_822_205_819;
    private readonly string _profile = Directory.CreateTempSubdirectory("qqmusic-favorites-").FullName;
    private static readonly TrackInfo Track = new("id", "Song", "Artist / Guest", "Album", "QQMusic", TimeSpan.FromSeconds(251));

    [Fact]
    public void ResolvesTheLocalPlaylistIdToTheFullSongIdAndRechecksRewrites()
    {
        using var database = CreateDatabase();
        Execute(database, """
            INSERT INTO Cat VALUES (7, '我喜欢', 1, 0, '1792');
            INSERT INTO SongInfo VALUES (1792, 8822205819, 1, 'Song', 'Artist, Guest', 'Album', 251);
            """);
        var index = new QqMusicPlaylistIndex(Path.Combine(_profile, "qmlist64.db"));
        var liked = Assert.IsType<QqMusicFavoriteObservation>(index.Read(Track, default));
        Assert.Equal(SongId, liked.SongId);
        Assert.Equal(FavoriteStatus.Liked, liked.Status);

        Execute(database, "UPDATE Cat SET Cat_textSongs = ''; UPDATE SongInfo SET wcsAlbum = 'Album' WHERE dwSigID = 1792;");
        File.SetLastWriteTimeUtc(Path.Combine(_profile, "qmlist64.db"), DateTime.UtcNow.AddSeconds(2));
        Assert.Equal(FavoriteStatus.NotLiked, index.Read(Track, default)?.Status);
    }

    [Fact]
    public void CurrentTrackLookupRequiresNativeIdEvenWhenTheCatalogMatchIsCached()
    {
        using var database = CreateDatabase();
        Execute(database, """
            INSERT INTO Cat VALUES (7, '我喜欢', 1, 0, '1792');
            INSERT INTO SongInfo VALUES (1792, 8822205819, 1, 'Song', 'Artist, Guest', 'Album', 251);
            """);
        var index = new QqMusicPlaylistIndex(Path.Combine(_profile, "qmlist64.db"));
        var liked = new QqMusicFavoriteObservation(7, SongId, FavoriteStatus.Liked);

        Assert.Equal(liked, index.Read(Track, default));
        Assert.Null(index.ReadForNativeTrack(Track, null, maximumVerificationAge: null, default));
        Assert.Equal(liked, index.ReadForNativeTrack(Track, SongId, maximumVerificationAge: null, default));
    }

    [Fact]
    public void OnlyTheVerifiedNativeIdDisambiguatesDifferentCatalogVersions()
    {
        using var database = CreateDatabase();
        Execute(database, """
            INSERT INTO Cat VALUES (7, '我喜欢', 1, 0, '1792');
            INSERT INTO SongInfo VALUES (1792, 8822205819, 1, 'Song', 'Artist, Guest', 'Album', 251);
            INSERT INTO SongInfo VALUES (1793, 8822205820, 1, 'Song', 'Artist, Guest', 'Other album', 251);
            INSERT INTO SongInfo VALUES (1794, 8822205821, 1, 'Song', 'Artist, Guest', 'Album', 253);
            """);
        var index = new QqMusicPlaylistIndex(Path.Combine(_profile, "qmlist64.db"));
        var conflictingTag = Track with { SongId = "8822205821" };

        Assert.Null(index.Read(conflictingTag, default));
        Assert.Equal(FavoriteStatus.NotLiked, index.Read(Track with { Album = "Other album" }, default)?.Status);
        Assert.Equal(new QqMusicFavoriteObservation(7, SongId, FavoriteStatus.Liked),
            index.Read(conflictingTag, default, verifiedNativeId: SongId));
    }

    [Fact]
    public void CachedFavoriteIdsCanConfirmAnotherNativeSongAndRefreshAfterAccountChange()
    {
        using var database = CreateDatabase();
        Execute(database, """
            INSERT INTO Cat VALUES (7, '我喜欢', 1, 0, '1792,1793');
            INSERT INTO SongInfo VALUES (1792, 8822205819, 1, 'Song', 'Artist, Guest', 'Album', 251);
            INSERT INTO SongInfo VALUES (1793, 8822205820, 1, 'Other', 'Artist', 'Album', 240);
            INSERT INTO SongInfo VALUES (1794, 8822205821, 1, 'Third', 'Artist', 'Album', 240);
            """);
        var path = Path.Combine(_profile, "qmlist64.db");
        var index = new QqMusicPlaylistIndex(path);
        var other = Track with { Title = "Other" };
        var third = Track with { Title = "Third" };
        const long otherId = 8_822_205_820;
        const long thirdId = 8_822_205_821;

        Assert.Null(index.TryPeek(other));
        Assert.Equal(FavoriteStatus.Liked, index.Read(Track, default)?.Status);
        Assert.Equal(new QqMusicFavoriteObservation(7, otherId, FavoriteStatus.Liked),
            index.Read(other, default, verifiedNativeId: otherId));
        Assert.Null(index.TryPeek(other));
        Assert.Equal(FavoriteStatus.NotLiked, index.Read(third, default, verifiedNativeId: thirdId)?.Status);
        Assert.Null(index.TryPeek(third));

        var timestamp = File.GetLastWriteTimeUtc(path);
        Execute(database, "UPDATE Cat SET Cat_nUser = 8, Cat_textSongs = '1792';");
        File.SetLastWriteTimeUtc(path, timestamp);
        Assert.Equal(new QqMusicFavoriteObservation(8, otherId, FavoriteStatus.NotLiked),
            index.Read(other, default, TimeSpan.Zero, verifiedNativeId: otherId));
        Assert.Equal(new QqMusicFavoriteObservation(8, otherId, FavoriteStatus.NotLiked),
            index.Read(other, default, verifiedNativeId: otherId));
    }

    [Fact]
    public void VerifiedNativeIdUsesTheFavoriteListWithoutMatchingCatalogMetadata()
    {
        using var database = CreateDatabase();
        Execute(database, """
            INSERT INTO Cat VALUES (7, '我喜欢', 1, 0, '1792');
            INSERT INTO SongInfo VALUES (1792, 8822205819, 1, 'Another title', 'Another artist', 'Another album', 240);
            """);
        var index = new QqMusicPlaylistIndex(Path.Combine(_profile, "qmlist64.db"));

        Assert.Null(index.Read(Track, default));
        Assert.Equal(new QqMusicFavoriteObservation(7, SongId, FavoriteStatus.Liked),
            index.Read(Track, default, verifiedNativeId: SongId));
        Assert.Equal(new QqMusicFavoriteObservation(7, SongId + 1, FavoriteStatus.NotLiked),
            index.Read(Track, default, verifiedNativeId: SongId + 1));
        Assert.Null(index.TryPeek(Track));
    }

    [Fact]
    public void IncompleteNativeIdListCannotConfirmAnUnmappedSongIsNotLiked()
    {
        using var database = CreateDatabase();
        Execute(database, """
            INSERT INTO Cat VALUES (7, '我喜欢', 1, 0, '1792,1793');
            INSERT INTO SongInfo VALUES (1792, 8822205819, 1, 'Song', 'Artist, Guest', 'Album', 251);
            INSERT INTO SongInfo VALUES (1794, 8822205821, 1, 'Other song', 'Artist', 'Album', 251);
            """);
        var index = new QqMusicPlaylistIndex(Path.Combine(_profile, "qmlist64.db"));

        Assert.Equal(FavoriteStatus.Liked, index.Read(Track, default, verifiedNativeId: SongId)?.Status);
        Assert.Null(index.Read(Track, default, verifiedNativeId: SongId + 1));
        Assert.Equal(FavoriteStatus.NotLiked, index.Read(Track, default, verifiedNativeId: SongId + 2)?.Status);
    }

    [Theory]
    [InlineData(SongId, SongId + 1, SongId, true, SongId)]
    [InlineData(SongId, SongId + 1, SongId + 1, true, null)]
    [InlineData(SongId, 0L, SongId, false, SongId)]
    [InlineData(0L, SongId, SongId, true, SongId)]
    [InlineData(0L, SongId, SongId + 1, true, null)]
    [InlineData(0L, SongId, SongId, false, null)]
    [InlineData(0L, 0L, 0L, true, null)]
    public void NativeSongMustMatchTheLowBitsAndUseRestoreOnlyWhenEligible(
        long playing, long restored, long lowBitsOf, bool canUseRestoredId, long? expected)
    {
        Assert.Equal(expected, QqMusicCurrentSongReader.SelectSongId(playing, restored, unchecked((uint)lowBitsOf), canUseRestoredId));
    }

    [Theory]
    [InlineData("INSERT INTO Cat VALUES (8, '我喜欢', 1, 0, '1792');")]
    [InlineData("UPDATE Cat SET Cat_textSongs = 'broken';")]
    [InlineData("UPDATE Cat SET Cat_textSongs = NULL;")]
    [InlineData("DELETE FROM Cat;")]
    public void DoesNotReturnAStatusWhenTheFavoriteListCannotBeConfirmed(string change)
    {
        using var database = CreateDatabase();
        Execute(database, """
            INSERT INTO Cat VALUES (7, '我喜欢', 1, 0, '1792');
            INSERT INTO SongInfo VALUES (1792, 8822205819, 1, 'Song', 'Artist, Guest', 'Album', 251);
            """);
        Execute(database, change);
        var index = new QqMusicPlaylistIndex(Path.Combine(_profile, "qmlist64.db"));

        Assert.Null(index.Read(Track, default));
    }

    [Fact]
    public void DoesNotReuseAReadWhileThePlaylistHasPendingPages()
    {
        using var database = CreateDatabase();
        Execute(database, """
            INSERT INTO Cat VALUES (7, '我喜欢', 1, 0, '1792');
            INSERT INTO SongInfo VALUES (1792, 8822205819, 1, 'Song', 'Artist, Guest', 'Album', 251);
            """);
        var path = Path.Combine(_profile, "qmlist64.db");
        var index = new QqMusicPlaylistIndex(path);
        Assert.Equal(FavoriteStatus.Liked, index.Read(Track, default)?.Status);

        File.WriteAllBytes(path + "-wal", [1]);
        Assert.Null(index.Read(Track, default));
        Assert.Null(index.TryPeek(Track));
    }

    [Fact]
    public void PlaybackQueueSharesTheDatabaseButMaintainsSeparateLifetimeAndChecksPendingPages()
    {
        using var database = CreateDatabase();
        Execute(database, """
            INSERT INTO Cat VALUES (7, '我喜欢', 1, 0, '1792'), (7, '播放队列', 985, 0, '1793,1792,1793');
            INSERT INTO SongInfo VALUES (1792, 8822205819, 1, 'Song', 'Artist, Guest', 'Album', 251);
            INSERT INTO SongInfo VALUES (1793, 8822205820, 1, 'Other', 'Artist', 'Album', 240);
            """);
        var path = Path.Combine(_profile, "qmlist64.db");
        var index = new QqMusicPlaylistIndex(path);
        Assert.Equal(FavoriteStatus.Liked, index.Read(Track, default)?.Status);
        var reader = index.CreateQueueReader();
        var original = reader.Read(default)!.Value;
        Assert.Equal(["Other", "Song", "Other"], original.Songs.Select(s => s.Title));
        Assert.Same(original.Songs, reader.Read(default)!.Value.Songs);
        Assert.NotSame(original.Songs, index.CreateQueueReader().Read(default)!.Value.Songs);
        Assert.Equal(FavoriteStatus.Liked, index.TryPeek(Track)?.Status);
        File.WriteAllBytes(path + "-wal", [1]);
        Assert.Null(reader.Read(default));
        File.Delete(path + "-wal");
        Assert.NotSame(original.Songs, reader.Read(default)!.Value.Songs);
        Execute(database, "UPDATE Cat SET Cat_textSongs = '1792' WHERE Cat_nCatID = 985;");
        Assert.Equal("Song", Assert.Single(reader.Read(default, force: true)!.Value.Songs).Title);
    }

    private SqliteConnection CreateDatabase()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_profile, "qmlist64.db"),
            Pooling = false
        }.ToString());
        connection.Open();
        Execute(connection, """
            CREATE TABLE Cat (Cat_nUser INTEGER, Cat_strCatName TEXT, Cat_nCatID INTEGER, Cat_nType INTEGER, Cat_textSongs TEXT);
            CREATE TABLE SongInfo (dwSigID INTEGER PRIMARY KEY, nWebID INTEGER, bySongType INTEGER,
                wcsTitle TEXT, wcsAuthor TEXT, wcsAlbum TEXT, nDuration INTEGER);
            """);
        return connection;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public void Dispose() => Directory.Delete(_profile, recursive: true);
}
