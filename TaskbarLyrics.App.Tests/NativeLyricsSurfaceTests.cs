using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed partial class FloatingPanelInputTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void NativeLyricsPaintWordScanTranslationAndSpectrum(bool vertical, bool singleLine)
    {
        RunSta(() =>
        {
            using var surface = new NativeLyricsSurface();
            var settings = new AppSettings { ShowCover = false, SingleLineLyrics = singleLine, ShowBackground = false };
            var taskbar = vertical ? new TaskbarBounds(0, 0, 64, 640) : new TaskbarBounds(0, 0, 800, 48);
            var size = vertical ? new Size(46, 240) : new Size(240, 44);
            surface.ApplyStyle(settings, LyricsLayoutMetrics.Create(settings, 1, taskbar));
            var line = new LyricsRenderFrame(new string('漢', 60), "Next", .75, 4, "track", true,
                .75, "Translation", "Next translation", true, false, LyricsPresentationScene.Lyrics);
            surface.Present(line);
            var lyrics = Render(surface, size);
            Assert.Contains(lyrics.Where((_, index) => index % 4 == 3), alpha => alpha > 0);
            surface.Present(line with { Scene = LyricsPresentationScene.Spectrum });
            surface.SetSpectrum([.3f, .62f, .9f, .13f]);
            var spectrum = Render(surface, size);
            Assert.Contains(spectrum.Where((_, index) => index % 4 == 3), alpha => alpha > 0);
            Assert.False(lyrics.SequenceEqual(spectrum));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlaceholderUsesTheToolWindowTheme(bool light)
    {
        RunSta(() =>
        {
            NativeWindowTheme.SetMode(light ? ToolWindowTheme.Light : ToolWindowTheme.Dark);
            try
            {
                using var surface = new NativeLyricsSurface();
                var settings = new AppSettings { ShowCover = true, ShowBackground = false };
                surface.ApplyStyle(settings, LyricsLayoutMetrics.Create(settings));
                var pixels = Render(surface, new Size(200, 40));
                var index = (12 * 200 + 12) * 4;
                var expected = SystemParameters.HighContrast ? SystemColors.WindowColor :
                    light ? Color.FromRgb(243, 244, 246) : Color.FromRgb(32, 33, 36);
                Assert.Equal(new[] { expected.B, expected.G, expected.R, byte.MaxValue }, pixels[index..(index + 4)]);
            }
            finally { NativeWindowTheme.SetMode(ToolWindowTheme.System); }
        });
    }

    [Fact]
    public void NativeLyricsUseTheBundledDefaultFont()
    {
        RunSta(() =>
        {
            using var surface = new NativeLyricsSurface();
            var settings = new AppSettings();
            surface.ApplyStyle(settings, LyricsLayoutMetrics.Create(settings));
            var field = typeof(NativeLyricsSurface).GetField("_typeface", BindingFlags.Instance | BindingFlags.NonPublic);
            var typeface = Assert.IsType<Typeface>(field!.GetValue(surface));
            Assert.True(typeface.TryGetGlyphTypeface(out var glyphTypeface));
            Assert.StartsWith(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts") + Path.DirectorySeparatorChar,
                glyphTypeface.FontUri.LocalPath, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void NativeLyricsKeepsTheLastFrameUntilTheRegionIsPreparedAgain()
    {
        RunSta(() =>
        {
            using var surface = new NativeLyricsSurface();
            var frame = new LyricsRenderFrame("First", "Next", .1, 1, "track", true,
                null, "", "", false, false, LyricsPresentationScene.Lyrics);
            surface.Present(frame);
            surface.SetRegion(1, LyricsRegionVisibilityPhase.Exiting, "bottom");
            surface.Present(frame with { LineIndex = 2, Current = "Ignored" });
            Assert.Contains("Line=1 ", surface.Describe());
            surface.SetRegion(2, LyricsRegionVisibilityPhase.Preparing, "bottom");
            surface.Present(frame with { LineIndex = 3, Current = "Prepared" });
            surface.SetRegion(2, LyricsRegionVisibilityPhase.Entering, "bottom");
            Assert.Contains("Line=3 ", surface.Describe());
        });
    }

    [Fact]
    public void NativeLyricsTextShadowExtendsBeyondTheGlyphs()
    {
        RunSta(() =>
        {
            using var surface = new NativeLyricsSurface();
            var settings = new AppSettings { ShowCover = false, ShowBackground = false, ShowBorder = false, ShowTextShadow = false };
            var size = new Size(240, 44);
            surface.ApplyStyle(settings, LyricsLayoutMetrics.Create(settings));
            surface.Present(new LyricsRenderFrame("TaskbarLyrics", "", .1, 1, "track", true,
                null, "", "", false, false, LyricsPresentationScene.Lyrics));
            var bare = Render(surface, size);
            settings.ShowTextShadow = true;
            surface.ApplyStyle(settings, LyricsLayoutMetrics.Create(settings));
            var shadowed = Render(surface, size);
            var outsideGlyphs = Enumerable.Range(0, bare.Length / 4).Count(i => bare[i * 4 + 3] == 0 && shadowed[i * 4 + 3] > 0);
            if (SystemParameters.HighContrast) Assert.Equal(0, outsideGlyphs);
            else Assert.True(outsideGlyphs > 0);
        });
    }

    [Theory]
    [InlineData(false, false, false, 1)]
    [InlineData(false, true, false, 1)]
    [InlineData(true, false, false, 1)]
    [InlineData(false, false, true, 1)]
    [InlineData(true, false, true, 1)]
    [InlineData(false, false, false, 1.25)]
    [InlineData(false, false, true, 1.5)]
    [InlineData(true, false, true, 2)]
    public void NativeLyricsRollFinishesOnTheSamePixelsAsTheRestingFrame(bool vertical, bool singleLine, bool pair, double dpi)
    {
        RunSta(() =>
        {
            using var surface = new NativeLyricsSurface();
            VisualTreeHelper.SetRootDpi(surface, new DpiScale(dpi, dpi));
            var settings = new AppSettings { ShowCover = false, ShowBackground = false, SingleLineLyrics = singleLine };
            var taskbar = vertical ? new TaskbarBounds(0, 0, 64, 640) : new TaskbarBounds(0, 0, 800, 48);
            var size = vertical ? new Size(64, 240) : new Size(240, 56);
            var metrics = LyricsLayoutMetrics.Create(settings, dpi, taskbar) with { LyricsPaneHeight = 33 };
            surface.ApplyStyle(settings, metrics);
            var old = new LyricsRenderFrame("First", "Second", .99, 1, "track", true,
                null, pair ? "First translation" : "", "", pair, false, LyricsPresentationScene.Lyrics);
            var next = old with { Current = "Second", Next = "Third", LineIndex = 2, Translation = pair ? "Second translation" : "" };
            surface.Present(next);
            var resting = Render(surface, size, dpi);

            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var plan = LyricsTransition.Plan(old, next with { Animate = true }, reduceMotion: false);
            typeof(NativeLyricsSurface).GetField("_transition", flags)!.SetValue(surface, plan);
            typeof(NativeLyricsSurface).GetField("_transitionStart", flags)!.SetValue(surface, 1000d);

            // Compare whole frames at the end of a 60 Hz refresh sequence, where the snap was visible.
            for (var framesBeforeEnd = 2; framesBeforeEnd >= 0; framesBeforeEnd--)
                Assert.Equal(resting, DrawRoll(plan.Duration - framesBeforeEnd * 1000d / 60));

            byte[] DrawRoll(double elapsed)
            {
                var visual = new DrawingVisual();
                VisualTreeHelper.SetRootDpi(visual, new DpiScale(dpi, dpi));
                using (var context = visual.RenderOpen())
                {
                    typeof(NativeLyricsSurface).GetMethod("DrawTransition", flags)!
                        .Invoke(surface, [context, old, next, 1000d + elapsed]);
                }
                return RenderPixels(visual, size, dpi);
            }
        });
    }

    [Fact]
    public void NativeLyricsAppliesSameLineProgressDuringTheRollWithoutReplayingItAtRest()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        RunSta(() =>
        {
            using var surface = new NativeLyricsSurface();
            var old = new LyricsRenderFrame("First", "Second", .99, 1, "track", true,
                .99, "", "", false, false, LyricsPresentationScene.Lyrics);
            var promoted = old with
            {
                Current = "Second",
                Next = "Third",
                LineIndex = 2,
                Progress = .05,
                WordProgress = .05,
                Animate = true
            };
            var progress = promoted with { Progress = .35, WordProgress = .20 };
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(NativeLyricsSurface);
            surface.Present(old);
            surface.Present(promoted);
            Assert.Same(old, type.GetField("_outgoing", flags)!.GetValue(surface));
            surface.Present(progress);

            Assert.Same(progress, type.GetField("_frame", flags)!.GetValue(surface));
            Assert.Null(type.GetField("_queued", flags)!.GetValue(surface));
            type.GetField("_transitionStart", flags)!.SetValue(surface, -1000d);
            type.GetMethod("OnRendering", flags)!.Invoke(surface, [null, EventArgs.Empty]);
            Assert.Null(type.GetField("_outgoing", flags)!.GetValue(surface));
            Assert.Same(progress, type.GetField("_frame", flags)!.GetValue(surface));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeLyricsHighlightedGlyphsDoNotThickenDuringTheRoll(bool vertical)
    {
        RunSta(() =>
        {
            using var surface = new NativeLyricsSurface();
            var settings = new AppSettings
            {
                ShowCover = false,
                ShowBackground = false,
                ShowTextShadow = false,
                ForegroundColorMode = ForegroundColorMode.Custom,
                ForegroundColor = "#FFFFFFFF"
            };
            var taskbar = vertical ? new TaskbarBounds(0, 0, 64, 640) : new TaskbarBounds(0, 0, 800, 48);
            var size = vertical ? new Size(64, 240) : new Size(240, 48);
            surface.ApplyStyle(settings, LyricsLayoutMetrics.Create(settings, 1, taskbar));
            Render(surface, size);
            var plain = DrawLine(null);
            var scanned = DrawLine(.8);
            var width = (int)size.Width;
            var pixelsBeforeScanHead = Enumerable.Range(0, plain.Length / 4)
                .Where(i => (vertical ? i / width : i % width) < 30)
                .Select(i => i * 4 + 3).ToArray();
            Assert.Contains(pixelsBeforeScanHead, i => plain[i] is > 0 and < 220);
            Assert.InRange(pixelsBeforeScanHead.Max(i => Math.Abs(plain[i] - scanned[i])), 0, 2);

            byte[] DrawLine(double? word)
            {
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    typeof(NativeLyricsSurface).GetMethod("DrawLine", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(surface, [context, "WAVES WAVES", false, false, 2.25d, .98d, word, .95d, 1d]);
                }
                return RenderPixels(visual, size, 1);
            }
        });
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData(.4, 1)]
    [InlineData(null, 1.25)]
    [InlineData(.4, 1.5)]
    [InlineData(null, 2)]
    public void NativeLyricsPromotionRasterizesGlyphsAtTheMovingFontSize(double? word, double dpi)
    {
        RunSta(() =>
        {
            using var surface = new NativeLyricsSurface();
            VisualTreeHelper.SetRootDpi(surface, new DpiScale(dpi, dpi));
            var settings = new AppSettings
            {
                ShowCover = false,
                ShowBackground = false,
                ShowTextShadow = false,
                ForegroundColorMode = ForegroundColorMode.Custom,
                ForegroundColor = "#FFFFFFFF",
                FontFamily = "Microsoft YaHei UI",
                FontWeight = "SemiBold",
                LyricsLayoutScalePercent = 110
            };
            var size = new Size(360, 44);
            surface.ApplyStyle(settings, LyricsLayoutMetrics.Create(settings, dpi, new TaskbarBounds(0, 0, 800, 44)));
            var old = new LyricsRenderFrame("", "白云青山 WAVES", .99, 1, "track", true,
                null, "", "", false, false, LyricsPresentationScene.Lyrics);
            var promoted = old with { Current = old.Next, Next = "", LineIndex = 2, WordProgress = word };
            surface.Present(old);
            Render(surface, size, dpi);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(NativeLyricsSurface);
            type.GetField("_outgoingSecondaryOpacity", flags)!.SetValue(surface, type.GetField("_secondaryOpacity", flags)!.GetValue(surface));
            type.GetField("_transition", flags)!.SetValue(surface, new LyricsTransition(LyricsTransitionKind.SingleRoll, 560));
            surface.Present(promoted);
            // Present without animation sets up the scan state before the deterministic roll samples.
            type.GetField("_transitionStart", flags)!.SetValue(surface, 1000d);
            var moving = FrameAt(95);
            var resting = FrameAt(560);
            Assert.True(FontSizeIn(FrameAt(0)) < FontSizeIn(moving));
            Assert.True(FontSizeIn(moving) < FontSizeIn(resting));
            Assert.DoesNotContain(Groups(moving), group => group.Transform is ScaleTransform scale && !scale.Value.IsIdentity);

            DrawingGroup FrameAt(double elapsed)
            {
                var frame = new DrawingGroup();
                using (var context = frame.Open())
                    type.GetMethod("DrawTransition", flags)!.Invoke(surface, [context, old, promoted, 1000d + elapsed]);
                return frame;
            }
        });

        static double FontSizeIn(DrawingGroup root) => Groups(root).SelectMany(group => group.Children.OfType<GlyphRunDrawing>())
            .Max(glyphs => glyphs.GlyphRun.FontRenderingEmSize);

        static IEnumerable<DrawingGroup> Groups(DrawingGroup root)
        {
            yield return root;
            if (root.OpacityMask is DrawingBrush { Drawing: DrawingGroup coverage })
                foreach (var group in Groups(coverage)) yield return group;
            foreach (var child in root.Children.OfType<DrawingGroup>())
                foreach (var group in Groups(child)) yield return group;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeLyricsMovesTheLineWithoutMovingItsGlyphOrigins(bool vertical)
    {
        RunSta(() =>
        {
            using var surface = new NativeLyricsSurface();
            var settings = new AppSettings { ShowCover = false, ShowBackground = false };
            var taskbar = vertical ? new TaskbarBounds(0, 0, 64, 640) : new TaskbarBounds(0, 0, 800, 48);
            surface.ApplyStyle(settings, LyricsLayoutMetrics.Create(settings, 1, taskbar));
            Render(surface, vertical ? new Size(64, 240) : new Size(240, 48));
            var resting = DrawLine(0, .11);
            var moving = DrawLine(7.25, .613);

            Assert.Same(Coverage(resting), Coverage(moving));
            Assert.Contains(Children(moving), drawing => drawing.Transform is TranslateTransform { X: < 0 } offset && offset.X != Math.Round(offset.X));

            DrawingGroup DrawLine(double shift, double scan)
            {
                var drawing = new DrawingGroup();
                using (var context = drawing.Open())
                {
                    typeof(NativeLyricsSurface).GetMethod("DrawLine", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(surface, [context, new string('漢', 40), false, false, shift, .98d, scan, 1d, 1d]);
                }
                return drawing;
            }
        });

        static DrawingBrush Coverage(DrawingGroup group) => Assert.Single(Children(group)
            .Select(child => child.OpacityMask).OfType<DrawingBrush>());

        static IEnumerable<DrawingGroup> Children(DrawingGroup group) =>
            new[] { group }.Concat(group.Children.OfType<DrawingGroup>().SelectMany(Children));
    }

    [Theory]
    [InlineData(19, 3, 3)]
    [InlineData(2.1, 3, 1)]
    [InlineData(180, 3, 30)]
    [InlineData(8, 0, 2)]
    public void NativeLyricsFitsSpectrumToTheAvailableWidth(double width, double barWidth, int expected)
    {
        const double dpi = 1.25;
        var fitted = NativeLyricsSurface.FitSpectrum(width, barWidth, 3, dpi, 30);
        Assert.Equal(expected, fitted.Count);
        Assert.InRange(fitted.BarWidth * fitted.Count + fitted.Gap * (fitted.Count - 1), 1 / dpi, width);
        if (fitted.BarWidth < barWidth) Assert.Equal(Math.Round(fitted.BarWidth * dpi), fitted.BarWidth * dpi, 8);
    }

    [Fact]
    public void NativeLyricsExposesSelectedTriggersAsSeparateAccessibleButtons()
    {
        RunSta(() =>
        {
            using var surface = new NativeLyricsSurface();
            var settings = new AppSettings
            {
                ShowCover = true,
                EnableControlPanel = true,
                ControlPanelTriggerCover = true,
                ControlPanelTriggerLyrics = true
            };
            surface.ApplyStyle(settings, LyricsLayoutMetrics.Create(settings));
            var peer = UIElementAutomationPeer.CreatePeerForElement(surface)!;
            var children = peer.GetChildren();
            Assert.Equal(2, children.Count);
            surface.SetPanelOpen(true);
            Assert.All(children, trigger =>
            {
                Assert.Equal(AutomationControlType.Button, trigger.GetAutomationControlType());
                Assert.IsAssignableFrom<IInvokeProvider>(trigger.GetPattern(PatternInterface.Invoke));
                var expand = Assert.IsAssignableFrom<IExpandCollapseProvider>(trigger.GetPattern(PatternInterface.ExpandCollapse));
                Assert.Equal(ExpandCollapseState.Expanded, expand.ExpandCollapseState);
            });
            settings.UseFloatingWindow = true;
            settings.EnableFloatingControlPanel = true;
            surface.ApplyStyle(settings, LyricsLayoutMetrics.Create(settings));
            surface.SetFloatingLockState(true, hovered: false);
            var cover = Assert.Single(peer.GetChildren());
            var toggle = Assert.IsAssignableFrom<IToggleProvider>(cover.GetPattern(PatternInterface.Toggle));
            Assert.Equal(ToggleState.On, toggle.ToggleState);
            settings.EnableFloatingControlPanel = false;
            surface.ApplyStyle(settings, LyricsLayoutMetrics.Create(settings));
            Assert.Empty(peer.GetChildren());
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CoverActionUsesTheOriginalPanelAndLockOutlines(bool floating, bool active)
    {
        RunSta(() =>
        {
            using var surface = new NativeLyricsSurface();
            var settings = new AppSettings { ShowCover = true, UseFloatingWindow = floating, EnableFloatingControlPanel = true };
            surface.ApplyStyle(settings, LyricsLayoutMetrics.Create(settings));
            if (floating) surface.SetFloatingLockState(active, hovered: true);
            else surface.SetPanelOpen(active);
            Render(surface, new Size(240, 44));

            var result = new DrawingGroup();
            using (var context = result.Open())
            {
                typeof(NativeLyricsSurface).GetMethod("DrawCoverAction", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(surface, [context, 1d]);
            }

            var stroke = Assert.Single(FindStrokes(result));
            var outline = Assert.IsType<GeometryGroup>(stroke.Geometry);
            var border = Assert.IsType<RectangleGeometry>(outline.Children[0]);
            var detail = outline.Children[1];
            var mark = Assert.IsType<EllipseGeometry>(outline.Children[2]);
            Assert.Equal(floating ? new Rect(3, 10, 18, 12) : new Rect(3, 4, 18, 16), border.Rect);
            Assert.Equal(floating ? new Point(12, 16) : new Point(16, 15), mark.Center);
            Assert.Equal(PenLineCap.Round, stroke.Pen.StartLineCap);
            if (floating && active) Assert.True(detail.Bounds.Right < 17);
            else Assert.Equal(17, detail.Bounds.Right, 3);
        });

        static IEnumerable<GeometryDrawing> FindStrokes(Drawing drawing) => drawing switch
        {
            DrawingGroup group => group.Children.SelectMany(FindStrokes),
            GeometryDrawing stroke => [stroke],
            _ => []
        };
    }

    private static byte[] Render(NativeLyricsSurface surface, Size size, double dpi = 1)
    {
        surface.InvalidateVisual();
        surface.Measure(size);
        surface.Arrange(new Rect(size));
        surface.UpdateLayout();
        return RenderPixels(surface, size, dpi);
    }

    private static byte[] RenderPixels(Visual visual, Size size, double dpi)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * dpi), (int)Math.Ceiling(size.Height * dpi),
            96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }
}

public sealed class LyricsWordScanTests
{
    [Fact]
    public void PauseFreezesTheVisibleScanAndResumeCatchesUpFromIt()
    {
        var scan = new LyricsWordScan();
        scan.Update(.2, false, true, true, 0);
        scan.Update(.4, true, true, true, 50);
        scan.Update(.4, true, false, true, 95);
        Assert.Equal(.3, scan.At(500)!.Value, 6);
        scan.Update(.4, true, false, true, 500);
        Assert.Equal(.3, scan.At(800)!.Value, 6);
        scan.Update(.4, true, true, true, 800);
        Assert.Equal(.3, scan.At(800)!.Value, 6);
        Assert.Equal(.35, scan.At(890)!.Value, 6);
        Assert.Equal(.4, scan.At(980)!.Value, 6);
        Assert.False(scan.IsMoving(980));
    }

    [Fact]
    public void SeekLineChangeAndReducedMotionSnapToTheAuthoritativeScan()
    {
        var scan = new LyricsWordScan();
        scan.Update(.2, false, true, true, 0);
        scan.Update(.9, true, false, true, 1);
        Assert.Equal(.9, scan.At(1));
        scan.Update(.1, true, false, true, 2);
        Assert.Equal(.1, scan.At(2));
        scan.Update(.4, false, true, true, 3);
        Assert.Equal(.4, scan.At(3));
        scan.Update(.6, true, true, false, 4);
        Assert.Equal(.6, scan.At(4));
        scan.Update(null, true, true, false, 5);
        Assert.Null(scan.At(5));
    }
}

public sealed class LyricsTransitionPlannerTests
{
    private static readonly LyricsRenderFrame Frame = new("One", "Two", .1, 0, "song", true,
        null, "", "", false, true, LyricsPresentationScene.Lyrics);

    [Theory]
    [InlineData("translation", 680)]
    [InlineData("", 560)]
    public void RollFollowsTheOutgoingTranslationPair(string translation, int duration)
    {
        var current = Frame with { TranslationMode = true, Translation = translation };
        var target = current with { LineIndex = 1, Current = "Two", Translation = "New translation" };
        var plan = LyricsTransition.Plan(current, target, false);
        Assert.Equal(duration == 680 ? LyricsTransitionKind.PairRoll : LyricsTransitionKind.SingleRoll, plan.Kind);
        Assert.Equal(duration, plan.Duration);
    }

    [Fact]
    public void PlaybackProgressPatchesAndSameLineCorrectionsReplace()
    {
        Assert.Equal(LyricsTransitionKind.Patch, LyricsTransition.Plan(Frame, Frame with { Progress = .8, WordProgress = .6 }, false).Kind);
        Assert.Equal(LyricsTransitionKind.Replace, LyricsTransition.Plan(Frame, Frame with { Current = "Corrected" }, false).Kind);
        Assert.Equal(LyricsTransitionKind.Replace, LyricsTransition.Plan(Frame, Frame with { LineIndex = 1 }, true).Kind);
    }

    [Fact]
    public void SearchAndIdleRollIntoSpectrumAndSearchRollsBack()
    {
        var spectrum = Frame with { Scene = LyricsPresentationScene.Spectrum };
        var search = Frame with { Scene = LyricsPresentationScene.Searching };
        var idle = Frame with { Scene = LyricsPresentationScene.NoPlayback };
        Assert.Equal(new LyricsTransition(LyricsTransitionKind.SpectrumRoll, 760), LyricsTransition.Plan(search, spectrum, false));
        Assert.Equal(new LyricsTransition(LyricsTransitionKind.SpectrumRoll, 760), LyricsTransition.Plan(idle, spectrum, false));
        Assert.Equal(new LyricsTransition(LyricsTransitionKind.LayerSwitch, 760), LyricsTransition.Plan(spectrum, search, false));
    }
}
