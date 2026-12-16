using System.Drawing;
using TaskbarLyrics.App;
using Xunit;

namespace TaskbarLyrics.App.Tests;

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
}
