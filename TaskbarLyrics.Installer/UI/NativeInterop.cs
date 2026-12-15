using System.Runtime.InteropServices;

namespace TaskbarLyrics.Installer.UI;

internal static unsafe partial class NativeInterop
{
    public const int WS_POPUP = unchecked((int)0x80000000);
    public const int WS_CAPTION = 0x00C00000;
    public const int WS_SYSMENU = 0x00080000;
    public const int WS_MINIMIZEBOX = 0x00020000;
    public const int WS_CLIPCHILDREN = 0x02000000;
    public const int WS_CHILD = 0x40000000;
    public const int WS_VISIBLE = 0x10000000;
    public const int WS_TABSTOP = 0x00010000;
    public const int ES_AUTOHSCROLL = 0x0080;
    public const int ES_LEFT = 0x0000;

    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOREDRAW = 0x0008;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_FRAMECHANGED = 0x0020;

    public const int SW_HIDE = 0;
    public const int SW_SHOW = 5;
    public const int SW_MINIMIZE = 6;
    public const int SW_RESTORE = 9;

    public const uint WM_DESTROY = 0x0002;
    public const uint WM_SIZE = 0x0005;
    public const uint WM_SETFOCUS = 0x0007;
    public const uint WM_PAINT = 0x000F;
    public const uint WM_CLOSE = 0x0010;
    public const uint WM_ERASEBKGND = 0x0014;
    public const uint WM_SETTINGCHANGE = 0x001A;
    public const uint WM_SETCURSOR = 0x0020;
    public const uint WM_SETFONT = 0x0030;
    public const uint WM_NCCALCSIZE = 0x0083;
    public const uint WM_NCHITTEST = 0x0084;
    public const uint WM_KEYDOWN = 0x0100;
    public const uint WM_COMMAND = 0x0111;
    public const uint WM_TIMER = 0x0113;
    public const uint WM_CTLCOLOREDIT = 0x0133;
    public const uint WM_MOUSEMOVE = 0x0200;
    public const uint WM_LBUTTONDOWN = 0x0201;
    public const uint WM_LBUTTONUP = 0x0202;
    public const uint WM_DPICHANGED = 0x02E0;
    public const uint WM_MOUSELEAVE = 0x02A3;
    public const uint WM_APP_PROGRESS = 0x8001;
    public const uint WM_APP_COMPLETED = 0x8002;
    public const uint WM_APP_BROWSE_FOLDER = 0x8003;

    public const int EN_CHANGE = 0x0300;
    public const int EN_SETFOCUS = 0x0100;
    public const int EN_KILLFOCUS = 0x0200;
    public const uint EM_SETSEL = 0x00B1;
    public const uint EM_SETMARGINS = 0x00D3;

    public const int HTCLIENT = 1;
    public const int HTCAPTION = 2;

    public const int VK_TAB = 0x09;
    public const int VK_RETURN = 0x0D;
    public const int VK_ESCAPE = 0x1B;
    public const int VK_SPACE = 0x20;
    public const int VK_SHIFT = 0x10;

    public const int IDC_ARROW = 32512;
    public const int IDC_IBEAM = 32513;
    public const int IDC_HAND = 32649;

    public const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    public const uint DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    public const uint DWMWA_BORDER_COLOR = 34;
    public const int DWMWCP_ROUND = 2;

    public const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
    public const uint TME_LEAVE = 0x00000002;
    public const uint COINIT_APARTMENTTHREADED = 0x2;
    public const uint COINIT_DISABLE_OLE1DDE = 0x4;
    public const uint ATTACH_PARENT_PROCESS = 0xFFFFFFFF;

    public const uint D2D1_FACTORY_TYPE_SINGLE_THREADED = 0;
    public const uint D2D1_ANTIALIAS_MODE_PER_PRIMITIVE = 0;
    public const uint D2D1_TEXT_ANTIALIAS_MODE_CLEARTYPE = 1;
    public const uint D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE = 2;
    public const uint DWRITE_RENDERING_MODE_CLEARTYPE_NATURAL_SYMMETRIC = 5;
    public const uint D2D1_PRESENT_OPTIONS_NONE = 0;
    public const uint D2D1_CAP_STYLE_ROUND = 2;
    public const uint D2D1_LINE_JOIN_ROUND = 2;
    public const uint D2D1_DRAW_TEXT_OPTIONS_CLIP = 0x00000002;
    public const int D2DERR_RECREATE_TARGET = unchecked((int)0x8899000C);

    public const uint DWRITE_FACTORY_TYPE_SHARED = 0;
    public const uint DWRITE_FONT_WEIGHT_NORMAL = 400;
    public const uint DWRITE_FONT_WEIGHT_MEDIUM = 500;
    public const uint DWRITE_FONT_WEIGHT_SEMIBOLD = 600;
    public const uint DWRITE_FONT_STYLE_NORMAL = 0;
    public const uint DWRITE_FONT_STRETCH_NORMAL = 5;
    public const uint DWRITE_TEXT_ALIGNMENT_LEADING = 0;
    public const uint DWRITE_TEXT_ALIGNMENT_TRAILING = 1;
    public const uint DWRITE_TEXT_ALIGNMENT_CENTER = 2;
    public const uint DWRITE_PARAGRAPH_ALIGNMENT_NEAR = 0;
    public const uint DWRITE_PARAGRAPH_ALIGNMENT_FAR = 1;
    public const uint DWRITE_PARAGRAPH_ALIGNMENT_CENTER = 2;
    public const uint DWRITE_WORD_WRAPPING_WRAP = 0;
    public const uint DWRITE_WORD_WRAPPING_NO_WRAP = 1;
    public const uint DWRITE_TRIMMING_GRANULARITY_CHARACTER = 1;
    public const uint DWRITE_MEASURING_MODE_NATURAL = 0;

    public static readonly nint DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4;
    public static readonly Guid IidD2D1Factory = new("06152247-6f50-465a-9245-118bfd3b6007");
    public static readonly Guid IidDWriteFactory = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
    private static readonly Guid ClsidFileOpenDialog = new("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7");
    private static readonly Guid IidFileOpenDialog = new("d57c7288-d4ad-4768-be02-9d969532d960");
    private static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG
    {
        public nint Hwnd;
        public uint Message;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public POINT Pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WNDCLASSEXW
    {
        public uint CbSize;
        public uint Style;
        public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> LpfnWndProc;
        public int CbClsExtra;
        public int CbWndExtra;
        public nint HInstance;
        public nint HIcon;
        public nint HCursor;
        public nint HbrBackground;
        public char* LpszMenuName;
        public char* LpszClassName;
        public nint HIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PAINTSTRUCT
    {
        public nint Hdc;
        public int FErase;
        public RECT RcPaint;
        public int FRestore;
        public int FIncUpdate;
        public fixed byte RgbReserved[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TRACKMOUSEEVENT
    {
        public uint CbSize;
        public uint DwFlags;
        public nint HwndTrack;
        public uint DwHoverTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MARGINS
    {
        public int LeftWidth;
        public int RightWidth;
        public int TopHeight;
        public int BottomHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D2D1_POINT_2F
    {
        public float X;
        public float Y;

        public D2D1_POINT_2F(float x, float y)
        {
            X = x;
            Y = y;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D2D1_RECT_F
    {
        public float Left;
        public float Top;
        public float Right;
        public float Bottom;

        public D2D1_RECT_F(float left, float top, float right, float bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        public float Width => Right - Left;
        public float Height => Bottom - Top;

        public bool Contains(float x, float y) =>
            x >= Left && x <= Right && y >= Top && y <= Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D2D1_ROUNDED_RECT
    {
        public D2D1_RECT_F Rect;
        public float RadiusX;
        public float RadiusY;

        public D2D1_ROUNDED_RECT(D2D1_RECT_F rect, float radius)
        {
            Rect = rect;
            RadiusX = radius;
            RadiusY = radius;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D2D1_ELLIPSE
    {
        public D2D1_POINT_2F Point;
        public float RadiusX;
        public float RadiusY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D2D1_SIZE_U
    {
        public uint Width;
        public uint Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D2D1_PIXEL_FORMAT
    {
        public uint Format;
        public uint AlphaMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D2D1_RENDER_TARGET_PROPERTIES
    {
        public uint Type;
        public D2D1_PIXEL_FORMAT PixelFormat;
        public float DpiX;
        public float DpiY;
        public uint Usage;
        public uint MinLevel;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D2D1_HWND_RENDER_TARGET_PROPERTIES
    {
        public nint Hwnd;
        public D2D1_SIZE_U PixelSize;
        public uint PresentOptions;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D2D1_MATRIX_3X2_F
    {
        public float M11;
        public float M12;
        public float M21;
        public float M22;
        public float M31;
        public float M32;

        public static D2D1_MATRIX_3X2_F Identity => new()
        {
            M11 = 1f,
            M22 = 1f
        };

        public static D2D1_MATRIX_3X2_F Rotation(float degrees, float centerX, float centerY)
        {
            var rad = degrees * MathF.PI / 180f;
            var cos = MathF.Cos(rad);
            var sin = MathF.Sin(rad);
            return new D2D1_MATRIX_3X2_F
            {
                M11 = cos,
                M12 = sin,
                M21 = -sin,
                M22 = cos,
                M31 = centerX - centerX * cos + centerY * sin,
                M32 = centerY - centerX * sin - centerY * cos
            };
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D2D1_STROKE_STYLE_PROPERTIES
    {
        public uint StartCap;
        public uint EndCap;
        public uint DashCap;
        public uint LineJoin;
        public float MiterLimit;
        public uint DashStyle;
        public float DashOffset;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DWRITE_TRIMMING
    {
        public uint Granularity;
        public uint Delimiter;
        public uint DelimiterCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public uint CbSize;
        public RECT RcMonitor;
        public RECT RcWork;
        public uint DwFlags;
    }

    public static void ComRelease(ref void* ptr)
    {
        if (ptr is null)
        {
            return;
        }

        var vtbl = *(nint**)ptr;
        ((delegate* unmanaged[Stdcall]<void*, uint>)vtbl[2])(ptr);
        ptr = null;
    }

    public static bool AreClientAnimationsEnabled()
    {
        var enabled = 1;
        return SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &enabled, 0) && enabled != 0;
    }

    public static string? ShowFolderPicker(nint ownerHwnd, string title, string? initialPath)
    {
        var clsid = ClsidFileOpenDialog;
        var iid = IidFileOpenDialog;
        var hr = CoCreateInstance(&clsid, null, 1, &iid, out var dialogPtr);
        if (hr < 0 || dialogPtr is null)
        {
            return null;
        }

        void* initialItem = null;
        void* resultItem = null;
        char* rawPath = null;
        try
        {
            var vtbl = *(nint**)dialogPtr;

            // IFileDialog::GetOptions (slot 10) / SetOptions (slot 9)
            uint options = 0;
            _ = ((delegate* unmanaged[Stdcall]<void*, uint*, int>)vtbl[10])(dialogPtr, &options);
            const uint FOS_PICKFOLDERS = 0x00000020;
            const uint FOS_FORCEFILESYSTEM = 0x00000040;
            const uint FOS_PATHMUSTEXIST = 0x00000800;
            options |= FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST;
            _ = ((delegate* unmanaged[Stdcall]<void*, uint, int>)vtbl[9])(dialogPtr, options);

            // IFileDialog::SetTitle (slot 17)
            fixed (char* pTitle = title)
            {
                _ = ((delegate* unmanaged[Stdcall]<void*, char*, int>)vtbl[17])(dialogPtr, pTitle);
            }

            if (!string.IsNullOrWhiteSpace(initialPath))
            {
                var probe = initialPath.Trim();
                while (!string.IsNullOrEmpty(probe) && !Directory.Exists(probe))
                {
                    probe = Path.GetDirectoryName(probe) ?? string.Empty;
                }

                if (!string.IsNullOrEmpty(probe))
                {
                    var iidItem = IidShellItem;
                    fixed (char* pInitial = probe)
                    {
                        if (SHCreateItemFromParsingName(pInitial, null, &iidItem, out initialItem) >= 0 && initialItem is not null)
                        {
                            // IFileDialog::SetFolder (slot 12)
                            _ = ((delegate* unmanaged[Stdcall]<void*, void*, int>)vtbl[12])(dialogPtr, initialItem);
                        }
                    }
                }
            }

            // IModalWindow::Show (slot 3)
            var showHr = ((delegate* unmanaged[Stdcall]<void*, nint, int>)vtbl[3])(dialogPtr, ownerHwnd);
            if (showHr < 0)
            {
                return null;
            }

            // IFileDialog::GetResult (slot 20)
            if (((delegate* unmanaged[Stdcall]<void*, void**, int>)vtbl[20])(dialogPtr, &resultItem) < 0 || resultItem is null)
            {
                return null;
            }

            var itemVtbl = *(nint**)resultItem;
            const uint SIGDN_FILESYSPATH = 0x80058000;
            // IShellItem::GetDisplayName (slot 5)
            if (((delegate* unmanaged[Stdcall]<void*, uint, char**, int>)itemVtbl[5])(resultItem, SIGDN_FILESYSPATH, &rawPath) >= 0 &&
                rawPath is not null)
            {
                return new string(rawPath);
            }

            return null;
        }
        finally
        {
            if (rawPath is not null)
            {
                CoTaskMemFree(rawPath);
            }

            ComRelease(ref resultItem);
            ComRelease(ref initialItem);
            ComRelease(ref dialogPtr);
        }
    }

    [LibraryImport("kernel32.dll")]
    public static partial nint GetModuleHandleW(char* lpModuleName);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AttachConsole(uint dwProcessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetProcessDpiAwarenessContext(nint value);

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial ushort RegisterClassExW(WNDCLASSEXW* lpwcx);

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial nint CreateWindowExW(
        uint dwExStyle,
        char* lpClassName,
        char* lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        nint hWndParent,
        nint hMenu,
        nint hInstance,
        nint lpParam);

    [LibraryImport("user32.dll")]
    public static partial nint DefWindowProcW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    public static partial nint FindWindowW(char* lpClassName, char* lpWindowName);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UpdateWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool InvalidateRect(nint hWnd, RECT* lpRect, [MarshalAs(UnmanagedType.Bool)] bool bErase);

    [LibraryImport("user32.dll")]
    public static partial nint BeginPaint(nint hWnd, PAINTSTRUCT* lpPaint);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EndPaint(nint hWnd, PAINTSTRUCT* lpPaint);

    [LibraryImport("user32.dll")]
    public static partial int GetMessageW(MSG* lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool TranslateMessage(MSG* lpMsg);

    [LibraryImport("user32.dll")]
    public static partial nint DispatchMessageW(MSG* lpMsg);

    [LibraryImport("user32.dll")]
    public static partial void PostQuitMessage(int nExitCode);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    public static partial nint SendMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(nint hWnd, RECT* lpRect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetClientRect(nint hWnd, RECT* lpRect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ScreenToClient(nint hWnd, POINT* lpPoint);

    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForSystem();

    [LibraryImport("user32.dll")]
    public static partial nint LoadCursorW(nint hInstance, nint lpCursorName);

    [LibraryImport("user32.dll")]
    public static partial nint LoadIconW(nint hInstance, nint lpIconName);

    [LibraryImport("user32.dll")]
    public static partial nint SetCursor(nint hCursor);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool TrackMouseEvent(TRACKMOUSEEVENT* lpEventTrack);

    [LibraryImport("user32.dll")]
    public static partial nuint SetTimer(nint hWnd, nuint nIDEvent, uint uElapse, nint lpTimerFunc);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool KillTimer(nint hWnd, nuint uIDEvent);

    [LibraryImport("user32.dll")]
    public static partial nint SetFocus(nint hWnd);

    [LibraryImport("user32.dll")]
    public static partial nint GetFocus();

    [LibraryImport("user32.dll")]
    public static partial short GetKeyState(int nVirtKey);

    [LibraryImport("user32.dll")]
    public static partial int GetWindowTextLengthW(nint hWnd);

    [LibraryImport("user32.dll")]
    public static partial int GetWindowTextW(nint hWnd, char* lpString, int nMaxCount);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowTextW(nint hWnd, char* lpString);

    [LibraryImport("user32.dll")]
    public static partial nint MonitorFromPoint(POINT pt, uint dwFlags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetMonitorInfoW(nint hMonitor, MONITORINFO* lpmi);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(POINT* lpPoint);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SystemParametersInfoW(uint uiAction, uint uiParam, void* pvParam, uint fWinIni);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreateSolidBrush(uint color);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteObject(nint ho);

    [LibraryImport("gdi32.dll")]
    public static partial uint SetTextColor(nint hdc, uint color);

    [LibraryImport("gdi32.dll")]
    public static partial uint SetBkColor(nint hdc, uint color);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreateFontW(
        int cHeight,
        int cWidth,
        int cEscapement,
        int cOrientation,
        int cWeight,
        uint bItalic,
        uint bUnderline,
        uint bStrikeOut,
        uint iCharSet,
        uint iOutPrecision,
        uint iClipPrecision,
        uint iQuality,
        uint iPitchAndFamily,
        char* pszFaceName);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetWindowAttribute(nint hwnd, uint dwAttribute, void* pvAttribute, uint cbAttribute);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmExtendFrameIntoClientArea(nint hwnd, MARGINS* pMarInset);

    [LibraryImport("d2d1.dll")]
    public static partial int D2D1CreateFactory(
        uint factoryType,
        Guid* riid,
        void* pFactoryOptions,
        out void* ppIFactory);

    [LibraryImport("dwrite.dll")]
    public static partial int DWriteCreateFactory(
        uint factoryType,
        Guid* iid,
        out void* factory);

    [LibraryImport("ole32.dll")]
    public static partial int CoInitializeEx(nint pvReserved, uint dwCoInit);

    [LibraryImport("ole32.dll")]
    public static partial void CoUninitialize();

    [LibraryImport("ole32.dll")]
    public static partial int CoCreateInstance(
        Guid* rclsid,
        void* pUnkOuter,
        uint dwClsContext,
        Guid* riid,
        out void* ppv);

    [LibraryImport("ole32.dll")]
    public static partial void CoTaskMemFree(void* pv);

    [LibraryImport("shell32.dll")]
    public static partial int SHCreateItemFromParsingName(
        char* pszPath,
        void* pbc,
        Guid* riid,
        out void* ppv);
}
