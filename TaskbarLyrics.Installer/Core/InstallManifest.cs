using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaskbarLyrics.Installer.Core;

internal sealed class InstallManifest
{
    public const string FileName = "install-manifest.json";
    public const string PortableFileName = ".tbl-program-files.json";
    public const int CurrentFormatVersion = 1;

    public int FormatVersion { get; set; } = CurrentFormatVersion;
    public string Version { get; set; } = string.Empty;
    public string InstalledAtUtc { get; set; } = string.Empty;
    public List<string> Files { get; set; } = [];
    public Dictionary<string, string>? FileFingerprints { get; set; }
    public bool StartMenuShortcut { get; set; }
    public bool DesktopShortcut { get; set; }

    public static string GetPath(string installDirectory) =>
        Path.Combine(installDirectory, FileName);

    public static InstallManifest? TryRead(string installDirectory) => TryReadPath(GetPath(installDirectory));

    public static InstallManifest? TryReadPath(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            if (new FileInfo(path).Length > 4 * 1024 * 1024) return null;
            var json = File.ReadAllText(path);
            var manifest = JsonSerializer.Deserialize(json, InstallManifestJsonContext.Default.InstallManifest);
            if (manifest is null || manifest.FormatVersion != CurrentFormatVersion)
            {
                return null;
            }

            manifest.Files ??= [];
            if (manifest.Files.Count > 10000 || manifest.FileFingerprints?.Count > 10000) return null;
            if (manifest.FileFingerprints is not null)
                manifest.FileFingerprints = new Dictionary<string, string>(manifest.FileFingerprints, StringComparer.OrdinalIgnoreCase);
            return manifest;
        }
        catch
        {
            return null;
        }
    }

    public static void Write(string installDirectory, InstallManifest manifest) => WritePath(GetPath(installDirectory), manifest);

    public static string Fingerprint(string path)
    {
        using var file = File.OpenRead(path);
        return FormattableString.Invariant($"{file.Length}:{Convert.ToHexString(SHA256.HashData(file))}");
    }

    public static void WritePath(string path, InstallManifest manifest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tempPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
        var json = JsonSerializer.Serialize(manifest, InstallManifestJsonContext.Default.InstallManifest);
        try
        {
            using (var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(System.Text.Encoding.UTF8.GetBytes(json));
                file.Flush(true);
            }
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Best-effort cleanup.
            }

            throw;
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(InstallManifest))]
internal sealed partial class InstallManifestJsonContext : JsonSerializerContext;
