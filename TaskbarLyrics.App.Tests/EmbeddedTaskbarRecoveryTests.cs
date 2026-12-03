using System.Reflection;
using System.Windows.Interop;
using TaskbarLyrics.Core.Services;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed partial class FloatingPanelInputTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SwitchingPresentedFloatingLyricsToEmbeddedRetiresTheNativeWindow(bool useMirror)
    {
        RunSta(() =>
        {
            using var composition = new AppCompositionRoot();
            using var offsets = new TrackLyricOffsetStore();
            var display = new DisplayMonitor("offscreen-test", "Offscreen", false,
                new NativeRect(-30000, -30000, -29000, -29000), new NativeRect(-30000, -30000, -29000, -29048), 1);
            var window = useMirror
                ? (System.Windows.Window)new LyricsMirrorWindow(display, (_, _, _, _, _, _) => { }, composition)
                : new MainWindow(offsets, composition, () => { }, () => { });
            var requests = 0;
            var floating = new AppSettings { UseFloatingWindow = true };
            var embedded = floating.Clone();
            embedded.UseFloatingWindow = false;
            EventHandler replaced = (_, _) =>
            {
                Assert.False(window.IsVisible);
                requests++;
            };
            try
            {
                if (window is MainWindow main)
                {
                    main.SetDisplayMonitor(display);
                    main.RecreateWindowRequested += replaced;
                    main.ApplySettings(floating);
                }
                else
                {
                    var mirror = (LyricsMirrorWindow)window;
                    mirror.RecreateWindowRequested += replaced;
                    mirror.ApplySettings(floating);
                }
                window.Show();
                window.UpdateLayout();
                var hwnd = new WindowInteropHelper(window).EnsureHandle();
                var oldParent = GetAncestor(hwnd, 1);
                Assert.True(window.IsLoaded);

                for (var i = 0; i < 2; i++)
                {
                    if (window is MainWindow primary) primary.ApplySettings(embedded);
                    else ((LyricsMirrorWindow)window).ApplySettings(embedded);
                }

                Assert.Equal(1, requests);
                Assert.Equal(oldParent, GetAncestor(hwnd, 1));
            }
            finally
            {
                if (window is MainWindow main) main.CloseFromHost();
                else window.Close();
            }
        });
    }

    [Fact]
    public void LostNativeAttachmentRequestsOneRecreationAndNeverReattachesTheOldWindow()
    {
        RunSta(() =>
        {
            using var composition = new AppCompositionRoot();
            using var offsets = new TrackLyricOffsetStore();
            var window = new MainWindow(offsets, composition, () => { }, () => { });
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var anchor = (EmbeddedTaskbarAnchor)typeof(MainWindow).GetField("_embeddedTaskbarAnchor", flags)!.GetValue(window)!;
            var hwnd = new WindowInteropHelper(window).EnsureHandle();
            // A valid old parent that is no longer the actual parent models Windows
            // moving/unparenting the child during display reconfiguration.
            using var oldParent = new HwndSource(new HwndSourceParameters("Old display taskbar")
            {
                WindowStyle = unchecked((int)0x80000000),
                Width = 0,
                Height = 0
            });
            typeof(EmbeddedTaskbarAnchor).GetField("_windowHandle", flags)!.SetValue(anchor, hwnd);
            typeof(EmbeddedTaskbarAnchor).GetField("_parentHandle", flags)!.SetValue(anchor, oldParent.Handle);
            typeof(EmbeddedTaskbarAnchor).GetField("_taskbarHandle", flags)!.SetValue(anchor, oldParent.Handle);
            typeof(EmbeddedTaskbarAnchor).GetField("_attachedDisplayTarget", flags)!.SetValue(anchor, EmbeddedTaskbarDisplayTarget.Create(null));
            var requests = 0;
            window.RecreateWindowRequested += (_, _) => requests++;
            try
            {
                var refresh = typeof(EmbeddedTaskbarAnchor).GetMethod("RefreshAvailableSpace", flags)!.CreateDelegate<Action>(anchor);
                refresh();
                refresh();
                typeof(MainWindow).GetMethod("AnchorToTaskbar", flags)!.Invoke(window, null);
                Assert.Equal(1, requests);
                Assert.False(anchor.IsAttached);
                Assert.NotEqual(oldParent.Handle, GetAncestor(hwnd, 1)); // GA_PARENT
            }
            finally { window.CloseFromHost(); }
        });
    }
}
