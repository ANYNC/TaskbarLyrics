using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

internal sealed class FloatingLyricsPanelController : IDisposable
{
    private static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(200);

    private sealed class Target(Window window, Func<DisplayMonitor?> display, Func<bool> contentVisible, Action<bool, bool> surface,
        FloatingWindowPlacement? windowPlacement, Action? dragCompleted)
    {
        internal Window Window { get; } = window;
        internal Func<DisplayMonitor?> Display { get; } = display;
        internal Func<bool> ContentVisible { get; } = contentVisible;
        internal LyricsRegionVisibilityController? RegionVisibility;
        internal LyricBackgroundSampler? BackgroundSampler;
        internal bool SurfaceVisible => RegionVisibility?.IsSurfaceVisible ?? ContentVisible();
        internal Action<bool, bool> Surface { get; } = surface;
        internal FloatingWindowPlacement? WindowPlacement { get; } = windowPlacement;
        internal Action? DragCompleted { get; } = dragCompleted;
        internal FloatingLyricsControlWindow? Panel;
        internal IFloatingPanelMaterial? Material;
        internal FloatingPlayerExtensionsWindow? ExtensionWindow;
        internal IFloatingPanelMaterial? ExtensionMaterial;
        internal Rect LyricsBounds = Rect.Empty;
        internal Rect CardBounds = Rect.Empty;
        internal Rect MaterialBounds = Rect.Empty;
        internal FloatingExtensionRailPlacement? ExtensionPlacement;
        internal Rect ExtensionMaterialBounds = Rect.Empty;
        internal bool CanExpand;
        internal bool Closing;
        internal Rect WorkArea = Rect.Empty;
        internal Rect ScreenBounds = Rect.Empty;
        internal bool Above;
        internal double Scale;
        internal bool HighContrast;
        internal bool Topmost;
        internal bool PlayerExtensions => ExtensionPlacement.HasValue;
        internal Func<Rect>? CoverBounds;
        internal Action<bool, bool>? LockChanged;
        internal bool Locked;
        internal bool CoverHovered;
        internal FloatingCoverUnlockWindow? UnlockWindow;
        internal Func<FloatingWindowSize>? ReadSize;
        internal Func<double, double>? ReadMinScale;
        internal Action<FloatingWindowSize, Rect>? PreviewSize;
        internal Action<FloatingWindowSize>? CommitSize;
        internal FloatingResizeGripWindow? ResizeGrip;
    }
    private readonly List<Target> _targets = [];
    private readonly DispatcherTimer _timer;
    private readonly Func<FloatingLyricsControlWindow> _create;
    private readonly Func<FloatingPlayerExtensionsWindow>? _createExtensions;
    private readonly Func<(System.Windows.Point Position, IntPtr Root)?> _readPointer;
    private readonly Func<bool>? _hasPlayerExtensions;
    private FloatingMaterialCompositor? _context;
    private Target? _candidate;
    private Target? _active;
    private long _enteredAt;
    private long _leftAt;
    private bool _suppressed;
    private bool _enabled;
    private bool _light;
    private double _brightness = AppSettings.DefaultFloatingPanelBrightness;
    private double _tintOpacity = AppSettings.DefaultFloatingPanelTintOpacity;
    private double _blurAmount = AppSettings.DefaultFloatingPanelBlurAmount;
    private bool _compositionUnavailable;
    private Target? _fadingTarget;
    private long _fadeStartedAt;
    private Target? _dragging;
    private bool _updatingDrag;
    private Target? _resizing;
    private FloatingWindowSizeGesture? _sizeGesture;
    private FloatingWindowSize _sizePreview;
    private Rect _sizeOriginalBounds;

    internal FloatingLyricsPanelController(Dispatcher dispatcher, Func<FloatingLyricsControlWindow> create,
        Func<(System.Windows.Point Position, IntPtr Root)?>? readPointer = null,
        Func<bool>? hasPlayerExtensions = null,
        Func<FloatingPlayerExtensionsWindow>? createExtensions = null)
    {
        _create = create;
        _createExtensions = createExtensions;
        _readPointer = readPointer ?? ReadPointer;
        _hasPlayerExtensions = hasPlayerExtensions;
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += Tick;
    }
    internal bool Enabled
    {
        set
        {
            if (_enabled == value) return;
            if (!value) _resizing?.ResizeGrip?.CancelAdjustment();
            _enabled = value;
            if (value)
            {
                foreach (var target in _targets) ApplyInputPolicy(target);
                _timer.Start();
            }
            else
            {
                _timer.Stop(); Close(immediate: true);
                foreach (var target in _targets)
                {
                    SetLocked(target, false);
                    ApplyInputPolicy(target);
                    Release(target);
                }
            }
        }
    }
    internal FloatingLyricsControlWindow? Panel => _active?.Panel;
    internal IEnumerable<FloatingLyricsControlWindow> Panels => _targets.Select(target => target.Panel).OfType<FloatingLyricsControlWindow>();
    internal bool IsAdjustingSize => _resizing is not null;

    private bool _showBackground;
    internal bool ShowBackground
    {
        get => _showBackground;
        set
        {
            if (_showBackground == value) return;
            _showBackground = value;
            foreach (var target in _targets)
            {
                if (value) target.BackgroundSampler?.ResumeAfterPanel();
                target.LyricsBounds = Rect.Empty;
                if (_enabled) Prepare(target, keepOpen: true);
            }
        }
    }

    internal void RegisterSizeAdjustment(Window window, Func<FloatingWindowSize> read,
        Action<FloatingWindowSize, Rect> preview, Action<FloatingWindowSize> commit,
        Func<double, double>? readMinScale = null)
    {
        var target = _targets.Find(target => target.Window == window)
            ?? throw new InvalidOperationException("Register the floating window before its sizing callbacks.");
        target.ReadSize = read;
        target.ReadMinScale = readMinScale;
        target.PreviewSize = preview;
        target.CommitSize = commit;
    }

    private void BeginSizeAdjustment(Target target, System.Windows.Point position)
    {
        if (!_enabled || target.Locked || _active != target || _dragging is not null ||
            target.ReadSize is null || target.Display() is not { } display) return;
        var scale = TaskbarNativeMethods.GetDpiForWindow(new WindowInteropHelper(target.Window).Handle) / 96.0;
        var minScale = target.ReadMinScale?.Invoke(scale) ?? AppSettings.MinimumLyricsLayoutScalePercent;
        _sizeOriginalBounds = GetBounds(target.Window);
        var initialSize = target.ReadSize();
        if (initialSize.ScalePercent < minScale) initialSize = initialSize with { ScalePercent = minScale };
        _sizePreview = initialSize;
        _sizeGesture = new(_sizePreview, position, scale, _sizeOriginalBounds.Width / scale, display.WorkAreaWidth / scale, minScale);
        _resizing = _dragging = target;
    }

    private void MoveSizeAdjustment(Target target, System.Windows.Point position)
    {
        if (_resizing != target || _sizeGesture is null) return;
        var size = _sizeGesture.Calculate(position);
        if (size == _sizePreview) return;
        _sizePreview = size;
        PreviewSizeAdjustment(target, size, restore: false);
    }

    private void PreviewSizeAdjustment(Target target, FloatingWindowSize size, bool restore)
    {
        if ((!restore && !target.Window.IsVisible) || target.Display() is not { } display ||
            new WindowInteropHelper(target.Window).Handle == IntPtr.Zero) return;
        _updatingDrag = true;
        try
        {
            target.PreviewSize?.Invoke(size, _sizeOriginalBounds);
            target.Window.UpdateLayout();
            var bounds = GetBounds(target.Window);
            var desired = restore ? _sizeOriginalBounds : FloatingWindowPlacement.Clamp(
                new Rect(_sizeOriginalBounds.Left, _sizeOriginalBounds.Bottom - bounds.Height, bounds.Width, bounds.Height), display.Bounds);
            if (bounds != desired)
            {
                TaskbarNativeMethods.SetWindowPos(new WindowInteropHelper(target.Window).Handle, IntPtr.Zero,
                    (int)Math.Round(desired.Left), (int)Math.Round(desired.Top),
                    (int)Math.Round(desired.Width), (int)Math.Round(desired.Height),
                    TaskbarNativeMethods.SWP_NOACTIVATE | TaskbarNativeMethods.SWP_NOZORDER);
            }
            target.LyricsBounds = Rect.Empty;
            Prepare(target, keepOpen: true);
        }
        finally { _updatingDrag = false; }
    }

    private void FinishSizeAdjustment(Target target, bool canceled)
    {
        if (_resizing != target || _sizeGesture is not { } gesture) return;
        _resizing = null;
        _sizeGesture = null;
        try
        {
            if (canceled) PreviewSizeAdjustment(target, gesture.Initial, restore: true);
            else if (_sizePreview != gesture.Initial && target.Window.IsVisible)
                target.CommitSize?.Invoke(_sizePreview);
        }
        finally
        {
            _dragging = null;
            _leftAt = 0;
            if (_enabled && target.Window.IsVisible)
            {
                target.LyricsBounds = Rect.Empty;
                Prepare(target, keepOpen: true);
            }
        }
    }
    internal void Configure(bool light, double brightness, double opacity, double blurAmount)
    {
        if (_light == light && _brightness.Equals(brightness) &&
            _tintOpacity.Equals(opacity) && _blurAmount.Equals(blurAmount))
            return;
        _light = light;
        _brightness = brightness;
        _tintOpacity = opacity;
        _blurAmount = blurAmount;
        foreach (var target in _targets) ApplyPalette(target);
    }

    private bool GetLightPalette(Target target) => target.BackgroundSampler?.HeldDarkText ?? _light;

    private void ApplyPalette(Target target)
    {
        var light = GetLightPalette(target);
        target.Panel?.SetPalette(light);
        target.Material?.Configure(light, _brightness, _tintOpacity, _blurAmount);
        if (target.ExtensionWindow is { } rail)
        {
            rail.SetPalette(light);
            rail.QueueAppearance = (_brightness, _tintOpacity, _blurAmount);
            if (rail.QueueOpen)
                PlaybackQueueWindow.UpdateAppearance(rail, light, _brightness, _tintOpacity, _blurAmount);
        }
        target.ExtensionMaterial?.Configure(light, _brightness, _tintOpacity, _blurAmount);
    }

    internal void Register(Window window, Func<DisplayMonitor?> display, Func<bool> contentVisible, Action<bool, bool> surface,
        FloatingWindowPlacement? windowPlacement = null, Action? dragCompleted = null,
        Func<Rect>? coverBounds = null, Action<bool, bool>? lockChanged = null,
        LyricsRegionVisibilityController? regionVisibility = null, LyricBackgroundSampler? backgroundSampler = null)
    {
        _targets.Add(new(window, display, contentVisible, surface, windowPlacement, dragCompleted)
        {
            CoverBounds = coverBounds,
            LockChanged = lockChanged,
            RegionVisibility = regionVisibility,
            BackgroundSampler = backgroundSampler
        });
        if (regionVisibility is not null) regionVisibility.SurfaceChanged += RegionSurfaceChanged;
        window.Closed += TargetClosed;
        window.LocationChanged += TargetMoved;
        window.SizeChanged += TargetResized;
        window.SourceInitialized += TargetSourceInitialized;
        ApplyInputPolicy(_targets[^1]);
    }
    private void RegionSurfaceChanged(object? sender, EventArgs e)
    {
        if (!_enabled) return;
        foreach (var target in _targets.Where(target => target.RegionVisibility == sender))
        {
            if (!target.ContentVisible()) target.UnlockWindow?.Hide();
            Prepare(target, keepOpen: true);
        }
    }
    private void TargetSourceInitialized(object? sender, EventArgs e)
    {
        var target = _targets.Find(item => item.Window == sender);
        if (target is not null) ApplyInputPolicy(target);
    }

    private void ApplyInputPolicy(Target target)
    {
        var handle = new WindowInteropHelper(target.Window).Handle;
        if (handle == IntPtr.Zero) return;
        var passive = _enabled && !ShowPlaybackControls;
        NativeWindowInteraction.SetClickThrough(handle, passive || target.Locked);
        if (!passive) return;
        if (target.UnlockWindow is { IsVisible: true }) target.UnlockWindow.Hide();
        if (!target.CoverHovered) return;
        target.CoverHovered = false;
        target.LockChanged?.Invoke(target.Locked, false);
    }

    private void TargetMoved(object? sender, EventArgs e)
    {
        if (_dragging is not { } target || target.Window != sender || _updatingDrag) return;
        _updatingDrag = true;
        try { Prepare(target, keepOpen: true); }
        finally { _updatingDrag = false; }
    }
    private void TargetResized(object sender, SizeChangedEventArgs e) => TargetMoved(sender, e);

    private void PanelDragStarted(FloatingLyricsControlWindow panel, System.Windows.Point pointer)
    {
        if (!_enabled || _dragging is not null || _active is not { } target || target.Panel != panel ||
            target.WindowPlacement?.BeginDrag(pointer) != true) return;
        _dragging = target;
    }

    private void PanelDragMoved(FloatingLyricsControlWindow panel, System.Windows.Point pointer)
    {
        if (_dragging is { } target && _resizing != target && target.Panel == panel)
            target.WindowPlacement?.MoveDrag(pointer);
    }

    private void PanelDragCompleted(FloatingLyricsControlWindow panel, bool canceled)
    {
        if (_dragging is not { } target || _resizing == target || target.Panel != panel) return;
        try
        {
            target.WindowPlacement?.EndDrag(canceled);
            if (_enabled && _active == target) target.DragCompleted?.Invoke();
        }
        finally
        {
            _dragging = null;
            if (_enabled && _active == target && !panel.IsClosed)
            {
                target.LyricsBounds = Rect.Empty; // Re-evaluate both panel positions after releasing the grip.
                Prepare(target, keepOpen: true);
                _leftAt = 0;
            }
        }
    }

    private void PanelExtensionsVisibilityChanged(object? sender, EventArgs e)
    {
        if (!_enabled) return;
        foreach (var target in _targets)
        {
            if (target.ExtensionWindow == sender)
            {
                target.LyricsBounds = Rect.Empty;
                Prepare(target, keepOpen: true);
            }
        }
    }

    internal void RefreshLayout()
    {
        if (!_enabled) return;
        foreach (var target in _targets)
        {
            target.LyricsBounds = Rect.Empty;
            Prepare(target, keepOpen: true);
        }
    }
    private void TargetClosed(object? sender, EventArgs e)
    {
        if (sender is not Window window) return;
        window.Closed -= TargetClosed;
        window.LocationChanged -= TargetMoved;
        window.SizeChanged -= TargetResized;
        window.SourceInitialized -= TargetSourceInitialized;
        var target = _targets.Find(item => item.Window == window);
        if (target is null) return;
        if (target.RegionVisibility is { } visibility) visibility.SurfaceChanged -= RegionSurfaceChanged;
        SetLocked(target, false);
        if (_active == target) Close(immediate: true);
        if (_candidate == target) _candidate = null;
        if (_fadingTarget == target) _fadingTarget = null;
        Release(target);
        _targets.Remove(target);
    }
    internal void Open(string displayId, Window? source = null)
    {
        var target = _targets.Find(target => source is not null ? target.Window == source : target.Display()?.Id == displayId);
        if (!_enabled || target is null || target.Locked || !Prepare(target)) return;
        _candidate = target;
        _suppressed = false;
        Show(target, focus: true);
    }
    internal void ResetLocks()
    {
        Close(immediate: true);
        foreach (var target in _targets) SetLocked(target, false);
    }

    internal bool IsLocked(Window window) => _targets.Find(target => target.Window == window)?.Locked == true;

    internal void ToggleLock(Window window)
    {
        var target = _targets.Find(target => target.Window == window);
        if (!_enabled || target is null) return;
        SetLocked(target, !target.Locked);
    }

    private void SetLocked(Target target, bool locked)
    {
        if (target.Locked == locked) return;
        var bounds = target.CoverBounds?.Invoke() ?? Rect.Empty;
        if (locked && (!target.Window.IsVisible || !target.ContentVisible() || bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)) return;
        if (_active == target) Close(immediate: true);
        target.Locked = locked;
        if (target.Closing) FinishClosing(target);
        target.LyricsBounds = Rect.Empty;
        if (locked)
        {
            if (!ShowBackground) Release(target);
            target.UnlockWindow = new FloatingCoverUnlockWindow(target.Window, () => SetLocked(target, false), hovered =>
            {
                if (!target.Locked || target.CoverHovered == hovered) return;
                target.CoverHovered = hovered;
                target.LockChanged?.Invoke(true, hovered);
            });
            var scale = TaskbarNativeMethods.GetDpiForWindow(new WindowInteropHelper(target.Window).Handle) / 96.0;
            if (ShowPlaybackControls) target.UnlockWindow.Position(bounds, scale);
        }
        else
        {
            target.UnlockWindow?.Close();
            target.UnlockWindow = null;
        }
        ApplyInputPolicy(target);
        if (_enabled && ShowBackground) Prepare(target);
        target.CoverHovered = ShowPlaybackControls && locked && target.UnlockWindow?.IsMouseOver == true;
        target.LockChanged?.Invoke(locked, target.CoverHovered);
        // Resume the usual hover delay after unlocking, including when the cursor stays on the cover.
        _candidate = null;
        _suppressed = false;
    }

    private bool _showPlaybackControls = true;
    internal bool ShowPlaybackControls
    {
        get => _showPlaybackControls;
        set
        {
            if (_showPlaybackControls == value) return;
            Close(immediate: true);
            _showPlaybackControls = value;
            _candidate = null;
            foreach (var target in _targets)
            {
                target.LyricsBounds = Rect.Empty;
                ApplyInputPolicy(target);
            }
        }
    }

    private bool Prepare(Target target, bool keepOpen = false)
    {
        if (!target.Window.IsVisible || !target.SurfaceVisible || target.Display() is not { } display)
        {
            if (_active == target) Close(immediate: true);
            Release(target); return false;
        }
        if (!target.ContentVisible() && _active == target) Close(suppressUntilLeave: false);
        var bounds = GetBounds(target.Window);
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return false;
        var scale = TaskbarNativeMethods.GetDpiForWindow(new WindowInteropHelper(target.Window).Handle) / 96.0;
        if (scale <= 0) scale = display.PixelsPerDip;
        var work = display.WorkArea;
        var workArea = new Rect(work.Left, work.Top, work.Width, work.Height);
        var screen = display.Bounds;
        var screenBounds = new Rect(screen.Left, screen.Top, screen.Width, screen.Height);
        try
        {
            var showExtensions = ShowPlaybackControls && _createExtensions is not null && (_hasPlayerExtensions?.Invoke() ?? false);
            var canReuseLayout = target.Material is not null && target.LyricsBounds == bounds && target.Scale == scale &&
                target.WorkArea == workArea && target.ScreenBounds == screenBounds && target.HighContrast == SystemParameters.HighContrast;
            if (canReuseLayout && target.PlayerExtensions == showExtensions)
            {
                if (target.Topmost != target.Window.Topmost)
                {
                    if (target.Panel is { IsClosed: false }) target.Panel.Topmost = target.Window.Topmost;
                    if (target.ExtensionWindow is { IsClosed: false }) target.ExtensionWindow.Topmost = target.Window.Topmost;
                    target.MaterialBounds = Rect.Empty;
                    target.ExtensionMaterialBounds = Rect.Empty;
                    UpdateMaterial(target);
                    target.ResizeGrip?.Position(target.CardBounds, scale, _active == target, GetLightPalette(target));
                    target.Topmost = target.Window.Topmost;
                }
                return EnsureWindowOrder(target) && target.CanExpand && target.ContentVisible();
            }
            if (target.Closing) FinishClosing(target);
            var onlyExtensionsChanged = canReuseLayout && target.PlayerExtensions != showExtensions;
            var remainVisible = _active == target && (keepOpen || _dragging == target || onlyExtensionsChanged);
            if (_active == target && !remainVisible) Close(immediate: true);
            if (target.Material is not null && target.HighContrast != SystemParameters.HighContrast) Release(target);
            var placement = _dragging == target
                ? FloatingLyricsPanelPlacement.Follow(bounds, target.Above, scale, ShowPlaybackControls)
                : FloatingLyricsPanelPlacement.Place(bounds, workArea, scale, ShowPlaybackControls);
            var requiredHeight = FloatingLyricsPanelPlacement.GetHeight(bounds.Width / scale, ShowPlaybackControls) * scale;
            target.CanExpand = !target.Locked && placement.Bounds.Height >= requiredHeight;
            if (!target.CanExpand && remainVisible)
            {
                Close(immediate: true);
                remainVisible = false;
            }
            if (!target.CanExpand && !ShowBackground) { Release(target); return false; }
            var createdMaterial = target.Material is null;
            target.Material ??= CreateMaterial();
            var createdPanel = false;
            if (target.CanExpand && (target.Panel is null || target.Panel.IsClosed))
            {
                createdPanel = true;
                target.Panel = _create();
                target.Panel.DragStarted += PanelDragStarted;
                target.Panel.DragMoved += PanelDragMoved;
                target.Panel.DragCompleted += PanelDragCompleted;
            }
            if (target.CanExpand)
            {
                target.Panel!.Prepare(target.Window, placement, scale, ShowPlaybackControls);
                if (createdPanel || target.Panel.IsPanelVisible != remainVisible)
                    target.Panel.SetPanelVisible(remainVisible, immediate: true);
            }
            var cardBounds = Rect.Union(bounds, placement.Bounds);
            FloatingExtensionRailPlacement? extensionPlacement = null;
            if (showExtensions && target.CanExpand)
            {
                extensionPlacement = _dragging == target && _resizing != target && target.ExtensionPlacement is { } previousRail
                    ? FloatingLyricsPanelPlacement.FollowExtensionRail(cardBounds, target.CardBounds, previousRail, target.Scale, scale)
                    : FloatingLyricsPanelPlacement.PlaceExtensionRail(cardBounds, screenBounds, scale);
            }
            var scaleChanged = !target.Scale.Equals(scale);
            var topmostChanged = target.Topmost != target.Window.Topmost;
            target.LyricsBounds = bounds;
            target.CardBounds = cardBounds;
            target.ExtensionPlacement = extensionPlacement;
            target.WorkArea = workArea;
            target.ScreenBounds = screenBounds;
            var directionChanged = target.Above != placement.Above;
            target.Above = placement.Above;
            target.Scale = scale;
            target.HighContrast = SystemParameters.HighContrast;
            target.Topmost = target.Window.Topmost;
            var createdExtensionMaterial = false;
            if (extensionPlacement is { } rail)
            {
                createdExtensionMaterial = target.ExtensionMaterial is null;
                target.ExtensionMaterial ??= CreateMaterial();
                var createdExtension = false;
                if (target.ExtensionWindow is null || target.ExtensionWindow.IsClosed)
                {
                    createdExtension = true;
                    target.ExtensionWindow = _createExtensions!();
                    target.ExtensionWindow.CreateQueueMaterial = CreateMaterial;
                    target.ExtensionWindow.ExtensionsVisibilityChanged += PanelExtensionsVisibilityChanged;
                }
                target.ExtensionWindow.PlaybackPanel = target.Panel;
                target.ExtensionWindow.GroupBounds = Rect.Union(cardBounds, rail.RailBounds);
                target.ExtensionWindow.Prepare(target.Window, rail.RailBounds);
                if (createdExtension || target.ExtensionWindow.IsPanelVisible != remainVisible)
                    target.ExtensionWindow.SetPanelVisible(remainVisible, immediate: true);
            }
            else if (target.ExtensionWindow is { IsPanelVisible: true })
            {
                target.ExtensionWindow.SetPanelVisible(false, immediate: true);
            }
            ApplyPalette(target);
            if (createdMaterial || scaleChanged || topmostChanged) target.MaterialBounds = Rect.Empty;
            if (createdExtensionMaterial || scaleChanged || topmostChanged) target.ExtensionMaterialBounds = Rect.Empty;
            UpdateMaterial(target);
            if (!target.Material.EnsureBelow(new WindowInteropHelper(target.Window).Handle))
            { Release(target); return false; }
            if (target.ReadSize is not null && target.ResizeGrip is null)
            {
                target.ResizeGrip = new FloatingResizeGripWindow(target.Window);
                target.ResizeGrip.AdjustmentStarted += position => BeginSizeAdjustment(target, position);
                target.ResizeGrip.AdjustmentMoved += position => MoveSizeAdjustment(target, position);
                target.ResizeGrip.AdjustmentCompleted += canceled => FinishSizeAdjustment(target, canceled);
            }
            target.ResizeGrip?.Position(target.CardBounds, scale, remainVisible, GetLightPalette(target));
            if (!EnsureWindowOrder(target)) { Release(target); return false; }
            if (remainVisible && directionChanged) target.Surface(true, target.Above);
            return target.CanExpand && target.ContentVisible();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or NotSupportedException)
        {
            Release(target);
            _timer.Stop();
            Log.Error($"Floating material initialization failed: {ex}");
            return false;
        }
    }

    private void UpdateMaterial(Target target, bool immediate = true)
    {
        if (target.Material is not { } material) return;
        var expanded = (_active == target || target.Closing) && !target.Locked;
        var visible = _enabled && target.Window.IsVisible && target.SurfaceVisible && (_active == target || ShowBackground);
        if (visible)
        {
            var bounds = expanded ? target.CardBounds : target.LyricsBounds;
            if (bounds.IsEmpty) return;
            if (target.MaterialBounds != bounds)
            {
                material.Position(bounds, target.Scale, new WindowInteropHelper(target.Window).Handle);
                target.MaterialBounds = bounds;
            }
        }
        material.SetVisible(visible, immediate);
        if (target.ExtensionMaterial is { } extensionMaterial)
        {
            var railBounds = target.ExtensionPlacement?.RailBounds ?? Rect.Empty;
            var extVisible = _enabled && target.Window.IsVisible && target.SurfaceVisible &&
                _active == target && !target.Locked && !railBounds.IsEmpty;
            if (extVisible && target.ExtensionMaterialBounds != railBounds)
            {
                var anchorHwnd = target.ExtensionWindow is { IsClosed: false } extWindow
                    ? new WindowInteropHelper(extWindow).Handle
                    : new WindowInteropHelper(target.Window).Handle;
                if (anchorHwnd != IntPtr.Zero)
                {
                    extensionMaterial.Position(railBounds, target.Scale, anchorHwnd);
                    target.ExtensionMaterialBounds = railBounds;
                }
            }
            extensionMaterial.SetVisible(extVisible, immediate);
        }
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (_dragging is not null) return;
        var pointer = _readPointer();
        Target? hovered = null;
        foreach (var target in _targets)
        {
            ApplyInputPolicy(target);
            if (target.Locked)
            {
                var cover = target.CoverBounds?.Invoke() ?? Rect.Empty;
                if (!target.Window.IsVisible || !target.SurfaceVisible || cover.IsEmpty || cover.Width <= 0 || cover.Height <= 0)
                    SetLocked(target, false);
                else
                {
                    var scale = TaskbarNativeMethods.GetDpiForWindow(new WindowInteropHelper(target.Window).Handle) / 96.0;
                    if (ShowPlaybackControls && target.ContentVisible() && target.UnlockWindow is { } unlock)
                    {
                        unlock.Position(cover, scale);
                        FloatingPanelWindowOrder.EnsureAbove(new WindowInteropHelper(unlock).Handle,
                            new WindowInteropHelper(target.Window).Handle);
                    }
                    else target.UnlockWindow?.Hide();
                    if (ShowBackground) Prepare(target);
                    continue;
                }
            }
            if (!Prepare(target)) continue;
            if (pointer is not { } currentPointer) continue;
            var (point, hoveredRoot) = currentPointer;
            var hoverBounds = _active == target || target.Closing ? target.CardBounds : target.LyricsBounds;
            var inMainCard = hoverBounds.Contains(point) && (hoveredRoot == target.Material!.Handle ||
                hoveredRoot == new WindowInteropHelper(target.Window).Handle || hoveredRoot == new WindowInteropHelper(target.Panel!).Handle ||
                target.ResizeGrip is { } grip && hoveredRoot == new WindowInteropHelper(grip).Handle);
            var inExtensions = (_active == target || target.Closing) && target.ExtensionPlacement is { } rail &&
                (rail.BridgeBounds.Contains(point) ||
                 (rail.RailBounds.Contains(point) &&
                  (target.ExtensionMaterial is { } extMat && hoveredRoot == extMat.Handle ||
                   target.ExtensionWindow is { IsClosed: false } extWin && hoveredRoot == new WindowInteropHelper(extWin).Handle)));
            if (inMainCard || inExtensions)
                hovered = target;
        }
        if (pointer is null) return;
        if (_active is not null && (hovered == _active ||
            _active.Panel is { IsActive: true, KeepOpenForKeyboard: true } ||
            _active.ExtensionWindow is { QueueOpen: true } or { IsActive: true, KeepOpenForKeyboard: true }))
        { _leftAt = 0; return; }
        if (_active is not null && (GetAsyncKeyState(1) & 0x8000) != 0) return;
        if (_active is not null)
        {
            if (_leftAt == 0) _leftAt = Stopwatch.GetTimestamp();
            if (Stopwatch.GetElapsedTime(_leftAt) >= HoverDelay) Close(suppressUntilLeave: false);
            return;
        }
        if (!ShowPlaybackControls) return;
        if (hovered is not null && hovered == _fadingTarget && !_suppressed &&
            hovered.Closing && Stopwatch.GetElapsedTime(_fadeStartedAt) < FloatingPanelAnimation.Duration)
        { Show(hovered); return; }
        if (hovered != _candidate)
        { _candidate = hovered; _enteredAt = Stopwatch.GetTimestamp(); _suppressed = false; }
        if (hovered is not null && !_suppressed && Stopwatch.GetElapsedTime(_enteredAt) >= HoverDelay) Show(hovered);
    }

    private static bool EnsureWindowOrder(Target target)
    {
        var lyrics = new WindowInteropHelper(target.Window).Handle;
        if (target.Material?.EnsureBelow(lyrics) != true) return false;
        if (target.Panel is { IsClosed: false } panel &&
            !FloatingPanelWindowOrder.EnsureAbove(new WindowInteropHelper(panel).Handle, lyrics)) return false;
        if (target.ResizeGrip is { IsVisible: true } grip &&
            !FloatingPanelWindowOrder.EnsureAbove(new WindowInteropHelper(grip).Handle,
                target.Panel is { } controls ? new WindowInteropHelper(controls).Handle : lyrics)) return false;
        if (target.PlayerExtensions && target.ExtensionWindow is { IsClosed: false } extWindow)
        {
            var extHwnd = new WindowInteropHelper(extWindow).Handle;
            if (extHwnd != IntPtr.Zero)
            {
                if (!FloatingPanelWindowOrder.EnsureBelow(extHwnd, target.Material.BottomHandle)) return false;
                if (target.ExtensionMaterial is { } extMat && !extMat.EnsureBelow(extHwnd)) return false;
            }
        }
        return true;
    }
    private static (System.Windows.Point Position, IntPtr Root)? ReadPointer()
    {
        if (!GetCursorPos(out var cursor)) return null;
        return (new System.Windows.Point(cursor.X, cursor.Y), GetAncestor(WindowFromPoint(cursor), 2));
    }

    private void Show(Target target, bool focus = false)
    {
        if (target.Locked) return;
        if (_active == target) { if (focus) target.Panel?.FocusControls(); return; }
        Close();
        _active = target;
        target.Closing = false;
        _suppressed = false;
        if (!ShowBackground) target.BackgroundSampler?.HoldForPanel();
        ApplyPalette(target);
        UpdateMaterial(target, immediate: false);
        EnsureWindowOrder(target);
        target.Panel!.SetPanelVisible(true);
        if (target.PlayerExtensions) target.ExtensionWindow?.SetPanelVisible(true);
        target.ResizeGrip?.Position(target.CardBounds, target.Scale, true, GetLightPalette(target));
        target.Surface(true, target.Above);
        if (focus) target.Panel.FocusControls();
    }

    private IFloatingPanelMaterial CreateMaterial()
    {
        if (!_compositionUnavailable && !SystemParameters.HighContrast)
        {
            try
            {
                _context ??= new FloatingMaterialCompositor();
                var material = new FloatingMaterialWindow(_context);
                if (material.UsesBackdrop) return material;
                material.Dispose();
                _compositionUnavailable = true;
                Log.Diagnostic("FLOATING_MATERIAL", "Host backdrop is unsupported; using translucent fallback");
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or NotSupportedException or DllNotFoundException)
            {
                _compositionUnavailable = true;
                Log.Diagnostic("FLOATING_MATERIAL", $"Native backdrop unavailable; using translucent fallback: {ex.GetType().Name}");
            }
        }
        return new FloatingMaterialFallbackWindow();
    }
    internal void Close(bool immediate = false, bool suppressUntilLeave = true)
    {
        _resizing?.ResizeGrip?.CancelAdjustment();
        var target = _active;
        _active = null;
        if (target is not null)
        {
            target.Closing = !immediate;
            UpdateMaterial(target, immediate);
            target.Panel?.SetPanelVisible(false, immediate, () => FinishClosing(target));
            target.ExtensionWindow?.SetPanelVisible(false, immediate);
            if (immediate) target.BackgroundSampler?.ResumeAfterPanel();
        }
        if (immediate)
        {
            foreach (var closing in _targets.Where(item => item.Closing))
            {
                closing.Panel?.SetPanelVisible(false, immediate: true);
                closing.ExtensionWindow?.SetPanelVisible(false, immediate: true);
                FinishClosing(closing);
            }
        }
        target?.ResizeGrip?.Hide();
        target?.Surface(false, false);
        _leftAt = 0;
        _suppressed = suppressUntilLeave;
        _fadingTarget = suppressUntilLeave || immediate ? null : target;
        _fadeStartedAt = Stopwatch.GetTimestamp();
        if (!suppressUntilLeave) _candidate = null;
    }
    private void FinishClosing(Target target)
    {
        if (!target.Closing || _active == target) return;
        target.Closing = false;
        target.Panel?.SetPanelVisible(false, immediate: true);
        target.ExtensionWindow?.SetPanelVisible(false, immediate: true);
        UpdateMaterial(target, immediate: true);
        target.BackgroundSampler?.ResumeAfterPanel();
    }
    private void Release(Target target)
    {
        if (_resizing == target) target.ResizeGrip?.CancelAdjustment();
        if (_active == target) Close(immediate: true);
        target.Closing = false;
        target.Panel?.SetPanelVisible(false, immediate: true);
        target.ExtensionWindow?.SetPanelVisible(false, immediate: true);
        target.Material?.Dispose(); target.Material = null;
        target.ExtensionMaterial?.Dispose(); target.ExtensionMaterial = null;
        target.BackgroundSampler?.ResumeAfterPanel();
        if (target.Panel is not null)
        {
            target.Panel.DragStarted -= PanelDragStarted;
            target.Panel.DragMoved -= PanelDragMoved;
            target.Panel.DragCompleted -= PanelDragCompleted;
        }
        if (target.ExtensionWindow is not null)
        {
            target.ExtensionWindow.ExtensionsVisibilityChanged -= PanelExtensionsVisibilityChanged;
        }
        target.Panel?.Close(); target.Panel = null;
        target.ExtensionWindow?.Close(); target.ExtensionWindow = null;
        target.ResizeGrip?.Close(); target.ResizeGrip = null;
        target.LyricsBounds = Rect.Empty; target.CardBounds = Rect.Empty; target.MaterialBounds = Rect.Empty;
        target.ExtensionPlacement = null; target.ExtensionMaterialBounds = Rect.Empty;
        target.CanExpand = false;
    }
    internal static Rect GetBounds(Window window)
    {
        if (!GetWindowRect(new WindowInteropHelper(window).Handle, out var bounds)) return Rect.Empty;
        return new Rect(bounds.Left, bounds.Top, Math.Max(0, bounds.Right - bounds.Left), Math.Max(0, bounds.Bottom - bounds.Top));
    }
    public void Dispose()
    {
        Enabled = false;
        _timer.Tick -= Tick;
        foreach (var target in _targets)
        {
            SetLocked(target, false);
            target.Window.Closed -= TargetClosed;
            target.Window.LocationChanged -= TargetMoved;
            target.Window.SizeChanged -= TargetResized;
            target.Window.SourceInitialized -= TargetSourceInitialized;
            if (target.RegionVisibility is { } visibility) visibility.SurfaceChanged -= RegionSurfaceChanged;
            Release(target);
        }
        _targets.Clear(); _candidate = null;
        _context?.Dispose(); _context = null;
    }
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out TaskbarNativeMethods.NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(TaskbarNativeMethods.NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(IntPtr window, out TaskbarNativeMethods.NativeRect bounds);
}
