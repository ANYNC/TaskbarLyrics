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
    public void NativeIdDisambiguatesDifferentCatalogVersions()
    {
        using var database = CreateDatabase();
        Execute(database, """
            INSERT INTO Cat VALUES (7, '我喜欢', 1, 0, '1792');
            INSERT INTO SongInfo VALUES (1792, 8822205819, 1, 'Song', 'Artist, Guest', 'Album', 251);
            INSERT INTO SongInfo VALUES (1793, 8822205820, 1, 'Song', 'Artist, Guest', 'Other album', 251);
            INSERT INTO SongInfo VALUES (1794, 8822205821, 1, 'Song', 'Artist, Guest', 'Album', 253);
            """);
        var index = new QqMusicPlaylistIndex(Path.Combine(_profile, "qmlist64.db"));

        Assert.Null(index.Read(Track, default));
        Assert.Equal(FavoriteStatus.NotLiked, index.Read(Track with { Album = "Other album" }, default)?.Status);
        Assert.Equal(FavoriteStatus.Liked, index.Read(Track with { SongId = "8822205819" }, default)?.Status);
        Assert.Null(index.Read(Track with { SongId = "41" }, default));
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
