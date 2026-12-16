using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TaskbarLyrics.Installer.Core;

internal sealed record ExistingInstallation(
    string InstallDirectory,
    string? InstalledVersion,
    bool IsLegacyInno);

internal enum DirectoryValidationCode
{
    Valid,
    InvalidPath,
    InsufficientSpace,
    NotWritable
}

internal sealed record DirectoryValidationResult(
    DirectoryValidationCode Code,
    long? AvailableBytes);

internal static class InstallEnvironment
{
    public const string InstallFolderName = "TaskbarLyrics";
    public const string NewUninstallSubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\TaskbarLyrics";
    public const string LegacyInnoUninstallSubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{356B8D81-F24F-470D-8D8D-51EE0736CF7A}_is1";
    public const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RunValueName = "TaskbarLyrics";
    public const string WebView2ClientKey = @"Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
    public const string WebView2Wow64ClientKey = @"Software\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
    public const string WebView2DownloadUrl = "https://developer.microsoft.com/microsoft-edge/webview2/#download-section";
    public const string PublisherName = "TaskbarLyrics";
    public const string PublisherUrl = "https://github.com/ANYNC/TaskbarLyrics";

    public static string GetDefaultInstallDirectory(Func<string, bool>? directoryExists = null)
    {
        var exists = directoryExists ?? Directory.Exists;
        if (exists(@"D:\"))
        {
            return @"D:\Program Files\" + InstallFolderName;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Programs", InstallFolderName);
    }

    public static string NormalizeSelectedFolder(string selectedPath)
    {
        var trimmed = selectedPath.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrEmpty(trimmed))
        {
            return selectedPath;
        }

        // Preserve drive roots like "D:" -> "D:\TaskbarLyrics"
        if (trimmed.Length == 2 && trimmed[1] == ':')
        {
            return trimmed + Path.DirectorySeparatorChar + InstallFolderName;
        }

        var leaf = Path.GetFileName(trimmed);
        if (string.Equals(leaf, InstallFolderName, StringComparison.OrdinalIgnoreCase))
        {
            var parent = Path.GetDirectoryName(trimmed);
            if (!string.IsNullOrEmpty(parent) &&
                string.Equals(Path.GetFileName(parent), InstallFolderName, StringComparison.OrdinalIgnoreCase))
            {
                return parent;
            }

            return trimmed;
        }

        return Path.Combine(trimmed, InstallFolderName);
    }

    public static ExistingInstallation? DetectExistingInstallation()
    {
        var fromNew = TryReadInstallFromRegistry(NewUninstallSubKey, isLegacyInno: false);
        if (fromNew is not null)
        {
            return fromNew;
        }

        return TryReadInstallFromRegistry(LegacyInnoUninstallSubKey, isLegacyInno: true);
    }

    private static ExistingInstallation? TryReadInstallFromRegistry(string subKeyPath, bool isLegacyInno)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKeyPath);
            if (key is null)
            {
                return null;
            }

            var location = (key.GetValue("InstallLocation") as string)?.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(location))
            {
                return null;
            }

            location = location.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var exePath = Path.Combine(location, PayloadArchive.EntryPoint);
            if (!File.Exists(exePath))
            {
                return null;
            }

            var version = TryReadInstalledVersion(location) ??
                          NormalizeVersionCandidate(key.GetValue("DisplayVersion") as string);
            return new ExistingInstallation(location, version, isLegacyInno);
        }
        catch
        {
            return null;
        }
    }

    public static string? TryReadInstalledVersion(string installDirectory)
    {
        try
        {
            var exePath = Path.Combine(installDirectory, PayloadArchive.EntryPoint);
            if (File.Exists(exePath))
            {
                var info = FileVersionInfo.GetVersionInfo(exePath);
                var fromProduct = NormalizeVersionCandidate(info.ProductVersion);
                if (fromProduct is not null)
                {
                    return fromProduct;
                }

                var fromFile = NormalizeVersionCandidate(info.FileVersion);
                if (fromFile is not null)
                {
                    return fromFile;
                }
            }
        }
        catch
        {
            // Fall through to manifest check.
        }

        var manifest = InstallManifest.TryRead(installDirectory);
        return NormalizeVersionCandidate(manifest?.Version);
    }

    public static string? NormalizeVersionCandidate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var candidate = raw.Trim().Split('+')[0].Split('-')[0];
        if (PayloadArchive.IsValidVersion(candidate))
        {
            return candidate;
        }

        var parts = candidate.Split('.');
        if (parts.Length == 4 &&
            int.TryParse(parts[0], out var major) &&
            int.TryParse(parts[1], out var minor) &&
            int.TryParse(parts[2], out var patch))
        {
            var threePart = $"{major}.{minor}.{patch}";
            if (PayloadArchive.IsValidVersion(threePart))
            {
                return threePart;
            }
        }

        return null;
    }

    public static DirectoryValidationResult ValidateInstallDirectory(
        string? rawPath,
        long requiredBytes,
        Func<string, long?>? getAvailableDiskBytes = null,
        Func<string, bool>? canWriteDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return new DirectoryValidationResult(DirectoryValidationCode.InvalidPath, null);
        }

        var trimmed = rawPath.Trim();
        if (trimmed.Length < 4 || trimmed.Length > 220)
        {
            return new DirectoryValidationResult(DirectoryValidationCode.InvalidPath, null);
        }

        // Require drive-rooted path like C:\Folder (disallow relative paths, UNC roots, or bare drive roots)
        if (!char.IsAsciiLetter(trimmed[0]) || trimmed[1] != ':' ||
            (trimmed[2] != '\\' && trimmed[2] != '/'))
        {
            return new DirectoryValidationResult(DirectoryValidationCode.InvalidPath, null);
        }

        var remainder = trimmed[3..].TrimEnd('\\', '/');
        if (string.IsNullOrWhiteSpace(remainder))
        {
            return new DirectoryValidationResult(DirectoryValidationCode.InvalidPath, null);
        }

        if (remainder.Contains(':'))
        {
            return new DirectoryValidationResult(DirectoryValidationCode.InvalidPath, null);
        }

        var segments = remainder.Split(['\\', '/']);
        foreach (var segment in segments)
        {
            if (string.IsNullOrWhiteSpace(segment) || segment is "." or ".." ||
                segment.EndsWith('.') || segment.EndsWith(' ') ||
                segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                Regex.IsMatch(segment, @"\A(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                return new DirectoryValidationResult(DirectoryValidationCode.InvalidPath, null);
            }
        }

        if (IsDangerousSystemDirectory(trimmed))
        {
            return new DirectoryValidationResult(DirectoryValidationCode.InvalidPath, null);
        }

        var available = (getAvailableDiskBytes ?? GetAvailableDiskBytes)(trimmed);
        if (available.HasValue && requiredBytes > 0 && available.Value < requiredBytes)
        {
            return new DirectoryValidationResult(DirectoryValidationCode.InsufficientSpace, available);
        }

        if (canWriteDirectory is not null && !canWriteDirectory(trimmed))
        {
            return new DirectoryValidationResult(DirectoryValidationCode.NotWritable, available);
        }

        return new DirectoryValidationResult(DirectoryValidationCode.Valid, available);
    }

    public static bool IsDangerousSystemDirectory(string path)
    {
        string full;
        try
        {
            full = Path.GetFullPath(path).TrimEnd('\\', '/');
        }
        catch
        {
            return true;
        }

        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\', '/');
        if (!string.IsNullOrEmpty(windowsDir) &&
            (string.Equals(full, windowsDir, StringComparison.OrdinalIgnoreCase) ||
             full.StartsWith(windowsDir + '\\', StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        ReadOnlySpan<Environment.SpecialFolder> forbiddenExact =
        [
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.CommonDesktopDirectory,
            Environment.SpecialFolder.Programs,
            Environment.SpecialFolder.CommonPrograms,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86
        ];

        foreach (var folder in forbiddenExact)
        {
            var folderPath = Environment.GetFolderPath(folder).TrimEnd('\\', '/');
            if (!string.IsNullOrEmpty(folderPath) &&
                string.Equals(full, folderPath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool CanWriteDirectory(string path)
    {
        try
        {
            var probe = Path.GetFullPath(path);
            while (!string.IsNullOrEmpty(probe) && !Directory.Exists(probe))
            {
                var parent = Path.GetDirectoryName(probe);
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, probe, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                probe = parent;
            }

            if (string.IsNullOrEmpty(probe) || !Directory.Exists(probe))
            {
                return false;
            }

            var probeFile = Path.Combine(probe, ".tbl-write-probe-" + Guid.NewGuid().ToString("N"));
            using var stream = new FileStream(
                probeFile,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                1,
                FileOptions.DeleteOnClose);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void DeleteDirectorySafely(
        string targetDirectory,
        string? forbiddenAncestorOf = null,
        string? allowedParentDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(targetDirectory))
        {
            return;
        }

        var fullTarget = Path.GetFullPath(targetDirectory).TrimEnd('\\', '/');
        var root = Path.GetPathRoot(fullTarget)?.TrimEnd('\\', '/');
        if (string.IsNullOrEmpty(root) || string.Equals(fullTarget, root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to delete drive root.");
        }

        if (!string.IsNullOrWhiteSpace(forbiddenAncestorOf))
        {
            var fullProtected = Path.GetFullPath(forbiddenAncestorOf).TrimEnd('\\', '/');
            if (string.Equals(fullProtected, fullTarget, StringComparison.OrdinalIgnoreCase) ||
                fullProtected.StartsWith(fullTarget + '\\', StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Refusing to delete installation directory or its ancestor.");
            }
        }

        if (!string.IsNullOrWhiteSpace(allowedParentDirectory))
        {
            var fullParent = Path.GetFullPath(allowedParentDirectory).TrimEnd('\\', '/') + '\\';
            if (!fullTarget.StartsWith(fullParent, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Target directory is outside expected scope.");
            }
        }

        // Verify no ancestor is a reparse point / symlink
        var current = new DirectoryInfo(fullTarget).Parent;
        while (current is not null)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException("Refusing to delete through a reparse point.");
            }

            current = current.Parent;
        }

        if (!Directory.Exists(fullTarget))
        {
            return;
        }

        DeleteTreeInternal(fullTarget);
    }

    private static void DeleteTreeInternal(string directoryPath)
    {
        var attrs = File.GetAttributes(directoryPath);
        if ((attrs & FileAttributes.ReparsePoint) != 0)
        {
            // Never recurse into symlinks/junctions; remove only the link directory itself.
            Directory.Delete(directoryPath, recursive: false);
            return;
        }

        foreach (var file in Directory.EnumerateFiles(directoryPath))
        {
            var fileAttrs = File.GetAttributes(file);
            if ((fileAttrs & FileAttributes.ReadOnly) != 0 && (fileAttrs & FileAttributes.ReparsePoint) == 0)
            {
                File.SetAttributes(file, fileAttrs & ~FileAttributes.ReadOnly);
            }

            File.Delete(file);
        }

        foreach (var subDir in Directory.EnumerateDirectories(directoryPath))
        {
            DeleteTreeInternal(subDir);
        }

        if ((attrs & FileAttributes.ReadOnly) != 0)
        {
            File.SetAttributes(directoryPath, attrs & ~FileAttributes.ReadOnly);
        }

        Directory.Delete(directoryPath, recursive: false);
    }

    public static long? GetAvailableDiskBytes(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrWhiteSpace(root))
            {
                return null;
            }

            var drive = new DriveInfo(root);
            return drive.IsReady ? drive.AvailableFreeSpace : null;
        }
        catch
        {
            return null;
        }
    }

    public static bool IsWebView2Installed()
    {
        return HasValidWebView2Version(Registry.LocalMachine, WebView2Wow64ClientKey) ||
               HasValidWebView2Version(Registry.LocalMachine, WebView2ClientKey) ||
               HasValidWebView2Version(Registry.CurrentUser, WebView2ClientKey);
    }

    private static bool HasValidWebView2Version(RegistryKey hive, string subKeyPath)
    {
        try
        {
            using var key = hive.OpenSubKey(subKeyPath);
            var pv = (key?.GetValue("pv") as string)?.Trim();
            return !string.IsNullOrEmpty(pv) && !string.Equals(pv, "0.0.0.0", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public static string ShortenPath(string path, int maxLength)
    {
        if (string.IsNullOrEmpty(path) || path.Length <= maxLength || maxLength < 10)
        {
            return path;
        }

        var lastSlash = path.LastIndexOf('\\');
        var leaf = lastSlash >= 0 ? path[lastSlash..] : path;
        var suffix = leaf.Length <= maxLength - 4 ? leaf : path[^Math.Min(14, maxLength - 4)..];
        var prefixBudget = Math.Max(3, maxLength - suffix.Length - 1);
        var prefix = path[..Math.Min(prefixBudget, path.Length)];
        var cut = prefix.LastIndexOf('\\');
        return (cut < 0 ? prefix : prefix[..(cut + 1)]) + "…" + suffix;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0)
        {
            bytes = 0;
        }

        const double kb = 1024.0;
        const double mb = kb * 1024.0;
        const double gb = mb * 1024.0;

        if (bytes >= gb)
        {
            return $"{bytes / gb:0.#} GB";
        }

        if (bytes >= mb)
        {
            return $"{Math.Max(1, Math.Round(bytes / mb)):0} MB";
        }

        return $"{Math.Max(1, Math.Round(bytes / kb)):0} KB";
    }

    public static string GetUserDataRoamingDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), InstallFolderName);

    public static string GetUserDataLocalDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), InstallFolderName);
}
