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
        Assert.Equal(FavoriteStatus.NotLiked, index.Read(42, default).Status);

        Execute(database, "INSERT INTO CloudList_10 VALUES (42, 42, 80);");
        Assert.Equal(FavoriteStatus.Liked, index.Read(42, default, TimeSpan.Zero).Status);
        Execute(database, "DELETE FROM CloudList_10 WHERE MixSongID = 42;");
        Assert.Equal(FavoriteStatus.NotLiked, index.Read(42, default, TimeSpan.Zero).Status);

        WriteAccount("99");
        Assert.Equal(new KugouFavoriteReading(99, FavoriteStatus.Liked), index.Read(42, default));
    }

    [Fact]
    public void MissingAccountAmbiguousListAndDamagedDatabaseAreUnknown()
    {
        var index = new KugouFavoriteIndex(_profile);
        Assert.Equal(FavoriteStatus.Unknown, index.Read(42, default).Status);
        WriteAccount("54");
        Assert.Equal(FavoriteStatus.Unknown, index.Read(42, default).Status);
        using (var database = CreateDatabase())
        {
            Execute(database, "INSERT INTO CloudListTable VALUES (10, 54, 1, 1, '我喜欢');");
            Assert.Equal(FavoriteStatus.Unknown, index.Read(42, default).Status);
            Execute(database, """
                CREATE TABLE CloudList_10 (MixSongID INTEGER);
                INSERT INTO CloudListTable VALUES (11, 54, 1, 1, '我喜欢');
                """);
            Assert.Equal(FavoriteStatus.Unknown, index.Read(42, default).Status);
        }

        File.WriteAllBytes(Path.Combine(_profile, "playlistV3.db"), new byte[1024]);
        Assert.Equal(FavoriteStatus.Unknown, index.Read(42, default).Status);
    }

    [Fact]
    public void CachesTheWholeListAndRefreshesExternalChangesEvenWithUnchangedFileMetadata()
    {
        WriteAccount("54");
        using (var database = CreateDatabase())
        {
            Execute(database, """
                INSERT INTO CloudListTable VALUES (10, 54, 1, 1, '我喜欢');
                CREATE TABLE CloudList_10 (MixSongID INTEGER);
                INSERT INTO CloudList_10 VALUES (42), (4294967295);
                """);
        }
        var clock = new FakeClock();
        var index = new KugouFavoriteIndex(_profile, clock);
        Assert.False(index.TryPeek(42, out _));
        Assert.Equal(FavoriteStatus.Liked, index.Read(42, default).Status);
        Assert.True(index.TryPeek(uint.MaxValue, out var otherSong));
        Assert.Equal(new KugouFavoriteReading(54, FavoriteStatus.Liked), otherSong);
        Assert.True(index.TryPeek(43, out var absent));
        Assert.Equal(FavoriteStatus.NotLiked, absent.Status);

        var databasePath = Path.Combine(_profile, "playlistV3.db");
        var size = new FileInfo(databasePath).Length;
        var lastWrite = File.GetLastWriteTimeUtc(databasePath);
        using (var database = OpenDatabase())
        {
            Execute(database, "UPDATE CloudList_10 SET MixSongID = 43 WHERE MixSongID = 42;");
        }
        File.SetLastWriteTimeUtc(databasePath, lastWrite);
        Assert.Equal(size, new FileInfo(databasePath).Length);
        Assert.Equal(FavoriteStatus.Liked, index.Read(42, default).Status);

        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(FavoriteStatus.NotLiked, index.Read(42, default).Status);
        Assert.True(index.TryPeek(43, out var refreshed));
        Assert.Equal(FavoriteStatus.Liked, refreshed.Status);

        using (var database = OpenDatabase())
        {
            Execute(database, "UPDATE CloudList_10 SET MixSongID = 42 WHERE MixSongID = 43;");
        }
        File.SetLastWriteTimeUtc(databasePath, lastWrite);
        Assert.Equal(FavoriteStatus.NotLiked, index.Read(42, default).Status);
        Assert.Equal(FavoriteStatus.Liked, index.Read(42, default, TimeSpan.Zero).Status);
    }

    [Fact]
    public void DiscardsTheOldAccountAndClearsACachedResultWhenTheDatabaseIsUnreadable()
    {
        WriteAccount("54");
        using (var database = CreateDatabase())
        {
            Execute(database, """
                INSERT INTO CloudListTable VALUES (10, 54, 1, 1, '我喜欢'), (20, 99, 1, 1, '我喜欢');
                CREATE TABLE CloudList_10 (MixSongID INTEGER);
                INSERT INTO CloudList_10 VALUES (42);
                CREATE TABLE CloudList_20 (MixSongID INTEGER);
                """);
        }
        var index = new KugouFavoriteIndex(_profile);
        Assert.Equal(new KugouFavoriteReading(54, FavoriteStatus.Liked), index.Read(42, default));

        var settingsPath = Path.Combine(_profile, "KuGou.ini");
        var lastWrite = File.GetLastWriteTimeUtc(settingsPath);
        WriteAccount("99");
        File.SetLastWriteTimeUtc(settingsPath, lastWrite);
        Assert.Equal(new KugouFavoriteReading(99, FavoriteStatus.NotLiked), index.Read(42, default, TimeSpan.Zero));
        Assert.True(index.TryPeek(42, out var cache));
        Assert.Equal(new KugouFavoriteReading(99, FavoriteStatus.NotLiked), cache);

        File.WriteAllBytes(Path.Combine(_profile, "playlistV3.db"), new byte[1024]);
        Assert.Equal(FavoriteStatus.Unknown, index.Read(42, default).Status);
        Assert.False(index.TryPeek(42, out _));
    }

    private void WriteAccount(string value) => File.WriteAllText(Path.Combine(_profile, "KuGou.ini"),
        $"[PreviousSection]\nLastUserId=77\n[Collect]\nLastUserId={value}\n", Encoding.Unicode);

    private SqliteConnection CreateDatabase()
    {
        var connection = OpenDatabase();
        Execute(connection, """
            CREATE TABLE CloudListTable (CloudListID INTEGER, UserID INTEGER, CloudListType INTEGER, ServerListType INTEGER, CloudListName TEXT);
            """);
        return connection;
    }

    private SqliteConnection OpenDatabase()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_profile, "playlistV3.db"),
            Pooling = false
        }.ToString());
        connection.Open();
        return connection;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public void Dispose() => Directory.Delete(_profile, recursive: true);

    private sealed class FakeClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        internal void Advance(TimeSpan amount) => _ticks += amount.Ticks;
    }
}
