using TaskbarLyrics.Installer.Core;
using Xunit;

namespace TaskbarLyrics.Installer.Tests;

public sealed class InstallArgumentsAndEnvironmentTests
{
    [Fact]
    public void ParseSupportsSilentInstallAndLegacyDirectorySwitches()
    {
        var args = InstallArguments.Parse(
            ["/VERYSILENT", "/DIR=\"D:\\My Apps\\TaskbarLyrics\"", "--no-start-menu", "--desktop-shortcut", "--auto-start", "--no-launch"]);

        Assert.Equal(InstallerCommand.Run, args.Command);
        Assert.True(args.Silent);
        Assert.Equal(@"D:\My Apps\TaskbarLyrics", args.InstallDirectory);
        Assert.False(args.CreateStartMenuShortcut);
        Assert.True(args.CreateDesktopShortcut);
        Assert.True(args.EnableAutoStart);
        Assert.True(args.NoLaunch);
    }

    [Fact]
    public void ParseSupportsNsisStyleSlashDAndUninstallFlags()
    {
        var args = InstallArguments.Parse(["/S", "--uninstall", "--purge-data", "/D=E:\\Tools\\TaskbarLyrics", "--log", "C:\\Logs\\setup.log"]);

        Assert.True(args.Silent);
        Assert.True(args.Uninstall);
        Assert.True(args.PurgeUserData);
        Assert.Equal(@"E:\Tools\TaskbarLyrics", args.InstallDirectory);
        Assert.Equal(@"C:\Logs\setup.log", args.LogPath);
    }

    [Fact]
    public void ParseSupportsPackAndVerifyCommands()
    {
        var pack = InstallArguments.Parse(["--pack", "--zip", "a.zip", "--version", "1.8.0", "--output", "Setup.exe"]);
        Assert.Equal(InstallerCommand.Pack, pack.Command);
        Assert.Equal("a.zip", pack.PackZipPath);
        Assert.Equal("1.8.0", pack.ExpectedVersion);
        Assert.Equal("Setup.exe", pack.PackOutputPath);

        var verify = InstallArguments.Parse(["--verify-setup", "Setup.exe", "--version", "1.8.0"]);
        Assert.Equal(InstallerCommand.VerifySetup, verify.Command);
        Assert.Equal("Setup.exe", verify.VerifySetupPath);
        Assert.Equal("1.8.0", verify.ExpectedVersion);
    }

    [Theory]
    [InlineData(@"D:\Apps", @"D:\Apps\TaskbarLyrics")]
    [InlineData(@"D:\Apps\TaskbarLyrics", @"D:\Apps\TaskbarLyrics")]
    [InlineData(@"D:\Apps\TaskbarLyrics\TaskbarLyrics", @"D:\Apps\TaskbarLyrics")]
    [InlineData(@"E:\", @"E:\TaskbarLyrics")]
    public void NormalizeSelectedFolderAppendsWithoutDoubleNesting(string input, string expected)
    {
        Assert.Equal(expected, InstallEnvironment.NormalizeSelectedFolder(input));
    }

    [Fact]
    public void GetDefaultInstallDirectoryPrefersDriveDAndFallsBackToLocalAppData()
    {
        Assert.Equal(@"D:\Program Files\TaskbarLyrics", InstallEnvironment.GetDefaultInstallDirectory(_ => true));
        var fallback = InstallEnvironment.GetDefaultInstallDirectory(_ => false);
        Assert.EndsWith(@"Programs\TaskbarLyrics", fallback, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateInstallDirectoryRejectsInvalidAndLowSpacePaths()
    {
        Assert.Equal(
            DirectoryValidationCode.InvalidPath,
            InstallEnvironment.ValidateInstallDirectory("relative\\dir", 1024, _ => 10_000).Code);

        Assert.Equal(
            DirectoryValidationCode.InvalidPath,
            InstallEnvironment.ValidateInstallDirectory(@"D:\bad*name\TaskbarLyrics", 1024, _ => 10_000).Code);

        Assert.Equal(
            DirectoryValidationCode.InvalidPath,
            InstallEnvironment.ValidateInstallDirectory(@"D:\CON\TaskbarLyrics", 1024, _ => 10_000).Code);

        Assert.Equal(
            DirectoryValidationCode.InsufficientSpace,
            InstallEnvironment.ValidateInstallDirectory(@"D:\Apps\TaskbarLyrics", 84_000_000, _ => 10_000_000).Code);

        Assert.Equal(
            DirectoryValidationCode.Valid,
            InstallEnvironment.ValidateInstallDirectory(@"D:\Apps\TaskbarLyrics", 84_000_000, _ => 500_000_000, _ => true).Code);

        Assert.Equal(
            DirectoryValidationCode.NotWritable,
            InstallEnvironment.ValidateInstallDirectory(@"D:\Apps\TaskbarLyrics", 84_000_000, _ => 500_000_000, _ => false).Code);
    }

    [Fact]
    public void ValidateInstallDirectoryBlocksDangerousSystemFolders()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Assert.Equal(DirectoryValidationCode.InvalidPath, InstallEnvironment.ValidateInstallDirectory(windows, 1024, _ => 10_000).Code);
        Assert.Equal(DirectoryValidationCode.InvalidPath, InstallEnvironment.ValidateInstallDirectory(Path.Combine(windows, "System32"), 1024, _ => 10_000).Code);
        Assert.Equal(DirectoryValidationCode.InvalidPath, InstallEnvironment.ValidateInstallDirectory(desktop, 1024, _ => 10_000).Code);
        Assert.Equal(DirectoryValidationCode.InvalidPath, InstallEnvironment.ValidateInstallDirectory(profile, 1024, _ => 10_000).Code);
    }

    [Fact]
    public void DeleteDirectorySafelyRemovesReadOnlyFilesAndProtectsAncestors()
    {
        var root = Path.Combine(Path.GetTempPath(), "tbl-safe-del-" + Guid.NewGuid().ToString("N"));
        var child = Path.Combine(root, "nested");
        Directory.CreateDirectory(child);
        var readOnlyFile = Path.Combine(child, "ro.txt");
        File.WriteAllText(readOnlyFile, "readonly");
        File.SetAttributes(readOnlyFile, FileAttributes.ReadOnly);

        try
        {
            // Refuses deleting an ancestor of the install directory
            Assert.Throws<InvalidOperationException>(() =>
                InstallEnvironment.DeleteDirectorySafely(root, forbiddenAncestorOf: child));

            // Safely deletes read-only tree when not protected
            InstallEnvironment.DeleteDirectorySafely(root);
            Assert.False(Directory.Exists(root));
        }
        finally
        {
            if (File.Exists(readOnlyFile))
            {
                File.SetAttributes(readOnlyFile, FileAttributes.Normal);
            }

            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void InstallerInstanceGuardEnforcesSingleInstancePerMutexName()
    {
        var mutexName = @"Local\TaskbarLyrics.Installer.Test." + Guid.NewGuid().ToString("N");
        using (var first = InstallerInstanceGuard.TryAcquire(mutexName))
        {
            Assert.True(first.IsPrimaryInstance);
            using var second = InstallerInstanceGuard.TryAcquire(mutexName);
            Assert.False(second.IsPrimaryInstance);
        }

        using var afterRelease = InstallerInstanceGuard.TryAcquire(mutexName);
        Assert.True(afterRelease.IsPrimaryInstance);
    }

    [Fact]
    public void InstallerLoggerWritesTimestampedEntriesToExplicitFile()
    {
        var logFile = Path.Combine(Path.GetTempPath(), $"tbl-log-test-{Guid.NewGuid():N}.log");
        try
        {
            InstallerLogger.Initialize(logFile);
            InstallerLogger.Info("test-entry-123");
            Assert.True(File.Exists(logFile));
            var content = File.ReadAllText(logFile);
            Assert.Contains("test-entry-123", content, StringComparison.Ordinal);
        }
        finally
        {
            if (File.Exists(logFile))
            {
                File.Delete(logFile);
            }
        }
    }

    [Theory]
    [InlineData("\"D:\\Program Files\\TaskbarLyrics\\TaskbarLyrics.exe\"", true)]
    [InlineData("\"C:\\Users\\a\\AppData\\Local\\Programs\\TaskbarLyrics\\TaskbarLyrics.App.exe\"", true)]
    [InlineData("\"D:\\Other\\App.exe\"", false)]
    [InlineData("D:\\Program Files\\TaskbarLyrics\\TaskbarLyrics.exe", false)]
    [InlineData("\"D:\\Program Files\\TaskbarLyrics\\TaskbarLyrics.exe\" --arg", false)]
    public void IsTaskbarLyricsStartupCommandMatchesStrictAppFormat(string command, bool expected)
    {
        Assert.Equal(expected, WindowsIntegration.IsTaskbarLyricsStartupCommand(command));
    }

    [Theory]
    [InlineData("zh-CN", "ZhCn")]
    [InlineData("zh-SG", "ZhCn")]
    [InlineData("zh-TW", "ZhTw")]
    [InlineData("zh-HK", "ZhTw")]
    [InlineData("en-US", "En")]
    [InlineData("ja-JP", "En")]
    public void DetectLanguageMapsLocaleTagsAccurately(string tag, string expectedName)
    {
        Assert.Equal(expectedName, InstallerStrings.DetectLanguage(tag).ToString());
    }
}
