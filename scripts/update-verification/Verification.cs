using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using TaskbarLyrics.Updates;

internal static class Verification
{
    private const string OldVersion = "1.7.6";
    private const string NewVersion = "1.7.9";

    public static async Task<int> Main(string[] args)
    {
        if (args is not [var testRoot] ||
            !Guid.TryParseExact(Path.GetFileName(testRoot), "N", out _) ||
            !string.Equals(Path.GetFileName(Path.GetDirectoryName(testRoot)), "update-verification", StringComparison.Ordinal))
            return 90;

        try
        {
            foreach (var scenario in new[] { "success", "installed-success", "invalid-digest", "startup-failure", "wrong-version", "interruption", "auto-recover", "locked-file" })
            {
                await RunScenarioAsync(Path.GetFullPath(testRoot), scenario);
                Console.WriteLine($"PASS {scenario}");
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static async Task RunScenarioAsync(string testRoot, string scenario)
    {
        var fixture = Path.Combine(testRoot, scenario);
        var root = Path.Combine(fixture, "installed app");
        var state = Path.Combine(fixture, "state");
        var local = Path.Combine(fixture, "local");
        var temp = Path.Combine(fixture, "temp");
        var roaming = Path.Combine(fixture, "roaming");
        foreach (var path in new[] { state, local, temp, roaming }) Directory.CreateDirectory(path);
        Environment.SetEnvironmentVariable("TBL_TEST_LOCAL_ROOT", local);
        Environment.SetEnvironmentVariable("TEMP", temp);
        Environment.SetEnvironmentVariable("TMP", temp);
        Require(string.Equals(UpdateGuard.GetLocalRoot(), local, StringComparison.OrdinalIgnoreCase),
            "The updater was built without isolated user paths.");

        WriteMarker(state, "mode", scenario);
        CopyFiles(Path.Combine(testRoot, "old"), root);
        var oldPage = Path.Combine(root, "Web", "Settings", "settings.html");
        WriteFile(oldPage, "old settings page");
        var retired = Path.Combine(root, "Assets", "retired.txt");
        var modified = Path.Combine(root, "Assets", "modified-retired.txt");
        var unchanged = Path.Combine(root, "Assets", "shared.txt");
        WriteFile(retired, "original file to retire");
        WriteFile(modified, "original contents");
        WriteFile(unchanged, "unchanged across updates");
        var expectedUnchangedTimestamp = new DateTime(2015, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(unchanged, expectedUnchangedTimestamp);
        var installed = scenario == "installed-success";
        var manifest = Path.Combine(root, installed ? "install-manifest.json" : ".tbl-program-files.json");
        var owned = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(root, path).Replace('\\', '/'),
                path => FormattableString.Invariant($"{new FileInfo(path).Length}:{Hash(path)}"));
        File.WriteAllText(manifest, JsonSerializer.Serialize(new
        {
            formatVersion = 1,
            version = OldVersion,
            files = owned.Keys,
            fileFingerprints = owned,
            startMenuShortcut = installed,
            desktopShortcut = false
        }));
        var previousManifestHash = Hash(manifest);

        var packageSource = Path.Combine(fixture, "package");
        var stagedRoot = Path.Combine(packageSource, $"TaskbarLyrics-{NewVersion}");
        CopyFiles(Path.Combine(testRoot, "new"), stagedRoot);
        WriteFile(Path.Combine(stagedRoot, "Web", "Settings", "settings.html"), "new settings page");
        WriteFile(Path.Combine(stagedRoot, "Assets", "added.txt"), "a new file");
        WriteFile(Path.Combine(stagedRoot, "Assets", "shared.txt"), "unchanged across updates");
        var package = Path.Combine(fixture, $"TaskbarLyrics-{NewVersion}.zip");
        ZipFile.CreateFromDirectory(packageSource, package);
        var digest = scenario == "invalid-digest" ? new string('0', 64) : Hash(package);
        var session = Guid.NewGuid().ToString("N");
        var transaction = Path.Combine(UpdateGuard.GetTransactionRoot(root), session);
        var preserved = new Dictionary<string, string>
        {
            [modified] = "user customization",
            [Path.Combine(root, "user-extra.txt")] = "a user-supplied file",
            [Path.Combine(root, "Logs", "app.log")] = "an existing log",
            [Path.Combine(roaming, "TaskbarLyrics", "settings.json")] = """{"Language":"zh-CN"}""",
            [Path.Combine(roaming, "TaskbarLyrics", "cache", "lyrics.lrc")] = "[00:00.10] lyric"
        };
        if (installed) preserved[Path.Combine(root, "Uninstall.exe")] = "fixture uninstaller";
        foreach (var (path, content) in preserved) WriteFile(path, content);
        var savedHashes = preserved.Keys.ToDictionary(path => path, Hash);
        var updater = Path.Combine(testRoot, "updater", "TaskbarLyrics.Updater.exe");
        var executable = Path.Combine(root, "TaskbarLyrics.exe");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(65));
        var token = timeout.Token;
        using var held = scenario == "locked-file" ? File.Open(oldPage, FileMode.Open, FileAccess.Read, FileShare.None) : null;
        using var old = Start(executable, "--apply", updater, package, $"sha256:{digest}", session);
        Process? updating = null;
        try
        {
            if (scenario is "invalid-digest" or "locked-file")
            {
                Require(await ReadMarkerAsync(state, "prepare-refused", token) != "0", "Preparation did not report failure.");
                Require(!old.HasExited, "Rejected package caused the previous version to exit.");
                Require(!File.Exists(Path.Combine(state, "prepared")), "Failed preparation reached the quit handshake.");
                WriteMarker(state, "finish", "");
                await RequireExitAsync(old, true, token);
                held?.Dispose();
            }
            else
            {
                while (!File.Exists(Path.Combine(state, "prepared")))
                {
                    Require(!File.Exists(Path.Combine(state, "prepare-refused")), $"Update preparation failed. See {temp}.");
                    await Task.Delay(40, token);
                }
                Require(await ReadMarkerAsync(state, "prepared", token) == OldVersion, "The original app never acknowledged preparation.");
                updating = await ReadProcessAsync(state, "updater-process", updater, token);
                WriteMarker(state, "continue", "");
                await RequireExitAsync(old, true, token);
                if (scenario is "success" or "installed-success")
                {
                    await RequireExitAsync(updating, true, token);
                    Require(await ReadMarkerAsync(state, "committed", token) == NewVersion, "New version did not receive commit acknowledgement.");
                    Require(!UpdateGuard.Pending(root), "A successful update left a pending journal.");
                }
                else if (scenario is "startup-failure" or "wrong-version")
                {
                    await RequireExitAsync(updating, false, token);
                    Require(await ReadMarkerAsync(state, "rolled-back", token) == OldVersion, "Rollback did not restart the old version.");
                    Require(!UpdateGuard.Pending(root), "Startup failure left a pending journal.");
                }
                else
                {
                    Require(await ReadMarkerAsync(state, "startup-connected", token) == NewVersion, "New process did not connect.");
                    Require(UpdateGuard.Pending(root), "Interrupted transaction was not detectable.");
                    Require(File.ReadAllText(oldPage) == "new settings page", "Interruption did not occur after file replacement.");
                    using var interrupted = await ReadProcessAsync(state, "new-process", executable, token);
                    await StopFixtureAsync(updating, token);
                    await StopFixtureAsync(interrupted, token);
                    Require(UpdateGuard.Pending(root), "The pending transaction disappeared before recovery.");
                    var recovery = Path.Combine(transaction, "recovery.exe");
                    Require(File.Exists(recovery), "The interrupted transaction had no recovery executable.");
                    using var recoveryProcess = scenario == "auto-recover"
                        ? Start(executable, "--check-pending")
                        : Start(recovery, "--recover", root);
                    await RequireExitAsync(recoveryProcess, true, token);
                    Require(await ReadMarkerAsync(state, "rolled-back", token) == OldVersion, "Recovery did not restart the old version.");
                    Require(!UpdateGuard.Pending(root), "Recovery left a pending journal.");
                }
            }

            var success = scenario is "success" or "installed-success";
            Require(UpdatePackage.ReadVersion(root) == (success ? NewVersion : OldVersion), "Unexpected installed executable version.");
            Require(Hash(executable) == Hash(Path.Combine(testRoot, success ? "new" : "old", "TaskbarLyrics.exe")),
                "Installed executable bytes did not match the expected version.");
            Require(File.ReadAllText(oldPage) == (success ? "new settings page" : "old settings page"), "Incorrect settings page.");
            Require(File.Exists(Path.Combine(root, "Assets", "added.txt")) == success, "Added file was not installed or rolled back.");
            Require(File.Exists(retired) == !success, "Obsolete managed file was not deleted or restored.");
            Require(File.GetLastWriteTimeUtc(unchanged) == expectedUnchangedTimestamp, "Unchanged file was rewritten.");
            if (success)
            {
                using var ownership = JsonDocument.Parse(File.ReadAllText(manifest));
                Require(ownership.RootElement.GetProperty("version").GetString() == NewVersion, "Manifest version did not advance.");
                var paths = ownership.RootElement.GetProperty("files").EnumerateArray().Select(entry => entry.GetString()).ToArray();
                Require(paths.Contains("Assets/added.txt") && !paths.Contains("Assets/retired.txt") && !paths.Contains("Assets/modified-retired.txt"),
                    "The committed manifest has the wrong file ownership.");
                Require(ownership.RootElement.GetProperty("startMenuShortcut").GetBoolean() == installed, "Setup shortcut preference changed.");
            }
            else Require(Hash(manifest) == previousManifestHash, "The old ownership manifest was not restored.");
            foreach (var (path, hash) in savedHashes)
                Require(File.Exists(path) && Hash(path) == hash, $"Preserved file changed: {path}");
        }
        finally
        {
            using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await StopFixtureAsync(old, cleanupTimeout.Token);
            if (updating is not null)
            {
                using (updating) await StopFixtureAsync(updating, cleanupTimeout.Token);
            }
        }
    }

    public static Process Start(string file, params string[] arguments)
    {
        var start = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(file)!
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return Process.Start(start) ?? throw new IOException($"Cannot start fixture process at {file}.");
    }

    private static async Task<Process> ReadProcessAsync(string state, string marker, string expectedFile, CancellationToken token)
    {
        var identity = (await ReadMarkerAsync(state, marker, token)).Split('\n');
        var process = Process.GetProcessById(int.Parse(identity[0]));
        // Claim the actual process handle before trusting the PID or attempting termination.
        _ = process.SafeHandle;
        if (process.StartTime.ToUniversalTime().Ticks != long.Parse(identity[1]) ||
            !string.Equals(process.MainModule?.FileName, expectedFile, StringComparison.OrdinalIgnoreCase))
        {
            process.Dispose();
            throw new IOException("Unexpected fixture process identity.");
        }
        return process;
    }

    private static async Task RequireExitAsync(Process process, bool success, CancellationToken token)
    {
        await process.WaitForExitAsync(token);
        Require((process.ExitCode == 0) == success, $"Unexpected fixture process exit code {process.ExitCode}.");
    }

    private static async Task StopFixtureAsync(Process process, CancellationToken token)
    {
        if (process.HasExited) return;
        try { process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) when (process.HasExited) { }
        await process.WaitForExitAsync(token);
    }

    public static void WriteMarker(string state, string marker, string content)
    {
        var path = Path.Combine(state, marker);
        var scratch = path + ".tmp";
        File.WriteAllText(scratch, content);
        File.Move(scratch, path);
    }

    public static async Task WaitForFileAsync(string path, CancellationToken token)
    {
        while (!File.Exists(path)) await Task.Delay(40, token);
    }

    private static async Task<string> ReadMarkerAsync(string state, string marker, CancellationToken token)
    {
        var path = Path.Combine(state, marker);
        await WaitForFileAsync(path, token);
        return await File.ReadAllTextAsync(path, token);
    }

    private static void WriteFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static void CopyFiles(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void Require(bool expected, string message)
    {
        if (!expected) throw new InvalidOperationException(message);
    }
}
