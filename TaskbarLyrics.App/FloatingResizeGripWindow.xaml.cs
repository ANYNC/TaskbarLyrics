using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Point = System.Windows.Point;
using Color = System.Windows.Media.Color;
using SystemColors = System.Windows.SystemColors;

namespace TaskbarLyrics.App;

internal partial class FloatingResizeGripWindow : Window
{
    private static readonly SolidColorBrush LightGripBrush = CreateFrozenBrush(Color.FromRgb(28, 29, 32));
    private static readonly SolidColorBrush DarkGripBrush = CreateFrozenBrush(Color.FromRgb(246, 247, 248));

    internal event Action<Point>? AdjustmentStarted;
    internal event Action<Point>? AdjustmentMoved;
    internal event Action<bool>? AdjustmentCompleted;

    private readonly Func<Point?> _readPointer;
    private bool? _light;
    private bool _highContrast;
    private int _lastX = int.MinValue;
    private int _lastY = int.MinValue;
    private int _lastWidth = int.MinValue;
    private int _lastHeight = int.MinValue;
    private Point _pendingPosition;
    private bool _hasPendingMove;
    private bool _dragging;
    private bool _renderSubscribed;

    internal FloatingResizeGripWindow(Window owner, Func<Point?>? readPointer = null)
    {
        InitializeComponent();
        Owner = owner;
        _readPointer = readPointer ?? NativeWindowInteraction.GetCursorPosition;
        SourceInitialized += (_, _) => TaskbarPlacementService.ApplyToolWindowStyle(new WindowInteropHelper(this).Handle);
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    internal void Position(Rect card, double scale, bool visible, bool light)
    {
        if (!visible)
        {
            if (IsVisible) Hide();
            return;
        }
        var highContrast = SystemParameters.HighContrast;
        if (_light != light || _highContrast != highContrast)
        {
            _light = light;
            _highContrast = highContrast;
            Resources["GripForeground"] = highContrast ? SystemColors.WindowTextBrush : light ? LightGripBrush : DarkGripBrush;
        }
        if (Topmost != Owner.Topmost) Topmost = Owner.Topmost;
        var x = (int)Math.Round(card.Right - Width * scale);
        var y = (int)Math.Round(card.Top);
        var width = (int)Math.Round(Width * scale);
        var height = (int)Math.Round(Height * scale);
        var sizeChanged = width != _lastWidth || height != _lastHeight;
        var positionChanged = x != _lastX || y != _lastY;
        if (!IsVisible || sizeChanged || positionChanged)
        {
            var wasVisible = IsVisible;
            if (!wasVisible)
            {
                Left = card.Right / scale - Width;
                Top = card.Top / scale;
                Show();
            }
            _lastX = x;
            _lastY = y;
            _lastWidth = width;
            _lastHeight = height;
            var flags = TaskbarNativeMethods.SWP_NOACTIVATE | TaskbarNativeMethods.SWP_NOZORDER |
                (wasVisible && !sizeChanged ? TaskbarNativeMethods.SWP_NOSIZE : 0);
            TaskbarNativeMethods.SetWindowPos(new WindowInteropHelper(this).EnsureHandle(), IntPtr.Zero,
                x, y, width, height, flags);
        }
    }

    internal void CancelAdjustment()
    {
        _dragging = false;
        StopRenderCoalescing();
        if (Grip.IsDragging) Grip.CancelDrag();
    }

    private void OnDragStarted(object sender, DragStartedEventArgs e)
    {
        StopRenderCoalescing();
        _dragging = true;
        Activate();
        Grip.Focus();
        if (_readPointer() is { } position) AdjustmentStarted?.Invoke(position);
    }

    private void OnDragDelta(object sender, DragDeltaEventArgs e)
    {
        // The grip HWND moves during preview; WPF's cached local mouse coordinates can lag behind it.
        // Coalesce high-frequency pointer deltas to at most one preview update per display render frame.
        if (_readPointer() is not { } position) return;
        _pendingPosition = position;
        _hasPendingMove = true;
        if (!_renderSubscribed)
        {
            _renderSubscribed = true;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!_hasPendingMove || (!_dragging && !Grip.IsDragging))
        {
            StopRenderCoalescing();
            return;
        }
        _hasPendingMove = false;
        var position = _readPointer() ?? _pendingPosition;
        AdjustmentMoved?.Invoke(position);
    }

    private void OnDragCompleted(object sender, DragCompletedEventArgs e)
    {
        var hadPending = _hasPendingMove;
        var pending = _pendingPosition;
        _dragging = false;
        StopRenderCoalescing();
        if (!e.Canceled && hadPending)
            AdjustmentMoved?.Invoke(_readPointer() ?? pending);
        AdjustmentCompleted?.Invoke(e.Canceled);
    }

    private void StopRenderCoalescing()
    {
        _hasPendingMove = false;
        if (!_renderSubscribed) return;
        _renderSubscribed = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !Grip.IsDragging) return;
        e.Handled = true;
        CancelAdjustment();
    }
    protected override void OnClosed(EventArgs e)
    {
        StopRenderCoalescing();
        AdjustmentStarted = null;
        AdjustmentMoved = null;
        AdjustmentCompleted = null;
        base.OnClosed(e);
    }
}
