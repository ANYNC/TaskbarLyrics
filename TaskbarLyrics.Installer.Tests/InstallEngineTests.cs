using System.IO.Compression;
using TaskbarLyrics.Installer.Core;
using Xunit;

namespace TaskbarLyrics.Installer.Tests;

public sealed class InstallEngineTests : IDisposable
{
    private readonly string _root;

    public InstallEngineTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "tbl-engine-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup failure.
        }
    }

    [Fact]
    public async Task FreshInstallExtractsFilesWritesManifestAndStrippedUninstaller()
    {
        var (setupPath, meta) = CreateSetup("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = "exe-v176",
            ["Web/Settings/settings.html"] = "<html>1.7.6</html>",
            ["Assets/AppIcon/TaskbarLyrics.svg"] = "<svg/>"
        });

        var installDir = Path.Combine(_root, "InstallTarget");
        var lockPath = Path.Combine(_root, "TaskbarLyrics.lock");
        using var lockGuard = new InstallLockGuard(lockPath);
        var windows = new FakeWindowsIntegration();
        var engine = new InstallEngine(lockGuard, windows);
        var reported = new List<InstallProgress>();
        var progress = new SynchronousProgress(reported);

        var result = await engine.InstallOrUpgradeAsync(
            new InstallRequest(
                setupPath,
                meta,
                installDir,
                InstallOperationMode.Install,
                CreateStartMenuShortcut: true,
                CreateDesktopShortcut: true,
                EnableAutoStart: true,
                AllowForceCloseOnLockBusy: false),
            progress,
            CancellationToken.None);

        Assert.Equal(InstallOutcomeCode.Success, result.Code);
        Assert.True(File.Exists(Path.Combine(installDir, "TaskbarLyrics.exe")));
        Assert.True(File.Exists(Path.Combine(installDir, "Web", "Settings", "settings.html")));
        Assert.True(File.Exists(Path.Combine(installDir, "Uninstall.exe")));
        Assert.False(PayloadArchive.TryReadMetadata(Path.Combine(installDir, "Uninstall.exe"), out _));

        var manifest = InstallManifest.TryRead(installDir);
        Assert.NotNull(manifest);
        Assert.Equal("1.7.6", manifest!.Version);
        Assert.True(manifest.StartMenuShortcut);
        Assert.True(manifest.DesktopShortcut);
        Assert.Contains("TaskbarLyrics.exe", manifest.Files);

        Assert.True(windows.StartMenuCreated);
        Assert.True(windows.DesktopCreated);
        Assert.True(windows.AutoStartSynced);
        Assert.True(windows.AutoStartRequestedEnable);
        Assert.Equal("1.7.6", windows.RegisteredVersion);
        Assert.Contains(reported, p => p.CanCancel);
        Assert.Contains(reported, p => !p.CanCancel && p.Percent >= 72);
        Assert.False(lockGuard.IsHeld);
    }

    [Fact]
    public async Task UpgradeRemovesObsoleteFilesLegacyInnoArtifactsAndPreservesUserFiles()
    {
        var installDir = Path.Combine(_root, "UpgradeTarget");
        Directory.CreateDirectory(Path.Combine(installDir, "Logs"));
        File.WriteAllText(Path.Combine(installDir, "old-removed.dll"), "obsolete");
        File.WriteAllText(Path.Combine(installDir, "user-note.txt"), "keep-me");
        File.WriteAllText(Path.Combine(installDir, "Logs", "session.log"), "keep-log");
        File.WriteAllText(Path.Combine(installDir, "unins000.exe"), "legacy-inno");
        File.WriteAllText(Path.Combine(installDir, "unins000.dat"), "legacy-inno");

        InstallManifest.Write(installDir, new InstallManifest
        {
            Version = "1.7.5",
            Files = ["TaskbarLyrics.exe", "Web/Settings/settings.html", "old-removed.dll"],
            StartMenuShortcut = true,
            DesktopShortcut = false
        });

        var (setupPath, meta) = CreateSetup("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = "exe-v176",
            ["Web/Settings/settings.html"] = "<html>1.7.6</html>"
        });

        using var lockGuard = new InstallLockGuard(Path.Combine(_root, "lock"));
        var windows = new FakeWindowsIntegration();
        var engine = new InstallEngine(lockGuard, windows);

        var result = await engine.InstallOrUpgradeAsync(
            new InstallRequest(
                setupPath,
                meta,
                installDir,
                InstallOperationMode.Upgrade,
                CreateStartMenuShortcut: false,
                CreateDesktopShortcut: true,
                EnableAutoStart: true,
                AllowForceCloseOnLockBusy: false),
            progress: null,
            CancellationToken.None);

        Assert.Equal(InstallOutcomeCode.Success, result.Code);
        Assert.False(File.Exists(Path.Combine(installDir, "old-removed.dll")));
        Assert.False(File.Exists(Path.Combine(installDir, "unins000.exe")));
        Assert.False(File.Exists(Path.Combine(installDir, "unins000.dat")));
        Assert.True(File.Exists(Path.Combine(installDir, "user-note.txt")));
        Assert.True(File.Exists(Path.Combine(installDir, "Logs", "session.log")));

        // Upgrade preserves previous manifest shortcut preferences (StartMenu=true, Desktop=false)
        Assert.True(windows.StartMenuCreated);
        Assert.False(windows.DesktopCreated);
        Assert.True(windows.AutoStartIsUpgrade);
    }

    [Fact]
    public async Task InstallBlocksDowngradeWhenManifestHasNewerVersion()
    {
        var installDir = Path.Combine(_root, "NewerTarget");
        Directory.CreateDirectory(installDir);
        InstallManifest.Write(installDir, new InstallManifest
        {
            Version = "2.0.0",
            Files = ["TaskbarLyrics.exe"]
        });

        var (setupPath, meta) = CreateSetup("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = "exe-v176",
            ["Web/Settings/settings.html"] = "<html/>"
        });

        using var lockGuard = new InstallLockGuard(Path.Combine(_root, "lock"));
        var engine = new InstallEngine(lockGuard, new FakeWindowsIntegration());

        var result = await engine.InstallOrUpgradeAsync(
            new InstallRequest(setupPath, meta, installDir, InstallOperationMode.Upgrade, true, false, false, false),
            progress: null,
            CancellationToken.None);

        Assert.Equal(InstallOutcomeCode.NewerVersionInstalled, result.Code);
    }

    [Fact]
    public async Task InstallReturnsLockBusyWhenLockAlreadyHeld()
    {
        var lockPath = Path.Combine(_root, "busy.lock");
        using var externalLock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        var (setupPath, meta) = CreateSetup("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = "exe",
            ["Web/Settings/settings.html"] = "<html/>"
        });

        using var lockGuard = new InstallLockGuard(lockPath);
        var engine = new InstallEngine(lockGuard, new FakeWindowsIntegration());

        var result = await engine.InstallOrUpgradeAsync(
            new InstallRequest(setupPath, meta, Path.Combine(_root, "Target"), InstallOperationMode.Install, true, false, false, AllowForceCloseOnLockBusy: false),
            progress: null,
            CancellationToken.None);

        Assert.Equal(InstallOutcomeCode.LockBusy, result.Code);
    }

    [Fact]
    public async Task CancelledInstallCleansStagingAndLeavesTargetClean()
    {
        var (setupPath, meta) = CreateSetup("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = new string('A', 4096),
            ["Web/Settings/settings.html"] = "<html/>"
        });

        var installDir = Path.Combine(_root, "CancelledTarget");
        using var lockGuard = new InstallLockGuard(Path.Combine(_root, "lock"));
        var engine = new InstallEngine(lockGuard, new FakeWindowsIntegration());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await engine.InstallOrUpgradeAsync(
            new InstallRequest(setupPath, meta, installDir, InstallOperationMode.Install, true, true, false, false),
            progress: null,
            cts.Token);

        Assert.Equal(InstallOutcomeCode.Cancelled, result.Code);
        Assert.False(File.Exists(Path.Combine(installDir, "TaskbarLyrics.exe")));
        Assert.False(Directory.Exists(installDir));
    }

    [Fact]
    public async Task UninstallRemovesManifestFilesPreservesExtraFilesAndHonorsPurgeData()
    {
        var (setupPath, meta) = CreateSetup("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = "exe",
            ["Web/Settings/settings.html"] = "<html/>"
        });

        var installDir = Path.Combine(_root, "UninstallTarget");
        var roamingDir = Path.Combine(_root, "RoamingData");
        var localDir = Path.Combine(_root, "LocalData");
        Directory.CreateDirectory(roamingDir);
        Directory.CreateDirectory(localDir);
        File.WriteAllText(Path.Combine(roamingDir, "settings.json"), "{}");
        File.WriteAllText(Path.Combine(localDir, "cache.db"), "cache");

        using var lockGuard = new InstallLockGuard(Path.Combine(_root, "uninstall.lock"));
        var windows = new FakeWindowsIntegration();
        var engine = new InstallEngine(lockGuard, windows);

        var installResult = await engine.InstallOrUpgradeAsync(
            new InstallRequest(setupPath, meta, installDir, InstallOperationMode.Install, true, true, false, false),
            progress: null,
            CancellationToken.None);
        Assert.Equal(InstallOutcomeCode.Success, installResult.Code);

        // User adds an extra file inside installDir
        var extraFile = Path.Combine(installDir, "custom-user-file.txt");
        File.WriteAllText(extraFile, "do not delete");

        // Uninstall with PurgeUserData = true
        var uninstallResult = await engine.UninstallAsync(
            new UninstallRequest(installDir, PurgeUserData: true, AllowForceCloseOnLockBusy: false, roamingDir, localDir),
            progress: null,
            CancellationToken.None);

        Assert.Equal(InstallOutcomeCode.Success, uninstallResult.Code);
        Assert.False(File.Exists(Path.Combine(installDir, "TaskbarLyrics.exe")));
        Assert.False(File.Exists(Path.Combine(installDir, "Uninstall.exe")));
        Assert.False(File.Exists(InstallManifest.GetPath(installDir)));
        Assert.True(File.Exists(extraFile));
        Assert.False(Directory.Exists(roamingDir));
        Assert.False(Directory.Exists(localDir));
        Assert.True(windows.StartMenuRemoved);
        Assert.True(windows.DesktopRemoved);
        Assert.True(windows.AutoStartRemoved);
        Assert.True(windows.UninstallRegistryRemoved);
    }

    [Fact]
    public async Task UpgradeRespectsUserDeletedDesktopShortcutWhileReinstallRestoresIt()
    {
        var installDir = Path.Combine(_root, "ShortcutPolicyTarget");
        Directory.CreateDirectory(installDir);
        InstallManifest.Write(installDir, new InstallManifest
        {
            Version = "1.7.5",
            Files = ["TaskbarLyrics.exe", "Web/Settings/settings.html"],
            StartMenuShortcut = true,
            DesktopShortcut = true
        });

        var (setupPath, meta) = CreateSetup("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = "exe-v176",
            ["Web/Settings/settings.html"] = "<html/>"
        });

        using var lockGuard = new InstallLockGuard(Path.Combine(_root, "lock-sc"));
        var windows = new FakeWindowsIntegration { DesktopShortcutPresent = false };
        var engine = new InstallEngine(lockGuard, windows);

        // Upgrade when user deleted desktop shortcut -> do not recreate it
        var upgradeResult = await engine.InstallOrUpgradeAsync(
            new InstallRequest(setupPath, meta, installDir, InstallOperationMode.Upgrade, true, true, false, false),
            progress: null,
            CancellationToken.None);
        Assert.Equal(InstallOutcomeCode.Success, upgradeResult.Code);
        Assert.True(windows.StartMenuCreated);
        Assert.False(windows.DesktopCreated);
        Assert.False(InstallManifest.TryRead(installDir)!.DesktopShortcut);

        // Reinstall with manifest DesktopShortcut=true restores it even if missing
        InstallManifest.Write(installDir, new InstallManifest
        {
            Version = "1.7.6",
            Files = ["TaskbarLyrics.exe", "Web/Settings/settings.html"],
            StartMenuShortcut = true,
            DesktopShortcut = true
        });
        var windows2 = new FakeWindowsIntegration { DesktopShortcutPresent = false };
        var engine2 = new InstallEngine(lockGuard, windows2);
        var reinstallResult = await engine2.InstallOrUpgradeAsync(
            new InstallRequest(setupPath, meta, installDir, InstallOperationMode.Reinstall, true, true, false, false),
            progress: null,
            CancellationToken.None);
        Assert.Equal(InstallOutcomeCode.Success, reinstallResult.Code);
        Assert.True(windows2.DesktopCreated);
    }

    [Fact]
    public async Task FreshInstallRejectsOccupiedDirectoryWithConflictingUnmanagedFile()
    {
        var installDir = Path.Combine(_root, "OccupiedTarget");
        Directory.CreateDirectory(Path.Combine(installDir, "Web", "Settings"));
        var foreignFile = Path.Combine(installDir, "Web", "Settings", "settings.html");
        File.WriteAllText(foreignFile, "unrelated-user-file");

        var (setupPath, meta) = CreateSetup("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = "exe",
            ["Web/Settings/settings.html"] = "<html>new</html>"
        });

        using var lockGuard = new InstallLockGuard(Path.Combine(_root, "lock-occ"));
        var engine = new InstallEngine(lockGuard, new FakeWindowsIntegration());

        var result = await engine.InstallOrUpgradeAsync(
            new InstallRequest(setupPath, meta, installDir, InstallOperationMode.Install, true, true, false, false),
            progress: null,
            CancellationToken.None);

        Assert.Equal(InstallOutcomeCode.DirectoryOccupied, result.Code);
        Assert.Equal("unrelated-user-file", File.ReadAllText(foreignFile));
    }

    [Fact]
    public void InterruptedTransactionRecoversOriginalFilesAndDeletesPartialAdds()
    {
        var installDir = Path.Combine(_root, "CrashRecoveryTarget");
        Directory.CreateDirectory(installDir);
        var oldExe = Path.Combine(installDir, "TaskbarLyrics.exe");
        var addedFile = Path.Combine(installDir, "new-v2.dll");
        File.WriteAllText(oldExe, "original-v175");

        // Simulate crash: transaction prepared, files mutated, then process died before Commit()
        var tx = InstallTransaction.Begin(installDir, "install", ["TaskbarLyrics.exe", "new-v2.dll"], CancellationToken.None);
        File.WriteAllText(oldExe, "corrupted-half-v176");
        File.WriteAllText(addedFile, "partial-new-file");
        // Intentionally do NOT call tx.Commit() or tx.Dispose() -> simulate abrupt crash
        _ = tx;

        var recovered = InstallTransaction.RecoverIfPending(installDir);
        Assert.True(recovered);
        Assert.Equal("original-v175", File.ReadAllText(oldExe));
        Assert.False(File.Exists(addedFile));
        Assert.False(Directory.Exists(Path.Combine(installDir, InstallTransaction.TransactionDirectoryName)));
    }

    [Fact]
    public async Task UpgradeRollsBackAllFilesWhenTargetFileIsLockedMidApply()
    {
        var installDir = Path.Combine(_root, "LockedUpgradeTarget");
        Directory.CreateDirectory(Path.Combine(installDir, "Web", "Settings"));
        var exePath = Path.Combine(installDir, "TaskbarLyrics.exe");
        var htmlPath = Path.Combine(installDir, "Web", "Settings", "settings.html");
        File.WriteAllText(exePath, "old-v175-exe");
        File.WriteAllText(htmlPath, "old-v175-html");
        InstallManifest.Write(installDir, new InstallManifest
        {
            Version = "1.7.5",
            Files = ["TaskbarLyrics.exe", "Web/Settings/settings.html"],
            StartMenuShortcut = true
        });

        var (setupPath, meta) = CreateSetup("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = "new-v176-exe",
            ["Web/Settings/settings.html"] = "new-v176-html"
        });

        using var lockGuard = new InstallLockGuard(Path.Combine(_root, "lock-rollback"));
        var engine = new InstallEngine(lockGuard, new FakeWindowsIntegration());

        // Hold an exclusive share lock on settings.html so moving over it throws a sharing violation AFTER TaskbarLyrics.exe was replaced
        using (var locker = new FileStream(htmlPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            var result = await engine.InstallOrUpgradeAsync(
                new InstallRequest(setupPath, meta, installDir, InstallOperationMode.Upgrade, true, false, false, AllowForceCloseOnLockBusy: false),
                progress: null,
                CancellationToken.None);

            Assert.Equal(InstallOutcomeCode.LockBusy, result.Code);
        }

        // Verify transaction rolled back TaskbarLyrics.exe to the intact v1.7.5 binary
        Assert.Equal("old-v175-exe", File.ReadAllText(exePath));
        Assert.Equal("old-v175-html", File.ReadAllText(htmlPath));
    }

    [Fact]
    public async Task UninstallRollsBackAndReportsLockBusyWhenManagedFileIsLocked()
    {
        var installDir = Path.Combine(_root, "LockedUninstallTarget");
        Directory.CreateDirectory(Path.Combine(installDir, "Web", "Settings"));
        var exePath = Path.Combine(installDir, "TaskbarLyrics.exe");
        var htmlPath = Path.Combine(installDir, "Web", "Settings", "settings.html");
        File.WriteAllText(exePath, "exe-v176");
        File.WriteAllText(htmlPath, "html-v176");
        InstallManifest.Write(installDir, new InstallManifest
        {
            Version = "1.7.6",
            Files = ["TaskbarLyrics.exe", "Web/Settings/settings.html"]
        });

        using var lockGuard = new InstallLockGuard(Path.Combine(_root, "lock-uninst"));
        var engine = new InstallEngine(lockGuard, new FakeWindowsIntegration());

        using (var locker = new FileStream(htmlPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            var result = await engine.UninstallAsync(
                new UninstallRequest(installDir, PurgeUserData: false, AllowForceCloseOnLockBusy: false),
                progress: null,
                CancellationToken.None);

            Assert.Equal(InstallOutcomeCode.LockBusy, result.Code);
        }

        // TaskbarLyrics.exe must be restored by transaction rollback since uninstall did not commit
        Assert.True(File.Exists(exePath));
        Assert.True(File.Exists(htmlPath));
    }

    private (string SetupPath, PayloadMetadata Metadata) CreateSetup(string version, Dictionary<string, string> files)
    {
        var stubPath = Path.Combine(_root, $"stub-{Guid.NewGuid():N}.exe");
        File.WriteAllBytes(stubPath, new byte[512]);

        var zipPath = Path.Combine(_root, $"release-{Guid.NewGuid():N}.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var prefix = $"TaskbarLyrics-{version}/";
            foreach (var (rel, content) in files)
            {
                var entry = archive.CreateEntry(prefix + rel);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(content);
            }
        }

        var setupPath = Path.Combine(_root, $"Setup-{Guid.NewGuid():N}.exe");
        var meta = PayloadArchive.Pack(stubPath, zipPath, version, setupPath);
        return (setupPath, meta);
    }

    private sealed class SynchronousProgress(List<InstallProgress> target) : IProgress<InstallProgress>
    {
        public void Report(InstallProgress value) => target.Add(value);
    }

    private sealed class FakeWindowsIntegration : IWindowsIntegration
    {
        public bool StartMenuCreated { get; private set; }
        public bool StartMenuRemoved { get; private set; }
        public bool DesktopCreated { get; private set; }
        public bool DesktopRemoved { get; private set; }
        public bool AutoStartSynced { get; private set; }
        public bool AutoStartIsUpgrade { get; private set; }
        public bool AutoStartRequestedEnable { get; private set; }
        public bool AutoStartRemoved { get; private set; }
        public string? RegisteredVersion { get; private set; }
        public bool UninstallRegistryRemoved { get; private set; }
        public bool WebView2Installed { get; set; } = true;
        public bool DesktopShortcutPresent { get; set; }

        public void CreateStartMenuShortcut(string targetExePath, string workingDirectory) => StartMenuCreated = true;
        public void RemoveStartMenuShortcut(string expectedTargetExePath) => StartMenuRemoved = true;
        public void CreateDesktopShortcut(string targetExePath, string workingDirectory) => DesktopCreated = true;
        public void RemoveDesktopShortcut(string expectedTargetExePath) => DesktopRemoved = true;
        public bool DesktopShortcutExistsAndTargets(string expectedTargetExePath) => DesktopShortcutPresent;

        public void SyncAutoStart(string targetExePath, bool isUpgrade, bool requestedEnable)
        {
            AutoStartSynced = true;
            AutoStartIsUpgrade = isUpgrade;
            AutoStartRequestedEnable = requestedEnable;
        }

        public void RemoveAutoStartIfOwned(string targetExePath) => AutoStartRemoved = true;

        public void WriteUninstallRegistration(string installDirectory, string version, long estimatedBytes) =>
            RegisteredVersion = version;

        public void RemoveUninstallRegistration() => UninstallRegistryRemoved = true;
        public bool IsWebView2Installed() => WebView2Installed;
        public void LaunchApplication(string targetExePath) { }
        public void OpenUrl(string url) { }
        public void ScheduleTempSelfDelete(string tempExePath) { }
    }
}
