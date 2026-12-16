using System.IO;
using System.Windows;
using System.Windows.Media;
using TaskbarLyrics.App;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class BundledWpfFontServiceTests
{
    private static string ResolveBundledWoff2Path()
        => Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "SourceHanSansSC-VF.ttf.woff2");

    [Fact]
    public void UnpacksBundledWoff2AndResolvesWpfVariableFontFamily()
    {
        var sourcePath = ResolveBundledWoff2Path();
        Assert.True(File.Exists(sourcePath), $"Expected bundled font at {sourcePath}");

        var tempDir = Path.Combine(Path.GetTempPath(), "TaskbarLyrics-font-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var family = BundledWpfFontService.EnsureFontFamilyCore(sourcePath, tempDir);

            Assert.NotNull(family);
            Assert.Contains("Source Han Sans SC VF", family.Source, StringComparison.Ordinal);

            var cachedTtf = Path.Combine(tempDir, "SourceHanSansSC-VF.ttf");
            Assert.True(File.Exists(cachedTtf));
            Assert.True(new FileInfo(cachedTtf).Length > 1_000_000);

            var discovered = Fonts.GetFontFamilies(new Uri(tempDir + Path.DirectorySeparatorChar));
            var vfFamily = Assert.Single(discovered);
            var weights = vfFamily.GetTypefaces().Select(static tf => tf.Weight).ToHashSet();
            Assert.Contains(FontWeights.Normal, weights);
            Assert.Contains(FontWeights.Medium, weights);
            Assert.Contains(FontWeights.Bold, weights);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ReusesValidCacheAndRefreshesWhenStampMismatches()
    {
        var sourcePath = ResolveBundledWoff2Path();
        var tempDir = Path.Combine(Path.GetTempPath(), "TaskbarLyrics-font-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var firstPath = BundledWpfFontService.EnsureUnpackedTtf(sourcePath, tempDir);
            Assert.NotNull(firstPath);

            var sentinelTime = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(firstPath, sentinelTime);

            var secondPath = BundledWpfFontService.EnsureUnpackedTtf(sourcePath, tempDir);
            Assert.Equal(firstPath, secondPath);
            Assert.Equal(sentinelTime, File.GetLastWriteTimeUtc(firstPath));

            var metaPath = Path.Combine(tempDir, "SourceHanSansSC-VF.ttf.meta");
            File.WriteAllText(metaPath, "stale-stamp");

            var refreshedPath = BundledWpfFontService.EnsureUnpackedTtf(sourcePath, tempDir);
            Assert.Equal(firstPath, refreshedPath);
            Assert.NotEqual(sentinelTime, File.GetLastWriteTimeUtc(firstPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ReturnsNullSafelyWhenSourceMissingOrCorrupted()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "TaskbarLyrics-font-invalid-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            Assert.Null(BundledWpfFontService.EnsureFontFamilyCore(Path.Combine(tempDir, "missing.woff2"), tempDir));

            var corruptPath = Path.Combine(tempDir, "corrupt.woff2");
            File.WriteAllBytes(corruptPath, "not-a-valid-woff2-font-file"u8.ToArray());

            Assert.Null(BundledWpfFontService.EnsureFontFamilyCore(corruptPath, tempDir));
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
