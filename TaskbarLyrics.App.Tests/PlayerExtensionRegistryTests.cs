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
        var profile = Assert.Single(registry.Profiles, item => item.SettingsSourceId == "netease");
        var shortcut = Assert.Single(profile.Capabilities, capability => capability.Id == "favorite").Shortcut;
        Assert.NotNull(shortcut);
        Assert.Equal("neteaseFavoriteShortcut", shortcut.SettingKey);
        Assert.Equal("Ctrl+Alt+L", shortcut.DefaultValue);
        var payload = JsonSerializer.SerializeToElement(new { playerExtensionProfiles = registry.Profiles }, SettingsWebJson.Options);
        var webProfile = Assert.Single(payload.GetProperty("playerExtensionProfiles").EnumerateArray(), item =>
            item.GetProperty("settingsSourceId").GetString() == "netease");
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

    [Fact]
    public void KugouProfileAdvertisesFavoriteButRequiresAConfirmedTrack()
    {
        var registry = AppCompositionRoot.BuiltInPlayerExtensions;
        var profile = Assert.Single(registry.Profiles, item => item.SettingsSourceId == "kugou");
        Assert.Collection(profile.Capabilities,
            open => Assert.Equal("openApp", open.Id),
            favorite =>
            {
                Assert.Equal("favorite", favorite.Id);
                Assert.Equal("kugouFavoriteShortcut", favorite.Shortcut?.SettingKey);
                Assert.Equal("Ctrl+Alt+L", favorite.Shortcut?.DefaultValue);
                Assert.True(favorite.Shortcut?.AddOnly);
            });
        var settings = new AppSettings();
        Assert.True(registry.TryUpdateSetting(settings, "kugouFavoriteShortcut", JsonSerializer.SerializeToElement("Ctrl+Alt+K")));
        Assert.Equal("Ctrl+Alt+K", settings.KugouFavoriteShortcut);
        Assert.Equal("Ctrl+Alt+L", settings.NeteaseFavoriteShortcut);

        using var controller = new PlayerExtensionController(registry);
        var context = new PlayerExtensionContext(new TrackInfo("id", "Song", "Artist", "", "Kugou", TimeSpan.Zero),
            "KuGou.exe", 1, PlaybackOrder.Sequential, true, true);
        controller.Update(context);
        controller.SetVisible(true);
        Assert.Equal("kugou", controller.State.SettingsSourceId);
        Assert.True(controller.State.CanOpenApp);
        Assert.False(controller.State.PlaybackOrderSupported);
        Assert.False(controller.State.ShowPlaybackOrder);
        Assert.False(controller.State.CanChangeOrder);
        Assert.True(controller.State.FavoriteSupported);
        Assert.True(controller.State.ShowFavorite);
        Assert.False(controller.State.CanToggleFavorite);
        Assert.Equal(FavoriteStatus.Unknown, controller.State.Favorite);
    }

    [Fact]
    public async Task FavoriteCacheIsReadOnDemandAndConfirmationCanRejectAChangedTarget()
    {
        var factories = 0;
        var favorite = new TestFavorite();
        var registry = new PlayerExtensionRegistry([new TestAdapter(() => factories++, favorite)]);
        var clock = new FavoriteClock();
        using var controller = new PlayerExtensionController(registry, clock: clock);
        var context = new PlayerExtensionContext(new TrackInfo("test", "Song", "Artist", "", "Fake", TimeSpan.Zero),
            "session", 1, null, false, false, 42);
        controller.Update(context);
        Assert.Equal(0, factories);
        Assert.Equal(0, favorite.Reads);

        controller.SetVisible(true);
        Assert.Equal(1, factories);
        Assert.Equal(1, favorite.Reads);
        Assert.Equal(FavoriteStatus.Liked, controller.State.Favorite);
        var next = context with { NativeTrackId = 43 };
        controller.Update(next);
        Assert.Equal(2, favorite.Reads);
        Assert.Equal(FavoriteStatus.NotLiked, controller.State.Favorite);

        await controller.ToggleFavoriteAsync((_, _) => Task.CompletedTask);
        Assert.True(controller.State.FavoritePending);
        clock.Advance(TimeSpan.FromMilliseconds(250));
        controller.Update(next);
        Assert.Equal(1, favorite.ConfirmationReads);
        Assert.Equal(FavoriteStatus.Unknown, controller.State.Favorite);
        Assert.False(controller.State.CanToggleFavorite);
        Assert.False(controller.State.FavoritePending);
    }

    [Fact]
    public void QqMusicProfileAdvertisesOpenPlayerAndConfigurableFavorite()
    {
        var registry = AppCompositionRoot.BuiltInPlayerExtensions;
        var adapter = Assert.IsType<QqMusicPlayerExtensionAdapter>(registry.Find("QQMusic"));
        Assert.Same(adapter, registry.Find("qqmusic"));
        var profile = Assert.Single(registry.Profiles, candidate => candidate.SettingsSourceId == "qqmusic");
        Assert.Collection(profile.Capabilities,
            open => Assert.Equal("openApp", open.Id),
            favorite =>
            {
                Assert.Equal("favorite", favorite.Id);
                Assert.Equal("qqMusicFavoriteShortcut", favorite.Shortcut?.SettingKey);
                Assert.Equal("Ctrl+Alt+V", favorite.Shortcut?.DefaultValue);
                Assert.True(favorite.Shortcut?.AddOnly);
            });
        Assert.NotNull(adapter.OpenApp);
        Assert.Null(adapter.PlaybackOrder);
        using var controller = new PlayerExtensionController(registry);
        controller.Update(new(new TrackInfo("id", "Song", "Artist", "", "QQMusic", TimeSpan.Zero),
            "QQMusic.exe", 1, PlaybackOrder.Sequential, true, true));
        Assert.True(controller.State.ShowFavorite);
        Assert.True(controller.State.CanOpenApp);
        Assert.False(controller.State.PlaybackOrderSupported);
        Assert.False(controller.State.CanChangeOrder);
        Assert.False(controller.State.IsFavoriteReadOnly);
        Assert.False(controller.State.CanToggleFavorite);
        Assert.Equal(FavoriteStatus.Unknown, controller.State.Favorite);
        var settings = new AppSettings();
        Assert.True(registry.TryUpdateSetting(settings, "qqMusicFavoriteShortcut", JsonSerializer.SerializeToElement("")));
        controller.Configure(settings);
        Assert.True(controller.State.MissingFavoriteShortcut);
    }

    private sealed class TestAdapter(Action create, IFavoriteCapability? favorite = null) : IPlayerExtensionAdapter
    {
        public string SourceApp => "Fake";
        public string SettingsSourceId => "fake";
        public PlayerExtensionCapability<IOpenPlayerCapability>? OpenApp { get; } = new(_ =>
        {
            create();
            return new OpenPlayer();
        });
        public PlayerExtensionCapability<IPlaybackOrderCapability>? PlaybackOrder => null;
        public PlayerExtensionCapability<IFavoriteCapability>? Favorite => favorite is null ? null : new(_ =>
        {
            create();
            return favorite;
        });
        public PlayerExtensionShortcut? FavoriteShortcut => null;
    }

    private sealed class OpenPlayer : IOpenPlayerCapability
    {
        public Task<bool> OpenAsync(CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class TestFavorite : IFavoriteCapability
    {
        internal int Reads { get; private set; }
        internal int ConfirmationReads { get; private set; }
        public bool RequiresKnownStatus => true;

        public bool TryPeek(PlayerExtensionContext context, out FavoriteStatus status)
        {
            status = context.NativeTrackId == 42 ? FavoriteStatus.Liked : FavoriteStatus.NotLiked;
            return true;
        }

        public async Task<FavoriteStatus> ReadAsync(PlayerExtensionContext context, CancellationToken cancellationToken)
        {
            Reads++;
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return FavoriteStatus.Unknown;
        }

        public Task<FavoriteStatus?> ReadConfirmationAsync(PlayerExtensionContext context, CancellationToken cancellationToken)
        {
            ConfirmationReads++;
            return Task.FromResult<FavoriteStatus?>(null);
        }

        public Task<bool> ToggleAsync(PlayerExtensionContext context, FavoriteStatus expected, MediaHotkeyBinding? shortcut,
            CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class FavoriteClock : TimeProvider
    {
        private DateTimeOffset _utcNow = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        internal void Advance(TimeSpan amount) => _utcNow += amount;
    }
}
