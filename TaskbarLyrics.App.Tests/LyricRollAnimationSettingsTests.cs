using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using TaskbarLyrics.Core.Services;
using Xunit;

namespace TaskbarLyrics.App.Tests;

[Collection("FloatingPanelInput")]
public sealed class LyricRollAnimationSettingsTests
{
    [Fact]
    public void LegacySettingsDefaultAndAllThreeRollCurvesRoundTripWithStrictUnitClamping()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, $"roll-anim-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "settings.json");
        try
        {
            File.WriteAllText(path, "{\"WindowWidth\":480,\"FontSize\":16}");
            var store = new SettingsStore(path);
            var settings = store.Load();
            Assert.Equal(LyricRollEasingSettings.CreateDefault(), settings.LyricRollEasing);
            Assert.Equal(AppSettings.DefaultLyricRollDurationMs, settings.LyricRollDurationMs);
            Assert.Equal(LyricRollEasingSettings.CreateDefaultSingleLine(), settings.SingleLineRollEasing);
            Assert.Equal(AppSettings.DefaultSingleLineRollDurationMs, settings.SingleLineRollDurationMs);
            Assert.Equal(LyricRollEasingSettings.CreateDefault(), settings.TranslationRollEasing);
            Assert.Equal(AppSettings.DefaultTranslationRollDurationMs, settings.TranslationRollDurationMs);

            settings.LyricRollEasing = new LyricRollEasingSettings { X1 = -0.25, Y1 = 1.45, X2 = 0.35, Y2 = 0.85 };
            settings.LyricRollDurationMs = 1800;
            settings.SingleLineRollEasing = new LyricRollEasingSettings { X1 = 0.12, Y1 = 0.9, X2 = 0.25, Y2 = 1.2 };
            settings.SingleLineRollDurationMs = 440;
            settings.TranslationRollEasing = new LyricRollEasingSettings { X1 = 0.42, Y1 = -0.1, X2 = 0.58, Y2 = 1.0 };
            settings.TranslationRollDurationMs = 740;
            Assert.True(store.Save(settings));

            var loaded = store.Load();
            Assert.Equal(new LyricRollEasingSettings { X1 = 0, Y1 = 1, X2 = 0.35, Y2 = 0.85 }, loaded.LyricRollEasing);
            Assert.Equal(AppSettings.MaximumLyricRollDurationMs, loaded.LyricRollDurationMs);
            Assert.Equal(new LyricRollEasingSettings { X1 = 0.12, Y1 = 0.9, X2 = 0.25, Y2 = 1 }, loaded.SingleLineRollEasing);
            Assert.Equal(440, loaded.SingleLineRollDurationMs);
            Assert.Equal(new LyricRollEasingSettings { X1 = 0.42, Y1 = 0, X2 = 0.58, Y2 = 1 }, loaded.TranslationRollEasing);
            Assert.Equal(740, loaded.TranslationRollDurationMs);
            Assert.Equal(480, loaded.WindowWidth);

            loaded.LyricRollDurationMs = 50;
            loaded.SingleLineRollDurationMs = 50;
            loaded.TranslationRollDurationMs = 50;
            Assert.Equal(AppSettings.MinimumLyricRollDurationMs, loaded.LyricRollDurationMs);
            Assert.Equal(AppSettings.MinimumLyricRollDurationMs, loaded.SingleLineRollDurationMs);
            Assert.Equal(AppSettings.MinimumLyricRollDurationMs, loaded.TranslationRollDurationMs);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    [Fact]
    public void ChangeSetAndStyleScriptReflectAllThreeRollAnimations()
    {
        var baseline = new AppSettings();

        var singleLineChanged = baseline.Clone();
        singleLineChanged.SingleLineRollEasing = new LyricRollEasingSettings { X1 = 0.1, Y1 = 0.9, X2 = 0.2, Y2 = 1 };
        Assert.True(AppSettingsChangeSet.Create(baseline, singleLineChanged).VisualStyleChanged);

        var singleLineDurationChanged = baseline.Clone();
        singleLineDurationChanged.SingleLineRollDurationMs = 380;
        Assert.True(AppSettingsChangeSet.Create(baseline, singleLineDurationChanged).VisualStyleChanged);

        var easingChanged = baseline.Clone();
        easingChanged.LyricRollEasing = new LyricRollEasingSettings { X1 = 0.16, Y1 = 1, X2 = 0.3, Y2 = 1 };
        Assert.True(AppSettingsChangeSet.Create(baseline, easingChanged).VisualStyleChanged);

        var translationChanged = baseline.Clone();
        translationChanged.TranslationRollEasing = new LyricRollEasingSettings { X1 = 0.42, Y1 = 0, X2 = 0.58, Y2 = 1 };
        translationChanged.TranslationRollDurationMs = 680;
        Assert.True(AppSettingsChangeSet.Create(baseline, translationChanged).VisualStyleChanged);

        var defaultScript = LyricsStyleScriptFactory.Create(baseline, 1.0);
        Assert.Contains("\"rollTimingFunction\":\"cubic-bezier(0.22, 0.72, 0.24, 1)\"", defaultScript);
        Assert.Contains("\"rollDurationMs\":560", defaultScript);
        Assert.Contains("\"singleLineRollTimingFunction\":\"cubic-bezier(0.44, 0.94, 0.52, 0.98)\"", defaultScript);
        Assert.Contains("\"singleLineRollDurationMs\":560", defaultScript);
        Assert.Contains("\"translationRollTimingFunction\":\"cubic-bezier(0.22, 0.72, 0.24, 1)\"", defaultScript);
        Assert.Contains("\"translationRollDurationMs\":600", defaultScript);

        var customScript = LyricsStyleScriptFactory.Create(singleLineChanged, 1.0);
        Assert.Contains("\"singleLineRollTimingFunction\":\"cubic-bezier(0.1, 0.9, 0.2, 1)\"", customScript);

        var transScript = LyricsStyleScriptFactory.Create(translationChanged, 1.0);
        Assert.Contains("\"translationRollTimingFunction\":\"cubic-bezier(0.42, 0, 0.58, 1)\"", transScript);
        Assert.Contains("\"translationRollDurationMs\":680", transScript);
    }

    [Fact]
    public void WebUpdatesAndPayloadCarryAllThreeRollAnimationsAndRejectInvalidValues()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var settings = new AppSettings();
                using var offsets = new TrackLyricOffsetStore();
                var window = new SettingsWindow(settings, offsets,
                    () => Task.FromResult<CurrentTrackLyricsContext?>(null), () => throw new NotSupportedException(),
                    (_, _, _) => throw new NotSupportedException(), (_, _, _) => throw new NotSupportedException(), () => { });
                try
                {
                    const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    var apply = typeof(SettingsWindow).GetMethod("ApplyWebSettingUpdate", flags)!;
                    var createPayload = typeof(SettingsWindow).GetMethod("CreateSettingsPayload", flags)!;

                    void SendUpdate(string key, object value)
                    {
                        var msg = SettingsWebMessageRouter.Parse(JsonSerializer.Serialize(new
                        {
                            version = 1,
                            type = "update",
                            payload = new { key, value }
                        }));
                        Assert.NotNull(msg);
                        apply.Invoke(window, [msg.Key, msg.Value]);
                    }

                    SendUpdate("lyricRollEasing", new { x1 = 0.42, y1 = -0.3, x2 = 0.58, y2 = 1.4 });
                    SendUpdate("lyricRollDurationMs", 720);
                    SendUpdate("singleLineRollEasing", new { x1 = 0.15, y1 = 0.85, x2 = 0.25, y2 = 1.0 });
                    SendUpdate("singleLineRollDurationMs", 420);
                    SendUpdate("translationRollEasing", new { x1 = 0.25, y1 = 0.1, x2 = 0.25, y2 = 1.0 });
                    SendUpdate("translationRollDurationMs", 660);

                    Assert.Equal(new LyricRollEasingSettings { X1 = 0.42, Y1 = 0, X2 = 0.58, Y2 = 1 }, settings.LyricRollEasing);
                    Assert.Equal(720, settings.LyricRollDurationMs);
                    Assert.Equal(new LyricRollEasingSettings { X1 = 0.15, Y1 = 0.85, X2 = 0.25, Y2 = 1 }, settings.SingleLineRollEasing);
                    Assert.Equal(420, settings.SingleLineRollDurationMs);
                    Assert.Equal(new LyricRollEasingSettings { X1 = 0.25, Y1 = 0.1, X2 = 0.25, Y2 = 1 }, settings.TranslationRollEasing);
                    Assert.Equal(660, settings.TranslationRollDurationMs);

                    var dto = JsonSerializer.SerializeToElement(createPayload.Invoke(window, null)!, SettingsWebJson.Options);
                    Assert.Equal(0.15, dto.GetProperty("singleLineRollEasing").GetProperty("x1").GetDouble());
                    Assert.Equal(420, dto.GetProperty("singleLineRollDurationMs").GetInt32());
                    Assert.Equal(0.25, dto.GetProperty("translationRollEasing").GetProperty("x1").GetDouble());
                    Assert.Equal(660, dto.GetProperty("translationRollDurationMs").GetInt32());

                    // Invalid payloads preserve previous valid values
                    apply.Invoke(window, ["singleLineRollEasing", JsonSerializer.SerializeToElement(new { x1 = "bad" })]);
                    apply.Invoke(window, ["translationRollDurationMs", JsonSerializer.SerializeToElement("bad")]);
                    Assert.Equal(0.15, settings.SingleLineRollEasing.X1);
                    Assert.Equal(660, settings.TranslationRollDurationMs);
                }
                finally
                {
                    window.Close();
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "Settings interaction did not finish.");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
