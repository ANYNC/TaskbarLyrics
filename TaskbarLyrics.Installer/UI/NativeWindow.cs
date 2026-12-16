using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TaskbarLyrics.Installer.Core;
using static TaskbarLyrics.Installer.UI.NativeInterop;

namespace TaskbarLyrics.Installer.UI;

internal sealed unsafe class NativeWindow : IDisposable
{
    private const nuint AnimationTimerId = 1;
    private const int EditControlId = 1001;
    private const string WindowClassName = "TaskbarLyricsInstallerWindowV1";

    private static NativeWindow? s_activeInstance;

    private readonly InstallerViewModel _vm;
    private readonly InstallEngine _engine;
    private readonly IWindowsIntegration _windows;
    private readonly string _installerExecutablePath;
    private readonly PayloadMetadata? _payload;
    private readonly bool _noLaunch;
    private readonly D2DRenderer _renderer;
    private readonly AnimationState _anim = new();

    private InstallerTheme _theme;
    private nint _hwnd;
    private nint _editHwnd;
    private nint _editFont;
    private nint _editBgBrush;
    private nint _arrowCursor;
    private nint _ibeamCursor;
    private nint _handCursor;
    private uint _dpi = 96;
    private bool _trackingMouse;
    private bool _suppressEditChange;
    private bool _editVisible;
    private bool _editingDirectory;
    private bool _animationTimerRunning;
    private long _lastAnimTick;

    private ControlId _hovered = ControlId.None;
    private ControlId _pressed = ControlId.None;
    private ControlId _focused = ControlId.None;
    private bool _keyboardFocusVisible;

    private CancellationTokenSource? _operationCts;
    private InstallProgress? _pendingProgress;
    private InstallResult? _pendingResult;
    private bool _pendingAllowConflictPrompt;
    private InstallResult? _deferredSuccessResult;
    private float _completionHoldSeconds;
    private readonly object _asyncGate = new();

    public NativeWindow(
        InstallerViewModel viewModel,
        InstallEngine engine,
        IWindowsIntegration windows,
        string installerExecutablePath,
        PayloadMetadata? payload,
        bool noLaunch)
    {
        _vm = viewModel;
        _engine = engine;
        _windows = windows;
        _installerExecutablePath = installerExecutablePath;
        _payload = payload;
        _noLaunch = noLaunch;
        _theme = InstallerTheme.DetectSystemTheme();
        _renderer = new D2DRenderer(viewModel.Strings.Language);

        _anim.SnapToViewModel(_vm);
        _anim.SyncInternalRefs();
    }

    public int Run()
    {
        s_activeInstance = this;
        try
        {
            _arrowCursor = LoadCursorW(0, IDC_ARROW);
            _ibeamCursor = LoadCursorW(0, IDC_IBEAM);
            _handCursor = LoadCursorW(0, IDC_HAND);

            var hInstance = GetModuleHandleW(null);
            RegisterWindowClass(hInstance);

            _dpi = Math.Max(96u, GetDpiForSystem());
            var scale = _dpi / 96f;
            var widthPx = (int)MathF.Round(D2DRenderer.WindowWidthDip * scale);
            var heightPx = (int)MathF.Round(D2DRenderer.ComputeLogicalHeight(_vm, _anim) * scale);

            var (x, y) = ComputeCenteredPosition(widthPx, heightPx);
            var style = unchecked((uint)(WS_POPUP | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX | WS_CLIPCHILDREN));

            fixed (char* pClass = WindowClassName)
            fixed (char* pTitle = _vm.Strings.WindowTitle)
            {
                _hwnd = CreateWindowExW(
                    0,
                    pClass,
                    pTitle,
                    style,
                    x,
                    y,
                    widthPx,
                    heightPx,
                    0,
                    0,
                    hInstance,
                    0);
            }

            if (_hwnd == 0)
            {
                throw new InvalidOperationException("Failed to create installer native window.");
            }

            _dpi = Math.Max(96u, GetDpiForWindow(_hwnd));
            ApplyDwmAttributes();
            CreateNativeEditControl(hInstance);
            SyncWindowSize(recenter: true);

            ShowWindow(_hwnd, SW_SHOW);
            UpdateWindow(_hwnd);

            MSG msg;
            while (GetMessageW(&msg, 0, 0, 0) > 0)
            {
                if (msg.Message == WM_KEYDOWN && HandleDialogNavigationKey((int)msg.WParam, msg.Hwnd))
                {
                    continue;
                }

                TranslateMessage(&msg);
                DispatchMessageW(&msg);
            }

            return (int)msg.WParam;
        }
        finally
        {
            s_activeInstance = null;
        }
    }

    private static void RegisterWindowClass(nint hInstance)
    {
        var icon = LoadIconW(hInstance, AppIconResourceId);
        fixed (char* pClass = WindowClassName)
        {
            var wc = new WNDCLASSEXW
            {
                CbSize = (uint)sizeof(WNDCLASSEXW),
                Style = 0x0003, // CS_HREDRAW | CS_VREDRAW
                LpfnWndProc = &StaticWndProc,
                HInstance = hInstance,
                HIcon = icon,
                HIconSm = icon,
                HCursor = LoadCursorW(0, IDC_ARROW),
                LpszClassName = pClass
            };
            _ = RegisterClassExW(&wc);
        }
    }

    private void ApplyDwmAttributes()
    {
        var dark = _theme.IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(_hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, sizeof(int));

        var corner = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(_hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, &corner, sizeof(int));

        var borderColor = _theme.WindowBorder.ToColorRef();
        _ = DwmSetWindowAttribute(_hwnd, DWMWA_BORDER_COLOR, &borderColor, sizeof(uint));

        var margins = new MARGINS { LeftWidth = 1, RightWidth = 1, TopHeight = 1, BottomHeight = 1 };
        _ = DwmExtendFrameIntoClientArea(_hwnd, &margins);
    }

    private void CreateNativeEditControl(nint hInstance)
    {
        var style = (uint)(WS_CHILD | WS_TABSTOP | ES_AUTOHSCROLL | ES_LEFT);
        fixed (char* pEditClass = "EDIT")
        fixed (char* pText = _vm.InstallDirectory)
        {
            _editHwnd = CreateWindowExW(
                0,
                pEditClass,
                pText,
                style,
                0,
                0,
                100,
                20,
                _hwnd,
                EditControlId,
                hInstance,
                0);
        }

        UpdateEditResources();
    }

    private void UpdateEditResources()
    {
        if (_editFont != 0)
        {
            DeleteObject(_editFont);
            _editFont = 0;
        }

        if (_editBgBrush != 0)
        {
            DeleteObject(_editBgBrush);
            _editBgBrush = 0;
        }

        var fontHeight = -(int)MathF.Round(12f * _dpi / 96f);
        fixed (char* pFace = "Consolas")
        {
            // ANTIALIASED_QUALITY (4) gives clean grayscale AA matching Direct2D without RGB ClearType fringes
            _editFont = CreateFontW(fontHeight, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 4, 0, pFace);
        }

        _editBgBrush = CreateSolidBrush(_theme.InputBg.ToColorRef());
        if (_editHwnd != 0 && _editFont != 0)
        {
            SendMessageW(_editHwnd, WM_SETFONT, (nuint)_editFont, 1);
            SendMessageW(_editHwnd, EM_SETMARGINS, 0x0003, 0);
        }
    }

    private void BeginDirectoryEdit(bool selectAll)
    {
        if (_editHwnd == 0 || !_vm.OptionsOpen || _vm.Page != InstallerPage.Ready || _vm.Mode != InstallOperationMode.Install)
        {
            return;
        }

        _editingDirectory = true;
        _focused = ControlId.DirectoryInput;
        SyncNativeEditPlacement();
        if (_editVisible)
        {
            SetFocus(_editHwnd);
            if (selectAll)
            {
                SendMessageW(_editHwnd, EM_SETSEL, 0, -1);
            }
            else
            {
                var len = _vm.InstallDirectory.Length;
                SendMessageW(_editHwnd, EM_SETSEL, (nuint)len, len);
            }
        }

        RequestRedraw();
    }

    private void EndDirectoryEdit()
    {
        if (!_editingDirectory && !_editVisible)
        {
            return;
        }

        _editingDirectory = false;
        if (_focused == ControlId.DirectoryInput)
        {
            _focused = ControlId.None;
        }

        SyncNativeEditPlacement();
        RequestRedraw();
    }

    private void SyncNativeEditPlacement()
    {
        if (_editHwnd == 0)
        {
            return;
        }

        var shouldShow = _editingDirectory &&
                         _vm.Page == InstallerPage.Ready &&
                         _vm.Mode == InstallOperationMode.Install &&
                         _vm.OptionsOpen &&
                         _anim.OptionsRaw >= 0.999f &&
                         _renderer.DirectoryInputBounds.Width > 20f;

        if (!shouldShow)
        {
            if (_editVisible)
            {
                if (GetFocus() == _editHwnd)
                {
                    SetFocus(_hwnd);
                }

                ShowWindow(_editHwnd, SW_HIDE);
                _editVisible = false;
            }

            return;
        }

        var scale = _dpi / 96f;
        var bounds = _renderer.DirectoryInputBounds;
        var x = (int)MathF.Round((bounds.Left + 9f) * scale);
        var y = (int)MathF.Round((bounds.Top + 8f) * scale);
        var w = Math.Max(10, (int)MathF.Round((bounds.Width - 18f) * scale));
        var h = Math.Max(12, (int)MathF.Round(16f * scale));

        SetWindowPos(_editHwnd, 0, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
        if (!_editVisible)
        {
            SetEditTextSilently(_vm.InstallDirectory);
            ShowWindow(_editHwnd, SW_SHOW);
            _editVisible = true;
        }
    }

    private void SetEditTextSilently(string text)
    {
        if (_editHwnd == 0)
        {
            return;
        }

        _suppressEditChange = true;
        try
        {
            fixed (char* pText = text)
            {
                SetWindowTextW(_editHwnd, pText);
            }
        }
        finally
        {
            _suppressEditChange = false;
        }
    }

    private string ReadEditText()
    {
        if (_editHwnd == 0)
        {
            return _vm.InstallDirectory;
        }

        var len = GetWindowTextLengthW(_editHwnd);
        if (len <= 0)
        {
            return string.Empty;
        }

        var buffer = new char[len + 1];
        fixed (char* pBuf = buffer)
        {
            var copied = GetWindowTextW(_editHwnd, pBuf, buffer.Length);
            return new string(pBuf, 0, Math.Clamp(copied, 0, len));
        }
    }

    private static (int X, int Y) ComputeCenteredPosition(int widthPx, int heightPx)
    {
        POINT cursor;
        GetCursorPos(&cursor);
        var monitor = MonitorFromPoint(cursor, 2 /* MONITOR_DEFAULTTONEAREST */);
        var mi = new MONITORINFO { CbSize = (uint)sizeof(MONITORINFO) };
        if (GetMonitorInfoW(monitor, &mi))
        {
            var workW = mi.RcWork.Right - mi.RcWork.Left;
            var workH = mi.RcWork.Bottom - mi.RcWork.Top;
            return (
                mi.RcWork.Left + Math.Max(0, (workW - widthPx) / 2),
                mi.RcWork.Top + Math.Max(0, (workH - heightPx) / 2));
        }

        return (200, 160);
    }

    private void SyncWindowSize(bool recenter = false)
    {
        if (_hwnd == 0)
        {
            return;
        }

        var scale = _dpi / 96f;
        var targetW = (int)MathF.Round(D2DRenderer.WindowWidthDip * scale);
        var targetH = (int)MathF.Round(D2DRenderer.ComputeLogicalHeight(_vm, _anim) * scale);

        RECT current;
        GetWindowRect(_hwnd, &current);
        var curW = current.Right - current.Left;
        var curH = current.Bottom - current.Top;

        if (!recenter && curW == targetW && curH == targetH)
        {
            return;
        }

        var flags = SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOREDRAW;
        if (recenter)
        {
            var (x, y) = ComputeCenteredPosition(targetW, targetH);
            SetWindowPos(_hwnd, 0, x, y, targetW, targetH, flags | SWP_FRAMECHANGED);
        }
        else
        {
            SetWindowPos(_hwnd, 0, current.Left, current.Top, targetW, targetH, flags | SWP_NOMOVE);
        }

        _renderer.Resize((uint)targetW, (uint)targetH, _dpi);
    }

    private void RequestRedraw()
    {
        if (_hwnd != 0)
        {
            InvalidateRect(_hwnd, null, false);
        }
    }

    private void EnsureAnimationRunning()
    {
        if (!AreClientAnimationsEnabled())
        {
            _anim.Step(1f, _vm, _hovered, animationsEnabled: false);
            SyncWindowSize();
            RequestRedraw();
            SyncNativeEditPlacement();
            return;
        }

        if (_animationTimerRunning || _hwnd == 0)
        {
            return;
        }

        _lastAnimTick = Stopwatch.GetTimestamp();
        SetTimer(_hwnd, AnimationTimerId, 14, 0);
        _animationTimerRunning = true;
    }

    private void StopAnimationTimer()
    {
        if (!_animationTimerRunning || _hwnd == 0)
        {
            return;
        }

        KillTimer(_hwnd, AnimationTimerId);
        _animationTimerRunning = false;
    }

    private void OnAnimationTick()
    {
        var now = Stopwatch.GetTimestamp();
        var dt = (float)((now - _lastAnimTick) / (double)Stopwatch.Frequency);
        _lastAnimTick = now;
        dt = Math.Clamp(dt, 0.001f, 0.05f);

        // Hide native EDIT immediately during expand/collapse tween to prevent flicker
        if (_editVisible && _anim.OptionsRaw < 0.999f)
        {
            SyncNativeEditPlacement();
        }

        var animationsEnabled = AreClientAnimationsEnabled();
        var stillActive = _anim.Step(dt, _vm, _hovered, animationsEnabled);

        if (_deferredSuccessResult is not null)
        {
            if (_anim.DisplayedProgress >= 0.998f)
            {
                _anim.DisplayedProgress = 1f;
                _completionHoldSeconds -= dt;
                if (_completionHoldSeconds <= 0f)
                {
                    var finished = _deferredSuccessResult;
                    _deferredSuccessResult = null;
                    _vm.ApplyOutcome(finished, allowRunningConflictPrompt: false);
                    _anim.TriggerPageTransition(animationsEnabled);
                    stillActive = true;
                }
                else
                {
                    stillActive = true;
                }
            }
            else
            {
                stillActive = true;
            }
        }

        SyncWindowSize();
        RequestRedraw();
        SyncNativeEditPlacement();

        if (!stillActive)
        {
            StopAnimationTimer();
        }
    }

    private bool HandleDialogNavigationKey(int vk, nint targetHwnd)
    {
        if (vk == VK_ESCAPE)
        {
            if (_editingDirectory)
            {
                EndDirectoryEdit();
                return true;
            }

            if (_vm.Page == InstallerPage.Ready && _vm.OptionsOpen)
            {
                ToggleOptions();
                return true;
            }

            if (_vm.CanCloseWindow)
            {
                HandleCloseRequest();
            }

            return true;
        }

        if (vk == VK_RETURN)
        {
            if (targetHwnd == _editHwnd)
            {
                EndDirectoryEdit();
                if (_vm.CanStartPrimaryAction)
                {
                    StartOperation(allowForceClose: false);
                }

                return true;
            }

            if (_focused != ControlId.None)
            {
                ActivateControl(_focused);
                return true;
            }

            if (_vm.Page == InstallerPage.Ready && _vm.CanStartPrimaryAction)
            {
                StartOperation(allowForceClose: false);
                return true;
            }

            if (_vm.Page == InstallerPage.Done)
            {
                ActivateControl(_vm.IsUninstall ? ControlId.SecondaryAction : ControlId.PrimaryAction);
                return true;
            }

            return false;
        }

        if (vk == VK_SPACE && targetHwnd != _editHwnd && _focused != ControlId.None)
        {
            ActivateControl(_focused);
            return true;
        }

        if (vk == VK_TAB)
        {
            var reverse = (GetKeyState(VK_SHIFT) & 0x8000) != 0;
            CycleFocus(reverse);
            return true;
        }

        return false;
    }

    private void CycleFocus(bool reverse)
    {
        var candidates = new List<ControlId>();
        foreach (var ctl in _renderer.HitControls)
        {
            if (ctl.Enabled && ctl.Id is not (ControlId.CaptionMinimize or ControlId.CaptionClose))
            {
                candidates.Add(ctl.Id);
            }
        }

        if (candidates.Count == 0)
        {
            return;
        }

        var idx = candidates.IndexOf(_focused);
        var nextIdx = idx < 0
            ? (reverse ? candidates.Count - 1 : 0)
            : (idx + (reverse ? -1 : 1) + candidates.Count) % candidates.Count;

        _focused = candidates[nextIdx];
        _keyboardFocusVisible = true;
        if (_focused == ControlId.DirectoryInput)
        {
            BeginDirectoryEdit(selectAll: true);
        }
        else
        {
            EndDirectoryEdit();
            SetFocus(_hwnd);
        }

        RequestRedraw();
    }

    private ControlId HitTest(float dipX, float dipY)
    {
        for (var i = _renderer.HitControls.Count - 1; i >= 0; i--)
        {
            var ctl = _renderer.HitControls[i];
            if (ctl.Bounds.Contains(dipX, dipY))
            {
                return ctl.Enabled ? ctl.Id : ControlId.None;
            }
        }

        return ControlId.None;
    }

    private void ToggleOptions()
    {
        if (!_vm.CanToggleOptions)
        {
            return;
        }

        EndDirectoryEdit();
        _vm.ToggleOptions();
        EnsureAnimationRunning();
    }

    private void ActivateControl(ControlId id)
    {
        switch (id)
        {
            case ControlId.CaptionMinimize:
                ShowWindow(_hwnd, SW_MINIMIZE);
                break;

            case ControlId.CaptionClose:
                HandleCloseRequest();
                break;

            case ControlId.ToggleOptions:
                ToggleOptions();
                break;

            case ControlId.DirectoryInput:
                BeginDirectoryEdit(selectAll: false);
                break;

            case ControlId.BrowseFolder:
                PostMessageW(_hwnd, WM_APP_BROWSE_FOLDER, 0, 0);
                break;

            case ControlId.SwitchStartMenu:
                _vm.StartMenuShortcut = !_vm.StartMenuShortcut;
                EnsureAnimationRunning();
                break;

            case ControlId.SwitchDesktop:
                _vm.DesktopShortcut = !_vm.DesktopShortcut;
                EnsureAnimationRunning();
                break;

            case ControlId.SwitchAutoStart:
                _vm.AutoStart = !_vm.AutoStart;
                EnsureAnimationRunning();
                break;

            case ControlId.SwitchPurge:
                _vm.PurgeUserData = !_vm.PurgeUserData;
                EnsureAnimationRunning();
                break;

            case ControlId.CancelProgress:
                if (_vm.Page == InstallerPage.Progress && _vm.CanCancelProgress)
                {
                    _operationCts?.Cancel();
                }
                break;

            case ControlId.PrimaryAction:
                HandlePrimaryAction();
                break;

            case ControlId.SecondaryAction:
                HandleSecondaryAction();
                break;
        }
    }

    private void HandlePrimaryAction()
    {
        switch (_vm.Page)
        {
            case InstallerPage.Ready:
                StartOperation(allowForceClose: false);
                break;

            case InstallerPage.RunningConflict:
                StartOperation(allowForceClose: true);
                break;

            case InstallerPage.Error:
                StartOperation(allowForceClose: false);
                break;

            case InstallerPage.Done:
                if (_vm.IsUninstall)
                {
                    DestroyWindow(_hwnd);
                }
                else if (_vm.WebView2Installed)
                {
                    if (!_noLaunch)
                    {
                        var exePath = Path.Combine(_vm.InstallDirectory, PayloadArchive.EntryPoint);
                        _windows.LaunchApplication(exePath);
                    }

                    DestroyWindow(_hwnd);
                }
                else
                {
                    _windows.OpenUrl(InstallEnvironment.WebView2DownloadUrl);
                    DestroyWindow(_hwnd);
                }
                break;
        }
    }

    private void HandleSecondaryAction()
    {
        switch (_vm.Page)
        {
            case InstallerPage.Ready when _vm.IsUninstall:
                DestroyWindow(_hwnd);
                break;

            case InstallerPage.RunningConflict:
            case InstallerPage.Error:
                _vm.ReturnToReady();
                _anim.TriggerPageTransition(AreClientAnimationsEnabled());
                SyncWindowSize();
                EnsureAnimationRunning();
                break;

            case InstallerPage.Done:
                DestroyWindow(_hwnd);
                break;
        }
    }

    private void HandleCloseRequest()
    {
        if (_vm.Page == InstallerPage.Progress)
        {
            if (_vm.CanCancelProgress)
            {
                _operationCts?.Cancel();
            }

            return;
        }

        DestroyWindow(_hwnd);
    }

    private void StartOperation(bool allowForceClose)
    {
        if (_vm.Mode == InstallOperationMode.Install && !_vm.ValidateDirectory())
        {
            if (!_vm.OptionsOpen)
            {
                _vm.ToggleOptions();
            }

            EnsureAnimationRunning();
            return;
        }

        EndDirectoryEdit();

        _focused = ControlId.None;
        _deferredSuccessResult = null;
        _completionHoldSeconds = 0f;
        _vm.BeginProgress();
        _anim.TriggerPageTransition(AreClientAnimationsEnabled());
        SyncWindowSize();
        EnsureAnimationRunning();

        _operationCts?.Dispose();
        _operationCts = new CancellationTokenSource();
        var token = _operationCts.Token;

        var progress = new Progress<InstallProgress>(p =>
        {
            lock (_asyncGate)
            {
                _pendingProgress = p;
            }

            PostMessageW(_hwnd, WM_APP_PROGRESS, 0, 0);
        });

        Task<InstallResult> task;
        if (_vm.IsUninstall)
        {
            var req = new UninstallRequest(
                _vm.InstallDirectory,
                _vm.PurgeUserData,
                AllowForceCloseOnLockBusy: allowForceClose);
            task = _engine.UninstallAsync(req, progress, token);
        }
        else
        {
            if (_payload is null)
            {
                task = Task.FromResult(new InstallResult(InstallOutcomeCode.PayloadCorrupted));
            }
            else
            {
                var req = new InstallRequest(
                    _installerExecutablePath,
                    _payload,
                    _vm.InstallDirectory,
                    _vm.Mode,
                    _vm.StartMenuShortcut,
                    _vm.DesktopShortcut,
                    _vm.AutoStart,
                    AllowForceCloseOnLockBusy: allowForceClose);
                task = _engine.InstallOrUpgradeAsync(req, progress, token);
            }
        }

        _ = task.ContinueWith(t =>
        {
            var result = t.IsFaulted
                ? new InstallResult(InstallOutcomeCode.Failed, t.Exception?.GetBaseException().Message)
                : t.Result;
            lock (_asyncGate)
            {
                _pendingResult = result;
                _pendingAllowConflictPrompt = !allowForceClose;
            }

            PostMessageW(_hwnd, WM_APP_COMPLETED, 0, 0);
        }, TaskScheduler.Default);
    }

    private nint HandleMessage(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_NCCALCSIZE:
                return 0;

            case WM_ERASEBKGND:
                return 1;

            case WM_NCHITTEST:
                {
                    var pt = new POINT { X = (short)(lParam & 0xFFFF), Y = (short)((lParam >> 16) & 0xFFFF) };
                    ScreenToClient(hwnd, &pt);
                    var scale = _dpi / 96f;
                    var hit = HitTest(pt.X / scale, pt.Y / scale);
                    return hit != ControlId.None ? HTCLIENT : HTCAPTION;
                }

            case WM_SETCURSOR:
                if ((lParam & 0xFFFF) == HTCLIENT)
                {
                    var cursor = _hovered switch
                    {
                        ControlId.None => _arrowCursor,
                        ControlId.DirectoryInput => _ibeamCursor,
                        _ => _handCursor
                    };
                    SetCursor(cursor);
                    return 1;
                }
                break;

            case WM_MOUSEMOVE:
                {
                    if (!_trackingMouse)
                    {
                        var tme = new TRACKMOUSEEVENT
                        {
                            CbSize = (uint)sizeof(TRACKMOUSEEVENT),
                            DwFlags = TME_LEAVE,
                            HwndTrack = hwnd
                        };
                        TrackMouseEvent(&tme);
                        _trackingMouse = true;
                    }

                    var x = (short)(lParam & 0xFFFF);
                    var y = (short)((lParam >> 16) & 0xFFFF);
                    var scale = _dpi / 96f;
                    var hit = HitTest(x / scale, y / scale);
                    if (hit != _hovered)
                    {
                        _hovered = hit;
                        EnsureAnimationRunning();
                    }

                    return 0;
                }

            case WM_MOUSELEAVE:
                _trackingMouse = false;
                if (_hovered != ControlId.None)
                {
                    _hovered = ControlId.None;
                    EnsureAnimationRunning();
                }
                return 0;

            case WM_LBUTTONDOWN:
                {
                    var x = (short)(lParam & 0xFFFF);
                    var y = (short)((lParam >> 16) & 0xFFFF);
                    var scale = _dpi / 96f;
                    var hit = HitTest(x / scale, y / scale);
                    if (_keyboardFocusVisible)
                    {
                        _keyboardFocusVisible = false;
                        _focused = ControlId.None;
                        RequestRedraw();
                    }

                    if (hit == ControlId.DirectoryInput)
                    {
                        BeginDirectoryEdit(selectAll: false);
                        return 0;
                    }

                    if (_editingDirectory)
                    {
                        EndDirectoryEdit();
                    }

                    if (hit != ControlId.None)
                    {
                        _pressed = hit;
                        RequestRedraw();
                        return 0;
                    }
                    break;
                }

            case WM_LBUTTONUP:
                {
                    var x = (short)(lParam & 0xFFFF);
                    var y = (short)((lParam >> 16) & 0xFFFF);
                    var scale = _dpi / 96f;
                    var hit = HitTest(x / scale, y / scale);
                    var wasPressed = _pressed;
                    _pressed = ControlId.None;
                    RequestRedraw();

                    if (wasPressed != ControlId.None && wasPressed == hit)
                    {
                        ActivateControl(wasPressed);
                    }

                    return 0;
                }

            case WM_COMMAND:
                {
                    var ctrlId = (int)(wParam & 0xFFFF);
                    var notify = (int)((wParam >> 16) & 0xFFFF);
                    if (ctrlId == EditControlId)
                    {
                        if (notify == EN_CHANGE && !_suppressEditChange)
                        {
                            _vm.SetInstallDirectory(ReadEditText(), fromFolderDialog: false);
                            SyncWindowSize();
                            RequestRedraw();
                            SyncNativeEditPlacement();
                        }
                        else if (notify == EN_SETFOCUS)
                        {
                            _focused = ControlId.DirectoryInput;
                            RequestRedraw();
                        }
                        else if (notify == EN_KILLFOCUS)
                        {
                            EndDirectoryEdit();
                        }

                        return 0;
                    }
                    break;
                }

            case WM_CTLCOLOREDIT:
                if (lParam == _editHwnd)
                {
                    var hdc = (nint)wParam;
                    _ = SetTextColor(hdc, _theme.Fg.ToColorRef());
                    _ = SetBkColor(hdc, _theme.InputBg.ToColorRef());
                    return _editBgBrush;
                }
                break;

            case WM_TIMER:
                if (wParam == AnimationTimerId)
                {
                    OnAnimationTick();
                    return 0;
                }
                break;

            case WM_APP_PROGRESS:
                {
                    InstallProgress? p;
                    lock (_asyncGate)
                    {
                        p = _pendingProgress;
                        _pendingProgress = null;
                    }

                    if (p is not null)
                    {
                        _vm.ApplyProgress(p);
                        EnsureAnimationRunning();
                    }

                    return 0;
                }

            case WM_APP_COMPLETED:
                {
                    InstallResult? res;
                    bool allowConflict;
                    lock (_asyncGate)
                    {
                        res = _pendingResult;
                        _pendingResult = null;
                        allowConflict = _pendingAllowConflictPrompt;
                    }

                    if (res is not null)
                    {
                        if (res.Code == InstallOutcomeCode.Success &&
                            _vm.Page == InstallerPage.Progress &&
                            AreClientAnimationsEnabled())
                        {
                            _vm.ApplyProgress(new InstallProgress(_vm.ProgressPhase, 100, CanCancel: false));
                            _deferredSuccessResult = res;
                            _completionHoldSeconds = 0.14f;
                            EnsureAnimationRunning();
                        }
                        else
                        {
                            _deferredSuccessResult = null;
                            _vm.ApplyOutcome(res, allowRunningConflictPrompt: allowConflict);
                            _anim.TriggerPageTransition(AreClientAnimationsEnabled());
                            SyncWindowSize();
                            EnsureAnimationRunning();
                        }
                    }

                    return 0;
                }

            case WM_APP_BROWSE_FOLDER:
                {
                    StopAnimationTimer();
                    var picked = ShowFolderPicker(hwnd, _vm.Strings.FolderDialogTitle, _vm.InstallDirectory);
                    if (!string.IsNullOrWhiteSpace(picked))
                    {
                        _vm.SetInstallDirectory(picked, fromFolderDialog: true);
                        SetEditTextSilently(_vm.InstallDirectory);
                        SyncWindowSize();
                        RequestRedraw();
                        SyncNativeEditPlacement();
                    }

                    return 0;
                }

            case WM_DPICHANGED:
                {
                    _dpi = Math.Max(96u, (uint)(wParam & 0xFFFF));
                    var suggested = *(RECT*)lParam;
                    var scale = _dpi / 96f;
                    var widthPx = (int)MathF.Round(D2DRenderer.WindowWidthDip * scale);
                    var heightPx = (int)MathF.Round(D2DRenderer.ComputeLogicalHeight(_vm, _anim) * scale);
                    SetWindowPos(hwnd, 0, suggested.Left, suggested.Top, widthPx, heightPx, SWP_NOZORDER | SWP_NOACTIVATE);
                    _renderer.Resize((uint)widthPx, (uint)heightPx, _dpi);
                    UpdateEditResources();
                    SyncNativeEditPlacement();
                    RequestRedraw();
                    return 0;
                }

            case WM_SETTINGCHANGE:
                {
                    var updated = InstallerTheme.DetectSystemTheme();
                    if (updated.IsDark != _theme.IsDark)
                    {
                        _theme = updated;
                        ApplyDwmAttributes();
                        UpdateEditResources();
                        RequestRedraw();
                    }
                    return 0;
                }

            case WM_SIZE:
                {
                    var w = (uint)(lParam & 0xFFFF);
                    var h = (uint)((lParam >> 16) & 0xFFFF);
                    if (w > 0 && h > 0)
                    {
                        _renderer.Resize(w, h, _dpi);
                    }
                    return 0;
                }

            case WM_PAINT:
                {
                    PAINTSTRUCT ps;
                    BeginPaint(hwnd, &ps);
                    RECT client;
                    GetClientRect(hwnd, &client);
                    var w = (uint)Math.Max(1, client.Right - client.Left);
                    var h = (uint)Math.Max(1, client.Bottom - client.Top);
                    var visibleFocus = _keyboardFocusVisible || _focused == ControlId.DirectoryInput
                        ? _focused
                        : ControlId.None;
                    _renderer.Render(hwnd, w, h, _dpi, _vm, _theme, _anim, _pressed, visibleFocus, _editVisible);
                    EndPaint(hwnd, &ps);
                    SyncNativeEditPlacement();
                    return 0;
                }

            case WM_CLOSE:
                HandleCloseRequest();
                return 0;

            case WM_DESTROY:
                StopAnimationTimer();
                _operationCts?.Cancel();
                PostQuitMessage(0);
                return 0;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint StaticWndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        var instance = s_activeInstance;
        return instance is not null
            ? instance.HandleMessage(hwnd, msg, wParam, lParam)
            : DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        _operationCts?.Dispose();
        _renderer.Dispose();
        if (_editFont != 0)
        {
            DeleteObject(_editFont);
            _editFont = 0;
        }

        if (_editBgBrush != 0)
        {
            DeleteObject(_editBgBrush);
            _editBgBrush = 0;
        }
    }
}
