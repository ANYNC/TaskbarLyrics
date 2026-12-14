using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class KugouTimelineTests : IDisposable
{
    private const string Hash = "0123456789ABCDEF0123456789ABCDEF";
    private const string OtherHash = "FEDCBA9876543210FEDCBA9876543210";
    private readonly string _profile = Directory.CreateTempSubdirectory("kugou-timeline-").FullName;
    private readonly TestClock _clock = new();

    [Theory]
    [InlineData(0, 200, 0, true, false)]
    [InlineData(0, 200, 80, true, false)]
    [InlineData(0, 0, 0, true, true)]
    [InlineData(0, 200, 0, false, true)]
    [InlineData(0, 200, 201, true, true)]
    [InlineData(0, 200, -1, true, true)]
    public void SupplementOnlyWhenTheNativeTimelineIsMissingOrInvalid(int start, int end, int position,
        bool hasTimestamp, bool expected)
    {
        var updated = hasTimestamp ? DateTimeOffset.UnixEpoch.AddSeconds(1) : DateTimeOffset.UnixEpoch;
        Assert.Equal(expected, KugouTimelineSample.NeedsSupplement(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end),
            TimeSpan.FromSeconds(position), updated));
    }

    [Theory]
    [InlineData("甲、乙 - 歌曲 - Live", "歌曲 - Live", "甲,乙", true)]
    [InlineData("甲, 乙 - 歌曲", "歌曲", "甲", true)]
    [InlineData("甲, 乙 - 歌曲", "歌曲", "丙", false)]
    [InlineData("甲 - 旧歌", "新歌", "甲", false)]
    [InlineData("旧歌", "旧歌", "", true)]
    public void BindsTheSavedPlaybackStateToTheSmtcTrack(string caption, string title, string artist, bool matches) =>
        Assert.Equal(matches, KugouPlaybackFile.MatchesTrack(caption, title, artist));

    [Fact]
    public async Task ResolvesTheQualityHashToAnIdAndDurationWithoutReadingThePlayerProcess()
    {
        WriteState(Hash, 50_534);
        using var database = CreateCatalog();
        AddTrack(database, 42, Hash, 206_628);

        using var reader = new KugouTimelineReader(_profile, _clock);
        var sample = Assert.IsType<KugouTimelineSample>(await reader.ReadAsync("歌曲", "歌手", TimeSpan.Zero, false, default));
        Assert.Equal(42u, sample.MixSongId);
        Assert.Equal(TimeSpan.FromMilliseconds(206_628), sample.Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(50_534), sample.Position);
        Assert.Null(await reader.ReadAsync("别的歌", "歌手", TimeSpan.Zero, false, default));
        Assert.Null(await reader.ReadAsync("歌曲", "歌手", TimeSpan.FromSeconds(180), false, default));
    }

    [Fact]
    public async Task AdvancesFreshCheckpointsWhilePlayingAndAcceptsAChangedCheckpointAfterASeek()
    {
        WriteState(Hash, 10_000);
        using var reader = new KugouTimelineReader(_profile, _clock);
        _clock.Advance(2);

        Assert.Equal(TimeSpan.FromSeconds(12), (await reader.ReadAsync("歌曲", "歌手", TimeSpan.Zero, true, default))?.Position);
        _clock.Advance(3);
        Assert.Equal(TimeSpan.FromSeconds(15), (await reader.ReadAsync("歌曲", "歌手", TimeSpan.Zero, false, default))?.Position);
        _clock.Advance(3);
        Assert.Equal(TimeSpan.FromSeconds(15), (await reader.ReadAsync("歌曲", "歌手", TimeSpan.Zero, false, default))?.Position);

        WriteState(Hash, 4_000);
        Assert.Equal(TimeSpan.FromSeconds(4), (await reader.ReadAsync("歌曲", "歌手", TimeSpan.Zero, true, default))?.Position);
    }

    [Fact]
    public async Task KeepsFileIdentityAndDurationWhenAnInitialPlayingCheckpointIsStale()
    {
        WriteState(Hash, 10_000);
        using var database = CreateCatalog();
        AddTrack(database, 42, Hash, 200_000);
        _clock.Advance(41);

        using var reader = new KugouTimelineReader(_profile, _clock);
        var sample = Assert.IsType<KugouTimelineSample>(await reader.ReadAsync("歌曲", "歌手", TimeSpan.Zero, true, default));
        Assert.Null(sample.Position);
        Assert.Equal(42u, sample.MixSongId);
        Assert.Equal(TimeSpan.FromSeconds(200), sample.Duration);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnconfirmedOrAmbiguousHashesCannotSupplyAFavoriteId(bool ambiguous)
    {
        WriteState(Hash, 10_000);
        using var database = CreateCatalog();
        AddTrack(database, 42, ambiguous ? Hash : OtherHash, 200_000);
        if (ambiguous) AddTrack(database, 43, Hash, 201_000);

        using var reader = new KugouTimelineReader(_profile, _clock);
        var sample = Assert.IsType<KugouTimelineSample>(await reader.ReadAsync("歌曲", "歌手", TimeSpan.Zero, false, default));
        Assert.Null(sample.MixSongId);
        Assert.Equal(TimeSpan.Zero, sample.Duration);
    }

    private void WriteState(string hash, int milliseconds)
    {
        var path = Path.Combine(_profile, "KuGou.ini");
        File.WriteAllText(path, FormattableString.Invariant($"""
            [PlaybackState]
            LastPlayingTitleName=歌手 - 歌曲
            LastPlayingSongHash={hash}
            LastPlayingSongPos={milliseconds}
            """), Encoding.Unicode);
        File.SetLastWriteTimeUtc(path, _clock.GetUtcNow().UtcDateTime);
    }

    private SqliteConnection CreateCatalog()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_profile, "KGMusicV3.db"),
            Pooling = false
        }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE MusicVersionsInfos (MixSongID INTEGER, HDEnHash TEXT);
            CREATE TABLE RecentlyPlayedItem (MixSongID INTEGER, SongName TEXT, Singer TEXT, MusicFileDuration INTEGER);
            """;
        command.ExecuteNonQuery();
        return connection;
    }

    private static void AddTrack(SqliteConnection connection, long id, string hash, long duration)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO MusicVersionsInfos VALUES ($id, $hash);
            INSERT INTO RecentlyPlayedItem VALUES ($id, '歌曲', '歌手', $duration);
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$duration", duration);
        command.ExecuteNonQuery();
    }

    public void Dispose() => Directory.Delete(_profile, recursive: true);

    private sealed class TestClock : TimeProvider
    {
        private TimeSpan _elapsed;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _elapsed.Ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddDays(1) + _elapsed;
        public void Advance(int seconds) => _elapsed += TimeSpan.FromSeconds(seconds);
    }
}
