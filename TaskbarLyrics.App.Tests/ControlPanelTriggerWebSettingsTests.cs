using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using TaskbarLyrics.Core.Services;
using Xunit;

namespace TaskbarLyrics.App.Tests;

[Collection("FloatingPanelInput")]
public sealed class ControlPanelTriggerWebSettingsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SettingsUpdatesAreModeScopedAndReturnNormalizedTriggerChoices(bool floating)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var settings = new AppSettings { UseFloatingWindow = floating };
                using var offsets = new TrackLyricOffsetStore();
                var window = new SettingsWindow(settings, offsets,
                    () => Task.FromResult<CurrentTrackLyricsContext?>(null), () => throw new NotSupportedException(),
                    (_, _, _) => throw new NotSupportedException(), (_, _, _) => throw new NotSupportedException(), () => { });
                try
                {
                    const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    void Update(string key, object value)
                    {
                        var message = SettingsWebMessageRouter.Parse(JsonSerializer.Serialize(new
                        {
                            version = 1,
                            type = "update",
                            payload = new { key, value }
                        }));
                        Assert.NotNull(message);
                        typeof(SettingsWindow).GetMethod("ApplyWebSettingUpdate", flags)!.Invoke(window, [message.Key, message.Value]);
                    }
                    Update("controlPanelTriggerMethod", "Click");
                    Update("controlPanelTriggerLyrics", true);
                    Update("controlPanelTriggerCover", false);
                    Update("showPlayerExtensions", false);
                    Assert.False(settings.ShowPlayerExtensions);
                    Assert.False(settings.ShowFloatingPlayerExtensions);
                    Update("showFloatingPlayerExtensions", true);
                    Assert.True(settings.ShowPlayerExtensions);
                    Assert.True(settings.ShowFloatingPlayerExtensions);
                    Update("showPlayerExtensions", false);
                    Update("showFloatingPlayerExtensions", "invalid");
                    Update("fontFamily", "Segoe UI");
                    Update("fontWeight", "Medium");
                    Update("floatingFontWeight", "invalid");
                    Assert.Equal("Segoe UI", settings.FloatingFontFamily);
                    Assert.Equal(settings.FontFamily, settings.FloatingFontFamily);
                    Assert.Equal("Medium", settings.FloatingFontWeight);
                    Assert.Equal(settings.FontWeight, settings.FloatingFontWeight);
                    Update("neteaseFavoriteShortcutEnabled", true);
                    Update("neteaseFavoriteShortcutEnabled", "invalid");
                    Assert.True(settings.NeteaseFavoriteShortcutEnabled);
                    Update("neteaseOpenPlayerEnabled", false);
                    settings.NeteasePlaybackOrderEnabled = false; // The retired switch survives settings round trips.
                    Update("neteaseFavoriteShortcut", "shift+ctrl+k");
                    Update("neteaseFavoriteShortcut", "Win+L");
                    Assert.Equal("Ctrl+Shift+K", settings.NeteaseFavoriteShortcut);
                    Update("qqMusicFavoriteShortcut", "alt+shift+v");
                    Update("qqMusicFavoriteShortcut", "Win+V");
                    Assert.Equal("Alt+Shift+V", settings.QqMusicFavoriteShortcut);
                    Update("embeddedPanelBrightness", 0.8);
                    Update("embeddedPanelTintOpacity", 0.3);
                    Update("embeddedPanelBlurAmount", 48);
                    Update("floatingPanelBrightness", 0.2);
                    Update("showFloatingBackground", true);
                    Update("showFloatingBackground", "invalid");
                    Assert.Equal(floating, settings.ShowFloatingBackground);
                    Update("floatingWindowLayer", "Desktop");
                    Assert.Equal(floating ? FloatingWindowLayer.Desktop : FloatingWindowLayer.Fullscreen, settings.FloatingWindowLayer);
                    Update("floatingWindowLayer", "Unknown");
                    Update("floatingWindowLayer", "99");
                    Update("floatingWindowLayer", 1);
                    Assert.Equal(floating ? FloatingWindowLayer.Desktop : FloatingWindowLayer.Fullscreen, settings.FloatingWindowLayer);
                    Assert.Equal(floating ? 0.25 : 0.8, settings.EmbeddedPanelBrightness);
                    Assert.Equal(floating ? 0.55 : 0.3, settings.EmbeddedPanelTintOpacity);
                    Assert.Equal(floating ? 32 : 48, settings.EmbeddedPanelBlurAmount);
                    Assert.Equal(floating ? 0.2 : 0.25, settings.FloatingPanelBrightness);
                    Assert.Equal(floating ? ControlPanelTriggerMethod.Hover : ControlPanelTriggerMethod.Click, settings.ControlPanelTriggerMethod);
                    Assert.Equal(floating, settings.ControlPanelTriggerCover);
                    Assert.True(settings.ControlPanelTriggerLyrics);
                    Update("controlPanelTriggerMethod", "Unknown");
                    Update("controlPanelTriggerLyrics", "invalid");
                    Assert.True(settings.ControlPanelTriggerLyrics);
                    Update("showCover", false);
                    typeof(SettingsWindow).GetMethod("SaveSettings", flags)!.Invoke(window, null);
                    Assert.True(settings.ControlPanelTriggerLyrics);
                    var dto = typeof(SettingsWindow).GetMethod("CreateSettingsPayload", flags)!.Invoke(window, null)!;
                    var payload = JsonSerializer.SerializeToElement(dto, SettingsWebJson.Options);
                    Assert.False(payload.TryGetProperty("useNeteaseMemoryPlayback", out _));
                    Assert.Equal(floating ? "Desktop" : "Fullscreen", payload.GetProperty("floatingWindowLayer").GetString());
                    Assert.Equal(floating, payload.GetProperty("showFloatingBackground").GetBoolean());
                    Assert.Equal(settings.EmbeddedPanelBrightness, payload.GetProperty("embeddedPanelBrightness").GetDouble());
                    Assert.Equal(settings.EmbeddedPanelTintOpacity, payload.GetProperty("embeddedPanelTintOpacity").GetDouble());
                    Assert.Equal(settings.EmbeddedPanelBlurAmount, payload.GetProperty("embeddedPanelBlurAmount").GetDouble());
                    Assert.Equal(floating ? "Hover" : "Click", payload.GetProperty("controlPanelTriggerMethod").GetString());
                    Assert.Equal(settings.ControlPanelTriggerCover, payload.GetProperty("controlPanelTriggerCover").GetBoolean());
                    Assert.True(payload.GetProperty("controlPanelTriggerLyrics").GetBoolean());
                    Assert.False(payload.GetProperty("showPlayerExtensions").GetBoolean());
                    Assert.False(payload.GetProperty("showFloatingPlayerExtensions").GetBoolean());
                    Assert.True(payload.GetProperty("neteaseFavoriteShortcutEnabled").GetBoolean());
                    Assert.False(payload.GetProperty("neteaseOpenPlayerEnabled").GetBoolean());
                    Assert.False(payload.GetProperty("neteasePlaybackOrderEnabled").GetBoolean());
                    Assert.Equal("Ctrl+Shift+K", payload.GetProperty("neteaseFavoriteShortcut").GetString());
                    Assert.Equal("Ctrl+Alt+L", payload.GetProperty("neteaseDefaultFavoriteShortcut").GetString());
                    Assert.Equal("Alt+Shift+V", payload.GetProperty("qqMusicFavoriteShortcut").GetString());
                }
                finally { window.Close(); }
            }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "Settings interaction did not finish.");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
