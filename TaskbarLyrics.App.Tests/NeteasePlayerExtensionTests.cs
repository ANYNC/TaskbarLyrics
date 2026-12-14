using System.IO;
using Microsoft.Data.Sqlite;
using TaskbarLyrics.Core.Models;
using Windows.Media;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class NeteasePlayerExtensionTests
{
    [Theory]
    [InlineData("Ctrl+Alt+L", 0x11, 0x12, 0x4C)]
    [InlineData("Shift+Ctrl+k", 0x11, 0x10, 0x4B)]
    public void FavoriteShortcutUsesConfiguredModifiersAndKey(string value, int first, int second, int key)
    {
        Assert.True(PlayerFavoriteShortcut.TryParse(value, out var binding));
        ushort[] expected = [(ushort)first, (ushort)second, (ushort)key];
        Assert.Equal(expected, PlayerFavoriteShortcutSender.FavoriteShortcutKeys(binding));
    }

    [Theory]
    [InlineData("shift+ctrl+k", "Ctrl+Shift+K")]
    [InlineData("alt+ctrl+pageup", "Ctrl+Alt+PageUp")]
    [InlineData("control+alt+shift+f12", "Ctrl+Alt+Shift+F12")]
    public void FavoriteShortcutFormatsCanonicalOrderAndCase(string raw, string expected)
    {
        Assert.True(PlayerFavoriteShortcut.TryParse(raw, out var binding));
        Assert.Equal(expected, PlayerFavoriteShortcut.Format(binding));
    }

    [Theory]
    [InlineData(0x21, true)]
    [InlineData(0x25, true)]
    [InlineData(0x2E, true)]
    [InlineData(0x4C, false)]
    [InlineData(0x74, false)]
    public void ExtendedKeyClassificationMatchesNavigationKeys(ushort virtualKey, bool expected)
    {
        Assert.Equal(expected, PlayerFavoriteShortcutSender.IsExtendedKey(virtualKey));
    }

    [Theory]
    [InlineData(true, 9)]
    [InlineData(false, 5)]
    public void ShowWindowCommandPreservesMaximizedWindowAndRestoresMinimizedWindow(bool isMinimized, int expectedCommand)
    {
        Assert.Equal(expectedCommand, NeteasePlayerExtension.GetShowWindowCommand(isMinimized));
    }

    [Fact]
    public void NeteaseTrackMatchNormalizesEmptyMetadataAndLowercaseSongIdPrefix()
    {
        var track = new TrackInfo("netease", "Solo Piano", "Unknown Artist", "", "Netease", TimeSpan.FromMinutes(2), "9988");
        Assert.True(NeteasePlayerExtensionAdapter.IsSameTrack("  Solo Piano ", "", ["ncm-9988"], track));
        Assert.False(NeteasePlayerExtensionAdapter.IsSameTrack("Solo Piano", "", ["NCM-1111"], track));
        Assert.Equal("9988", SmtcMusicSessionProvider.ExtractNeteaseSongId(["ncm-9988"]));
        Assert.Null(SmtcMusicSessionProvider.ExtractNeteaseSongId(["QQ-9988"]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("L")]
    [InlineData("Win+L")]
    public void FavoriteShortcutRejectsUnsupportedChords(string value)
    {
        Assert.False(PlayerFavoriteShortcut.TryParse(value, out _));
    }

    [Theory]
    [InlineData(MediaPlaybackAutoRepeatMode.None, false, PlaybackOrder.Sequential)]
    [InlineData(MediaPlaybackAutoRepeatMode.Track, false, PlaybackOrder.RepeatTrack)]
    [InlineData(MediaPlaybackAutoRepeatMode.List, false, PlaybackOrder.RepeatList)]
    [InlineData(MediaPlaybackAutoRepeatMode.List, true, PlaybackOrder.Shuffle)]
    [InlineData(null, false, null)]
    public void MediaSessionMapsTheReportedPlaybackMode(MediaPlaybackAutoRepeatMode? repeat, bool shuffle, PlaybackOrder? expected)
    {
        Assert.Equal(expected, SmtcMusicSessionProvider.GetPlaybackOrder(repeat, shuffle));
    }

    [Fact]
    public void ReadsLikeUnlikeAndLikeFromIndexWhilePlaylistDetailsStayUnchanged()
    {
        using var db = new FavoriteDatabase();
        Assert.False(db.Index.TryPeek(42, out _));
        Assert.Equal(FavoriteStatus.NotLiked, db.Index.Read(42));
        Assert.True(db.Index.TryPeek(43, out var cachedLiked));
        Assert.Equal(FavoriteStatus.Liked, cachedLiked);
        db.SetIndex("""{"id":8,"trackIds":[42,{"id":"43"}]}""");
        Assert.Equal(FavoriteStatus.Liked, db.Index.Read(42));
        Assert.Equal(FavoriteStatus.Liked, db.Index.Read(43));
        db.SetIndex("""{"id":8,"trackIds":[43]}""");
        Assert.Equal(FavoriteStatus.NotLiked, db.Index.Read(42));
        Assert.True(db.Index.TryPeek(42, out var cachedRemoved));
        Assert.Equal(FavoriteStatus.NotLiked, cachedRemoved);
        db.SetIndex("""{"id":8,"trackIds":[43,42]}""");
        Assert.Equal(FavoriteStatus.Liked, db.Index.Read(42));
    }

    [Fact]
    public void ConflictingStartupDataIsUnknownUntilTheIndexShowsMembershipOrAnObservedRemoval()
    {
        using var db = new FavoriteDatabase();
        db.Execute("""
            INSERT INTO requestCache VALUES ('/playlist/detail/new',
                '{"cache":{"playlist":{"id":"8","specialType":5,"trackUpdateTime":2,"trackIds":[42,43]}}}');
            """);
        Assert.Equal(FavoriteStatus.Unknown, db.Index.Read(42));
        Assert.Equal(FavoriteStatus.Liked, db.Index.Read(43));
        Assert.Equal(FavoriteStatus.NotLiked, db.Index.Read(44));

        db.SetIndex("""{"id":8,"trackIds":[42,43]}""");
        Assert.Equal(FavoriteStatus.Liked, db.Index.Read(42));
        db.SetIndex("""{"id":8,"trackIds":[43]}""");
        Assert.Equal(FavoriteStatus.NotLiked, db.Index.Read(42));
    }

    [Fact]
    public void UsesTheActiveAccountPlaylistAndReadsLiveMembershipWithoutRequestCache()
    {
        using var db = new FavoriteDatabase();
        db.Execute("""
            DROP TABLE requestCache;
            CREATE TABLE persistentModel (uniKey TEXT PRIMARY KEY, jsonStr TEXT);
            INSERT INTO persistentModel VALUES
                ('host', '{"data":{"uid":"100","isAnonymous":false}}'),
                ('async:hostResource', '{"data":{"starPlaylistId":"8","createPlaylist":[
                    {"id":"8","userId":100,"specialType":5}],"likeTrackIds":[42]}}');
            """);
        Assert.Equal(FavoriteStatus.NotLiked, db.Index.Read(42));
        Assert.Equal(FavoriteStatus.Liked, db.Index.Read(43));

        db.SetIndex("""{"id":"8","trackIds":[42]}""");
        Assert.Equal(FavoriteStatus.Liked, db.Index.Read(42));
        Assert.Equal(FavoriteStatus.NotLiked, db.Index.Read(43));
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("wal")]
    public void AccountSwitchRejectsStaleHostResourceAndUsesOnlyTheNewOwnersPlaylist(string journalMode)
    {
        using var db = new FavoriteDatabase();
        db.Execute($"PRAGMA journal_mode = {journalMode}");
        db.Execute("""
            CREATE TABLE persistentModel (uniKey TEXT PRIMARY KEY, jsonStr TEXT);
            INSERT INTO persistentModel VALUES
                ('host', '{"data":{"uid":"100","isAnonymous":false}}'),
                ('async:hostResource', '{"data":{"starPlaylistId":"8","createPlaylist":[
                    {"id":"8","userId":"100","specialType":5}]}}');
            UPDATE requestCache SET jsonStr = '{"cache":{"playlist":{"id":8,"userId":100,"specialType":5}}}'
                WHERE id = '/playlist/detail/8';
            """);
        Assert.Equal(FavoriteStatus.Liked, db.Index.Read(43));

        db.Execute("""
            UPDATE persistentModel SET jsonStr = '{"data":{"uid":200,"isAnonymous":false}}' WHERE uniKey = 'host';
            """);
        Assert.Equal(FavoriteStatus.Unknown, db.Index.Read(43));
        Assert.False(db.Index.TryPeek(43, out _));

        db.Execute("""
            INSERT INTO playlistTrackIds VALUES ('9', '{"id":"9","trackIds":[42]}');
            INSERT INTO requestCache VALUES ('/playlist/detail/9',
                '{"cache":{"playlist":{"id":"9","userId":"200","specialType":5}}}');
            """);
        db.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(FavoriteStatus.Liked, db.Index.Read(42));
        Assert.Equal(FavoriteStatus.NotLiked, db.Index.Read(43));

        db.Execute("""
            UPDATE persistentModel SET jsonStr = '{"data":{"uid":200,"isAnonymous":true}}' WHERE uniKey = 'host';
            """);
        Assert.Equal(FavoriteStatus.Unknown, db.Index.Read(42));
        Assert.False(db.Index.TryPeek(42, out _));
    }

    [Fact]
    public void LegacyCacheIgnoresPlaylistsWithoutAnIndexAndPlaylistsViewedByAnotherUser()
    {
        using var db = new FavoriteDatabase();
        db.Execute("""
            INSERT INTO requestCache VALUES
                ('{"url":"/xeapi/v6/playlist/detail","uid":"100"}-1796992684698',
                    json_object('cache', '{"playlist":{"id":"9","userId":"100","specialType":5}}')),
                ('{"url":"/xeapi/v6/playlist/detail","uid":"100"}-1796992684699',
                    json_object('cache', '{"playlist":{"id":"10","userId":"200","specialType":5}}')),
                ('/playlist/detail/malformed', json_object('cache', 'invalid payload'));
            INSERT INTO playlistTrackIds VALUES ('10', '{"trackIds":[42]}');
            """);

        Assert.Equal(FavoriteStatus.Liked, db.Index.Read(43));
        Assert.Equal(FavoriteStatus.NotLiked, db.Index.Read(42));
    }

    [Theory]
    [InlineData("invalid json")]
    [InlineData("{\"trackIds\":[42,{}]}")]
    [InlineData("{\"trackIds\":[42,42]}")]
    [InlineData("{\"id\":9,\"trackIds\":[42]}")]
    [InlineData("{\"trackCount\":2,\"trackIds\":[42]}")]
    public void DamagedIndexRemainsUnknownAndRecoversOnNextValidRead(string badIndex)
    {
        using var db = new FavoriteDatabase();
        db.SetIndex(badIndex);
        Assert.Equal(FavoriteStatus.Unknown, db.Index.Read(42));
        Assert.Equal(FavoriteStatus.Unknown, db.Index.Read(42));
        db.SetIndex("""{"id":8,"trackIds":[]}""");
        Assert.Equal(FavoriteStatus.NotLiked, db.Index.Read(42));
    }

    [Fact]
    public void MissingOrAmbiguousIndexDoesNotAssertANegative()
    {
        using var db = new FavoriteDatabase();
        Assert.Equal(FavoriteStatus.NotLiked, db.Index.Read(42));
        db.Execute("DELETE FROM playlistTrackIds WHERE id = '8'");
        Assert.Equal(FavoriteStatus.Unknown, db.Index.Read(42));
        Assert.False(db.Index.TryPeek(42, out _));
        db.Execute("""
            INSERT INTO playlistTrackIds VALUES ('8', '{"trackIds":[42]}');
            INSERT INTO playlistTrackIds VALUES ('9', '{"trackIds":[42]}');
            INSERT INTO requestCache VALUES ('/playlist/detail/9', '{"cache":{"playlist":{"id":9,"specialType":5}}}');
            """);
        Assert.Equal(FavoriteStatus.Liked, db.Index.Read(42));
        db.Clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(FavoriteStatus.Unknown, db.Index.Read(42));
        db.Execute("DELETE FROM requestCache WHERE id = '/playlist/detail/8'");
        db.Clock.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(FavoriteStatus.Liked, db.Index.Read(42));
    }

    private sealed class FavoriteDatabase : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"netease-likes-{Guid.NewGuid():N}.db");
        private readonly SqliteConnection _db;
        internal TestClock Clock { get; } = new();
        internal NeteaseFavoriteIndex Index { get; }

        internal FavoriteDatabase()
        {
            _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _path, Pooling = false }.ToString());
            _db.Open();
            Execute("""
                CREATE TABLE playlistTrackIds (id TEXT PRIMARY KEY, jsonStr TEXT);
                CREATE TABLE requestCache (id TEXT, jsonStr TEXT);
                INSERT INTO playlistTrackIds VALUES ('8', '{"id":8,"trackIds":[43]}');
                INSERT INTO requestCache VALUES ('/playlist/detail/8', json_object('cache', '{"playlist":{"id":8,"specialType":5,"trackUpdateTime":1,"trackIds":[43]}}'));
                INSERT INTO requestCache VALUES ('/playlist/detail/bad', 'invalid json');
                """);
            Index = new NeteaseFavoriteIndex(_path, Clock);
        }

        internal void Execute(string sql)
        {
            using var command = _db.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        internal void SetIndex(string json)
        {
            using var command = _db.CreateCommand();
            command.CommandText = "UPDATE playlistTrackIds SET jsonStr = $json WHERE id = '8'";
            command.Parameters.AddWithValue("$json", json);
            command.ExecuteNonQuery();
        }

        public void Dispose()
        {
            _db.Dispose();
            File.Delete(_path);
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => _now;
        internal void Advance(TimeSpan time) => _now += time;
    }
}
