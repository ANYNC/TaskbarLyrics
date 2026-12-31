using System.IO;
using System.IO.Compression;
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
        Assert.False(SettingsWebMessageRouter.IsPluginCommand(message, page + ".other"));
        Assert.False(SettingsWebMessageRouter.IsPluginCommand(
            SettingsWebMessageRouter.Parse(request.Replace("{}", """{"url":"test"}"""))!, page));
        Assert.Null(SettingsWebMessageRouter.Parse(request.Replace(":1", ":2")));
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
    public void StaleOrBrokenPackagesAreNotMissingOrRunning()
    {
        Directory.CreateDirectory(Paths.Plugins);
        File.WriteAllText(Path.Combine(Paths.Plugins, "InfLink-rs.plugin"), "invalid");
        using (var zip = ZipFile.Open(Path.Combine(Paths.Plugins, "PluginMarket.plugin"), ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            writer.Write("""{"name":"PluginMarket","version":"0.8.0"}""");
        var result = BetterNcmEnvironment.Inspect(Paths);
        Assert.Equal("0.8.0", result.Market);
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
        var plan = new BetterNcmEnvironment("3.1.46.205697", "1.3.4", null, "1.2.0", null, true);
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
