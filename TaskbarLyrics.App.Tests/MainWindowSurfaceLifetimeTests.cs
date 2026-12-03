using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TaskbarLyrics.Core.Services;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed partial class FloatingPanelInputTests
{
    [Fact]
    public void ClosingMainWindowDetachesTheNativeSurfaceAndRejectsLateLoadedEvents()
    {
        RunSta(() =>
        {
            using var composition = new AppCompositionRoot();
            using var offsets = new TrackLyricOffsetStore();
            var window = new MainWindow(offsets, composition, () => { }, () => { });
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var host = Assert.IsType<Grid>(window.FindName("LyricsSurfaceHost"));
            Assert.IsType<NativeLyricsSurface>(Assert.Single(host.Children.Cast<UIElement>()));
            var onLoaded = typeof(MainWindow).GetMethod("OnLoaded", flags)!.CreateDelegate<RoutedEventHandler>(window);
            var timer = Assert.IsType<DispatcherTimer>(typeof(MainWindow).GetField("_timer", flags)!.GetValue(window));

            window.CloseFromHost();
            window.Dispose();
            onLoaded(window, new RoutedEventArgs());

            Assert.False(timer.IsEnabled);
            Assert.Empty(host.Children);
        });
    }
}
