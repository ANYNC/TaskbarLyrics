using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaskbarLyrics.Installer.Core;

internal sealed class InstallManifest
{
    public const string FileName = "install-manifest.json";
    public const int CurrentFormatVersion = 1;

    public int FormatVersion { get; set; } = CurrentFormatVersion;
    public string Version { get; set; } = string.Empty;
    public string InstalledAtUtc { get; set; } = string.Empty;
    public List<string> Files { get; set; } = [];
    public bool StartMenuShortcut { get; set; }
    public bool DesktopShortcut { get; set; }

    public static string GetPath(string installDirectory) =>
        Path.Combine(installDirectory, FileName);

    public static InstallManifest? TryRead(string installDirectory)
    {
        var path = GetPath(installDirectory);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(path);
            var manifest = JsonSerializer.Deserialize(json, InstallManifestJsonContext.Default.InstallManifest);
            if (manifest is null || manifest.FormatVersion != CurrentFormatVersion)
            {
                return null;
            }

            manifest.Files ??= [];
            return manifest;
        }
        catch
        {
            return null;
        }
    }

    public static void Write(string installDirectory, InstallManifest manifest)
    {
        Directory.CreateDirectory(installDirectory);
        var path = GetPath(installDirectory);
        var tempPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
        var json = JsonSerializer.Serialize(manifest, InstallManifestJsonContext.Default.InstallManifest);
        try
        {
            File.WriteAllText(tempPath, json);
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
