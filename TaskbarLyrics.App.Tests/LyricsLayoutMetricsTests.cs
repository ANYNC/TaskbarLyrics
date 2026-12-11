using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class LyricsLayoutMetricsTests
{
    [Theory]
    [InlineData(false, 100, 1, 3)]
    [InlineData(true, 100, 1, 3)]
    [InlineData(false, 100, 1.5, 10.0 / 3)]
    [InlineData(true, 100, 1.5, 10.0 / 3)]
    [InlineData(false, 150, 1, 5)]
    [InlineData(true, 150, 1, 5)]
    [InlineData(false, 168, 1, 5)]
    [InlineData(true, 168, 1, 5)]
    public void LyricsModesUseEqualHorizontalInsets(bool floating, double scale, double dpi, double expected)
    {
        var metrics = LyricsLayoutMetrics.Create(new AppSettings
        {
            UseFloatingWindow = floating,
            LyricsLayoutScalePercent = scale,
            FloatingLyricsLayoutScalePercent = scale
        }, dpi);
        Assert.Equal(expected, metrics.LyricsPaneLeftPadding, 6);
        Assert.Equal(expected, metrics.LyricsPaneRightPadding, 6);
    }

    [Theory]
    [InlineData(100, 1, 14, 34, true)]
    [InlineData(100, 1.25, 14, 34, true)]
    [InlineData(125, 1.5, 14, 34, true)]
    [InlineData(200, 2, 14, 34, true)]
    [InlineData(100, 1, 26, 20, true)]
    [InlineData(100, 1, 14, 50, true)]
    [InlineData(100, 1, 14, 34, false)]
    public void FloatingDoubleLineUsesEmbeddedTextHeightWithoutChangingCardInsets(
        double scale, double dpi, double fontSize, double coverSize, bool showCover)
    {
        var settings = new AppSettings
        {
            FontSize = fontSize,
            CoverSize = coverSize,
            ShowCover = showCover,
            ShowFloatingPlayerExtensions = false,
            LyricsLayoutScalePercent = scale,
            FloatingLyricsLayoutScalePercent = scale
        };
        var embedded = LyricsLayoutMetrics.Create(settings, dpi);
        settings.UseFloatingWindow = true;
        var floating = LyricsLayoutMetrics.Create(settings, dpi);

        var expectedHeight = Math.Max(embedded.MinimumContentHeight,
            embedded.DesiredWindowHeight - 2 * embedded.HostVerticalPadding) + embedded.ViewportDescenderBuffer;
        Assert.Equal(expectedHeight, floating.LyricsPaneHeight);
        Assert.Null(embedded.LyricsPaneHeight);
        Assert.True(floating.DesiredWindowHeight >= embedded.DesiredWindowHeight);
        Assert.Equal(embedded.CoverSize, floating.CoverSize);
        Assert.Equal(embedded.FontSize, floating.FontSize);
    }

    [Fact]
    public void FloatingSingleLineKeepsItsExistingViewportHeight()
    {
        var metrics = LyricsLayoutMetrics.Create(new AppSettings { UseFloatingWindow = true, SingleLineLyrics = true });
        Assert.Null(metrics.LyricsPaneHeight);
    }

    [Theory]
    [InlineData(100, 1)]
    [InlineData(100, 1.25)]
    [InlineData(125, 1)]
    [InlineData(150, 1.5)]
    [InlineData(200, 2)]
    public void FloatingCardCoverHasMatchingHorizontalAndVerticalInsets(double scale, double pixelsPerDip)
    {
        var settings = new AppSettings { UseFloatingWindow = true, EnableControlPanel = true, FloatingLyricsLayoutScalePercent = scale };
        var metrics = LyricsLayoutMetrics.Create(settings, pixelsPerDip);
        Assert.Equal(metrics.HostHorizontalPadding, (metrics.DesiredWindowHeight - metrics.CoverSize) / 2, 6);
        if (scale == 100) Assert.Equal(8, metrics.HostHorizontalPadding);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void CardInsetsRemainStableWhenPlaybackControlsAreHidden(bool floating, bool controls)
    {
        var metrics = LyricsLayoutMetrics.Create(new AppSettings { UseFloatingWindow = floating, EnableControlPanel = controls });
        Assert.Equal(floating ? 50 : 44, metrics.DesiredWindowHeight);
    }

    [Fact]
    public void CreateScalesContinuousFontAndPixelAlignsLayoutGeometry()
    {
        var settings = new AppSettings
        {
            FontSize = 14,
            CoverSize = 34,
            CoverGap = 8,
            CoverCornerRadius = 6,
            LyricsLayoutScalePercent = 125
        };

        var metrics = LyricsLayoutMetrics.Create(settings);

        Assert.Equal(17.5, metrics.FontSize);
        Assert.Equal(43, metrics.CoverSize);
        Assert.Equal(10, metrics.CoverGap);
        Assert.Equal(8, metrics.CoverCornerRadius);
        Assert.Equal(56, metrics.DesiredWindowHeight);
        Assert.Equal(0, metrics.LayoutHorizontalPadding);
        Assert.Equal(10, metrics.HostHorizontalPadding);
    }

    [Fact]
    public void CreateDoesNotRewriteOrRoundBaseSettings()
    {
        var settings = new AppSettings
        {
            FontSize = 14.3,
            CoverSize = 34.3,
            LyricsLayoutScalePercent = 100
        };

        var metrics = LyricsLayoutMetrics.Create(settings);

        Assert.Equal(14.3, settings.FontSize);
        Assert.Equal(34.3, settings.CoverSize);
        Assert.Equal(14.3, metrics.FontSize);
        Assert.Equal(34, metrics.CoverSize);
        Assert.Equal(0, metrics.LayoutHorizontalPadding);
        Assert.Equal(8, metrics.HostHorizontalPadding);
    }

    [Fact]
    public void CreateAlignsGeometryToPhysicalPixelsAtFractionalDpi()
    {
        var settings = new AppSettings
        {
            CoverSize = 34,
            CoverGap = 8,
            CoverCornerRadius = 6,
            LyricsLayoutScalePercent = 125
        };

        var metrics = LyricsLayoutMetrics.Create(settings, pixelsPerDip: 1.25);

        Assert.Equal(53, metrics.CoverSize * 1.25);
        Assert.Equal(13, metrics.CoverGap * 1.25);
        Assert.Equal(9, metrics.CoverCornerRadius * 1.25);
        Assert.Equal(0, metrics.LayoutHorizontalPadding);
        Assert.Equal(Math.Ceiling(metrics.DesiredWindowHeight * 1.25), metrics.DesiredWindowHeight * 1.25);
    }

    [Fact]
    public void CreateClampsScaleBeforeCalculatingMetrics()
    {
        var settings = new AppSettings
        {
            LyricsLayoutScalePercent = 400
        };

        var metrics = LyricsLayoutMetrics.Create(settings);

        Assert.Equal(300, metrics.ScalePercent);
        Assert.Equal(42, metrics.FontSize);
        Assert.Equal(102, metrics.CoverSize);
    }

    [Fact]
    public void CreateWhenCoverIsHiddenUsesTextHeightAndPreservesCoverMetrics()
    {
        var settings = new AppSettings
        {
            ShowCover = false,
            FontSize = 14,
            CoverSize = 34,
            CoverGap = 8,
            LyricsLayoutScalePercent = 125
        };

        var metrics = LyricsLayoutMetrics.Create(settings);

        Assert.Equal(53, metrics.DesiredWindowHeight);
        Assert.Equal(43, metrics.CoverSize);
        Assert.Equal(10, metrics.CoverGap);
        Assert.Equal(34, settings.CoverSize);
        Assert.Equal(8, settings.CoverGap);
    }

    [Fact]
    public void VerticalPositionKeepsTheSameCenterAwayFromScreenEdges()
    {
        const double anchorCenterY = 600;
        var compactTop = TaskbarPlacementService.CalculateVerticalPosition(anchorCenterY, 44, 1080, -200);
        var enlargedTop = TaskbarPlacementService.CalculateVerticalPosition(anchorCenterY, 132, 1080, -200);

        Assert.Equal(compactTop + 22, enlargedTop + 66);
    }

    [Fact]
    public void PhysicalDisplayMetricsAreConvertedToCurrentWindowDips()
    {
        var monitor = new TaskbarNativeMethods.NativeRect(0, 0, 1920, 1080);
        var workArea = new TaskbarNativeMethods.NativeRect(0, 0, 1920, 1008);

        var metrics = TaskbarPlacementService.ConvertPhysicalDisplayMetrics(monitor, workArea, 1.5);

        Assert.Equal(1280, metrics.Width);
        Assert.Equal(720, metrics.Height);
        Assert.Equal(672, metrics.WorkAreaHeight);
        Assert.Equal(1280, metrics.Right);
        Assert.Equal(720, metrics.Bottom);
    }

    [Theory]
    [InlineData(1, 1394, 420, 44)]
    [InlineData(1.25, 1383, 525, 55)]
    [InlineData(1.5, 1371, 630, 66)]
    [InlineData(2, 1348, 840, 88)]
    public void LogicalWindowBoundsStayWithinScreenAtSupportedDpiScales(
        double pixelsPerDip,
        int expectedTop,
        int expectedWidth,
        int expectedHeight)
    {
        const double physicalScreenHeight = 1440;
        const double logicalWindowHeight = 44;
        var logicalScreenHeight = physicalScreenHeight / pixelsPerDip;
        var logicalTop = TaskbarPlacementService.CalculateVerticalPosition(
            logicalScreenHeight - 24,
            logicalWindowHeight,
            logicalScreenHeight,
            0);

        var bounds = TaskbarPlacementService.ConvertLogicalWindowBounds(
            0,
            logicalTop,
            420,
            logicalWindowHeight,
            pixelsPerDip);

        Assert.Equal(expectedTop, bounds.Top);
        Assert.Equal(expectedWidth, bounds.Width);
        Assert.Equal(expectedHeight, bounds.Height);
        Assert.InRange(bounds.Top + bounds.Height, 1, (int)physicalScreenHeight);
    }
}
