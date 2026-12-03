using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TaskbarLyrics.Core.Utilities;
using Drawing = System.Drawing;

namespace TaskbarLyrics.App;

internal sealed record LyricsDisplaySnapshot(FrameworkElement Surface, FrameworkElement? Renderer, string State);

internal sealed class LyricsDisplayDiagnostics : IDisposable
{
    internal static readonly bool Enabled = Environment.GetEnvironmentVariable("TASKBARLYRICS_DISPLAY_DIAGNOSTICS") == "1";
    private static readonly string Session = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}";
    private static int _nextId;
    private static int _imageSamples;
    private readonly Window _window;
    private readonly bool _enabled;
    private readonly bool _captureImages;
    private readonly CancellationTokenSource _shutdown = new();
    private Task _pending = Task.CompletedTask;
    private bool _disposed;
    internal int Id { get; } = Interlocked.Increment(ref _nextId);

    internal LyricsDisplayDiagnostics(Window window, bool? enabled = null, bool captureImages = true)
    {
        _window = window;
        _enabled = enabled ?? Enabled;
        _captureImages = captureImages;
    }

    internal void Record(string stage, string state)
    {
        if (!_enabled || _disposed) return;
        try
        {
            _window.Dispatcher.VerifyAccess();
            var hwnd = new WindowInteropHelper(_window).Handle;
            var valid = hwnd != IntPtr.Zero && IsWindow(hwnd);
            var hasRect = GetWindowRect(hwnd, out var rect);
            var cloakResult = DwmGetWindowAttribute(hwnd, 20, out var cloaked, sizeof(uint));
            var hasAlpha = GetLayeredWindowAttributes(hwnd, out _, out var alpha, out var alphaFlags);
            Log.Diagnostic("DISPLAY_WINDOW", $"Pid={Environment.ProcessId} Window={Id} Role={_window.GetType().Name} " +
                $"Stage={stage} Hwnd=0x{hwnd:X} Valid={valid} Parent=0x{GetAncestor(hwnd, 1):X} " +
                $"NativeVisible={IsWindowVisible(hwnd)} Rect={(hasRect ? rect.ToString() : "Unavailable")} " +
                $"Style=0x{TaskbarNativeMethods.GetWindowLongPtr(hwnd, -16).ToInt64():X} " +
                $"ExStyle=0x{TaskbarNativeMethods.GetWindowLongPtr(hwnd, -20).ToInt64():X} " +
                $"Cloaked={(cloakResult == 0 ? cloaked.ToString(System.Globalization.CultureInfo.InvariantCulture) : "Unavailable")} " +
                $"Alpha={(hasAlpha ? $"{alpha}/{alphaFlags}" : "Unavailable")} " +
                $"WpfVisible={_window.IsVisible} Opacity={_window.Opacity} {state}");
        }
        catch (Exception exception) { Log.Diagnostic("DISPLAY_WINDOW", $"Window={Id} Stage={stage} ReadFailed={exception.GetType().Name}"); }
    }

    internal Task CaptureAsync(string reason, Func<LyricsDisplaySnapshot> readSnapshot)
    {
        if (!_enabled || _disposed) return Task.CompletedTask;
        _window.Dispatcher.VerifyAccess();
        // Share one short observation sequence during notification storms.
        if (!_pending.IsCompleted) return _pending;
        return _pending = CaptureCoreAsync(reason, readSnapshot, _shutdown.Token);
    }

    private async Task CaptureCoreAsync(string reason, Func<LyricsDisplaySnapshot> readSnapshot, CancellationToken cancellationToken)
    {
        try
        {
            for (var pass = 0; pass < 2; pass++)
            {
                await Task.Delay(pass == 0 ? 250 : 1500, cancellationToken);
                try
                {
                    var snapshot = readSnapshot();
                    Record($"Snapshot-{pass}", $"Reason={reason} {snapshot.State} " +
                        $"Surface={DescribeElement(snapshot.Surface)} Renderer={DescribeElement(snapshot.Renderer)}");
                    if (snapshot.Renderer is NativeLyricsSurface native)
                        Log.Diagnostic("DISPLAY_RENDERER", $"Window={Id} Pass={pass} {native.Describe()}");
                    if (_captureImages && snapshot.Renderer is { ActualWidth: > 0, ActualHeight: > 0 } render &&
                        Interlocked.Increment(ref _imageSamples) <= 16)
                        await CaptureImagesAsync(render, pass, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception exception)
                {
                    Log.Diagnostic("DISPLAY_SNAPSHOT", $"Window={Id} Pass={pass} Failed={exception.GetType().Name} HResult=0x{exception.HResult:X}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private async Task CaptureImagesAsync(FrameworkElement renderer, int pass, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(Log.GetLogsDirectory(), "DisplayDiagnostics", Session);
        Directory.CreateDirectory(directory);
        var prefix = Path.Combine(directory, $"w{Id}-p{pass}-{DateTime.Now:HHmmssfff}");
        var hwnd = new WindowInteropHelper(_window).Handle;
        var screenCaptured = false;
        try
        {
            if (IsWindowVisible(hwnd) && GetWindowRect(hwnd, out var rect) &&
                rect.Width > 0 && rect.Height > 0 && (long)rect.Width * rect.Height <= 4_000_000)
            {
                using var bitmap = new Drawing.Bitmap(rect.Width, rect.Height);
                using var graphics = Drawing.Graphics.FromImage(bitmap);
                graphics.CopyFromScreen(rect.Left, rect.Top, 0, 0, bitmap.Size,
                    Drawing.CopyPixelOperation.SourceCopy);
                bitmap.Save(prefix + "-screen.png", Drawing.Imaging.ImageFormat.Png);
                screenCaptured = true;
            }
        }
        catch (Exception exception)
        {
            // A monitor may vanish between reading its bounds and copying pixels.
            // Still collect the independent renderer output for this sample.
            Log.Diagnostic("DISPLAY_IMAGE", $"Window={Id} Pass={pass} ScreenFailed={exception.GetType().Name}");
        }
        Log.Diagnostic("DISPLAY_IMAGE", $"Window={Id} Pass={pass} ScreenCaptured={screenCaptured} Prefix='{prefix}'");
        var dpi = VisualTreeHelper.GetDpi(renderer);
        var width = (int)Math.Ceiling(renderer.ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Ceiling(renderer.ActualHeight * dpi.DpiScaleY);
        if (width <= 0 || height <= 0 || (long)width * height > 4_000_000) return;
        var image = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        image.Render(renderer);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        await File.WriteAllBytesAsync(prefix + "-renderer.png", stream.ToArray(), cancellationToken);
    }

    private static string DescribeElement(FrameworkElement? element) => element is null ? "Missing" :
        $"{element.Visibility}/{element.IsVisible}/{element.Opacity}/{element.ActualWidth:F2}x{element.ActualHeight:F2}";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _shutdown.Cancel();
        _shutdown.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        internal int Left, Top, Right, Bottom;
        internal readonly int Width => Right - Left;
        internal readonly int Height => Bottom - Top;
        public override readonly string ToString() => $"{Left},{Top},{Right},{Bottom}";
    }

    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(IntPtr hwnd, out WindowRect rect);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint colorKey, out byte alpha, out uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out uint value, int size);
}
