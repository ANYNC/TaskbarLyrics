namespace TaskbarLyrics.App;

internal static class ForegroundColorPolicy
{
    private const double PrimaryTextOpacityRatio = 0.90;
    private const double SecondaryTextOpacityRatio = 0.60;
    private const double TranslationTextOpacityRatio = 0.70;

    public static bool ApplyStartup(AppSettings settings, bool systemUsesLightTheme)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var embeddedMode = settings.ForegroundColorMode;
        var embeddedColor = settings.ForegroundColor;
        var embeddedChanged = ApplyStartupForMode(ref embeddedMode, ref embeddedColor, systemUsesLightTheme);
        settings.ForegroundColorMode = embeddedMode;
        settings.ForegroundColor = embeddedColor;

        var floatingMode = settings.FloatingForegroundColorMode;
        var floatingColor = settings.FloatingForegroundColor;
        var floatingChanged = ApplyStartupForMode(ref floatingMode, ref floatingColor, systemUsesLightTheme);
        settings.FloatingForegroundColorMode = floatingMode;
        settings.FloatingForegroundColor = floatingColor;

        return settings.UseFloatingWindow ? floatingChanged : embeddedChanged;
    }

    public static bool ApplySystemTheme(AppSettings settings, bool systemUsesLightTheme)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var embeddedColor = settings.ForegroundColor;
        var embeddedChanged = settings.ForegroundColorMode == ForegroundColorMode.System &&
            ApplySelectedModeForMode(settings.ForegroundColorMode, ref embeddedColor, systemUsesLightTheme);
        if (embeddedChanged)
        {
            settings.ForegroundColor = embeddedColor;
        }

        var floatingColor = settings.FloatingForegroundColor;
        var floatingChanged = settings.FloatingForegroundColorMode == ForegroundColorMode.System &&
            ApplySelectedModeForMode(settings.FloatingForegroundColorMode, ref floatingColor, systemUsesLightTheme);
        if (floatingChanged)
        {
            settings.FloatingForegroundColor = floatingColor;
        }

        return settings.UseFloatingWindow ? floatingChanged : embeddedChanged;
    }

    public static bool ApplySelectedMode(AppSettings settings, bool systemUsesLightTheme, bool? forFloating = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var targetFloating = forFloating ?? settings.UseFloatingWindow;
        if (targetFloating)
        {
            var color = settings.FloatingForegroundColor;
            var changed = ApplySelectedModeForMode(settings.FloatingForegroundColorMode, ref color, systemUsesLightTheme);
            if (changed)
            {
                settings.FloatingForegroundColor = color;
            }
            return changed;
        }

        var embeddedColor = settings.ForegroundColor;
        var embeddedChanged = ApplySelectedModeForMode(settings.ForegroundColorMode, ref embeddedColor, systemUsesLightTheme);
        if (embeddedChanged)
        {
            settings.ForegroundColor = embeddedColor;
        }
        return embeddedChanged;
    }

    public static string GetRenderColor(AppSettings settings) =>
        settings.GetForegroundColorMode() == ForegroundColorMode.Background
            ? GetPresetColor(App.IsSystemUiUsingLightTheme())
            : settings.GetForegroundColor();

    private static bool ApplyStartupForMode(
        ref ForegroundColorMode mode,
        ref string color,
        bool systemUsesLightTheme)
    {
        if (mode != ForegroundColorMode.Background &&
            IsLegacyCustomForeground(color))
        {
            mode = ForegroundColorMode.Custom;
            return false;
        }

        if (!Enum.IsDefined(mode))
        {
            mode = ForegroundColorMode.System;
        }

        return ApplySelectedModeForMode(mode, ref color, systemUsesLightTheme);
    }

    private static bool ApplySelectedModeForMode(
        ForegroundColorMode mode,
        ref string color,
        bool systemUsesLightTheme)
    {
        var nextColor = mode switch
        {
            ForegroundColorMode.Dark => AppSettings.DarkForegroundColor,
            ForegroundColorMode.Light => AppSettings.LightForegroundColor,
            ForegroundColorMode.System => systemUsesLightTheme
                ? AppSettings.DarkForegroundColor
                : AppSettings.LightForegroundColor,
            _ => null
        };
        if (nextColor is null ||
            string.Equals(color, nextColor, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        color = nextColor;
        return true;
    }

    public static string GetPresetColor(bool useDarkText) =>
        useDarkText ? AppSettings.DarkForegroundColor : AppSettings.LightForegroundColor;

    public static System.Windows.Media.Color CreatePrimaryColor(System.Windows.Media.Color foregroundColor)
    {
        return CreateAlphaScaledColor(foregroundColor, PrimaryTextOpacityRatio);
    }

    public static System.Windows.Media.Color CreateSecondaryColor(System.Windows.Media.Color primaryColor)
    {
        return CreateAlphaScaledColor(primaryColor, SecondaryTextOpacityRatio);
    }

    public static System.Windows.Media.Color CreateTranslationColor(System.Windows.Media.Color primaryColor)
    {
        return CreateAlphaScaledColor(primaryColor, TranslationTextOpacityRatio);
    }

    public static System.Windows.Media.Color CreateWordScanOverlayColor(System.Windows.Media.Color foregroundColor)
    {
        var primaryAlpha = CreatePrimaryColor(foregroundColor).A;
        var secondaryAlpha = CreateSecondaryColor(foregroundColor).A;
        if (primaryAlpha <= secondaryAlpha || secondaryAlpha == byte.MaxValue)
        {
            return System.Windows.Media.Color.FromArgb(0, foregroundColor.R, foregroundColor.G, foregroundColor.B);
        }

        var overlayAlpha = (primaryAlpha - secondaryAlpha) * byte.MaxValue /
            (byte.MaxValue - secondaryAlpha);
        return System.Windows.Media.Color.FromArgb(
            (byte)Math.Clamp(overlayAlpha, 0, byte.MaxValue),
            foregroundColor.R,
            foregroundColor.G,
            foregroundColor.B);
    }

    private static System.Windows.Media.Color CreateAlphaScaledColor(
        System.Windows.Media.Color primaryColor,
        double opacityRatio)
    {
        return System.Windows.Media.Color.FromArgb(
            (byte)Math.Clamp((int)(primaryColor.A * opacityRatio), 0, 255),
            primaryColor.R,
            primaryColor.G,
            primaryColor.B);
    }

    private static bool IsLegacyCustomForeground(string? color)
    {
        var normalized = NormalizeColor(color);
        return !string.Equals(normalized, AppSettings.DarkForegroundColor, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(normalized, AppSettings.LightForegroundColor, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return AppSettings.LightForegroundColor;
        }

        var trimmed = color.Trim();
        return trimmed.Length == 7 && trimmed.StartsWith('#')
            ? $"#FF{trimmed[1..]}"
            : trimmed;
    }
}
