using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace TaskbarLyrics.App;

public enum TrayNotificationIcon
{
    None = 0,
    Info = 1,
    Warning = 2,
    Error = 3
}

internal sealed class NativeTrayIcon : IDisposable
{
    private const int WmApp = 0x8000;
    private const int WmTrayIcon = WmApp + 1;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int NinBalloonUserClick = 0x0405;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifInfo = 0x00000010;

    private const uint NiifNone = 0x00000000;
    private const uint NiifInfo = 0x00000001;
    private const uint NiifWarning = 0x00000002;
    private const uint NiifError = 0x00000003;

    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExToolWindow = 0x00000080;
    private const uint TrayIconId = 1;

    private readonly Icon _icon;
    private readonly string _tooltip;
    private readonly HwndSource _messageWindow;
    private readonly uint _taskbarCreatedMessage;
    private bool _visible;
    private bool _disposed;

    internal event Action? DoubleClicked;
    internal event Action<Point>? RightClicked;
    internal event Action? BalloonTipClicked;

    internal NativeTrayIcon(Icon icon, string tooltip)
    {
        _icon = icon ?? throw new ArgumentNullException(nameof(icon));
        _tooltip = Truncate(tooltip, 127);
        _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");

        // Top-level hidden tool window (not HWND_MESSAGE) so Explorer's TaskbarCreated broadcast arrives.
        var parameters = new HwndSourceParameters("TaskbarLyricsTrayMessageWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = WsPopup,
            ExtendedWindowStyle = WsExToolWindow
        };
        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);
        _visible = AddIcon();
    }

    internal bool IsVisible => _visible && !_disposed;

    internal static int TrayCallbackMessage => WmTrayIcon;

    internal uint TaskbarCreatedMessage => _taskbarCreatedMessage;

    internal void HandleMessageForTest(int msg, IntPtr lParam)
    {
        var handled = false;
        _ = WndProc(_messageWindow.Handle, msg, IntPtr.Zero, lParam, ref handled);
    }

    internal void ShowBalloonTip(string title, string message, TrayNotificationIcon icon)
    {
        if (!IsVisible)
        {
            return;
        }

        var data = CreateBaseData(NifInfo);
        data.InfoTitle = Truncate(title, 63);
        data.Info = Truncate(message, 255);
        data.InfoFlags = MapInfoIcon(icon);
        _ = Shell_NotifyIconW(NimModify, ref data);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_visible)
        {
            var data = CreateBaseData(0);
            _ = Shell_NotifyIconW(NimDelete, ref data);
            _visible = false;
        }

        _messageWindow.RemoveHook(WndProc);
        _messageWindow.Dispose();
    }

    internal static Point GetCursorScreenPoint()
    {
        return GetCursorPos(out var pt)
            ? new Point(pt.X, pt.Y)
            : Point.Empty;
    }

    private bool AddIcon()
    {
        var data = CreateBaseData(NifMessage | NifIcon | NifTip);
        data.CallbackMessage = WmTrayIcon;
        data.IconHandle = _icon.Handle;
        data.Tip = _tooltip;
        return Shell_NotifyIconW(NimAdd, ref data);
    }

    private NotifyIconData CreateBaseData(uint flags) => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(),
        WindowHandle = _messageWindow.Handle,
        Id = TrayIconId,
        Flags = flags
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_disposed)
        {
            return IntPtr.Zero;
        }

        if (_taskbarCreatedMessage != 0 && (uint)msg == _taskbarCreatedMessage)
        {
            _visible = AddIcon();
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == WmTrayIcon)
        {
            var eventCode = (int)(lParam.ToInt64() & 0xFFFF);
            switch (eventCode)
            {
                case WmLButtonDblClk:
                    DoubleClicked?.Invoke();
                    handled = true;
                    break;
                case WmRButtonUp:
                    RightClicked?.Invoke(GetCursorScreenPoint());
                    handled = true;
                    break;
                case NinBalloonUserClick:
                    BalloonTipClicked?.Invoke();
                    handled = true;
                    break;
            }
        }

        return IntPtr.Zero;
    }

    private static uint MapInfoIcon(TrayNotificationIcon icon) => icon switch
    {
        TrayNotificationIcon.Info => NiifInfo,
        TrayNotificationIcon.Warning => NiifWarning,
        TrayNotificationIcon.Error => NiifError,
        _ => NiifNone
    };

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public IntPtr WindowHandle;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public IntPtr IconHandle;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Tip;

        public uint State;
        public uint StateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Info;

        public uint TimeoutOrVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string InfoTitle;

        public uint InfoFlags;
        public Guid GuidItem;
        public IntPtr BalloonIconHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint RegisterWindowMessageW(string messageName);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);
}
