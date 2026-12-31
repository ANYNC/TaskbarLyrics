using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TaskbarLyrics.Core.Utilities;
using Color = System.Windows.Media.Color;
using SystemColors = System.Windows.SystemColors;

namespace TaskbarLyrics.App;

internal partial class FloatingPlayerExtensionsWindow : Window
{
    public static readonly DependencyProperty ShowKeyboardFocusProperty = DependencyProperty.Register(
        nameof(ShowKeyboardFocus), typeof(bool), typeof(FloatingPlayerExtensionsWindow), new PropertyMetadata(false));

    public bool ShowKeyboardFocus
    {
        get => (bool)GetValue(ShowKeyboardFocusProperty);
        private set => SetValue(ShowKeyboardFocusProperty, value);
    }

    private readonly PlayerExtensionController _extensions;
    private readonly TimeProvider _timeProvider;
    private DateTimeOffset _suppressSyntheticFocusUntil;
    private MediaHotkeyBinding? _suppressedSyntheticBinding;
    private bool? _light;
    private bool _highContrast;
    private bool _extensionsVisible;
    private bool _lastExtensionsStateVisible;
    private int _visibilityGeneration;
    private int _lastX = int.MinValue;
    private int _lastY = int.MinValue;
    private int _lastWidth = int.MinValue;
    private int _lastHeight = int.MinValue;

    internal Func<IFloatingPanelMaterial>? CreateQueueMaterial { get; set; }
    internal FloatingLyricsControlWindow? PlaybackPanel { get; set; }
    internal Rect GroupBounds { get; set; }
    internal bool QueueOpen => _extensions.State.QueueOpen;
    internal (double Brightness, double Tint, double Blur) QueueAppearance { get; set; }
    internal bool IsClosed { get; private set; }
    internal bool IsPanelVisible { get; private set; }
    internal bool KeepOpenForKeyboard { get; private set; }
    internal bool HasVisiblePlayerExtensions => _extensions.State.IsVisible;
    internal Action<string>? OpenPlayerSettings { private get; set; }
    internal event EventHandler? Dismissed;
    internal event EventHandler? ExtensionsVisibilityChanged;

    internal FloatingPlayerExtensionsWindow(PlayerExtensionController extensions, TimeProvider? timeProvider = null)
    {
        InitializeComponent();
        _extensions = extensions;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _extensions.Changed += OnExtensionsChanged;
        _lastExtensionsStateVisible = _extensions.State.IsVisible;
        SourceInitialized += OnSourceInitialized;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewMouseDown += OnPreviewMouseDown;
        MouseMove += OnMouseMove;
        VisualRoot.Opacity = 0;
        PaintPlayerExtensions();
    }

    internal void SetPalette(bool light)
    {
        if (IsClosed || (_light == light && _highContrast == SystemParameters.HighContrast)) return;
        _light = light;
        _highContrast = SystemParameters.HighContrast;
        Resources["PanelForeground"] = _highContrast ? SystemColors.WindowTextBrush : new SolidColorBrush(light ? Color.FromRgb(28, 29, 32) : Color.FromRgb(246, 247, 248));
        Resources["PanelSubtle"] = _highContrast ? SystemColors.WindowTextBrush : new SolidColorBrush(light ? Color.FromRgb(98, 103, 113) : Color.FromRgb(169, 173, 181));
        Resources["PanelLine"] = _highContrast ? SystemColors.WindowTextBrush : new SolidColorBrush(light ? Color.FromRgb(186, 188, 192) : Color.FromRgb(98, 101, 106));
        Resources["PanelButton"] = _highContrast ? SystemColors.HighlightBrush : new SolidColorBrush(light ? Color.FromRgb(41, 45, 52) : Color.FromRgb(238, 241, 245));
        Resources["PanelButtonText"] = _highContrast ? SystemColors.HighlightTextBrush : new SolidColorBrush(light ? Colors.White : Color.FromRgb(32, 33, 36));
        PaintPlayerExtensions();
    }

    internal void Prepare(Window owner, Rect bounds)
    {
        if (IsClosed) return;
        if (Topmost != owner.Topmost) Topmost = owner.Topmost;
        KeepOpenForKeyboard = false;
        var x = (int)Math.Round(bounds.Left);
        var y = (int)Math.Round(bounds.Top);
        var width = (int)Math.Round(bounds.Width);
        var height = (int)Math.Round(bounds.Height);
        var sizeChanged = width != _lastWidth || height != _lastHeight;
        var positionChanged = x != _lastX || y != _lastY;
        if (!IsVisible || sizeChanged || positionChanged)
        {
            var wasVisible = IsVisible;
            _lastX = x;
            _lastY = y;
            _lastWidth = width;
            _lastHeight = height;
            TaskbarNativeMethods.SetWindowPos(new WindowInteropHelper(this).EnsureHandle(), IntPtr.Zero,
                x, y, width, height,
                TaskbarNativeMethods.SWP_NOZORDER | TaskbarNativeMethods.SWP_NOACTIVATE |
                (wasVisible && !sizeChanged ? TaskbarNativeMethods.SWP_NOSIZE : 0));
            if (!wasVisible) Show();
        }
    }

    internal void SetPanelVisible(bool visible, bool immediate = false, Action? completed = null)
    {
        if (IsClosed) return;
        IsPanelVisible = visible;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero) NativeWindowInteraction.SetClickThrough(handle, enabled: !visible);
        VisualRoot.IsHitTestVisible = visible;
        foreach (var control in new System.Windows.Controls.Control[]
        {
            OpenPlayerButton, FavoriteStatus, PlaybackQueueButton, OpenPlayerSettingsButton
        }) control.IsTabStop = visible;
        if (_extensionsVisible != visible)
        {
            _extensionsVisible = visible;
            _extensions.SetVisible(visible);
        }
        if (!visible)
        {
            ShowKeyboardFocus = false;
            KeepOpenForKeyboard = false;
            if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
        }
        var generation = ++_visibilityGeneration;
        FloatingPanelAnimation.Fade(VisualRoot, visible, immediate, () =>
        {
            if (!IsClosed && generation == _visibilityGeneration) completed?.Invoke();
        });
    }

    private void OnExtensionsChanged()
    {
        if (IsClosed) return;
        PaintPlayerExtensions();
        var visible = HasVisiblePlayerExtensions;
        if (_lastExtensionsStateVisible != visible)
        {
            _lastExtensionsStateVisible = visible;
            ExtensionsVisibilityChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void PaintPlayerExtensions()
    {
        if (IsClosed) return;
        var state = _extensions.State;
        PlayerExtensionPanelRenderer.ApplyVisibility(state, OpenPlayerButton, PlaybackQueueButton, FavoriteStatus);
        PlayerExtensionPanelRenderer.PaintOpenApp(state, OpenPlayerButton, OpenPlayerIcon);
        PlayerExtensionPanelRenderer.PaintPlaybackQueue(state, PlaybackQueueButton, PlaybackQueueIcon, _light);
        PlayerExtensionPanelRenderer.PaintFavorite(state, this, FavoriteStatus, FavoriteHeart);
    }

    private void OnOpenPlayer(object sender, RoutedEventArgs e)
    {
        if (!IsPanelVisible || !OpenPlayerButton.IsEnabled) return;
        AutomationProperties.SetName(OpenPlayerButton, Text.T("UI_OpenApp"));
        TaskObserver.Observe(OpenPlayerAsync(), "floating rail open player");
    }

    private async Task OpenPlayerAsync()
    {
        var opened = await _extensions.OpenAppAsync();
        if (!IsPanelVisible || IsClosed) return;
        if (opened == true) Dismissed?.Invoke(this, EventArgs.Empty);
        else if (opened == false) AutomationProperties.SetName(OpenPlayerButton, Text.T("UI_OpenPlayerUnavailable"));
    }

    private void OnPlaybackQueueClick(object sender, RoutedEventArgs e)
    {
        if (IsPanelVisible && PlaybackQueueButton.IsEnabled && CreateQueueMaterial is { } create)
            PlaybackQueueWindow.Toggle(this, _extensions, create, GroupBounds, _light ?? NativeWindowTheme.IsLight,
                QueueAppearance.Brightness, QueueAppearance.Tint, QueueAppearance.Blur, PlaybackPanel);
    }

    private void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (!IsPanelVisible || !FavoriteStatus.IsEnabled) return;
        var pointer = !ShowKeyboardFocus;
        TaskObserver.Observe(_extensions.ToggleFavoriteAsync(async (binding, cancellationToken) =>
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            cancellationToken.ThrowIfCancellationRequested();
            if (pointer && binding is { } shortcut)
            {
                _suppressedSyntheticBinding = shortcut;
                _suppressSyntheticFocusUntil = _timeProvider.GetUtcNow().AddMilliseconds(250);
            }
        }), "floating rail favorite command");
    }

    private void OnOpenPlayerSettings(object sender, RoutedEventArgs e)
    {
        if (!IsPanelVisible || !_extensions.State.IsVisible ||
            _extensions.State.SettingsSourceId is not { } id || OpenPlayerSettings is not { } open) return;
        Dismissed?.Invoke(this, EventArgs.Empty);
        open(id);
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!IsPanelVisible) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (QueueOpen) { _extensions.CloseQueue(); return; }
            Dismissed?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (IsSuppressedSyntheticFavoriteKey(e.Key)) return;
        ShowKeyboardFocus = true;
        KeepOpenForKeyboard = true;
    }

    private void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e) => KeepOpenForKeyboard = false;
    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e) => ShowKeyboardFocus = false;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        TaskbarPlacementService.ApplyToolWindowStyle(handle);
        NativeWindowInteraction.SetClickThrough(handle, enabled: !IsPanelVisible);
    }

    private bool IsSuppressedSyntheticFavoriteKey(Key key)
    {
        if (ShowKeyboardFocus || _suppressedSyntheticBinding is not { } binding) return false;
        if (_timeProvider.GetUtcNow() > _suppressSyntheticFocusUntil)
        {
            _suppressedSyntheticBinding = null;
            return false;
        }
        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey == binding.VirtualKey) return true;
        return key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.System;
    }

    protected override void OnClosed(EventArgs e)
    {
        IsClosed = true;
        PlaybackPanel = null;
        _extensions.Changed -= OnExtensionsChanged;
        if (_extensionsVisible)
        {
            _extensionsVisible = false;
            _extensions.SetVisible(false);
        }
        SourceInitialized -= OnSourceInitialized;
        PreviewKeyDown -= OnPreviewKeyDown;
        PreviewMouseDown -= OnPreviewMouseDown;
        MouseMove -= OnMouseMove;
        base.OnClosed(e);
    }
}
