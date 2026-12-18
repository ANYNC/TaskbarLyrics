using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using TaskbarLyrics.Updates;
using TaskbarLyrics.App;

internal static class FixtureApp
{
    internal static readonly string Version = Assembly.GetExecutingAssembly()
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    public static async Task<int> Main(string[] args)
    {
        var root = AppContext.BaseDirectory;
        var testDirectory = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root))!;
        var state = Path.Combine(testDirectory, "state");
        if (!Directory.Exists(state) ||
            !string.Equals(UpdateGuard.GetLocalRoot(), Path.Combine(testDirectory, "local"), StringComparison.OrdinalIgnoreCase))
            return 90;

        var mode = File.ReadAllText(Path.Combine(state, "mode"));
        if (args is ["--check-pending"]) return UpdateStartup.CanStart([]) ? 92 : 0;
        using var singleInstance = new FileStream(Path.Combine(UpdateGuard.GetLocalRoot(), "TaskbarLyrics.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        var token = timeout.Token;

        if (args is ["--confirm-update", var nextSession, var updaterPid])
        {
            using var identity = Process.GetCurrentProcess();
            Verification.WriteMarker(state, "new-process", $"{identity.Id}\n{identity.StartTime.ToUniversalTime().Ticks}");
            if (mode == "startup-failure") return 5;
            if (mode == "wrong-version")
            {
                using var startup = await UpdateChannel.ConnectAsync(nextSession, "startup", int.Parse(updaterPid), token);
                await UpdateChannel.SendAsync(startup, $"ready:{nextSession}:0.0.0", token);
                return 6;
            }
            if (!UpdateStartup.CanStart(args)) return 7;
            Verification.WriteMarker(state, "startup-connected", Version);
            if (mode is "interruption" or "auto-recover") await Task.Delay(Timeout.Infinite, token);
            if (!await UpdateStartup.ConfirmAsync()) return 8;
            Verification.WriteMarker(state, "committed", Version);
            return 0;
        }

        if (args is ["--update-rolled-back"])
        {
            Verification.WriteMarker(state, "rolled-back", Version);
            return 0;
        }

        if (args is not ["--apply", var updater, var package, var digest, var session]) return 91;
        using var self = Process.GetCurrentProcess();
        var request = new UpdateRequest(2, root, package, "1.7.9", digest, self.Id,
            self.StartTime.ToUniversalTime().Ticks, session, "upgrade", "Fixture update failed", "Fixture recovery");
        var requestPath = Path.Combine(state, "request.json");
        var requestBytes = JsonSerializer.SerializeToUtf8Bytes(request, UpdateJsonContext.Default.UpdateRequest);
        await File.WriteAllBytesAsync(requestPath, requestBytes, token);
        using var preparation = UpdateChannel.Listen(session, "prepare");
        using var child = Verification.Start(updater, requestPath);
        Verification.WriteMarker(state, "updater-process", $"{child.Id}\n{child.StartTime.ToUniversalTime().Ticks}");
        try
        {
            await UpdateChannel.AcceptAsync(preparation, child, token);
            await UpdateChannel.SendAsync(preparation,
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(requestBytes)), token);
            await UpdateChannel.ExpectAsync(preparation, "prepared", token);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            await child.WaitForExitAsync(token);
            Verification.WriteMarker(state, "prepare-refused", child.ExitCode.ToString());
            await Verification.WaitForFileAsync(Path.Combine(state, "finish"), token);
            return 0;
        }
        Verification.WriteMarker(state, "prepared", Version);
        await Verification.WaitForFileAsync(Path.Combine(state, "continue"), token);
        await UpdateChannel.SendAsync(preparation, "exit", token);
        return 0;
    }
}


// Supply the two host dependencies of the production startup check.
namespace TaskbarLyrics.App
{
    internal static class UpdateChecker
    {
        public static string GetCurrentVersion() => FixtureApp.Version;
    }
}

namespace TaskbarLyrics.Core.Utilities
{
    internal static class Log
    {
        public static void Warn(string message) => Console.Error.WriteLine(message);
    }
}
