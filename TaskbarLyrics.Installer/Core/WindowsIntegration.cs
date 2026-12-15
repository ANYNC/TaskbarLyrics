using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TaskbarLyrics.Installer.Core;

internal interface IWindowsIntegration
{
    void CreateStartMenuShortcut(string targetExePath, string workingDirectory);
    void RemoveStartMenuShortcut(string expectedTargetExePath);
    void CreateDesktopShortcut(string targetExePath, string workingDirectory);
    void RemoveDesktopShortcut(string expectedTargetExePath);
    bool DesktopShortcutExistsAndTargets(string expectedTargetExePath);
    void SyncAutoStart(string targetExePath, bool isUpgrade, bool requestedEnable);
    void RemoveAutoStartIfOwned(string targetExePath);
    void WriteUninstallRegistration(string installDirectory, string version, long estimatedBytes);
    void RemoveUninstallRegistration();
    bool IsWebView2Installed();
    void LaunchApplication(string targetExePath);
    void OpenUrl(string url);
    void ScheduleTempSelfDelete(string tempExePath);
}

internal sealed partial class WindowsIntegration : IWindowsIntegration
{
    private const uint CLSCTX_INPROC_SERVER = 1;
    private const uint MOVEFILE_DELAY_UNTIL_REBOOT = 0x00000004;

    private static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");
    private static readonly Guid IidShellLinkW = new("000214F9-0000-0000-C000-000000000046");
    private static readonly Guid IidPersistFile = new("0000010b-0000-0000-C000-000000000046");

    public static string GetStartMenuShortcutPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            InstallEnvironment.InstallFolderName + ".lnk");

    public static string GetDesktopShortcutPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            InstallEnvironment.InstallFolderName + ".lnk");

    public void CreateStartMenuShortcut(string targetExePath, string workingDirectory) =>
        CreateShortcut(GetStartMenuShortcutPath(), targetExePath, workingDirectory);

    public void RemoveStartMenuShortcut(string expectedTargetExePath)
    {
        var path = GetStartMenuShortcutPath();
        if (File.Exists(path) && ShortcutTargets(path, expectedTargetExePath))
        {
            TryDeleteFile(path);
        }
    }

    public void CreateDesktopShortcut(string targetExePath, string workingDirectory) =>
        CreateShortcut(GetDesktopShortcutPath(), targetExePath, workingDirectory);

    public void RemoveDesktopShortcut(string expectedTargetExePath)
    {
        var path = GetDesktopShortcutPath();
        if (File.Exists(path) && ShortcutTargets(path, expectedTargetExePath))
        {
            TryDeleteFile(path);
        }
    }

    public bool DesktopShortcutExistsAndTargets(string expectedTargetExePath)
    {
        var path = GetDesktopShortcutPath();
        return File.Exists(path) && ShortcutTargets(path, expectedTargetExePath);
    }

    public void SyncAutoStart(string targetExePath, bool isUpgrade, bool requestedEnable)
    {
        var desiredCommand = FormatStartupCommand(targetExePath);
        try
        {
            using var runKey = Registry.CurrentUser.CreateSubKey(InstallEnvironment.RunSubKey);
            if (runKey is null)
            {
                return;
            }

            var existing = runKey.GetValue(InstallEnvironment.RunValueName) as string;
            if (!isUpgrade && requestedEnable)
            {
                runKey.SetValue(InstallEnvironment.RunValueName, desiredCommand, RegistryValueKind.String);
                return;
            }

            // Preserve existing TaskbarLyrics Run registration and migrate path when moving install location.
            if (IsTaskbarLyricsStartupCommand(existing) &&
                !string.Equals(existing, desiredCommand, StringComparison.OrdinalIgnoreCase))
            {
                runKey.SetValue(InstallEnvironment.RunValueName, desiredCommand, RegistryValueKind.String);
            }
        }
        catch
        {
            // Non-fatal registry update.
        }
    }

    public void RemoveAutoStartIfOwned(string targetExePath)
    {
        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(InstallEnvironment.RunSubKey, writable: true);
            var existing = runKey?.GetValue(InstallEnvironment.RunValueName) as string;
            if (runKey is not null &&
                string.Equals(existing, FormatStartupCommand(targetExePath), StringComparison.OrdinalIgnoreCase))
            {
                runKey.DeleteValue(InstallEnvironment.RunValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    public void WriteUninstallRegistration(string installDirectory, string version, long estimatedBytes)
    {
        var exePath = Path.Combine(installDirectory, PayloadArchive.EntryPoint);
        var uninstallerPath = Path.Combine(installDirectory, "Uninstall.exe");
        var estimatedKb = (int)Math.Clamp(estimatedBytes / 1024, 1, int.MaxValue);

        using (var key = Registry.CurrentUser.CreateSubKey(InstallEnvironment.NewUninstallSubKey))
        {
            if (key is not null)
            {
                key.SetValue("DisplayName", InstallEnvironment.InstallFolderName, RegistryValueKind.String);
                key.SetValue("DisplayVersion", version, RegistryValueKind.String);
                key.SetValue("Publisher", InstallEnvironment.PublisherName, RegistryValueKind.String);
                key.SetValue("URLInfoAbout", InstallEnvironment.PublisherUrl, RegistryValueKind.String);
                key.SetValue("DisplayIcon", exePath, RegistryValueKind.String);
                key.SetValue("InstallLocation", installDirectory, RegistryValueKind.String);
                key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall", RegistryValueKind.String);
                key.SetValue("QuietUninstallString", $"\"{uninstallerPath}\" --uninstall --silent", RegistryValueKind.String);
                key.SetValue("EstimatedSize", estimatedKb, RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        // Remove legacy Inno Setup registration so Windows Apps & Features does not show duplicates.
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(InstallEnvironment.LegacyInnoUninstallSubKey, throwOnMissingSubKey: false);
        }
        catch
        {
            // Ignore if not present.
        }
    }

    public void RemoveUninstallRegistration()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(InstallEnvironment.NewUninstallSubKey, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(InstallEnvironment.LegacyInnoUninstallSubKey, throwOnMissingSubKey: false);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    public bool IsWebView2Installed() => InstallEnvironment.IsWebView2Installed();

    public void LaunchApplication(string targetExePath)
    {
        if (!File.Exists(targetExePath))
        {
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = targetExePath,
            WorkingDirectory = Path.GetDirectoryName(targetExePath) ?? string.Empty,
            UseShellExecute = true
        });
    }

    public void OpenUrl(string url)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = url,
            UseShellExecute = true
        });
    }

    public void ScheduleTempSelfDelete(string tempExePath)
    {
        try
        {
            var fullTemp = Path.GetFullPath(tempExePath);
            var tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + '\\';
            var fileName = Path.GetFileName(fullTemp);
            if (!fullTemp.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) ||
                !fileName.StartsWith("TaskbarLyrics-Uninstall-", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _ = MoveFileExW(fullTemp, null, MOVEFILE_DELAY_UNTIL_REBOOT);

            var cmdPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
            Process.Start(new ProcessStartInfo
            {
                FileName = cmdPath,
                Arguments = $"/c ping -n 2 127.0.0.1 >nul & del /f /q \"{fullTemp}\"",
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }

    internal static bool IsTaskbarLyricsStartupCommand(string? command)
    {
        if (string.IsNullOrEmpty(command) || command.Length < 3 || command[0] != '"' || command[^1] != '"')
        {
            return false;
        }

        var exePath = command[1..^1];
        if (exePath.Contains('"'))
        {
            return false;
        }

        var isAbsolute = (exePath.Length >= 3 && char.IsAsciiLetter(exePath[0]) && exePath[1] == ':' && exePath[2] == '\\') ||
                         exePath.StartsWith(@"\\", StringComparison.Ordinal);
        if (!isAbsolute)
        {
            return false;
        }

        var fileName = Path.GetFileName(exePath);
        return string.Equals(fileName, "TaskbarLyrics.exe", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "TaskbarLyrics.App.exe", StringComparison.OrdinalIgnoreCase);
    }

    internal static string FormatStartupCommand(string exePath) => $"\"{exePath}\"";

    private static unsafe void CreateShortcut(string shortcutPath, string targetExePath, string workingDirectory)
    {
        var directory = Path.GetDirectoryName(shortcutPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var clsid = ClsidShellLink;
        var iidLink = IidShellLinkW;
        var hr = CoCreateInstance(&clsid, null, CLSCTX_INPROC_SERVER, &iidLink, out var linkPtr);
        if (hr < 0 || linkPtr is null)
        {
            return;
        }

        void* persistPtr = null;
        try
        {
            var vtbl = *(nint**)linkPtr;

            // IShellLinkW::SetPath (slot 20)
            fixed (char* pTarget = targetExePath)
            {
                var setPath = (delegate* unmanaged[Stdcall]<void*, char*, int>)vtbl[20];
                _ = setPath(linkPtr, pTarget);
            }

            // IShellLinkW::SetWorkingDirectory (slot 9)
            fixed (char* pWorkDir = workingDirectory)
            {
                var setWorkDir = (delegate* unmanaged[Stdcall]<void*, char*, int>)vtbl[9];
                _ = setWorkDir(linkPtr, pWorkDir);
            }

            // IShellLinkW::SetIconLocation (slot 17)
            fixed (char* pIcon = targetExePath)
            {
                var setIcon = (delegate* unmanaged[Stdcall]<void*, char*, int, int>)vtbl[17];
                _ = setIcon(linkPtr, pIcon, 0);
            }

            // IUnknown::QueryInterface (slot 0) -> IPersistFile
            var iidPersist = IidPersistFile;
            var qi = (delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)vtbl[0];
            if (qi(linkPtr, &iidPersist, &persistPtr) >= 0 && persistPtr is not null)
            {
                var persistVtbl = *(nint**)persistPtr;
                var tempShortcut = shortcutPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    // IPersistFile::Save (slot 6)
                    fixed (char* pTemp = tempShortcut)
                    {
                        var save = (delegate* unmanaged[Stdcall]<void*, char*, int, int>)persistVtbl[6];
                        if (save(persistPtr, pTemp, 1) >= 0 && File.Exists(tempShortcut))
                        {
                            File.Move(tempShortcut, shortcutPath, overwrite: true);
                        }
                    }
                }
                catch
                {
                    TryDeleteFile(tempShortcut);
                }
            }
        }
        finally
        {
            if (persistPtr is not null)
            {
                var persistVtbl = *(nint**)persistPtr;
                ((delegate* unmanaged[Stdcall]<void*, uint>)persistVtbl[2])(persistPtr);
            }

            var linkVtbl = *(nint**)linkPtr;
            ((delegate* unmanaged[Stdcall]<void*, uint>)linkVtbl[2])(linkPtr);
        }
    }

    internal static unsafe bool ShortcutTargets(string shortcutPath, string expectedTargetExePath)
    {
        if (!File.Exists(shortcutPath) || string.IsNullOrWhiteSpace(expectedTargetExePath))
        {
            return false;
        }

        var clsid = ClsidShellLink;
        var iidLink = IidShellLinkW;
        if (CoCreateInstance(&clsid, null, CLSCTX_INPROC_SERVER, &iidLink, out var linkPtr) < 0 || linkPtr is null)
        {
            return false;
        }

        void* persistPtr = null;
        try
        {
            var vtbl = *(nint**)linkPtr;
            var iidPersist = IidPersistFile;
            var qi = (delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)vtbl[0];
            if (qi(linkPtr, &iidPersist, &persistPtr) < 0 || persistPtr is null)
            {
                return false;
            }

            var persistVtbl = *(nint**)persistPtr;
            const uint STGM_READ = 0;
            // IPersistFile::Load (slot 5)
            fixed (char* pShortcut = shortcutPath)
            {
                if (((delegate* unmanaged[Stdcall]<void*, char*, uint, int>)persistVtbl[5])(persistPtr, pShortcut, STGM_READ) < 0)
                {
                    return false;
                }
            }

            var targetBuffer = new char[1024];
            // IShellLinkW::GetPath (slot 3)
            fixed (char* pTarget = targetBuffer)
            {
                if (((delegate* unmanaged[Stdcall]<void*, char*, int, void*, uint, int>)vtbl[3])(linkPtr, pTarget, targetBuffer.Length, null, 0) != 0)
                {
                    return false;
                }
            }

            var zero = Array.IndexOf(targetBuffer, '\0');
            var actual = zero >= 0 ? new string(targetBuffer, 0, zero) : new string(targetBuffer);
            if (string.IsNullOrWhiteSpace(actual))
            {
                return false;
            }

            return string.Equals(
                Path.GetFullPath(actual).TrimEnd('\\'),
                Path.GetFullPath(expectedTargetExePath).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (persistPtr is not null)
            {
                var persistVtbl = *(nint**)persistPtr;
                ((delegate* unmanaged[Stdcall]<void*, uint>)persistVtbl[2])(persistPtr);
            }

            var linkVtbl = *(nint**)linkPtr;
            ((delegate* unmanaged[Stdcall]<void*, uint>)linkVtbl[2])(linkPtr);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    [LibraryImport("ole32.dll")]
    private static unsafe partial int CoCreateInstance(
        Guid* rclsid,
        void* pUnkOuter,
        uint dwClsContext,
        Guid* riid,
        out void* ppv);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveFileExW(string lpExistingFileName, string? lpNewFileName, uint dwFlags);
}
