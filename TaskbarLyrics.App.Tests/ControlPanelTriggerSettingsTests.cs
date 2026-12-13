using System.IO;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class ControlPanelTriggerSettingsTests
{
    [Theory]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, false, false, true, false)]
    [InlineData(true, false, true, false, true)]
    [InlineData(false, true, false, true, true)]
    [InlineData(false, false, false, false, true)]
    [InlineData(false, false, true, false, true)]
    public void NormalizationKeepsAnAvailableAreaAndPreservesCoverPreference(
        bool showCover, bool cover, bool lyrics, bool expectedCover, bool expectedLyrics)
    {
        var settings = new AppSettings
        {
            ShowCover = showCover,
            ControlPanelTriggerCover = cover,
            ControlPanelTriggerLyrics = lyrics,
            ControlPanelTriggerMethod = (ControlPanelTriggerMethod)999
        };
        settings.NormalizeControlPanelTriggers();
        settings.NormalizeControlPanelTriggers();
        Assert.Equal(expectedCover, settings.ControlPanelTriggerCover);
        Assert.Equal(expectedLyrics, settings.ControlPanelTriggerLyrics);
        Assert.Equal(ControlPanelTriggerMethod.Hover, settings.ControlPanelTriggerMethod);
    }

    [Fact]
    public void TriggerPolicyEnforcesModeMethodVisibilityAndSelectedAreas()
    {
        var settings = new AppSettings();
        foreach (var area in Enum.GetValues<ControlPanelTriggerArea>())
        {
            Assert.True(settings.CanTriggerControlPanel(area, ControlPanelActivation.Hover));
            Assert.True(settings.CanTriggerControlPanel(area, ControlPanelActivation.Keyboard));
            Assert.False(settings.CanTriggerControlPanel(area, ControlPanelActivation.Click));
        }
        settings.ControlPanelTriggerMethod = ControlPanelTriggerMethod.Click;
        settings.ControlPanelTriggerLyrics = false;
        Assert.True(settings.CanTriggerControlPanel(ControlPanelTriggerArea.Cover, ControlPanelActivation.Click));
        Assert.False(settings.CanTriggerControlPanel(ControlPanelTriggerArea.Lyrics, ControlPanelActivation.Click));
        Assert.False(settings.CanTriggerControlPanel(ControlPanelTriggerArea.Cover, ControlPanelActivation.Hover));
        settings.ControlPanelTriggerMethod = ControlPanelTriggerMethod.Hover;
        settings.ControlPanelTriggerLyrics = true;
        foreach (var area in Enum.GetValues<ControlPanelTriggerArea>())
        {
            Assert.True(settings.CanTriggerControlPanel(area, ControlPanelActivation.Hover));
            Assert.True(settings.CanTriggerControlPanel(area, ControlPanelActivation.Keyboard));
            Assert.False(settings.CanTriggerControlPanel(area, ControlPanelActivation.Click));
        }
        settings.ShowCover = false;
        Assert.False(settings.CanTriggerControlPanel(ControlPanelTriggerArea.Cover, ControlPanelActivation.Hover));
        Assert.True(settings.CanTriggerControlPanel(ControlPanelTriggerArea.Lyrics, ControlPanelActivation.Hover));
        settings.EnableControlPanel = false;
        Assert.False(settings.CanTriggerControlPanel(ControlPanelTriggerArea.Lyrics, ControlPanelActivation.Hover));
        settings.UseFloatingWindow = true;
        settings.ShowCover = true;
        Assert.True(settings.CanTriggerControlPanel(ControlPanelTriggerArea.Cover, ControlPanelActivation.Click));
        Assert.False(settings.CanTriggerControlPanel(ControlPanelTriggerArea.Cover, ControlPanelActivation.Hover));
        Assert.False(settings.CanTriggerControlPanel(ControlPanelTriggerArea.Lyrics, ControlPanelActivation.Keyboard));
        Assert.False(settings.CanTriggerControlPanel((ControlPanelTriggerArea)999, ControlPanelActivation.Click));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SettingsStoreAddsDefaultsAndRoundTripsBothAreasWithoutChangingFloatingPreferences(bool floating)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, $"trigger-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "settings.json");
            File.WriteAllText(path, $"{{\"UseFloatingWindow\":{floating.ToString().ToLowerInvariant()},\"EnableControlPanel\":false,\"EnableFloatingControlPanel\":false}}");
            var store = new SettingsStore(path);
            var settings = store.Load();
            Assert.Equal(ControlPanelTriggerMethod.Hover, settings.ControlPanelTriggerMethod);
            Assert.True(settings.ControlPanelTriggerCover);
            Assert.True(settings.ControlPanelTriggerLyrics);
            Assert.True(settings.ShowPlayerExtensions);
            Assert.True(settings.ShowFloatingPlayerExtensions);
            Assert.True(settings.NeteaseFavoriteShortcutEnabled);
            Assert.True(settings.NeteaseOpenPlayerEnabled);
            Assert.True(settings.NeteasePlaybackOrderEnabled);
            Assert.Equal("Ctrl+Alt+L", settings.NeteaseFavoriteShortcut);
            Assert.Equal("Ctrl+Alt+V", settings.QqMusicFavoriteShortcut);
            settings.ControlPanelTriggerMethod = ControlPanelTriggerMethod.Click;
            settings.ControlPanelTriggerLyrics = false;
            settings.ShowPlayerExtensions = false;
            settings.ShowFloatingPlayerExtensions = true;
            settings.NeteaseFavoriteShortcutEnabled = false;
            settings.NeteaseOpenPlayerEnabled = false;
            settings.NeteasePlaybackOrderEnabled = false;
            settings.NeteaseFavoriteShortcut = "Ctrl+Shift+K";
            settings.QqMusicFavoriteShortcut = floating ? "" : "Ctrl+Shift+V";
            Assert.True(store.Save(settings));
            var loaded = store.Load();
            Assert.Equal(ControlPanelTriggerMethod.Click, loaded.ControlPanelTriggerMethod);
            Assert.True(loaded.ControlPanelTriggerCover);
            Assert.False(loaded.ControlPanelTriggerLyrics);
            Assert.False(loaded.ShowPlayerExtensions);
            Assert.True(loaded.ShowFloatingPlayerExtensions);
            Assert.False(loaded.NeteaseFavoriteShortcutEnabled);
            Assert.False(loaded.NeteaseOpenPlayerEnabled);
            Assert.False(loaded.NeteasePlaybackOrderEnabled);
            Assert.Equal("Ctrl+Shift+K", loaded.NeteaseFavoriteShortcut);
            Assert.Equal(settings.QqMusicFavoriteShortcut, loaded.QqMusicFavoriteShortcut);
            Assert.False(loaded.EnableControlPanel);
            Assert.False(loaded.EnableFloatingControlPanel);
            Assert.Equal(floating, loaded.UseFloatingWindow);
            loaded.ShowFloatingPlayerExtensions = false;
            loaded.ResetWindowPresentation(floating: true);
            Assert.Equal(ControlPanelTriggerMethod.Click, loaded.ControlPanelTriggerMethod);
            Assert.False(loaded.ShowPlayerExtensions);
            Assert.True(loaded.ShowFloatingPlayerExtensions);
            loaded.ShowFloatingPlayerExtensions = false;
            loaded.ResetWindowPresentation(floating: false);
            Assert.Equal(ControlPanelTriggerMethod.Hover, loaded.ControlPanelTriggerMethod);
            Assert.True(loaded.ControlPanelTriggerCover);
            Assert.True(loaded.ControlPanelTriggerLyrics);
            Assert.True(loaded.ShowPlayerExtensions);
            Assert.False(loaded.ShowFloatingPlayerExtensions);
            Assert.False(loaded.NeteaseFavoriteShortcutEnabled);
            Assert.Equal("Ctrl+Shift+K", loaded.NeteaseFavoriteShortcut);

            // Legacy settings without ShowFloatingPlayerExtensions inherit the persisted ShowPlayerExtensions preference.
            File.WriteAllText(path, "{\"ShowPlayerExtensions\":false}");
            var migrated = store.Load();
            Assert.False(migrated.ShowPlayerExtensions);
            Assert.False(migrated.ShowFloatingPlayerExtensions);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyEmbeddedModeAppliesTriggerPreferenceChanges(bool floating)
    {
        var current = new AppSettings { UseFloatingWindow = floating };
        var next = current.Clone();
        next.ControlPanelTriggerMethod = ControlPanelTriggerMethod.Click;
        next.ControlPanelTriggerLyrics = false;
        var changes = AppSettingsChangeSet.Create(current, next);
        Assert.Equal(!floating, changes.VisualStyleChanged);
        Assert.Equal(!floating, changes.RequiresLyricsWindowApply);
        Assert.False(changes.LyricSyncServiceChanged);
        Assert.False(changes.WindowLayoutChanged);
        var script = LyricsStyleScriptFactory.Create(next, 1.5);
        Assert.Contains("\"controlPanelTriggerMethod\":\"Click\"", script);
        Assert.Contains("\"controlPanelTriggerLyrics\":false", script);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothDisplayModesApplyPlayerExtensionChangesImmediately(bool floating)
    {
        var current = new AppSettings { UseFloatingWindow = floating };
        var toggledActive = current.Clone();
        if (floating) toggledActive.ShowFloatingPlayerExtensions = false;
        else toggledActive.ShowPlayerExtensions = false;
        var toggleChanges = AppSettingsChangeSet.Create(current, toggledActive);
        Assert.True(toggleChanges.VisualStyleChanged);
        Assert.Equal(floating, toggleChanges.LyricsLayoutChanged);
        Assert.True(toggleChanges.RequiresLyricsWindowApply);

        var toggledInactive = current.Clone();
        if (floating) toggledInactive.ShowPlayerExtensions = false;
        else toggledInactive.ShowFloatingPlayerExtensions = false;
        var inactiveChanges = AppSettingsChangeSet.Create(current, toggledInactive);
        Assert.False(inactiveChanges.VisualStyleChanged);
        Assert.False(inactiveChanges.LyricsLayoutChanged);
        Assert.False(inactiveChanges.RequiresLyricsWindowApply);

        var shortcutChanged = current.Clone();
        shortcutChanged.NeteaseFavoriteShortcut = "Ctrl+Shift+K";
        var shortcutChanges = AppSettingsChangeSet.Create(current, shortcutChanged);
        Assert.True(shortcutChanges.VisualStyleChanged);
        Assert.True(shortcutChanges.RequiresLyricsWindowApply);
    }
}
