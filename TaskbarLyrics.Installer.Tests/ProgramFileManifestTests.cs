using System.IO.Compression;
using TaskbarLyrics.Installer.Core;
using Xunit;

namespace TaskbarLyrics.Installer.Tests;

public sealed class ProgramFileManifestTests
{
    [Fact]
    public void ReleaseZipPortableManifestDoesNotEnterTheSetupFileList()
    {
        using var bytes = new MemoryStream();
        using (var input = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(input, "TaskbarLyrics.exe", "executable");
            Write(input, "Web/Settings/settings.html", "settings");
            Write(input, InstallManifest.PortableFileName, """{"formatVersion":1}""");
        }

        using var archive = new ZipArchive(bytes, ZipArchiveMode.Read);
        var files = PayloadArchive.ValidateAndEnumerateEntries(archive, "1.0.0", Path.GetTempPath(), out var size);
        Assert.Equal(["TaskbarLyrics.exe", "Web/Settings/settings.html"], files.Select(file => file.RelativePath));
        Assert.Equal(18, size);
    }

    private static void Write(ZipArchive archive, string relative, string content)
    {
        using var output = new StreamWriter(archive.CreateEntry("TaskbarLyrics-1.0.0/" + relative).Open());
        output.Write(content);
    }
}
