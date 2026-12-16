using System.Drawing;
using System.Windows;
using System.Windows.Interop;
using TaskbarLyrics.App;
using Xunit;

namespace TaskbarLyrics.App.Tests;

[Collection("FloatingPanelInput")]
public sealed class NativeTrayAndDisplayTests
{
    [Fact]
    public void EnumeratesMonitorsWithPrimaryFirstAndPositiveGeometry()
    {
        var displays = DisplayMonitorService.GetDisplays();

        Assert.NotEmpty(displays);
        Assert.True(displays[0].IsPrimary);
        foreach (var display in displays)
        {
            Assert.False(string.IsNullOrWhiteSpace(display.Id));
            Assert.False(string.IsNullOrWhiteSpace(display.Name));
            Assert.True(display.Width > 0);
            Assert.True(display.Height > 0);
            Assert.True(display.WorkAreaWidth > 0);
            Assert.True(display.WorkAreaHeight > 0);
            Assert.True(display.PixelsPerDip > 0);
        }
    }

    [Fact]
    public void NativeTrayIconDispatchesDoubleClickRightClickAndBalloonClickSafely()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var icon = (Icon)SystemIcons.Application.Clone();
                using var tray = new NativeTrayIcon(icon, "TaskbarLyrics Test");
                var doubleClicks = 0;
                var rightClicks = 0;
                var balloonClicks = 0;
                tray.DoubleClicked += () => doubleClicks++;
                tray.RightClicked += _ => rightClicks++;
                tray.BalloonTipClicked += () => balloonClicks++;

                tray.HandleMessageForTest(NativeTrayIcon.TrayCallbackMessage, (IntPtr)0x0203); // WM_LBUTTONDBLCLK
                tray.HandleMessageForTest(NativeTrayIcon.TrayCallbackMessage, (IntPtr)0x0205); // WM_RBUTTONUP
                tray.HandleMessageForTest(NativeTrayIcon.TrayCallbackMessage, (IntPtr)0x0405); // NIN_BALLOONUSERCLICK

                Assert.Equal(1, doubleClicks);
                Assert.Equal(1, rightClicks);
                Assert.Equal(1, balloonClicks);

                tray.Dispose();
                tray.HandleMessageForTest(NativeTrayIcon.TrayCallbackMessage, (IntPtr)0x0203);
                Assert.Equal(1, doubleClicks);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(failure);
    }

    [Theory]
    [InlineData(0, 0, 1920, 1080, 0, 0, 1920, 1032, 0, 0, 1920, 1032)]
    [InlineData(0, 0, 1920, 1080, 0, 48, 1920, 1080, 0, 48, 1920, 1032)]
    [InlineData(-1920, 0, 0, 1080, -1860, 0, 0, 1080, 60, 0, 1860, 1080)]
    public void ComputesMaximizedBoundsRelativeToMonitorWorkArea(
        int monL, int monT, int monR, int monB,
        int workL, int workT, int workR, int workB,
        int expectedX, int expectedY, int expectedW, int expectedH)
    {
        var (maxPos, maxSize) = NativeWindowTheme.ComputeMaximizedBounds(
            new NativeRect(monL, monT, monR, monB),
            new NativeRect(workL, workT, workR, workB));

        Assert.Equal((expectedX, expectedY), maxPos);
        Assert.Equal((expectedW, expectedH), maxSize);
    }

    [Fact]
    public async Task WaitForWindowDismissalStopsOnceHiddenAndRespectsTimeout()
    {
        var polls = 0;
        await TrayMenuWindow.WaitForWindowDismissalAsync(
            () => ++polls < 3,
            TimeSpan.FromMilliseconds(200),
            TimeSpan.FromMilliseconds(5));
        Assert.Equal(3, polls);

        var timedOutPolls = 0;
        await TrayMenuWindow.WaitForWindowDismissalAsync(
            () => { timedOutPolls++; return true; },
            TimeSpan.FromMilliseconds(35),
            TimeSpan.FromMilliseconds(10));
        Assert.InRange(timedOutPolls, 1, 10);
    }

    [Fact]
    public void BringToFrontShowsRestoresAndPreservesTopmostState()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Window? normalWindow = null;
            Window? pinnedWindow = null;
            try
            {
                normalWindow = new Window
                {
                    Width = 80,
                    Height = 40,
                    Left = -32000,
                    Top = -32000,
                    WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false
                };

                NativeWindowTheme.BringToFront(normalWindow);
                Assert.True(normalWindow.IsVisible);
                Assert.False(normalWindow.Topmost);
                Assert.NotEqual(IntPtr.Zero, new WindowInteropHelper(normalWindow).Handle);

                normalWindow.WindowState = WindowState.Minimized;
                NativeWindowTheme.BringToFront(normalWindow);
                Assert.Equal(WindowState.Normal, normalWindow.WindowState);
                Assert.False(normalWindow.Topmost);

                pinnedWindow = new Window
                {
                    Width = 80,
                    Height = 40,
                    Left = -32000,
                    Top = -32000,
                    WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false,
                    Topmost = true
                };

                NativeWindowTheme.BringToFront(pinnedWindow);
                Assert.True(pinnedWindow.IsVisible);
                Assert.True(pinnedWindow.Topmost);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                pinnedWindow?.Close();
                normalWindow?.Close();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(failure);
    }
}
