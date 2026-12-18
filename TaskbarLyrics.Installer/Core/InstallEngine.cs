using TaskbarLyrics.Updates;
using System.IO.Compression;

namespace TaskbarLyrics.Installer.Core;

internal enum InstallOperationMode
{
    Install,
    Upgrade,
    Reinstall,
    Uninstall
}

internal enum InstallProgressPhase
{
    CheckingEnvironment,
    CopyingFiles,
    UpdatingFiles,
    ApplyingOptions,
    RefreshingIntegration,
    Finishing,
    CheckingAppState,
    PreparingUninstall,
    RemovingFiles,
    PurgingUserData,
    PreservingUserData
}

internal sealed record InstallProgress(
    InstallProgressPhase Phase,
    int Percent,
    bool CanCancel);

internal enum InstallOutcomeCode
{
    Success,
    LockBusy,
    NewerVersionInstalled,
    InvalidDirectory,
    InsufficientSpace,
    DirectoryNotWritable,
    DirectoryOccupied,
    PayloadCorrupted,
    Cancelled,
    Failed
}

internal sealed record InstallResult(
    InstallOutcomeCode Code,
    string? ErrorDetail = null,
    bool WebView2Installed = true);

internal sealed record InstallRequest(
    string InstallerExecutablePath,
    PayloadMetadata Metadata,
    string InstallDirectory,
    InstallOperationMode Mode,
    bool CreateStartMenuShortcut,
    bool CreateDesktopShortcut,
    bool EnableAutoStart,
    bool AllowForceCloseOnLockBusy);

internal sealed record UninstallRequest(
    string InstallDirectory,
    bool PurgeUserData,
    bool AllowForceCloseOnLockBusy,
    string? RoamingUserDataDirectory = null,
    string? LocalUserDataDirectory = null);

internal sealed class InstallEngine
{
    private readonly IInstallLockGuard _lockGuard;
    private readonly IWindowsIntegration _windows;

    public InstallEngine(IInstallLockGuard lockGuard, IWindowsIntegration windows)
    {
        _lockGuard = lockGuard;
        _windows = windows;
    }

    public Task<InstallResult> InstallOrUpgradeAsync(
        InstallRequest request,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken) =>
        Task.Run(() => ExecuteInstallOrUpgrade(request, progress, cancellationToken), CancellationToken.None);

    public Task<InstallResult> UninstallAsync(
        UninstallRequest request,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken) =>
        Task.Run(() => ExecuteUninstall(request, progress, cancellationToken), CancellationToken.None);

    private InstallResult ExecuteInstallOrUpgrade(
        InstallRequest request,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        var isUpgradeOrReinstall = request.Mode is InstallOperationMode.Upgrade or InstallOperationMode.Reinstall;
        var targetDir = request.InstallDirectory.Trim().TrimEnd('\\', '/');

        InstallerLogger.Info($"Starting {request.Mode} v{request.Metadata.Version} -> '{targetDir}'.");

        var previousManifestProbe = Directory.Exists(targetDir) ? ReadFileOwnership(targetDir) : null;
        var backupOverheadBytes = ComputeBackupSizeBytes(targetDir, previousManifestProbe);
        var validation = InstallEnvironment.ValidateInstallDirectory(
            targetDir,
            request.Metadata.UncompressedBytes + backupOverheadBytes,
            canWriteDirectory: InstallEnvironment.CanWriteDirectory);
        if (validation.Code == DirectoryValidationCode.InvalidPath)
        {
            InstallerLogger.Warn($"Rejected invalid install directory: '{targetDir}'.");
            return new InstallResult(InstallOutcomeCode.InvalidDirectory);
        }

        if (validation.Code == DirectoryValidationCode.InsufficientSpace)
        {
            InstallerLogger.Warn($"Insufficient disk space for '{targetDir}'.");
            return new InstallResult(InstallOutcomeCode.InsufficientSpace);
        }

        if (validation.Code == DirectoryValidationCode.NotWritable)
        {
            InstallerLogger.Warn($"Directory not writable: '{targetDir}'.");
            return new InstallResult(InstallOutcomeCode.DirectoryNotWritable);
        }

        progress?.Report(new InstallProgress(InstallProgressPhase.CheckingEnvironment, 4, CanCancel: true));

        using var updateLock = TryLockUpdates(targetDir);
        if (updateLock is null) return new InstallResult(InstallOutcomeCode.LockBusy);
        var acquired = request.AllowForceCloseOnLockBusy
            ? _lockGuard.TryTerminateRunningAppAndAcquire(TimeSpan.FromSeconds(2), targetDir)
            : _lockGuard.TryAcquire();
        if (!acquired)
        {
            InstallerLogger.Warn("Install lock is busy.");
            return new InstallResult(InstallOutcomeCode.LockBusy);
        }

        string? stagingDir = null;
        var createdTargetDir = false;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Recover any previously interrupted setup transaction before inspecting existing version/manifest.
            if (Directory.Exists(targetDir))
            {
                _ = InstallTransaction.RecoverIfPending(targetDir);
            }

            // Anti-downgrade guard against target directory executable or manifest
            var existingVersion = InstallEnvironment.TryReadInstalledVersion(targetDir);
            if (existingVersion is not null &&
                PayloadArchive.CompareVersions(existingVersion, request.Metadata.Version) > 0)
            {
                InstallerLogger.Warn($"Blocked downgrade: installed={existingVersion}, target={request.Metadata.Version}.");
                return new InstallResult(InstallOutcomeCode.NewerVersionInstalled);
            }

            if (!Directory.Exists(targetDir))
            {
                try
                {
                    Directory.CreateDirectory(targetDir);
                    createdTargetDir = true;
                }
                catch (UnauthorizedAccessException ex)
                {
                    return new InstallResult(InstallOutcomeCode.DirectoryNotWritable, ex.Message);
                }
                catch (IOException ex)
                {
                    return new InstallResult(InstallOutcomeCode.DirectoryNotWritable, ex.Message);
                }
            }

            stagingDir = Path.Combine(targetDir, ".tbl-stage-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(stagingDir);
            }
            catch (UnauthorizedAccessException ex)
            {
                return new InstallResult(InstallOutcomeCode.DirectoryNotWritable, ex.Message);
            }
            catch (IOException ex)
            {
                return new InstallResult(InstallOutcomeCode.DirectoryNotWritable, ex.Message);
            }

            progress?.Report(new InstallProgress(InstallProgressPhase.CheckingEnvironment, 10, CanCancel: true));

            // Verify embedded payload SHA-256 integrity
            try
            {
                PayloadArchive.VerifyPayloadHash(request.InstallerExecutablePath, request.Metadata, cancellationToken);
            }
            catch (InvalidDataException ex)
            {
                InstallerLogger.Error($"Payload hash mismatch: {ex.Message}");
                return new InstallResult(InstallOutcomeCode.PayloadCorrupted, ex.Message);
            }

            progress?.Report(new InstallProgress(InstallProgressPhase.CheckingEnvironment, 16, CanCancel: true));

            var previousManifest = InstallManifest.TryRead(targetDir);
            var previousOwnership = ReadFileOwnership(targetDir, previousManifest);
            var previousOwnedSet = new HashSet<string>(
                previousOwnership?.Files ?? [],
                StringComparer.OrdinalIgnoreCase);
            var isLegacyOrExistingInstall = isUpgradeOrReinstall ||
                                            previousManifest is not null ||
                                            File.Exists(Path.Combine(targetDir, PayloadArchive.EntryPoint));

            var extractedFiles = new List<string>();
            var copyPhase = isUpgradeOrReinstall
                ? InstallProgressPhase.UpdatingFiles
                : InstallProgressPhase.CopyingFiles;

            // Stream-extract all entries into stagingDir (safe cancellation window: 16% -> 68%)
            using (var payloadStream = PayloadArchive.OpenPayloadStream(request.InstallerExecutablePath, request.Metadata))
            using (var archive = new ZipArchive(payloadStream, ZipArchiveMode.Read, leaveOpen: false))
            {
                var entries = PayloadArchive.ValidateAndEnumerateEntries(
                    archive,
                    request.Metadata.Version,
                    stagingDir,
                    out var totalBytes);

                // Protect unmanaged user/third-party files when doing a fresh install into a non-empty folder.
                if (!isLegacyOrExistingInstall)
                {
                    foreach (var (relativePath, _) in entries)
                    {
                        var existingTarget = PayloadArchive.Contained(targetDir, relativePath);
                        if (File.Exists(existingTarget) && !previousOwnedSet.Contains(relativePath))
                        {
                            InstallerLogger.Warn($"Fresh install target occupied by unmanaged file: '{relativePath}'.");
                            CleanupStaging(stagingDir, targetDir, createdTargetDir);
                            return new InstallResult(InstallOutcomeCode.DirectoryOccupied, relativePath);
                        }
                    }
                }

                long writtenBytes = 0;
                var buffer = new byte[81920];
                var lastReportedPercent = 16;

                foreach (var (relativePath, entry) in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var stagedPath = PayloadArchive.Contained(stagingDir, relativePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(stagedPath)!);

                    using (var entryStream = entry.Open())
                    using (var outStream = new FileStream(stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920))
                    {
                        int read;
                        while ((read = entryStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            outStream.Write(buffer, 0, read);
                            writtenBytes += read;

                            if (totalBytes > 0)
                            {
                                var pct = 16 + (int)Math.Min(52, (writtenBytes * 52L) / totalBytes);
                                if (pct > lastReportedPercent)
                                {
                                    lastReportedPercent = pct;
                                    progress?.Report(new InstallProgress(copyPhase, pct, CanCancel: true));
                                }
                            }
                        }
                    }

                    extractedFiles.Add(relativePath);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            var fileFingerprints = extractedFiles.ToDictionary(relative => relative,
                relative => InstallManifest.Fingerprint(PayloadArchive.Contained(stagingDir, relative)),
                StringComparer.OrdinalIgnoreCase);
            var obsolete = (previousOwnership?.Files ?? []).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(relative => !fileFingerprints.ContainsKey(relative) && !PayloadArchive.IsProtected(relative) &&
                    MatchesPreviousFile(targetDir, previousOwnership!, relative)).ToList();
            var affectedFiles = new HashSet<string>(extractedFiles, StringComparer.OrdinalIgnoreCase);
            affectedFiles.UnionWith(obsolete);
            affectedFiles.Add("Uninstall.exe");
            affectedFiles.Add(InstallManifest.FileName);
            var portableManifestPath = PayloadArchive.Contained(targetDir, InstallManifest.PortableFileName);
            if (InstallManifest.TryReadPath(portableManifestPath) is not null)
                affectedFiles.Add(InstallManifest.PortableFileName);

            // Point of no return (72%): prepare durable transaction backup, then commit atomically
            var applyPhase = isUpgradeOrReinstall
                ? InstallProgressPhase.RefreshingIntegration
                : InstallProgressPhase.ApplyingOptions;
            progress?.Report(new InstallProgress(applyPhase, 72, CanCancel: false));

            var exePath = Path.Combine(targetDir, PayloadArchive.EntryPoint);
            var existingDesktopBeforeUpgrade = request.Mode == InstallOperationMode.Upgrade &&
                                               _windows.DesktopShortcutExistsAndTargets(exePath);

            using (var tx = InstallTransaction.Begin(targetDir, "install", affectedFiles, CancellationToken.None))
            {
                foreach (var relativePath in extractedFiles)
                {
                    var stagedPath = PayloadArchive.Contained(stagingDir, relativePath);
                    var finalPath = PayloadArchive.Contained(targetDir, relativePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
                    MoveWithLockDiagnostics(stagedPath, finalPath, request.AllowForceCloseOnLockBusy);
                }

                foreach (var relative in obsolete)
                {
                    var path = PayloadArchive.Contained(targetDir, relative);
                    if (MatchesPreviousFile(targetDir, previousOwnership!, relative))
                        DeleteFileWithLockDiagnostics(path, request.AllowForceCloseOnLockBusy);
                }
                if (affectedFiles.Contains(InstallManifest.PortableFileName))
                    File.Delete(portableManifestPath);

                // Clean up legacy Inno Setup uninstaller artifacts if upgrading from Inno Setup
                TryDeleteFile(Path.Combine(targetDir, "unins000.exe"));
                TryDeleteFile(Path.Combine(targetDir, "unins000.dat"));

                progress?.Report(new InstallProgress(applyPhase, 82, CanCancel: false));

                // Write clean stripped stub as Uninstall.exe
                var uninstallerPath = Path.Combine(targetDir, "Uninstall.exe");
                PayloadArchive.ExtractCleanStub(request.InstallerExecutablePath, uninstallerPath);

                // Effective shortcut policy:
                // - Fresh install: honor user's switches
                // - Upgrade: keep Start Menu per prior manifest; respect if user manually deleted Desktop shortcut
                // - Reinstall: restore per previous manifest
                var createStartMenu = isUpgradeOrReinstall
                    ? (previousManifest?.StartMenuShortcut ?? true)
                    : request.CreateStartMenuShortcut;
                var createDesktop = request.Mode switch
                {
                    InstallOperationMode.Install => request.CreateDesktopShortcut,
                    InstallOperationMode.Upgrade => existingDesktopBeforeUpgrade,
                    InstallOperationMode.Reinstall => previousManifest?.DesktopShortcut ?? existingDesktopBeforeUpgrade,
                    _ => false
                };

                var manifest = new InstallManifest
                {
                    FormatVersion = InstallManifest.CurrentFormatVersion,
                    Version = request.Metadata.Version,
                    InstalledAtUtc = DateTime.UtcNow.ToString("O"),
                    Files = extractedFiles,
                    FileFingerprints = fileFingerprints,
                    StartMenuShortcut = createStartMenu,
                    DesktopShortcut = createDesktop
                };
                InstallManifest.Write(targetDir, manifest);

                progress?.Report(new InstallProgress(InstallProgressPhase.Finishing, 90, CanCancel: false));

                if (createStartMenu)
                {
                    _windows.CreateStartMenuShortcut(exePath, targetDir);
                }

                if (createDesktop)
                {
                    _windows.CreateDesktopShortcut(exePath, targetDir);
                }

                _windows.SyncAutoStart(exePath, isUpgradeOrReinstall, request.EnableAutoStart);
                _windows.WriteUninstallRegistration(targetDir, request.Metadata.Version, request.Metadata.UncompressedBytes);

                tx.Commit();
            }

            TryDeleteDirectory(stagingDir);
            stagingDir = null;

            progress?.Report(new InstallProgress(InstallProgressPhase.Finishing, 100, CanCancel: false));
            InstallerLogger.Info($"Completed {request.Mode} v{request.Metadata.Version} cleanly.");

            var hasWebView2 = _windows.IsWebView2Installed();
            return new InstallResult(InstallOutcomeCode.Success, WebView2Installed: hasWebView2);
        }
        catch (OperationCanceledException)
        {
            InstallerLogger.Info("Installation cancelled by user.");
            CleanupStaging(stagingDir, targetDir, createdTargetDir);
            return new InstallResult(InstallOutcomeCode.Cancelled);
        }
        catch (FileLockedException ex)
        {
            InstallerLogger.Warn($"File locked during install: {ex.Message}");
            CleanupStaging(stagingDir, targetDir, createdTargetDir);
            return new InstallResult(InstallOutcomeCode.LockBusy, ex.Message);
        }
        catch (InvalidDataException ex)
        {
            InstallerLogger.Error($"Payload error during install: {ex.Message}");
            CleanupStaging(stagingDir, targetDir, createdTargetDir);
            return new InstallResult(InstallOutcomeCode.PayloadCorrupted, ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            InstallerLogger.Error($"Access denied during install: {ex.Message}");
            CleanupStaging(stagingDir, targetDir, createdTargetDir);
            return new InstallResult(InstallOutcomeCode.DirectoryNotWritable, ex.Message);
        }
        catch (Exception ex)
        {
            InstallerLogger.Error($"Install failed: {ex}");
            CleanupStaging(stagingDir, targetDir, createdTargetDir);
            return new InstallResult(InstallOutcomeCode.Failed, ex.Message);
        }
        finally
        {
            _lockGuard.Release();
        }
    }

    private InstallResult ExecuteUninstall(
        UninstallRequest request,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        var targetDir = request.InstallDirectory.Trim().TrimEnd('\\', '/');
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            return new InstallResult(InstallOutcomeCode.InvalidDirectory);
        }

        InstallerLogger.Info($"Starting uninstall from '{targetDir}' (purgeData={request.PurgeUserData}).");
        progress?.Report(new InstallProgress(InstallProgressPhase.CheckingAppState, 8, CanCancel: true));

        using var updateLock = TryLockUpdates(targetDir);
        if (updateLock is null) return new InstallResult(InstallOutcomeCode.LockBusy);
        var acquired = request.AllowForceCloseOnLockBusy
            ? _lockGuard.TryTerminateRunningAppAndAcquire(TimeSpan.FromSeconds(2), targetDir)
            : _lockGuard.TryAcquire();
        if (!acquired)
        {
            InstallerLogger.Warn("Uninstall lock is busy.");
            return new InstallResult(InstallOutcomeCode.LockBusy);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Directory.Exists(targetDir))
            {
                _ = InstallTransaction.RecoverIfPending(targetDir);
            }

            progress?.Report(new InstallProgress(InstallProgressPhase.PreparingUninstall, 20, CanCancel: true));

            var manifest = ReadFileOwnership(targetDir);
            cancellationToken.ThrowIfCancellationRequested();

            progress?.Report(new InstallProgress(InstallProgressPhase.RemovingFiles, 32, CanCancel: false));

            var exePath = Path.Combine(targetDir, PayloadArchive.EntryPoint);
            if (Directory.Exists(targetDir))
            {
                var filesToDelete = new List<string>();
                if (manifest is not null && manifest.Files.Count > 0)
                {
                    foreach (var relative in manifest.Files)
                    {
                        if (!PayloadArchive.IsProtected(relative) && MatchesPreviousFile(targetDir, manifest, relative))
                        {
                            filesToDelete.Add(relative);
                        }
                    }
                }
                else if (File.Exists(exePath))
                {
                    filesToDelete.Add(PayloadArchive.EntryPoint);
                }

                var txFiles = new List<string>(filesToDelete)
                {
                    "Uninstall.exe",
                    InstallManifest.FileName,
                    InstallManifest.PortableFileName
                };

                using (var tx = InstallTransaction.Begin(targetDir, "uninstall", txFiles, CancellationToken.None))
                {
                    var total = Math.Max(1, filesToDelete.Count);
                    for (var i = 0; i < filesToDelete.Count; i++)
                    {
                        var relative = filesToDelete[i];
                        var fullPath = PayloadArchive.Contained(targetDir, relative);
                        if (File.Exists(fullPath))
                        {
                            DeleteFileWithLockDiagnostics(fullPath, request.AllowForceCloseOnLockBusy);
                        }

                        var pct = 32 + (int)((i + 1L) * 44L / total);
                        progress?.Report(new InstallProgress(InstallProgressPhase.RemovingFiles, pct, CanCancel: false));
                    }

                    TryDeleteFile(Path.Combine(targetDir, "Uninstall.exe"));
                    TryDeleteFile(InstallManifest.GetPath(targetDir));
                    var portableManifestPath = PayloadArchive.Contained(targetDir, InstallManifest.PortableFileName);
                    if (InstallManifest.TryReadPath(portableManifestPath) is not null)
                        TryDeleteFile(portableManifestPath);
                    TryDeleteFile(Path.Combine(targetDir, "unins000.exe"));
                    TryDeleteFile(Path.Combine(targetDir, "unins000.dat"));

                    tx.Commit();
                }

                PruneEmptyDirectories(targetDir);
            }

            _windows.RemoveStartMenuShortcut(exePath);
            _windows.RemoveDesktopShortcut(exePath);
            _windows.RemoveAutoStartIfOwned(exePath);
            _windows.RemoveUninstallRegistration();

            var dataPhase = request.PurgeUserData
                ? InstallProgressPhase.PurgingUserData
                : InstallProgressPhase.PreservingUserData;
            progress?.Report(new InstallProgress(dataPhase, 86, CanCancel: false));

            updateLock.Dispose();
            // Release lock before purging %LOCALAPPDATA%\TaskbarLyrics so the lock file itself can be deleted.
            _lockGuard.Release();

            if (request.PurgeUserData)
            {
                var roamingDir = request.RoamingUserDataDirectory ?? InstallEnvironment.GetUserDataRoamingDirectory();
                var localDir = request.LocalUserDataDirectory ?? InstallEnvironment.GetUserDataLocalDirectory();
                InstallEnvironment.DeleteDirectorySafely(roamingDir, forbiddenAncestorOf: targetDir);
                InstallEnvironment.DeleteDirectorySafely(localDir, forbiddenAncestorOf: targetDir);
            }

            progress?.Report(new InstallProgress(dataPhase, 100, CanCancel: false));
            InstallerLogger.Info("Uninstall completed cleanly.");
            return new InstallResult(InstallOutcomeCode.Success);
        }
        catch (OperationCanceledException)
        {
            return new InstallResult(InstallOutcomeCode.Cancelled);
        }
        catch (FileLockedException ex)
        {
            InstallerLogger.Warn($"File locked during uninstall: {ex.Message}");
            return new InstallResult(InstallOutcomeCode.LockBusy, ex.Message);
        }
        catch (Exception ex)
        {
            InstallerLogger.Error($"Uninstall failed: {ex}");
            return new InstallResult(InstallOutcomeCode.Failed, ex.Message);
        }
        finally
        {
            _lockGuard.Release();
        }
    }

    private static void MoveWithLockDiagnostics(string sourcePath, string targetPath, bool allowForceClose)
    {
        try
        {
            ClearReadOnlyIfExists(targetPath);
            File.Move(sourcePath, targetPath, overwrite: true);
        }
        catch (IOException ex) when (FileLockInspector.IsSharingViolation(ex))
        {
            HandleSharingViolation(targetPath, allowForceClose, () =>
            {
                ClearReadOnlyIfExists(targetPath);
                File.Move(sourcePath, targetPath, overwrite: true);
            });
        }
        catch (UnauthorizedAccessException) when (File.Exists(targetPath) && IsFileLocked(targetPath))
        {
            HandleSharingViolation(targetPath, allowForceClose, () =>
            {
                ClearReadOnlyIfExists(targetPath);
                File.Move(sourcePath, targetPath, overwrite: true);
            });
        }
    }

    private static bool IsFileLocked(string path)
    {
        try
        {
            using var probe = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException ex) when (FileLockInspector.IsSharingViolation(ex))
        {
            return true;
        }
        catch
        {
            return FileLockInspector.FindLockingProcesses([path]).Count > 0;
        }
    }

    private static void DeleteFileWithLockDiagnostics(string filePath, bool allowForceClose)
    {
        try
        {
            ClearReadOnlyIfExists(filePath);
            File.Delete(filePath);
        }
        catch (IOException ex) when (FileLockInspector.IsSharingViolation(ex))
        {
            HandleSharingViolation(filePath, allowForceClose, () =>
            {
                ClearReadOnlyIfExists(filePath);
                File.Delete(filePath);
            });
        }
    }

    private static void HandleSharingViolation(string lockedPath, bool allowForceClose, Action retry)
    {
        var owners = FileLockInspector.FindLockingProcesses([lockedPath]);
        if (owners.Count > 0)
        {
            var summary = string.Join(", ", owners.Select(o => $"{o.ProcessName} (PID {o.ProcessId})"));
            InstallerLogger.Warn($"File '{lockedPath}' locked by: {summary}");

            if (allowForceClose)
            {
                var terminable = owners.Where(o => o.CanTerminate).Select(o => o.ProcessId).ToArray();
                if (terminable.Length > 0)
                {
                    _ = FileLockInspector.TryGracefullyCloseProcesses(terminable, TimeSpan.FromSeconds(2));
                    FileLockInspector.ForceTerminateProcesses(terminable);
                    try
                    {
                        retry();
                        return;
                    }
                    catch (IOException)
                    {
                        // Still locked after termination attempt.
                    }
                }
            }

            throw new FileLockedException($"{Path.GetFileName(lockedPath)} ({summary})");
        }

        throw new FileLockedException(Path.GetFileName(lockedPath));
    }

    private static FileStream? TryLockUpdates(string directory)
    {
        FileStream? lease = null;
        try
        {
            lease = UpdateGuard.Acquire(directory);
            if (!UpdateGuard.Pending(directory)) return lease;
            InstallerLogger.Warn("An interrupted in-app update needs recovery before setup.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or InvalidOperationException)
        {
            InstallerLogger.Warn($"Cannot acquire update lock: {error.Message}");
        }
        lease?.Dispose();
        return null;
    }

    private static InstallManifest? ReadFileOwnership(string directory, InstallManifest? installer = null)
    {
        installer ??= InstallManifest.TryRead(directory);
        var portable = InstallManifest.TryReadPath(PayloadArchive.Contained(directory, InstallManifest.PortableFileName));
        // The portable manifest identifies files from an existing application, not a fresh destination.
        if (portable is null || !File.Exists(PayloadArchive.Contained(directory, PayloadArchive.EntryPoint))) return installer;
        if (installer is null) return portable;
        return PayloadArchive.CompareVersions(portable.Version, installer.Version) > 0 ? portable : installer;
    }

    private static bool MatchesPreviousFile(string root, InstallManifest manifest, string relative)
    {
        var target = PayloadArchive.Contained(root, relative);
        if (!File.Exists(target)) return false;
        if (manifest.FileFingerprints is null) return true; // Legacy installer explicitly recorded ownership.
        return manifest.FileFingerprints.TryGetValue(relative, out var expected) &&
            InstallManifest.Fingerprint(target) == expected;
    }

    private static long ComputeBackupSizeBytes(string targetDir, InstallManifest? manifest)
    {
        if (manifest is null || !Directory.Exists(targetDir))
        {
            return 0;
        }

        long total = 0;
        foreach (var relative in manifest.Files)
        {
            try
            {
                var path = PayloadArchive.Contained(targetDir, relative);
                if (File.Exists(path))
                {
                    total += new FileInfo(path).Length;
                }
            }
            catch
            {
                // Ignore invalid or inaccessible paths during estimation.
            }
        }

        return total;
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

    private static void CleanupStaging(string? stagingDir, string targetDir, bool createdTargetDir)
    {
        if (!string.IsNullOrEmpty(stagingDir))
        {
            TryDeleteDirectory(stagingDir);
        }

        if (createdTargetDir)
        {
            PruneEmptyDirectories(targetDir);
        }
    }

    private static void PruneEmptyDirectories(string rootDir)
    {
        if (!Directory.Exists(rootDir))
        {
            return;
        }

        try
        {
            foreach (var dir in Directory.GetDirectories(rootDir))
            {
                PruneEmptyDirectories(dir);
            }

            if (!Directory.EnumerateFileSystemEntries(rootDir).Any())
            {
                Directory.Delete(rootDir, recursive: false);
            }
        }
        catch
        {
            // Keep directories that still contain user files or cannot be removed.
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                ClearReadOnlyIfExists(path);
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                InstallEnvironment.DeleteDirectorySafely(path);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private sealed class FileLockedException(string message) : IOException(message);
}
