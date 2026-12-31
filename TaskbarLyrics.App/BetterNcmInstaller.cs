using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Channels;

namespace TaskbarLyrics.App;

internal sealed record PluginAsset(string Url, int Bytes, string Sha256)
{
    internal static readonly PluginAsset Installer = new(
        "https://github.com/std-microblock/BetterNCM-Installer/releases/download/1.2.0/betterncm_installer.exe",
        673280, "F4AABE8FBC09BB78AD66AAA28DBD26F2FB01D782CBA0611152CF8F5CC6CB1468");
    internal static readonly PluginAsset InfLink = new(
        "https://github.com/apoint123/inflink-rs/releases/download/v3.4.1/InfLink-rs.plugin",
        1660920, "5B4AB75B8CAA4D48AA26EF2D0B5E9A808EE92BB6F8B0C69ACBF4AC3044F64367");

    internal async Task<byte[]> FetchAsync(CancellationToken token)
    {
        using var client = new HttpClient { MaxResponseContentBufferSize = Bytes, Timeout = TimeSpan.FromMinutes(2) };
        using var response = await client.GetAsync(Url, token);
        response.EnsureSuccessStatusCode();
        var data = await response.Content.ReadAsByteArrayAsync(token);
        Validate(data);
        return data;
    }

    internal void Validate(byte[] data)
    {
        if (data.Length != Bytes || Convert.ToHexString(SHA256.HashData(data)) != Sha256)
            throw new InvalidDataException("Release checksum mismatch");
    }
}

internal static class BetterNcmInstaller
{
    internal static async Task InstallAsync(BetterNcmPaths paths, BetterNcmEnvironment current,
        Action<string> report, CancellationToken token)
    {
        if (!current.CanInstall) return;
        if (current.Framework == null)
        {
            report("download");
            await RunInstallerAsync(paths, report, token);
        }

        token.ThrowIfCancellationRequested();
        current = BetterNcmEnvironment.Inspect(paths);
        if (!current.Ready) throw new IOException("Framework not ready");
        if (current.Queue == null)
        {
            report("queue");
            InstallQueue(paths, token);
        }
        if (current.InfLink == null)
        {
            report("infLink");
            var data = await PluginAsset.InfLink.FetchAsync(token);
            if (!BetterNcmPaths.LocalPath(paths.Plugins) || !Directory.Exists(paths.Plugins))
                throw new IOException("Missing plugins directory");
            var pending = Path.Combine(paths.Plugins, $"{Guid.NewGuid():N}.tmp");
            try
            {
                await File.WriteAllBytesAsync(pending, data, token);
                token.ThrowIfCancellationRequested();
                File.Move(pending, Path.Combine(paths.Plugins, "InfLink-rs.plugin"));
            }
            finally { File.Delete(pending); }
        }
    }

    internal static void InstallQueue(BetterNcmPaths paths, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var parent = Path.GetDirectoryName(paths.Queue)!;
        if (!BetterNcmPaths.LocalPath(parent)) throw new IOException("Invalid plugin directory");
        Directory.CreateDirectory(parent);
        var stage = Path.Combine(paths.Profile, $".queue-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stage);
        string[] files = ["main.js", "manifest.json"];
        try
        {
            foreach (var file in files)
            {
                using var resource = typeof(BetterNcmInstaller).Assembly.GetManifestResourceStream("TaskbarLyricsQueue." + file)
                    ?? throw new InvalidDataException("Missing embedded queue plugin");
                using var output = new FileStream(Path.Combine(stage, file), FileMode.CreateNew, FileAccess.Write);
                resource.CopyTo(output);
            }
            token.ThrowIfCancellationRequested();
            Directory.Move(stage, paths.Queue);
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                foreach (var file in files) File.Delete(Path.Combine(stage, file));
                Directory.Delete(stage);
            }
        }
    }

    private static async Task RunInstallerAsync(BetterNcmPaths paths, Action<string> report, CancellationToken token)
    {
        var data = await PluginAsset.Installer.FetchAsync(token);
        var folder = Directory.CreateTempSubdirectory("TaskbarLyrics-BetterNCM-");
        var file = Path.Combine(folder.FullName, "betterncm_installer.exe");
        Process? installer = null;
        try
        {
            await File.WriteAllBytesAsync(file, data, token);
            using var locked = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (Convert.ToHexString(SHA256.HashData(locked)) != PluginAsset.Installer.Sha256)
                throw new InvalidDataException("Installer checksum mismatch");
            token.ThrowIfCancellationRequested();
            installer = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, WorkingDirectory = folder.FullName })
                ?? throw new IOException("Cannot start BetterNCM Installer");
            report("waiting");
            // The installer stays open after success. Its exit alone never indicates success.
            var clientFolder = Path.GetDirectoryName(paths.Client!)!;
            var signals = Channel.CreateBounded<bool>(1);
            using var watcher = WatchFramework(clientFolder, signals.Writer);
            await WaitForFrameworkAsync(() => Directory.Exists(paths.Plugins) &&
                BetterNcmEnvironment.ReadFramework(clientFolder) == "1.3.4",
                () => installer.HasExited, signals.Reader, token);
        }
        finally
        {
            if (installer == null) CleanUp(file, folder);
            else TaskObserver.Observe(CleanUpAfterExitAsync(installer, file, folder), "BetterNCM installer cleanup");
        }
    }

    private static FileSystemWatcher? WatchFramework(string folder, ChannelWriter<bool> changes)
    {
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(folder, "msimg32.dll");
            watcher.Created += (_, _) => changes.TryWrite(true);
            watcher.Renamed += (_, _) => changes.TryWrite(true);
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            watcher?.Dispose();
            return null; // Periodic checks still cover creation and missed events.
        }
    }

    internal static async Task WaitForFrameworkAsync(Func<bool> ready, Func<bool> exited,
        ChannelReader<bool> signals, CancellationToken token)
    {
        var start = Stopwatch.GetTimestamp();
        long? closed = null;
        while (Stopwatch.GetElapsedTime(start) < TimeSpan.FromMinutes(5))
        {
            token.ThrowIfCancellationRequested();
            try { if (ready()) return; }
            catch (IOException) { /* An in-progress copy can temporarily lock the framework file. */ }
            if (exited()) closed ??= Stopwatch.GetTimestamp();
            if (closed.HasValue && Stopwatch.GetElapsedTime(closed.Value) > TimeSpan.FromSeconds(6)) break;
            using var tick = CancellationTokenSource.CreateLinkedTokenSource(token);
            tick.CancelAfter(TimeSpan.FromSeconds(2));
            try { await signals.ReadAsync(tick.Token); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        }
        throw new TimeoutException();
    }

    private static async Task CleanUpAfterExitAsync(Process process, string file, DirectoryInfo folder)
    {
        using (process)
        {
            try { await process.WaitForExitAsync(); }
            catch (InvalidOperationException) { return; }
            CleanUp(file, folder);
        }
    }

    private static void CleanUp(string file, DirectoryInfo folder)
    {
        try
        {
            File.Delete(file);
            folder.Delete(); // Never remove files left behind by the third-party installer.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
