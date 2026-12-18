using System.IO;
using System.Text.Json;

using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;

    public SettingsStore(string filePath)
    {
        _filePath = filePath;
    }

    internal bool LoadFailed { get; private set; }

    public AppSettings Load()
    {
        LoadFailed = false;
        try
        {
            if (!File.Exists(_filePath))
            {
                return new AppSettings { HasSeenGettingStarted = false };
            }

            var json = File.ReadAllText(_filePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            using var document = JsonDocument.Parse(json);
            MigrateLegacySpectrumSettings(document.RootElement, settings);
            MigrateSpectrumAudioAccess(document.RootElement, settings);
            if (settings.LyricsFallback is not null)
            {
                settings.LyricsFallback = settings.GetLyricsFallback();
                if (ShouldMigrateLegacySpectrumWithLyrics(document.RootElement, settings.LyricsFallback))
                {
                    settings.LyricsFallback = settings.LyricsFallback with
                    {
                        PrimaryMode = "Spectrum",
                        SpectrumWithLyrics = false
                    };
                }
                if (!settings.SpectrumAudioAccessGranted) settings.SetLegacySpectrumMode(SpectrumDisplayMode.Disabled);
                settings.SyncFallbackSpectrumMode();
            }
            MigrateTaskbarPresentation(document.RootElement, settings);
            if (!document.RootElement.TryGetProperty(nameof(AppSettings.FloatingWindowWidth), out _))
                settings.FloatingWindowWidth = settings.WindowWidth;
            if (!document.RootElement.TryGetProperty(nameof(AppSettings.FloatingLyricsLayoutScalePercent), out _))
                settings.FloatingLyricsLayoutScalePercent = settings.LyricsLayoutScalePercent;
            if (!document.RootElement.TryGetProperty(nameof(AppSettings.EnableFloatingControlPanel), out _))
                settings.EnableFloatingControlPanel = settings.EnableControlPanel;
            if (!document.RootElement.TryGetProperty(nameof(AppSettings.ShowFloatingPlayerExtensions), out _))
                settings.ShowFloatingPlayerExtensions = settings.ShowPlayerExtensions;
            if (!document.RootElement.TryGetProperty(nameof(AppSettings.FloatingFontFamily), out _))
                settings.FloatingFontFamily = settings.FontFamily;
            if (!document.RootElement.TryGetProperty(nameof(AppSettings.FloatingFontWeight), out _))
                settings.FloatingFontWeight = settings.FontWeight;
            if (settings.FontFamily != settings.FloatingFontFamily ||
                settings.FontWeight != settings.FloatingFontWeight ||
                settings.ShowPlayerExtensions != settings.ShowFloatingPlayerExtensions)
            {
                settings.LegacyDisplayPreferencesFromFloating ??= settings.UseFloatingWindow;
            }
            if (!document.RootElement.TryGetProperty(nameof(AppSettings.FloatingForegroundColorMode), out _))
                settings.FloatingForegroundColorMode = settings.ForegroundColorMode;
            if (!document.RootElement.TryGetProperty(nameof(AppSettings.FloatingForegroundColor), out _))
                settings.FloatingForegroundColor = settings.ForegroundColor;
            if (!document.RootElement.TryGetProperty(nameof(AppSettings.FloatingShowTextShadow), out _))
                settings.FloatingShowTextShadow = settings.ShowTextShadow;
            settings.UiLanguage = Text.NormalizeLanguagePreference(settings.UiLanguage);
            settings.NormalizePlayerSources();
            settings.NormalizeLyricMatchScoreThreshold();
            settings.NormalizeLyricsLayout();
            settings.NormalizeDisplaySelection();
            settings.NormalizeWindowLayout();
            return settings;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            LoadFailed = true;
            Log.Warn($"Failed to load settings from '{_filePath}': {exception.Message}");
            return new AppSettings();
        }
    }

    public bool Save(AppSettings settings)
    {
        string? temporaryPath = null;
        try
        {
            settings.SyncFallbackSpectrumMode();
            settings.NormalizePlayerSources();
            settings.NormalizeLyricMatchScoreThreshold();
            settings.NormalizeLyricsLayout();
            settings.NormalizeDisplaySelection();
            settings.NormalizeWindowLayout();
            settings.UiLanguage = Text.NormalizeLanguagePreference(settings.UiLanguage);
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var settingsDirectory = string.IsNullOrWhiteSpace(directory)
                ? AppContext.BaseDirectory
                : directory;
            temporaryPath = Path.Combine(
                settingsDirectory,
                $".{Path.GetFileName(_filePath)}.{Guid.NewGuid():N}.tmp");
            var serializedSettings = JsonSerializer.SerializeToUtf8Bytes(settings, SerializerOptions);
            using (var stream = new FileStream(
                       temporaryPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       bufferSize: 4096,
                       FileOptions.WriteThrough))
            {
                stream.Write(serializedSettings);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, _filePath, overwrite: true);
            temporaryPath = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Log.Error($"Failed to save settings to '{_filePath}': {exception}");
            return false;
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(temporaryPath))
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Log.Warn($"Failed to remove temporary settings file '{temporaryPath}': {exception.Message}");
                }
            }
        }
    }

    private static bool ShouldMigrateLegacySpectrumWithLyrics(JsonElement root, LyricsFallbackSettings rules) =>
        rules.SpectrumWithLyrics &&
        root.TryGetProperty(nameof(AppSettings.LyricsFallback), out var fallbackElement) &&
        fallbackElement.ValueKind == JsonValueKind.Object &&
        !fallbackElement.TryGetProperty(nameof(LyricsFallbackSettings.PrimaryMode), out _);

    private static void MigrateLegacySpectrumSettings(JsonElement root, AppSettings settings)
    {
        if (!root.TryGetProperty("EnableSpectrum", out var enabledElement) ||
            enabledElement.ValueKind is not JsonValueKind.True and not JsonValueKind.False)
        {
            return;
        }

        if (!enabledElement.GetBoolean())
        {
            settings.SpectrumDisplayMode = SpectrumDisplayMode.Disabled;
        }
    }

    private static void MigrateSpectrumAudioAccess(JsonElement root, AppSettings settings)
    {
        if (root.TryGetProperty(nameof(AppSettings.SpectrumAudioAccessGranted), out _))
        {
            return;
        }

        settings.SpectrumAudioAccessGranted = false;
        settings.SpectrumDisplayMode = SpectrumDisplayMode.Disabled;
    }

    private static void MigrateTaskbarPresentation(JsonElement root, AppSettings settings)
    {
        if (TryReadBoolean(root, nameof(AppSettings.UseFloatingWindow), out _))
        {
            return;
        }

        if (!TryReadBoolean(root, "TaskbarEmbeddingEnabled", out var legacyEmbeddingEnabled))
        {
            // New installations intentionally keep AppSettings' embedded default.
            return;
        }

        settings.UseFloatingWindow = !legacyEmbeddingEnabled;
        if (!legacyEmbeddingEnabled)
        {
            return;
        }

        if (TryReadDouble(root, "EmbeddedTaskbarWidth", out var embeddedWidth))
        {
            settings.WindowWidth = ConvertLegacyEmbeddedWidthToBaseWidth(
                embeddedWidth,
                settings.LyricsLayoutScalePercent);
        }

        if (TryReadDouble(root, "EmbeddedTaskbarHorizontalOffset", out var horizontalOffset))
        {
            settings.XOffset = horizontalOffset;
        }

        if (TryReadDouble(root, "EmbeddedTaskbarVerticalOffset", out var verticalOffset))
        {
            settings.YOffset = verticalOffset;
        }
    }

    private static double ConvertLegacyEmbeddedWidthToBaseWidth(
        double legacyEffectiveWidth,
        double scalePercent)
    {
        var scale = AppSettings.ClampLyricsLayoutScalePercent(scalePercent) / 100.0;
        var effectiveWidth = double.IsFinite(legacyEffectiveWidth)
            ? legacyEffectiveWidth
            : AppSettings.DefaultWindowWidth;
        return Math.Clamp(
            effectiveWidth / scale,
            AppSettings.MinimumWindowWidth,
            AppSettings.MaximumWindowWidth);
    }

    private static bool TryReadBoolean(JsonElement root, string propertyName, out bool value)
    {
        value = false;
        if (!root.TryGetProperty(propertyName, out var element))
        {
            return false;
        }

        if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            value = element.GetBoolean();
            return true;
        }

        return element.ValueKind == JsonValueKind.String &&
            bool.TryParse(element.GetString(), out value);
    }

    private static bool TryReadDouble(JsonElement root, string propertyName, out double value)
    {
        value = 0;
        if (!root.TryGetProperty(propertyName, out var element))
        {
            return false;
        }

        if (element.ValueKind == JsonValueKind.Number &&
            element.TryGetDouble(out value) &&
            double.IsFinite(value))
        {
            return true;
        }

        return element.ValueKind == JsonValueKind.String &&
            double.TryParse(
                element.GetString(),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out value) &&
            double.IsFinite(value);
    }
}
