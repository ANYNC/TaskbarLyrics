using TaskbarLyrics.Core.Models;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class SmtcMusicSessionProviderTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void MissingSourceMetadataIsIgnoredWithoutDereferencingIt(string? source)
    {
        using var provider = new SmtcMusicSessionProvider();
        Assert.False(provider.CanUseSource(source));
        Assert.Equal(string.Empty, SmtcMusicSessionProvider.NormalizeSource(source));
    }

    [Theory]
    [InlineData("firefox.exe")]
    [InlineData("308046B0AF4A39CB")]
    [InlineData("e7cf176e110c211b")]
    public void FirefoxSessionsFollowTheBrowserCard(string source)
    {
        using var provider = new SmtcMusicSessionProvider();
        Assert.Equal("Browser", SmtcMusicSessionProvider.NormalizeSource(source));
        Assert.False(provider.CanUseSource(source));

        provider.SetRecognitionOrder(["Browser"], ["Browser"]);
        Assert.True(provider.CanUseSource(source));

        provider.SetRecognitionOrder(["Browser"], []);
        Assert.False(provider.CanUseSource(source));
    }

    [Fact]
    public void UnrecognizedHexSessionIdRemainsEligibleAsAGenericSource()
    {
        const string source = "B6108214D87AC53F";
        using var provider = new SmtcMusicSessionProvider();
        Assert.Equal(source, SmtcMusicSessionProvider.NormalizeSource(source));
        Assert.True(provider.CanUseSource(source));
    }

    [Fact]
    public void ApplyLatestPlaybackStateWhenPauseArrivesAfterSnapshotCaptureUsesPausedState()
    {
        var track = new TrackInfo(
            "track-id",
            "Song",
            "Artist",
            "Album",
            "TestPlayer",
            TimeSpan.FromMinutes(3));
        var snapshot = new PlaybackSnapshot(
            IsPlaying: true,
            Position: TimeSpan.FromSeconds(42),
            Track: track,
            RawPosition: TimeSpan.FromSeconds(40),
            ExtrapolatedPosition: TimeSpan.FromSeconds(42));

        var refreshed = SmtcMusicSessionProvider.ApplyLatestPlaybackState(
            snapshot,
            isPlaying: false);

        Assert.False(refreshed.IsPlaying);
        Assert.Equal(snapshot.Position, refreshed.Position);
        Assert.Equal(snapshot.RawPosition, refreshed.RawPosition);
        Assert.Equal(snapshot.ExtrapolatedPosition, refreshed.ExtrapolatedPosition);
        Assert.Same(snapshot.Track, refreshed.Track);
    }

    [Fact]
    public void ApplyLatestPlaybackStateWhenStateIsUnchangedReturnsOriginalSnapshot()
    {
        var snapshot = new PlaybackSnapshot(
            IsPlaying: false,
            Position: TimeSpan.FromSeconds(42),
            Track: null);

        var refreshed = SmtcMusicSessionProvider.ApplyLatestPlaybackState(
            snapshot,
            isPlaying: false);

        Assert.Same(snapshot, refreshed);
    }
}
