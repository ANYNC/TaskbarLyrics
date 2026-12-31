using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Services;

namespace TaskbarLyrics.App;

public enum LyricsHorizontalAnchor
{
    Left,
    Center,
    Right
}

public enum LyricsTextAlignment
{
    Left = 0,
    Center = 1,
    Right = 2
}

public enum CoverPosition
{
    Left = 0,
    Right = 1
}

public enum ControlPanelTriggerMethod
{
    Click,
    Hover
}

internal enum ControlPanelTriggerArea { Cover, Lyrics }
internal enum ControlPanelActivation { Click, Hover, Keyboard }

public enum ForegroundColorMode
{
    Dark = 0,
    Light = 1,
    Custom = 2,
    System = 3,
    Background = 4
}

public enum SpectrumDisplayMode
{
    Disabled = -1,
    PureMusicOrNoLyrics,
    PureMusicOnly,
    Always,
    Custom
}

public enum ToolWindowTheme
{
    System,
    Light,
    Dark
}

public enum LyricsDisplayMode
{
    All,
    Selected
}

public enum FloatingWindowLayer
{
    Desktop,
    Window,
    Fullscreen
}

public sealed class AppSettings
{
    private static readonly string[] ReservedLegacyPlayerSources = ["QQMusic", "Netease", "Kugou", "Spotify", "Browser"];

    public const int MinimumPlayerLyricOffsetMilliseconds = -5000;
    public const int MaximumPlayerLyricOffsetMilliseconds = 5000;
    public const double ExtendedFontSizeMin = 6;
    public const double ExtendedFontSizeMax = 96;
    public const double DefaultFontSize = 14;
    public const double DefaultCoverSize = 34;
    public const double ExtendedCoverSizeMin = 12;
    public const double ExtendedCoverSizeMax = 200;
    public const double DefaultCoverGap = 8;
    public const double CoverGapMin = 0;
    public const double CoverGapMax = 240;
    public const double DefaultCoverCornerRadius = 6;
    public const double DefaultLyricsLayoutScalePercent = 100;
    public const double MinimumLyricsLayoutScalePercent = 25;
    public const double MaximumLyricsLayoutScalePercent = 300;
    public const int DefaultLyricRollDurationMs = 560;
    public const int DefaultSingleLineRollDurationMs = 560;
    public const int DefaultTranslationRollDurationMs = 600;
    public const int MinimumLyricRollDurationMs = 200;
    public const int MaximumLyricRollDurationMs = 1200;

    public const double DefaultWindowWidth = 420;
    public const double MinimumWindowWidth = 100;
    public const double MaximumWindowWidth = 1400;

    // The default presentation is embedded in the taskbar. Users can opt into
    // the unconstrained, top-level window through the settings page.
    public bool UseFloatingWindow { get; set; }

    public const double MinimumWindowOffset = -2000;
    public const double MaximumWindowOffset = 2000;

    public const string BundledFontFamily = "Source Han Sans SC";

    public const string DefaultFontFamily = BundledFontFamily;

    private const string LegacyDefaultFontFamily = "Source Han Sans SC, Source Han Sans CN, 思源黑体 CN, Microsoft YaHei UI, Microsoft YaHei";

    public const string DefaultFontWeight = "Bold";

    public const string DarkForegroundColor = "#FF111827";

    public const string LightForegroundColor = "#FFFFFFFF";

    public List<string> SourceRecognitionOrder { get; set; } = PlayerSourceIdentity.BuiltInOrder.ToList();

    public bool EnableNetease { get; set; } = true;

    public bool EnableQQMusic { get; set; } = true;

    public bool EnableKugou { get; set; } = true;

    public bool EnableSpotify { get; set; } = true;
    public bool EnableAppleMusic { get; set; } = true;
    public bool EnableSodaMusic { get; set; } = true;
    public bool EnableFoobar2000 { get; set; } = true;
    public bool EnableBrowser { get; set; }

    public Dictionary<string, PlayerSourceSettings> PlayerSources { get; set; } = CreateDefaultPlayerSources();
    public List<CustomPlayerSource> CustomPlayerSources { get; set; } = [];

    public bool EnableLocalLyrics { get; set; } = true;

    public List<string> LocalMusicFolders { get; set; } = new();

    public bool HasSeenGettingStarted { get; set; } = true;

    public bool HasCheckedNeteasePlugins { get; set; }

    public bool ShowLyricsOnStartup { get; set; } = true;

    public bool AutoHideWhenNoPlayback { get; set; } = true;

    public bool StartWithWindows { get; set; }


    public DateTimeOffset? LastUpdateCheckUtc { get; set; }

    public string LastNotifiedUpdateVersion { get; set; } = "";

    public string IgnoredUpdateVersion { get; set; } = "";

    public bool ShowLyricTranslation { get; set; }

    public bool ShowLyricSearchStatus { get; set; } = true;

    public int LyricMatchScoreThreshold { get; set; } = LyricMatchingPolicy.MinimumAcceptedMatchScore;

    public int LyricMatchPreferredScoreThreshold { get; set; } = LyricMatchingPolicy.ImmediateAcceptanceScore;

    public bool EnableWordScanning { get; set; } = true;

    public LyricRollEasingSettings LyricRollEasing
    {
        get;
        set => field = (value ?? LyricRollEasingSettings.CreateDefault()).Normalized();
    } = LyricRollEasingSettings.CreateDefault();

    public int LyricRollDurationMs
    {
        get;
        set => field = ClampLyricRollDurationMs(value);
    } = DefaultLyricRollDurationMs;

    public LyricRollEasingSettings SingleLineRollEasing
    {
        get;
        set => field = (value ?? LyricRollEasingSettings.CreateDefaultSingleLine()).Normalized();
    } = LyricRollEasingSettings.CreateDefaultSingleLine();

    public int SingleLineRollDurationMs
    {
        get;
        set => field = ClampLyricRollDurationMs(value);
    } = DefaultSingleLineRollDurationMs;

    public LyricRollEasingSettings TranslationRollEasing
    {
        get;
        set => field = (value ?? LyricRollEasingSettings.CreateDefault()).Normalized();
    } = LyricRollEasingSettings.CreateDefault();

    public int TranslationRollDurationMs
    {
        get;
        set => field = ClampLyricRollDurationMs(value);
    } = DefaultTranslationRollDurationMs;

    public ToolWindowTheme ToolWindowTheme { get; set; } = ToolWindowTheme.System;

    /// <summary>Interface-language catalog id, or empty to follow the system language at startup.</summary>
    public string UiLanguage { get; set; } = "";

    public SpectrumDisplayMode SpectrumDisplayMode { get; set; } = SpectrumDisplayMode.Disabled;

    public LyricsFallbackSettings? LyricsFallback { get; set; }

    internal LyricsFallbackSettings GetLyricsFallback() =>
        (LyricsFallback is { Version: 1 } ? LyricsFallback : LyricsFallbackSettings.FromLegacy(this)).Normalized();

    internal void SetLegacySpectrumMode(SpectrumDisplayMode mode)
    {
        if (!Enum.IsDefined(mode) || mode == SpectrumDisplayMode.Custom) return;
        SpectrumDisplayMode = mode;
        if (LyricsFallback is null) return;
        var rules = GetLyricsFallback();
        var nextPrimaryMode = mode == SpectrumDisplayMode.Always
            ? "Spectrum"
            : mode == SpectrumDisplayMode.Disabled
                ? (rules.PrimaryMode == "Spectrum" ? "Lyrics" : rules.PrimaryMode)
                : "Lyrics";
        LyricsFallback = rules with
        {
            PrimaryMode = nextPrimaryMode,
            Instrumental = mode == SpectrumDisplayMode.Always
                ? rules.Instrumental
                : rules.Instrumental with { UseSpectrum = mode != SpectrumDisplayMode.Disabled },
            NotFound = mode == SpectrumDisplayMode.Always
                ? rules.NotFound
                : rules.NotFound with { UseSpectrum = mode == SpectrumDisplayMode.PureMusicOrNoLyrics },
            SpectrumWithLyrics = false
        };
    }

    internal void SyncFallbackSpectrumMode()
    {
        if (LyricsFallback is null) return;
        var rules = GetLyricsFallback();
        LyricsFallback = rules;
        SpectrumDisplayMode = rules.PrimaryMode switch
        {
            "Spectrum" => SpectrumDisplayMode.Always,
            "Text" => SpectrumDisplayMode.Disabled,
            _ => rules.SpectrumWithLyrics && rules.Instrumental.UseSpectrum && rules.NotFound.UseSpectrum ? SpectrumDisplayMode.Always
                : !rules.SpectrumWithLyrics && rules.Instrumental.UseSpectrum && rules.NotFound.UseSpectrum ? SpectrumDisplayMode.PureMusicOrNoLyrics
                : !rules.SpectrumWithLyrics && rules.Instrumental.UseSpectrum && !rules.NotFound.UseSpectrum ? SpectrumDisplayMode.PureMusicOnly
                : !rules.UsesSpectrum ? SpectrumDisplayMode.Disabled : SpectrumDisplayMode.Custom
        };
    }

    public bool SpectrumAudioAccessGranted { get; set; }

    public SpectrumTuningSettings SpectrumTuning { get; set; } = SpectrumTuningSettings.CreateDefault();

    // Retained so existing settings.json files continue to round-trip without data loss.
    public bool UseSafeFontSizeRange { get; set; } = true;

    public double FontSize { get; set; } = DefaultFontSize;

    // Retained so existing settings.json files continue to round-trip without data loss.
    public bool UseSafeCoverSizeRange { get; set; } = true;

    public double CoverSize { get; set; } = DefaultCoverSize;

    public double CoverGap { get; set; } = DefaultCoverGap;

    public double CoverCornerRadius { get; set; } = DefaultCoverCornerRadius;

    public bool ShowCover { get; set; } = true;

    public bool SingleLineLyrics { get; set; }

    public bool EnableControlPanel { get; set; } = true;

    public ControlPanelTriggerMethod ControlPanelTriggerMethod { get; set; } = ControlPanelTriggerMethod.Hover;
    public bool ControlPanelTriggerCover { get; set; } = true;
    public bool ControlPanelTriggerLyrics { get; set; } = true;
    public bool ShowPlayerExtensions { get; set; } = true;
    public bool NeteaseOpenPlayerEnabled { get; set; } = true;
    public bool NeteasePlaybackOrderEnabled { get; set; } = true;
    public bool NeteaseFavoriteShortcutEnabled { get; set; } = true;
    public string NeteaseFavoriteShortcut { get; set; } = NeteasePlayerExtension.DefaultFavoriteShortcut;
    public string KugouFavoriteShortcut { get; set; } = KugouPlayerExtensionAdapter.DefaultFavoriteShortcut;
    public string QqMusicFavoriteShortcut { get; set; } = QqMusicPlayerExtensionAdapter.DefaultFavoriteShortcut;

    public void NormalizeControlPanelTriggers()
    {
        if (!Enum.IsDefined(ControlPanelTriggerMethod)) ControlPanelTriggerMethod = ControlPanelTriggerMethod.Hover;
        if (!ControlPanelTriggerLyrics && (!ControlPanelTriggerCover || !ShowCover))
        {
            if (ShowCover) ControlPanelTriggerCover = true;
            else ControlPanelTriggerLyrics = true;
        }
    }

    internal bool CanTriggerControlPanel(ControlPanelTriggerArea area, ControlPanelActivation activation)
    {
        if (!Enum.IsDefined(area) || !Enum.IsDefined(activation)) return false;
        if (UseFloatingWindow) return ShowCover && area == ControlPanelTriggerArea.Cover && activation == ControlPanelActivation.Click;
        return EnableControlPanel &&
            (area == ControlPanelTriggerArea.Cover ? ShowCover && ControlPanelTriggerCover : ControlPanelTriggerLyrics) &&
            (activation == ControlPanelActivation.Keyboard ||
                (activation == ControlPanelActivation.Hover) == (ControlPanelTriggerMethod == ControlPanelTriggerMethod.Hover));
    }

    public bool EnableFloatingControlPanel { get; set; } = true;

    public bool ShowFloatingPlayerExtensions { get; set; } = true;

    public bool ShowFloatingBackground { get; set; }

    public bool GetEnableControlPanel() => UseFloatingWindow ? EnableFloatingControlPanel : EnableControlPanel;

    // Old profiles can contain two different preferences. Pin their source on load
    // so changing window mode never overwrites the unused values.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? LegacyDisplayPreferencesFromFloating { get; set; }

    private bool ReadFloatingPreferences => LegacyDisplayPreferencesFromFloating ?? UseFloatingWindow;

    public bool GetShowPlayerExtensions() => ReadFloatingPreferences ? ShowFloatingPlayerExtensions : ShowPlayerExtensions;

    public const double DefaultEmbeddedPanelBrightness = DefaultFloatingPanelBrightness;
    public const double DefaultEmbeddedPanelTintOpacity = DefaultFloatingPanelTintOpacity;
    public const double DefaultEmbeddedPanelBlurAmount = DefaultFloatingPanelBlurAmount;
    public const double DefaultFloatingPanelBrightness = 0.25;
    public const double DefaultFloatingPanelTintOpacity = 0.55;
    public const double DefaultFloatingPanelBlurAmount = 32;

    public double EmbeddedPanelBrightness
    {
        get;
        set => field = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : DefaultEmbeddedPanelBrightness;
    } = DefaultEmbeddedPanelBrightness;

    public double EmbeddedPanelTintOpacity
    {
        get;
        set => field = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : DefaultEmbeddedPanelTintOpacity;
    } = DefaultEmbeddedPanelTintOpacity;

    public double EmbeddedPanelBlurAmount
    {
        get;
        set => field = double.IsFinite(value) ? Math.Clamp(value, 0, 64) : DefaultEmbeddedPanelBlurAmount;
    } = DefaultEmbeddedPanelBlurAmount;

    public double FloatingPanelBlurAmount
    {
        get;
        set => field = double.IsFinite(value) ? Math.Clamp(value, 0, 64) : DefaultFloatingPanelBlurAmount;
    } = DefaultFloatingPanelBlurAmount;

    public double FloatingPanelBrightness
    {
        get;
        set => field = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : DefaultFloatingPanelBrightness;
    } = DefaultFloatingPanelBrightness;

    public double FloatingPanelTintOpacity
    {
        get;
        set => field = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : DefaultFloatingPanelTintOpacity;
    } = DefaultFloatingPanelTintOpacity;

    public double LyricsLayoutScalePercent { get; set; } = DefaultLyricsLayoutScalePercent;

    public double FloatingLyricsLayoutScalePercent { get; set; } = DefaultLyricsLayoutScalePercent;

    public double GetLyricsLayoutScalePercent() => UseFloatingWindow ? FloatingLyricsLayoutScalePercent : LyricsLayoutScalePercent;

    public string FontFamily { get; set; } = DefaultFontFamily;

    public string FloatingFontFamily { get; set; } = DefaultFontFamily;

    public string GetFontFamily() => ReadFloatingPreferences ? FloatingFontFamily : FontFamily;

    public string FontWeight { get; set; } = DefaultFontWeight;

    public string FloatingFontWeight { get; set; } = DefaultFontWeight;

    public string GetFontWeight() => ReadFloatingPreferences ? FloatingFontWeight : FontWeight;

    public ForegroundColorMode ForegroundColorMode { get; set; } = ForegroundColorMode.System;

    public ForegroundColorMode FloatingForegroundColorMode { get; set; } = ForegroundColorMode.Background;

    public ForegroundColorMode GetForegroundColorMode() => UseFloatingWindow ? FloatingForegroundColorMode : ForegroundColorMode;

    public string ForegroundColor { get; set; } = LightForegroundColor;

    public string FloatingForegroundColor { get; set; } = LightForegroundColor;

    public string GetForegroundColor() => UseFloatingWindow ? FloatingForegroundColor : ForegroundColor;

    public bool ShowBackground { get; set; }

    public double BackgroundOpacity { get; set; } = 0.55;

    public bool ShowBorder { get; set; }

    public bool ShowTextShadow { get; set; }

    public bool FloatingShowTextShadow { get; set; }

    public bool GetShowTextShadow() => UseFloatingWindow ? FloatingShowTextShadow : ShowTextShadow;

    // Keep the existing persisted name for the embedded presentation.
    public double WindowWidth { get; set; } = DefaultWindowWidth;

    public double FloatingWindowWidth { get; set; } = DefaultWindowWidth;

    public double GetWindowWidth() => UseFloatingWindow ? FloatingWindowWidth : WindowWidth;

    public LyricsHorizontalAnchor HorizontalAnchor { get; set; } = LyricsHorizontalAnchor.Left;

    public bool TaskbarAvoidanceEnabled { get; set; } = true;

    public LyricsTextAlignment LyricsTextAlignment { get; set; } = LyricsTextAlignment.Left;

    public CoverPosition CoverPosition { get; set; } = CoverPosition.Left;

    public double XOffset { get; set; }

    public double YOffset { get; set; }

    // Null keeps the legacy coordinates until taskbar geometry is available.
    public double? TaskbarXAnchorPercent { get; set; }

    public double? TaskbarYAnchorPercent { get; set; }

    public bool ForceAlwaysOnTop { get; set; } = true;

    private FloatingWindowLayer? _floatingWindowLayer;

    // Missing/invalid new fields retain the legacy switch's behavior, independent of JSON field order.
    public FloatingWindowLayer FloatingWindowLayer
    {
        get => _floatingWindowLayer ?? (ForceAlwaysOnTop ? FloatingWindowLayer.Fullscreen : FloatingWindowLayer.Window);
        set => _floatingWindowLayer = Enum.IsDefined(value) ? value : null;
    }

    public LyricsDisplayMode LyricsDisplayMode { get; set; } = LyricsDisplayMode.All;

    public List<string> SelectedDisplayIds { get; set; } = new();

    public GlobalMediaHotkeySettings GlobalMediaHotkeys { get; set; } = new();

    public static string NormalizeFontFamily(string? fontFamily)
    {
        if (string.IsNullOrWhiteSpace(fontFamily))
        {
            return DefaultFontFamily;
        }

        var trimmed = fontFamily.Trim();
        if (string.Equals(trimmed, LegacyDefaultFontFamily, StringComparison.OrdinalIgnoreCase))
        {
            return BundledFontFamily;
        }

        var firstFamily = trimmed
            .Split(',', 2, StringSplitOptions.TrimEntries)[0]
            .Trim('"', '\'');
        return string.Equals(firstFamily, BundledFontFamily, StringComparison.OrdinalIgnoreCase)
            ? BundledFontFamily
            : trimmed;
    }

    public AppSettings Clone()
    {
        NormalizePlayerSources();
        NormalizeLyricsTextAlignment();
        NormalizeCoverPosition();
        NormalizeLyricMatchScoreThreshold();
        var cloned = (AppSettings)MemberwiseClone();
        cloned.SourceRecognitionOrder = SourceRecognitionOrder.ToList();
        cloned.CustomPlayerSources = CustomPlayerSources.ToList();
        cloned.PlayerSources = PlayerSources.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Clone(),
            StringComparer.OrdinalIgnoreCase);
        cloned.LocalMusicFolders = LocalMusicFolders.ToList();
        cloned.SelectedDisplayIds = (SelectedDisplayIds ?? []).ToList();
        cloned.SpectrumTuning = SpectrumTuning.Clone();
        cloned.LyricsFallback = LyricsFallback?.Normalized();
        cloned.LyricRollEasing = LyricRollEasing.Normalized();
        cloned.LyricRollDurationMs = ClampLyricRollDurationMs(LyricRollDurationMs);
        cloned.SingleLineRollEasing = SingleLineRollEasing.Normalized();
        cloned.SingleLineRollDurationMs = ClampLyricRollDurationMs(SingleLineRollDurationMs);
        cloned.TranslationRollEasing = TranslationRollEasing.Normalized();
        cloned.TranslationRollDurationMs = ClampLyricRollDurationMs(TranslationRollDurationMs);
        cloned.GlobalMediaHotkeys = (GlobalMediaHotkeys ?? new GlobalMediaHotkeySettings()).Clone();
        return cloned;
    }

    public void NormalizePlayerSources()
    {
        CustomPlayerSources = (CustomPlayerSources ?? [])
            .Where(source => source is not null && IsValidCustomSourceId(source.SourceAppUserModelId))
            .Select(source =>
            {
                var icon = CustomPlayerIcon.Normalize(source.IconDataUrl);
                var presetId = string.Empty;
                var presetColor = string.Empty;
                var hasPreset = icon.Length == 0 && PresetPlayerIcon.TryNormalize(
                    source.PresetIconId, source.PresetIconColor, out presetId, out presetColor);
                return new CustomPlayerSource(
                    source.SourceAppUserModelId.Trim(),
                    NormalizeCustomDisplayName(source.DisplayName, source.SourceAppUserModelId),
                    source.Enabled)
                {
                    IconDataUrl = icon,
                    PresetIconId = hasPreset ? presetId : string.Empty,
                    PresetIconColor = hasPreset ? presetColor : string.Empty
                };
            })
            .DistinctBy(source => source.SourceAppUserModelId, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var current = PlayerSources ?? new Dictionary<string, PlayerSourceSettings>();
        var normalized = CreateDefaultPlayerSources();
        foreach (var overridden in CustomPlayerSources.Select(source => PlayerSourceIdentity.NormalizeAdditional(source.SourceAppUserModelId)).OfType<string>())
        {
            normalized.Remove(overridden);
        }
        foreach (var custom in CustomPlayerSources)
        {
            normalized[custom.SourceAppUserModelId] = new PlayerSourceSettings();
        }
        foreach (var source in normalized.Keys.ToList())
        {
            if (current.TryGetValue(source, out var sourceSettings) && sourceSettings is not null)
            {
                normalized[source] = new PlayerSourceSettings
                {
                    LyricOffsetMilliseconds = ClampPlayerLyricOffset(sourceSettings.LyricOffsetMilliseconds),
                    SkipLyricSearch = sourceSettings.SkipLyricSearch,
                    LyricProviders = PlayerSourceSettings.NormalizeLyricProviders(sourceSettings.LyricProviders, source)
                };
            }
        }

        PlayerSources = normalized;
    }

    public bool AddCustomPlayerSource(string? sourceId, string? displayName, string? iconDataUrl = null,
        string? presetIconId = null, string? presetIconColor = null, bool enabled = true,
        IReadOnlyList<LyricProviderPreference>? lyricProviders = null)
    {
        if (!IsValidCustomSourceId(sourceId)) return false;
        if (!CustomPlayerIcon.TryNormalize(iconDataUrl, out var normalizedIcon) ||
            !PresetPlayerIcon.TryNormalize(presetIconId, presetIconColor, out var normalizedPresetId, out var normalizedPresetColor) ||
            (normalizedIcon.Length > 0 && normalizedPresetId.Length > 0) ||
            (lyricProviders is not null && !PlayerSourceSettings.IsValidLyricProviders(lyricProviders))) return false;
        NormalizePlayerSources();
        var id = sourceId!.Trim();
        if (CustomPlayerSources.Any(source => string.Equals(source.SourceAppUserModelId, id, StringComparison.OrdinalIgnoreCase))) return false;
        CustomPlayerSources.Add(new CustomPlayerSource(id, NormalizeCustomDisplayName(displayName, id), enabled)
        {
            IconDataUrl = normalizedIcon,
            PresetIconId = normalizedPresetId,
            PresetIconColor = normalizedPresetColor
        });
        PlayerSources[id] = new PlayerSourceSettings
        {
            LyricProviders = PlayerSourceSettings.NormalizeLyricProviders(lyricProviders)
        };
        SourceRecognitionOrder.Add(id);
        return true;
    }

    public bool RemoveCustomPlayerSource(string? sourceId)
    {
        var removed = CustomPlayerSources.RemoveAll(source => string.Equals(source.SourceAppUserModelId, sourceId, StringComparison.OrdinalIgnoreCase)) > 0;
        if (!removed) return false;
        PlayerSources.Remove(sourceId!);
        SourceRecognitionOrder.RemoveAll(source => string.Equals(source, sourceId, StringComparison.OrdinalIgnoreCase));
        return true;
    }

    public bool UpdateCustomPlayerSource(string? sourceId, string? displayName, string? iconDataUrl,
        string? presetIconId, string? presetIconColor)
    {
        if (string.IsNullOrWhiteSpace(sourceId) || string.IsNullOrWhiteSpace(displayName) ||
            displayName.Length > 80 || displayName.Any(char.IsControl) ||
            !CustomPlayerIcon.TryNormalize(iconDataUrl, out var normalizedIcon) ||
            !PresetPlayerIcon.TryNormalize(presetIconId, presetIconColor, out var normalizedPresetId, out var normalizedPresetColor) ||
            (normalizedIcon.Length > 0 && normalizedPresetId.Length > 0)) return false;

        NormalizePlayerSources();
        var index = CustomPlayerSources.FindIndex(source =>
            string.Equals(source.SourceAppUserModelId, sourceId, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;

        CustomPlayerSources[index] = CustomPlayerSources[index] with
        {
            DisplayName = displayName.Trim(),
            IconDataUrl = normalizedIcon,
            PresetIconId = normalizedPresetId,
            PresetIconColor = normalizedPresetColor
        };
        return true;
    }

    public bool SetCustomPlayerSourceEnabled(string? sourceId, bool enabled)
    {
        var index = CustomPlayerSources.FindIndex(source => string.Equals(source.SourceAppUserModelId, sourceId, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        CustomPlayerSources[index] = CustomPlayerSources[index] with { Enabled = enabled };
        return true;
    }

    private static bool IsValidCustomSourceId(string? sourceId) =>
        !string.IsNullOrWhiteSpace(sourceId) && sourceId.Length <= 256 &&
        !sourceId.Any(char.IsControl) && !ReservedLegacyPlayerSources.Contains(sourceId.Trim(), StringComparer.OrdinalIgnoreCase) &&
        !string.Equals(sourceId.Trim(), "neteasemusic", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeCustomDisplayName(string? name, string sourceId)
    {
        var value = name?.Trim();
        return !string.IsNullOrWhiteSpace(value) && value.Length <= 80 && !value.Any(char.IsControl)
            ? value
            : sourceId;
    }

    public void ResetWindowPresentation(bool floating)
    {
        var defaults = new AppSettings();
        if (floating)
        {
            FloatingWindowWidth = defaults.FloatingWindowWidth;
            FloatingLyricsLayoutScalePercent = defaults.FloatingLyricsLayoutScalePercent;
            EnableFloatingControlPanel = defaults.EnableFloatingControlPanel;
            ShowFloatingBackground = defaults.ShowFloatingBackground;
            ForceAlwaysOnTop = defaults.ForceAlwaysOnTop;
            FloatingWindowLayer = defaults.FloatingWindowLayer;
            FloatingPanelBlurAmount = defaults.FloatingPanelBlurAmount;
            FloatingPanelBrightness = defaults.FloatingPanelBrightness;
            FloatingPanelTintOpacity = defaults.FloatingPanelTintOpacity;
            FloatingForegroundColorMode = defaults.FloatingForegroundColorMode;
            FloatingForegroundColor = defaults.FloatingForegroundColor;
            FloatingShowTextShadow = defaults.FloatingShowTextShadow;
        }
        else
        {
            WindowWidth = defaults.WindowWidth;
            LyricsLayoutScalePercent = defaults.LyricsLayoutScalePercent;
            EnableControlPanel = defaults.EnableControlPanel;
            EmbeddedPanelBrightness = defaults.EmbeddedPanelBrightness;
            EmbeddedPanelTintOpacity = defaults.EmbeddedPanelTintOpacity;
            EmbeddedPanelBlurAmount = defaults.EmbeddedPanelBlurAmount;
            ControlPanelTriggerMethod = defaults.ControlPanelTriggerMethod;
            ControlPanelTriggerCover = defaults.ControlPanelTriggerCover;
            ControlPanelTriggerLyrics = defaults.ControlPanelTriggerLyrics;
            HorizontalAnchor = defaults.HorizontalAnchor;
            TaskbarAvoidanceEnabled = defaults.TaskbarAvoidanceEnabled;
            XOffset = defaults.XOffset;
            YOffset = defaults.YOffset;
            TaskbarXAnchorPercent = defaults.TaskbarXAnchorPercent;
            TaskbarYAnchorPercent = defaults.TaskbarYAnchorPercent;
            ShowBackground = defaults.ShowBackground;
            BackgroundOpacity = defaults.BackgroundOpacity;
            ShowBorder = defaults.ShowBorder;
            ForegroundColorMode = defaults.ForegroundColorMode;
            ForegroundColor = defaults.ForegroundColor;
            ShowTextShadow = defaults.ShowTextShadow;
        }
    }

    public void ResetLyricsLayoutBase()
    {
        FontSize = DefaultFontSize;
        CoverSize = DefaultCoverSize;
        CoverGap = DefaultCoverGap;
        CoverCornerRadius = DefaultCoverCornerRadius;
    }

    public void NormalizeLyricsLayout()
    {
        FontSize = ClampFontSize(FontSize);
        CoverSize = ClampCoverSize(CoverSize);
        CoverGap = ClampCoverGap(CoverGap);
        CoverCornerRadius = ClampCoverCornerRadius(CoverCornerRadius, CoverSize);
        LyricsLayoutScalePercent = ClampLyricsLayoutScalePercent(LyricsLayoutScalePercent);
        FloatingLyricsLayoutScalePercent = ClampLyricsLayoutScalePercent(FloatingLyricsLayoutScalePercent);
        NormalizeLyricsTextAlignment();
        NormalizeCoverPosition();
        NormalizeControlPanelTriggers();
        LyricRollEasing = LyricRollEasing.Normalized();
        LyricRollDurationMs = ClampLyricRollDurationMs(LyricRollDurationMs);
        SingleLineRollEasing = SingleLineRollEasing.Normalized();
        SingleLineRollDurationMs = ClampLyricRollDurationMs(SingleLineRollDurationMs);
        TranslationRollEasing = TranslationRollEasing.Normalized();
        TranslationRollDurationMs = ClampLyricRollDurationMs(TranslationRollDurationMs);
    }

    public static int ClampLyricRollDurationMs(int value) =>
        Math.Clamp(value, MinimumLyricRollDurationMs, MaximumLyricRollDurationMs);

    public void NormalizeCoverPosition()
    {
        if (!Enum.IsDefined(CoverPosition))
        {
            CoverPosition = CoverPosition.Left;
        }
    }

    public void NormalizeLyricsTextAlignment()
    {
        if (!Enum.IsDefined(LyricsTextAlignment))
        {
            LyricsTextAlignment = LyricsTextAlignment.Left;
        }
    }

    public void NormalizeDisplaySelection()
    {
        if (!Enum.IsDefined(LyricsDisplayMode))
        {
            LyricsDisplayMode = LyricsDisplayMode.All;
        }

        SelectedDisplayIds = (SelectedDisplayIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void NormalizeWindowLayout()
    {
        WindowWidth = double.IsFinite(WindowWidth)
            ? Math.Clamp(WindowWidth, MinimumWindowWidth, MaximumWindowWidth)
            : DefaultWindowWidth;
        FloatingWindowWidth = CalculateEffectiveWindowWidth(FloatingWindowWidth);
        XOffset = double.IsFinite(XOffset)
            ? Math.Clamp(XOffset, MinimumWindowOffset, MaximumWindowOffset)
            : 0;
        YOffset = double.IsFinite(YOffset)
            ? Math.Clamp(YOffset, MinimumWindowOffset, MaximumWindowOffset)
            : 0;
        TaskbarXAnchorPercent = NormalizeTaskbarAnchorPercent(TaskbarXAnchorPercent);
        TaskbarYAnchorPercent = NormalizeTaskbarAnchorPercent(TaskbarYAnchorPercent);
    }

    internal static double? NormalizeTaskbarAnchorPercent(double? percent) =>
        percent is { } value && double.IsFinite(value) ? Math.Clamp(value, 0, 100) : null;

    public int GetPlayerLyricOffsetMilliseconds(string? sourceApp)
    {
        var source = ResolvePlayerSourceName(sourceApp);
        if (source is null)
        {
            return 0;
        }

        return PlayerSources is not null &&
            PlayerSources.TryGetValue(source, out var sourceSettings) &&
            sourceSettings is not null
                ? ClampPlayerLyricOffset(sourceSettings.LyricOffsetMilliseconds)
                : GetDefaultPlayerLyricOffsetMilliseconds(source);
    }

    public void SetPlayerLyricOffsetMilliseconds(string? sourceApp, int value)
    {
        var source = ResolvePlayerSourceName(sourceApp);
        if (source is null)
        {
            return;
        }

        NormalizePlayerSources();
        PlayerSources[source].LyricOffsetMilliseconds = ClampPlayerLyricOffset(value);
    }

    public IReadOnlyList<LyricProviderPreference> GetPlayerLyricProviders(string? sourceApp)
    {
        var source = ResolvePlayerSourceName(sourceApp);
        return source is not null && PlayerSources is not null &&
            PlayerSources.TryGetValue(source, out var settings) && settings is not null
                ? PlayerSourceSettings.NormalizeLyricProviders(settings.LyricProviders, source)
                : PlayerSourceSettings.CreateDefaultLyricProviders(source);
    }

    public bool SetPlayerLyricProviders(string? sourceApp, IReadOnlyList<LyricProviderPreference>? providers)
    {
        var source = ResolvePlayerSourceName(sourceApp);
        if (source is null || !PlayerSourceSettings.IsValidLyricProviders(providers))
        {
            return false;
        }

        NormalizePlayerSources();
        PlayerSources[source].LyricProviders = providers!.Select(item => item with { }).ToList();
        return true;
    }

    internal static bool SupportsOfficialLyricLookup(string? source) => source is "QQMusic" or "Netease" or "Kugou";

    internal bool SetPlayerSkipLyricSearch(string? sourceApp, bool skip)
    {
        var source = ResolvePlayerSourceName(sourceApp);
        if (source is null || !SupportsOfficialLyricLookup(source)) return false;

        NormalizePlayerSources();
        PlayerSources[source].SkipLyricSearch = skip;
        return true;
    }

    public int GetLyricMatchScoreThreshold() =>
        LyricMatchingPolicy.NormalizeMinimumAcceptedMatchScore(LyricMatchScoreThreshold);

    public int GetLyricMatchPreferredScoreThreshold() =>
        LyricMatchingPolicy.NormalizeImmediateAcceptanceScore(
            LyricMatchPreferredScoreThreshold,
            LyricMatchScoreThreshold);

    public void NormalizeLyricMatchScoreThreshold()
    {
        (LyricMatchScoreThreshold, LyricMatchPreferredScoreThreshold) =
            LyricMatchingPolicy.NormalizeScoreThresholds(
                LyricMatchScoreThreshold,
                LyricMatchPreferredScoreThreshold);
    }

    public LyricSourceSelection GetLyricSourceSelection(string? sourceApp)
    {
        var source = ResolvePlayerSourceName(sourceApp);
        var providers = GetPlayerLyricProviders(sourceApp);
        var enabledOrder = providers.Where(item => item.Enabled)
            .Select(item => new LyricProviderId(item.ProviderId)).ToArray();
        // Keep the original shared-order cache scope; other orders and non-default thresholds have their own context.
        var defaults = PlayerSourceSettings.CreateDefaultLyricProviders();
        var isDefaultOrder = source is null || providers.SequenceEqual(defaults);
        var (threshold, preferredThreshold) = LyricMatchingPolicy.NormalizeScoreThresholds(
            LyricMatchScoreThreshold,
            LyricMatchPreferredScoreThreshold);
        var isDefaultThreshold = threshold == LyricMatchingPolicy.MinimumAcceptedMatchScore &&
            preferredThreshold == LyricMatchingPolicy.ImmediateAcceptanceScore;
        string? context = isDefaultOrder
            ? null
            : $"{source}:{string.Join(',', providers.Select(item => $"{item.ProviderId}:{(item.Enabled ? 1 : 0)}"))}";
        if (!isDefaultThreshold)
        {
            var thresholdScope = preferredThreshold == LyricMatchingPolicy.ImmediateAcceptanceScore
                ? $"minScore={threshold.ToString(CultureInfo.InvariantCulture)}"
                : $"minScore={threshold.ToString(CultureInfo.InvariantCulture)},prefScore={preferredThreshold.ToString(CultureInfo.InvariantCulture)}";
            context = context is null ? thresholdScope : $"{context}|{thresholdScope}";
        }
        return new LyricSourceSelection(enabledOrder, context)
        {
            PreferOfficialDirect = source is not null && SupportsOfficialLyricLookup(source)
                ? PlayerSources is null || !PlayerSources.TryGetValue(source, out var settings) || settings?.SkipLyricSearch != false
                : null
        };
    }

    public static int GetDefaultPlayerLyricOffsetMilliseconds(string? sourceApp)
    {
        return NormalizePlayerSourceName(sourceApp) switch
        {
            "QQMusic" => 0,
            "Netease" => 0,
            "Kugou" => 0,
            "Spotify" => 0,
            _ => 0
        };
    }

    public static int ClampPlayerLyricOffset(int value)
    {
        return Math.Clamp(value, MinimumPlayerLyricOffsetMilliseconds, MaximumPlayerLyricOffsetMilliseconds);
    }

    private static Dictionary<string, PlayerSourceSettings> CreateDefaultPlayerSources()
    {
        return PlayerSourceIdentity.BuiltInOrder.ToDictionary(
            source => source,
            source => new PlayerSourceSettings
            {
                LyricOffsetMilliseconds = GetDefaultPlayerLyricOffsetMilliseconds(source),
                LyricProviders = PlayerSourceSettings.CreateDefaultLyricProviders(source)
            },
            StringComparer.OrdinalIgnoreCase);
    }

    private static string? NormalizePlayerSourceName(string? sourceApp)
    {
        return sourceApp?.Trim().ToLowerInvariant() switch
        {
            "qqmusic" => "QQMusic",
            "netease" or "neteasemusic" => "Netease",
            "kugou" => "Kugou",
            "spotify" => "Spotify",
            "browser" => "Browser",
            _ => PlayerSourceIdentity.NormalizeAdditional(sourceApp)
        };
    }

    private string? ResolvePlayerSourceName(string? sourceApp) =>
        CustomPlayerSources.FirstOrDefault(source => string.Equals(source.SourceAppUserModelId, sourceApp, StringComparison.OrdinalIgnoreCase))?.SourceAppUserModelId ??
        NormalizePlayerSourceName(sourceApp);

    public static double ClampFontSize(double value)
    {
        return Math.Clamp(value, ExtendedFontSizeMin, ExtendedFontSizeMax);
    }

    public static double ClampCoverSize(double value)
    {
        return Math.Clamp(value, ExtendedCoverSizeMin, ExtendedCoverSizeMax);
    }

    public static double ClampCoverGap(double value)
    {
        return Math.Clamp(value, CoverGapMin, CoverGapMax);
    }

    public static double ClampCoverCornerRadius(double value, double coverSize)
    {
        var maxRadius = Math.Max(0, coverSize / 2);
        return Math.Clamp(value, 0, maxRadius);
    }

    public static double ClampLyricsLayoutScalePercent(double value)
    {
        return Math.Clamp(
            value,
            MinimumLyricsLayoutScalePercent,
            MaximumLyricsLayoutScalePercent);
    }

    public static double ClampEffectiveWindowWidth(double windowWidth, double maxWidth)
    {
        var width = CalculateEffectiveWindowWidth(windowWidth);
        if (!double.IsFinite(maxWidth) || maxWidth <= 0)
        {
            maxWidth = MaximumWindowWidth;
        }

        if (maxWidth < MinimumWindowWidth)
        {
            return maxWidth;
        }

        return Math.Clamp(width, MinimumWindowWidth, maxWidth);
    }

    public static double CalculateEffectiveWindowWidth(double windowWidth) => double.IsFinite(windowWidth)
        ? Math.Clamp(windowWidth, MinimumWindowWidth, MaximumWindowWidth) : DefaultWindowWidth;

}

public sealed class PlayerSourceSettings
{
    public int LyricOffsetMilliseconds { get; set; }
    public bool SkipLyricSearch { get; set; } = true;

    // An absent list is filled with the owning player's defaults during normalization.
    public List<LyricProviderPreference> LyricProviders { get; set; } = [];

    public static List<LyricProviderPreference> CreateDefaultLyricProviders(string? sourceApp = null) =>
        KnownLyricProviders.OnlineTrustOrder
            .OrderBy(provider => provider != KnownLyricProviders.LrcLib && provider != KnownLyricProviders.QQMusicV2 &&
                string.Equals(provider.Value, sourceApp, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .Select(provider => new LyricProviderPreference(provider.Value, true)).ToList();

    public static bool IsValidLyricProviders(IReadOnlyList<LyricProviderPreference>? providers) =>
        providers is not null && providers.Count == KnownLyricProviders.OnlineTrustOrder.Count && HasValidProviderIds(providers);

    private static bool HasValidProviderIds(IReadOnlyList<LyricProviderPreference> providers) =>
        providers.All(item => item is not null && KnownLyricProviders.OnlineTrustOrder.Any(
            known => string.Equals(known.Value, item.ProviderId, StringComparison.Ordinal))) &&
        providers.Select(item => item.ProviderId).Distinct(StringComparer.Ordinal).Count() == providers.Count;

    public static List<LyricProviderPreference> NormalizeLyricProviders(
        IReadOnlyList<LyricProviderPreference>? providers, string? sourceApp = null)
    {
        if (IsValidLyricProviders(providers))
        {
            return providers!.ToList();
        }

        if (providers is not null && providers.Count == KnownLyricProviders.OnlineTrustOrder.Count - 1 &&
            HasValidProviderIds(providers) && providers.All(item => item.ProviderId != KnownLyricProviders.QQMusicV2.Value))
        {
            var migrated = providers.ToList();
            var qqIndex = migrated.FindIndex(item => item.ProviderId == KnownLyricProviders.QQMusic.Value);
            migrated.Insert(qqIndex + 1, new(KnownLyricProviders.QQMusicV2.Value, migrated[qqIndex].Enabled));
            return migrated;
        }

        return CreateDefaultLyricProviders(sourceApp);
    }

    public PlayerSourceSettings Clone()
    {
        return new PlayerSourceSettings
        {
            LyricOffsetMilliseconds = LyricOffsetMilliseconds,
            SkipLyricSearch = SkipLyricSearch,
            LyricProviders = NormalizeLyricProviders(LyricProviders)
        };
    }
}

public sealed record LyricProviderPreference(string ProviderId, bool Enabled);

public sealed record CustomPlayerSource(string SourceAppUserModelId, string DisplayName, bool Enabled)
{
    public string IconDataUrl { get; init; } = string.Empty;
    public string PresetIconId { get; init; } = string.Empty;
    public string PresetIconColor { get; init; } = string.Empty;
}

public sealed record LyricRollEasingSettings
{
    public const double DefaultX1 = 0.22;
    public const double DefaultY1 = 0.72;
    public const double DefaultX2 = 0.24;
    public const double DefaultY2 = 1.0;

    public const double DefaultSingleLineX1 = 0.44;
    public const double DefaultSingleLineY1 = 0.94;
    public const double DefaultSingleLineX2 = 0.52;
    public const double DefaultSingleLineY2 = 0.98;

    public double X1 { get; init; } = DefaultX1;
    public double Y1 { get; init; } = DefaultY1;
    public double X2 { get; init; } = DefaultX2;
    public double Y2 { get; init; } = DefaultY2;

    public static LyricRollEasingSettings CreateDefault() => new();

    public static LyricRollEasingSettings CreateDefaultSingleLine() => new()
    {
        X1 = DefaultSingleLineX1,
        Y1 = DefaultSingleLineY1,
        X2 = DefaultSingleLineX2,
        Y2 = DefaultSingleLineY2
    };

    public LyricRollEasingSettings Normalized() => new()
    {
        X1 = ClampUnit(X1, DefaultX1),
        Y1 = ClampUnit(Y1, DefaultY1),
        X2 = ClampUnit(X2, DefaultX2),
        Y2 = ClampUnit(Y2, DefaultY2)
    };

    public string ToCssCubicBezier()
    {
        var normalized = Normalized();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"cubic-bezier({normalized.X1:0.###}, {normalized.Y1:0.###}, {normalized.X2:0.###}, {normalized.Y2:0.###})");
    }

    public static bool TryRead(JsonElement element, out LyricRollEasingSettings result)
    {
        result = CreateDefault();
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!TryReadFinite(element, "x1", out var x1) ||
            !TryReadFinite(element, "y1", out var y1) ||
            !TryReadFinite(element, "x2", out var x2) ||
            !TryReadFinite(element, "y2", out var y2))
        {
            return false;
        }

        result = new LyricRollEasingSettings
        {
            X1 = ClampUnit(x1, DefaultX1),
            Y1 = ClampUnit(y1, DefaultY1),
            X2 = ClampUnit(x2, DefaultX2),
            Y2 = ClampUnit(y2, DefaultY2)
        };
        return true;
    }

    private static bool TryReadFinite(JsonElement obj, string name, out double value)
    {
        value = 0;
        if (!obj.TryGetProperty(name, out var prop))
        {
            var pascal = char.ToUpperInvariant(name[0]) + name[1..];
            if (!obj.TryGetProperty(pascal, out prop))
            {
                return false;
            }
        }

        if (prop.ValueKind == JsonValueKind.Number &&
            prop.TryGetDouble(out var parsed) &&
            double.IsFinite(parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    private static double ClampUnit(double value, double fallback) =>
        double.IsFinite(value)
            ? Math.Round(Math.Clamp(value, 0, 1), 3, MidpointRounding.AwayFromZero)
            : fallback;
}
