using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Drawing = System.Drawing;
using WpfColor = System.Windows.Media.Color;

namespace TaskbarLyrics.App;

internal static class NativeWindowTheme
{
    private static readonly WpfColor DarkBackground = WpfColor.FromRgb(10, 10, 10);
    private static readonly WpfColor DarkForeground = WpfColor.FromRgb(250, 250, 250);
    private static readonly WpfColor LightBackground = WpfColor.FromRgb(250, 250, 250);
    private static readonly WpfColor LightForeground = WpfColor.FromRgb(24, 24, 27);

    private static ToolWindowTheme _mode = ToolWindowTheme.System;

    public static event EventHandler? ThemeChanged;

    public static bool FollowsSystem => _mode == ToolWindowTheme.System;

    public static bool IsLight => _mode switch
    {
        ToolWindowTheme.Light => true,
        ToolWindowTheme.Dark => false,
        _ => App.IsApplicationUsingLightTheme()
    };

    public static void SetMode(ToolWindowTheme mode)
    {
        var normalized = Enum.IsDefined(mode)
            ? mode
            : ToolWindowTheme.System;
        if (_mode == normalized)
        {
            return;
        }

        _mode = normalized;
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    public static void RefreshSystemTheme()
    {
        if (FollowsSystem)
        {
            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    public static void Apply(Window window, WebView2 webView)
    {
        var isLight = IsLight;
        var background = isLight ? LightBackground : DarkBackground;
        var foreground = isLight ? LightForeground : DarkForeground;

        window.Background = CreateBrush(background);
        window.Foreground = CreateBrush(foreground);
        webView.DefaultBackgroundColor = Drawing.Color.FromArgb(
            byte.MaxValue,
            background.R,
            background.G,
            background.B);

        if (webView.CoreWebView2 is not null)
        {
            webView.CoreWebView2.Profile.PreferredColorScheme = isLight
                ? CoreWebView2PreferredColorScheme.Light
                : CoreWebView2PreferredColorScheme.Dark;
        }

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        if (HwndSource.FromHwnd(hwnd) is { CompositionTarget: { } compositionTarget })
        {
            compositionTarget.BackgroundColor = background;
        }

        var darkMode = isLight ? 0 : 1;
        _ = DwmSetWindowAttribute(
            hwnd,
            DwmWindowAttributeUseImmersiveDarkMode,
            ref darkMode,
            Marshal.SizeOf<int>());

        var cornerPreference = DwmWindowCornerPreferenceRound;
        _ = DwmSetWindowAttribute(
            hwnd,
            DwmWindowAttributeWindowCornerPreference,
            ref cornerPreference,
            Marshal.SizeOf<int>());
    }

    public static void BringToFront(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!window.IsVisible)
        {
            window.Show();
        }

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero && IsIconic(hwnd))
        {
            _ = ShowWindow(hwnd, SwRestore);
        }
        else if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        if (hwnd == IntPtr.Zero)
        {
            window.Activate();
            window.Focus();
            return;
        }

        var foregroundHwnd = GetForegroundWindow();
        var foregroundThread = foregroundHwnd != IntPtr.Zero && foregroundHwnd != hwnd
            ? GetWindowThreadProcessId(foregroundHwnd, out _)
            : 0u;
        var currentThread = GetCurrentThreadId();
        var attached = foregroundThread != 0 &&
            foregroundThread != currentThread &&
            AttachThreadInput(currentThread, foregroundThread, true);
        try
        {
            // Keep pinned topmost windows pinned; for normal windows, a brief native topmost pulse
            // lifts the window even when an elevated foreground app blocks AttachThreadInput.
            var wasTopmost = window.Topmost;
            if (!wasTopmost)
            {
                _ = SetWindowPos(hwnd, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
                _ = SetWindowPos(hwnd, HwndNoTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
            }
            else
            {
                _ = SetWindowPos(hwnd, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
            }

            _ = BringWindowToTop(hwnd);
            _ = SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                _ = AttachThreadInput(currentThread, foregroundThread, false);
            }
        }

        window.Activate();
        window.Focus();
    }

    public static void AttachFramelessWindowChrome(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        // Extend 1px DWM frame into client area to preserve native Win11 drop shadow and hairline border.
        var margins = new DwmMargins { BottomHeight = 1 };
        _ = DwmExtendFrameIntoClientArea(hwnd, ref margins);

        var source = HwndSource.FromHwnd(hwnd);
        if (source is null)
        {
            return;
        }

        IntPtr Hook(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmGetMinMaxInfo && lParam != IntPtr.Zero)
            {
                var monitor = MonitorFromWindow(hWnd, MonitorDefaultToNearest);
                if (monitor != IntPtr.Zero)
                {
                    var monitorInfo = new NativeMonitorInfo { Size = Marshal.SizeOf<NativeMonitorInfo>() };
                    if (GetMonitorInfoW(monitor, ref monitorInfo))
                    {
                        var minMax = Marshal.PtrToStructure<NativeMinMaxInfo>(lParam);
                        var (maxPos, maxSize) = ComputeMaximizedBounds(
                            new NativeRect(monitorInfo.Monitor.Left, monitorInfo.Monitor.Top, monitorInfo.Monitor.Right, monitorInfo.Monitor.Bottom),
                            new NativeRect(monitorInfo.WorkArea.Left, monitorInfo.WorkArea.Top, monitorInfo.WorkArea.Right, monitorInfo.WorkArea.Bottom));
                        minMax.MaxPosition = new NativePoint { X = maxPos.X, Y = maxPos.Y };
                        minMax.MaxSize = new NativePoint { X = maxSize.X, Y = maxSize.Y };
                        Marshal.StructureToPtr(minMax, lParam, fDeleteOld: true);
                        handled = true;
                    }
                }
            }

            return IntPtr.Zero;
        }

        source.AddHook(Hook);
        window.Closed += OnClosed;
        void OnClosed(object? sender, EventArgs args)
        {
            window.Closed -= OnClosed;
            source.RemoveHook(Hook);
        }
    }

    internal static ((int X, int Y) MaxPosition, (int X, int Y) MaxSize) ComputeMaximizedBounds(
        NativeRect monitor,
        NativeRect workArea)
    {
        var maxX = Math.Max(0, workArea.Left - monitor.Left);
        var maxY = Math.Max(0, workArea.Top - monitor.Top);
        var width = workArea.Width > 0 ? workArea.Width : monitor.Width;
        var height = workArea.Height > 0 ? workArea.Height : monitor.Height;
        return ((maxX, maxY), (width, height));
    }

    private static SolidColorBrush CreateBrush(WpfColor color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private const int DwmWindowAttributeUseImmersiveDarkMode = 20;
    private const int DwmWindowAttributeWindowCornerPreference = 33;
    private const int DwmWindowCornerPreferenceRound = 2;
    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const int SwRestore = 9;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopMost = new(-1);
    private static readonly IntPtr HwndNoTopMost = new(-2);

    [StructLayout(LayoutKind.Sequential)]
    private struct DwmMargins
    {
        public int LeftWidth;
        public int RightWidth;
        public int TopHeight;
        public int BottomHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRectStruct
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMonitorInfo
    {
        public int Size;
        public NativeRectStruct Monitor;
        public NativeRectStruct WorkArea;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmExtendFrameIntoClientArea(
        IntPtr hwnd,
        ref DwmMargins margins);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref NativeMonitorInfo monitorInfo);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool attach);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hwnd, int nCmdShow);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hwnd,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();
}
