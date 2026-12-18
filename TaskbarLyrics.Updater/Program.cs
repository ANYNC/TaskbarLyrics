using System.Diagnostics;
using System.Text.Json;

namespace TaskbarLyrics.Updates;

public sealed record UpdateRequest(int ProtocolVersion, string Root, string Package, string Version, string Digest,
    int MainPid, long MainStartedTicks, string SessionId, string OperationKind,
    string FailureMessage, string RecoveryInstructions);

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--validate-package")
        {
            var temporary = Path.Combine(Path.GetTempPath(), "TaskbarLyrics-package-validation-" + Guid.NewGuid().ToString("N"));
            try
            {
                await UpdatePackage.ExtractAsync(args[1], args[2], temporary);
                UpdatePackage.ValidateExecutable(Path.Combine(temporary, UpdatePackage.EntryPoint), args[2]);
                return 0;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            { Console.Error.WriteLine(error.Message); return 1; }
            finally { if (Directory.Exists(temporary)) Directory.Delete(temporary, true); }
        }
        var stage = "initialize";
        var failureMessage = "TaskbarLyrics";
        string? transaction = null;
        bool authorizedExit = false;
        try
        {
            if (args.Length is 2 or 3 && args[0] == "--recover")
            {
                stage = "recover interrupted update";
                var messageFile = Path.Combine(AppContext.BaseDirectory, "failure-message.txt");
                if (File.Exists(messageFile)) failureMessage = File.ReadAllText(messageFile);
                if (args.Length == 3) await WaitForLauncherAsync(int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture));
                var installation = Path.GetFullPath(args[1]);
                using (UpdateGuard.Acquire(installation))
                using (InstanceLock())
                {
                    RejectPendingSetup(installation);
                    if (!UpdateGuard.Pending(installation)) return 0;
                    foreach (var session in UpdateGuard.Sessions(installation))
                        UpdateTransaction.Recover(installation, session);
                }
                Start(installation, "--update-rolled-back").Dispose();
                return 0;
            }

            if (args.Length != 1 || new FileInfo(args[0]).Length > 16384) return 1;
            stage = "read request";
            var bytes = await File.ReadAllBytesAsync(args[0]);
            var request = JsonSerializer.Deserialize(bytes, UpdateJsonContext.Default.UpdateRequest)
                ?? throw new InvalidDataException("Invalid request.");
            failureMessage = request.FailureMessage;
            if (request.ProtocolVersion != 2 || !Guid.TryParseExact(request.SessionId, "N", out _) ||
                request.OperationKind != "upgrade") throw new InvalidDataException("Invalid update session.");
            var root = Path.GetFullPath(request.Root);
            using var main = Process.GetProcessById(request.MainPid);
            if (main.StartTime.ToUniversalTime().Ticks != request.MainStartedTicks ||
                !string.Equals(main.MainModule?.FileName, Path.Combine(root, UpdatePackage.EntryPoint), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid main process identity.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var token = timeout.Token;
            using var pipe = await UpdateChannel.ConnectAsync(request.SessionId, "prepare", main.Id, token);
            await UpdateChannel.ExpectAsync(pipe, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), token);

            UpdateMaintenance.Record(request.SessionId, $"Preparing {request.Version}");
            stage = "acquire update lock";
            using var directoryLock = UpdateGuard.Acquire(root);
            RejectPendingSetup(root);
            if (UpdateGuard.Pending(root)) throw new InvalidDataException("Recovery required before updating.");
            var current = UpdatePackage.ReadVersion(root);
            if (!Version.TryParse(current, out var oldVersion) || !Version.TryParse(request.Version, out var newVersion) ||
                newVersion <= oldVersion) throw new InvalidDataException("Invalid target version.");

            stage = "verify update package";
            using var package = File.OpenRead(request.Package);
            await UpdatePackage.VerifyDigestAsync(package, request.Digest, token);
            var transactionRoot = UpdatePackage.GetTransactionRoot(root);
            transaction = UpdatePackage.Contained(transactionRoot, request.SessionId);
            if (Directory.Exists(transaction)) throw new IOException("Duplicate transaction.");
            Directory.CreateDirectory(transaction);
            File.WriteAllText(Path.Combine(transaction, "preparing"), request.SessionId);
            var staging = Path.Combine(transaction, "staging");
            using (var archive = System.IO.Compression.ZipFile.OpenRead(request.Package))
            {
                var entries = UpdatePackage.Inspect(archive, request.Version, staging, token);
                await RequireSpaceAsync(transaction, entries.Values.Sum(entry => entry.Length), pipe, token);
            }
            var files = await UpdatePackage.ExtractAsync(request.Package, request.Version, staging, token);
            UpdatePackage.ValidateExecutable(Path.Combine(staging, UpdatePackage.EntryPoint), request.Version);
            stage = "plan changes";
            var plan = UpdateTransaction.Prepare(root, transaction, staging, files, current, request.Version);
            var sameVolume = string.Equals(Path.GetPathRoot(root), Path.GetPathRoot(transaction), StringComparison.OrdinalIgnoreCase);
            await RequireSpaceAsync(transaction, checked(plan.BackupBytes + (sameVolume ? plan.InstallBytes : 0)), pipe, token);
            if (!sameVolume) await RequireSpaceAsync(root, plan.InstallBytes, pipe, token);
            using (new FileStream(Path.Combine(root, ".tbl-probe-" + request.SessionId), FileMode.CreateNew,
                       FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }

            stage = "prepare recovery files";
            File.Copy(Environment.ProcessPath!, Path.Combine(transaction, "recovery.exe"));
            await File.WriteAllTextAsync(Path.Combine(transaction, "failure-message.txt"), request.FailureMessage, token);
            await File.WriteAllTextAsync(Path.Combine(transaction, "RECOVERY.txt"), request.RecoveryInstructions, token);
            await UpdateChannel.SendAsync(pipe, "prepared", token);
            await UpdateChannel.ExpectAsync(pipe, "exit", token);
            authorizedExit = true;
            UpdateMaintenance.Record(request.SessionId, "Preparation confirmed, waiting for exit");
            stage = "wait for previous process exit";
            await main.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));

            Process? updated = null;
            var committed = false;
            try
            {
                stage = "replace package files";
                using (InstanceLock())
                {
                    if (UpdatePackage.ReadVersion(root) != current)
                        throw new InvalidDataException("The installed version changed while preparing the update.");
                    UpdateTransaction.Apply(plan);
                }
                UpdateMaintenance.Record(request.SessionId, "Installed, awaiting startup");
                stage = "confirm new application startup";
                using var server = UpdateChannel.Listen(request.SessionId, "startup");
                using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(UpdatePackage.StartupConfirmationTimeoutSeconds));
                updated = Start(root, "--confirm-update", request.SessionId, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                await UpdateChannel.AcceptAsync(server, updated, startup.Token);
                await UpdateChannel.ExpectAsync(server, $"ready:{request.SessionId}:{request.Version}", startup.Token);
                if (updated.HasExited) throw new IOException("Updated process exited during confirmation.");
                stage = "commit update journal";
                UpdateTransaction.Commit(transaction);
                committed = true;
                UpdateMaintenance.Record(request.SessionId, "Startup confirmed, committed");
                try { await UpdateChannel.SendAsync(server, "committed", startup.Token); }
                catch (Exception error) when (error is IOException or OperationCanceledException)
                {
                    // The client can still read the committed journal if acknowledgement was lost.
                    UpdateMaintenance.Record(request.SessionId, "Commit acknowledgement interrupted");
                    return 0;
                }
            }
            catch
            {
                // Closing the startup pipe asks the unconfirmed application to exit.
                // Keep the journal intact if its process or another instance still owns the files.
                if (!committed)
                {
                    if (updated is not null) await updated.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
                    using (InstanceLock())
                    {
                        if (File.Exists(Path.Combine(transaction, "journal.json"))) UpdateTransaction.Recover(root, transaction);
                    }
                    UpdateMaintenance.Record(request.SessionId, "Rolled back");
                    directoryLock.Dispose();
                    Start(root, "--update-rolled-back").Dispose();
                }
                throw;
            }
            finally { updated?.Dispose(); }
            package.Dispose();
            UpdateMaintenance.DeleteFinished(transaction);
            UpdateMaintenance.CleanDownload(request);
            return 0;
        }
        catch (Exception ex)
        {
            var logs = Path.Combine(Path.GetTempPath(), "TaskbarLyrics", "Updates");
            Directory.CreateDirectory(logs);
            var log = Path.Combine(logs, "failure-" + Guid.NewGuid().ToString("N") + ".log");
            await File.WriteAllTextAsync(log, "Stage: " + stage + "\n" + ex + "\nRecovery: " + transaction);
            if (OperatingSystem.IsWindows() && (authorizedExit || args.FirstOrDefault() == "--recover"))
                ShowFailure(failureMessage, log);
            return 1;
        }
    }

    private static async Task WaitForLauncherAsync(int pid)
    {
        try
        {
            using var launcher = Process.GetProcessById(pid);
            await launcher.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
        catch (ArgumentException) { /* Already exited. */ }
    }

    private static void RejectPendingSetup(string root)
    {
        if (UpdateGuard.SetupPending(root)) throw new IOException("Setup recovery required.");
    }

    private static async Task RequireSpaceAsync(string directory, long bytes, Stream pipe, CancellationToken token)
    {
        if (new DriveInfo(Path.GetPathRoot(directory)!).AvailableFreeSpace >= checked(bytes + 64L * 1024 * 1024)) return;
        await UpdateChannel.SendAsync(pipe, "no-space", token);
        throw new IOException("Insufficient disk space for update.");
    }

    private static FileStream InstanceLock() => new(Path.Combine(UpdateGuard.GetLocalRoot(), "TaskbarLyrics.lock"),
        FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    private static Process Start(string root, params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(root, UpdatePackage.EntryPoint)) { WorkingDirectory = root, UseShellExecute = false };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return Process.Start(start) ?? throw new IOException("Failed to launch application.");
    }

    private static void ShowFailure(string message, string log)
    {
#if !UPDATE_TEST_HOST
        _ = MessageBox(IntPtr.Zero,
        message + "\n\n" + log, "TaskbarLyrics", 0x10);
#endif
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBox(IntPtr window, string text, string caption, uint type);
}
