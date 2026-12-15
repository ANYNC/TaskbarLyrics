using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

internal readonly record struct EmbeddedTaskbarNativeBounds(int Left, int Top, int Width, int Height);

internal readonly record struct EmbeddedTaskbarDisplayTarget(bool UsesPrimaryTaskbar, string? Id)
{
    public static EmbeddedTaskbarDisplayTarget Create(DisplayMonitor? targetDisplay) =>
        new(targetDisplay is null, targetDisplay?.Id);

    public bool Matches(DisplayMonitor? targetDisplay) =>
        UsesPrimaryTaskbar == (targetDisplay is null) &&
        string.Equals(Id, targetDisplay?.Id, StringComparison.OrdinalIgnoreCase);
}

internal enum EmbeddedTaskbarAttachResult
{
    Unavailable,
    Attached,
    AttachedPositionPending,
    WindowReplacementRequired
}

internal static class EmbeddedTaskbarEmbeddingPolicy
{
    public static EmbeddedTaskbarAttachResult FromPositionResult(bool positioned) =>
        positioned
            ? EmbeddedTaskbarAttachResult.Attached
            : EmbeddedTaskbarAttachResult.AttachedPositionPending;

    public static bool ShouldKeepEmbedded(EmbeddedTaskbarAttachResult result) =>
        result is EmbeddedTaskbarAttachResult.Attached or EmbeddedTaskbarAttachResult.AttachedPositionPending;

    public static bool ShouldKeepExistingAttachment(
        bool sameWindow,
        bool sameTargetDisplay,
        bool parentIsValid) =>
        sameWindow && sameTargetDisplay && parentIsValid;

    // A re-parent of an established embedding to another taskbar cannot revive the
    // invalidated DWM composition surface of the same HWND (verified with native
    // probes), so the host must replace the window instead of re-parenting in place.
    public static bool RequiresWindowReplacement(
        EmbeddedTaskbarDisplayTarget? attachedTarget,
        DisplayMonitor? targetDisplay,
        bool nativeAttachmentChanged = false) =>
        attachedTarget is { } attached && (nativeAttachmentChanged || !attached.Matches(targetDisplay));
}

internal static class EmbeddedTaskbarLayoutCalculator
{
    public static long CalculateIntersectionArea(NativeRect first, NativeRect second)
    {
        var width = Math.Max(0, Math.Min(first.Right, second.Right) - Math.Max(first.Left, second.Left));
        var height = Math.Max(0, Math.Min(first.Bottom, second.Bottom) - Math.Max(first.Top, second.Top));
        return (long)width * height;
    }

    public static NativeRect ResolveVisibleTaskbarRect(
        NativeRect parentRect,
        NativeRect? monitorBounds,
        NativeRect? workArea)
    {
        if (parentRect.Width <= 0 || parentRect.Height <= 0 ||
            monitorBounds is not { Width: > 0, Height: > 0 } monitor ||
            workArea is not { Width: > 0, Height: > 0 } work)
        {
            return parentRect;
        }

        // Windows 11 22H2+ Shell_TrayWnd can extend transparently beyond the visible taskbar
        // into the desktop work area. Clip to the docked work-area strip matching the parent's
        // orientation, while falling back to parentRect for auto-hide taskbars.
        var isVerticalParent = parentRect.Height > parentRect.Width;
        NativeRect? bestIntersection = null;
        long bestArea = 0;

        if (isVerticalParent)
        {
            ConsiderStrip(work.Left > monitor.Left
                ? new NativeRect(monitor.Left, monitor.Top, work.Left, monitor.Bottom)
                : null);
            ConsiderStrip(work.Right < monitor.Right
                ? new NativeRect(work.Right, monitor.Top, monitor.Right, monitor.Bottom)
                : null);
        }
        else
        {
            ConsiderStrip(work.Bottom < monitor.Bottom
                ? new NativeRect(monitor.Left, work.Bottom, monitor.Right, monitor.Bottom)
                : null);
            ConsiderStrip(work.Top > monitor.Top
                ? new NativeRect(monitor.Left, monitor.Top, monitor.Right, work.Top)
                : null);
        }

        return bestIntersection ?? parentRect;

        void ConsiderStrip(NativeRect? strip)
        {
            if (strip is not { Width: > 0, Height: > 0 } candidate)
            {
                return;
            }

            var left = Math.Max(parentRect.Left, candidate.Left);
            var top = Math.Max(parentRect.Top, candidate.Top);
            var right = Math.Min(parentRect.Right, candidate.Right);
            var bottom = Math.Min(parentRect.Bottom, candidate.Bottom);
            if (right <= left || bottom <= top)
            {
                return;
            }

            var area = (long)(right - left) * (bottom - top);
            if (area > bestArea)
            {
                bestArea = area;
                bestIntersection = new NativeRect(left, top, right, bottom);
            }
        }
    }

    public static double CalculateHorizontalLeft(
        double taskbarWidth,
        double windowWidth,
        LyricsHorizontalAnchor anchor,
        double offset)
    {
        return anchor switch
        {
            LyricsHorizontalAnchor.Left => offset,
            LyricsHorizontalAnchor.Center => (taskbarWidth - windowWidth) / 2.0 + offset,
            _ => taskbarWidth - windowWidth + offset
        };
    }

    public static double CalculateVerticalTop(double taskbarHeight, double windowHeight, double offset, bool alignTop = false)
    {
        return alignTop ? offset : (taskbarHeight - windowHeight) / 2.0 + offset;
    }

    public static double ClampHorizontalLeft(
        double left,
        double taskbarWidth,
        double windowWidth)
    {
        var maximumLeft = Math.Max(0, taskbarWidth - windowWidth);
        return Math.Clamp(left, 0, maximumLeft);
    }

    public static double ClampVerticalTop(
        double top,
        double taskbarHeight,
        double windowHeight)
    {
        var maximumTop = Math.Max(0, taskbarHeight - windowHeight);
        return Math.Clamp(top, 0, maximumTop);
    }

    public static EmbeddedTaskbarNativeBounds ToTaskbarClientBounds(
        double clientLeft,
        double clientTop,
        double width,
        double height,
        double pixelsPerDip)
    {
        pixelsPerDip = double.IsFinite(pixelsPerDip) && pixelsPerDip > 0 ? pixelsPerDip : 1;
        return new EmbeddedTaskbarNativeBounds(
            AlignPhysicalPixel(clientLeft, pixelsPerDip),
            AlignPhysicalPixel(clientTop, pixelsPerDip),
            Math.Max(1, AlignPhysicalPixel(width, pixelsPerDip)),
            Math.Max(1, AlignPhysicalPixel(height, pixelsPerDip)));
    }

    public static bool NeedsNativeBoundsUpdate(
        EmbeddedTaskbarNativeBounds? previousBounds,
        EmbeddedTaskbarNativeBounds targetBounds) =>
        previousBounds is null || previousBounds.Value != targetBounds;

    private static int AlignPhysicalPixel(double value, double pixelsPerDip) =>
        checked((int)Math.Round(value * pixelsPerDip, MidpointRounding.AwayFromZero));
}

internal sealed class EmbeddedTaskbarAnchor : IDisposable
{
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const uint GetAncestorParent = 1;
    private const long WsPopup = 0x80000000L;
    private const long WsChild = 0x40000000L;
    private const long WsVisible = 0x10000000L;
    private const long WsExNoActivate = 0x08000000L;
    private const long WsExToolWindow = 0x00000080L;

    private IntPtr _windowHandle;
    private IntPtr _taskbarHandle;
    private IntPtr _parentHandle;
    private EmbeddedTaskbarDisplayTarget? _attachedDisplayTarget;
    private long _originalStyle;
    private long _originalExtendedStyle;
    private bool _hasOriginalStyles;
    private bool _disposed;
    private string? _lastAttachDiagnostic;
    private readonly TaskbarOccupiedSpaceProvider _occupiedSpace;
    private readonly TaskbarChangeObserver _changeObserver;
    private int _spaceRefreshQueued;
    private double _positionPixelsPerDip;
    private DispatcherTimer? _spaceRefreshTimer;
    private DispatcherTimer? _eventRefreshTimer;
    private Window? _positionWindow;
    private AppSettings? _positionSettings;
    private DisplayMonitor? _positionDisplay;
    private string? _lastSpaceDiagnostic;

    public EmbeddedTaskbarAnchor() : this(new TaskbarOccupiedSpaceProvider()) { }

    internal EmbeddedTaskbarAnchor(TaskbarOccupiedSpaceProvider occupiedSpace)
    {
        _occupiedSpace = occupiedSpace;
        _changeObserver = new TaskbarChangeObserver(OnTaskbarChanged, _occupiedSpace.Invalidate);
        _occupiedSpace.SnapshotAvailable += OnSnapshotAvailable;
    }

    public bool IsAttached => _windowHandle != IntPtr.Zero && _parentHandle != IntPtr.Zero;

    public event EventHandler? AttachmentLost;

    public bool IsAttachedToDifferentTarget(DisplayMonitor? targetDisplay) =>
        EmbeddedTaskbarEmbeddingPolicy.RequiresWindowReplacement(_attachedDisplayTarget, targetDisplay);

    public EmbeddedTaskbarAttachResult Attach(Window window, AppSettings settings, DisplayMonitor? targetDisplay)
    {
        if (_disposed)
        {
            return EmbeddedTaskbarAttachResult.Unavailable;
        }

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            ReportAttachOutcome(
                EmbeddedTaskbarAttachResult.Unavailable,
                $"NoWindowHandle Target={DescribeTarget(targetDisplay)}");
            return EmbeddedTaskbarAttachResult.Unavailable;
        }

        // ForceAlwaysOnTop is a floating-window preference. A taskbar child must
        // never retain a stale topmost state after switching from floating mode.
        window.Topmost = false;

        if (HasAttachmentForDifferentTarget(hwnd, targetDisplay))
        {
            return EmbeddedTaskbarAttachResult.WindowReplacementRequired;
        }

        var taskbar = FindTaskbar(targetDisplay, out var taskbarDiagnostic);
        if (taskbar == IntPtr.Zero)
        {
            var keptAttachment = KeepExistingAttachmentIfValid(window, hwnd, settings, targetDisplay);
            ReportAttachOutcome(keptAttachment, $"NoTaskbarForTarget {taskbarDiagnostic}");
            return keptAttachment;
        }

        var isWindows11 = IsWindows11();
        var parent = isWindows11 ? taskbar : FindTaskbarContainer(taskbar);
        if (parent == IntPtr.Zero)
        {
            var keptAttachment = KeepExistingAttachmentIfValid(window, hwnd, settings, targetDisplay);
            ReportAttachOutcome(keptAttachment, "NoTaskbarContainer");
            return keptAttachment;
        }

        // The display ID can survive a taskbar replacement. Never re-parent an
        // established HWND to the new native host: its composition surface may be lost.
        if (EmbeddedTaskbarEmbeddingPolicy.RequiresWindowReplacement(_attachedDisplayTarget, targetDisplay,
                _windowHandle != hwnd || _taskbarHandle != taskbar || _parentHandle != parent ||
                !IsWindow(hwnd) || GetAncestor(hwnd, GetAncestorParent) != parent))
        {
            ReportAttachOutcome(EmbeddedTaskbarAttachResult.WindowReplacementRequired,
                $"NativeHostTransition Candidate=0x{hwnd:X} Taskbar=0x{taskbar:X}");
            return EmbeddedTaskbarAttachResult.WindowReplacementRequired;
        }

        if (_windowHandle != hwnd || _taskbarHandle != taskbar)
        {
            Detach();
            _windowHandle = hwnd;
            _taskbarHandle = taskbar;
            CaptureOriginalStyles(hwnd);
        }

        if (_parentHandle != parent || GetAncestor(hwnd, GetAncestorParent) != parent)
        {
            _ = SetParent(hwnd, parent);
            ApplyChildWindowStyle(hwnd);
            if (GetAncestor(hwnd, GetAncestorParent) != parent)
            {
                ReportAttachOutcome(EmbeddedTaskbarAttachResult.Unavailable, "ReparentRejected");
                return EmbeddedTaskbarAttachResult.Unavailable;
            }

            _parentHandle = parent;
        }

        _attachedDisplayTarget = EmbeddedTaskbarDisplayTarget.Create(targetDisplay);

        MonitorAvailableSpace(window, settings, targetDisplay);

        var attachResult = EmbeddedTaskbarEmbeddingPolicy.FromPositionResult(
            Position(hwnd, parent, window, settings, targetDisplay));
        ReportAttachOutcome(attachResult, $"Positioned Target={DescribeTarget(targetDisplay)}");
        return attachResult;
    }

    public void Detach(bool keepHidden = false)
    {
        _spaceRefreshTimer?.Stop();
        _eventRefreshTimer?.Stop();
        _changeObserver.Detach();
        _occupiedSpace.SetEventMonitoring(false);
        _occupiedSpace.Invalidate();
        _positionWindow = null;
        _positionSettings = null;
        _positionDisplay = null;
        _positionPixelsPerDip = 0;
        if (_windowHandle != IntPtr.Zero && IsWindow(_windowHandle))
        {
            // A retiring child must never expose its taskbar-client coordinates
            // as desktop coordinates, including while restoring its saved style.
            if (keepHidden) TaskbarNativeMethods.ShowWindow(_windowHandle, 0);
            _ = SetParent(_windowHandle, IntPtr.Zero);
            RestoreTopLevelStyles(_windowHandle, keepHidden);
        }

        _windowHandle = IntPtr.Zero;
        _taskbarHandle = IntPtr.Zero;
        _parentHandle = IntPtr.Zero;
        _attachedDisplayTarget = null;
        _hasOriginalStyles = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _occupiedSpace.SnapshotAvailable -= OnSnapshotAvailable;
        Detach(keepHidden: true);
        if (_spaceRefreshTimer is not null) _spaceRefreshTimer.Tick -= OnSpaceRefreshTick;
        if (_eventRefreshTimer is not null) _eventRefreshTimer.Tick -= OnEventRefreshTick;
        _occupiedSpace.Dispose();
        _changeObserver.Dispose();
        _disposed = true;
    }

    private void MonitorAvailableSpace(Window window, AppSettings settings, DisplayMonitor? display)
    {
        var pixelsPerDip = display?.PixelsPerDip ?? TaskbarPlacementService.GetPixelsPerDip(window);
        if (_positionDisplay?.Id != display?.Id || _positionPixelsPerDip != pixelsPerDip)
            _occupiedSpace.Invalidate();
        _positionPixelsPerDip = pixelsPerDip;
        _positionWindow = window;
        _positionSettings = settings;
        _positionDisplay = display;
        if (!settings.TaskbarAvoidanceEnabled) _changeObserver.Detach();
        _occupiedSpace.SetEventMonitoring(settings.TaskbarAvoidanceEnabled && _changeObserver.UpdateTarget(_taskbarHandle));
        if (_eventRefreshTimer is null)
        {
            _eventRefreshTimer = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(100)
            };
            _eventRefreshTimer.Tick += OnEventRefreshTick;
        }
        if (_spaceRefreshTimer is null)
        {
            _spaceRefreshTimer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(500)
            };
            _spaceRefreshTimer.Tick += OnSpaceRefreshTick;
        }
        if (settings.TaskbarAvoidanceEnabled)
        {
            _spaceRefreshTimer.Start();
        }
        else
        {
            _spaceRefreshTimer.Stop();
            _eventRefreshTimer.Stop();
        }
    }

    private void OnSpaceRefreshTick(object? sender, EventArgs e) => RefreshAvailableSpace();

    // The reader publishes from a worker. Apply fresh geometry on the owning
    // dispatcher instead of keeping it unused until the next 500 ms timer tick.
    private void OnSnapshotAvailable(object? sender, EventArgs e)
    {
        var dispatcher = Volatile.Read(ref _positionWindow)?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
        if (Interlocked.Exchange(ref _spaceRefreshQueued, 1) != 0) return;
        dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            Interlocked.Exchange(ref _spaceRefreshQueued, 0);
            RefreshAvailableSpace();
        }));
    }

    private void OnTaskbarChanged()
    {
        _occupiedSpace.NotifyChanged();
        if (_eventRefreshTimer is { IsEnabled: false }) _eventRefreshTimer.Start();
    }

    private void OnEventRefreshTick(object? sender, EventArgs e)
    {
        _eventRefreshTimer?.Stop();
        RefreshAvailableSpace();
    }

    internal void InvalidateTaskbarTarget()
    {
        _changeObserver.Detach();
        _occupiedSpace.SetEventMonitoring(false);
        _occupiedSpace.Invalidate();
    }

    private void RefreshAvailableSpace()
    {
        if (!_disposed && _parentHandle != IntPtr.Zero &&
            (!IsWindow(_parentHandle) || !IsWindow(_windowHandle) ||
             GetAncestor(_windowHandle, GetAncestorParent) != _parentHandle))
        {
            _spaceRefreshTimer?.Stop();
            _eventRefreshTimer?.Stop();
            InvalidateTaskbarTarget();
            AttachmentLost?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (!_disposed && _positionWindow is { IsVisible: true } window && _positionSettings is { } settings &&
            _windowHandle != IntPtr.Zero && _parentHandle != IntPtr.Zero && IsWindow(_parentHandle))
            Position(_windowHandle, _parentHandle, window, settings, _positionDisplay);
    }

    internal bool Position(
        IntPtr hwnd,
        IntPtr parent,
        Window window,
        AppSettings settings,
        DisplayMonitor? targetDisplay)
    {
        if (!GetWindowRect(parent, out var parentRect))
        {
            return false;
        }

        var pixelsPerDip = targetDisplay?.PixelsPerDip ?? TaskbarPlacementService.GetPixelsPerDip(window);
        var (monitorBounds, workArea) = ResolveDisplayWorkArea(targetDisplay, parentRect);
        var nativeParentRect = new NativeRect(parentRect.Left, parentRect.Top, parentRect.Right, parentRect.Bottom);
        var visibleRect = EmbeddedTaskbarLayoutCalculator.ResolveVisibleTaskbarRect(
            nativeParentRect, monitorBounds, workArea);
        var visibleOffsetLeft = (visibleRect.Left - parentRect.Left) / pixelsPerDip;
        var visibleOffsetTop = (visibleRect.Top - parentRect.Top) / pixelsPerDip;
        var taskbarWidth = visibleRect.Width / pixelsPerDip;
        var taskbarHeight = visibleRect.Height / pixelsPerDip;
        var taskbar = new TaskbarBounds(0, 0, taskbarWidth, taskbarHeight);
        var (width, height, clientLeft, clientTop) = EmbeddedTaskbarPosition.Calculate(settings, taskbar, pixelsPerDip);
        if (settings.TaskbarAvoidanceEnabled)
        {
            // Query Explorer's taskbar tree, but fit the lyrics inside its visible embedding region.
            var occupied = _occupiedSpace.GetOccupiedBounds(_taskbarHandle == IntPtr.Zero ? parent : _taskbarHandle, new Rect(
                visibleRect.Left, visibleRect.Top,
                visibleRect.Width, visibleRect.Height));
            var logical = occupied is null ? null : TaskbarOccupiedSpaceProvider.ToLogicalBounds(
                occupied, taskbar.IsVertical ? visibleRect.Top : visibleRect.Left, pixelsPerDip);
            if (logical is not null && TaskbarFreeSpaceLayout.TryPlace(
                    taskbar.IsVertical ? taskbarHeight : taskbarWidth,
                    taskbar.IsVertical ? height : width,
                    taskbar.IsVertical ? clientTop : clientLeft,
                    logical, out var available))
            {
                if (taskbar.IsVertical)
                {
                    clientTop = available.Start;
                    height = available.Length;
                }
                else
                {
                    clientLeft = available.Start;
                    width = available.Length;
                }
                ReportSpaceDiagnostic($"Left={clientLeft:F1} Top={clientTop:F1} Width={width:F1} Height={height:F1} Scale={pixelsPerDip:F2}");
            }
            else
            {
                // Unknown or insufficient space uses the same configured bounds as
                // disabling avoidance; keep polling so valid free space can recover.
                ReportSpaceDiagnostic(logical is null ? "BoundsUnavailableFallback" : "NoFreeSpaceFallback");
            }
        }
        else ReportSpaceDiagnostic("AvoidanceDisabled");

        if (window.Width != width)
        {
            window.Width = width;
        }

        if (window.Height != height)
        {
            window.Height = height;
        }

        clientLeft = EmbeddedTaskbarLayoutCalculator.ClampHorizontalLeft(
            clientLeft,
            taskbarWidth,
            width);
        clientTop = EmbeddedTaskbarLayoutCalculator.ClampVerticalTop(
            clientTop,
            taskbarHeight,
            height);

        var bounds = EmbeddedTaskbarLayoutCalculator.ToTaskbarClientBounds(
            visibleOffsetLeft + clientLeft,
            visibleOffsetTop + clientTop,
            width,
            height,
            pixelsPerDip);

        // WPF Window.Left/Top enforce top-level screen semantics: after any native
        // move WPF re-syncs them from the child's screen rectangle, and writing them
        // back applies the mixed-in screen coordinates as parent-client coordinates.
        // That feedback breaks every taskbar whose screen origin is not (0, 0), so
        // the embedded position is owned exclusively by the native SetWindowPos below
        // and is verified against the live window rectangle: external moves (WPF
        // size applies, DPI changes) are corrected on the next anchor pass.
        if (!EmbeddedTaskbarLayoutCalculator.NeedsNativeBoundsUpdate(
                GetCurrentWindowBounds(hwnd, parentRect),
                bounds))
        {
            return RestoreTaskbarChildOrder(hwnd, parent);
        }

        var positioned = TaskbarNativeMethods.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            TaskbarNativeMethods.SWP_NOZORDER | TaskbarNativeMethods.SWP_NOACTIVATE);
        return positioned && RestoreTaskbarChildOrder(hwnd, parent);
    }

    internal static bool RestoreTaskbarChildOrder(IntPtr hwnd, IntPtr parent)
    {
        if (!IsWindows11() || GetAncestor(hwnd, GetAncestorParent) != parent ||
            !IsWindowVisible(hwnd) || !GetWindowRect(hwnd, out var windowRect)) return true;
        _ = GetWindowThreadProcessId(parent, out var parentProcess);
        if (parentProcess == 0) return true;
        var visited = 0;
        char[]? className = null;
        // Explorer can insert its XAML host above an already attached lyrics child.
        // Geometry polling must also repair this when the rectangle is unchanged.
        for (var sibling = GetWindow(hwnd, 3); sibling != IntPtr.Zero && visited++ < 64; sibling = GetWindow(sibling, 3))
        {
            _ = GetWindowThreadProcessId(sibling, out var process);
            if (process != parentProcess || !IsWindowVisible(sibling)) continue;
            className ??= new char[128];
            var classLength = GetClassName(sibling, className, className.Length);
            if (!className.AsSpan(0, classLength).SequenceEqual("Windows.UI.Composition.DesktopWindowContentBridge") ||
                !GetWindowRect(sibling, out var siblingRect) ||
                EmbeddedTaskbarLayoutCalculator.CalculateIntersectionArea(
                    new NativeRect(windowRect.Left, windowRect.Top, windowRect.Right, windowRect.Bottom),
                    new NativeRect(siblingRect.Left, siblingRect.Top, siblingRect.Right, siblingRect.Bottom)) == 0) continue;

            // Insert immediately above the occluding host. Keep any other foreground
            // sibling ahead of us; this never promotes the taskbar or uses TOPMOST.
            var insertAfter = GetWindow(sibling, 3);
            var restored = TaskbarNativeMethods.SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0,
                TaskbarNativeMethods.SWP_NOMOVE | TaskbarNativeMethods.SWP_NOSIZE | TaskbarNativeMethods.SWP_NOACTIVATE);
            if (restored)
                Log.Diagnostic("EMBED", $"TaskbarChildOrderRestored Window=0x{hwnd:X} Parent=0x{parent:X} " +
                    $"Occluder=0x{sibling:X} InsertAfter=0x{insertAfter:X}");
            return restored;
        }
        return true;
    }

    private void ReportSpaceDiagnostic(string message)
    {
        if (_lastSpaceDiagnostic == message) return;
        _lastSpaceDiagnostic = message;
        Log.Diagnostic("TASKBAR_SPACE", $"{message} Window=0x{_windowHandle:X} Parent=0x{_parentHandle:X}");
    }

    private static EmbeddedTaskbarNativeBounds? GetCurrentWindowBounds(
        IntPtr hwnd,
        TaskbarNativeMethods.NativeRect parentRect)
    {
        if (!GetWindowRect(hwnd, out var windowRect))
        {
            return null;
        }

        return new EmbeddedTaskbarNativeBounds(
            windowRect.Left - parentRect.Left,
            windowRect.Top - parentRect.Top,
            windowRect.Right - windowRect.Left,
            windowRect.Bottom - windowRect.Top);
    }

    private void CaptureOriginalStyles(IntPtr hwnd)
    {
        _originalStyle = TaskbarNativeMethods.GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
        _originalExtendedStyle = TaskbarNativeMethods.GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        _hasOriginalStyles = true;
    }

    private EmbeddedTaskbarAttachResult KeepExistingAttachmentIfValid(
        Window window,
        IntPtr hwnd,
        AppSettings settings,
        DisplayMonitor? targetDisplay)
    {
        var parentIsValid = _taskbarHandle != IntPtr.Zero &&
            IsWindow(_taskbarHandle) &&
            _parentHandle != IntPtr.Zero &&
            IsWindow(_parentHandle) &&
            GetAncestor(hwnd, GetAncestorParent) == _parentHandle;
        if (!EmbeddedTaskbarEmbeddingPolicy.ShouldKeepExistingAttachment(
                _windowHandle == hwnd,
                IsSameTargetDisplay(targetDisplay),
                parentIsValid))
        {
            return EmbeddedTaskbarAttachResult.Unavailable;
        }

        MonitorAvailableSpace(window, settings, targetDisplay);

        return EmbeddedTaskbarEmbeddingPolicy.FromPositionResult(
            Position(hwnd, _parentHandle, window, settings, targetDisplay));
    }

    private bool HasAttachmentForDifferentTarget(IntPtr hwnd, DisplayMonitor? targetDisplay) =>
        _windowHandle == hwnd &&
        _parentHandle != IntPtr.Zero &&
        EmbeddedTaskbarEmbeddingPolicy.RequiresWindowReplacement(_attachedDisplayTarget, targetDisplay);

    private bool IsSameTargetDisplay(DisplayMonitor? targetDisplay) =>
        _attachedDisplayTarget is { } attachedTarget && attachedTarget.Matches(targetDisplay);

    private static bool IsWindows11() =>
        Environment.OSVersion.Version.Major == 10 &&
        Environment.OSVersion.Version.Build >= 22000;

    private void ReportAttachOutcome(EmbeddedTaskbarAttachResult result, string reason)
    {
        var summary = $"{result} Reason={reason}";
        if (string.Equals(summary, _lastAttachDiagnostic, StringComparison.Ordinal))
        {
            return;
        }

        _lastAttachDiagnostic = summary;
        Log.Diagnostic("EMBED", $"AttachResult={summary} Window=0x{_windowHandle:X} Taskbar=0x{_taskbarHandle:X} Parent=0x{_parentHandle:X}");
    }

    private static string DescribeTarget(DisplayMonitor? targetDisplay) =>
        targetDisplay?.Id ?? "primary";

    private static void ApplyChildWindowStyle(IntPtr hwnd)
    {
        var style = TaskbarNativeMethods.GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
        _ = TaskbarNativeMethods.SetWindowLongPtr(
            hwnd,
            GwlStyle,
            new IntPtr((style & ~WsPopup) | WsChild | WsVisible));

        var extendedStyle = TaskbarNativeMethods.GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        _ = TaskbarNativeMethods.SetWindowLongPtr(
            hwnd,
            GwlExStyle,
            new IntPtr((extendedStyle & ~WsExToolWindow) | WsExNoActivate));
    }

    private void RestoreTopLevelStyles(IntPtr hwnd, bool keepHidden)
    {
        if (_hasOriginalStyles)
        {
            _ = TaskbarNativeMethods.SetWindowLongPtr(hwnd, GwlStyle, new IntPtr(keepHidden ? _originalStyle & ~WsVisible : _originalStyle));
            _ = TaskbarNativeMethods.SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(_originalExtendedStyle));
            return;
        }

        var style = TaskbarNativeMethods.GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
        var restoredStyle = (style & ~WsChild) | WsPopup;
        if (keepHidden) restoredStyle &= ~WsVisible;
        _ = TaskbarNativeMethods.SetWindowLongPtr(hwnd, GwlStyle, new IntPtr(restoredStyle));
        var extendedStyle = TaskbarNativeMethods.GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        _ = TaskbarNativeMethods.SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(extendedStyle & ~WsExNoActivate));
    }

    private static IntPtr FindTaskbar(DisplayMonitor? targetDisplay, out string diagnostic)
    {
        var primaryTaskbar = FindWindow("Shell_TrayWnd", null);
        if (targetDisplay is null)
        {
            diagnostic = $"Target=primary Primary={(primaryTaskbar != IntPtr.Zero)}";
            return primaryTaskbar;
        }

        var taskbars = new List<IntPtr>();
        if (primaryTaskbar != IntPtr.Zero)
        {
            taskbars.Add(primaryTaskbar);
        }

        var secondaryCount = 0;
        var secondaryTaskbar = IntPtr.Zero;
        while (true)
        {
            secondaryTaskbar = FindWindowEx(
                IntPtr.Zero,
                secondaryTaskbar,
                "Shell_SecondaryTrayWnd",
                null);
            if (secondaryTaskbar == IntPtr.Zero)
            {
                break;
            }

            secondaryCount++;
            taskbars.Add(secondaryTaskbar);
        }

        var match = taskbars
            .Select(handle => new { Handle = handle, Score = CalculateTaskbarScore(handle, targetDisplay.Bounds) })
            .OrderByDescending(candidate => candidate.Score.IntersectionArea)
            .ThenBy(candidate => candidate.Score.CenterDistanceSquared)
            .FirstOrDefault();
        var bounds = targetDisplay.Bounds;
        diagnostic =
            $"Target={bounds.Left},{bounds.Top},{bounds.Right},{bounds.Bottom} " +
            $"Primary={(primaryTaskbar != IntPtr.Zero)} Secondary={secondaryCount} " +
            $"BestIntersection={match?.Score.IntersectionArea ?? 0}";
        return match is not null && match.Score.IntersectionArea > 0
            ? match.Handle
            : IntPtr.Zero;
    }

    private static (long IntersectionArea, long CenterDistanceSquared) CalculateTaskbarScore(
        IntPtr taskbar,
        NativeRect displayBounds)
    {
        if (!GetWindowRect(taskbar, out var taskbarBounds))
        {
            return (0, long.MaxValue);
        }

        var intersectionArea = EmbeddedTaskbarLayoutCalculator.CalculateIntersectionArea(
            new NativeRect(taskbarBounds.Left, taskbarBounds.Top, taskbarBounds.Right, taskbarBounds.Bottom),
            displayBounds);
        var taskbarCenterX = ((long)taskbarBounds.Left + taskbarBounds.Right) / 2;
        var taskbarCenterY = ((long)taskbarBounds.Top + taskbarBounds.Bottom) / 2;
        var displayCenterX = ((long)displayBounds.Left + displayBounds.Right) / 2;
        var displayCenterY = ((long)displayBounds.Top + displayBounds.Bottom) / 2;
        var deltaX = taskbarCenterX - displayCenterX;
        var deltaY = taskbarCenterY - displayCenterY;
        return (intersectionArea, (deltaX * deltaX) + (deltaY * deltaY));
    }

    private static IntPtr FindTaskbarContainer(IntPtr taskbar)
    {
        var reBar = FindWindowEx(taskbar, IntPtr.Zero, "ReBarWindow32", null);
        return reBar != IntPtr.Zero ? reBar : FindWindowEx(taskbar, IntPtr.Zero, "WorkerW", null);
    }

    private static (NativeRect? Bounds, NativeRect? WorkArea) ResolveDisplayWorkArea(
        DisplayMonitor? targetDisplay,
        TaskbarNativeMethods.NativeRect parentRect)
    {
        if (targetDisplay is not null)
        {
            return (targetDisplay.Bounds, targetDisplay.WorkArea);
        }

        var center = new TaskbarNativeMethods.NativePoint(
            parentRect.Left + ((parentRect.Right - parentRect.Left) / 2),
            parentRect.Top + ((parentRect.Bottom - parentRect.Top) / 2));
        var monitor = TaskbarNativeMethods.MonitorFromPoint(center, TaskbarNativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new TaskbarNativeMethods.MonitorInfo { Size = Marshal.SizeOf<TaskbarNativeMethods.MonitorInfo>() };
        if (monitor != IntPtr.Zero && TaskbarNativeMethods.GetMonitorInfo(monitor, ref info))
        {
            return (
                new NativeRect(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom),
                new NativeRect(info.WorkArea.Left, info.WorkArea.Top, info.WorkArea.Right, info.WorkArea.Bottom));
        }

        return (null, null);
    }

    internal static TaskbarBounds? GetEmbeddingBounds(DisplayMonitor display)
    {
        var taskbar = FindTaskbar(display, out _);
        if (taskbar == IntPtr.Zero) return null;
        var parent = IsWindows11() ? taskbar : FindTaskbarContainer(taskbar);
        if (parent == IntPtr.Zero || !GetWindowRect(parent, out var bounds) ||
            bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top)
            return null;
        var visible = EmbeddedTaskbarLayoutCalculator.ResolveVisibleTaskbarRect(
            new NativeRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom),
            display.Bounds,
            display.WorkArea);
        return new TaskbarBounds(0, 0, visible.Width / display.PixelsPerDip,
            visible.Height / display.PixelsPerDip);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowEx(
        IntPtr parent,
        IntPtr childAfter,
        string? className,
        string? windowName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr child, IntPtr parent);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out TaskbarNativeMethods.NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, [Out] char[] className, int maxCount);
}
