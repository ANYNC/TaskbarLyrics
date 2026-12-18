using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using TaskbarLyrics.Updates;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class UpdateFileOwnershipTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UpdateSkipsIdenticalFilesAndRollsBackOrCommitsOwnership(bool installed)
    {
        using var fixture = new FileFixture();
        var unchanged = FileFixture.Write(fixture.Root, "unchanged.dll", "same");
        File.SetLastWriteTimeUtc(unchanged, new DateTime(2010, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        FileFixture.Write(fixture.Root, "old/assets/stale.js", "old asset");
        FileFixture.Write(fixture.Root, "modified.js", "original content");
        FileFixture.Write(fixture.Root, "user.txt", "user data");
        FileFixture.Write(fixture.Root, "Logs/debug.txt", "log data");
        var manifest = installed ? "install-manifest.json" : ".tbl-program-files.json";
        fixture.WriteManifest(manifest, "unchanged.dll", "old/assets/stale.js", "modified.js", "Logs/debug.txt");
        FileFixture.Write(fixture.Root, "modified.js", "my custom changes");
        FileFixture.Write(fixture.Staging, "unchanged.dll", "same");
        FileFixture.Write(fixture.Staging, "new.js", "new asset");

        UpdateTransaction.Apply(fixture.Root, fixture.Transaction, fixture.Staging, ["unchanged.dll", "new.js"], "1.0.0", "1.0.1");
        var backup = Path.Combine(fixture.Transaction, "backup", "unchanged.dll");
        Assert.False(File.Exists(backup));
        Assert.Equal(2010, File.GetLastWriteTimeUtc(unchanged).Year);
        Assert.False(File.Exists(Path.Combine(fixture.Root, "old/assets/stale.js")));
        Assert.Equal("my custom changes", File.ReadAllText(Path.Combine(fixture.Root, "modified.js")));
        Assert.Equal("user data", File.ReadAllText(Path.Combine(fixture.Root, "user.txt")));
        Assert.True(File.Exists(Path.Combine(fixture.Root, "Logs/debug.txt")));

        using (var updated = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixture.Root, manifest))))
        {
            Assert.Equal("1.0.1", updated.RootElement.GetProperty("version").GetString());
            Assert.Equal(["unchanged.dll", "new.js"], updated.RootElement.GetProperty("files").EnumerateArray().Select(e => e.GetString()));
            Assert.True(updated.RootElement.GetProperty("fileFingerprints").TryGetProperty("new.js", out _));
            Assert.Equal(installed, updated.RootElement.GetProperty("desktopShortcut").GetBoolean());
        }
        UpdateTransaction.Recover(fixture.Root, fixture.Transaction);
        Assert.True(File.Exists(Path.Combine(fixture.Root, "old/assets/stale.js")));
        Assert.False(File.Exists(Path.Combine(fixture.Root, "new.js")));
        using (var recovered = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixture.Root, manifest))))
            Assert.Equal("1.0.0", recovered.RootElement.GetProperty("version").GetString());

        FileFixture.Write(fixture.Staging, "new.js", "new asset");
        UpdateTransaction.Apply(fixture.Root, fixture.Transaction + "-2", fixture.Staging,
            ["unchanged.dll", "new.js"], "1.0.0", "1.0.1");
        UpdateTransaction.Commit(fixture.Transaction + "-2");
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "old")));
    }

    [Fact]
    public void NewerPortableOwnershipRepairsAnInstallerManifestLeftByAnOlderUpdater()
    {
        using var fixture = new FileFixture();
        FileFixture.Write(fixture.Root, "keep.dll", "from old updater");
        fixture.WriteManifestVersion("install-manifest.json", "0.9.0", "keep.dll");
        FileFixture.Write(fixture.Root, "keep.dll", "current");
        FileFixture.Write(fixture.Root, "obsolete.js", "current");
        fixture.WriteManifest(".tbl-program-files.json", "keep.dll", "obsolete.js");
        FileFixture.Write(fixture.Staging, "keep.dll", "new");

        UpdateTransaction.Apply(fixture.Root + Path.DirectorySeparatorChar, fixture.Transaction, fixture.Staging,
            ["keep.dll"], "1.0.0", "1.0.1");
        Assert.Equal("new", File.ReadAllText(Path.Combine(fixture.Root, "keep.dll")));
        Assert.False(File.Exists(Path.Combine(fixture.Root, "obsolete.js")));
        UpdateTransaction.Recover(fixture.Root, fixture.Transaction);
        Assert.Equal("current", File.ReadAllText(Path.Combine(fixture.Root, "keep.dll")));
        Assert.Equal("current", File.ReadAllText(Path.Combine(fixture.Root, "obsolete.js")));
    }

    [Fact]
    public void ChangedOriginalOrUserCollisionBlocksFileReplacement()
    {
        using var fixture = new FileFixture();
        FileFixture.Write(fixture.Root, "owned.dll", "old");
        fixture.WriteManifest(".tbl-program-files.json", "owned.dll");
        FileFixture.Write(fixture.Staging, "owned.dll", "new");
        var plan = UpdateTransaction.Prepare(fixture.Root, fixture.Transaction, fixture.Staging, ["owned.dll"], "1.0.0", "1.0.1");

        FileFixture.Write(fixture.Root, "owned.dll", "local change");
        Assert.Throws<IOException>(() => UpdateTransaction.Apply(plan));
        Assert.Throws<IOException>(() => UpdateTransaction.Prepare(fixture.Root, fixture.Transaction, fixture.Staging,
            ["owned.dll"], "1.0.0", "1.0.1"));
        Assert.Equal("local change", File.ReadAllText(Path.Combine(fixture.Root, "owned.dll")));

        FileFixture.Write(fixture.Root, "user.dll", "user data");
        FileFixture.Write(fixture.Staging, "user.dll", "shipped");
        Assert.Throws<IOException>(() => UpdateTransaction.Prepare(fixture.Root, fixture.Transaction, fixture.Staging,
            ["user.dll"], "1.0.0", "1.0.1"));
        Assert.Equal("user data", File.ReadAllText(Path.Combine(fixture.Root, "user.dll")));
    }

    private sealed class FileFixture : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "TaskbarLyrics-ownership-tests", Guid.NewGuid().ToString("N"));
        public string Root => Path.Combine(_directory, "app");
        public string Staging => Path.Combine(_directory, "staging");
        public string Transaction => Path.Combine(_directory, "transaction");

        public static string Write(string directory, string relative, string value)
        {
            var file = Path.Combine(directory, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, value);
            return file;
        }

        public void WriteManifest(string name, params string[] files) => WriteManifestVersion(name, "1.0.0", files);

        public void WriteManifestVersion(string name, string version, params string[] files)
        {
            var metadata = files.ToDictionary(path => path, path =>
            {
                var bytes = File.ReadAllBytes(Path.Combine(Root, path));
                return $"{bytes.Length}:{Convert.ToHexString(SHA256.HashData(bytes))}";
            });
            Write(Root, name, JsonSerializer.Serialize(new
            {
                formatVersion = 1,
                version,
                files,
                desktopShortcut = name == "install-manifest.json",
                fileFingerprints = metadata
            }));
        }

        public void Dispose() => Directory.Delete(_directory, true);
    }
}
