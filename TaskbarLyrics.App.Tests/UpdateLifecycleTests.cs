using System.IO;
using System.IO.Compression;
using System.Text;
using TaskbarLyrics.Updates;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class UpdateLifecycleTests
{
    [Theory]
    [InlineData("prepared\n", true)]
    [InlineData("prepared", false)]
    [InlineData("rejected\n", false)]
    public async Task ExitRequiresCompletePreparation(string reply, bool approved)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(reply));
        var error = await Record.ExceptionAsync(() => UpdateChannel.WaitUntilPreparedAsync(stream, CancellationToken.None));
        Assert.Equal(approved, error is null);
    }

    [Fact]
    public async Task SpaceFailureDoesNotApproveExit()
    {
        using var stream = new MemoryStream("no-space\n"u8.ToArray());
        var failure = await Assert.ThrowsAsync<IOException>(() => UpdateChannel.WaitUntilPreparedAsync(stream, CancellationToken.None));
        Assert.Equal("InsufficientSpace", AppUpdateService.DownloadErrorCode(failure));
    }

    [Fact]
    public async Task WrongSessionCannotConfirmStartup()
    {
        using var stream = new MemoryStream();
        await UpdateChannel.SendAsync(stream, "ready:sessionA:2.0.0", CancellationToken.None);
        stream.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            UpdateChannel.ExpectAsync(stream, "ready:sessionB:2.0.0", CancellationToken.None));
    }

    [Fact]
    public void StartupChecksVersionSessionRootAndPhase()
    {
        var root = Path.Combine(Path.GetTempPath(), "TaskbarLyrics-startup-test-" + Guid.NewGuid().ToString("N"));
        var session = Guid.NewGuid().ToString("N");
        var directory = UpdateGuard.GetTransactionRoot(root);
        try
        {
            var transaction = Path.Combine(directory, session);
            var journal = new UpdateTransaction.Journal
            {
                SchemaVersion = 2,
                Root = root,
                TransactionId = session,
                TargetVersion = "2.0.0",
                Phase = "Installed"
            };
            UpdateTransaction.Save(transaction, journal);
            Assert.True(UpdateGuard.Pending(root));
            Assert.True(UpdateStartup.HasPhase(root, session, "2.0.0", "Installed"));
            Assert.False(UpdateStartup.HasPhase(root, session, "1.0.0", "Installed"));
            Assert.False(UpdateStartup.HasPhase(root, session, "2.0.0", "Committed"));
            Assert.False(UpdateStartup.HasPhase(root, "../", "2.0.0", "Installed"));
            journal.Phase = "Committed";
            UpdateTransaction.Save(transaction, journal);
            Assert.True(UpdateStartup.HasPhase(root, session, "2.0.0", "Committed"));
            Assert.False(UpdateGuard.Pending(root));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void MissingBackupBlocksRecoveryBeforeRemovingAnyInstalledFiles()
    {
        var directory = Directory.CreateTempSubdirectory("TaskbarLyrics-backup-");
        try
        {
            var root = directory.CreateSubdirectory("app").FullName;
            var session = Guid.NewGuid().ToString("N");
            var transaction = Path.Combine(directory.FullName, session);
            var target = Path.Combine(root, UpdatePackage.EntryPoint);
            File.WriteAllText(target, "new");
            UpdateTransaction.Save(transaction, new UpdateTransaction.Journal
            {
                SchemaVersion = 2,
                Root = root,
                TransactionId = session,
                Phase = "Installed",
                BackedUp = [UpdatePackage.EntryPoint],
                Installed = [UpdatePackage.EntryPoint]
            });

            Assert.Throws<InvalidDataException>(() => UpdateTransaction.Recover(root, transaction));
            Assert.Equal("new", File.ReadAllText(target));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task PackagedOwnershipIsNeverInstalledAsTrustedMetadata()
    {
        var directory = Directory.CreateTempSubdirectory("TaskbarLyrics-manifest-");
        try
        {
            var zip = Path.Combine(directory.FullName, "package.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                foreach (var name in new[] { UpdatePackage.EntryPoint, UpdatePackage.SettingsPage, ".tbl-program-files.json" })
                {
                    using var writer = new StreamWriter(archive.CreateEntry("TaskbarLyrics-2.0.0/" + name).Open());
                    writer.Write("fixture");
                }
            }
            var target = Path.Combine(directory.FullName, "stage");
            var files = await UpdatePackage.ExtractAsync(zip, "2.0.0", target);
            Assert.Equal(2, files.Count);
            Assert.False(File.Exists(Path.Combine(target, ".tbl-program-files.json")));
        }
        finally { directory.Delete(true); }
    }
}
