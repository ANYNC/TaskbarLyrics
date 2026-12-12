using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace TaskbarLyrics.App;

internal sealed class FloatingMaterialFallbackWindow : Window, IFloatingPanelMaterial
{
    private const int ShadowPaddingDip = 36;
    private const double CornerRadiusDip = 12;
    private const double ShadowCasterInsetDip = 2;
    private readonly Border _surface = new() { CornerRadius = new CornerRadius(CornerRadiusDip) };
    private readonly Grid _visualRoot = new() { Opacity = 0 };
    private readonly Grid _shadowLayer = new() { Margin = new Thickness(-ShadowPaddingDip), IsHitTestVisible = false };
    private readonly DropShadowEffect _shadow = new()
    {
        Color = System.Windows.Media.Colors.Black,
        BlurRadius = 20,
        ShadowDepth = 4,
        Direction = 270
    };
    private HwndSource? _source;
    private bool _disposed;
    private bool _visible;
    private bool _animating;
    private bool _configured;
    private bool _lastLight;
    private double _lastBrightness;
    private double _lastTintOpacity;
    private bool _lastHighContrast;
    private int _lastX = int.MinValue;
    private int _lastY = int.MinValue;
    private int _lastWidth = int.MinValue;
    private int _lastHeight = int.MinValue;
    private double _lastScale = double.NaN;
    private IntPtr _lastAnchorHandle;
    public IntPtr Handle => new WindowInteropHelper(this).EnsureHandle();

    internal FloatingMaterialFallbackWindow(bool shadowOnly = false)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        var grid = new Grid { Margin = new Thickness(ShadowPaddingDip) };
        // DropShadowEffect also renders its source. Keep the caster inside the cutout
        // so antialiasing at the card edge cannot reveal opaque black pixels.
        _shadowLayer.Children.Add(new Border
        {
            Margin = new Thickness(ShadowPaddingDip + ShadowCasterInsetDip),
            CornerRadius = new CornerRadius(CornerRadiusDip - ShadowCasterInsetDip),
            Background = System.Windows.Media.Brushes.Black,
            Effect = _shadow
        });
        _visualRoot.Children.Add(_shadowLayer);
        _visualRoot.Children.Add(_surface);
        _surface.Visibility = shadowOnly ? Visibility.Hidden : Visibility.Visible;
        grid.Children.Add(_visualRoot);
        _surface.CacheMode = new BitmapCache();
        Content = grid;
        SourceInitialized += OnSourceInitialized;
    }

    public void Position(Rect cardBounds, double scale, IntPtr lyricsHandle)
    {
        var padding = (int)Math.Round(ShadowPaddingDip * scale);
        var x = (int)Math.Round(cardBounds.Left) - padding;
        var y = (int)Math.Round(cardBounds.Top) - padding;
        var width = (int)Math.Round(cardBounds.Width) + padding * 2;
        var height = (int)Math.Round(cardBounds.Height) + padding * 2;
        var sizeChanged = width != _lastWidth || height != _lastHeight || !scale.Equals(_lastScale);
        var positionChanged = x != _lastX || y != _lastY;
        var anchorChanged = lyricsHandle != _lastAnchorHandle;

        if (sizeChanged)
        {
            // Remove the caster and inner shadow so the translucent surface stays unchanged.
            // EvenOdd GeometryGroup avoids CPU boolean tessellation on curved corners during resize.
            var card = new Rect(ShadowPaddingDip, ShadowPaddingDip, cardBounds.Width / scale, cardBounds.Height / scale);
            var shadowClip = new GeometryGroup { FillRule = FillRule.EvenOdd };
            shadowClip.Children.Add(new RectangleGeometry(new Rect(0, 0, card.Width + ShadowPaddingDip * 2, card.Height + ShadowPaddingDip * 2)));
            shadowClip.Children.Add(new RectangleGeometry(card, CornerRadiusDip, CornerRadiusDip));
            shadowClip.Freeze();
            _shadowLayer.Clip = shadowClip;
        }

        if (!IsVisible || sizeChanged || positionChanged || anchorChanged)
        {
            var wasVisible = IsVisible;
            _lastX = x;
            _lastY = y;
            _lastWidth = width;
            _lastHeight = height;
            _lastScale = scale;
            _lastAnchorHandle = lyricsHandle;
            // Resize and move together: changing Height before Top moves the bottom edge.
            TaskbarNativeMethods.SetWindowPos(Handle, lyricsHandle, x, y, width, height,
                TaskbarNativeMethods.SWP_NOACTIVATE | (wasVisible && !sizeChanged ? TaskbarNativeMethods.SWP_NOSIZE : 0));
            if (!wasVisible) Show();
        }
    }
    public bool EnsureBelow(IntPtr lyricsHandle) => FloatingPanelWindowOrder.EnsureBelow(Handle, lyricsHandle);
    public void Configure(bool light, double brightness, double tintOpacity, double blurAmount)
    {
        var clampedBrightness = Math.Clamp(brightness, 0, 1);
        var clampedOpacity = Math.Clamp(tintOpacity, 0, 1);
        var highContrast = SystemParameters.HighContrast;
        if (_configured && _lastLight == light && _lastBrightness.Equals(clampedBrightness) &&
            _lastTintOpacity.Equals(clampedOpacity) && _lastHighContrast == highContrast)
            return;

        _configured = true;
        _lastLight = light;
        _lastBrightness = clampedBrightness;
        _lastTintOpacity = clampedOpacity;
        _lastHighContrast = highContrast;
        var level = (byte)Math.Round(light ? 180 + 75 * clampedBrightness : 24 + 140 * clampedBrightness);
        var brush = highContrast ? System.Windows.SystemColors.WindowBrush
            : new SolidColorBrush(System.Windows.Media.Color.FromArgb((byte)Math.Round(clampedOpacity * 255), level, level, level));
        if (!highContrast && brush.CanFreeze) brush.Freeze();
        _surface.Background = brush;
        _shadow.Opacity = highContrast ? 0 : light ? 0.16 : 0.30;
        _shadowLayer.Visibility = highContrast ? Visibility.Hidden : Visibility.Visible;
    }
    public Task PrepareAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public void SetVisible(bool visible, bool immediate = false)
    {
        var targetOpacity = visible ? 1.0 : 0.0;
        if (_visible == visible && (!immediate || (!_animating && _visualRoot.Opacity.Equals(targetOpacity))))
            return;
        _visible = visible;
        _animating = !immediate && FloatingPanelAnimation.IsEnabled;
        FloatingPanelAnimation.Fade(_visualRoot, visible, immediate, () => _animating = false);
    }
    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        TaskbarPlacementService.ApplyToolWindowStyle(Handle);
        NativeWindowInteraction.SetClickThrough(Handle, enabled: true);
        _source = HwndSource.FromHwnd(Handle);
        _source?.AddHook(WndProc);
    }
    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0021) { handled = true; return new IntPtr(3); }
        if (message != 0x0084) return IntPtr.Zero;
        handled = true;
        return new IntPtr(-1);
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SourceInitialized -= OnSourceInitialized;
        _source?.RemoveHook(WndProc);
        Close();
    }
}
