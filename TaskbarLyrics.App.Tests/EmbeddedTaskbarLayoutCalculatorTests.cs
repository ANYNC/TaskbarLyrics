using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class EmbeddedTaskbarLayoutCalculatorTests
{
    [Theory]
    [InlineData(LyricsHorizontalAnchor.Left, 0, 0)]
    [InlineData(LyricsHorizontalAnchor.Left, 40, 40)]
    [InlineData(LyricsHorizontalAnchor.Center, 0, 190)]
    [InlineData(LyricsHorizontalAnchor.Right, 0, 380)]
    public void CalculateHorizontalLeftFollowsSharedHorizontalAnchor(
        LyricsHorizontalAnchor anchor,
        double offset,
        double expected)
    {
        var result = EmbeddedTaskbarLayoutCalculator.CalculateHorizontalLeft(420, 40, anchor, offset);

        Assert.Equal(expected, result, 10);
    }

    [Fact]
    public void CalculateVerticalTopCentersWindowInTaskbar()
    {
        Assert.Equal(20, EmbeddedTaskbarLayoutCalculator.CalculateVerticalTop(80, 40, 0));
        Assert.Equal(25, EmbeddedTaskbarLayoutCalculator.CalculateVerticalTop(80, 40, 5));
        Assert.Equal(15, EmbeddedTaskbarLayoutCalculator.CalculateVerticalTop(80, 40, -5));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(40, 40)]
    [InlineData(-200, 0)]
    [InlineData(2000, 480)]
    public void SidebarStartsAtTopAndClampsOffsetsWithinItsHeight(double offset, double expected)
    {
        var top = EmbeddedTaskbarLayoutCalculator.CalculateVerticalTop(900, 420, offset, alignTop: true);
        Assert.Equal(expected, EmbeddedTaskbarLayoutCalculator.ClampVerticalTop(top, 900, 420));
    }

    [Theory]
    [InlineData(-20, 0)]
    [InlineData(40, 40)]
    [InlineData(120, 80)]
    public void ClampHorizontalLeftKeepsWindowInsideTaskbar(
        double requestedLeft,
        double expectedLeft)
    {
        Assert.Equal(
            expectedLeft,
            EmbeddedTaskbarLayoutCalculator.ClampHorizontalLeft(requestedLeft, 500, 420));
    }

    [Theory]
    [InlineData(-20, 0)]
    [InlineData(2, 2)]
    [InlineData(40, 4)]
    public void ClampVerticalTopKeepsWindowInsideTaskbar(
        double requestedTop,
        double expectedTop)
    {
        Assert.Equal(
            expectedTop,
            EmbeddedTaskbarLayoutCalculator.ClampVerticalTop(requestedTop, 48, 44));
    }

    [Fact]
    public void CalculateIntersectionAreaIdentifiesTaskbarOnTargetDisplay()
    {
        var targetDisplay = new NativeRect(1920, 0, 3840, 1080);

        Assert.Equal(
            76800,
            EmbeddedTaskbarLayoutCalculator.CalculateIntersectionArea(
                new NativeRect(1920, 1040, 3840, 1080),
                targetDisplay));
        Assert.Equal(
            0,
            EmbeddedTaskbarLayoutCalculator.CalculateIntersectionArea(
                new NativeRect(0, 1040, 1920, 1080),
                targetDisplay));
    }

    [Fact]
    public void ToTaskbarClientBoundsConvertsLogicalToPhysicalPixels()
    {
        var bounds = EmbeddedTaskbarLayoutCalculator.ToTaskbarClientBounds(10, 20, 320, 40, 1.5);

        Assert.Equal(15, bounds.Left);
        Assert.Equal(30, bounds.Top);
        Assert.Equal(480, bounds.Width);
        Assert.Equal(60, bounds.Height);
    }

    [Fact]
    public void ToTaskbarClientBoundsTreatsInvalidScaleAsOne()
    {
        var bounds = EmbeddedTaskbarLayoutCalculator.ToTaskbarClientBounds(10, 20, 100, 40, 0);

        Assert.Equal(10, bounds.Left);
        Assert.Equal(20, bounds.Top);
        Assert.Equal(100, bounds.Width);
    }

    [Fact]
    public void NeedsNativeBoundsUpdateSkipsIdenticalPhysicalBounds()
    {
        var bounds = new EmbeddedTaskbarNativeBounds(10, 20, 300, 40);

        Assert.False(EmbeddedTaskbarLayoutCalculator.NeedsNativeBoundsUpdate(bounds, bounds));
    }

    [Fact]
    public void NeedsNativeBoundsUpdateRequiresInitialPositioning()
    {
        var bounds = new EmbeddedTaskbarNativeBounds(10, 20, 300, 40);

        Assert.True(EmbeddedTaskbarLayoutCalculator.NeedsNativeBoundsUpdate(null, bounds));
    }

    [Theory]
    [InlineData(1, 0, 0, 0)]
    [InlineData(0, 1, 0, 0)]
    [InlineData(0, 0, 1, 0)]
    [InlineData(0, 0, 0, 1)]
    public void NeedsNativeBoundsUpdateDetectsAnyPhysicalBoundaryChange(
        int leftDelta,
        int topDelta,
        int widthDelta,
        int heightDelta)
    {
        var previousBounds = new EmbeddedTaskbarNativeBounds(10, 20, 300, 40);
        var targetBounds = new EmbeddedTaskbarNativeBounds(
            previousBounds.Left + leftDelta,
            previousBounds.Top + topDelta,
            previousBounds.Width + widthDelta,
            previousBounds.Height + heightDelta);

        Assert.True(EmbeddedTaskbarLayoutCalculator.NeedsNativeBoundsUpdate(previousBounds, targetBounds));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AttachResultPreservesEstablishedEmbeddingWhenPositioningIsPending(bool positioned)
    {
        var result = EmbeddedTaskbarEmbeddingPolicy.FromPositionResult(positioned);
        var expected = positioned
            ? EmbeddedTaskbarAttachResult.Attached
            : EmbeddedTaskbarAttachResult.AttachedPositionPending;

        Assert.Equal(expected, result);
        Assert.True(EmbeddedTaskbarEmbeddingPolicy.ShouldKeepEmbedded(result));
    }

    [Fact]
    public void UnavailableAttachResultFallsBackToTransparentWindow()
    {
        Assert.False(
            EmbeddedTaskbarEmbeddingPolicy.ShouldKeepEmbedded(
                EmbeddedTaskbarAttachResult.Unavailable));
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    public void ExistingAttachmentIsRetainedOnlyForSameValidTarget(
        bool sameWindow,
        bool sameTargetDisplay,
        bool parentIsValid,
        bool expected)
    {
        Assert.Equal(
            expected,
            EmbeddedTaskbarEmbeddingPolicy.ShouldKeepExistingAttachment(
                sameWindow,
                sameTargetDisplay,
                parentIsValid));
    }

    [Fact]
    public void ResolveVisibleTaskbarRectClipsExpandedBottomShellTrayWndToWorkAreaStrip()
    {
        var monitor = new NativeRect(0, 0, 2560, 1600);
        var workArea = new NativeRect(0, 0, 2560, 1504);
        var expandedParent = new NativeRect(0, 1456, 2560, 1600);

        var visible = EmbeddedTaskbarLayoutCalculator.ResolveVisibleTaskbarRect(
            expandedParent, monitor, workArea);

        Assert.Equal(new NativeRect(0, 1504, 2560, 1600), visible);
    }

    [Fact]
    public void ResolveVisibleTaskbarRectPreservesNarrowWin10ReBarContainerAndCapsAtParent()
    {
        var monitor = new NativeRect(0, 0, 1920, 1080);
        var workArea = new NativeRect(0, 0, 1920, 1002); // 48px taskbar + 30px stacked AppBar
        var reBar = new NativeRect(48, 1032, 1600, 1080);

        var visible = EmbeddedTaskbarLayoutCalculator.ResolveVisibleTaskbarRect(
            reBar, monitor, workArea);

        Assert.Equal(reBar, visible);
    }

    [Fact]
    public void ResolveVisibleTaskbarRectFallsBackToParentForAutoHideEvenWithPerpendicularAppBar()
    {
        var monitor = new NativeRect(0, 0, 2560, 1600);
        var autoHideWithLeftAppBar = new NativeRect(60, 0, 2560, 1600);
        var autoHideBottomTaskbar = new NativeRect(0, 1504, 2560, 1600);

        Assert.Equal(
            autoHideBottomTaskbar,
            EmbeddedTaskbarLayoutCalculator.ResolveVisibleTaskbarRect(
                autoHideBottomTaskbar, monitor, monitor));
        Assert.Equal(
            autoHideBottomTaskbar,
            EmbeddedTaskbarLayoutCalculator.ResolveVisibleTaskbarRect(
                autoHideBottomTaskbar, monitor, autoHideWithLeftAppBar));
    }

    [Fact]
    public void ResolveVisibleTaskbarRectClipsExpandedTopAndSideTaskbars()
    {
        var monitor = new NativeRect(0, 0, 1920, 1080);

        Assert.Equal(
            new NativeRect(0, 0, 1920, 48),
            EmbeddedTaskbarLayoutCalculator.ResolveVisibleTaskbarRect(
                new NativeRect(0, 0, 1920, 72),
                monitor,
                new NativeRect(0, 48, 1920, 1080)));

        Assert.Equal(
            new NativeRect(0, 0, 64, 1080),
            EmbeddedTaskbarLayoutCalculator.ResolveVisibleTaskbarRect(
                new NativeRect(0, 0, 88, 1080),
                monitor,
                new NativeRect(64, 0, 1920, 1080)));

        Assert.Equal(
            new NativeRect(1856, 0, 1920, 1080),
            EmbeddedTaskbarLayoutCalculator.ResolveVisibleTaskbarRect(
                new NativeRect(1832, 0, 1920, 1080),
                monitor,
                new NativeRect(0, 0, 1856, 1080)));
    }

}
