using System.Text.Json;

namespace TaskbarLyrics.Updates;

public static class UpdateMaintenance
{
    private static readonly string[] DownloadFiles = ["package.part", "package.zip", "request.json", "updater.exe"];
    private static string Cache => Path.Combine(Path.GetTempPath(), "TaskbarLyrics", "Updates");

    public static void CleanDownload(UpdateRequest request)
    {
        var directory = Path.Combine(Cache, request.SessionId);
        if (!Guid.TryParseExact(request.SessionId, "N", out _) ||
            !string.Equals(Path.GetFullPath(request.Package), Path.Combine(directory, "package.zip"), StringComparison.OrdinalIgnoreCase)) return;
        TryCleanup(() =>
        {
            File.Delete(UpdatePackage.Contained(directory, "package.zip"));
            var verified = UpdatePackage.Contained(directory, "verified");
            if (Directory.Exists(verified) && !Linked(verified)) Directory.Delete(verified, true);
        });
    }

    internal static void DeleteFinished(string session) => TryCleanup(() =>
    {
        if (!Linked(session) && Guid.TryParseExact(Path.GetFileName(session), "N", out _)) Directory.Delete(session, true);
    });

    internal static void Record(string session, string message) => TryCleanup(() =>
    {
        if (!Guid.TryParseExact(session, "N", out _)) return;
        Directory.CreateDirectory(Cache);
        File.AppendAllText(UpdatePackage.Contained(Cache, $"session-{session}.log"),
            $"{DateTime.UtcNow:O} {message}{Environment.NewLine}");
    });

    public static void Sweep(string root)
    {
        TryCleanup(() =>
        {
            if (!Directory.Exists(Cache) || Linked(Cache)) return;
            var cutoff = DateTime.UtcNow.AddDays(-7);
            foreach (var directory in Directory.EnumerateDirectories(Cache))
            {
                if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out _) || Linked(directory) ||
                    Directory.GetLastWriteTimeUtc(directory) > cutoff) continue;
                TryCleanup(() =>
                {
                    foreach (var name in DownloadFiles)
                        File.Delete(UpdatePackage.Contained(directory, name));
                    var verified = UpdatePackage.Contained(directory, "verified");
                    if (Directory.Exists(verified) && !Linked(verified)) Directory.Delete(verified, true);
                    Directory.Delete(directory);
                });
            }
            foreach (var path in Directory.EnumerateFiles(Cache, "*.log"))
                if ((Path.GetFileName(path).StartsWith("failure-", StringComparison.Ordinal) || Path.GetFileName(path).StartsWith("session-", StringComparison.Ordinal)) &&
                    File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-30) &&
                    Guid.TryParseExact(Path.GetFileNameWithoutExtension(path)[8..], "N", out _))
                    TryCleanup(() => File.Delete(path));
        });
        TryCleanup(() =>
        {
            var directory = UpdateGuard.GetTransactionRoot(root);
            if (!Directory.Exists(directory) || Linked(directory)) return;
            using var lease = UpdateGuard.Acquire(root);
            foreach (var session in Directory.EnumerateDirectories(directory))
            {
                if (Linked(session) || !Guid.TryParseExact(Path.GetFileName(session), "N", out _)) continue;
                var path = UpdatePackage.Contained(session, "journal.json");
                if (!File.Exists(path))
                {
                    if (File.Exists(Path.Combine(session, "preparing")) && !Directory.Exists(Path.Combine(session, "backup")) &&
                        Directory.GetLastWriteTimeUtc(session) < DateTime.UtcNow.AddDays(-7))
                        DeleteFinished(session);
                    continue;
                }
                if (new FileInfo(path).Length > 4194304) continue;
                var journal = JsonSerializer.Deserialize(File.ReadAllBytes(path), UpdateJsonContext.Default.Journal);
                if (journal is { Product: "TaskbarLyrics", SchemaVersion: 1 or 2 } &&
                    journal.TransactionId == Path.GetFileName(session) &&
                    Path.TrimEndingDirectorySeparator(journal.Root).Equals(Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase) &&
                    (journal.Phase == "Committed" || (journal.Phase == "Recovered" && File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-7))))
                    DeleteFinished(session);
            }
        });
    }

    private static bool Linked(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static void TryCleanup(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            // Stale files can be retried next launch. Never change the outcome of an update.
        }
    }
}
