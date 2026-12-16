using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using TaskbarLyrics.Core.Utilities;
using FontFamily = System.Windows.Media.FontFamily;

namespace TaskbarLyrics.App;

internal static class BundledWpfFontService
{
    private const string BundledWoff2FileName = "SourceHanSansSC-VF.ttf.woff2";
    private const string CachedTtfFileName = "SourceHanSansSC-VF.ttf";
    private const string CachedMetaFileName = "SourceHanSansSC-VF.ttf.meta";
    private const string DefaultVariableFamilyName = "Source Han Sans SC VF";
    private const int DWriteFactoryTypeShared = 0;
    private const int DWriteContainerTypeWoff2 = 2;
    private const int IDWriteFactory5AnalyzeContainerTypeSlot = 46;
    private const int IDWriteFactory5UnpackFontFileSlot = 47;
    private const int IDWriteFontFileStreamReadFileFragmentSlot = 3;
    private const int IDWriteFontFileStreamReleaseFileFragmentSlot = 4;
    private const int IDWriteFontFileStreamGetFileSizeSlot = 5;

    private static readonly Guid IidIDWriteFactory5 = new("958DB99A-BE2A-4F09-AF7D-65189803D1D3");
    private static readonly object SyncRoot = new();
    private static Task<FontFamily?>? _warmUpTask;
    private static FontFamily? _resolvedFontFamily;

    internal static FontFamily FallbackFontFamily { get; } =
        new($"{AppSettings.BundledFontFamily}, Segoe UI Variable, Segoe UI, Microsoft YaHei UI");

    private static string DefaultSourcePath =>
        Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", BundledWoff2FileName);

    private static string DefaultCacheDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TaskbarLyrics",
            "Cache",
            "Fonts");

    private static string TempFallbackCacheDirectory =>
        Path.Combine(Path.GetTempPath(), "TaskbarLyrics", "Cache", "Fonts");

    internal static Task<FontFamily?> WarmUpAsync()
    {
        if (_resolvedFontFamily is { } cached)
        {
            return Task.FromResult<FontFamily?>(cached);
        }

        lock (SyncRoot)
        {
            if (_resolvedFontFamily is { } ready)
            {
                return Task.FromResult<FontFamily?>(ready);
            }

            return _warmUpTask ??= Task.Run(() => EnsureDefaultFontFamily());
        }
    }

    private static FontFamily? EnsureDefaultFontFamily()
    {
        var primary = EnsureFontFamilyCore(DefaultSourcePath, DefaultCacheDirectory);
        if (primary is not null)
        {
            _resolvedFontFamily = primary;
            return primary;
        }

        var fallback = EnsureFontFamilyCore(DefaultSourcePath, TempFallbackCacheDirectory);
        if (fallback is not null)
        {
            _resolvedFontFamily = fallback;
        }

        return fallback;
    }

    internal static void ApplyTo(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (TryGetReadyFontFamily() is { } ready)
        {
            window.FontFamily = ready;
            return;
        }

        window.FontFamily = FallbackFontFamily;
        var closed = false;
        void OnClosed(object? sender, EventArgs args)
        {
            closed = true;
            window.Closed -= OnClosed;
        }

        window.Closed += OnClosed;
        var task = WarmUpAsync();
        TaskObserver.Observe(
            ApplyWhenReadyAsync(window, task, () => closed, () => window.Closed -= OnClosed),
            "apply bundled WPF font");
    }

    private static async Task ApplyWhenReadyAsync(
        Window window,
        Task<FontFamily?> warmUpTask,
        Func<bool> isClosed,
        Action detachClosed)
    {
        try
        {
            var fontFamily = await warmUpTask.ConfigureAwait(false);
            if (fontFamily is null || isClosed() || window.Dispatcher.HasShutdownStarted)
            {
                return;
            }

            await window.Dispatcher.InvokeAsync(() =>
            {
                if (!isClosed())
                {
                    window.FontFamily = fontFamily;
                }
            });
        }
        finally
        {
            if (!window.Dispatcher.HasShutdownStarted)
            {
                _ = window.Dispatcher.BeginInvoke(detachClosed);
            }
        }
    }

    private static FontFamily? TryGetReadyFontFamily()
    {
        if (_resolvedFontFamily is { } ready)
        {
            return ready;
        }

        // Fast synchronous cache hit (< 1 ms) when a previous run already unpacked the matching WOFF2.
        if (TryGetMatchingCacheDirectory(DefaultSourcePath, DefaultCacheDirectory, out var cacheDir) ||
            TryGetMatchingCacheDirectory(DefaultSourcePath, TempFallbackCacheDirectory, out cacheDir))
        {
            var family = CreateFontFamilyFromCacheDirectory(cacheDir);
            if (family is not null)
            {
                _resolvedFontFamily = family;
                return family;
            }
        }

        return null;
    }

    internal static FontFamily? EnsureFontFamilyCore(string sourceWoff2Path, string cacheDirectory)
    {
        try
        {
            var ttfPath = EnsureUnpackedTtf(sourceWoff2Path, cacheDirectory);
            if (ttfPath is null)
            {
                return null;
            }

            var family = CreateFontFamilyFromCacheDirectory(cacheDirectory);
            if (family is not null &&
                string.Equals(sourceWoff2Path, DefaultSourcePath, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(cacheDirectory, DefaultCacheDirectory, StringComparison.OrdinalIgnoreCase))
            {
                _resolvedFontFamily = family;
            }

            return family;
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to prepare bundled WPF font cache: {ex.Message}");
            return null;
        }
    }

    internal static string? EnsureUnpackedTtf(string sourceWoff2Path, string cacheDirectory)
    {
        if (string.IsNullOrWhiteSpace(sourceWoff2Path) || !File.Exists(sourceWoff2Path))
        {
            return null;
        }

        var sourceInfo = new FileInfo(sourceWoff2Path);
        if (sourceInfo.Length == 0)
        {
            return null;
        }

        var expectedStamp = BuildStamp(sourceInfo);
        var targetTtfPath = Path.Combine(cacheDirectory, CachedTtfFileName);
        var metaPath = Path.Combine(cacheDirectory, CachedMetaFileName);

        if (IsCacheValid(targetTtfPath, metaPath, expectedStamp))
        {
            return targetTtfPath;
        }

        Directory.CreateDirectory(cacheDirectory);
        var tempPath = Path.Combine(cacheDirectory, $"{CachedTtfFileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            var woff2Bytes = File.ReadAllBytes(sourceWoff2Path);
            if (!TryUnpackWoff2ToFile(woff2Bytes, tempPath))
            {
                TryDeleteFile(tempPath);
                return null;
            }

            File.Move(tempPath, targetTtfPath, overwrite: true);
            File.WriteAllText(metaPath, expectedStamp);
            return targetTtfPath;
        }
        catch (Exception ex)
        {
            TryDeleteFile(tempPath);
            Log.Warn($"DirectWrite WOFF2 unpack failed: {ex.Message}");
            return null;
        }
    }

    private static bool TryGetMatchingCacheDirectory(string sourceWoff2Path, string cacheDirectory, out string matchedDirectory)
    {
        matchedDirectory = string.Empty;
        try
        {
            if (!File.Exists(sourceWoff2Path))
            {
                return false;
            }

            var sourceInfo = new FileInfo(sourceWoff2Path);
            if (sourceInfo.Length == 0)
            {
                return false;
            }

            var targetTtfPath = Path.Combine(cacheDirectory, CachedTtfFileName);
            var metaPath = Path.Combine(cacheDirectory, CachedMetaFileName);
            if (!IsCacheValid(targetTtfPath, metaPath, BuildStamp(sourceInfo)))
            {
                return false;
            }

            matchedDirectory = cacheDirectory;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsCacheValid(string targetTtfPath, string metaPath, string expectedStamp)
    {
        if (!File.Exists(targetTtfPath) || !File.Exists(metaPath))
        {
            return false;
        }

        var cachedInfo = new FileInfo(targetTtfPath);
        if (cachedInfo.Length == 0)
        {
            return false;
        }

        var storedStamp = File.ReadAllText(metaPath).Trim();
        return string.Equals(storedStamp, expectedStamp, StringComparison.Ordinal);
    }

    private static string BuildStamp(FileInfo sourceInfo)
        => $"{sourceInfo.Length}:{sourceInfo.LastWriteTimeUtc.Ticks}";

    private static FontFamily? CreateFontFamilyFromCacheDirectory(string cacheDirectory)
    {
        var baseUri = new Uri(Path.GetFullPath(cacheDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar);
        var discoveredName = DefaultVariableFamilyName;
        foreach (var family in Fonts.GetFontFamilies(baseUri))
        {
            var candidate = family.FamilyNames.Values.FirstOrDefault(static name => !string.IsNullOrWhiteSpace(name));
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                discoveredName = candidate;
                break;
            }
        }

        return new FontFamily(
            baseUri,
            $"./#{discoveredName}, {AppSettings.BundledFontFamily}, Segoe UI Variable, Segoe UI, Microsoft YaHei UI");
    }

    private static bool TryUnpackWoff2ToFile(byte[] woff2Bytes, string outputPath)
    {
        if (woff2Bytes.Length < 12)
        {
            return false;
        }

        var iid = IidIDWriteFactory5;
        if (DWriteCreateFactory(DWriteFactoryTypeShared, ref iid, out var factory) < 0 || factory == IntPtr.Zero)
        {
            return false;
        }

        var stream = IntPtr.Zero;
        var pinned = GCHandle.Alloc(woff2Bytes, GCHandleType.Pinned);
        try
        {
            var vtbl = Marshal.ReadIntPtr(factory);
            var analyze = Marshal.GetDelegateForFunctionPointer<AnalyzeContainerTypeDelegate>(
                Marshal.ReadIntPtr(vtbl, IDWriteFactory5AnalyzeContainerTypeSlot * IntPtr.Size));
            var unpack = Marshal.GetDelegateForFunctionPointer<UnpackFontFileDelegate>(
                Marshal.ReadIntPtr(vtbl, IDWriteFactory5UnpackFontFileSlot * IntPtr.Size));

            var dataPtr = pinned.AddrOfPinnedObject();
            var containerType = analyze(factory, dataPtr, (uint)woff2Bytes.Length);
            if (containerType != DWriteContainerTypeWoff2)
            {
                return false;
            }

            if (unpack(factory, containerType, dataPtr, (uint)woff2Bytes.Length, out stream) < 0 || stream == IntPtr.Zero)
            {
                return false;
            }

            var streamVtbl = Marshal.ReadIntPtr(stream);
            var readFragment = Marshal.GetDelegateForFunctionPointer<ReadFileFragmentDelegate>(
                Marshal.ReadIntPtr(streamVtbl, IDWriteFontFileStreamReadFileFragmentSlot * IntPtr.Size));
            var releaseFragment = Marshal.GetDelegateForFunctionPointer<ReleaseFileFragmentDelegate>(
                Marshal.ReadIntPtr(streamVtbl, IDWriteFontFileStreamReleaseFileFragmentSlot * IntPtr.Size));
            var getFileSize = Marshal.GetDelegateForFunctionPointer<GetFileSizeDelegate>(
                Marshal.ReadIntPtr(streamVtbl, IDWriteFontFileStreamGetFileSizeSlot * IntPtr.Size));

            if (getFileSize(stream, out var fileSize) < 0 || fileSize == 0 || fileSize > int.MaxValue)
            {
                return false;
            }

            if (readFragment(stream, out var fragmentStart, 0, fileSize, out var fragmentContext) < 0 || fragmentStart == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                WriteNativeBufferToFile(fragmentStart, (int)fileSize, outputPath);
                return true;
            }
            finally
            {
                releaseFragment(stream, fragmentContext);
            }
        }
        finally
        {
            if (pinned.IsAllocated)
            {
                pinned.Free();
            }

            if (stream != IntPtr.Zero)
            {
                Marshal.Release(stream);
            }

            Marshal.Release(factory);
        }
    }

    private static void WriteNativeBufferToFile(IntPtr source, int length, string outputPath)
    {
        var buffer = new byte[Math.Min(length, 65536)];
        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, buffer.Length);
        var offset = 0;
        while (offset < length)
        {
            var chunk = Math.Min(buffer.Length, length - offset);
            Marshal.Copy(IntPtr.Add(source, offset), buffer, 0, chunk);
            fs.Write(buffer, 0, chunk);
            offset += chunk;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore transient cleanup failure.
        }
    }

    [DllImport("dwrite.dll", ExactSpelling = true)]
    private static extern int DWriteCreateFactory(int factoryType, ref Guid iid, out IntPtr factory);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AnalyzeContainerTypeDelegate(IntPtr factory, IntPtr fileData, uint fileDataSize);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int UnpackFontFileDelegate(
        IntPtr factory,
        int containerType,
        IntPtr fileData,
        uint fileDataSize,
        out IntPtr unpackedFontStream);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ReadFileFragmentDelegate(
        IntPtr stream,
        out IntPtr fragmentStart,
        ulong fileOffset,
        ulong fragmentSize,
        out IntPtr fragmentContext);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ReleaseFileFragmentDelegate(IntPtr stream, IntPtr fragmentContext);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetFileSizeDelegate(IntPtr stream, out ulong fileSize);
}
