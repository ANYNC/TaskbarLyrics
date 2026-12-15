using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaskbarLyrics.Installer.Core;

internal sealed class InstallTransactionRecord
{
    public int FormatVersion { get; set; } = 1;
    public string Operation { get; set; } = "install";
    public List<string> AffectedFiles { get; set; } = [];
    public List<string> BackedUpFiles { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(InstallTransactionRecord))]
internal sealed partial class InstallTransactionJsonContext : JsonSerializerContext;

internal sealed class InstallTransaction : IDisposable
{
    public const string TransactionDirectoryName = ".tbl-transaction";
    private const string RecordFileName = "transaction.json";
    private const string PreparedMarkerName = "prepared";
    private const string CommittedMarkerName = "committed";
    private const string BackupFilesDirectoryName = "files";

    private readonly string _installDirectory;
    private readonly string _transactionDir;
    private bool _prepared;
    private bool _committed;

    private InstallTransaction(string installDirectory)
    {
        _installDirectory = installDirectory;
        _transactionDir = Path.Combine(installDirectory, TransactionDirectoryName);
    }

    public static bool RecoverIfPending(string installDirectory)
    {
        if (string.IsNullOrWhiteSpace(installDirectory) || !Directory.Exists(installDirectory))
        {
            return false;
        }

        var txDir = Path.Combine(installDirectory, TransactionDirectoryName);
        if (!Directory.Exists(txDir))
        {
            return false;
        }

        var preparedPath = Path.Combine(txDir, PreparedMarkerName);
        var committedPath = Path.Combine(txDir, CommittedMarkerName);
        var recordPath = Path.Combine(txDir, RecordFileName);

        if (File.Exists(preparedPath) && !File.Exists(committedPath) && File.Exists(recordPath))
        {
            InstallerLogger.Warn($"Found interrupted setup transaction in '{installDirectory}'; rolling back.");
            var json = File.ReadAllText(recordPath);
            var record = JsonSerializer.Deserialize(json, InstallTransactionJsonContext.Default.InstallTransactionRecord);
            if (record is not null)
            {
                RollbackFromRecord(installDirectory, txDir, record);
            }

            CleanupTransactionDirectory(txDir);
            InstallerLogger.Info("Interrupted setup transaction rolled back cleanly.");
            return true;
        }

        // Either already committed (only cleanup left) or interrupted before prepared (nothing mutated yet).
        CleanupTransactionDirectory(txDir);
        return false;
    }

    public static InstallTransaction Begin(
        string installDirectory,
        string operation,
        IEnumerable<string> affectedRelativePaths,
        CancellationToken cancellationToken)
    {
        _ = RecoverIfPending(installDirectory);

        var tx = new InstallTransaction(installDirectory);
        var backupRoot = Path.Combine(tx._transactionDir, BackupFilesDirectoryName);
        Directory.CreateDirectory(backupRoot);

        var affected = affectedRelativePaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var backedUp = new List<string>();

        foreach (var relative in affected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourcePath = ResolveTrackedPath(installDirectory, relative);
            if (!File.Exists(sourcePath))
            {
                continue;
            }

            var backupPath = ResolveTrackedPath(backupRoot, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
            CopyDurably(sourcePath, backupPath);
            backedUp.Add(relative);
        }

        var record = new InstallTransactionRecord
        {
            FormatVersion = 1,
            Operation = operation,
            AffectedFiles = affected,
            BackedUpFiles = backedUp
        };

        var json = JsonSerializer.Serialize(record, InstallTransactionJsonContext.Default.InstallTransactionRecord);
        WriteAtomic(Path.Combine(tx._transactionDir, RecordFileName), json);
        WriteAtomic(Path.Combine(tx._transactionDir, PreparedMarkerName), "PREPARED");
        tx._prepared = true;

        InstallerLogger.Info($"Transaction prepared ({operation}): affected={affected.Count}, backedUp={backedUp.Count}.");
        return tx;
    }

    public void Commit()
    {
        if (!_prepared || _committed)
        {
            return;
        }

        WriteAtomic(Path.Combine(_transactionDir, CommittedMarkerName), "COMMITTED");
        _committed = true;
        InstallerLogger.Info("Transaction committed.");
    }

    public void Rollback()
    {
        if (!_prepared || _committed)
        {
            CleanupTransactionDirectory(_transactionDir);
            return;
        }

        try
        {
            var recordPath = Path.Combine(_transactionDir, RecordFileName);
            if (File.Exists(recordPath))
            {
                var json = File.ReadAllText(recordPath);
                var record = JsonSerializer.Deserialize(json, InstallTransactionJsonContext.Default.InstallTransactionRecord);
                if (record is not null)
                {
                    RollbackFromRecord(_installDirectory, _transactionDir, record);
                }
            }
        }
        finally
        {
            CleanupTransactionDirectory(_transactionDir);
        }
    }

    public void Dispose()
    {
        if (_committed)
        {
            CleanupTransactionDirectory(_transactionDir);
        }
        else if (_prepared)
        {
            Rollback();
        }
        else
        {
            CleanupTransactionDirectory(_transactionDir);
        }
    }

    private static void RollbackFromRecord(string installDirectory, string txDir, InstallTransactionRecord record)
    {
        var backupRoot = Path.Combine(txDir, BackupFilesDirectoryName);
        var backedUpSet = new HashSet<string>(record.BackedUpFiles, StringComparer.OrdinalIgnoreCase);

        foreach (var relative in record.AffectedFiles)
        {
            try
            {
                var targetPath = ResolveTrackedPath(installDirectory, relative);
                if (backedUpSet.Contains(relative))
                {
                    var backupPath = ResolveTrackedPath(backupRoot, relative);
                    if (File.Exists(backupPath))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                        ClearReadOnlyIfExists(targetPath);
                        var restoreTemp = Path.Combine(txDir, "restore-" + Guid.NewGuid().ToString("N") + ".tmp");
                        CopyDurably(backupPath, restoreTemp);
                        File.Move(restoreTemp, targetPath, overwrite: true);
                    }
                }
                else if (File.Exists(targetPath))
                {
                    ClearReadOnlyIfExists(targetPath);
                    File.Delete(targetPath);
                }
            }
            catch (Exception ex)
            {
                InstallerLogger.Warn($"Rollback failed for '{relative}': {ex.Message}");
            }
        }
    }

    private static string ResolveTrackedPath(string root, string relative)
    {
        var normalized = relative.Replace('\\', '/');
        return PayloadArchive.Contained(root, normalized);
    }

    private static void CopyDurably(string sourcePath, string destinationPath)
    {
        using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920);
        using var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920);
        input.CopyTo(output);
        output.Flush(flushToDisk: true);
    }

    private static void WriteAtomic(string path, string content)
    {
        var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(content);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        File.Move(temp, path, overwrite: true);
    }

    private static void ClearReadOnlyIfExists(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        var attrs = File.GetAttributes(path);
        if ((attrs & FileAttributes.ReadOnly) != 0)
        {
            File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
        }
    }

    private static void CleanupTransactionDirectory(string txDir)
    {
        try
        {
            if (Directory.Exists(txDir))
            {
                InstallEnvironment.DeleteDirectorySafely(txDir, allowedParentDirectory: Path.GetDirectoryName(txDir));
            }
        }
        catch (Exception ex)
        {
            InstallerLogger.Warn($"Could not clean up transaction directory '{txDir}': {ex.Message}");
        }
    }
}
