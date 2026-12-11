using System.Text.Json;
using TaskbarLyrics.Core.Models;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class PlayerExtensionRegistryTests
{
    [Fact]
    public async Task CapabilityDirectoryIsAvailableWithoutStartingAnyPlayerHandler()
    {
        var factories = 0;
        var registry = new PlayerExtensionRegistry([new TestAdapter(() => factories++)]);
        Assert.Same(registry.Find("Fake"), registry.Find("fake"));
        Assert.Equal("fake", Assert.Single(registry.Profiles).SettingsSourceId);
        Assert.Equal("openApp", Assert.Single(registry.Profiles[0].Capabilities).Id);
        Assert.Equal(0, factories);

        using var controller = new PlayerExtensionController(registry);
        controller.Configure(new AppSettings { ShowPlayerExtensions = true });
        controller.Update(new(new TrackInfo("test", "Title", "Artist", "", "Fake", TimeSpan.Zero), "session", 1, null, false, false));
        controller.SetVisible(true);
        Assert.Equal(0, factories);
        Assert.True(await controller.OpenAppAsync());
        Assert.True(await controller.OpenAppAsync());
        Assert.Equal(1, factories);
    }

    [Fact]
    public void EmbeddedAndFloatingPlayerExtensionTogglesAreIndependentAndEnabledByDefault()
    {
        var defaults = new AppSettings();
        Assert.True(defaults.ShowPlayerExtensions);
        Assert.True(defaults.ShowFloatingPlayerExtensions);

        var registry = new PlayerExtensionRegistry([new TestAdapter(() => { })]);
        using var controller = new PlayerExtensionController(registry);
        controller.Update(new(new TrackInfo("test", "Title", "Artist", "", "Fake", TimeSpan.Zero), "session", 1, null, false, false));

        controller.Configure(new AppSettings
        {
            UseFloatingWindow = false,
            ShowPlayerExtensions = false,
            ShowFloatingPlayerExtensions = true
        });
        Assert.False(controller.State.IsVisible);

        controller.Configure(new AppSettings
        {
            UseFloatingWindow = true,
            EnableFloatingControlPanel = true,
            ShowPlayerExtensions = false,
            ShowFloatingPlayerExtensions = true
        });
        Assert.True(controller.State.IsVisible);

        controller.Configure(new AppSettings
        {
            UseFloatingWindow = true,
            EnableFloatingControlPanel = true,
            ShowPlayerExtensions = true,
            ShowFloatingPlayerExtensions = false
        });
        Assert.False(controller.State.IsVisible);
    }

    [Fact]
    public void NetEaseCapabilityMetadataUsesExistingValidatedSettingsKeys()
    {
        var registry = AppCompositionRoot.BuiltInPlayerExtensions;
        var profile = Assert.Single(registry.Profiles);
        var shortcut = Assert.Single(profile.Capabilities, capability => capability.Id == "favorite").Shortcut;
        Assert.NotNull(shortcut);
        Assert.Equal("neteaseFavoriteShortcut", shortcut.SettingKey);
        Assert.Equal("Ctrl+Alt+L", shortcut.DefaultValue);
        var payload = JsonSerializer.SerializeToElement(new { playerExtensionProfiles = registry.Profiles }, SettingsWebJson.Options);
        var webProfile = payload.GetProperty("playerExtensionProfiles")[0];
        Assert.Equal("netease", webProfile.GetProperty("settingsSourceId").GetString());
        Assert.Equal(shortcut.SettingKey, webProfile.GetProperty("capabilities")[2].GetProperty("shortcut").GetProperty("settingKey").GetString());
        var settings = new AppSettings();

        Assert.True(registry.TryUpdateSetting(settings, shortcut.SettingKey, JsonSerializer.SerializeToElement("Ctrl+Shift+K")));
        Assert.True(registry.TryUpdateSetting(settings, shortcut.SettingKey, JsonSerializer.SerializeToElement("Win+L")));
        Assert.Equal("Ctrl+Shift+K", settings.NeteaseFavoriteShortcut);
        Assert.True(registry.TryUpdateSetting(settings, shortcut.SettingKey, JsonSerializer.SerializeToElement("")));
        Assert.Empty(settings.NeteaseFavoriteShortcut);
        Assert.False(registry.TryUpdateSetting(settings, "unknown", JsonSerializer.SerializeToElement(true)));
    }

    private sealed class TestAdapter(Action create) : IPlayerExtensionAdapter
    {
        public string SourceApp => "Fake";
        public string SettingsSourceId => "fake";
        public PlayerExtensionCapability<IOpenPlayerCapability>? OpenApp { get; } = new(_ =>
        {
            create();
            return new OpenPlayer();
        });
        public PlayerExtensionCapability<IPlaybackOrderCapability>? PlaybackOrder => null;
        public PlayerExtensionCapability<IFavoriteCapability>? Favorite => null;
        public PlayerExtensionShortcut? FavoriteShortcut => null;
    }

    private sealed class OpenPlayer : IOpenPlayerCapability
    {
        public Task<bool> OpenAsync(CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
