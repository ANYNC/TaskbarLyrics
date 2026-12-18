using System.Diagnostics;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;
using TaskbarLyrics.Installer.Core;

namespace TaskbarLyrics.Updates;

public sealed class UpdateFilePlan
{
    internal sealed record Change(string RelativePath, string? Original, string? Replacement);
    private static readonly Lazy<ILookup<string, string>> LegacyFingerprints = new(ReadLegacyFingerprints);

    internal UpdateFilePlan(string root, string transaction, string staging, string previousVersion, string targetVersion,
        List<Change> changes, long backupBytes, long installBytes)
    {
        Root = root;
        Transaction = transaction;
        Staging = staging;
        PreviousVersion = previousVersion;
        TargetVersion = targetVersion;
        Changes = changes;
        BackupBytes = backupBytes;
        InstallBytes = installBytes;
    }

    internal string Root { get; }
    internal string Transaction { get; }
    internal string Staging { get; }
    internal string PreviousVersion { get; }
    internal string TargetVersion { get; }
    internal IReadOnlyList<Change> Changes { get; }
    public long BackupBytes { get; }
    public long InstallBytes { get; }

    internal static UpdateFilePlan Prepare(string root, string transaction, string staging, IReadOnlyList<string> files,
        string previousVersion, string targetVersion)
    {
        var incoming = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        if (files.Count > UpdatePackage.MaximumFiles || incoming.Count != files.Count)
            throw new InvalidDataException("Invalid update file list.");
        var setupPath = UpdatePackage.Contained(root, InstallManifest.FileName);
        var installed = InstallManifest.TryReadPath(setupPath);
        if (installed is null && File.Exists(setupPath)) throw new InvalidDataException("Invalid installer file manifest.");
        var manifestName = installed is null ? InstallManifest.PortableFileName : InstallManifest.FileName;
        var manifestPath = UpdatePackage.Contained(root, manifestName);
        var portable = InstallManifest.TryReadPath(UpdatePackage.Contained(root, InstallManifest.PortableFileName));
        // Older updaters can install a published portable manifest while leaving the setup manifest stale.
        var previous = portable?.Version == previousVersion && installed?.Version != previousVersion ? portable : installed ?? portable;
        if (previous is null && File.Exists(manifestPath)) throw new InvalidDataException("Invalid program file manifest.");
        var owned = new HashSet<string>(previous?.Files ?? [], StringComparer.OrdinalIgnoreCase);
        var fingerprints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var changes = new List<Change>();
        long backupBytes = 0, installBytes = 0;

        foreach (var relative in files)
        {
            if (IsReserved(relative)) throw new InvalidDataException($"Reserved update file: {relative}");
            var source = UpdatePackage.Contained(staging, relative);
            var destination = UpdatePackage.Contained(root, relative);
            var replacement = InstallManifest.Fingerprint(source);
            var original = ReadExistingFingerprint(destination);
            fingerprints.Add(relative, replacement);
            if (original == replacement) continue;

            if (original is not null && !CanReplace(relative, original, previous, owned))
                throw new IOException($"Existing file differs from the previous release: {relative}");
            AddChange(relative, original, replacement);
        }

        foreach (var relative in owned.Concat(LegacyFingerprints.Value.Select(x => x.Key)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (incoming.Contains(relative) || IsReserved(relative)) continue;
            string destination;
            try { destination = UpdatePackage.Contained(root, relative); }
            catch (InvalidDataException) { continue; }
            if (!File.Exists(destination)) continue;
            var original = InstallManifest.Fingerprint(destination);
            var previouslyRecorded = previous?.FileFingerprints?.GetValueOrDefault(relative);
            if (previouslyRecorded is not null ? original == previouslyRecorded : LegacyFingerprints.Value[relative].Contains(original))
                AddChange(relative, original, null);
        }

        var updated = new InstallManifest
        {
            Version = targetVersion,
            InstalledAtUtc = DateTime.UtcNow.ToString("O"),
            Files = files.ToList(),
            FileFingerprints = fingerprints,
            StartMenuShortcut = installed?.StartMenuShortcut ?? false,
            DesktopShortcut = installed?.DesktopShortcut ?? false
        };
        var stageManifest = UpdatePackage.Contained(staging, manifestName);
        InstallManifest.WritePath(stageManifest, updated);
        AddChange(manifestName, ReadExistingFingerprint(manifestPath), InstallManifest.Fingerprint(stageManifest));

        return new UpdateFilePlan(root, transaction, staging, previousVersion, targetVersion, changes, backupBytes, installBytes);

        void AddChange(string relative, string? original, string? replacement)
        {
            changes.Add(new Change(relative, original, replacement));
            if (original is not null) backupBytes = checked(backupBytes + ReadSize(original));
            if (replacement is not null) installBytes = checked(installBytes + ReadSize(replacement));
        }
    }

    internal static string? ReadExistingFingerprint(string path)
    {
        if (Directory.Exists(path)) throw new IOException($"A directory occupies the update destination: {Path.GetFileName(path)}");
        return File.Exists(path) ? InstallManifest.Fingerprint(path) : null;
    }

    internal static bool IsManifest(string relative) =>
        relative.Equals(InstallManifest.FileName, StringComparison.OrdinalIgnoreCase) ||
        IsPortableManifest(relative);

    internal static bool IsPortableManifest(string relative) =>
        relative.Equals(InstallManifest.PortableFileName, StringComparison.OrdinalIgnoreCase);

    internal static bool IsReserved(string relative) =>
        UpdatePackage.IsProtected(relative) || IsManifest(relative) ||
        relative.StartsWith(".tbl-transaction/", StringComparison.OrdinalIgnoreCase) ||
        relative.Equals("Uninstall.exe", StringComparison.OrdinalIgnoreCase) ||
        relative.Equals("unins000.exe", StringComparison.OrdinalIgnoreCase) ||
        relative.Equals("unins000.dat", StringComparison.OrdinalIgnoreCase);

    private static bool CanReplace(string path, string original, InstallManifest? previous, HashSet<string> owned)
    {
        var recorded = previous?.FileFingerprints?.GetValueOrDefault(path);
        if (recorded is not null) return recorded == original;
        if (LegacyFingerprints.Value[path].Contains(original)) return true;
        if (previous is { FileFingerprints: null } && owned.Contains(path)) return true;
        // For a first update of an unknown portable build we still know the two
        // required application entry points. An unrelated colliding path can be moved aside by the user.
        return previous is null && (path.Equals(UpdatePackage.EntryPoint, StringComparison.OrdinalIgnoreCase) ||
                                    path.Equals(UpdatePackage.SettingsPage, StringComparison.OrdinalIgnoreCase));
    }

    private static long ReadSize(string fingerprint) =>
        long.Parse(fingerprint.AsSpan(0, fingerprint.IndexOf(':')), System.Globalization.CultureInfo.InvariantCulture);

    private static ILookup<string, string> ReadLegacyFingerprints()
    {
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("TaskbarLyrics.Updater.LegacyFileFingerprints")
            ?? throw new InvalidOperationException("Legacy file fingerprints are missing.");
        using var reader = new StreamReader(resource);
        var files = new List<(string Path, string Fingerprint)>();
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#')) continue;
            var fields = line.Split('\t', 2);
            if (fields.Length == 2) files.Add((fields[0], fields[1]));
        }

        return files.ToLookup(f => f.Path, f => f.Fingerprint, StringComparer.OrdinalIgnoreCase);
    }

    internal static void SyncInstallerRegistration(string root)
    {
        if (!OperatingSystem.IsWindows()) return;
        try { SyncWindowsInstallerRegistration(root); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException or OverflowException)
        {
            Trace.TraceWarning($"Could not update installer registration: {ex.Message}");
        }
    }

    [SupportedOSPlatform("windows")]
    private static void SyncWindowsInstallerRegistration(string root)
    {
        var manifest = InstallManifest.TryRead(root);
        if (manifest is null) return;
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\TaskbarLyrics", writable: true);
        if (key?.GetValue("InstallLocation") is not string registered || !Path.IsPathFullyQualified(registered) ||
            !Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)).Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(registered)), StringComparison.OrdinalIgnoreCase)) return;

        var estimatedBytes = manifest.Files.Select(relative => new FileInfo(UpdatePackage.Contained(root, relative)))
            .Where(file => file.Exists).Sum(file => file.Length);
        key.SetValue("DisplayVersion", manifest.Version, RegistryValueKind.String);
        key.SetValue("EstimatedSize", (int)Math.Clamp(estimatedBytes / 1024, 1, int.MaxValue), RegistryValueKind.DWord);
    }
}
