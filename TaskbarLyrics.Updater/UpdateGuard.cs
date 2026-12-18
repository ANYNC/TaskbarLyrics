using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TaskbarLyrics.Updates;

public static class UpdateGuard
{
    public static string GetLocalRoot()
    {
#if UPDATE_TEST_HOST
        return Environment.GetEnvironmentVariable("TBL_TEST_LOCAL_ROOT") ?? throw new IOException("Missing test root.");
#else
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TaskbarLyrics");
#endif
    }

    public static string GetTransactionRoot(string installationRoot)
    {
        var normalizedRoot = Path.GetFullPath(installationRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToUpperInvariant();
        var rootKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedRoot))).ToLowerInvariant();
        return Path.Combine(GetLocalRoot(), "Updates", "Transactions", rootKey);
    }

    public static FileStream Acquire(string root)
    {
        var directory = GetTransactionRoot(root);
        Directory.CreateDirectory(directory);
        return new FileStream(Path.Combine(directory, "active.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public static bool SetupPending(string root)
    {
        var directory = Path.Combine(root, ".tbl-transaction");
        return File.Exists(Path.Combine(directory, "prepared")) && !File.Exists(Path.Combine(directory, "committed"));
    }

    public static IEnumerable<string> Sessions(string root)
    {
        foreach (var directory in new[] { Path.Combine(root, ".tbl-update"), GetTransactionRoot(root) })
        {
            if (!Directory.Exists(directory)) continue;
            foreach (var session in Directory.EnumerateDirectories(directory))
            {
                if (!Guid.TryParseExact(Path.GetFileName(session), "N", out _)) continue;
                if ((File.GetAttributes(session) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Linked update session.");
                if (File.Exists(Path.Combine(session, "journal.json"))) yield return session;
            }
        }
    }

    public static bool Pending(string root)
    {
        foreach (var session in Sessions(root))
        {
            var path = Path.Combine(session, "journal.json");
            if (new FileInfo(path).Length > 4194304) throw new InvalidDataException("Invalid update journal.");
            using var stream = File.OpenRead(path);
            using var journal = JsonDocument.Parse(stream);
            if (!journal.RootElement.TryGetProperty("phase", out var phase) ||
                phase.GetString() is not ("Recovered" or "Committed")) return true;
        }
        return false;
    }
}
