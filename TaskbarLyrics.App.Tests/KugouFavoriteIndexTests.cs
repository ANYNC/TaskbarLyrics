using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class KugouFavoriteIndexTests : IDisposable
{
    private readonly string _profile = Directory.CreateTempSubdirectory("kugou-favorite-").FullName;

    [Fact]
    public void MatchesOnlyTheCurrentAccountsMyLikesMixSongId()
    {
        WriteAccount("54");
        using var database = CreateDatabase();
        Execute(database, """
            INSERT INTO CloudListTable VALUES (10, 54, 1, 1, '我喜欢'), (11, 54, 0, 1, '其他歌单'), (20, 99, 1, 1, '我喜欢');
            CREATE TABLE CloudList_10 (MixSongID INTEGER, TrueMixSongID INTEGER, SongID INTEGER);
            INSERT INTO CloudList_10 VALUES (0, 42, 42);
            CREATE TABLE CloudList_11 (MixSongID INTEGER);
            INSERT INTO CloudList_11 VALUES (42);
            CREATE TABLE CloudList_20 (MixSongID INTEGER);
            INSERT INTO CloudList_20 VALUES (42);
            """);
        var index = new KugouFavoriteIndex(_profile);
        Assert.Equal(FavoriteStatus.NotLiked, index.Read(42, default));

        Execute(database, "INSERT INTO CloudList_10 VALUES (42, 42, 80);");
        Assert.Equal(FavoriteStatus.Liked, index.Read(42, default));
        Execute(database, "DELETE FROM CloudList_10 WHERE MixSongID = 42;");
        Assert.Equal(FavoriteStatus.NotLiked, index.Read(42, default));

        WriteAccount("99");
        Assert.Equal(FavoriteStatus.Liked, index.Read(42, default));
    }

    [Fact]
    public void MissingAccountAmbiguousListAndDamagedDatabaseAreUnknown()
    {
        var index = new KugouFavoriteIndex(_profile);
        Assert.Equal(FavoriteStatus.Unknown, index.Read(42, default));
        WriteAccount("54");
        Assert.Equal(FavoriteStatus.Unknown, index.Read(42, default));
        using (var database = CreateDatabase())
        {
            Execute(database, "INSERT INTO CloudListTable VALUES (10, 54, 1, 1, '我喜欢');");
            Assert.Equal(FavoriteStatus.Unknown, index.Read(42, default));
            Execute(database, """
                CREATE TABLE CloudList_10 (MixSongID INTEGER);
                INSERT INTO CloudListTable VALUES (11, 54, 1, 1, '我喜欢');
                """);
            Assert.Equal(FavoriteStatus.Unknown, index.Read(42, default));
        }

        File.WriteAllBytes(Path.Combine(_profile, "playlistV3.db"), new byte[1024]);
        Assert.Equal(FavoriteStatus.Unknown, index.Read(42, default));
    }

    private void WriteAccount(string value) => File.WriteAllText(Path.Combine(_profile, "KuGou.ini"),
        $"[PreviousSection]\nLastUserId=77\n[Collect]\nLastUserId={value}\n", Encoding.Unicode);

    private SqliteConnection CreateDatabase()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_profile, "playlistV3.db"),
            Pooling = false
        }.ToString());
        connection.Open();
        Execute(connection, """
            CREATE TABLE CloudListTable (CloudListID INTEGER, UserID INTEGER, CloudListType INTEGER, ServerListType INTEGER, CloudListName TEXT);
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
