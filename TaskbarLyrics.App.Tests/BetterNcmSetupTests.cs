using System.IO;
using TaskbarLyrics.Core.Models;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class BetterNcmSetupTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory();
    private BetterNcmPaths Paths => new(null, _temp.FullName);
    public void Dispose() => _temp.Delete(true);

    [Fact]
    public void OnlyTrustedLocalPagesCanSendEmptySetupCommands()
    {
        const string page = "https://app.taskbarlyrics.local/Web/SettingsApp/index.html";
        const string request = """{"version":1,"type":"installNeteasePlugins","payload":{}}""";
        var message = SettingsWebMessageRouter.Parse(request)!;
        Assert.True(SettingsWebMessageRouter.IsPluginCommand(message, page));
        var preview = SettingsWebMessageRouter.Parse(request.Replace("installNeteasePlugins", "previewNeteasePlugins"))!;
        Assert.True(SettingsWebMessageRouter.IsPluginCommand(preview, page));
        Assert.False(SettingsWebMessageRouter.IsPluginCommand(message, page + ".other"));
        Assert.False(SettingsWebMessageRouter.IsPluginCommand(
            SettingsWebMessageRouter.Parse(request.Replace("{}", """{"url":"test"}"""))!, page));
        Assert.Null(SettingsWebMessageRouter.Parse(request.Replace(":1", ":2")));
    }

    [Fact]
    public void OnlyFirstPlayingNeteaseTrackStartsCheck()
    {
        var guide = new NeteasePluginGuide();
        var settings = new AppSettings { EnableNetease = false };
        var track = new TrackInfo("1", "Song", "Artist", "", "Netease", TimeSpan.FromMinutes(3));
        Assert.False(guide.TryBegin(settings, track, true));
        settings.EnableNetease = true;
        Assert.False(guide.TryBegin(settings, null, true));
        Assert.False(guide.TryBegin(settings, track with { SourceApp = "QQMusic" }, true));
        Assert.False(guide.TryBegin(settings, track, false));
        Assert.True(guide.TryBegin(settings, track, true));
        Assert.False(guide.TryBegin(settings, track with { Id = "2" }, true));
    }

    [Fact]
    public void GuideOnlyNotifiesForMissingComponentsAndIgnoresLateResults()
    {
        var settings = new AppSettings { EnableNetease = true };
        var complete = new BetterNcmEnvironment("3.1.46", "1.3.4", "3.4.1", "1.2.0", true);
        var missing = complete with { Queue = null };
        var notices = 0;
        bool Notify() { notices++; return true; }

        Assert.True(NeteasePluginGuide.TryComplete(settings, complete, Notify));
        Assert.False(NeteasePluginGuide.TryComplete(settings, missing with { Client = null }, Notify));
        Assert.False(NeteasePluginGuide.TryComplete(settings, missing with { Framework = "unknown", Ready = false }, Notify));
        Assert.Equal(0, notices);
        Assert.False(NeteasePluginGuide.TryComplete(settings, missing, () => false));
        Assert.True(NeteasePluginGuide.TryComplete(settings, missing, Notify));
        settings.EnableNetease = false;
        Assert.False(NeteasePluginGuide.TryComplete(settings, missing, Notify));
        settings.EnableNetease = true;
        settings.HasCheckedNeteasePlugins = true;
        Assert.False(NeteasePluginGuide.TryComplete(settings, missing, Notify));
        Assert.Equal(1, notices);
    }

    [Fact]
    public void FirstPlaybackCheckSurvivesSettingsCloningAndRestart()
    {
        var file = Path.Combine(_temp.FullName, "settings.json");
        File.WriteAllText(file, "{}");
        var store = new SettingsStore(file);
        var settings = store.Load();
        Assert.False(settings.HasCheckedNeteasePlugins);
        settings.HasCheckedNeteasePlugins = true;
        Assert.True(store.Save(settings.Clone()));
        var track = new TrackInfo("1", "Song", "Artist", "", "Netease", TimeSpan.FromMinutes(3));
        var reloaded = store.Load();
        Assert.True(reloaded.HasCheckedNeteasePlugins);
        Assert.False(new NeteasePluginGuide().TryBegin(reloaded, track, true));
    }

    [Theory]
    [InlineData("Zh-CN", "测试通道")]
    [InlineData("EN", "test channel")]
    [InlineData("Zh-Hant", "測試通道")]
    public void InstallerExplainsOptionalChannelBeforeAndWhileWaiting(string language, string label)
    {
        Assert.Contains(label, Text.Translate("UI_PluginWarning", language));
        Assert.Contains(label, Text.Translate(new PluginReport("waiting", null, true).MessageKey, language));
        Assert.Equal("UI_PluginPlanChanged", new PluginReport("planChanged", null, false).MessageKey);
        foreach (var key in new[]
        {
            "UI_PluginFirstPlayback",
            "UI_PluginCardTitle",
            "UI_PluginFillWithInstaller",
            "UI_PluginCancelling",
            "UI_PluginPlanChanged"
        })
        {
            Assert.NotEqual(key, Text.Translate(key, language));
        }
    }

    [Fact]
    public void EmbeddedQueueUsesCustomProfileAndNeverOverwritesFiles()
    {
        BetterNcmInstaller.InstallQueue(Paths, default);
        Assert.Equal("1.2.0", BetterNcmEnvironment.QueueVersion(Paths.Queue));
        var file = Path.Combine(Paths.Queue, "main.js");
        Assert.Contains("pong", File.ReadAllText(file));
        File.WriteAllText(file, "modified");
        Assert.Throws<IOException>(() => BetterNcmInstaller.InstallQueue(Paths, default));
        Assert.Equal("modified", File.ReadAllText(file));
    }

    [Fact]
    public void DetectionIgnoresLockedPluginStorePackage()
    {
        Directory.CreateDirectory(Paths.Plugins);
        var before = BetterNcmEnvironment.Inspect(Paths);
        using var locked = File.Open(Path.Combine(Paths.Plugins, "PluginMarket.plugin"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(before, BetterNcmEnvironment.Inspect(Paths));
    }

    [Fact]
    public void FrameworkMarkersCanCrossReadBoundariesInAnyOrder()
    {
        const int block = 8192;
        var file = Path.Combine(Paths.Profile, "msimg32.dll");
        using (var stream = File.Create(file))
        {
            stream.Position = block - 1;
            stream.Write("1.3.4"u8);
            stream.Position = 2 * block - 16;
            stream.Write("betterncm_version"u8);
            stream.Position = 3 * block - 8;
            stream.Write("BETTERNCM_PROFILE"u8);
        }
        Assert.Equal("1.3.4", BetterNcmEnvironment.ReadFramework(Paths.Profile));
    }

    [Theory]
    [InlineData("BETTERNCM_PROFILE betterncm_version 1.3.3")]
    [InlineData("betterncm_version 1.3.4")]
    [InlineData("BETTERNCM_PROFILE 1.3.4")]
    [InlineData("")]
    public void IncompleteFrameworkIsNotRecognized(string contents)
    {
        File.WriteAllText(Path.Combine(Paths.Profile, "msimg32.dll"), contents);
        Assert.Equal(BetterNcmEnvironment.Unknown, BetterNcmEnvironment.ReadFramework(Paths.Profile));
    }

    [Fact]
    public void FrameworkSizeLimitAppliesEvenWhenAllMarkersAreInTheFirstBlock()
    {
        const int limit = 8 * 1024 * 1024;
        var file = Path.Combine(Paths.Profile, "msimg32.dll");
        using (var stream = File.Create(file))
        {
            stream.Write("BETTERNCM_PROFILE betterncm_version 1.3.4"u8);
            stream.SetLength(limit);
        }
        Assert.Equal("1.3.4", BetterNcmEnvironment.ReadFramework(Paths.Profile));
        using (var stream = File.OpenWrite(file)) stream.SetLength(limit + 1);
        Assert.Equal(BetterNcmEnvironment.Unknown, BetterNcmEnvironment.ReadFramework(Paths.Profile));
    }

    [Fact]
    public void StaleOrBrokenPackagesAreNotMissingOrRunning()
    {
        Directory.CreateDirectory(Paths.Plugins);
        File.WriteAllText(Path.Combine(Paths.Plugins, "InfLink-rs.plugin"), "invalid");
        var result = BetterNcmEnvironment.Inspect(Paths);
        Assert.Equal(BetterNcmEnvironment.Unknown, result.InfLink);
        Assert.False(result.Ready);
        Assert.False(result.CanInstall);
        File.WriteAllText(Path.Combine(Paths.Profile, "msimg32.dll"), "other");
        Assert.Equal(BetterNcmEnvironment.Unknown, BetterNcmEnvironment.ReadFramework(Paths.Profile));
    }

    [Fact]
    public async Task InstallerMayStayOpenAndCancellationStopsWaiting()
    {
        var changes = System.Threading.Channels.Channel.CreateBounded<bool>(1);
        var ready = false;
        var waiting = BetterNcmInstaller.WaitForFrameworkAsync(() => ready, () => false, changes.Reader, default);
        Assert.False(waiting.IsCompleted);
        ready = true;
        changes.Writer.TryWrite(true);
        await waiting.WaitAsync(TimeSpan.FromSeconds(3));
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BetterNcmInstaller.WaitForFrameworkAsync(() => false, () => true, changes.Reader, stop.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => BetterNcmInstaller.InstallQueue(Paths, stop.Token));
        Assert.False(Directory.Exists(Paths.Queue));
    }

    [Fact]
    public void ChangingThePlanRequiresAnotherExplicitClick()
    {
        var plan = new BetterNcmEnvironment("3.1.46.205697", "1.3.4", null, "1.2.0", true);
        Assert.True(plan.Unverified);
        Assert.True(plan.MatchesPlan(plan with { QueueOnline = true }));
        Assert.False(plan.MatchesPlan(null));
        Assert.False((plan with { Framework = null, Ready = false }).MatchesPlan(plan));
        Assert.False((plan with { Client = "2.10.13" }).CanInstall);
        Assert.False((plan with { InfLink = "3.4.0" }).CanInstall);
        Assert.Equal("UI_PluginReview", (plan with { Framework = "unknown", Ready = false }).Summary);
    }

    [Fact]
    public void InvalidReleaseContentFailsClosed()
    {
        Assert.Throws<InvalidDataException>(() => PluginAsset.Installer.Validate(new byte[PluginAsset.Installer.Bytes]));
        Assert.Throws<InvalidDataException>(() => PluginAsset.InfLink.Validate([]));
    }
}
