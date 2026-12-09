using System.Globalization;
using System.Windows.Media;

namespace TaskbarLyrics.App;

internal static class LyricsStyleScriptFactory
{
    public static string Create(AppSettings settings, double pixelsPerDip, TaskbarBounds? taskbar = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.NormalizeLyricsTextAlignment();
        settings.NormalizeCoverPosition();
        var colors = CreateColors(ForegroundColorPolicy.GetRenderColor(settings));
        var metrics = LyricsLayoutMetrics.Create(settings, pixelsPerDip, taskbar);
        var stylePayload = new
        {
            hostPixelsPerDip = double.IsFinite(pixelsPerDip) && pixelsPerDip > 0 ? pixelsPerDip : 1,
            fontFamily = AppSettings.NormalizeFontFamily(settings.GetFontFamily()),
            layoutScalePercent = metrics.ScalePercent,
            fontSize = metrics.FontSize,
            verticalTaskbar = metrics.IsVertical,
            singleLine = metrics.IsSingleLine,
            showLyricSearchStatus = settings.LyricsFallback is not null || settings.ShowLyricSearchStatus,
            fallbackDisplayConfigured = settings.LyricsFallback is not null,
            showCover = settings.ShowCover,
            coverPosition = settings.CoverPosition,
            coverTheme = NativeWindowTheme.IsLight ? "light" : "dark",
            enableControlPanel = settings.UseFloatingWindow || settings.GetEnableControlPanel(),
            floatingControlPanel = settings.UseFloatingWindow,
            floatingInputPassthrough = settings.UseFloatingWindow && !settings.EnableFloatingControlPanel,
            controlPanelTriggerMethod = settings.ControlPanelTriggerMethod,
            controlPanelTriggerCover = settings.ControlPanelTriggerCover,
            controlPanelTriggerLyrics = settings.ControlPanelTriggerLyrics,
            coverSize = metrics.CoverSize,
            coverGap = metrics.CoverGap,
            coverCornerRadius = metrics.CoverCornerRadius,
            viewportDescenderBuffer = metrics.ViewportDescenderBuffer,
            lyricsPaneHeight = metrics.LyricsPaneHeight,
            layoutHorizontalPadding = metrics.LayoutHorizontalPadding,
            lyricsPaneTopPadding = metrics.LyricsPaneTopPadding,
            lyricsPaneRightPadding = metrics.LyricsPaneRightPadding,
            lyricsPaneLeftPadding = metrics.LyricsPaneLeftPadding,
            primaryOffsetY = metrics.PrimaryOffsetY,
            secondaryOffsetY = metrics.SecondaryOffsetY,
            lineTextBottomPadding = metrics.LineTextBottomPadding,
            surfaceRadius = metrics.SurfaceRadius,
            layerTransitionOffset = metrics.LayerTransitionOffset,
            coverFallbackFontSize = metrics.CoverFallbackFontSize,
            spectrumWidth = metrics.SpectrumWidth,
            spectrumHeight = metrics.SpectrumHeight,
            spectrumGap = metrics.SpectrumGap,
            spectrumBarWidth = metrics.SpectrumBarWidth,
            spectrumBarHeight = metrics.SpectrumBarHeight,
            spectrumLowHeight = metrics.SpectrumLowHeight,
            spectrumHighHeight = metrics.SpectrumHighHeight,
            spectrumMiddleHeight = metrics.SpectrumMiddleHeight,
            fontWeight = settings.GetFontWeight(),
            adaptiveForeground = settings.GetForegroundColorMode() == ForegroundColorMode.Background,
            colors.primaryColor,
            colors.secondaryColor,
            colors.translationColor,
            colors.wordScanOverlayColor,
            surfaceColor = !settings.UseFloatingWindow && settings.ShowBackground
                ? $"rgba(18, 18, 24, {Math.Clamp(settings.BackgroundOpacity, 0, 1).ToString("0.####", CultureInfo.InvariantCulture)})"
                : "transparent",
            surfaceShadow = !settings.UseFloatingWindow && settings.ShowBorder
                ? "inset 0 0 0 1px rgba(255, 255, 255, 0.16)"
                : "none",
            textShadow = settings.GetShowTextShadow()
                ? "0 1px 3px rgba(0, 0, 0, 0.2)"
                : "none",
            textAlignment = settings.LyricsTextAlignment,
            rollTimingFunction = settings.LyricRollEasing.ToCssCubicBezier(),
            rollDurationMs = AppSettings.ClampLyricRollDurationMs(settings.LyricRollDurationMs),
            singleLineRollTimingFunction = settings.SingleLineRollEasing.ToCssCubicBezier(),
            singleLineRollDurationMs = AppSettings.ClampLyricRollDurationMs(settings.SingleLineRollDurationMs),
            translationRollTimingFunction = settings.TranslationRollEasing.ToCssCubicBezier(),
            translationRollDurationMs = AppSettings.ClampLyricRollDurationMs(settings.TranslationRollDurationMs)
        };

        return WebViewMessageScriptFactory.Dispatch("taskbarLyrics", "style", stylePayload);
    }

    public static string SetAdaptiveForeground(bool useDarkText, bool confirming, bool samplingPaused = false)
    {
        var colors = CreateColors(ForegroundColorPolicy.GetPresetColor(useDarkText));
        return WebViewMessageScriptFactory.Dispatch("taskbarLyrics", "adaptiveForeground", new
        {
            colors.primaryColor,
            colors.secondaryColor,
            colors.translationColor,
            colors.wordScanOverlayColor,
            confirming,
            samplingPaused
        });
    }

    public static string RequestLyricBackgroundSample(bool resumeSampling = false) =>
        WebViewMessageScriptFactory.Dispatch("taskbarLyrics", "resampleLyricBackground", new { resumeSampling });

    private static (string primaryColor, string secondaryColor, string translationColor, string wordScanOverlayColor)
        CreateColors(string color)
    {
        var foreground = ParseColor(color);
        return (ToCssColor(ForegroundColorPolicy.CreatePrimaryColor(foreground)),
            ToCssColor(ForegroundColorPolicy.CreateSecondaryColor(foreground)),
            ToCssColor(ForegroundColorPolicy.CreateTranslationColor(foreground)),
            ToCssColor(ForegroundColorPolicy.CreateWordScanOverlayColor(foreground)));
    }

    private static System.Windows.Media.Color ParseColor(string color)
    {
        try
        {
            return new BrushConverter().ConvertFromString(color) is SolidColorBrush brush
                ? brush.Color
                : Colors.White;
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or NotSupportedException)
        {
            return Colors.White;
        }
    }

    private static string ToCssColor(System.Windows.Media.Color color) =>
        $"rgba({color.R}, {color.G}, {color.B}, {(color.A / 255.0).ToString("0.###", CultureInfo.InvariantCulture)})";
}

internal readonly record struct LyricsPresentationCommand(string Slot, string Script);
