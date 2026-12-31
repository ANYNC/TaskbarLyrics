using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.Win32;

namespace TaskbarLyrics.App;

internal sealed record BetterNcmPaths(string? Client, string Profile)
{
    internal static readonly string DataDirectory =
        Environment.GetEnvironmentVariable("BETTERNCM_PROFILE") is { Length: > 0 } path ? path : @"C:\betterncm";
    internal string Plugins => Path.Combine(Profile, "plugins");
    internal string Queue => Path.Combine(Profile, "plugins_dev", "TaskbarLyricsQueue");

    internal static BetterNcmPaths Discover()
    {
        const string uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\网易云音乐";
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var key = root.OpenSubKey(uninstall);
            if (key?.GetValue("DisplayIcon") is not string icon) continue;
            var exe = (icon.EndsWith(",0", StringComparison.Ordinal) ? icon[..^2] : icon).Trim('"');
            if (File.Exists(exe) && Path.GetFileName(exe).Equals("cloudmusic.exe", StringComparison.OrdinalIgnoreCase))
                return new(exe, DataDirectory);
        }
        return new(null, DataDirectory);
    }

    internal static bool LocalPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            return false;
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        return true;
    }
}

internal sealed record BetterNcmEnvironment(string? Client, string? Framework, string? InfLink,
    string? Queue, bool Ready, bool QueueOnline = false)
{
    internal const string Unknown = "unknown";
    internal bool Supported => Version.TryParse(Client, out var version) && version.Major == 3 &&
        version >= new Version(3, 1, 20);
    public bool Unverified => Supported && Version.Parse(Client!) >= new Version(3, 1, 42);
    public bool CanInstall => Supported && (Framework is null || Ready && (InfLink is null || Queue is null));

    internal string Summary => this switch
    {
        { Client: null } => "UI_PluginClient",
        { Supported: false } => "UI_PluginUnsupported",
        { Framework: not null, Ready: false } or { InfLink: Unknown } or { Queue: Unknown } => "UI_PluginReview",
        { CanInstall: true } => "UI_PluginPartial",
        _ => "UI_PluginInstalled"
    };

    internal bool MatchesPlan(BetterNcmEnvironment? plan) =>
        CanInstall && plan is { CanInstall: true } && this == (plan with { QueueOnline = QueueOnline });

    internal static BetterNcmEnvironment Inspect(BetterNcmPaths paths)
    {
        if (!BetterNcmPaths.LocalPath(paths.Plugins) || !BetterNcmPaths.LocalPath(paths.Queue)) throw new IOException("Invalid BetterNCM profile");
        var client = paths.Client;
        var version = client == null ? null : FileVersionInfo.GetVersionInfo(client).FileVersion;
        var framework = client == null ? null : ReadFramework(Path.GetDirectoryName(client)!);
        var ready = framework == "1.3.4" && Directory.Exists(paths.Plugins) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BETTERNCM_DISABLED_FLAG"));
        return new(version, framework, InfLinkVersion(paths), QueueVersion(paths.Queue), ready);
    }

    // A leftover profile or another vendor's DLL is not proof of an installed framework.
    internal static string? ReadFramework(string folder)
    {
        var file = Path.Combine(folder, "msimg32.dll");
        if (!File.Exists(file)) return File.Exists(Path.Combine(folder, "cloudmusicn.exe")) ? Unknown : null;
        using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 1, FileOptions.SequentialScan);
        var remaining = input.Length;
        if (remaining is <= 0 or > 8_388_608) return Unknown;

        const int blockSize = 8192;
        var profile = "BETTERNCM_PROFILE"u8;
        var version = "betterncm_version"u8;
        var supported = "1.3.4"u8;
        // Retain only the suffix that could start a marker split across two reads.
        var overlap = Math.Max(profile.Length, Math.Max(version.Length, supported.Length)) - 1;
        Span<byte> buffer = stackalloc byte[blockSize + overlap];
        var carry = 0;
        var hasProfile = false;
        var hasVersion = false;
        var hasSupportedVersion = false;
        while (remaining > 0)
        {
            var count = (int)Math.Min(remaining, blockSize);
            input.ReadExactly(buffer.Slice(carry, count));
            remaining -= count;
            var bytes = buffer[..(carry + count)];
            hasProfile = hasProfile || bytes.IndexOf(profile) >= 0;
            hasVersion = hasVersion || bytes.IndexOf(version) >= 0;
            hasSupportedVersion = hasSupportedVersion || bytes.IndexOf(supported) >= 0;
            if (hasProfile && hasVersion && hasSupportedVersion) return "1.3.4";
            if (remaining == 0) break;
            carry = overlap;
            bytes[^carry..].CopyTo(buffer);
        }
        return Unknown;
    }

    internal static string? QueueVersion(string folder)
    {
        if (!Directory.Exists(folder)) return File.Exists(folder) ? Unknown : null;
        var manifest = new FileInfo(Path.Combine(folder, "manifest.json"));
        var script = new FileInfo(Path.Combine(folder, "main.js"));
        if (!manifest.Exists || manifest.Length > 65536 || !script.Exists || script.Length == 0 ||
            script.Attributes.HasFlag(FileAttributes.ReparsePoint) || manifest.Attributes.HasFlag(FileAttributes.ReparsePoint))
            return Unknown;
        using var input = manifest.OpenRead();
        return ManifestVersion(input, "slug", "TaskbarLyricsQueue");
    }

    private static string? InfLinkVersion(BetterNcmPaths paths)
    {
        const string name = "InfLink-rs";
        var file = Path.Combine(paths.Plugins, name + ".plugin");
        if (!File.Exists(file))
            return Directory.Exists(Path.Combine(paths.Profile, "plugins_dev", name)) || Directory.Exists(file) ? Unknown : null;
        var package = new FileInfo(file);
        if (package.Length > 16 * 1024 * 1024 || package.Attributes.HasFlag(FileAttributes.ReparsePoint)) return Unknown;
        try
        {
            using var zip = ZipFile.OpenRead(file);
            if (zip.GetEntry("manifest.json") is not { Length: <= 65536 } manifest ||
                zip.GetEntry("backend.dll") == null || zip.GetEntry("index.js") == null)
                return Unknown;
            using var input = manifest.Open();
            return ManifestVersion(input, "name", name);
        }
        catch (InvalidDataException) { return Unknown; }
    }

    private static string ManifestVersion(Stream input, string field, string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(input);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(field, out var id) &&
                id.ValueKind == JsonValueKind.String && id.GetString() == name &&
                root.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.String &&
                Version.TryParse(version.GetString(), out var parsed)) return parsed.ToString();
        }
        catch (JsonException) { }
        return Unknown;
    }
}
