using System.Text.Json;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using WpfMedia = System.Windows.Media;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed partial class FloatingPanelInputTests
{
    [Theory]
    [InlineData("SettingsButton", "settings")]
    [InlineData("LyricMatchingButton", "matching")]
    public void TrayMenuClosesBeforeOpeningTheRequestedPageOnce(string buttonName, string page)
    {
        RunSta(() =>
        {
            var events = new List<string>();
            var menu = CreateModeMenu(false, _ => { },
                openLyricMatching: () => events.Add("matching"),
                openSettings: () => events.Add("settings"));
            menu.Closed += (_, _) => events.Add("closed");
            try
            {
                menu.Show();
                var button = Assert.IsType<Button>(menu.FindName(buttonName));
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal(new[] { "closed", page }, events);
            }
            finally { if (menu.IsVisible) menu.Close(); }
        });
    }

    [Fact]
    public void TrayMenuUsesTheSavedSwitchStates()
    {
        RunSta(() =>
        {
            var panelToggles = 0;
            var closed = false;
            var menu = CreateModeMenu(false, _ => { }, new(true, false, true, false), () => panelToggles++);
            menu.Closed += (_, _) => closed = true;
            try
            {
                Assert.True(Assert.IsType<ToggleButton>(menu.FindName("LyricsSwitch")).IsChecked);
                Assert.False(Assert.IsType<ToggleButton>(menu.FindName("TranslationSwitch")).IsChecked);
                Assert.True(Assert.IsType<ToggleButton>(menu.FindName("WordScanningSwitch")).IsChecked);
                var panelSwitch = Assert.IsType<ToggleButton>(menu.FindName("ControlPanelSwitch"));
                Assert.False(panelSwitch.IsChecked);

                panelSwitch.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                PumpMessages();
                Assert.Equal(1, panelToggles);
                Assert.True(panelSwitch.IsChecked);
                Assert.False(closed);
                panelSwitch.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                PumpMessages();
                Assert.Equal(2, panelToggles);
                Assert.False(panelSwitch.IsChecked);
            }
            finally { menu.Close(); }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TraySwitchStartsAtSavedStateAndReversesFromCurrentPosition(bool initial)
    {
        RunSta(() =>
        {
            var menu = CreateModeMenu(false, _ => { }, new(initial, false, false, false));
            try
            {
                menu.Show();
                var row = (ToggleButton)menu.FindName("LyricsSwitch");
                var indicator = Assert.Single(((Grid)row.Content).Children.OfType<TraySwitchIndicator>());
                var offset = indicator.ThumbOffset;
                var track = indicator.CheckedTrack;
                Assert.Equal(initial ? 12 : 0, offset.X);
                Assert.Equal(initial ? 1 : 0, track.Opacity);
                Assert.False(offset.HasAnimatedProperties);

                row.IsChecked = !initial;
                var animate = SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
                Assert.Equal(animate, offset.HasAnimatedProperties);
                if (animate)
                {
                    PumpMessages(TimeSpan.FromMilliseconds(60));
                    var position = offset.X;
                    var opacity = track.Opacity;
                    row.IsChecked = initial;
                    Assert.Equal(position, offset.X);
                    Assert.Equal(opacity, track.Opacity);
                    PumpMessages(TimeSpan.FromMilliseconds(300));
                }
                else
                {
                    Assert.Equal(initial ? 0 : 12, offset.X);
                    Assert.Equal(initial ? 0 : 1, track.Opacity);
                    row.IsChecked = initial;
                }

                Assert.Equal(initial ? 12 : 0, offset.X);
                Assert.Equal(initial ? 1 : 0, track.Opacity);
            }
            finally { menu.Close(); }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TrayDisplayModeOpensInsideWorkAreaWithoutTakingFocus(bool floating)
    {
        RunSta(() =>
        {
            var input = new TextBox();
            var foreground = new Window { Width = 100, Height = 100, ShowInTaskbar = false, Content = input };
            var menu = CreateModeMenu(floating, _ => { });
            try
            {
                foreground.Show();
                foreground.Activate();
                input.Focus();
                PumpMessages();
                Assert.True(foreground.IsActive);
                Assert.Same(input, Keyboard.FocusedElement);
                var deactivations = 0;
                var menuActivations = 0;
                foreground.Deactivated += (_, _) => deactivations++;
                menu.Activated += (_, _) => menuActivations++;
                var work = DisplayMonitorService.GetDisplays().First(display => display.IsPrimary).WorkArea;
                menu.ShowAt(new System.Drawing.Point(work.Right - 8, work.Bottom - 8));
                PumpMessages();
                Assert.True(foreground.IsActive);
                Assert.False(menu.IsActive);
                Assert.Equal(0, deactivations);
                Assert.Equal(0, menuActivations);
                Assert.Same(input, Keyboard.FocusedElement);
                Assert.True(((RadioButton)menu.FindName(floating ? "FloatingModeButton" : "TaskbarModeButton")).IsChecked);
                var bounds = FloatingLyricsPanelController.GetBounds(menu);
                Assert.True(bounds.Left >= work.Left && bounds.Right <= work.Right);
                Assert.True(bounds.Top >= work.Top && bounds.Bottom <= work.Bottom);
            }
            finally { menu.Close(); foreground.Close(); }
        });
    }

    [Fact]
    public void TrayDisplayModeSupportsAccessibleSelectionWithoutRunningTheCommandTwice()
    {
        RunSta(() =>
        {
            var changes = new List<bool>();
            var menu = CreateModeMenu(false, changes.Add);
            try
            {
                var floating = (RadioButton)menu.FindName("FloatingModeButton");
                var peer = new RadioButtonAutomationPeer(floating);
                var selection = Assert.IsAssignableFrom<ISelectionItemProvider>(peer.GetPattern(PatternInterface.SelectionItem));
                selection.Select();
                floating.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.True(Assert.Single(changes));
            }
            finally { menu.Close(); }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TrayDisplayModeFitsEqualSegmentsAndUsesTheCurrentTheme(bool light, bool floating)
    {
        RunSta(() =>
        {
            NativeWindowTheme.SetMode(light ? ToolWindowTheme.Light : ToolWindowTheme.Dark);
            const string modeHotkey = "Ctrl+Shift+F9";
            var menu = CreateModeMenu(floating, _ => { }, new(true, false, true, false), modeHotkey: modeHotkey);
            try
            {
                var shortcut = Assert.IsType<TextBlock>(menu.FindName("ToggleDisplayModeHotkeyText"));
                Assert.Equal(modeHotkey, shortcut.Text);
                Assert.Equal(Visibility.Visible, shortcut.Visibility);
                var content = (FrameworkElement)menu.Content;
                content.Measure(new System.Windows.Size(menu.Width, menu.Height));
                content.Arrange(new Rect(0, 0, menu.Width, menu.Height));
                content.UpdateLayout();
                var taskbar = (RadioButton)menu.FindName("TaskbarModeButton");
                var floatingButton = (RadioButton)menu.FindName("FloatingModeButton");
                Assert.Equal(taskbar.ActualWidth, floatingButton.ActualWidth);
                var settings = (Button)menu.FindName("SettingsButton");
                var exit = (Button)menu.FindName("ExitButton");
                Assert.InRange(Math.Abs(settings.ActualWidth - exit.ActualWidth), 0, 1);
                Assert.True(settings.ActualWidth > 0 && exit.ActualWidth > 0);
                var settingsContent = Assert.IsType<StackPanel>(settings.Content);
                var exitContent = Assert.IsType<StackPanel>(exit.Content);
                Assert.InRange(settingsContent.TranslatePoint(new System.Windows.Point(0, 0), content).X, 15.5, 16.5);
                Assert.InRange(content.ActualWidth -
                    exitContent.TranslatePoint(new System.Windows.Point(exitContent.ActualWidth, 0), content).X, 15.5, 16.5);
                Assert.InRange(taskbar.ActualWidth, 90, 100);
                Assert.True(taskbar.ActualHeight >= 28);
                Assert.True(taskbar.DesiredSize.Width <= taskbar.ActualWidth);
                var selected = floating ? floatingButton : taskbar;
                if (!SystemParameters.HighContrast)
                {
                    static WpfMedia.Color Gray(byte value) => WpfMedia.Color.FromRgb(value, value, value);

                    var surface = Assert.IsType<Border>(menu.FindName("MenuSurface"));
                    Assert.Equal(light ? Gray(0xFF) : Gray(0x1C), Assert.IsType<WpfMedia.SolidColorBrush>(surface.Background).Color);
                    Assert.Equal(light ? Gray(0x59) : Gray(0xA9), Assert.IsType<WpfMedia.SolidColorBrush>(shortcut.Foreground).Color);
                    Assert.Equal(light ? Gray(0xFF) : Gray(0x30), Assert.IsType<WpfMedia.SolidColorBrush>(selected.Background).Color);
                }
                if (Environment.GetEnvironmentVariable("TASKBARLYRICS_TRAY_PREVIEW") is { Length: > 0 } previewDirectory)
                {
                    Directory.CreateDirectory(previewDirectory);
                    var bitmap = new RenderTargetBitmap((int)menu.Width, (int)menu.Height, 96, 96, WpfMedia.PixelFormats.Pbgra32);
                    bitmap.Render(content);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = File.Create(Path.Combine(previewDirectory, $"tray-{(light ? "light" : "dark")}-{(floating ? "floating" : "taskbar")}.png"));
                    encoder.Save(stream);
                }
            }
            finally { menu.Close(); NativeWindowTheme.SetMode(ToolWindowTheme.System); }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TrayDisplayModeShowsCurrentSelectionAndCommitsOnlyChangedMode(bool current, bool selected)
    {
        RunSta(() =>
        {
            var changes = new List<bool>();
            var closed = false;
            var menu = CreateModeMenu(current, value => { Assert.False(closed); changes.Add(value); });
            menu.Closed += (_, _) => closed = true;
            try
            {
                var taskbar = (RadioButton)menu.FindName("TaskbarModeButton");
                var floating = (RadioButton)menu.FindName("FloatingModeButton");
                Assert.Equal(!current, taskbar.IsChecked);
                Assert.Equal(current, floating.IsChecked);
                Assert.Empty(changes);
                (selected ? floating : taskbar).IsChecked = true;
                Assert.False(closed);
                if (current == selected) Assert.Empty(changes);
                else Assert.Equal(selected, Assert.Single(changes));
            }
            finally { menu.Close(); }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TrayDisplayModeKeyboardConfirmsWithEnterAndCancelsWithEscape(bool cancel)
    {
        RunSta(() =>
        {
            var changes = new List<bool>();
            var menu = CreateModeMenu(false, changes.Add);
            try
            {
                var work = DisplayMonitorService.GetDisplays().First(display => display.IsPrimary).WorkArea;
                menu.ShowAt(new System.Drawing.Point(work.Right - 8, work.Bottom - 8));
                var source = HwndSource.FromHwnd(new WindowInteropHelper(menu).EnsureHandle());
                var taskbar = (RadioButton)menu.FindName("TaskbarModeButton");
                var floating = (RadioButton)menu.FindName("FloatingModeButton");
                menu.Activate();
                taskbar.Focus();
                var move = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Right) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                taskbar.RaiseEvent(move);
                Assert.True(move.Handled);
                Assert.Same(floating, Keyboard.FocusedElement);
                Assert.True(taskbar.IsChecked);
                Assert.Empty(changes);
                var commit = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, cancel ? Key.Escape : Key.Enter)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                floating.RaiseEvent(commit);
                Assert.True(commit.Handled);
                if (cancel) Assert.Empty(changes);
                else Assert.True(Assert.Single(changes));
            }
            finally { menu.Close(); }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TrayDisplayModeClonesSettingsAndPreservesBothModesPreferences(bool floating)
    {
        var current = new AppSettings
        {
            UseFloatingWindow = !floating,
            WindowWidth = 620,
            FloatingWindowWidth = 810,
            LyricsLayoutScalePercent = 110,
            FloatingLyricsLayoutScalePercent = 140,
            ShowLyricTranslation = true,
            LyricsDisplayMode = LyricsDisplayMode.Selected,
            SelectedDisplayIds = ["display-A"]
        };
        var before = JsonSerializer.SerializeToElement(current);
        var next = App.CreateDisplayModeSettings(current, floating, new TaskbarEmbeddingConstraints(1920, 96), out var message);
        Assert.Equal(floating, next.UseFloatingWindow);
        Assert.Empty(message);
        Assert.Equal(before.GetRawText(), JsonSerializer.SerializeToElement(current).GetRawText());
        foreach (var property in JsonSerializer.SerializeToElement(next).EnumerateObject())
        {
            if (property.Name != nameof(AppSettings.UseFloatingWindow))
                Assert.Equal(before.GetProperty(property.Name).GetRawText(), property.Value.GetRawText());
        }
        var directory = Path.Combine(AppContext.BaseDirectory, $"tray-mode-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "settings.json");
        try
        {
            var store = new SettingsStore(path);
            Assert.True(store.Save(next));
            var restored = store.Load();
            Assert.Equal(floating, restored.UseFloatingWindow);
            Assert.Equal(next.FloatingWindowWidth, restored.FloatingWindowWidth);
            Assert.Equal(next.LyricsLayoutScalePercent, restored.LyricsLayoutScalePercent);
        }
        finally { File.Delete(path); Directory.Delete(directory); }
    }

    [Fact]
    public void TrayDisplayModeRetainsFloatingWhenEmbeddingIsUnavailableAndNormalizesOversizedLayouts()
    {
        var settings = new AppSettings { UseFloatingWindow = true, WindowWidth = 2000, LyricsLayoutScalePercent = 500 };
        var rejected = App.CreateDisplayModeSettings(settings, false, new TaskbarEmbeddingConstraints(0, 0), out var error);
        Assert.True(rejected.UseFloatingWindow);
        Assert.NotEmpty(error);
        var constraints = new TaskbarEmbeddingConstraints(1920, 48);
        var normalized = App.CreateDisplayModeSettings(settings, false, constraints, out var message);
        Assert.False(normalized.UseFloatingWindow);
        Assert.NotEmpty(message);
        Assert.True(TaskbarEmbeddingLayoutPolicy.CanFit(normalized, constraints));
        Assert.Equal(2000, settings.WindowWidth);
        Assert.True(settings.UseFloatingWindow);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TraySpectrumHighlightsFollowThePopupCorners(bool light)
    {
        RunSta(() =>
        {
            NativeWindowTheme.SetMode(light ? ToolWindowTheme.Light : ToolWindowTheme.Dark);
            var selectedModes = new List<SpectrumDisplayMode>();
            var menu = CreateModeMenu(false, _ => { }, setSpectrumMode: selectedModes.Add);
            try
            {
                var popup = Assert.IsType<Popup>(menu.FindName("SpectrumModePopup"));
                var surface = Assert.IsType<Border>(popup.Child);
                surface.Measure(new System.Windows.Size(surface.Width, double.PositiveInfinity));
                surface.Arrange(new Rect(surface.DesiredSize));
                surface.UpdateLayout();
                var rows = Assert.IsType<Grid>(surface.Child).Children.OfType<Button>().ToArray();
                Assert.Equal(4, rows.Length);
                var radius = surface.CornerRadius.TopLeft;
                CornerRadius[] expectedCorners = [new(radius, radius, 0, 0), new(0), new(0), new(0, 0, radius, radius)];
                for (var i = 0; i < rows.Length; i++)
                {
                    var row = rows[i];
                    var hover = Assert.IsType<Border>(row.Template.FindName("HoverOverlay", row));
                    var pressed = Assert.IsType<Border>(row.Template.FindName("PressedOverlay", row));
                    Assert.Equal(expectedCorners[i], hover.CornerRadius);
                    Assert.Equal(expectedCorners[i], pressed.CornerRadius);
                    row.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    if (i == 0) hover.Opacity = 1;
                    if (i == rows.Length - 1) pressed.Opacity = 1;
                }

                Assert.Equal(
                    [SpectrumDisplayMode.Disabled, SpectrumDisplayMode.PureMusicOnly, SpectrumDisplayMode.PureMusicOrNoLyrics, SpectrumDisplayMode.Always],
                    selectedModes);

                if (Environment.GetEnvironmentVariable("TASKBARLYRICS_TRAY_PREVIEW") is { Length: > 0 } previewDirectory)
                {
                    Directory.CreateDirectory(previewDirectory);
                    var bitmap = new RenderTargetBitmap((int)surface.ActualWidth, (int)surface.ActualHeight, 96, 96, WpfMedia.PixelFormats.Pbgra32);
                    bitmap.Render(surface);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = File.Create(Path.Combine(previewDirectory, $"tray-spectrum-{(light ? "light" : "dark")}.png"));
                    encoder.Save(stream);
                }
            }
            finally { menu.Close(); NativeWindowTheme.SetMode(ToolWindowTheme.System); }
        });
    }

    private static TrayMenuWindow CreateModeMenu(bool floating, Action<bool> setMode, TrayToggleState toggles = default,
        Action? toggleControlPanel = null, Action? openLyricMatching = null, string modeHotkey = "",
        Action? openSettings = null, Action<SpectrumDisplayMode>? setSpectrumMode = null) => new(
            () => { }, "Alt+Shift+D", () => { }, "Alt+Shift+T", () => { }, "Alt+Shift+S",
            () =>
            {
                toggles = toggles with { ControlPanel = !toggles.ControlPanel };
                toggleControlPanel?.Invoke();
            },
            () => toggles, setSpectrumMode ?? (_ => { }), () => SpectrumDisplayMode.Disabled,
            openLyricMatching ?? (() => { }), openSettings ?? (() => { }), () => { },
            value => { floating = value; setMode(value); }, () => floating, modeHotkey);
}
