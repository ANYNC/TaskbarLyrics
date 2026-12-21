using System.Diagnostics;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using TaskbarLyrics.Core.Utilities;
using Media = System.Windows.Media;
using Controls = System.Windows.Controls;
using SystemColors = System.Windows.SystemColors;

namespace TaskbarLyrics.App;

public partial class TrayMenuWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int WhMouseLowLevel = 14;
    private const int WmLeftButtonDown = 0x0201;
    private const int WmRightButtonDown = 0x0204;
    private const int WmMiddleButtonDown = 0x0207;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const int MonitorDpiTypeEffective = 0;
    private const int VkEscape = 0x1B;
    private const uint GetAncestorRoot = 2;
    private const uint PopupRightAlign = 0x0008;
    private const uint PopupBottomAlign = 0x0020;
    private const uint PopupVertical = 0x0040;
    private const uint PopupWorkArea = 0x00010000;
    private const uint SetWindowPositionNoActivate = 0x0010;
    private const uint SetWindowPositionNoOwnerZOrder = 0x0200;
    private static readonly IntPtr TopMostWindow = new(-1);

    private readonly Action _toggleLyricsWindow;
    private readonly Action _toggleTranslation;
    private readonly Action _toggleWordScanning;
    private readonly Action _toggleControlPanel;
    private readonly Func<TrayToggleState> _getToggleState;
    private readonly Action<SpectrumDisplayMode> _setSpectrumDisplayMode;
    private readonly Func<SpectrumDisplayMode> _getSpectrumDisplayMode;
    private readonly Action _openLyricMatching;
    private readonly Action _openSettings;
    private readonly Action _exitApp;
    private readonly Action<bool> _setUseFloatingWindow;
    private readonly Func<bool> _getUseFloatingWindow;
    private bool _initializingDisplayMode = true;
    private bool _commandInvoked;
    private readonly DispatcherTimer _spectrumPopupCloseTimer;
    private readonly LowLevelMouseProc _mouseHookCallback;
    private IntPtr _mouseHook;
    private IntPtr _trayOverflowWindow;
    private IntPtr _trayOverflowInputWindow;

    public TrayMenuWindow(
        Action toggleLyricsWindow,
        string toggleLyricsHotkey,
        Action toggleTranslation,
        string toggleTranslationHotkey,
        Action toggleWordScanning,
        string toggleWordScanningHotkey,
        Action toggleControlPanel,
        Func<TrayToggleState> getToggleState,
        Action<SpectrumDisplayMode> setSpectrumDisplayMode,
        Func<SpectrumDisplayMode> getSpectrumDisplayMode,
        Action openLyricMatching,
        Action openSettings,
        Action exitApp,
        Action<bool> setUseFloatingWindow,
        Func<bool> getUseFloatingWindow,
        string toggleDisplayModeHotkey)
    {
        InitializeComponent();
        AppIconProvider.ApplyWindowIcon(this);
        ApplyTheme();
        _toggleLyricsWindow = toggleLyricsWindow;
        ToggleLyricsHotkeyText.Text = toggleLyricsHotkey;
        ToggleLyricsHotkeyText.Visibility = string.IsNullOrWhiteSpace(toggleLyricsHotkey)
            ? Visibility.Collapsed
            : Visibility.Visible;
        _toggleTranslation = toggleTranslation;
        ToggleTranslationHotkeyText.Text = toggleTranslationHotkey;
        ToggleTranslationHotkeyText.Visibility = string.IsNullOrWhiteSpace(toggleTranslationHotkey)
            ? Visibility.Collapsed
            : Visibility.Visible;
        _toggleWordScanning = toggleWordScanning;
        _toggleControlPanel = toggleControlPanel;
        ToggleWordScanningHotkeyText.Text = toggleWordScanningHotkey;
        ToggleWordScanningHotkeyText.Visibility = string.IsNullOrWhiteSpace(toggleWordScanningHotkey)
            ? Visibility.Collapsed
            : Visibility.Visible;
        _getToggleState = getToggleState;
        _setSpectrumDisplayMode = setSpectrumDisplayMode;
        _getSpectrumDisplayMode = getSpectrumDisplayMode;
        _openLyricMatching = openLyricMatching;
        _openSettings = openSettings;
        _exitApp = exitApp;
        _setUseFloatingWindow = setUseFloatingWindow;
        _getUseFloatingWindow = getUseFloatingWindow;
        ToggleDisplayModeHotkeyText.Text = toggleDisplayModeHotkey;
        ToggleDisplayModeHotkeyText.Visibility = string.IsNullOrWhiteSpace(toggleDisplayModeHotkey)
            ? Visibility.Collapsed
            : Visibility.Visible;
        _mouseHookCallback = OnLowLevelMouseEvent;
        RefreshMenuState();
        SourceInitialized += OnSourceInitialized;
        NativeWindowTheme.ThemeChanged += OnWindowThemeChanged;
        _spectrumPopupCloseTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(140)
        };
        _spectrumPopupCloseTimer.Tick += OnSpectrumPopupCloseTimerTick;
        Closed += (_, _) =>
        {
            _commandInvoked = true;
            NativeWindowTheme.ThemeChanged -= OnWindowThemeChanged;
            UninstallMouseHook();
            _spectrumPopupCloseTimer.Stop();
            SpectrumModePopup.IsOpen = false;
        };
    }

    private void ApplyTheme()
    {
        var light = NativeWindowTheme.IsLight;
        Resources["TrayMenuBackgroundBrush"] = new Media.SolidColorBrush(light
            ? Media.Color.FromRgb(248, 250, 252)
            : Media.Color.FromRgb(30, 30, 30));
        Resources["TrayMenuHoverBrush"] = new Media.SolidColorBrush(light
            ? Media.Color.FromRgb(229, 234, 242)
            : Media.Color.FromRgb(48, 48, 48));
        Resources["TrayMenuPressedBrush"] = new Media.SolidColorBrush(light
            ? Media.Color.FromRgb(218, 226, 237)
            : Media.Color.FromRgb(58, 58, 58));
        Resources["TrayMenuTextBrush"] = new Media.SolidColorBrush(light
            ? Media.Color.FromRgb(15, 23, 42)
            : Media.Colors.White);
        Resources["TrayMenuMutedTextBrush"] = new Media.SolidColorBrush(light
            ? Media.Color.FromRgb(100, 116, 139)
            : Media.Color.FromRgb(180, 180, 180));
        Resources["TrayMenuSeparatorBrush"] = new Media.SolidColorBrush(light
            ? Media.Color.FromRgb(218, 226, 237)
            : Media.Color.FromRgb(74, 74, 74));
        Resources["TrayModeTrackBrush"] = SystemParameters.HighContrast ? SystemColors.WindowBrush
            : new Media.SolidColorBrush(light ? Media.Color.FromRgb(229, 231, 235) : Media.Color.FromRgb(20, 20, 20));
        Resources["TrayModeSelectedBrush"] = SystemParameters.HighContrast ? SystemColors.HighlightBrush
            : new Media.SolidColorBrush(light ? Media.Colors.White : Media.Color.FromRgb(66, 66, 66));
        Resources["TrayModeForegroundBrush"] = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Resources["TrayMenuTextBrush"];
        Resources["TrayModeSelectedForegroundBrush"] = SystemParameters.HighContrast ? SystemColors.HighlightTextBrush : Resources["TrayMenuTextBrush"];
        var highContrast = SystemParameters.HighContrast;
        var thumb = new Media.SolidColorBrush(light ? Media.Color.FromRgb(250, 250, 250) : Media.Color.FromRgb(9, 9, 9));
        Resources["TraySwitchTrackBrush"] = highContrast ? SystemColors.WindowBrush
            : new Media.SolidColorBrush(light ? Media.Color.FromRgb(240, 240, 240) : Media.Color.FromRgb(38, 38, 38));
        Resources["TraySwitchBorderBrush"] = highContrast ? SystemColors.WindowTextBrush
            : new Media.SolidColorBrush(light ? Media.Color.FromArgb(38, 0, 0, 0) : Media.Color.FromArgb(38, 255, 255, 255));
        Resources["TraySwitchCheckedBrush"] = highContrast ? SystemColors.HighlightBrush
            : new Media.SolidColorBrush(light ? Media.Color.FromRgb(23, 23, 23) : Media.Color.FromRgb(229, 229, 229));
        Resources["TraySwitchThumbBrush"] = highContrast ? SystemColors.WindowTextBrush : thumb;
        Resources["TraySwitchCheckedThumbBrush"] = highContrast ? SystemColors.HighlightTextBrush : thumb;
        if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast)
        {
            SpectrumModePopup.PopupAnimation = PopupAnimation.None;
        }
    }

    private void OnWindowThemeChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.HasShutdownStarted)
        {
            Dispatcher.BeginInvoke(ApplyTheme);
        }
    }

    public void ShowAt(System.Drawing.Point invocationPoint)
    {
        _trayOverflowWindow = FindTrayOverflowWindow(invocationPoint);
        _trayOverflowInputWindow = FindTrayOverflowInputWindow(_trayOverflowWindow);
        var placement = CalculatePlacement(invocationPoint);
        const double popupWidth = 210;
        const double popupGap = 1;
        var popupPhysicalWidth = ScaleToPhysical(popupWidth, placement.Dpi);
        var rightSpace = placement.WorkArea.Right - placement.Bounds.Right;
        var leftSpace = placement.Bounds.Left - placement.WorkArea.Left;
        var openPopupRight = rightSpace >= popupPhysicalWidth || rightSpace >= leftSpace;
        SpectrumModePopup.Placement = openPopupRight ? PlacementMode.Right : PlacementMode.Left;
        SpectrumModePopup.HorizontalOffset = openPopupRight ? popupGap : -popupGap;

        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        PositionWindow(hwnd, placement.Bounds);
        var animateOpening = SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        MenuSurface.Opacity = animateOpening ? 0 : 1;
        Show();
        PositionWindow(hwnd, placement.Bounds);
        // Keep focus with the shell: activating this menu dismisses the tray overflow flyout.
        if (animateOpening)
        {
            var animation = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120))
            {
                EasingFunction = new QuadraticEase
                {
                    EasingMode = EasingMode.EaseOut
                }
            };
            MenuSurface.BeginAnimation(OpacityProperty, animation, HandoffBehavior.SnapshotAndReplace);
        }
    }

    private PopupPlacement CalculatePlacement(System.Drawing.Point invocationPoint)
    {
        var anchor = new NativePoint(invocationPoint.X, invocationPoint.Y);
        var excludeBounds = new NativeRect(anchor.X, anchor.Y, anchor.X + 1, anchor.Y + 1);
        var monitor = MonitorFromPoint(anchor, MonitorDefaultToNearest);
        var monitorInfo = GetMonitorInformation(monitor);
        var dpi = GetEffectiveDpi(monitor);
        var size = new NativeSize(
            ScaleToPhysical(Width, dpi),
            ScaleToPhysical(Height, dpi));
        var edge = ResolveTaskbarEdge(monitorInfo, anchor);
        var flags = GetPlacementFlags(edge);

        if (!CalculatePopupWindowPosition(
                ref anchor,
                ref size,
                flags,
                ref excludeBounds,
                out var popupBounds))
        {
            popupBounds = ClampToWorkArea(anchor, size, monitorInfo.WorkArea);
        }

        return new PopupPlacement(popupBounds, monitorInfo.WorkArea, dpi);
    }

    private static MonitorInfo GetMonitorInformation(IntPtr monitor)
    {
        var info = new MonitorInfo
        {
            Size = Marshal.SizeOf<MonitorInfo>()
        };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            throw new InvalidOperationException("无法获取托盘菜单所在显示器的信息。");
        }

        return info;
    }

    private static uint GetEffectiveDpi(IntPtr monitor)
    {
        return monitor != IntPtr.Zero &&
            GetDpiForMonitor(monitor, MonitorDpiTypeEffective, out var dpiX, out _) == 0 &&
            dpiX > 0
                ? dpiX
                : 96;
    }

    private static int ScaleToPhysical(double value, uint dpi)
    {
        return Math.Max(1, (int)Math.Ceiling(value * dpi / 96.0));
    }

    private static TaskbarEdge ResolveTaskbarEdge(MonitorInfo monitor, NativePoint anchor)
    {
        if (monitor.WorkArea.Bottom < monitor.MonitorArea.Bottom)
        {
            return TaskbarEdge.Bottom;
        }

        if (monitor.WorkArea.Top > monitor.MonitorArea.Top)
        {
            return TaskbarEdge.Top;
        }

        if (monitor.WorkArea.Left > monitor.MonitorArea.Left)
        {
            return TaskbarEdge.Left;
        }

        if (monitor.WorkArea.Right < monitor.MonitorArea.Right)
        {
            return TaskbarEdge.Right;
        }

        var distances = new (TaskbarEdge Edge, int Distance)[]
        {
            (TaskbarEdge.Left, Math.Abs(anchor.X - monitor.MonitorArea.Left)),
            (TaskbarEdge.Right, Math.Abs(monitor.MonitorArea.Right - anchor.X)),
            (TaskbarEdge.Top, Math.Abs(anchor.Y - monitor.MonitorArea.Top)),
            (TaskbarEdge.Bottom, Math.Abs(monitor.MonitorArea.Bottom - anchor.Y))
        };
        return distances.MinBy(entry => entry.Distance).Edge;
    }

    private static uint GetPlacementFlags(TaskbarEdge edge)
    {
        return edge switch
        {
            TaskbarEdge.Top => PopupRightAlign | PopupVertical | PopupWorkArea,
            TaskbarEdge.Left => PopupVertical | PopupWorkArea,
            TaskbarEdge.Right => PopupRightAlign | PopupVertical | PopupWorkArea,
            _ => PopupRightAlign | PopupBottomAlign | PopupVertical | PopupWorkArea
        };
    }

    private static NativeRect ClampToWorkArea(NativePoint anchor, NativeSize size, NativeRect workArea)
    {
        var left = Math.Clamp(anchor.X - size.Width, workArea.Left, workArea.Right - size.Width);
        var top = Math.Clamp(anchor.Y - size.Height, workArea.Top, workArea.Bottom - size.Height);
        return new NativeRect(left, top, left + size.Width, top + size.Height);
    }

    private static void PositionWindow(IntPtr hwnd, NativeRect bounds)
    {
        _ = SetWindowPos(
            hwnd,
            TopMostWindow,
            bounds.Left,
            bounds.Top,
            bounds.Right - bounds.Left,
            bounds.Bottom - bounds.Top,
            SetWindowPositionNoActivate | SetWindowPositionNoOwnerZOrder);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var style = GetWindowLong(hwnd, GwlExStyle);
        _ = SetWindowLong(hwnd, GwlExStyle, style | WsExNoActivate | WsExToolWindow);
        _mouseHook = SetWindowsHookEx(WhMouseLowLevel, _mouseHookCallback, GetModuleHandle(null), 0);
    }

    private IntPtr OnLowLevelMouseEvent(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && IsMouseButtonDownMessage(message))
        {
            var hookData = Marshal.PtrToStructure<LowLevelMouseHookData>(data);
            var clickPoint = new System.Drawing.Point(hookData.Point.X, hookData.Point.Y);
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (IsVisible && !IsPointInsideMenuSurface(clickPoint))
                {
                    Close();
                }
            }, DispatcherPriority.Input);
        }

        return CallNextHookEx(_mouseHook, code, message, data);
    }

    private static bool IsMouseButtonDownMessage(IntPtr message)
    {
        var value = message.ToInt64();
        return value is WmLeftButtonDown or WmRightButtonDown or WmMiddleButtonDown;
    }

    private bool IsPointInsideMenuSurface(System.Drawing.Point point)
    {
        return IsPointInsideElement(MenuSurface, point) ||
            SpectrumModePopup.IsOpen &&
            SpectrumModePopup.Child is FrameworkElement popupChild &&
            IsPointInsideElement(popupChild, point);
    }

    private static bool IsPointInsideElement(FrameworkElement element, System.Drawing.Point point)
    {
        var topLeft = element.PointToScreen(new System.Windows.Point(0, 0));
        var dpi = PresentationSource.FromVisual(element)?.CompositionTarget?.TransformToDevice ?? System.Windows.Media.Matrix.Identity;
        var width = element.ActualWidth * dpi.M11;
        var height = element.ActualHeight * dpi.M22;
        return point.X >= topLeft.X &&
            point.X <= topLeft.X + width &&
            point.Y >= topLeft.Y &&
            point.Y <= topLeft.Y + height;
    }

    private void DisplayModeButton_Checked(object sender, RoutedEventArgs e)
    {
        if (!_initializingDisplayMode) SelectDisplayMode(ReferenceEquals(sender, FloatingModeButton));
    }

    private void SelectDisplayMode(bool useFloatingWindow)
    {
        if (useFloatingWindow != _getUseFloatingWindow()) _setUseFloatingWindow(useFloatingWindow);
        RefreshMenuState();
    }

    private void RefreshMenuState()
    {
        if (_commandInvoked) return;
        var state = _getToggleState();
        LyricsSwitch.IsChecked = state.Lyrics;
        TranslationSwitch.IsChecked = state.Translation;
        WordScanningSwitch.IsChecked = state.WordScanning;
        ControlPanelSwitch.IsChecked = state.ControlPanel;
        var floating = _getUseFloatingWindow();
        _initializingDisplayMode = true;
        TaskbarModeButton.IsChecked = !floating;
        FloatingModeButton.IsChecked = floating;
        _initializingDisplayMode = false;
        SyncSpectrumModeChecks(_getSpectrumDisplayMode());
    }

    private void DisplayModeButton_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key is System.Windows.Input.Key.Left or System.Windows.Input.Key.Right)
        {
            (e.Key == System.Windows.Input.Key.Left ? TaskbarModeButton : FloatingModeButton).Focus();
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Enter)
        {
            SelectDisplayMode(ReferenceEquals(sender, FloatingModeButton));
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Escape)
        {
            InvokeCommand(() => { });
            e.Handled = true;
        }
    }

    private void ToggleLyricsButton_Click(object sender, RoutedEventArgs e)
    {
        InvokeToggle(_toggleLyricsWindow);
    }

    private void ToggleTranslationButton_Click(object sender, RoutedEventArgs e)
    {
        InvokeToggle(_toggleTranslation);
    }

    private void ToggleWordScanningButton_Click(object sender, RoutedEventArgs e)
    {
        InvokeToggle(_toggleWordScanning);
    }

    private void ToggleControlPanelButton_Click(object sender, RoutedEventArgs e)
    {
        InvokeToggle(_toggleControlPanel);
    }

    private void InvokeToggle(Action toggle)
    {
        toggle();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RefreshMenuState));
    }

    private void SpectrumMenuButton_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _spectrumPopupCloseTimer.Stop();
        SpectrumModePopup.IsOpen = true;
    }

    private void SpectrumMenuButton_Click(object sender, RoutedEventArgs e)
    {
        _spectrumPopupCloseTimer.Stop();
        SpectrumModePopup.IsOpen = true;
    }

    private void SpectrumMenuButton_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        ScheduleSpectrumPopupClose();
    }

    private void SpectrumModePopup_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _spectrumPopupCloseTimer.Stop();
    }

    private void SpectrumModePopup_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        ScheduleSpectrumPopupClose();
    }

    private void ScheduleSpectrumPopupClose()
    {
        _spectrumPopupCloseTimer.Stop();
        _spectrumPopupCloseTimer.Start();
    }

    private void OnSpectrumPopupCloseTimerTick(object? sender, EventArgs e)
    {
        _spectrumPopupCloseTimer.Stop();
        if (!SpectrumMenuButton.IsMouseOver &&
            SpectrumModePopup.Child is FrameworkElement popupChild &&
            !popupChild.IsMouseOver)
        {
            SpectrumModePopup.IsOpen = false;
        }
    }

    private void SpectrumModeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Controls.Button { Tag: string modeName })
        {
            return;
        }

        if (Enum.TryParse<SpectrumDisplayMode>(modeName, out var mode))
        {
            _setSpectrumDisplayMode(mode);
            RefreshMenuState();
        }
    }

    private void LyricMatchingButton_Click(object sender, RoutedEventArgs e)
    {
        _openLyricMatching();
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        _openSettings();
    }

    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        InvokeCommand(_exitApp);
    }

    private void InvokeCommand(Action command)
    {
        if (_commandInvoked) return;
        _commandInvoked = true;
        var trayOverflowWindow = _trayOverflowWindow;
        var trayOverflowInputWindow = _trayOverflowInputWindow;
        var dispatcher = Application.Current?.Dispatcher ?? Dispatcher;
        SpectrumModePopup.IsOpen = false;
        Close();
        DismissTrayOverflow(trayOverflowWindow, trayOverflowInputWindow);
        if (trayOverflowWindow != IntPtr.Zero && IsWindow(trayOverflowWindow) && IsWindowVisible(trayOverflowWindow))
        {
            TaskObserver.Observe(
                InvokeAfterTrayOverflowDismissedAsync(trayOverflowWindow, dispatcher, command),
                "tray menu command after overflow dismissal");
            return;
        }

        command();
    }

    private static async Task InvokeAfterTrayOverflowDismissedAsync(
        IntPtr trayOverflowWindow,
        Dispatcher dispatcher,
        Action command)
    {
        await WaitForWindowDismissalAsync(
            () => IsWindow(trayOverflowWindow) && IsWindowVisible(trayOverflowWindow),
            TimeSpan.FromMilliseconds(150),
            TimeSpan.FromMilliseconds(15));
        if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
        {
            await dispatcher.InvokeAsync(command);
        }
    }

    internal static async Task WaitForWindowDismissalAsync(
        Func<bool> isStillVisible,
        TimeSpan timeout,
        TimeSpan pollInterval)
    {
        var stopwatch = Stopwatch.StartNew();
        while (isStillVisible() && stopwatch.Elapsed < timeout)
        {
            await Task.Delay(pollInterval);
        }
    }

    private void SyncSpectrumModeChecks(SpectrumDisplayMode mode)
    {
        SpectrumDisabledCheck.Visibility = mode == SpectrumDisplayMode.Disabled ? Visibility.Visible : Visibility.Hidden;
        SpectrumPureMusicCheck.Visibility = mode == SpectrumDisplayMode.PureMusicOnly
            ? Visibility.Visible
            : Visibility.Hidden;
        SpectrumNoLyricsCheck.Visibility = mode == SpectrumDisplayMode.PureMusicOrNoLyrics
            ? Visibility.Visible
            : Visibility.Hidden;
        SpectrumAlwaysCheck.Visibility = mode == SpectrumDisplayMode.Always
            ? Visibility.Visible
            : Visibility.Hidden;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int hookId, LowLevelMouseProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    private static IntPtr FindTrayOverflowWindow(System.Drawing.Point invocationPoint)
    {
        var point = new NativePoint(invocationPoint.X, invocationPoint.Y);
        var root = GetAncestor(WindowFromPoint(point), GetAncestorRoot);
        if (IsTrayOverflowWindow(root))
        {
            return root;
        }

        var result = IntPtr.Zero;
        _ = EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) &&
                IsTrayOverflowWindow(hwnd) &&
                GetWindowRect(hwnd, out var bounds) &&
                bounds.Contains(point))
            {
                result = hwnd;
                return false;
            }

            return true;
        }, IntPtr.Zero);
        return result;
    }

    private static bool IsTrayOverflowWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var className = new char[128];
        return GetClassName(hwnd, className, className.Length) > 0 &&
            new string(className).TrimEnd('\0') is "TopLevelWindowForOverflowXamlIsland" or "NotifyIconOverflowWindow";
    }

    private static IntPtr FindTrayOverflowInputWindow(IntPtr trayOverflowWindow)
    {
        if (trayOverflowWindow == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var threadId = GetWindowThreadProcessId(trayOverflowWindow, out _);
        var info = new GuiThreadInfo
        {
            Size = Marshal.SizeOf<GuiThreadInfo>()
        };
        if (threadId == 0 ||
            !GetGUIThreadInfo(threadId, ref info) ||
            info.Focus == IntPtr.Zero ||
            GetAncestor(info.Focus, GetAncestorRoot) != trayOverflowWindow)
        {
            return trayOverflowWindow;
        }

        return info.Focus;
    }

    private static void DismissTrayOverflow(
        IntPtr trayOverflowWindow,
        IntPtr trayOverflowInputWindow)
    {
        if (trayOverflowWindow == IntPtr.Zero || !IsWindow(trayOverflowWindow))
        {
            return;
        }

        var inputWindow = trayOverflowInputWindow != IntPtr.Zero && IsWindow(trayOverflowInputWindow)
            ? trayOverflowInputWindow
            : trayOverflowWindow;
        _ = PostMessage(inputWindow, WmKeyDown, (IntPtr)VkEscape, IntPtr.Zero);
        _ = PostMessage(inputWindow, WmKeyUp, (IntPtr)VkEscape, IntPtr.Zero);
    }

    private void UninstallMouseHook()
    {
        if (_mouseHook == IntPtr.Zero)
        {
            return;
        }

        _ = UnhookWindowsHookEx(_mouseHook);
        _mouseHook = IntPtr.Zero;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(NativePoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, [Out] char[] className, int maximumCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo monitorInfo);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CalculatePopupWindowPosition(
        ref NativePoint anchorPoint,
        ref NativeSize windowSize,
        uint flags,
        ref NativeRect excludeRect,
        out NativeRect popupWindowPosition);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hwnd,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public NativePoint(int x, int y)
        {
            X = x;
            Y = y;
        }

        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public NativeSize(int width, int height)
        {
            Width = width;
            Height = height;
        }

        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public NativeRect(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly bool Contains(NativePoint point)
        {
            return point.X >= Left && point.X < Right && point.Y >= Top && point.Y < Bottom;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect MonitorArea;
        public NativeRect WorkArea;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size;
        public uint Flags;
        public IntPtr Active;
        public IntPtr Focus;
        public IntPtr Capture;
        public IntPtr MenuOwner;
        public IntPtr MoveSize;
        public IntPtr Caret;
        public NativeRect CaretBounds;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LowLevelMouseHookData
    {
        public NativePoint Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    private delegate IntPtr LowLevelMouseProc(int code, IntPtr message, IntPtr data);

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr parameter);

    private readonly record struct PopupPlacement(NativeRect Bounds, NativeRect WorkArea, uint Dpi);

    private enum TaskbarEdge
    {
        Left,
        Top,
        Right,
        Bottom
    }
}
