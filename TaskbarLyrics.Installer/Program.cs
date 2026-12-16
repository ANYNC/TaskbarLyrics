using System.Diagnostics;
using System.Globalization;
using TaskbarLyrics.Installer.Core;
using TaskbarLyrics.Installer.UI;

namespace TaskbarLyrics.Installer;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        _ = NativeInterop.SetProcessDpiAwarenessContext(NativeInterop.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

        InstallArguments parsed;
        try
        {
            parsed = InstallArguments.Parse(args);
        }
        catch (Exception ex)
        {
            WriteCliError($"Invalid arguments: {ex.Message}");
            return 1;
        }

        if (parsed.Command == InstallerCommand.Pack)
        {
            return RunPackCommand(parsed);
        }

        if (parsed.Command == InstallerCommand.VerifySetup)
        {
            return RunVerifySetupCommand(parsed);
        }

        var selfPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(selfPath))
        {
            WriteCliError("Unable to resolve current executable path.");
            return 1;
        }

        var comInitialized = NativeInterop.CoInitializeEx(
            0,
            NativeInterop.COINIT_APARTMENTTHREADED | NativeInterop.COINIT_DISABLE_OLE1DDE) >= 0;

        InstallerLogger.Initialize(parsed.LogPath);
        InstallerLogger.Info($"Installer started (uninstall={parsed.Uninstall}, silent={parsed.Silent}).");

        var isTempUninstaller = false;
        var windows = new WindowsIntegration();
        try
        {
            if (parsed.Uninstall)
            {
                if (TryHandoffUninstallToTempCopy(selfPath, parsed, out var handoffExitCode))
                {
                    return handoffExitCode;
                }

                WaitForParentExit(parsed.WaitProcessId);
                isTempUninstaller = IsRunningFromTempUninstaller(selfPath);
            }

            using var instanceGuard = InstallerInstanceGuard.TryAcquire();
            if (!instanceGuard.IsPrimaryInstance)
            {
                InstallerLogger.Warn("Another installer instance is already running.");
                if (!parsed.Silent)
                {
                    FocusExistingInstallerWindow();
                }

                return 7;
            }

            var language = InstallerStrings.DetectLanguage(parsed.LanguageOverride);
            var strings = InstallerStrings.Create(language);

            using var lockGuard = new InstallLockGuard();
            var engine = new InstallEngine(lockGuard, windows);

            if (parsed.Uninstall)
            {
                return RunUninstallFlow(parsed, selfPath, strings, engine, windows);
            }

            return RunInstallFlow(parsed, selfPath, strings, engine, windows);
        }
        finally
        {
            if (isTempUninstaller)
            {
                windows.ScheduleTempSelfDelete(selfPath);
            }

            if (comInitialized)
            {
                NativeInterop.CoUninitialize();
            }
        }
    }

    private static int RunPackCommand(InstallArguments args)
    {
        try
        {
            var stubPath = string.IsNullOrWhiteSpace(args.PackStubPath)
                ? Environment.ProcessPath
                : args.PackStubPath;
            if (string.IsNullOrWhiteSpace(stubPath) ||
                string.IsNullOrWhiteSpace(args.PackZipPath) ||
                string.IsNullOrWhiteSpace(args.ExpectedVersion) ||
                string.IsNullOrWhiteSpace(args.PackOutputPath))
            {
                WriteCliError("Usage: --pack --zip <archive.zip> --version <x.y.z> --output <Setup.exe> [--stub <stub.exe>]");
                return 1;
            }

            var meta = PayloadArchive.Pack(stubPath, args.PackZipPath, args.ExpectedVersion, args.PackOutputPath);
            WriteCliLine($"Packed {args.PackOutputPath} (version={meta.Version}, stub={meta.PayloadOffset}, payload={meta.PayloadLength}, expanded={meta.UncompressedBytes}).");
            return 0;
        }
        catch (Exception ex)
        {
            WriteCliError($"Pack failed: {ex.Message}");
            return 1;
        }
    }

    private static int RunVerifySetupCommand(InstallArguments args)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(args.VerifySetupPath))
            {
                WriteCliError("Usage: --verify-setup <Setup.exe> [--version <x.y.z>]");
                return 1;
            }

            var meta = PayloadArchive.VerifySetup(args.VerifySetupPath, args.ExpectedVersion);
            WriteCliLine($"Verified {args.VerifySetupPath} (version={meta.Version}, payload={meta.PayloadLength}, expanded={meta.UncompressedBytes}).");
            return 0;
        }
        catch (Exception ex)
        {
            WriteCliError($"Verification failed: {ex.Message}");
            return 1;
        }
    }

    private static int RunInstallFlow(
        InstallArguments args,
        string selfPath,
        InstallerStrings strings,
        InstallEngine engine,
        IWindowsIntegration windows)
    {
        if (!PayloadArchive.TryReadMetadata(selfPath, out var payload))
        {
            if (args.Silent)
            {
                WriteCliError(strings.PayloadCorruptedError);
                return 5;
            }

            var errorVm = new InstallerViewModel(
                strings,
                InstallOperationMode.Install,
                targetVersion: "0.0.0",
                installedVersion: null,
                requiredBytes: 0,
                initialDirectory: InstallEnvironment.GetDefaultInstallDirectory());
            errorVm.ApplyOutcome(new InstallResult(InstallOutcomeCode.PayloadCorrupted), allowRunningConflictPrompt: false);

            using var errWindow = new NativeWindow(errorVm, engine, windows, selfPath, payload: null, args.NoLaunch);
            return errWindow.Run();
        }

        var existing = InstallEnvironment.DetectExistingInstallation();
        InstallOperationMode mode;
        string targetDir;
        string? installedVersion = existing?.InstalledVersion;

        if (existing is not null)
        {
            targetDir = existing.InstallDirectory;
            if (!string.IsNullOrEmpty(installedVersion) &&
                PayloadArchive.CompareVersions(installedVersion, payload.Version) == 0)
            {
                mode = InstallOperationMode.Reinstall;
            }
            else
            {
                mode = InstallOperationMode.Upgrade;
            }
        }
        else
        {
            mode = InstallOperationMode.Install;
            targetDir = !string.IsNullOrWhiteSpace(args.InstallDirectory)
                ? args.InstallDirectory
                : InstallEnvironment.GetDefaultInstallDirectory();
        }

        var startMenu = args.CreateStartMenuShortcut ?? true;
        var desktop = args.CreateDesktopShortcut ?? true;
        var autoStart = args.EnableAutoStart ?? false;

        if (args.Silent)
        {
            var req = new InstallRequest(
                selfPath,
                payload,
                targetDir,
                mode,
                startMenu,
                desktop,
                autoStart,
                AllowForceCloseOnLockBusy: false);
            var result = engine.InstallOrUpgradeAsync(req, progress: null, CancellationToken.None).GetAwaiter().GetResult();
            return MapOutcomeToExitCode(result.Code);
        }

        var vm = new InstallerViewModel(
            strings,
            mode,
            payload.Version,
            installedVersion,
            payload.UncompressedBytes,
            targetDir,
            startMenu,
            desktop,
            autoStart);

        using var window = new NativeWindow(vm, engine, windows, selfPath, payload, args.NoLaunch);
        return window.Run();
    }

    private static int RunUninstallFlow(
        InstallArguments args,
        string selfPath,
        InstallerStrings strings,
        InstallEngine engine,
        IWindowsIntegration windows)
    {
        var existing = InstallEnvironment.DetectExistingInstallation();
        var installDir = !string.IsNullOrWhiteSpace(args.SourceDirectory)
            ? args.SourceDirectory
            : !string.IsNullOrWhiteSpace(args.InstallDirectory)
                ? args.InstallDirectory
                : existing?.InstallDirectory ?? Path.GetDirectoryName(selfPath) ?? string.Empty;

        var installedVersion = InstallEnvironment.TryReadInstalledVersion(installDir) ??
                               existing?.InstalledVersion ??
                               "";

        if (args.Silent)
        {
            var req = new UninstallRequest(installDir, args.PurgeUserData, AllowForceCloseOnLockBusy: false);
            var result = engine.UninstallAsync(req, progress: null, CancellationToken.None).GetAwaiter().GetResult();
            return MapOutcomeToExitCode(result.Code);
        }

        var vm = new InstallerViewModel(
            strings,
            InstallOperationMode.Uninstall,
            string.IsNullOrEmpty(installedVersion) ? "Windows x64" : installedVersion,
            installedVersion,
            requiredBytes: 0,
            initialDirectory: installDir,
            purgeUserData: args.PurgeUserData);

        using var window = new NativeWindow(vm, engine, windows, selfPath, payload: null, args.NoLaunch);
        return window.Run();
    }

    private static bool TryHandoffUninstallToTempCopy(string selfPath, InstallArguments args, out int exitCode)
    {
        exitCode = 0;
        if (!string.IsNullOrWhiteSpace(args.SourceDirectory) || IsRunningFromTempUninstaller(selfPath))
        {
            return false;
        }

        var sourceDir = Path.GetDirectoryName(selfPath);
        if (string.IsNullOrWhiteSpace(sourceDir))
        {
            return false;
        }

        // Only self-copy if the executable is inside the directory being uninstalled.
        var targetDir = !string.IsNullOrWhiteSpace(args.InstallDirectory)
            ? args.InstallDirectory
            : InstallEnvironment.DetectExistingInstallation()?.InstallDirectory ?? sourceDir;
        var fullSelf = Path.GetFullPath(selfPath);
        var fullTarget = Path.GetFullPath(targetDir).TrimEnd('\\') + '\\';
        if (!fullSelf.StartsWith(fullTarget, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var tempCopy = Path.Combine(
            Path.GetTempPath(),
            $"TaskbarLyrics-Uninstall-{Guid.NewGuid():N}.exe");
        PayloadArchive.ExtractCleanStub(selfPath, tempCopy);

        var childArgs = new List<string>
        {
            "--uninstall",
            "--source-dir",
            $"\"{targetDir.TrimEnd('\\')}\"",
            "--wait-pid",
            Environment.ProcessId.ToString(CultureInfo.InvariantCulture)
        };

        if (args.Silent)
        {
            childArgs.Add("--silent");
        }

        if (args.PurgeUserData)
        {
            childArgs.Add("--purge-data");
        }

        if (!string.IsNullOrWhiteSpace(args.LanguageOverride))
        {
            childArgs.Add("--lang");
            childArgs.Add(args.LanguageOverride);
        }

        if (!string.IsNullOrWhiteSpace(args.LogPath))
        {
            childArgs.Add("--log");
            childArgs.Add($"\"{args.LogPath}\"");
        }

        var process = Process.Start(new ProcessStartInfo
        {
            FileName = tempCopy,
            Arguments = string.Join(' ', childArgs),
            UseShellExecute = false
        });

        if (args.Silent && process is not null)
        {
            process.WaitForExit();
            exitCode = process.ExitCode;
        }

        return true;
    }

    private static bool IsRunningFromTempUninstaller(string selfPath)
    {
        var fullSelf = Path.GetFullPath(selfPath);
        var tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + '\\';
        var fileName = Path.GetFileName(fullSelf);
        return fullSelf.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) &&
               fileName.StartsWith("TaskbarLyrics-Uninstall-", StringComparison.OrdinalIgnoreCase);
    }

    private static void WaitForParentExit(int? waitPid)
    {
        if (!waitPid.HasValue || waitPid.Value <= 0)
        {
            return;
        }

        try
        {
            using var parent = Process.GetProcessById(waitPid.Value);
            parent.WaitForExit(3000);
        }
        catch
        {
            // Already exited.
        }
    }

    private static unsafe void FocusExistingInstallerWindow()
    {
        fixed (char* pClass = "TaskbarLyricsInstallerWindowV1")
        {
            var hwnd = NativeInterop.FindWindowW(pClass, null);
            if (hwnd != 0)
            {
                _ = NativeInterop.ShowWindow(hwnd, NativeInterop.SW_RESTORE);
                _ = NativeInterop.SetForegroundWindow(hwnd);
            }
        }
    }

    private static int MapOutcomeToExitCode(InstallOutcomeCode code) => code switch
    {
        InstallOutcomeCode.Success => 0,
        InstallOutcomeCode.LockBusy => 2,
        InstallOutcomeCode.NewerVersionInstalled => 3,
        InstallOutcomeCode.InvalidDirectory or InstallOutcomeCode.InsufficientSpace or InstallOutcomeCode.DirectoryNotWritable or InstallOutcomeCode.DirectoryOccupied => 4,
        InstallOutcomeCode.PayloadCorrupted => 5,
        InstallOutcomeCode.Cancelled => 6,
        _ => 1
    };

    private static void WriteCliLine(string message)
    {
        EnsureConsoleAttached();
        Console.Out.WriteLine(message);
    }

    private static void WriteCliError(string message)
    {
        EnsureConsoleAttached();
        Console.Error.WriteLine(message);
    }

    private static void EnsureConsoleAttached()
    {
        if (!Console.IsOutputRedirected && !Console.IsErrorRedirected)
        {
            _ = NativeInterop.AttachConsole(NativeInterop.ATTACH_PARENT_PROCESS);
        }
    }
}
