using System.IO;
using System.Text.Json;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class WindowPresentationSettingsTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ExistingScaleAndControlPreferenceSeedFloatingOnlyWhenFieldsAreAbsent(bool floating, bool explicitFields)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, $"mode-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "settings.json");
            File.WriteAllText(path, $"{{\"UseFloatingWindow\":{floating.ToString().ToLowerInvariant()},\"LyricsLayoutScalePercent\":125,\"EnableControlPanel\":false" +
                (explicitFields ? ",\"FloatingLyricsLayoutScalePercent\":160,\"EnableFloatingControlPanel\":true}" : "}"));
            var store = new SettingsStore(path);
            var loaded = store.Load();
            Assert.Equal(125, loaded.LyricsLayoutScalePercent);
            Assert.False(loaded.EnableControlPanel);
            Assert.Equal(explicitFields ? 160 : 125, loaded.FloatingLyricsLayoutScalePercent);
            Assert.Equal(explicitFields, loaded.EnableFloatingControlPanel);
            loaded.LyricsLayoutScalePercent = 75;
            loaded.EnableControlPanel = true;
            Assert.True(store.Save(loaded));
            var reloaded = store.Load();
            Assert.Equal(75, reloaded.LyricsLayoutScalePercent);
            Assert.Equal(explicitFields ? 160 : 125, reloaded.FloatingLyricsLayoutScalePercent);
            Assert.Equal(explicitFields, reloaded.EnableFloatingControlPanel);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacySharedChoicesSurviveModeChangesResetAndReload(bool floating)
    {
        var directory = Directory.CreateTempSubdirectory("shared-display-");
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                UseFloatingWindow = floating,
                FontFamily = "Segoe UI",
                FloatingFontFamily = "KaiTi",
                FontWeight = "Normal",
                FloatingFontWeight = "Medium",
                ShowPlayerExtensions = false,
                ShowFloatingPlayerExtensions = true
            }));
            var store = new SettingsStore(path);
            var settings = store.Load();
            settings.UseFloatingWindow = !floating;
            settings.ResetWindowPresentation(!floating);
            Assert.True(store.Save(settings));
            var restored = store.Load();
            Assert.Equal(floating ? "KaiTi" : "Segoe UI", restored.GetFontFamily());
            Assert.Equal(floating ? "Medium" : "Normal", restored.GetFontWeight());
            Assert.Equal(floating, restored.GetShowPlayerExtensions());
            Assert.Equal("Segoe UI", restored.FontFamily);
            Assert.Equal("KaiTi", restored.FloatingFontFamily);
            Assert.False(restored.ShowPlayerExtensions);
            Assert.True(restored.ShowFloatingPlayerExtensions);

            restored.UseFloatingWindow = true;
            restored.FloatingLyricsLayoutScalePercent = 25;
            var metrics = LyricsLayoutMetrics.Create(restored);
            if (floating)
                Assert.True(metrics.DesiredWindowHeight >= FloatingLyricsPanelPlacement.MinimumFloatingExtensionLyricsHeight);
            else
                Assert.Equal(25, metrics.ScalePercent);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResetRestoresOnlyTheRequestedModeAndKeepsSharedAppearance(bool floating)
    {
        var settings = new AppSettings
        {
            UseFloatingWindow = !floating,
            WindowWidth = 620,
            FloatingWindowWidth = 800,
            LyricsLayoutScalePercent = 75,
            FloatingLyricsLayoutScalePercent = 160,
            EnableControlPanel = false,
            EnableFloatingControlPanel = false,
            ShowFloatingBackground = true,
            ForceAlwaysOnTop = false,
            HorizontalAnchor = LyricsHorizontalAnchor.Right,
            XOffset = -42,
            YOffset = 2,
            ShowBackground = true,
            BackgroundOpacity = 0.8,
            ShowBorder = true,
            FloatingPanelBlurAmount = 8,
            FloatingPanelBrightness = 0.2,
            FloatingPanelTintOpacity = 0.3,
            EmbeddedPanelBlurAmount = 12,
            EmbeddedPanelBrightness = 0.8,
            EmbeddedPanelTintOpacity = 0.6,
            FontSize = 20,
            CoverSize = 44,
            CoverGap = 12,
            CoverCornerRadius = 9,
            ShowCover = false,
            FontFamily = "Segoe UI",
            FloatingFontFamily = "Microsoft YaHei UI",
            FontWeight = "Light",
            FloatingFontWeight = "Medium",
            ForegroundColorMode = ForegroundColorMode.Custom,
            FloatingForegroundColorMode = ForegroundColorMode.Dark,
            ForegroundColor = "#FF112233",
            FloatingForegroundColor = "#FF445566",
            ShowTextShadow = true,
            FloatingShowTextShadow = true,
            LyricsDisplayMode = LyricsDisplayMode.Selected,
            SelectedDisplayIds = ["monitor-A"]
        };
        var before = JsonSerializer.SerializeToElement(settings);
        var defaults = JsonSerializer.SerializeToElement(new AppSettings());
        string[] resetKeys = floating
            ? ["FloatingWindowWidth", "FloatingLyricsLayoutScalePercent", "EnableFloatingControlPanel", "ShowFloatingBackground", "ForceAlwaysOnTop", "FloatingWindowLayer",
                "FloatingPanelBlurAmount", "FloatingPanelBrightness", "FloatingPanelTintOpacity",
                "FloatingForegroundColorMode", "FloatingForegroundColor", "FloatingShowTextShadow"]
            : ["WindowWidth", "LyricsLayoutScalePercent", "EnableControlPanel", "HorizontalAnchor", "XOffset", "YOffset",
                "ShowBackground", "BackgroundOpacity", "ShowBorder", "EmbeddedPanelBlurAmount", "EmbeddedPanelBrightness", "EmbeddedPanelTintOpacity",
                "ForegroundColorMode", "ForegroundColor", "ShowTextShadow"];
        settings.ResetWindowPresentation(floating);
        foreach (var property in JsonSerializer.SerializeToElement(settings).EnumerateObject())
        {
            var expected = resetKeys.Contains(property.Name) ? defaults : before;
            Assert.Equal(expected.GetProperty(property.Name).GetRawText(), property.Value.GetRawText());
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OnlyActiveScaleAndPlaybackPreferenceApplyToLyrics(bool floating, bool editFloating)
    {
        var current = new AppSettings { UseFloatingWindow = floating };
        var next = current.Clone();
        if (editFloating)
        {
            next.FloatingLyricsLayoutScalePercent = 150;
            next.EnableFloatingControlPanel = false;
        }
        else
        {
            next.LyricsLayoutScalePercent = 75;
            next.EnableControlPanel = false;
        }
        var changes = AppSettingsChangeSet.Create(current, next);
        Assert.Equal(floating == editFloating, changes.RequiresLyricsWindowApply);
        Assert.Equal(floating == editFloating, changes.LyricsLayoutChanged);
        Assert.Equal(floating == editFloating ? (editFloating ? 150 : 75) : 100,
            LyricsLayoutMetrics.Create(next).ScalePercent);
    }

    [Theory]
    [InlineData("\"embedded\"", true, false)]
    [InlineData("\"floating\"", true, true)]
    [InlineData("\"all\"", false, false)]
    [InlineData("{}", false, false)]
    [InlineData("null", false, false)]
    [InlineData("true", false, false)]
    public void ResetMessageValidatesModeBeforeTouchingSettings(string payload, bool valid, bool floating)
    {
        var message = SettingsWebMessageRouter.Parse($"{{\"version\":1,\"type\":\"resetWindowPresentation\",\"payload\":{payload}}}");
        Assert.NotNull(message);
        Assert.Equal(valid, SettingsWebMessageRouter.TryParseWindowPresentation(message.Value, out var actual));
        Assert.Equal(floating, actual);
    }

    [Fact]
    public void EnteringEmbeddedModeMeasuresItsScaleWithoutChangingFloatingProfile()
    {
        var settings = new AppSettings { UseFloatingWindow = true, FloatingLyricsLayoutScalePercent = 300 };
        var result = TaskbarEmbeddingLayoutPolicy.NormalizeForEmbedding(settings, new TaskbarEmbeddingConstraints(1000, 48));
        Assert.True(result.CanEmbed);
        Assert.False(result.Changed);
        Assert.Equal(100, settings.LyricsLayoutScalePercent);
        Assert.Equal(300, settings.FloatingLyricsLayoutScalePercent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExistingTextStyleSeedsFloatingOnlyWhenFieldsAreAbsent(bool explicitFloatingFields)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, $"text-style-mode-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "settings.json");
            var floatingJson = explicitFloatingFields
                ? ",\"FloatingFontFamily\":\"KaiTi\",\"FloatingFontWeight\":\"Light\",\"FloatingForegroundColorMode\":4,\"FloatingForegroundColor\":\"#FF224466\",\"FloatingShowTextShadow\":false"
                : string.Empty;
            File.WriteAllText(
                path,
                "{\"FontFamily\":\"Segoe UI\",\"FontWeight\":\"Medium\",\"ForegroundColorMode\":2,\"ForegroundColor\":\"#FF112233\",\"ShowTextShadow\":true" + floatingJson + "}");
            var store = new SettingsStore(path);
            var loaded = store.Load();

            Assert.Equal("Segoe UI", loaded.FontFamily);
            Assert.Equal("Medium", loaded.FontWeight);
            Assert.Equal(ForegroundColorMode.Custom, loaded.ForegroundColorMode);
            Assert.Equal("#FF112233", loaded.ForegroundColor);
            Assert.True(loaded.ShowTextShadow);

            Assert.Equal(explicitFloatingFields ? "KaiTi" : "Segoe UI", loaded.FloatingFontFamily);
            Assert.Equal(explicitFloatingFields ? "Light" : "Medium", loaded.FloatingFontWeight);
            Assert.Equal(explicitFloatingFields ? ForegroundColorMode.Background : ForegroundColorMode.Custom, loaded.FloatingForegroundColorMode);
            Assert.Equal(explicitFloatingFields ? "#FF224466" : "#FF112233", loaded.FloatingForegroundColor);
            Assert.Equal(!explicitFloatingFields, loaded.FloatingShowTextShadow);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OnlyActiveTextStyleAppliesToLyrics(bool floating, bool editFloating)
    {
        var current = new AppSettings { UseFloatingWindow = floating };
        var next = current.Clone();
        if (editFloating)
        {
            next.FloatingFontFamily = "KaiTi";
            next.FloatingFontWeight = "Normal";
            next.FloatingForegroundColorMode = ForegroundColorMode.Custom;
            next.FloatingForegroundColor = "#FF22C55E";
            next.FloatingShowTextShadow = true;
        }
        else
        {
            next.FontFamily = "Segoe UI";
            next.FontWeight = "Light";
            next.ForegroundColorMode = ForegroundColorMode.Dark;
            next.ForegroundColor = AppSettings.DarkForegroundColor;
            next.ShowTextShadow = true;
        }

        var changes = AppSettingsChangeSet.Create(current, next);
        Assert.Equal(floating == editFloating, changes.VisualStyleChanged);
        Assert.Equal(floating == editFloating, changes.RequiresLyricsWindowApply);

        var script = LyricsStyleScriptFactory.Create(next, pixelsPerDip: 1.0);
        if (floating == editFloating)
        {
            Assert.Contains(editFloating ? "\"fontFamily\":\"KaiTi\"" : "\"fontFamily\":\"Segoe UI\"", script);
            Assert.Contains(editFloating ? "\"fontWeight\":\"Normal\"" : "\"fontWeight\":\"Light\"", script);
            Assert.Contains("\"textShadow\":\"0 1px 3px rgba(0, 0, 0, 0.2)\"", script);
        }
        else
        {
            Assert.Contains($"\"fontFamily\":\"{AppSettings.BundledFontFamily}\"", script);
            Assert.Contains("\"textShadow\":\"none\"", script);
        }
    }
}
