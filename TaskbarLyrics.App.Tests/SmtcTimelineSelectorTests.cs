using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class SmtcTimelineSelectorTests
{
    private static readonly TimelineTrackKey OriginalTrack = new(1, "Kugou|Song|Artist", "Album", null);
    private static readonly TimeSpan AlbumTrackDuration = TimeSpan.FromSeconds(150);

    [Fact]
    public void PrefersNativeTimelineAndUsesThePlayerSampleOnlyWhenNeeded()
    {
        var selector = new SmtcTimelineSelector();
        var diagnostics = Diagnostics(rawSeconds: 20, extrapolatedSeconds: 21);
        var sample = new PlayerTimelineSample(TimeSpan.FromSeconds(55), TimeSpan.FromSeconds(240));

        var native = selector.Select(diagnostics, OriginalTrack, 1, AlbumTrackDuration, false, sample);
        Assert.Equal(new("CommonExtrapolated", TimeSpan.FromSeconds(21), AlbumTrackDuration), native);

        var supplemented = selector.Select(diagnostics, OriginalTrack, 1, AlbumTrackDuration, true, sample);
        Assert.Equal(new("KugouReadOnlyTimeline", TimeSpan.FromSeconds(55), AlbumTrackDuration), supplemented);

        var nativeAgain = selector.Select(diagnostics, OriginalTrack, 1, AlbumTrackDuration, false, sample);
        Assert.Equal(native, nativeAgain);
    }

    [Fact]
    public void HoldsTheLastTrustedTimelineForAtMostOneSecondAndAcceptsABackwardSeekOnRecovery()
    {
        var clock = new Clock();
        var selector = new SmtcTimelineSelector(clock);
        var diagnostics = Diagnostics();
        var sample = new PlayerTimelineSample(TimeSpan.FromSeconds(78), AlbumTrackDuration);
        var initial = selector.Select(diagnostics, OriginalTrack, 1, TimeSpan.Zero, true, sample);
        Assert.Equal(new("KugouReadOnlyTimeline", TimeSpan.FromSeconds(78), AlbumTrackDuration), initial);

        clock.Advance(TimeSpan.FromMilliseconds(999));
        var held = selector.Select(diagnostics, OriginalTrack, null, TimeSpan.Zero, true, null);
        Assert.Equal(new("HoldLastTimeline", initial.Position, initial.Duration), held);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        var expired = selector.Select(diagnostics, OriginalTrack, null, TimeSpan.Zero, true, null);
        Assert.Equal(new("TimelineUnavailable", TimeSpan.Zero, TimeSpan.Zero), expired);

        var backwardSeek = sample with { Position = TimeSpan.FromSeconds(12) };
        var recovered = selector.Select(diagnostics, OriginalTrack, 1, TimeSpan.Zero, true, backwardSeek);
        Assert.Equal(backwardSeek.Position, recovered.Position);
    }

    [Theory]
    [InlineData(2, "Kugou|Song|Artist", "Album", 1U)]
    [InlineData(1, "Kugou|Next song|Artist", "Album", 1U)]
    [InlineData(1, "Kugou|Song|Artist", "Other album", 1U)]
    [InlineData(1, "Kugou|Song|Artist", "Album", 2U)]
    public void NeverCarriesAHoldAcrossAKnownTrackOrSessionChange(long revision, string trackId, string album, uint nativeId)
    {
        var selector = new SmtcTimelineSelector(new Clock());
        var diagnostics = Diagnostics();
        var sample = new PlayerTimelineSample(TimeSpan.FromSeconds(78), AlbumTrackDuration);
        selector.Select(diagnostics, OriginalTrack, 1, TimeSpan.Zero, true, sample);
        var next = selector.Select(diagnostics, new(revision, trackId, album, null), nativeId, TimeSpan.Zero, true, null);
        Assert.Equal(new("TimelineUnavailable", TimeSpan.Zero, TimeSpan.Zero), next);
    }

    [Fact]
    public void ClampsSmallOvershootsAndRejectsAnInconsistentPosition()
    {
        var selector = new SmtcTimelineSelector(new Clock());
        var clamped = selector.Select(Diagnostics(), OriginalTrack, 1, AlbumTrackDuration, true,
            new PlayerTimelineSample(TimeSpan.FromSeconds(151), AlbumTrackDuration));
        Assert.Equal(AlbumTrackDuration, clamped.Position);

        selector.Reset();
        var unavailable = selector.Select(Diagnostics(), OriginalTrack, 1, AlbumTrackDuration, true,
            new PlayerTimelineSample(TimeSpan.FromSeconds(153), AlbumTrackDuration));
        Assert.Equal(new("TimelineUnavailable", TimeSpan.Zero, AlbumTrackDuration), unavailable);
    }

    private static SmtcTimelineDiagnostics Diagnostics(int rawSeconds = 0, int extrapolatedSeconds = 0) => new(
        DateTimeOffset.UnixEpoch.AddDays(1), "KuGou.exe", "Kugou", "Kugou", true,
        TimeSpan.FromSeconds(rawSeconds), DateTimeOffset.UnixEpoch, TimeSpan.Zero,
        TimeSpan.FromSeconds(extrapolatedSeconds), TimeSpan.Zero, "", "Song", "Artist", false);

    private sealed class Clock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        internal void Advance(TimeSpan duration) => _ticks += duration.Ticks;
    }
}
