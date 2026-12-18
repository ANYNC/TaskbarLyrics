using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using TaskbarLyrics.Core.Utilities;
using TaskbarLyrics.Updates;

namespace TaskbarLyrics.App;

internal static class UpdateStartup
{
    private static NamedPipeClientStream? _startup;
    private static string? _session;
    public static bool AwaitingConfirmation => _startup is not null;
    public static bool RolledBack { get; private set; }

    public static bool CanStart(string[] args)
    {
        try
        {
            if (args is ["--confirm-update", var session, var server])
            {
                if (!Guid.TryParseExact(session, "N", out _) || !int.TryParse(server, out var pid)) return false;
                if (!HasPhase(AppContext.BaseDirectory, session, UpdateChecker.GetCurrentVersion(), "Installed")) return false;
                _startup = UpdateChannel.ConnectAsync(session, "startup", pid, CancellationToken.None).GetAwaiter().GetResult();
                _session = session;
                return true;
            }
            RolledBack = args is ["--update-rolled-back"];
            var root = AppContext.BaseDirectory;
            if (!Directory.Exists(Path.Combine(root, UpdatePackage.LegacyTransactionDirectory)) &&
                !Directory.Exists(UpdateGuard.GetTransactionRoot(root)) && !UpdateGuard.SetupPending(root)) return true;
            using var lease = AcquireStartupLock(root);
            if (UpdateGuard.SetupPending(root)) throw new IOException("Setup recovery required.");
            if (!UpdateGuard.Pending(root)) return true;

            // Run our embedded helper outside the directory being repaired.
            using var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("TaskbarLyrics.Updater.Payload")
                ?? throw new IOException("Recovery helper unavailable.");
            var directory = Path.Combine(Path.GetTempPath(), "TaskbarLyrics", "Updates", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var helper = Path.Combine(directory, "updater.exe");
            using (var output = new FileStream(helper, FileMode.CreateNew)) payload.CopyTo(output);
            var start = new ProcessStartInfo(helper) { UseShellExecute = false, WorkingDirectory = directory };
            start.ArgumentList.Add("--recover");
            start.ArgumentList.Add(root);
            start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            using var child = Process.Start(start) ?? throw new IOException("Cannot start recovery.");
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
            System.Text.Json.JsonException or InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
        {
            Log.Warn($"Update startup blocked: {ex.Message}");
            return false;
        }
    }

    internal static bool HasPhase(string root, string session, string version, string phase)
    {
        if (!Guid.TryParseExact(session, "N", out _)) return false;
        try
        {
            var path = UpdatePackage.Contained(UpdateGuard.GetTransactionRoot(root), session + "/journal.json");
            if (!File.Exists(path) || new FileInfo(path).Length > 4194304) return false;
            var journal = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllBytes(path), UpdateJsonContext.Default.Journal);
            return journal is { SchemaVersion: 2, Product: "TaskbarLyrics" } &&
                journal.TransactionId == session && journal.TargetVersion == version && journal.Phase == phase &&
                string.Equals(Path.TrimEndingDirectorySeparator(root), Path.TrimEndingDirectorySeparator(journal.Root),
                    StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            return false;
        }
    }

    private static FileStream AcquireStartupLock(string root)
    {
        // Older updaters launch the new executable immediately before releasing their lock.
        var wait = Stopwatch.StartNew();
        while (true)
        {
            try { return UpdateGuard.Acquire(root); }
            catch (IOException) when (wait.Elapsed < TimeSpan.FromSeconds(3)) { Thread.Sleep(100); }
        }
    }

    public static async Task<bool> ConfirmAsync()
    {
        using var pipe = _startup!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await UpdateChannel.SendAsync(pipe, $"ready:{_session}:{UpdateChecker.GetCurrentVersion()}", timeout.Token);
            await UpdateChannel.ExpectAsync(pipe, "committed", timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException)
        {
            if (HasPhase(AppContext.BaseDirectory, _session!, UpdateChecker.GetCurrentVersion(), "Committed")) return true;
            Log.Warn($"Update confirmation failed: {ex.Message}");
            return false;
        }
        finally { _startup = null; }
    }
}
