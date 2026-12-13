using System.IO;
using System.Security;
using Microsoft.Win32;

namespace TaskbarLyrics.App;

internal static class FirefoxAppUserModelIds
{
    private const string TaskbarIdsKey = @"Software\Mozilla\Firefox\TaskBarIDs";
    private static readonly Lazy<HashSet<string>> Ids = new(LoadIds);

    public static bool Contains(string appUserModelId) => Ids.Value.Contains(appUserModelId);

    private static HashSet<string> LoadIds()
    {
        // Firefox also uses these default installation hashes when an ID is not registered.
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "308046B0AF4A39CB", // Program Files
            "E7CF176E110C211B"  // Program Files (x86)
        };

        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            ReadRegisteredIds(ids, hive, RegistryView.Registry32);
            if (Environment.Is64BitOperatingSystem)
            {
                ReadRegisteredIds(ids, hive, RegistryView.Registry64);
            }
        }

        return ids;
    }

    private static void ReadRegisteredIds(HashSet<string> ids, RegistryHive hive, RegistryView view)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var key = root.OpenSubKey(TaskbarIdsKey);
            if (key is null) return;

            foreach (var installPath in key.GetValueNames())
            {
                if (key.GetValue(installPath) is string id && !string.IsNullOrWhiteSpace(id))
                {
                    ids.Add(id);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            // Keep IDs available from the other registry views and the default install paths.
        }
    }
}
