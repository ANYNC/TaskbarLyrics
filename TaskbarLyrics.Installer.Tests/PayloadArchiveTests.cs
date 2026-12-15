using System.IO.Compression;
using TaskbarLyrics.Installer.Core;
using Xunit;

namespace TaskbarLyrics.Installer.Tests;

public sealed class PayloadArchiveTests : IDisposable
{
    private readonly string _root;

    public PayloadArchiveTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "tbl-inst-tests-" + Guid.NewGuid().ToString("N"));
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
            // Ignore cleanup failure in temp.
        }
    }

    [Fact]
    public void PackVerifyAndExtractCleanStubRoundTripSucceeds()
    {
        var stubPath = Path.Combine(_root, "stub.exe");
        var stubBytes = new byte[4096];
        Random.Shared.NextBytes(stubBytes);
        File.WriteAllBytes(stubPath, stubBytes);

        var zipPath = CreateReleaseZip("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = "fake-exe-binary-content",
            ["Web/Settings/settings.html"] = "<html>settings</html>",
            ["Assets/AppIcon/TaskbarLyrics.svg"] = "<svg/>"
        });

        var setupPath = Path.Combine(_root, "TaskbarLyrics-1.7.6-Setup.exe");
        var packed = PayloadArchive.Pack(stubPath, zipPath, "1.7.6", setupPath);

        Assert.Equal("1.7.6", packed.Version);
        Assert.Equal(stubBytes.Length, packed.PayloadOffset);
        Assert.True(packed.PayloadLength > 0);
        Assert.True(packed.UncompressedBytes > 0);

        var verified = PayloadArchive.VerifySetup(setupPath, "1.7.6");
        Assert.Equal(packed.PayloadOffset, verified.PayloadOffset);
        Assert.Equal(packed.PayloadLength, verified.PayloadLength);
        Assert.Equal(packed.UncompressedBytes, verified.UncompressedBytes);

        // Extract clean stub strips payload back to exact original stub bytes
        var uninstallerPath = Path.Combine(_root, "Uninstall.exe");
        PayloadArchive.ExtractCleanStub(setupPath, uninstallerPath);
        Assert.Equal(stubBytes, File.ReadAllBytes(uninstallerPath));
        Assert.False(PayloadArchive.TryReadMetadata(uninstallerPath, out _));

        // Repacking from an already-packed setup strips previous payload cleanly
        var repackedPath = Path.Combine(_root, "Repacked-Setup.exe");
        var repacked = PayloadArchive.Pack(setupPath, zipPath, "1.7.6", repackedPath);
        Assert.Equal(stubBytes.Length, repacked.PayloadOffset);
    }

    [Fact]
    public void VerifySetupDetectsTamperedPayloadByte()
    {
        var stubPath = Path.Combine(_root, "stub.exe");
        File.WriteAllBytes(stubPath, new byte[1024]);
        var zipPath = CreateReleaseZip("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = "binary",
            ["Web/Settings/settings.html"] = "<html/>"
        });

        var setupPath = Path.Combine(_root, "Setup.exe");
        PayloadArchive.Pack(stubPath, zipPath, "1.7.6", setupPath);

        // Flip a byte inside the payload region
        var bytes = File.ReadAllBytes(setupPath);
        bytes[1030] ^= 0xFF;
        File.WriteAllBytes(setupPath, bytes);

        Assert.Throws<InvalidDataException>(() => PayloadArchive.VerifySetup(setupPath, "1.7.6"));
    }

    [Fact]
    public void VerifySetupRejectsVersionMismatch()
    {
        var stubPath = Path.Combine(_root, "stub.exe");
        File.WriteAllBytes(stubPath, new byte[512]);
        var zipPath = CreateReleaseZip("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = "binary",
            ["Web/Settings/settings.html"] = "<html/>"
        });

        var setupPath = Path.Combine(_root, "Setup.exe");
        PayloadArchive.Pack(stubPath, zipPath, "1.7.6", setupPath);

        Assert.Throws<InvalidDataException>(() => PayloadArchive.VerifySetup(setupPath, "1.8.0"));
    }

    [Theory]
    [InlineData("../evil.dll")]
    [InlineData("Logs/app.log")]
    [InlineData(".tbl-update/state.json")]
    [InlineData("CON.txt")]
    [InlineData("sub/aux/file.txt")]
    public void PackRejectsUnsafeArchivePaths(string badRelative)
    {
        var stubPath = Path.Combine(_root, "stub.exe");
        File.WriteAllBytes(stubPath, new byte[256]);
        var zipPath = CreateReleaseZip("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = "binary",
            ["Web/Settings/settings.html"] = "<html/>",
            [badRelative] = "bad"
        });

        Assert.Throws<InvalidDataException>(() =>
            PayloadArchive.Pack(stubPath, zipPath, "1.7.6", Path.Combine(_root, "Bad.exe")));
    }

    [Fact]
    public void PackRejectsArchiveMissingRequiredEntryPoint()
    {
        var stubPath = Path.Combine(_root, "stub.exe");
        File.WriteAllBytes(stubPath, new byte[256]);
        var zipPath = CreateReleaseZip("1.7.6", new Dictionary<string, string>
        {
            ["Web/Settings/settings.html"] = "<html/>"
        });

        Assert.Throws<InvalidDataException>(() =>
            PayloadArchive.Pack(stubPath, zipPath, "1.7.6", Path.Combine(_root, "MissingExe.exe")));
    }

    [Theory]
    [InlineData("1.7.5", "1.7.6", -1)]
    [InlineData("1.10.0", "1.9.9", 1)]
    [InlineData("2.0.0", "2.0.0", 0)]
    public void CompareVersionsComparesNumerically(string left, string right, int expectedSign)
    {
        Assert.Equal(expectedSign, Math.Sign(PayloadArchive.CompareVersions(left, right)));
    }

    [Fact]
    public void VerifySetupSucceedsWhenAuthenticodeCertificateTableIsAppended()
    {
        // Build a minimal valid PE64 stub so IMAGE_DIRECTORY_ENTRY_SECURITY can be populated
        var stubPath = Path.Combine(_root, "pe-stub.exe");
        var stubBytes = new byte[512];
        stubBytes[0] = (byte)'M';
        stubBytes[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(stubBytes, 60); // e_lfanew = 0x80
        stubBytes[0x80] = (byte)'P';
        stubBytes[0x81] = (byte)'E';
        // Optional header starts at 0x80 + 24 = 0x98; PE32+ magic = 0x020B
        BitConverter.GetBytes((ushort)0x020B).CopyTo(stubBytes, 0x98);
        File.WriteAllBytes(stubPath, stubBytes);

        var zipPath = CreateReleaseZip("1.7.6", new Dictionary<string, string>
        {
            ["TaskbarLyrics.exe"] = "exe-binary",
            ["Web/Settings/settings.html"] = "<html>ok</html>"
        });

        var setupPath = Path.Combine(_root, "Signed-Setup.exe");
        PayloadArchive.Pack(stubPath, zipPath, "1.7.6", setupPath);

        // Simulate SignTool appending 5 alignment padding bytes + a 256-byte Authenticode certificate block
        var signedBytes = File.ReadAllBytes(setupPath);
        var paddingLen = 5;
        var certOffset = (uint)(signedBytes.Length + paddingLen);
        var certSize = 256u;
        var finalBytes = new byte[certOffset + certSize];
        Array.Copy(signedBytes, finalBytes, signedBytes.Length);
        Array.Fill(finalBytes, (byte)0xCC, (int)certOffset, (int)certSize);

        // Populate IMAGE_DIRECTORY_ENTRY_SECURITY (DataDirectory[4]) at optionalOffset(0x98) + 112 + 4*8 = 0x128
        BitConverter.GetBytes(certOffset).CopyTo(finalBytes, 0x128);
        BitConverter.GetBytes(certSize).CopyTo(finalBytes, 0x12C);
        File.WriteAllBytes(setupPath, finalBytes);

        var verified = PayloadArchive.VerifySetup(setupPath, "1.7.6");
        Assert.Equal("1.7.6", verified.Version);
        Assert.Equal(stubBytes.Length, verified.PayloadOffset);
    }

    private string CreateReleaseZip(string version, Dictionary<string, string> files)
    {
        var zipPath = Path.Combine(_root, $"release-{Guid.NewGuid():N}.zip");
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        var prefix = $"TaskbarLyrics-{version}/";
        foreach (var (rel, content) in files)
        {
            var entry = archive.CreateEntry(prefix + rel);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }

        return zipPath;
    }
}
