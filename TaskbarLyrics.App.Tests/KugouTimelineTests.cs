using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class KugouTimelineTests
{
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
        Assert.Equal(expected, SmtcTimelineSelector.NeedsSupplement(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end),
            TimeSpan.FromSeconds(position), updated));
    }

    [Theory]
    [InlineData(12.345, 188.9)]
    [InlineData(151, 150)]
    [InlineData(34.2, 0)]
    [InlineData(0, 180)]
    public void ReadsPositionAndDurationWithoutSelectingOrClampingThem(double position, double duration)
    {
        var sample = Assert.IsType<PlayerTimelineSample>(KugouPlaybackSample.Create(position, duration, null)?.Timeline);
        Assert.Equal(TimeSpan.FromSeconds(position), sample.Position);
        Assert.Equal(TimeSpan.FromSeconds(duration), sample.Duration);
    }

    [Theory]
    [InlineData(double.NaN, 150)]
    [InlineData(double.PositiveInfinity, 0)]
    [InlineData(-1, 150)]
    [InlineData(90000, 0)]
    public void RejectsImplausiblePosition(double position, double duration) =>
        Assert.Null(KugouPlaybackSample.Create(position, duration, null));

    [Theory]
    [InlineData(-150)]
    [InlineData(90000)]
    public void KeepsThePositionWhenTheLocalDurationIsInvalid(double duration)
    {
        var timeline = Assert.IsType<PlayerTimelineSample>(KugouPlaybackSample.Create(10, duration, null)?.Timeline);
        Assert.Equal(new(TimeSpan.FromSeconds(10), TimeSpan.Zero), timeline);
    }

    [Fact]
    public void KeepsTheVerifiedTrackIdentityWhenThePositionIsUnavailable()
    {
        var sample = Assert.IsType<KugouPlaybackSample>(KugouPlaybackSample.Create(null, 200, 42));
        Assert.Null(sample.Timeline);
        Assert.Equal(42U, sample.MixSongId);
    }

    [Fact]
    public void LatestProfileRequiresBothModuleFingerprints()
    {
        var player = new KugouModuleBuild(0x6AC9EC86, 4_587_520);
        var host = new KugouModuleBuild(0x6AE2B74C, 39_858_176);
        var playerVersion = new Version(1, 2, 0, 523);
        var hostVersion = new Version(20, 1, 61, 28014);

        Assert.Equal(1000, KugouTimelineLayout.Match(player, host, playerVersion, hostVersion)?.DurationUnitsPerSecond);
        Assert.Null(KugouTimelineLayout.Match(player, host with { Timestamp = 1 }, playerVersion, hostVersion));
        Assert.Null(KugouTimelineLayout.Match(player with { ImageSize = 1 }, host, playerVersion, hostVersion));
    }

    [Theory]
    [InlineData(27972, 0x023C9B68)]
    [InlineData(27974, 0x023C7B68)]
    public void LegacyProfilesRequireBothFileVersions(int revision, int durationOffset)
    {
        var hostVersion = new Version(20, 1, 51, revision);
        Assert.Equal(durationOffset, KugouTimelineLayout.Match(default, default, new Version(1, 2, 0, 519), hostVersion)?.DurationOffset);
        Assert.Null(KugouTimelineLayout.Match(default, default, new Version(1, 2, 0, 520), hostVersion));
    }

    [Theory]
    [InlineData("甲、乙 - 歌曲 - Live - 酷狗音乐", "歌曲 - Live", "甲,乙", true)]
    [InlineData("甲, 乙 - 歌曲 - 酷狗音乐", "歌曲", "甲", true)]
    [InlineData("甲, 乙 - 歌曲 - 酷狗音乐", "歌曲", "丙", false)]
    [InlineData("甲 - 旧歌 - 酷狗音乐", "新歌", "甲", false)]
    [InlineData("旧歌 - 酷狗音乐", "旧歌", "", true)]
    [InlineData("酷狗音乐", "旧歌", "甲", false)]
    public void BindsProgressToTheCurrentSmtcTrack(string caption, string title, string artist, bool matches) =>
        Assert.Equal(matches, KugouPlayerWindow.MatchesTrack(caption, title, artist));
}
