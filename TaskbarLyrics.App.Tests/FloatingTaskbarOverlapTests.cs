using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed partial class FloatingPanelInputTests
{
    [Fact]
    public void RememberedTaskbarOverlapSurvivesReloadingAndRestoringTheNativeWindow()
    {
        RunSta(() =>
        {
            var path = System.IO.Path.Combine(AppContext.BaseDirectory, $"floating-overlap-{Guid.NewGuid():N}.json");
            var owner = CreateOwner(layered: true);
            try
            {
                var display = DisplayMonitorService.GetDisplays().First(item => item.IsPrimary);
                var store = new FloatingWindowPositionStore(path);
                var placement = new FloatingWindowPlacement(owner, store);
                placement.Configure(new AppSettings { UseFloatingWindow = true });
                placement.Refresh(display);
                var handle = new WindowInteropHelper(owner).Handle;
                var bounds = FloatingLyricsPanelController.GetBounds(owner);
                Assert.True(TaskbarNativeMethods.SetWindowPos(handle, IntPtr.Zero, display.Bounds.Left + 100,
                    display.Bounds.Bottom - (int)bounds.Height, 0, 0,
                    TaskbarNativeMethods.SWP_NOSIZE | TaskbarNativeMethods.SWP_NOZORDER | TaskbarNativeMethods.SWP_NOACTIVATE));
                var expected = FloatingLyricsPanelController.GetBounds(owner);
                placement.RememberCurrentPosition();
                Assert.Equal(expected, FloatingLyricsPanelController.GetBounds(owner));
                var loaded = new FloatingWindowPositionStore(path);
                Assert.True(loaded.Get(display.Id)!.UseScreenBounds);
                Assert.True(TaskbarNativeMethods.SetWindowPos(handle, IntPtr.Zero, (int)expected.Left, (int)expected.Top - 200, 0, 0,
                    TaskbarNativeMethods.SWP_NOSIZE | TaskbarNativeMethods.SWP_NOZORDER | TaskbarNativeMethods.SWP_NOACTIVATE));
                var restored = new FloatingWindowPlacement(owner, loaded);
                restored.Configure(new AppSettings { UseFloatingWindow = true });
                restored.Refresh(display);
                Assert.True(restored.TryRestore());
                Assert.Equal(expected, FloatingLyricsPanelController.GetBounds(owner));
            }
            finally { owner.Close(); System.IO.File.Delete(path); }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ControlsAboveLyricsKeepFollowingThePointerWhenLyricsLeaveTheScreen(bool canceled)
    {
        RunSta(() =>
        {
            var owner = CreateOwner(layered: true);
            using var files = new TestDirectory();
            var store = new FloatingWindowPositionStore(System.IO.Path.Combine(files.Path, "positions.json"));
            using var extensions = new PlayerExtensionController(PlayerExtensionRegistry.Empty);
            FloatingPlayerExtensionsWindow? rail = null;
            using var controller = new FloatingLyricsPanelController(owner.Dispatcher,
                () => new FloatingLyricsControlWindow(_ => { }, _ => { }), () => null,
                hasPlayerExtensions: () => true, createExtensions: () => rail = new FloatingPlayerExtensionsWindow(extensions));
            try
            {
                var handle = new WindowInteropHelper(owner).Handle;
                var scale = TaskbarNativeMethods.GetDpiForWindow(handle) / 96.0;
                var display = new DisplayMonitor("overlap", "overlap", false,
                    new NativeRect(-32000, -32000, -28000, -28000), new NativeRect(-32000, -32000, -28000, -28096), scale);
                var lyricsHeight = (int)Math.Round(64 * scale);
                var lyricsWidth = (int)Math.Round(420 * scale);
                var startX = display.Bounds.Right - lyricsWidth - (int)Math.Round(100 * scale);
                var startY = display.Bounds.Bottom - lyricsHeight;
                Assert.True(TaskbarNativeMethods.SetWindowPos(handle, IntPtr.Zero, startX, startY, lyricsWidth, lyricsHeight,
                    TaskbarNativeMethods.SWP_NOZORDER | TaskbarNativeMethods.SWP_NOACTIVATE));
                PumpMessages();
                var placement = CreateDragPlacement(owner, display, store);
                controller.Register(owner, () => placement.Display, () => true, (_, _) => { }, placement);
                controller.Enabled = true;
                controller.Open(display.Id, owner);

                var panel = Assert.IsType<FloatingLyricsControlWindow>(controller.Panel);
                var extensionWindow = Assert.IsType<FloatingPlayerExtensionsWindow>(rail);
                Assert.True(extensionWindow.IsPanelVisible);
                var lyrics = FloatingLyricsPanelController.GetBounds(owner);
                var controls = FloatingLyricsPanelController.GetBounds(panel);
                Assert.Equal(lyrics.Top, controls.Bottom);
                var card = Rect.Union(lyrics, controls);
                var railBounds = FloatingLyricsPanelController.GetBounds(extensionWindow);
                Assert.True(card.Bottom > display.WorkArea.Bottom);
                Assert.Equal(card.Top, railBounds.Top);
                Assert.Equal(card.Bottom, railBounds.Bottom);

                var pointer = controls.TopLeft + new Vector(12, 20);
                panel.BeginDrag(pointer);
                foreach (var offset in new[] { new Vector(0, lyricsHeight), new Vector(Math.Round(80 * scale), lyricsHeight + 8) })
                {
                    Assert.True((pointer + offset).Y < display.Bounds.Bottom);
                    panel.MoveDrag(pointer + offset);
                    Assert.Equal(Rect.Offset(lyrics, offset), FloatingLyricsPanelController.GetBounds(owner));
                    Assert.Equal(Rect.Offset(controls, offset), FloatingLyricsPanelController.GetBounds(panel));
                    Assert.Equal(Rect.Offset(railBounds, offset), FloatingLyricsPanelController.GetBounds(extensionWindow));
                }
                Assert.True(FloatingLyricsPanelController.GetBounds(owner).Top > display.Bounds.Bottom);
                var railDuringDrag = FloatingLyricsPanelController.GetBounds(extensionWindow);
                Assert.True(railDuringDrag.Bottom > display.Bounds.Bottom);
                Assert.True(railDuringDrag.Right > display.Bounds.Right);
                panel.CompleteDrag(canceled);

                var settledLyrics = FloatingLyricsPanelController.GetBounds(owner);
                var settledRail = FloatingLyricsPanelController.GetBounds(extensionWindow);
                Assert.Equal(display.Bounds.Bottom, settledLyrics.Bottom);
                Assert.Equal(card.Top, settledRail.Top);
                Assert.Equal(card.Bottom, settledRail.Bottom);
                if (canceled)
                {
                    Assert.Equal(lyrics, settledLyrics);
                    Assert.Equal(railBounds, settledRail);
                    Assert.Null(store.Get(display.Id));
                }
                else
                {
                    Assert.True(settledRail.Right < settledLyrics.Left);
                    Assert.Equal(FloatingWindowPlacement.Capture(settledLyrics, display), store.Get(display.Id));
                }
            }
            finally { owner.Close(); }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResizePreviewAtTheScreenBottomKeepsControlsAboveAndSupportsCancelOrCommit(bool canceled)
    {
        RunSta(() =>
        {
            var owner = CreateOwner(layered: true);
            using var controller = new FloatingLyricsPanelController(owner.Dispatcher,
                () => new FloatingLyricsControlWindow(_ => { }, _ => { }), () => null);
            try
            {
                var handle = new WindowInteropHelper(owner).Handle;
                var scale = TaskbarNativeMethods.GetDpiForWindow(handle) / 96.0;
                // Use a virtual off-screen monitor to exercise a taskbar overlap without covering the user's taskbar.
                var display = new DisplayMonitor("overlap", "overlap", false,
                    new NativeRect(-32000, -32000, -28000, -28000), new NativeRect(-32000, -32000, -28000, -28096), scale);
                Assert.True(TaskbarNativeMethods.SetWindowPos(handle, IntPtr.Zero, -31000,
                    display.Bounds.Bottom - (int)Math.Round(44 * scale), (int)Math.Round(420 * scale), (int)Math.Round(44 * scale),
                    TaskbarNativeMethods.SWP_NOZORDER | TaskbarNativeMethods.SWP_NOACTIVATE));
                PumpMessages();
                var original = FloatingLyricsPanelController.GetBounds(owner);
                var committed = false;
                controller.Register(owner, () => display, () => true, (_, _) => { });
                controller.RegisterSizeAdjustment(owner, () => new FloatingWindowSize(420, 100), (size, _) =>
                {
                    owner.Width = size.Width;
                    owner.Height = 44 * size.ScalePercent / 100;
                }, _ => committed = true);
                controller.Enabled = true;
                controller.Open(display.Id, owner);
                var panel = Assert.IsType<FloatingLyricsControlWindow>(controller.Panel);
                Assert.Equal(original.Top, FloatingLyricsPanelController.GetBounds(panel).Bottom);
                const BindingFlags binding = BindingFlags.Instance | BindingFlags.NonPublic;
                var targets = (System.Collections.IEnumerable)typeof(FloatingLyricsPanelController).GetField("_targets", binding)!.GetValue(controller)!;
                var target = Assert.Single(targets.Cast<object>());
                typeof(FloatingLyricsPanelController).GetMethod("BeginSizeAdjustment", binding)!
                    .Invoke(controller, [target, new Point(0, 0)]);
                typeof(FloatingLyricsPanelController).GetMethod("MoveSizeAdjustment", binding)!
                    .Invoke(controller, [target, new Point(50 * scale, -20 * scale)]);
                var preview = FloatingLyricsPanelController.GetBounds(owner);
                Assert.True(preview.Height > original.Height);
                Assert.Equal(original.Bottom, preview.Bottom);
                Assert.True(preview.Bottom > display.WorkArea.Bottom);
                Assert.Equal(preview.Top, FloatingLyricsPanelController.GetBounds(panel).Bottom);
                Assert.True(panel.IsPanelVisible);
                typeof(FloatingLyricsPanelController).GetMethod("FinishSizeAdjustment", binding)!
                    .Invoke(controller, [target, canceled]);
                var final = FloatingLyricsPanelController.GetBounds(owner);
                Assert.Equal(canceled ? original : preview, final);
                Assert.Equal(!canceled, committed);
                Assert.Equal(final.Top, FloatingLyricsPanelController.GetBounds(panel).Bottom);
                Assert.True(panel.IsPanelVisible);
            }
            finally { controller.Enabled = false; owner.Close(); }
        });
    }

    [Fact]
    public void ResizeGripCoalescesBurstDeltasIntoLatestPositionAndFlushesOnCompletion()
    {
        RunSta(() =>
        {
            var owner = CreateOwner(layered: true);
            var pointer = new Point(100, 100);
            var grip = new FloatingResizeGripWindow(owner, () => pointer);
            try
            {
                var started = new List<Point>();
                var moved = new List<Point>();
                var completed = new List<bool>();
                grip.AdjustmentStarted += p => started.Add(p);
                grip.AdjustmentMoved += p => moved.Add(p);
                grip.AdjustmentCompleted += c => completed.Add(c);

                const BindingFlags binding = BindingFlags.Instance | BindingFlags.NonPublic;
                var onStart = typeof(FloatingResizeGripWindow).GetMethod("OnDragStarted", binding)!;
                var onDelta = typeof(FloatingResizeGripWindow).GetMethod("OnDragDelta", binding)!;
                var onRender = typeof(FloatingResizeGripWindow).GetMethod("OnRendering", binding)!;
                var onComplete = typeof(FloatingResizeGripWindow).GetMethod("OnDragCompleted", binding)!;

                onStart.Invoke(grip, [grip, new System.Windows.Controls.Primitives.DragStartedEventArgs(0, 0)]);
                Assert.Single(started, new Point(100, 100));

                // Multiple deltas before the next render frame coalesce into a single latest-position move.
                pointer = new Point(110, 95);
                onDelta.Invoke(grip, [grip, new System.Windows.Controls.Primitives.DragDeltaEventArgs(10, -5)]);
                pointer = new Point(125, 88);
                onDelta.Invoke(grip, [grip, new System.Windows.Controls.Primitives.DragDeltaEventArgs(15, -7)]);
                pointer = new Point(140, 80);
                onDelta.Invoke(grip, [grip, new System.Windows.Controls.Primitives.DragDeltaEventArgs(15, -8)]);
                Assert.Empty(moved);

                onRender.Invoke(grip, [null, EventArgs.Empty]);
                Assert.Single(moved, new Point(140, 80));

                // A pending delta right before release is flushed before completion.
                pointer = new Point(155, 72);
                onDelta.Invoke(grip, [grip, new System.Windows.Controls.Primitives.DragDeltaEventArgs(15, -8)]);
                onComplete.Invoke(grip, [grip, new System.Windows.Controls.Primitives.DragCompletedEventArgs(15, -8, canceled: false)]);
                Assert.Equal([new Point(140, 80), new Point(155, 72)], moved);
                Assert.Single(completed, false);
            }
            finally { grip.Close(); owner.Close(); }
        });
    }

    private static FloatingWindowPlacement CreateDragPlacement(Window owner, DisplayMonitor display, FloatingWindowPositionStore store)
    {
        var placement = new FloatingWindowPlacement(owner, store, () => [display]);
        placement.Configure(new AppSettings { UseFloatingWindow = true });
        placement.Refresh(display);
        return placement;
    }
}
