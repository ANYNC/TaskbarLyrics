using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

internal sealed partial class PlaybackQueueWindow : IDisposable
{
    private IFloatingPanelMaterial? _material;
    private Window? _host;
    private Window? _playbackPanel;
    private Action? _onGroupDeactivated;
    private readonly CancellationTokenSource _opening = new();
    private (bool Light, double Brightness, double Tint, double Blur) _appearance;
    private Rect _group;
    private Rect _bounds;
    private bool _closed;

    internal static void Toggle(Window host, PlayerExtensionController extensions, Func<IFloatingPanelMaterial> createMaterial,
        Rect group, bool light, double brightness, double tint, double blur, Window? playbackPanel = null,
        Action? onGroupDeactivated = null)
    {
        if (extensions.Queue is not null)
        {
            extensions.CloseQueue();
            return;
        }
        if (group.IsEmpty || extensions.OpenQueue() is not { } controller) return;
        try
        {
            var window = new PlaybackQueueWindow(controller)
            {
                Owner = host, Topmost = host.Topmost, _host = host, _group = group,
                _playbackPanel = playbackPanel, _onGroupDeactivated = onGroupDeactivated
            };
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(extensions.Queue, controller)) extensions.CloseQueue();
            };
            host.LocationChanged += window.HostMoved;
            host.SizeChanged += window.HostMoved;
            host.Deactivated += window.CheckActivation;
            if (playbackPanel is not null) playbackPanel.Deactivated += window.CheckActivation;
            window.Configure(light, brightness, tint, blur);
            // Capture the WPF dispatcher even when the rail was opened from a native callback.
            TaskObserver.Observe(window.Dispatcher.InvokeAsync(() => window.ShowPreparedAsync(createMaterial))
                .Task.Unwrap(), "prepare queue window");
        }
        catch (Exception ex)
        {
            extensions.CloseQueue();
            Log.Warn($"Cannot open playback queue: {ex}");
        }
    }

    private async Task ShowPreparedAsync(Func<IFloatingPanelMaterial> createMaterial)
    {
        if (_closed) return;
        var token = _opening.Token;
        try
        {
            _material = createMaterial();
            PanelMaterialPreparation.DisableInput(_material);
            while (true)
            {
                var appearance = _appearance;
                _material.Configure(appearance.Light, appearance.Brightness, appearance.Tint, appearance.Blur);
                Reposition(_group);
                var result = await PanelMaterialPreparation.PrepareAsync(_material, token);
                token.ThrowIfCancellationRequested();
                if (result != PanelMaterialPreparation.Result.Ready)
                {
                    _material.Dispose();
                    _material = new FloatingMaterialFallbackWindow();
                    PanelMaterialPreparation.DisableInput(_material);
                    continue;
                }
                if (appearance == _appearance) break;
            }
            Surface.Opacity = 0;
            Show();
            token.ThrowIfCancellationRequested();
            Reposition(_group);
            _material.SetVisible(true);
            FloatingPanelAnimation.Fade(Surface, visible: true, immediate: false);
            _positionTimer.Start();
            _controller.StartMonitoring(Dispatcher);
            Songs.Focus();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Warn($"Cannot show playback queue: {ex}");
            if (!_closed) Close();
        }
    }

    internal static void UpdateAppearance(Window owner, bool light, double brightness, double tint, double blur)
    {
        foreach (var window in owner.OwnedWindows.OfType<PlaybackQueueWindow>())
            window.Configure(light, brightness, tint, blur);
    }

    private void Configure(bool light, double brightness, double tint, double blur)
    {
        _appearance = (light, brightness, tint, blur);
        SetPalette(light);
        _material?.Configure(light, brightness, tint, blur);
    }

    internal const double DefaultWidthDip = 360d;
    internal const double DefaultHeightDip = 224d;
    internal const double MinHeightFloorDip = 124d;
    private static double? _sessionHeightDip;
    private double? _preferredHeightDip = _sessionHeightDip;
    private bool _resizingHeight;
    private bool _resizeRenderSubscribed;
    private bool _hasPendingResizeCursor;
    private System.Windows.Point _pendingResizeCursor;
    private double _resizeStartCursorY;
    private double _resizeStartHeightPx;
    private double? _resizeStartPreferredDip;
    private bool _resizeBottomAnchored;
    private double _resizeStartBottomPx;
    private Rect _resizeWork;
    private double _resizeScale;

    internal static void ResetSessionHeight() => _sessionHeightDip = null;

    internal static double MinHeightPx(Rect group, Rect work, double scale) =>
        Math.Min(work.Height, Math.Max(group.Height, Math.Round(MinHeightFloorDip * scale)));

    internal static double ComputeResizedHeightPx(double startHeightPx, double startCursorY, double currentCursorY,
        Rect group, Rect work, double scale, bool bottomAnchored, double currentBottomPx)
    {
        var minHeight = MinHeightPx(group, work, scale);
        var headroom = bottomAnchored && group.Bottom - work.Top >= minHeight
            ? group.Bottom - work.Top
            : currentBottomPx - work.Top;
        var maxHeight = Math.Min(work.Height, Math.Max(minHeight, headroom));
        return Math.Clamp(Math.Round(startHeightPx + (startCursorY - currentCursorY)), minHeight, maxHeight);
    }

    // Inputs and output are Win32 screen pixels. Only the design sizes are in DIP.
    internal static Rect Place(Rect group, Rect work, double scale, double? requestedHeightDip = null)
    {
        var gap = Math.Round(8 * scale);
        var width = Math.Min(work.Width, Math.Round(DefaultWidthDip * scale));
        var minHeight = MinHeightPx(group, work, scale);
        var height = Math.Clamp(Math.Round((requestedHeightDip ?? DefaultHeightDip) * scale), minHeight, work.Height);
        var x = group.Right + gap;
        var y = group.Bottom - height;
        if (x + width > work.Right)
        {
            x = group.Left - gap - width;
            if (x < work.Left)
            {
                x = group.Right - width;
                y = group.Top - gap - height;
                if (y < work.Top && group.Bottom + gap + height <= work.Bottom) y = group.Bottom + gap;
            }
        }
        return new Rect(Math.Clamp(x, work.Left, work.Right - width),
            Math.Clamp(y, work.Top, work.Bottom - height), width, height);
    }

    private bool TryGetMonitorMetrics(Rect group, out Rect work, out double scale)
    {
        work = default;
        scale = 1;
        if (_host is null) return false;
        scale = TaskbarNativeMethods.GetDpiForWindow(new WindowInteropHelper(_host).Handle) / 96d;
        if (scale <= 0) scale = 1;
        var monitor = TaskbarNativeMethods.MonitorFromPoint(
            new((int)(group.Left + group.Width / 2), (int)(group.Top + group.Height / 2)),
            TaskbarNativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new TaskbarNativeMethods.MonitorInfo { Size = Marshal.SizeOf<TaskbarNativeMethods.MonitorInfo>() };
        if (!TaskbarNativeMethods.GetMonitorInfo(monitor, ref info)) return false;
        var area = info.WorkArea;
        work = new Rect(area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top);
        return true;
    }

    private void OnResizeGripMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2) return;
        _preferredHeightDip = _sessionHeightDip = null;
        Reposition(_group);
        e.Handled = true;
    }

    private void OnResizeDragStarted(object sender, DragStartedEventArgs e)
    {
        StopResizeRenderCoalescing();
        if (_closed || _host is null || _group.IsEmpty || !TryGetMonitorMetrics(_group, out var work, out var scale)) return;
        if (NativeWindowInteraction.GetCursorPosition() is not { } cursor) return;
        _resizeStartCursorY = cursor.Y;
        _resizeStartHeightPx = _bounds.IsEmpty ? Math.Round(DefaultHeightDip * scale) : _bounds.Height;
        _resizeStartPreferredDip = _preferredHeightDip;
        _resizeBottomAnchored = !_bounds.IsEmpty && Math.Abs(_bounds.Bottom - _group.Bottom) <= 2;
        _resizeStartBottomPx = _bounds.IsEmpty ? _group.Bottom : _bounds.Bottom;
        _resizeWork = work;
        _resizeScale = scale;
        _resizingHeight = true;
    }

    private void OnResizeDragDelta(object sender, DragDeltaEventArgs e)
    {
        if (!_resizingHeight || NativeWindowInteraction.GetCursorPosition() is not { } cursor) return;
        _pendingResizeCursor = cursor;
        _hasPendingResizeCursor = true;
        if (!_resizeRenderSubscribed)
        {
            _resizeRenderSubscribed = true;
            CompositionTarget.Rendering += OnResizeRendering;
        }
    }

    private void OnResizeRendering(object? sender, EventArgs e)
    {
        if (!_hasPendingResizeCursor || !_resizingHeight)
        {
            StopResizeRenderCoalescing();
            return;
        }
        _hasPendingResizeCursor = false;
        ApplyResizeCursor(NativeWindowInteraction.GetCursorPosition() ?? _pendingResizeCursor);
    }

    private void ApplyResizeCursor(System.Windows.Point cursor)
    {
        var newHeightPx = ComputeResizedHeightPx(_resizeStartHeightPx, _resizeStartCursorY, cursor.Y,
            _group, _resizeWork, _resizeScale, _resizeBottomAnchored, _resizeStartBottomPx);
        _preferredHeightDip = newHeightPx / _resizeScale;
        Reposition(_group);
    }

    private void OnResizeDragCompleted(object sender, DragCompletedEventArgs e)
    {
        var hadPending = _hasPendingResizeCursor;
        var pending = _pendingResizeCursor;
        var wasResizing = _resizingHeight;
        _resizingHeight = false;
        StopResizeRenderCoalescing();
        if (!wasResizing) return;
        if (e.Canceled)
        {
            _preferredHeightDip = _resizeStartPreferredDip;
            Reposition(_group);
            return;
        }
        if (hadPending) ApplyResizeCursor(NativeWindowInteraction.GetCursorPosition() ?? pending);
        _sessionHeightDip = _preferredHeightDip;
    }

    private void StopResizeRenderCoalescing()
    {
        _hasPendingResizeCursor = false;
        if (!_resizeRenderSubscribed) return;
        _resizeRenderSubscribed = false;
        CompositionTarget.Rendering -= OnResizeRendering;
    }

    private void StopResizeDrag()
    {
        _resizingHeight = false;
        StopResizeRenderCoalescing();
        if (ResizeGrip.IsDragging) ResizeGrip.CancelDrag();
    }

    private void Reposition(Rect group)
    {
        if (_closed || _host is null || _material is null || group.IsEmpty) return;
        if (!TryGetMonitorMetrics(group, out var work, out var scale)) throw new InvalidOperationException("Queue display unavailable.");
        var bounds = Place(group, work, scale, _preferredHeightDip);
        var handle = new WindowInteropHelper(this).EnsureHandle();
        if (Topmost != _host.Topmost) Topmost = _host.Topmost;
        if (_bounds != bounds || !IsVisible)
        {
            _bounds = bounds;
            TaskbarNativeMethods.SetWindowPos(handle, IntPtr.Zero, (int)Math.Round(bounds.X), (int)Math.Round(bounds.Y),
                (int)bounds.Width, (int)bounds.Height, TaskbarNativeMethods.SWP_NOACTIVATE | TaskbarNativeMethods.SWP_NOZORDER);
            _material.Position(bounds, scale, handle);
        }
        if (!_material.EnsureBelow(handle)) throw new InvalidOperationException("Queue material unavailable.");
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        TaskbarPlacementService.ApplyToolWindowStyle(new WindowInteropHelper(this).Handle);
    }

    private void HostMoved(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(FollowHost));

    private void FollowHost()
    {
        if (_closed || _host is null || _resizingHeight) return;
        var group = _host is FloatingPlayerExtensionsWindow rail ? rail.GroupBounds : NativeWindowInteraction.GetScreenBounds(_host);
        if (group.IsEmpty) return;
        _group = group;
        try { Reposition(group); }
        catch (Exception ex)
        {
            Log.Warn($"Cannot reposition playback queue: {ex}");
            Close();
        }
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        CheckActivation(this, e);
    }

    private void CheckActivation(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_closed || IsActive || _host?.IsActive == true || _playbackPanel?.IsActive == true || _menu?.IsOpen == true) return;
            var dismiss = _onGroupDeactivated;
            Close();
            dismiss?.Invoke();
        }));
    }

    public void Dispose()
    {
        if (!_closed) Close();
    }

    private void ReleaseMaterial()
    {
        _closed = true;
        StopResizeDrag();
        _opening.Cancel();
        _opening.Dispose();
        if (_playbackPanel is not null) _playbackPanel.Deactivated -= CheckActivation;
        _playbackPanel = null;
        _onGroupDeactivated = null;
        if (_host is not null)
        {
            _host.LocationChanged -= HostMoved;
            _host.SizeChanged -= HostMoved;
            _host.Deactivated -= CheckActivation;
            _host = null;
        }
        _material?.Dispose();
        _material = null;
    }
}
