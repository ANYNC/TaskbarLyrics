using System.Text.Json;

namespace TaskbarLyrics.Updates;

public static class UpdateTransaction
{
    public sealed class Journal
    {
        public int SchemaVersion { get; set; } = 1;
        public string Product { get; set; } = "TaskbarLyrics";
        public string TransactionId { get; set; } = "";
        public string Root { get; set; } = "";
        public string PreviousVersion { get; set; } = "";
        public string TargetVersion { get; set; } = "";
        public string OperationKind { get; set; } = "upgrade";
        public string Phase { get; set; } = "Prepared";
        public List<string> BackedUp { get; set; } = [];
        public List<string> Installed { get; set; } = [];
        public List<string>? Removed { get; set; }
    }
    public static void Save(string directory, Journal journal)
    {
        Directory.CreateDirectory(directory);
        var path = UpdatePackage.Contained(directory, "journal.json");
        using (var stream = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, journal, UpdateJsonContext.Default.Journal);
            if (stream.Length > 4 * 1024 * 1024) throw new InvalidDataException("Update journal is too large.");
            stream.Flush(true);
        }
        File.Move(path + ".tmp", path, true);
    }

    public static long InstalledSize(string root, IEnumerable<string> files)
    {
        long total = 0;
        foreach (var relative in files)
        {
            var path = UpdatePackage.Contained(root, relative);
            if (File.Exists(path)) total = checked(total + new FileInfo(path).Length);
        }
        return total;
    }

    public static UpdateFilePlan Prepare(string root, string transaction, string staging, IReadOnlyList<string> files,
        string previousVersion, string targetVersion) =>
        UpdateFilePlan.Prepare(root, transaction, staging, files, previousVersion, targetVersion);

    public static void Apply(string root, string transaction, string staging, IReadOnlyList<string> files,
        string previousVersion, string targetVersion, Action<string>? checkpoint = null) =>
        Apply(Prepare(root, transaction, staging, files, previousVersion, targetVersion), checkpoint);

    public static void Apply(UpdateFilePlan plan, Action<string>? checkpoint = null)
    {
        foreach (var change in plan.Changes)
        {
            var target = UpdatePackage.Contained(plan.Root, change.RelativePath);
            if (UpdateFilePlan.ReadExistingFingerprint(target) != change.Original)
                throw new IOException($"File changed during update preparation: {change.RelativePath}");
            if (change.Replacement is not null &&
                UpdateFilePlan.ReadExistingFingerprint(UpdatePackage.Contained(plan.Staging, change.RelativePath)) != change.Replacement)
                throw new IOException($"Staged file changed during update preparation: {change.RelativePath}");
        }

        var journal = new Journal
        {
            SchemaVersion = 2,
            TransactionId = Path.GetFileName(plan.Transaction),
            Root = Path.GetFullPath(plan.Root),
            PreviousVersion = plan.PreviousVersion,
            TargetVersion = plan.TargetVersion,
            Removed = plan.Changes.Where(change => change.Replacement is null).Select(change => change.RelativePath).ToList()
        };
        Save(plan.Transaction, journal);
        try
        {
            foreach (var change in plan.Changes)
            {
                if (change.Original is null) continue;
                var relative = change.RelativePath;
                var target = UpdatePackage.Contained(plan.Root, relative);
                journal.BackedUp.Add(relative);
                Save(plan.Transaction, journal);
                var backup = UpdatePackage.Contained(Path.Combine(plan.Transaction, "backup"), relative);
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                checkpoint?.Invoke("backup:" + relative);
                var backupStaging = UpdatePackage.Contained(plan.Transaction, "backup-staging");
                Directory.CreateDirectory(backupStaging);
                var temporaryBackup = UpdatePackage.Contained(backupStaging, Guid.NewGuid().ToString("N") + ".tmp");
                CopyDurable(target, temporaryBackup);
                File.Move(temporaryBackup, backup, true);
                File.Delete(target);
            }
            foreach (var change in plan.Changes)
            {
                if (change.Replacement is null) continue;
                var relative = change.RelativePath;
                journal.Installed.Add(relative);
                Save(plan.Transaction, journal);
                var path = UpdatePackage.Contained(plan.Root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                checkpoint?.Invoke("install:" + relative);
                CopyDurable(UpdatePackage.Contained(plan.Staging, relative), path);
                File.Delete(UpdatePackage.Contained(plan.Staging, relative));
            }
            journal.Phase = "Installed";
            Save(plan.Transaction, journal);
        }
        catch
        {
            Recover(plan.Root, plan.Transaction);
            throw;
        }
    }

    private static void CopyDurable(string source, string destination)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920,
            FileOptions.WriteThrough);
        input.CopyTo(output);
        output.Flush(true);
    }

    public static void Recover(string root, string transaction)
    {
        var path = UpdatePackage.Contained(transaction, "journal.json");
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("Invalid transaction journal.");
        var journal = JsonSerializer.Deserialize(File.ReadAllText(path), UpdateJsonContext.Default.Journal)
            ?? throw new InvalidDataException("Invalid transaction journal.");
        // Earlier versions could leave a same-version reinstall journal that still needs recovery.
        if (journal.SchemaVersion is not (1 or 2) || journal.Product != "TaskbarLyrics" ||
            journal.TransactionId != Path.GetFileName(transaction) ||
            !Path.TrimEndingDirectorySeparator(journal.Root).Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), StringComparison.OrdinalIgnoreCase) ||
            journal.OperationKind is not ("upgrade" or "reinstall") ||
            journal.BackedUp is not { Count: <= 30000 } || journal.Installed is not { Count: <= 10001 } ||
            journal.Removed?.Count > 20000 ||
            journal.Phase is not ("Prepared" or "Installed" or "Committed" or "Recovered")) throw new InvalidDataException("Invalid transaction journal.");
        if (journal.Phase is "Committed" or "Recovered") return;
        // Validate the entire journal before touching files.
        foreach (var relative in journal.Installed.Concat(journal.BackedUp))
        {
            if (UpdateFilePlan.IsReserved(relative) && !(UpdateFilePlan.IsManifest(relative) && (journal.SchemaVersion == 2 || UpdateFilePlan.IsPortableManifest(relative))))
                throw new InvalidDataException("Reserved recovery path.");
            _ = UpdatePackage.Contained(root, relative);
            _ = UpdatePackage.Contained(Path.Combine(transaction, "backup"), relative);
        }
        // Intent is durable before each backup. Only the last copy can still be in flight.
        for (var index = 0; index < journal.BackedUp.Count; index++)
        {
            var relative = journal.BackedUp[index];
            var backup = UpdatePackage.Contained(Path.Combine(transaction, "backup"), relative);
            if (File.Exists(backup)) continue;
            if (journal.Phase == "Prepared" && journal.Installed.Count == 0 &&
                index == journal.BackedUp.Count - 1 && File.Exists(UpdatePackage.Contained(root, relative)))
            {
                journal.BackedUp.RemoveAt(index);
                break;
            }
            throw new InvalidDataException($"Missing recovery backup: {relative}");
        }
        foreach (var relative in journal.Installed.AsEnumerable().Reverse())
        {
            var target = UpdatePackage.Contained(root, relative);
            if (File.Exists(target)) File.Delete(target);
        }
        foreach (var relative in journal.BackedUp)
        {
            var backup = UpdatePackage.Contained(Path.Combine(transaction, "backup"), relative);
            var target = UpdatePackage.Contained(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(backup, target, true);
            using var restored = new FileStream(target, FileMode.Open, FileAccess.Write, FileShare.None);
            restored.Flush(true);
        }
        journal.Phase = "Recovered";
        Save(transaction, journal);
    }
    public static void Commit(string transaction)
    {
        var journal = JsonSerializer.Deserialize(File.ReadAllText(UpdatePackage.Contained(transaction, "journal.json")), UpdateJsonContext.Default.Journal)
            ?? throw new InvalidDataException("Invalid transaction journal.");
        if (journal.Phase != "Installed") throw new InvalidDataException("Update has not finished replacing files.");
        journal.Phase = "Committed";
        Save(transaction, journal);
        if (journal.SchemaVersion == 2)
        {
            UpdateFilePlan.SyncInstallerRegistration(journal.Root);
            PruneEmptyDirectories(journal.Root, journal.Removed ?? []);
        }
    }

    private static void PruneEmptyDirectories(string root, IEnumerable<string> removed)
    {
        root = Path.TrimEndingDirectorySeparator(root);
        foreach (var relative in removed)
        {
            try
            {
                var path = UpdatePackage.Contained(root, relative);
                var directory = Path.GetDirectoryName(path);
                while (directory is not null && !directory.Equals(root, StringComparison.OrdinalIgnoreCase) &&
                       Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    Directory.Delete(directory);
                    directory = Path.GetDirectoryName(directory);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // An empty directory left behind does not affect the committed update.
            }
        }
    }
}
