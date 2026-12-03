using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Windows.UI.ViewManagement;
using Point = System.Windows.Point;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Brushes = System.Windows.Media.Brushes;
using Brush = System.Windows.Media.Brush;
using FontFamily = System.Windows.Media.FontFamily;
using Pen = System.Windows.Media.Pen;
using SystemFonts = System.Windows.SystemFonts;
using SystemColors = System.Windows.SystemColors;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

internal sealed class NativeLyricsSurface : FrameworkElement, IDisposable
{
    private static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(200);
    private static readonly FontFamily BundledFont = new(
        new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts") + Path.DirectorySeparatorChar),
        $"./#{AppSettings.BundledFontFamily}");
    private static readonly GeometryGroup CoverPanelIcon = CreateCoverIcon(
        new Rect(3, 4, 18, 16), 3, "M7,9 H17 M7,15 H11", new Point(16, 15), 1.4);
    // Lucide lock-keyhole / lock-keyhole-open (ISC), bundled under Assets/Icons/Lucide.
    private static readonly GeometryGroup CoverLockIcon = CreateCoverIcon(
        new Rect(3, 10, 18, 12), 2, "M7,10 V7 A5,5 0 0 1 17,7 V10", new Point(12, 16), 1);
    private static readonly GeometryGroup CoverUnlockIcon = CreateCoverIcon(
        new Rect(3, 10, 18, 12), 2, "M7,10 V7 A5,5 0 0 1 16.33,4.5", new Point(12, 16), 1);
    private static readonly Pen CoverIconPen = CreateCoverIconPen();
    private static readonly BlurEffect ShadowBlur = CreateShadowBlur();
    private readonly DispatcherTimer _hover;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly LyricsWordScan _wordScan = new();
    private readonly Dictionary<(string Text, double Size, double Dpi, double MaxWidth), LineGlyphs> _lineGlyphs = [];
    private readonly DrawingGroup _lyricsDrawing = new();
    private readonly Dictionary<(double Width, double Height), VisualBrush> _barShadows = [];
    private readonly UISettings _uiSettings = new();
    private readonly List<LyricBackgroundText> _sampleText = [];
    private readonly List<Rect> _sampleInk = [];
    private AppSettings _settings = new();
    private LyricsLayoutMetrics _metrics = LyricsLayoutMetrics.Create(new AppSettings());
    private SpectrumTuningSettings _tuning = SpectrumTuningSettings.CreateDefault();
    private IReadOnlyList<float> _bars = [];
    private double[] _barLevels = [];
    private LyricsRenderFrame? _frame;
    private LyricsRenderFrame? _outgoing;
    private LyricsRenderFrame? _queued;
    private LyricsRenderFrame? _spectrumExitSearch;
    private double? _outgoingWord;
    private bool _trackSwitchSearchRoll;
    private LyricsTransition _transition;
    private string _trackId = string.Empty;
    private double? _transitionStart;
    private double _secondaryOpacity = .72;
    private double _outgoingSecondaryOpacity;
    private double _textScale = 1;
    private double _lastRender;
    private double _nextSample;
    private double _regionStart;
    private double _regionFrom = 1;
    private double _regionOpacityFrom = 1;
    private double _regionTo = 1;
    private int _regionGeneration;
    private string _regionEdge = "bottom";
    private LyricsRegionVisibilityPhase _phase = LyricsRegionVisibilityPhase.Visible;
    private Rect _coverRect;
    private Rect _panelRect;
    private Rect _sampleRegion = Rect.Empty;
    private Cover? _cover;
    private Cover? _deferredCover;
    private Art? _activeArt;
    private Art? _oldArt;
    private double _coverStart;
    private double _coverSwitchStart = double.NegativeInfinity;
    private double _coverSwitchEnd = double.NegativeInfinity;
    private double _maskStart;
    private double _maskFrom;
    private double _maskTo;
    private double _colorChangeAt;
    private Color _colorBefore = Colors.White;
    private Color _colorTarget = Colors.White;
    private bool _hasRenderColor;
    private bool _panelOpen;
    private bool _locked;
    private bool _lockHovered;
    private bool _hovered;
    private bool _samplingPaused;
    private bool _confirming;
    private bool _rendering;
    private bool _wasLyricsAnimating;
    private bool _wasShellAnimating;
    private bool _lyricsDirty;
    private bool _disposed;
    private bool _pointerFocus;
    private ControlPanelTriggerArea? _pressedArea;
    private ControlPanelTriggerArea? _keyboardArea;
    private ControlPanelTriggerArea? _keyboardPressedArea;
    private bool? _useDark;
    private bool? _floatingLight;
    private ControlPanelTriggerArea? _hoverArea;
    private Typeface _typeface = new(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    internal event Action<int, bool>? RegionCompleted;
    internal event Action<Rect, ControlPanelTriggerArea, ControlPanelActivation>? PanelTriggered;
    internal event Action<LyricBackgroundRequest>? BackgroundRequested;
    internal bool IsBackgroundSamplingPaused => _samplingPaused;

    internal NativeLyricsSurface()
    {
        _hover = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = HoverDelay };
        _hover.Tick += OnHoverTick;
        IsVisibleChanged += OnVisibilityChanged;
        Focusable = false;
        RefreshAutomationName();
    }

    internal void RefreshAutomationName() => AutomationProperties.SetName(this, Text.T(UsesFloatingCoverControls
        ? _locked ? "UI_UnlockFloatingWindow" : "UI_LockFloatingWindow" : "UI_ExpandPlaybackControls"));

    internal string Describe() =>
        $"Scene={_frame?.Scene} Line={_frame?.LineIndex} Transition={_transition.Kind} Region={_phase} Cover={_activeArt is not null} Bars={_barLevels.Length}";

    internal void ApplyStyle(AppSettings settings, LyricsLayoutMetrics metrics)
    {
        var keepAdaptive = settings.ForegroundColorMode == _settings.ForegroundColorMode;
        if (metrics.IsSingleLine != _metrics.IsSingleLine || metrics.IsVertical != _metrics.IsVertical)
            ClearTransition();
        _settings = settings.Clone();
        _metrics = metrics;
        _textScale = Math.Max(1, _uiSettings.TextScaleFactor);
        ClearHover();
        Focusable = FirstKeyboardArea() is not null;
        if (_keyboardArea is { } selected && !IsTriggerEnabled(selected)) _keyboardArea = FirstKeyboardArea();
        UIElementAutomationPeer.FromElement(this)?.ResetChildrenCache();
        if (!keepAdaptive) _useDark = null;
        var family = AppSettings.NormalizeFontFamily(settings.FontFamily);
        _typeface = new Typeface(string.Equals(family, AppSettings.BundledFontFamily, StringComparison.OrdinalIgnoreCase)
            ? BundledFont : new FontFamily(family),
            FontStyles.Normal, settings.FontWeight.ToUpperInvariant() switch
            {
                "NORMAL" or "REGULAR" or "400" => FontWeights.Normal,
                "MEDIUM" or "500" => FontWeights.Medium,
                "SEMIBOLD" or "600" => FontWeights.SemiBold,
                "EXTRABOLD" or "800" => FontWeights.ExtraBold,
                _ => FontWeights.Bold
            }, FontStretches.Normal);
        _lineGlyphs.Clear();
        _barShadows.Clear();
        RefreshAutomationName();
        UpdateForeground();
        RequestBackgroundSample();
    }

    internal void Present(LyricsRenderFrame frame)
    {
        if (_disposed || _phase is LyricsRegionVisibilityPhase.Exiting or LyricsRegionVisibilityPhase.Hidden) return;
        var searching = frame.Scene == LyricsPresentationScene.Searching;
        var showSearch = _settings.LyricsFallback is not null || _settings.ShowLyricSearchStatus;
        if (searching && !showSearch)
        {
            var prompt = Text.T("UI_SearchingForLyrics");
            frame = frame with
            {
                Current = frame.Current.Trim() == prompt || frame.Current.Trim() == Text.T("UI_MatchingLyrics") ? "" : frame.Current,
                Next = frame.Next.Trim() == prompt || frame.Next.Trim() == Text.T("UI_MatchingLyrics") ? "" : frame.Next
            };
        }
        if (searching && showSearch && _frame is { Scene: LyricsPresentationScene.Lyrics or LyricsPresentationScene.Spectrum } stable &&
            frame.TrackId.Length > 0 && stable.TrackId == frame.TrackId && _outgoing?.Scene != LyricsPresentationScene.Spectrum)
            return;

        var trackChanged = frame.TrackId.Length > 0 && frame.TrackId != _trackId;
        if (frame.TrackId.Length > 0) _trackId = frame.TrackId;
        if (trackChanged && searching && _frame?.Scene != LyricsPresentationScene.Spectrum && _outgoing?.Scene != LyricsPresentationScene.Spectrum)
        {
            ClearTransition();
            ApplyFrame(frame);
            _trackSwitchSearchRoll = _outgoing is not null;
            RefreshLyrics();
            return;
        }
        if (trackChanged && frame.Animate && _phase == LyricsRegionVisibilityPhase.Visible &&
            SystemParameters.ClientAreaAnimation && frame.Scene == LyricsPresentationScene.Lyrics &&
            frame.LineIndex >= 0 && _outgoing?.Scene != LyricsPresentationScene.Spectrum &&
            _frame is { Scene: not LyricsPresentationScene.Spectrum } current)
        {
            ClearTransition();
            var interim = frame with
            {
                Scene = LyricsPresentationScene.Searching,
                Current = showSearch ? Text.T("UI_SearchingForLyrics") : "",
                Next = "",
                LineIndex = -1,
                Progress = 0,
                WordProgress = null,
                Translation = "",
                NextTranslation = "",
                TranslationMode = false
            };
            if (current.Scene != LyricsPresentationScene.Searching)
            {
                ApplyFrame(interim);
                _trackSwitchSearchRoll = _outgoing is not null;
                _queued = frame;
                RefreshLyrics();
                return;
            }
            Commit(interim);
        }
        ApplyFrame(frame);
        RefreshLyrics();
    }

    private void ApplyFrame(LyricsRenderFrame frame)
    {
        var animate = frame.Animate && SystemParameters.ClientAreaAnimation && _phase == LyricsRegionVisibilityPhase.Visible;
        if (_frame is null || !animate)
        {
            ClearTransition();
            Commit(frame);
            return;
        }
        if (_outgoing?.Scene == LyricsPresentationScene.Spectrum)
        {
            if (frame.Scene == LyricsPresentationScene.Spectrum)
            {
                ClearTransition();
                Commit(frame);
            }
            else
            {
                _queued = frame;
                if (frame.Scene == LyricsPresentationScene.Searching) _spectrumExitSearch = frame;
                if (frame.Scene is LyricsPresentationScene.Searching or LyricsPresentationScene.NoPlayback) Commit(frame);
            }
            return;
        }

        if (_outgoing is { } exiting)
        {
            if (_transition.Kind == LyricsTransitionKind.SpectrumRoll && frame.Scene != LyricsPresentationScene.Spectrum)
            {
                ClearTransition();
                Commit(exiting);
            }
            else if (frame.Scene == LyricsPresentationScene.NoPlayback ||
                (frame.Scene == LyricsPresentationScene.Spectrum && !_trackSwitchSearchRoll && _transition.Kind != LyricsTransitionKind.SpectrumRoll))
                ClearTransition();
            else
            {
                if (_frame.IsSameLine(frame) && LyricsTransition.Plan(_frame, frame, reduceMotion: false).Kind == LyricsTransitionKind.Patch)
                {
                    // Keep the promoted row current so settling cannot reapply the same playback frame.
                    _queued = null;
                    Commit(frame);
                }
                else _queued = frame;
                return;
            }
        }
        var plan = LyricsTransition.Plan(_frame, frame, reduceMotion: false);
        if (plan.Duration > 0)
        {
            _outgoing = _frame;
            _transition = plan;
            // The first paint may arrive after a dispatcher stall. Start at the resting position.
            _transitionStart = null;
            _outgoingWord = _wordScan.At(Now);
            _outgoingSecondaryOpacity = _secondaryOpacity;
            if (_outgoing.Scene == LyricsPresentationScene.Spectrum && frame.Scene == LyricsPresentationScene.Searching)
                _spectrumExitSearch = frame;
        }
        Commit(frame);
    }

    private void ClearTransition()
    {
        _outgoing = _queued = _spectrumExitSearch = null;
        _transitionStart = null;
        _outgoingWord = null;
        _trackSwitchSearchRoll = false;
    }

    private void Commit(LyricsRenderFrame frame)
    {
        var sameLine = _frame?.IsSameLine(frame) == true;
        if (_frame?.Scene != LyricsPresentationScene.Spectrum && frame.Scene == LyricsPresentationScene.Spectrum)
        {
            _barLevels = [];
            _bars = [];
        }
        var now = Now;
        _wordScan.Update(frame.WordProgress, sameLine, frame.IsPlaying,
            SystemParameters.ClientAreaAnimation && _phase == LyricsRegionVisibilityPhase.Visible, now);
        _secondaryOpacity += (.58 + (1 - frame.Progress) * .16 - _secondaryOpacity) * .28;
        _frame = frame;
    }

    internal void SetRegion(int generation, LyricsRegionVisibilityPhase phase, string edge)
    {
        if (_disposed || generation < _regionGeneration || (generation == _regionGeneration && phase == _phase)) return;
        var previousPhase = _phase;
        _regionFrom = RegionAt(Now);
        _regionOpacityFrom = RegionOpacityAt(Now);
        _regionStart = Now;
        _regionGeneration = generation;
        _regionEdge = edge;
        _phase = phase;
        if (phase == LyricsRegionVisibilityPhase.Preparing)
        {
            _regionTo = _regionFrom = previousPhase is LyricsRegionVisibilityPhase.Entering or LyricsRegionVisibilityPhase.Exiting
                ? _regionFrom : 0;
            if (previousPhase is not (LyricsRegionVisibilityPhase.Entering or LyricsRegionVisibilityPhase.Exiting)) _regionOpacityFrom = 0;
        }
        else if (phase is LyricsRegionVisibilityPhase.Visible or LyricsRegionVisibilityPhase.Hidden)
            _regionOpacityFrom = _regionTo = _regionFrom = phase == LyricsRegionVisibilityPhase.Visible ? 1 : 0;
        else
            _regionTo = phase == LyricsRegionVisibilityPhase.Entering ? 1 : 0;

        if (_queued is { } accepted) Commit(accepted);
        ClearTransition();
        ClearHover();
        if (phase is LyricsRegionVisibilityPhase.Exiting or LyricsRegionVisibilityPhase.Hidden)
        {
            // Reject artwork loads which began before the region started exiting.
            if (double.IsPositiveInfinity(_coverSwitchEnd)) _cover = null;
            _coverSwitchStart = _coverSwitchEnd = double.NegativeInfinity;
        }
        SetPanelOpen(false);
        if ((phase is LyricsRegionVisibilityPhase.Entering or LyricsRegionVisibilityPhase.Visible) && _deferredCover is { } cover)
        {
            _deferredCover = null;
            SetCover(cover.Uri, cover.Icon, cover.Identity);
        }

        if (!SystemParameters.ClientAreaAnimation && IsRegionMoving)
            CompleteRegion();
        Refresh();
    }

    private bool IsRegionMoving => _phase is LyricsRegionVisibilityPhase.Entering or LyricsRegionVisibilityPhase.Exiting;

    private void CompleteRegion()
    {
        var visible = _phase == LyricsRegionVisibilityPhase.Entering;
        _phase = visible ? LyricsRegionVisibilityPhase.Visible : LyricsRegionVisibilityPhase.Hidden;
        _regionOpacityFrom = _regionFrom = _regionTo;
        RegionCompleted?.Invoke(_regionGeneration, visible);
    }

    private double RegionAt(double now) => Lerp(_regionFrom, _regionTo, Cubic((now - _regionStart) / 300, .22, .72, .24));
    private double RegionOpacityAt(double now) => IsRegionMoving
        ? Lerp(_regionOpacityFrom, _regionTo, Cubic((now - _regionStart) / 300, .25, .1, .25)) : _regionOpacityFrom;

    internal void SetCover(string? uri, string? icon, string? identity)
    {
        var cover = new Cover(uri, icon, identity);
        if (_phase is LyricsRegionVisibilityPhase.Hidden or LyricsRegionVisibilityPhase.Exiting)
        {
            _deferredCover = cover;
            return;
        }
        _deferredCover = null;
        if (_cover == cover) return;
        _cover = cover;
        if (_activeArt?.Uri == (cover.Uri ?? cover.Icon) && _activeArt is not null)
        {
            if (double.IsPositiveInfinity(_coverSwitchEnd)) _coverSwitchEnd = Math.Max(Now, _coverSwitchStart + 420);
            return;
        }
        _coverSwitchStart = Now;
        _coverSwitchEnd = double.PositiveInfinity;
        Refresh();
        TaskObserver.Observe(LoadArtAsync(cover), "load lyrics artwork");
    }

    private async Task LoadArtAsync(Cover cover)
    {
        await Task.Delay(180);
        if (_disposed || !ReferenceEquals(_cover, cover)) return;
        try
        {
            var isIcon = string.IsNullOrWhiteSpace(cover.Uri);
            var uri = isIcon ? cover.Icon : cover.Uri;
            var image = await PanelImageSource.LoadAsync(uri);
            if (image is null && !string.IsNullOrWhiteSpace(uri)) await Task.Delay(180);
            if (_disposed || !ReferenceEquals(_cover, cover)) return;
            _oldArt = image is null ? null : _activeArt ?? new Art(null, true, null);
            _activeArt = new Art(image, isIcon, image is null ? null : uri);
            _coverStart = Now;
            _coverSwitchEnd = Math.Max(_coverSwitchStart + 420, _coverStart + (image is null ? 0 : 440));
        }
        finally
        {
            if (!_disposed && ReferenceEquals(_cover, cover))
            {
                if (double.IsPositiveInfinity(_coverSwitchEnd)) _coverSwitchEnd = Math.Max(Now, _coverSwitchStart + 420);
                Refresh();
            }
        }
    }

    internal void SetFloatingLockState(bool locked, bool hovered)
    {
        var previous = _locked;
        _locked = locked;
        _lockHovered = hovered;
        RefreshAutomationName();
        if (previous != locked && UIElementAutomationPeer.FromElement(this) is SurfacePeer peer)
            peer.NotifyLockChanged(previous, locked);
        if (locked) SetPanelOpen(false);
        UpdateMask();
    }

    internal void SetFloatingControls(bool open, bool light)
    {
        _floatingLight = open ? light : null;
        UpdateForeground();
        SetPanelOpen(open);
    }

    internal void SetPanelOpen(bool open)
    {
        if (_panelOpen == open) return;
        _panelOpen = open;
        if (UIElementAutomationPeer.FromElement(this) is SurfacePeer peer)
            peer.NotifyPanelChanged(open);
        UpdateMask();
    }

    private void UpdateMask()
    {
        var coverFocused = IsKeyboardFocused && !_pointerFocus && _keyboardArea == ControlPanelTriggerArea.Cover;
        var show = UsesFloatingCoverControls
            ? _locked ? _lockHovered : _hovered || coverFocused
            : _panelOpen || _hovered || coverFocused;
        var to = show ? 1 : 0;
        if (to == _maskTo) return;
        _maskFrom = MaskAt(Now);
        _maskTo = to;
        _maskStart = Now;
        Refresh();
    }

    private bool UsesFloatingCoverControls => _settings.UseFloatingWindow && _settings.EnableFloatingControlPanel;

    private double MaskAt(double now) => SystemParameters.ClientAreaAnimation
        ? Lerp(_maskFrom, _maskTo, Unit((now - _maskStart) / (_maskTo > _maskFrom && !UsesFloatingCoverControls ? 200 : 180))) : _maskTo;

    internal void SetSpectrumTuning(SpectrumTuningSettings tuning)
    {
        _tuning = tuning;
        RefreshLyrics();
    }

    internal void SetSpectrum(IReadOnlyList<float> bars)
    {
        if (_phase is LyricsRegionVisibilityPhase.Exiting or LyricsRegionVisibilityPhase.Hidden ||
            (_frame?.Scene != LyricsPresentationScene.Spectrum && _outgoing?.Scene != LyricsPresentationScene.Spectrum)) return;
        _bars = bars;
        if (_frame?.Scene == LyricsPresentationScene.Spectrum) RefreshLyrics();
    }

    internal void SetAdaptiveForeground(bool dark, bool confirming, bool samplingPaused = false)
    {
        _useDark = dark;
        _confirming = confirming;
        _samplingPaused = samplingPaused;
        UpdateForeground();
        RequestBackgroundSample();
    }

    internal void RequestBackgroundSample(bool resume = false)
    {
        if (resume) _samplingPaused = false;
        _nextSample = 0;
        Refresh();
    }

    private double Now => _clock.Elapsed.TotalMilliseconds;
    private static double Unit(double value) => Math.Clamp(value, 0, 1);
    private static double Lerp(double start, double end, double factor) => start + (end - start) * factor;
    private static double Out(double progress) => 1 - Math.Pow(1 - Unit(progress), 3);

    private static double Cubic(double progress, double x1, double y1, double x2)
    {
        progress = Unit(progress);
        if (progress is 0 or 1) return progress;
        var lo = 0d;
        var hi = 1d;
        for (var i = 0; i < 16; i++)
        {
            var t = (lo + hi) / 2;
            var u = 1 - t;
            var x = 3 * u * u * t * x1 + 3 * u * t * t * x2 + t * t * t;
            if (x < progress) lo = t;
            else hi = t;
        }
        var p = (lo + hi) / 2;
        return 3 * (1 - p) * (1 - p) * p * y1 + 3 * (1 - p) * p * p + p * p * p;
    }

    private void Refresh()
    {
        if (_disposed) return;
        InvalidateVisual();
        StartRendering();
    }

    private void RefreshLyrics()
    {
        if (_disposed) return;
        _lyricsDirty = true;
        if (PresentationSource.FromVisual(this) is null) InvalidateVisual();
        StartRendering();
    }

    private void StartRendering()
    {
        if (IsVisible && !_rendering)
        {
            _rendering = true;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible) Refresh();
        else
        {
            ClearHover();
            StopRendering();
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = Now;
        if (IsRegionMoving && now - _regionStart >= 300)
        {
            CompleteRegion();
            InvalidateVisual();
        }
        if (_outgoing is not null && _transitionStart is { } started && now - started >= _transition.Duration)
        {
            var completedSpectrumExit = _outgoing.Scene == LyricsPresentationScene.Spectrum;
            var search = _spectrumExitSearch;
            var queued = _queued;
            ClearTransition();
            if (queued is not null)
            {
                if (completedSpectrumExit && search is not null && queued.Scene == LyricsPresentationScene.Lyrics)
                {
                    Commit(search);
                    ApplyFrame(queued);
                }
                else if (completedSpectrumExit) Commit(queued);
                else ApplyFrame(queued);
            }
        }
        if (now - _coverStart >= 460) _oldArt = null;

        var canSample = _outgoing is null && _settings.ForegroundColorMode == ForegroundColorMode.Background && !_samplingPaused &&
            _phase == LyricsRegionVisibilityPhase.Visible && !SystemParameters.HighContrast;
        var shellMoving = IsRegionMoving || _oldArt is not null ||
            now < _coverSwitchEnd + 520 ||
            (now - _maskStart < 200 && _maskFrom != _maskTo);
        var lyricsMoving = _outgoing is not null ||
            (now - _colorChangeAt < 280 && _colorBefore != _colorTarget) ||
            _wordScan.IsMoving(now) ||
            _frame?.Scene == LyricsPresentationScene.Spectrum;
        if (shellMoving || _wasShellAnimating) InvalidateVisual();
        else if (lyricsMoving || _wasLyricsAnimating || _lyricsDirty) UpdateLyricsDrawing(now);
        _wasShellAnimating = shellMoving;
        _wasLyricsAnimating = lyricsMoving;
        if (canSample && now >= _nextSample && !_sampleRegion.IsEmpty)
        {
            _nextSample = now + (_confirming ? 150 : 650);
            if (ActualWidth > 0 && ActualHeight > 0)
                BackgroundRequested?.Invoke(new LyricBackgroundRequest(Normalize(_sampleRegion),
                    _sampleText.Select(line => line with { Bounds = Normalize(line.Bounds) }).ToArray(),
                    _sampleInk.Select(Normalize).ToArray(), _frame?.Scene == LyricsPresentationScene.Spectrum));
        }
        if (!shellMoving && !lyricsMoving && !canSample) StopRendering();
    }

    private Rect Normalize(Rect bounds) => new(bounds.X / ActualWidth, bounds.Y / ActualHeight,
        bounds.Width / ActualWidth, bounds.Height / ActualHeight);

    private void StopRendering()
    {
        if (!_rendering) return;
        CompositionTarget.Rendering -= OnRendering;
        _rendering = false;
        _lastRender = 0;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var now = Now;
        var bounds = new Rect(RenderSize);
        var region = RegionAt(now);
        if (region <= 0) return;
        var x = _regionEdge == "left" ? -bounds.Width : _regionEdge == "right" ? bounds.Width : 0;
        var y = _regionEdge == "top" ? -bounds.Height : _regionEdge == "bottom" ? bounds.Height : 0;
        dc.PushClip(new RectangleGeometry(bounds));
        dc.PushTransform(new TranslateTransform(x * (1 - region), y * (1 - region)));
        dc.PushOpacity(RegionOpacityAt(now));

        var embedded = !_settings.UseFloatingWindow;
        if (embedded && (_settings.ShowBackground || _settings.ShowBorder))
        {
            var radius = _metrics.SurfaceRadius;
            if (_settings.ShowBackground)
                dc.DrawRoundedRectangle(Solid(Color.FromArgb((byte)Math.Round(255 * Unit(_settings.BackgroundOpacity)), 18, 18, 24)),
                    null, bounds, radius, radius);
            if (_settings.ShowBorder && bounds.Width >= 1 && bounds.Height >= 1)
            {
                var inset = bounds;
                inset.Inflate(-.5, -.5);
                dc.DrawRoundedRectangle(null, new Pen(Solid(Color.FromArgb(41, 255, 255, 255)), 1), inset,
                    Math.Max(0, radius - .5), Math.Max(0, radius - .5));
            }
        }

        Layout(bounds);
        var isSpectrum = _frame?.Scene == LyricsPresentationScene.Spectrum;
        var left = _metrics.LyricsPaneLeftPadding;
        var right = _metrics.LyricsPaneRightPadding;
        var top = isSpectrum ? 0 : _metrics.LyricsPaneTopPadding;
        _sampleRegion = new Rect(_panelRect.X + left, _panelRect.Y + top,
            Math.Max(0, _panelRect.Width - left - right), Math.Max(0, _panelRect.Height - top));
        _sampleRegion.Intersect(bounds);
        DrawCover(dc, now);
        UpdateLyricsDrawing(now);
        dc.DrawDrawing(_lyricsDrawing);
        DrawTriggerFocus(dc);
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private void UpdateLyricsDrawing(double now)
    {
        _lyricsDirty = false;
        _sampleInk.Clear();
        _sampleText.Clear();
        using var dc = _lyricsDrawing.Open();
        if (_frame is { } frame && _panelRect.Width > 0 && _panelRect.Height > 0)
        {
            dc.PushClip(new RectangleGeometry(_panelRect));
            if (_outgoing is { } old) DrawTransition(dc, old, frame, now);
            else DrawFrame(dc, frame, now, 0, 1, true);
            dc.Pop();
        }
        _lastRender = now;
    }

    private void DrawTriggerFocus(DrawingContext dc)
    {
        if (!IsKeyboardFocused || _pointerFocus || _keyboardArea is not { } area ||
            _phase != LyricsRegionVisibilityPhase.Visible || !IsTriggerEnabled(area)) return;
        var cover = area == ControlPanelTriggerArea.Cover;
        var outline = cover ? _coverRect : _panelRect;
        if (outline.IsEmpty || outline.Width <= 2 || outline.Height <= 2) return;
        outline.Inflate(-1, -1);
        var radius = cover ? Math.Max(0, _metrics.CoverCornerRadius - 1) : 3;
        var brush = cover ? Brushes.White : Solid(ForegroundColorPolicy.CreatePrimaryColor(Foreground()));
        dc.DrawRoundedRectangle(null, new Pen(brush, 2), outline, radius, radius);
    }

    private void Layout(Rect bounds)
    {
        var vertical = _metrics.IsVertical;
        var width = bounds.Width;
        var height = bounds.Height;
        var inlinePadding = Math.Min(_metrics.LayoutHorizontalPadding, width / 2);
        var usableWidth = Math.Max(0, width - 2 * inlinePadding);
        var cross = vertical ? usableWidth : Math.Max(0, height - _metrics.ViewportDescenderBuffer);
        var size = _settings.ShowCover ? Math.Min(_metrics.CoverSize, Math.Min(cross, vertical ? height : usableWidth)) : 0;
        var gap = size > 0 ? _metrics.CoverGap : 0;
        var trailing = _settings.CoverPosition == CoverPosition.Right;
        _coverRect = size <= 0 ? Rect.Empty : vertical
            ? new Rect((width - size) / 2, trailing ? Math.Max(0, height - size - _metrics.ViewportDescenderBuffer) : 0, size, size)
            : new Rect(trailing ? width - inlinePadding - size : inlinePadding,
                Math.Max(0, (height - _metrics.ViewportDescenderBuffer - size) / 2), size, size);
        _panelRect = vertical ? new Rect(inlinePadding, trailing ? 0 : size + gap, usableWidth, Math.Max(0, height - size - gap))
            : new Rect(inlinePadding + (trailing ? 0 : size + gap), 0, Math.Max(0, usableWidth - size - gap), height);
    }

    private void DrawCover(DrawingContext dc, double now)
    {
        if (_coverRect.IsEmpty) return;
        var radius = _metrics.CoverCornerRadius;
        dc.PushClip(new RectangleGeometry(_coverRect, radius, radius));
        var loading = SystemParameters.ClientAreaAnimation ? (now < _coverSwitchEnd
            ? Cubic((now - _coverSwitchStart) / 520, .16, 1, .3)
            : 1 - Cubic((now - _coverSwitchEnd) / 520, .16, 1, .3)) : 0;
        var fade = !SystemParameters.ClientAreaAnimation ? 1 : Cubic((now - _coverStart) / 440, .16, 1, .3);
        dc.PushOpacity(1 - .08 * loading);
        if (_oldArt is { } old) DrawArt(dc, old, 1 - fade);
        DrawArt(dc, _activeArt, _oldArt is null ? 1 : fade);
        dc.Pop();
        var mask = MaskAt(now);
        if (mask > 0)
        {
            dc.DrawRectangle(Solid(Color.FromArgb((byte)(mask * (UsesFloatingCoverControls ? 97 : 168)), 0, 0, 0)), null, _coverRect);
            DrawCoverAction(dc, mask);
        }
        dc.Pop();
    }

    private void DrawCoverAction(DrawingContext dc, double opacity)
    {
        var floating = UsesFloatingCoverControls;
        var icon = floating ? (_locked ? CoverUnlockIcon : CoverLockIcon) : CoverPanelIcon;
        var size = floating ? Math.Min(17, _coverRect.Width * .54) :
            Math.Min(19, _coverRect.Width * .58) * Lerp(.92, 1, opacity);
        var scale = size / 24;
        var x = _coverRect.X + (_coverRect.Width - size) / 2;
        var y = _coverRect.Y + (_coverRect.Height - size) / 2;
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, x, y));
        dc.PushOpacity(floating ? opacity * .8 : opacity);
        dc.DrawGeometry(null, CoverIconPen, icon);
        dc.Pop();
        dc.Pop();
    }

    private static GeometryGroup CreateCoverIcon(Rect body, double cornerRadius, string detail, Point circle, double circleRadius)
    {
        var icon = new GeometryGroup
        {
            Children =
            {
                new RectangleGeometry(body, cornerRadius, cornerRadius),
                Geometry.Parse(detail),
                new EllipseGeometry(circle, circleRadius, circleRadius)
            }
        };
        icon.Freeze();
        return icon;
    }

    private static Pen CreateCoverIconPen()
    {
        var pen = new Pen(Brushes.White, 2)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        pen.Freeze();
        return pen;
    }

    private void DrawArt(DrawingContext dc, Art? art, double opacity)
    {
        if (opacity <= 0) return;
        dc.PushOpacity(opacity);
        var isIcon = art?.IsIcon != false;
        if (art?.Image is { } image)
        {
            if (!isIcon && !UsesFloatingCoverControls) dc.DrawRectangle(Solid(Color.FromRgb(31, 41, 55)), null, _coverRect);
            var ratio = Math.Max(_coverRect.Width / image.Width, _coverRect.Height / image.Height);
            var width = image.Width * ratio;
            var height = image.Height * ratio;
            dc.DrawImage(image, new Rect(_coverRect.X + (_coverRect.Width - width) / 2,
                _coverRect.Y + (_coverRect.Height - height) / 2, width, height));
        }
        else
        {
            var light = NativeWindowTheme.IsLight;
            dc.DrawRectangle(Solid(SystemParameters.HighContrast ? SystemColors.WindowColor :
                light ? Color.FromRgb(243, 244, 246) : Color.FromRgb(32, 33, 36)), null, _coverRect);
            var label = new FormattedText("TL", CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight,
                new Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                _metrics.CoverFallbackFontSize, Solid(SystemParameters.HighContrast ? SystemColors.WindowTextColor :
                    light ? Color.FromRgb(28, 29, 32) : Color.FromRgb(246, 247, 248)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(label, new Point(_coverRect.X + (_coverRect.Width - label.Width) / 2,
                _coverRect.Y + (_coverRect.Height - label.Height) / 2));
        }
        dc.Pop();
    }

    private void DrawTransition(DrawingContext dc, LyricsRenderFrame old, LyricsRenderFrame frame, double now)
    {
        var elapsed = now - (_transitionStart ??= now);
        var t = Unit(elapsed / _transition.Duration);
        if (_transition.Kind is LyricsTransitionKind.SingleRoll or LyricsTransitionKind.PairRoll)
        {
            // Ease the subpixel tail into the resting paint before the transition is released.
            const double settleStart = 110;
            const double settleEnd = 34;
            var settle = Unit((elapsed - (_transition.Duration - settleStart)) / (settleStart - settleEnd));
            t = Lerp(t, 1, settle * settle * (3 - 2 * settle));
        }
        if (t >= 1)
        {
            DrawFrame(dc, frame, now, 0, 1, true);
            return;
        }
        var row = RowPitch();
        if (_transition.Kind is LyricsTransitionKind.LayerSwitch or LyricsTransitionKind.SpectrumRoll)
        {
            var rollsIn = _transition.Kind == LyricsTransitionKind.SpectrumRoll;
            var step = rollsIn ? Cubic(t, .22, .72, .24) : Cubic(t, .2, .9, .1);
            var offset = rollsIn || old.Scene == LyricsPresentationScene.Spectrum ? row : _metrics.LayerTransitionOffset;
            dc.PushTransform(new TranslateTransform(0, -offset * step));
            DrawFrame(dc, old, now, 0, 1 - step, false);
            dc.Pop();
            dc.PushTransform(new TranslateTransform(0, offset * (1 - step)));
            DrawFrame(dc, frame, now, 0, step, true);
            dc.Pop();
            return;
        }

        var pair = _transition.Kind == LyricsTransitionKind.PairRoll && !_metrics.IsSingleLine;
        var stepRoll = pair ? Cubic(t, .24, .80, .20) : Cubic(t, .22, .72, .24);
        var travel = row * (pair ? 2 : 1);
        var edgeFade = Math.Min(Unit(t / .10), Unit((1 - t) / .10));
        var mask = !_metrics.IsVertical && edgeFade > .5 / byte.MaxValue ? RollMask(old, edgeFade) : null;
        if (mask is not null) dc.PushOpacityMask(mask);
        var fadeOut = t / .74 >= .97 ? 1 : Out(t / .74);
        var fadeIn = t / .72 >= .96 ? 1 : Out(t / .72);
        var exitOpacity = Unit((1 - t) / .10);
        if (pair)
        {
            DrawFrame(dc, old, now, -travel * stepRoll, exitOpacity, false);
            DrawFrame(dc, frame, now, travel * (1 - stepRoll), 1, true);
        }
        else
        {
            var nextOpacity = old.ShowsTranslation && !_metrics.IsSingleLine ? 1 : _outgoingSecondaryOpacity;
            DrawLine(dc, old.Current, false, false, -travel * stepRoll, Lerp(.98, .16, fadeOut) * exitOpacity,
                _outgoingWord, Lerp(1, .972, stepRoll));
            var promotionOffset = _metrics.IsVertical ? 0 : (_metrics.SecondaryOffsetY - _metrics.PrimaryOffsetY) * (1 - stepRoll);
            DrawLine(dc, frame.Current, false, false, travel * (1 - stepRoll) + promotionOffset, Lerp(nextOpacity, .98, fadeIn),
                _wordScan.At(now), fontScale: Lerp(FontSizeFor(true) / Math.Max(.01, FontSizeFor(false)), 1, stepRoll));
            if (!_metrics.IsSingleLine)
                DrawLine(dc, frame.Secondary, true, frame.ShowsTranslation, travel * (1 - stepRoll),
                    frame.ShowsTranslation ? 1 : _secondaryOpacity, null);
        }
        if (mask is not null) dc.Pop();
    }

    private LinearGradientBrush? RollMask(LyricsRenderFrame old, double strength)
    {
        var extent = _panelRect.Height;
        var first = string.IsNullOrWhiteSpace(old.Current) ? double.PositiveInfinity : LineTop(false);
        var second = _metrics.IsSingleLine || string.IsNullOrWhiteSpace(old.Secondary) ? double.PositiveInfinity : LineTop(true);
        var top = Math.Min(first, second);
        if (!double.IsFinite(top) || extent <= 0) return null;
        var bottom = double.IsFinite(second) ? second + FontSizeFor(true) * 1.12 : first + FontSizeFor(false) * 1.12;
        var topGap = Math.Clamp(top, 0, extent);
        var bottomGap = Math.Clamp(extent - bottom, 0, extent - topGap);
        if (topGap > 0 && bottomGap > 0) topGap = bottomGap = Math.Min(topGap, bottomGap);
        var edge = Color.FromArgb((byte)Math.Round(255 * (1 - strength)), 0, 0, 0);
        var start = new Point(0, _panelRect.Y);
        var end = new Point(0, _panelRect.Bottom);
        return new LinearGradientBrush(new GradientStopCollection
        {
            new(edge, 0), new(Colors.Black, topGap / extent),
            new(Colors.Black, 1 - bottomGap / extent), new(edge, 1)
        }, start, end)
        { MappingMode = BrushMappingMode.Absolute };
    }

    private void DrawFrame(DrawingContext dc, LyricsRenderFrame frame, double now, double shift, double opacity, bool current)
    {
        if (opacity <= 0) return;
        if (frame.Scene == LyricsPresentationScene.Spectrum)
        {
            DrawSpectrum(dc, now, shift, opacity, frame.IsPlaying);
            return;
        }
        DrawLine(dc, frame.Current, false, false, shift, opacity * .98, current ? _wordScan.At(now) : _outgoingWord);
        if (!_metrics.IsSingleLine)
            DrawLine(dc, frame.Secondary, true, frame.ShowsTranslation, shift,
                opacity * (frame.ShowsTranslation ? 1 : current ? _secondaryOpacity : _outgoingSecondaryOpacity), null);
    }

    private double CrossSize => _metrics.IsVertical ? _panelRect.Width : _metrics.LyricsPaneHeight ?? _panelRect.Height;
    private double RowBudget => Math.Max(_metrics.IsSingleLine ? 1 : 2, CrossSize - _metrics.LyricsPaneTopPadding -
        (_metrics.IsVertical ? 0 : _metrics.ViewportDescenderBuffer));
    private double RowSize()
    {
        var row = RowBudget / (_metrics.IsSingleLine ? 1 : 2);
        var rounding = _textScale > 1 ? VisualTreeHelper.GetDpi(this).PixelsPerDip : 1;
        return Math.Max(1 / rounding, Math.Floor(row * rounding) / rounding);
    }
    private double RowPitch() => _metrics.IsSingleLine ? RowSize() : RowBudget - RowSize();
    private double FontSizeFor(bool second)
    {
        var scale = _metrics.ScalePercent * _textScale / 100;
        var first = Math.Min(_metrics.FontSize * _textScale, Math.Max(11.2 * scale, RowSize() * .92));
        if (_textScale > 1)
        {
            var offset = _metrics.IsSingleLine ? _metrics.PrimaryOffsetY : Math.Max(_metrics.PrimaryOffsetY, _metrics.SecondaryOffsetY);
            var descenderAllowance = _metrics.IsVertical ? 0 : 2 * (_metrics.ViewportDescenderBuffer - offset);
            first = Math.Min(first, Math.Max(0, (RowSize() + descenderAllowance - _metrics.LineTextBottomPadding) / 1.12));
        }
        return second ? Math.Min(first, Math.Max(9 * scale, first * .92)) : first;
    }

    private double LineTop(bool second)
    {
        var paneSize = _metrics.IsVertical ? _panelRect.Width : _panelRect.Height;
        var inset = Math.Max(0, (paneSize - CrossSize) / 2);
        return inset + _metrics.LyricsPaneTopPadding + (second ? RowPitch() : 0) +
            (RowSize() - FontSizeFor(second) * 1.12 - _metrics.LineTextBottomPadding) / 2 +
            (_metrics.IsVertical ? 0 : second ? _metrics.SecondaryOffsetY : _metrics.PrimaryOffsetY);
    }

    private void DrawLine(DrawingContext dc, string text, bool secondary, bool translation, double shift, double opacity,
        double? word, double transformScale = 1, double fontScale = 1)
    {
        if (string.IsNullOrWhiteSpace(text) || opacity <= 0) return;
        var vertical = _metrics.IsVertical;
        var width = vertical ? _panelRect.Height : _panelRect.Width;
        var start = _metrics.LyricsPaneLeftPadding;
        var space = width - start - _metrics.LyricsPaneRightPadding;
        var rowFontSize = FontSizeFor(secondary);
        if (space <= 0 || rowFontSize <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        // Select an em size before rasterizing the rising line. Quantizing relative to its
        // destination preserves the final size and lets adjacent frames reuse the same glyphs.
        var sizeSteps = 8 * dpi;
        var fontSize = rowFontSize + Math.Round(rowFontSize * (fontScale - 1) * sizeSteps) / sizeSteps;
        if (fontSize <= 0) return;
        var layoutSpace = space * (fontSize / rowFontSize);
        var layoutStart = Aligned(start, space, layoutSpace);
        if (_lineGlyphs.Count > 32) _lineGlyphs.Clear();
        var maxWidth = word.HasValue ? 0 : layoutSpace;
        var key = (text, fontSize, dpi, maxWidth);
        if (!_lineGlyphs.TryGetValue(key, out var glyphs))
            _lineGlyphs[key] = glyphs = CreateLineGlyphs(text, fontSize, dpi, maxWidth);
        var textWidth = glyphs.Width;
        var textHeight = glyphs.Height;
        var fits = textWidth <= layoutSpace;
        var inline = Math.Round((fits ? Aligned(layoutStart, layoutSpace, textWidth) : layoutStart) * dpi) / dpi;
        var scroll = fits ? 0 : Math.Clamp((word ?? 0) * textWidth - layoutSpace * .65, 0, textWidth - layoutSpace);
        var baseline = LineTop(secondary) + (rowFontSize * 1.12 - textHeight) / 2;
        // Draw glyphs at their resting origins and move the rendered line as a unit.
        dc.PushTransform(vertical ? new MatrixTransform(new Matrix(0, 1, -1, 0, _panelRect.Right - shift, _panelRect.Y))
            : new TranslateTransform(_panelRect.X, _panelRect.Y + shift));
        dc.PushClip(new RectangleGeometry(new Rect(start, baseline - 4, space, textHeight + 8)));
        dc.PushOpacity(Unit(opacity));
        if (transformScale != 1)
            dc.PushTransform(new ScaleTransform(transformScale, transformScale, Aligned(start, space, 0), baseline + textHeight / 2));
        if (scroll != 0) dc.PushTransform(new TranslateTransform(-scroll, 0));
        dc.PushTransform(new TranslateTransform(inline, baseline));
        if (_settings.ShowTextShadow && !SystemParameters.HighContrast)
        {
            var shadowBounds = glyphs.CoverageBounds;
            glyphs.Shadow ??= CreateShadowBrush(shadowBounds, context => context.DrawDrawing(glyphs.DrawingFor(Colors.Black)));
            shadowBounds.Offset(0, 1);
            dc.DrawRectangle(glyphs.Shadow, null, shadowBounds);
        }
        var color = Foreground();
        var secondaryColor = ForegroundColorPolicy.CreateSecondaryColor(color);
        var primaryColor = ForegroundColorPolicy.CreatePrimaryColor(color);
        var baseColor = translation ? ForegroundColorPolicy.CreateTranslationColor(color) :
            secondary || word.HasValue ? secondaryColor : primaryColor;
        if (word is > 0 and < 1 && textWidth > 0)
        {
            var head = textWidth * word.Value;
            var feather = Math.Min(fontSize * .12, Math.Min(head, textWidth - head));
            // Apply the scan color to one glyph mask so it does not darken antialiased edges twice.
            dc.PushOpacityMask(glyphs.GetCoverage());
            dc.DrawRectangle(new LinearGradientBrush(new GradientStopCollection
            {
                new(primaryColor, 0), new(primaryColor, (head - feather) / textWidth),
                new(baseColor, (head + feather) / textWidth), new(baseColor, 1)
            }, new Point(0, 0), new Point(textWidth, 0))
            { MappingMode = BrushMappingMode.Absolute }, null, glyphs.CoverageBounds);
            dc.Pop();
        }
        else dc.DrawDrawing(glyphs.DrawingFor(word is >= 1 ? primaryColor : baseColor));
        dc.Pop();
        if (scroll != 0) dc.Pop();
        if (transformScale != 1) dc.Pop();
        dc.Pop();
        dc.Pop();
        dc.Pop();

        if (_settings.ForegroundColorMode != ForegroundColorMode.Background || _sampleRegion.IsEmpty) return;
        var textBounds = vertical ? new Rect(_panelRect.Right - shift - baseline - textHeight, _panelRect.Y + inline - scroll,
            textHeight, textWidth) : new Rect(_panelRect.X + inline - scroll, _panelRect.Y + baseline + shift, textWidth, textHeight);
        var visibleText = Rect.Intersect(textBounds, _sampleRegion);
        if (!visibleText.IsEmpty)
        {
            _sampleText.Add(new LyricBackgroundText(visibleText, opacity * baseColor.A / 255d));
            var ink = textBounds;
            if (glyphs.InkHeight > 0)
            {
                ink.Y += glyphs.InkTop;
                ink.Height = glyphs.InkHeight;
            }
            ink.Intersect(_sampleRegion);
            if (!ink.IsEmpty) _sampleInk.Add(ink);
        }
    }

    private LineGlyphs CreateLineGlyphs(string text, double fontSize, double dpi, double maxWidth)
    {
        var display = text.Trim().Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
        if (!_metrics.IsVertical)
        {
            var formatted = CreateText(display, fontSize, dpi);
            formatted.MaxTextWidth = maxWidth;
            formatted.MaxLineCount = 1;
            formatted.Trimming = TextTrimming.CharacterEllipsis;
            return new LineGlyphs(formatted.WidthIncludingTrailingWhitespace, formatted.Height,
                formatted.Height + formatted.OverhangAfter - formatted.Extent, formatted.Extent, (target, brush) =>
            {
                formatted.SetForegroundBrush(brush);
                target.DrawText(formatted, new Point());
            });
        }

        var breaks = StringInfo.ParseCombiningCharacters(display);
        var count = maxWidth == 0 ? breaks.Length : Math.Min(breaks.Length, (int)Math.Max(1, Math.Floor(maxWidth / fontSize)));
        var glyphs = new FormattedText[count];
        for (var i = 0; i < count; i++)
        {
            var end = i + 1 < breaks.Length ? breaks[i + 1] : display.Length;
            glyphs[i] = CreateText(i == count - 1 && count < breaks.Length ? "…" : display[breaks[i]..end], fontSize, dpi);
        }
        var height = fontSize * 1.12;
        return new LineGlyphs(count * fontSize, height, 0, 0, (target, brush) =>
        {
            for (var i = 0; i < glyphs.Length; i++)
            {
                var glyph = glyphs[i];
                glyph.SetForegroundBrush(brush);
                var x = (i + .5) * fontSize;
                var y = height / 2;
                // The column rotates the inline axis, while each grapheme stays upright.
                target.PushTransform(new RotateTransform(-90, x, y));
                target.DrawText(glyph, new Point(x - glyph.Width / 2, y - glyph.Height / 2));
                target.Pop();
            }
        });
    }

    private sealed class LineGlyphs(double width, double height, double inkTop, double inkHeight, Action<DrawingContext, Brush> paint)
    {
        private readonly Dictionary<Color, DrawingGroup> _drawings = [];
        private DrawingBrush? _coverage;
        internal double Width => width;
        internal double Height => height;
        internal double InkTop => inkTop;
        internal double InkHeight => inkHeight;
        internal VisualBrush? Shadow { get; set; }
        internal Rect CoverageBounds => new(-4, -4, Width + 8, Height + 8);

        internal DrawingBrush GetCoverage()
        {
            if (_coverage is not null) return _coverage;
            var bounds = CoverageBounds;
            var coverage = new DrawingBrush(DrawingFor(Colors.Black))
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewbox = bounds,
                Viewport = bounds
            };
            coverage.Freeze();
            return _coverage = coverage;
        }

        internal DrawingGroup DrawingFor(Color color)
        {
            if (_drawings.TryGetValue(color, out var drawing)) return drawing;
            if (_drawings.Count >= 8) _drawings.Clear();
            drawing = new DrawingGroup();
            using (var context = drawing.Open()) paint(context, Solid(color));
            drawing.Freeze();
            return _drawings[color] = drawing;
        }
    }

    private static BlurEffect CreateShadowBlur()
    {
        var effect = new BlurEffect { Radius = 3, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality };
        effect.Freeze();
        return effect;
    }

    private static VisualBrush CreateShadowBrush(Rect viewbox, Action<DrawingContext> paint)
    {
        var visual = new DrawingVisual { Effect = ShadowBlur };
        using (var context = visual.RenderOpen()) paint(context);
        return new VisualBrush(visual) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = viewbox, Opacity = .2 };
    }

    private FormattedText CreateText(string text, double fontSize, double dpi) =>
        new(text, CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight, _typeface, fontSize, Brushes.White, dpi);

    private void DrawSpectrum(DrawingContext dc, double now, double shift, double opacity, bool playing)
    {
        var width = _panelRect.Width;
        var available = Math.Min(_metrics.SpectrumWidth, width - _metrics.LyricsPaneLeftPadding - _metrics.LyricsPaneRightPadding);
        if (available <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var requested = _bars.Count > 0 ? Math.Clamp(_bars.Count, 8, 32) : _tuning.BarCount;
        var (count, barWidth, gap) = FitSpectrum(available, _metrics.SpectrumBarWidth, _metrics.SpectrumGap, dpi, requested);
        if (_barLevels.Length != count) _barLevels = new double[count];
        var sample = _settings.ForegroundColorMode == ForegroundColorMode.Background && !_sampleRegion.IsEmpty;
        var inline = Aligned(_metrics.LyricsPaneLeftPadding,
            Math.Max(0, width - _metrics.LyricsPaneLeftPadding - _metrics.LyricsPaneRightPadding),
            count * (barWidth + gap) - gap);
        var frames = Math.Clamp((_lastRender == 0 ? 16.67 : now - _lastRender) / 16.67, .5, 2.4);
        var scale = _metrics.ScalePercent / 100;
        var color = Solid(ForegroundColorPolicy.CreatePrimaryColor(Foreground()));
        for (var i = 0; i < count; i++)
        {
            double size;
            var barOpacity = _tuning.BarOpacity;
            if (playing && _bars.Count == 0 && SystemParameters.ClientAreaAnimation)
            {
                var ordinal = i + 1;
                var duration = ordinal % 5 == 0 ? 1280 : ordinal % 4 == 0 ? 1540 : ordinal % 3 == 0 ? 1160 : 1380;
                barOpacity = ordinal % 4 == 0 ? .82 : ordinal % 3 == 0 ? .62 : .72;
                var phase = ((now + i * 83) % duration) / duration;
                var peak = _metrics.SpectrumHighHeight;
                var middle = _metrics.SpectrumMiddleHeight * .86;
                var low = _metrics.SpectrumLowHeight * .72;
                size = phase <= .42 ? Lerp(low, peak, EasePulse(phase / .42)) :
                    phase <= .68 ? Lerp(peak, middle, EasePulse((phase - .42) / .26)) :
                    Lerp(middle, low, EasePulse((phase - .68) / .32));
            }
            else
            {
                double level = 0;
                if (playing && _bars.Count > 0)
                {
                    var begin = i * _bars.Count / count;
                    var end = Math.Min(_bars.Count, Math.Max(begin + 1, (i + 1) * _bars.Count / count));
                    for (var j = begin; j < end; j++) level = Math.Max(level, _bars[j]);
                }
                var current = _barLevels[i];
                var smoothing = level > current ? _tuning.FrontendRise : _tuning.FrontendFall;
                var next = Lerp(current, Unit(level), 1 - Math.Pow(1 - smoothing, frames));
                _barLevels[i] = Math.Abs(next - level) < .002 ? level : next;
                size = Math.Max(1, Math.Round((_tuning.MinBarHeight + next * _tuning.BarHeightRange) * scale));
            }
            var offset = inline + i * (barWidth + gap);
            var bar = new Rect(_panelRect.X + offset, _panelRect.Y + (_panelRect.Height - size) / 2 + shift, barWidth, size);
            dc.PushOpacity(Unit(opacity * .92 * barOpacity));
            if (_settings.ShowTextShadow && !SystemParameters.HighContrast)
            {
                if (_barShadows.Count > 64) _barShadows.Clear();
                var shadowHeight = Math.Max(1, Math.Round(size * dpi)) / dpi;
                var shadowBounds = new Rect(-4, -4, barWidth + 8, shadowHeight + 8);
                var key = (barWidth, shadowHeight);
                if (!_barShadows.TryGetValue(key, out var shadow))
                    _barShadows[key] = shadow = CreateShadowBrush(shadowBounds, context => context.DrawRoundedRectangle(
                        Brushes.Black, null, new Rect(0, 0, barWidth, shadowHeight), barWidth / 2, barWidth / 2));
                shadowBounds.Offset(bar.X, bar.Y + (size - shadowHeight) / 2 + 1);
                dc.DrawRectangle(shadow, null, shadowBounds);
            }
            dc.DrawRoundedRectangle(color, null, bar, barWidth / 2, barWidth / 2);
            dc.Pop();
            if (sample)
            {
                var column = Rect.Intersect(new Rect(bar.X, _sampleRegion.Y, bar.Width, _sampleRegion.Height), _sampleRegion);
                if (!column.IsEmpty) _sampleInk.Add(column);
                if (i == 0)
                {
                    var box = Rect.Intersect(new Rect(_panelRect.X + Aligned(_metrics.LyricsPaneLeftPadding,
                        _sampleRegion.Width, available), _panelRect.Y + (_panelRect.Height - _metrics.SpectrumHeight) / 2,
                        available, _metrics.SpectrumHeight), _sampleRegion);
                    if (!box.IsEmpty) _sampleText.Add(new LyricBackgroundText(box, opacity * .92 * barOpacity * color.Color.A / 255d));
                }
            }
        }
    }

    internal static (int Count, double BarWidth, double Gap) FitSpectrum(
        double available, double barWidth, double gap, double dpi, int requested)
    {
        barWidth = barWidth > 0 ? barWidth : 1 / dpi;
        var count = Math.Max(1, Math.Min(requested, (int)Math.Floor((available + gap) / (barWidth + gap))));
        var desired = barWidth * count + gap * (count - 1);
        if (desired <= available) return (count, barWidth, gap);
        var fittedWidth = Math.Max(1 / dpi, Math.Floor(barWidth * available / desired * dpi) / dpi);
        var fittedGap = count > 1
            ? Math.Floor(Math.Min(gap, Math.Max(0, available - fittedWidth * count) / (count - 1)) * dpi) / dpi : 0;
        return (count, fittedWidth, fittedGap);
    }

    private static double EasePulse(double progress) => progress * progress * (3 - 2 * progress);

    private double Aligned(double start, double width, double content) => _settings.LyricsTextAlignment switch
    {
        LyricsTextAlignment.Right => start + width - content,
        LyricsTextAlignment.Center => start + (width - content) / 2,
        _ => start
    };

    private void UpdateForeground()
    {
        var source = (_floatingLight ?? _useDark) is { } dark ? ForegroundColorPolicy.GetPresetColor(dark) :
            ForegroundColorPolicy.GetRenderColor(_settings);
        Color next;
        try { next = (Color)ColorConverter.ConvertFromString(source); }
        catch (FormatException) { next = Colors.White; }
        if (_hasRenderColor && next == _colorTarget) return;
        _colorBefore = _hasRenderColor && SystemParameters.ClientAreaAnimation ? Foreground() : next;
        _colorTarget = next;
        _colorChangeAt = Now;
        _hasRenderColor = true;
        Refresh();
    }

    private Color Foreground()
    {
        if (SystemParameters.HighContrast) return SystemColors.WindowTextColor;
        if (_colorBefore == _colorTarget) return _colorTarget;
        var t = Cubic((Now - _colorChangeAt) / 280, .25, .1, .25);
        return Color.FromArgb(
            (byte)Math.Round(Lerp(_colorBefore.A, _colorTarget.A, t)),
            (byte)Math.Round(Lerp(_colorBefore.R, _colorTarget.R, t)),
            (byte)Math.Round(Lerp(_colorBefore.G, _colorTarget.G, t)),
            (byte)Math.Round(Lerp(_colorBefore.B, _colorTarget.B, t)));
    }

    private static SolidColorBrush Solid(Color color) => new(color);

    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)
    {
        return TriggerArea(hitTestParameters.HitPoint) is null ? null : new PointHitTestResult(this, hitTestParameters.HitPoint);
    }

    private ControlPanelTriggerArea? TriggerArea(Point point)
    {
        if (_phase != LyricsRegionVisibilityPhase.Visible) return null;
        if (_coverRect.Contains(point) && IsTriggerEnabled(ControlPanelTriggerArea.Cover)) return ControlPanelTriggerArea.Cover;
        if (_panelRect.Contains(point) && IsTriggerEnabled(ControlPanelTriggerArea.Lyrics)) return ControlPanelTriggerArea.Lyrics;
        return null;
    }

    private bool IsTriggerEnabled(ControlPanelTriggerArea area) => _settings.UseFloatingWindow
        ? UsesFloatingCoverControls && _settings.ShowCover && area == ControlPanelTriggerArea.Cover
        : _settings.CanTriggerControlPanel(area, ControlPanelActivation.Keyboard);

    private ControlPanelTriggerArea? FirstKeyboardArea() => IsTriggerEnabled(ControlPanelTriggerArea.Cover) ? ControlPanelTriggerArea.Cover :
        IsTriggerEnabled(ControlPanelTriggerArea.Lyrics) ? ControlPanelTriggerArea.Lyrics : null;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var area = TriggerArea(e.GetPosition(this));
        if (area == _hoverArea) return;
        ClearHover();
        if (area is { } target)
        {
            _hoverArea = area;
            var hoverTrigger = _settings.CanTriggerControlPanel(target, ControlPanelActivation.Hover);
            _hovered = hoverTrigger || target == ControlPanelTriggerArea.Cover;
            if (hoverTrigger) _hover.Start();
            UpdateMask();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _pressedArea = null;
        ClearHover();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var down = _pressedArea;
        _pressedArea = null;
        if (TriggerArea(e.GetPosition(this)) is not { } area || down != area) return;
        e.Handled = Trigger(area, ControlPanelActivation.Click);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var area = TriggerArea(e.GetPosition(this));
        if (area is { } target && !_settings.UseFloatingWindow)
        {
            _pointerFocus = true;
            _keyboardArea = target;
            Focus();
            UpdateMask();
            InvalidateVisual();
        }
        else if (area.HasValue && IsKeyboardFocused) Keyboard.ClearFocus();
        _pressedArea = area;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        _keyboardArea ??= FirstKeyboardArea();
        UpdateMask();
        Refresh();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        _keyboardArea = null;
        _keyboardPressedArea = null;
        _pointerFocus = false;
        _pressedArea = null;
        ClearHover();
        Refresh();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.IsRepeat) return;
        if (_pointerFocus && e.Key is Key.Tab or Key.Enter or Key.Space)
        {
            _pointerFocus = false;
            UpdateMask();
            Refresh();
        }
        if (e.Key == Key.Tab && IsTriggerEnabled(ControlPanelTriggerArea.Cover) && IsTriggerEnabled(ControlPanelTriggerArea.Lyrics))
        {
            var reverse = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if ((!reverse && _keyboardArea == ControlPanelTriggerArea.Cover) ||
                (reverse && _keyboardArea == ControlPanelTriggerArea.Lyrics))
            {
                _keyboardArea = reverse ? ControlPanelTriggerArea.Cover : ControlPanelTriggerArea.Lyrics;
                UpdateMask();
                Refresh();
                e.Handled = true;
            }
        }
        else if (e.Key is Key.Enter or Key.Space && (_keyboardArea ?? FirstKeyboardArea()) is { } area)
        {
            if (e.Key == Key.Space && area == ControlPanelTriggerArea.Cover)
            {
                _keyboardPressedArea = area;
                e.Handled = true;
            }
            else e.Handled = Trigger(area, KeyboardActivation(area));
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key != Key.Space) return;
        var area = _keyboardPressedArea;
        _keyboardPressedArea = null;
        if (area is { } target && target == _keyboardArea)
            e.Handled = Trigger(target, KeyboardActivation(target));
    }

    private ControlPanelActivation KeyboardActivation(ControlPanelTriggerArea area) => _settings.UseFloatingWindow ||
        (area == ControlPanelTriggerArea.Cover && _settings.ControlPanelTriggerMethod == ControlPanelTriggerMethod.Click)
        ? ControlPanelActivation.Click : ControlPanelActivation.Keyboard;

    private void OnHoverTick(object? sender, EventArgs e)
    {
        _hover.Stop();
        if (_hoverArea is { } area && TriggerArea(Mouse.GetPosition(this)) == area)
            Trigger(area, ControlPanelActivation.Hover);
    }

    private bool Trigger(ControlPanelTriggerArea area, ControlPanelActivation activation)
    {
        if (!IsTriggerEnabled(area) || !_settings.CanTriggerControlPanel(area, activation) ||
            _phase != LyricsRegionVisibilityPhase.Visible) return false;
        var bounds = TriggerScreenBounds(area);
        if (bounds.IsEmpty) return false;
        PanelTriggered?.Invoke(bounds, area, activation);
        return true;
    }

    private Rect TriggerScreenBounds(ControlPanelTriggerArea area)
    {
        var bounds = area == ControlPanelTriggerArea.Cover ? _coverRect : _panelRect;
        bounds.Intersect(new Rect(RenderSize));
        return bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0 || PresentationSource.FromVisual(this) is null
            ? Rect.Empty : new Rect(PointToScreen(bounds.TopLeft), PointToScreen(bounds.BottomRight));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SurfacePeer(this);

    private sealed class SurfacePeer(NativeLyricsSurface surface) : FrameworkElementAutomationPeer(surface)
    {
        private readonly TriggerPeer _cover = new(surface, ControlPanelTriggerArea.Cover);
        private readonly TriggerPeer _lyrics = new(surface, ControlPanelTriggerArea.Lyrics);

        protected override List<AutomationPeer> GetChildrenCore()
        {
            List<AutomationPeer> children = [];
            if (surface.IsTriggerEnabled(ControlPanelTriggerArea.Cover)) children.Add(_cover);
            if (surface.IsTriggerEnabled(ControlPanelTriggerArea.Lyrics)) children.Add(_lyrics);
            return children;
        }

        internal void NotifyLockChanged(bool wasLocked, bool locked)
        {
            if (!surface.UsesFloatingCoverControls || !ListenerExists(AutomationEvents.PropertyChanged)) return;
            _cover.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty,
                wasLocked ? ToggleState.On : ToggleState.Off, locked ? ToggleState.On : ToggleState.Off);
            _cover.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty,
                Text.T(wasLocked ? "UI_UnlockFloatingWindow" : "UI_LockFloatingWindow"), _cover.GetName());
        }

        internal void NotifyPanelChanged(bool open)
        {
            if (surface.UsesFloatingCoverControls || !ListenerExists(AutomationEvents.PropertyChanged)) return;
            var from = open ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded;
            var to = open ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
            foreach (var child in GetChildrenCore())
                child.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, from, to);
        }
    }

    private sealed class TriggerPeer(NativeLyricsSurface surface, ControlPanelTriggerArea area) :
        FrameworkElementAutomationPeer(surface), IInvokeProvider, IToggleProvider, IExpandCollapseProvider
    {
        private bool Floating => area == ControlPanelTriggerArea.Cover && surface.UsesFloatingCoverControls;

        protected override string GetNameCore() => Floating
            ? Text.T(surface._locked ? "UI_UnlockFloatingWindow" : "UI_LockFloatingWindow")
            : Text.T("UI_ExpandPlaybackControls");
        protected override string GetClassNameCore() => "Button";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override bool IsEnabledCore() => surface._phase == LyricsRegionVisibilityPhase.Visible && surface.IsTriggerEnabled(area);
        protected override bool IsKeyboardFocusableCore() => IsEnabledCore();
        protected override bool HasKeyboardFocusCore() => surface.IsKeyboardFocused && surface._keyboardArea == area;
        protected override Rect GetBoundingRectangleCore() => surface.TriggerScreenBounds(area);
        protected override bool IsOffscreenCore() => !surface.IsVisible || !IsEnabledCore() || GetBoundingRectangleCore().IsEmpty;
        protected override List<AutomationPeer>? GetChildrenCore() => null;

        protected override void SetFocusCore()
        {
            if (!IsEnabledCore()) throw new ElementNotEnabledException();
            surface._pointerFocus = false;
            surface._keyboardArea = area;
            surface.Focus();
            surface.UpdateMask();
            surface.Refresh();
        }

        public override object? GetPattern(PatternInterface pattern) => pattern switch
        {
            PatternInterface.Invoke => this,
            PatternInterface.Toggle when Floating => this,
            PatternInterface.ExpandCollapse when !Floating => this,
            _ => null
        };

        public void Invoke() => Activate();
        public void Toggle() => Activate();
        public ToggleState ToggleState => surface._locked ? ToggleState.On : ToggleState.Off;
        public ExpandCollapseState ExpandCollapseState => surface._panelOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
        public void Expand() => Activate(panelOpen: true);
        public void Collapse() => Activate(panelOpen: false);

        private void Activate(bool? panelOpen = null)
        {
            if (!IsEnabledCore()) throw new ElementNotEnabledException();
            surface.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (panelOpen is null || panelOpen != surface._panelOpen)
                    surface.Trigger(area, surface.KeyboardActivation(area));
            }));
        }
    }

    private void ClearHover()
    {
        _hover.Stop();
        _hoverArea = null;
        _hovered = false;
        UpdateMask();
    }

    public void Dispose()
    {
        _disposed = true;
        _hover.Stop();
        _hover.Tick -= OnHoverTick;
        IsVisibleChanged -= OnVisibilityChanged;
        StopRendering();
    }

    private sealed record Cover(string? Uri, string? Icon, string? Identity);
    private sealed record Art(ImageSource? Image, bool IsIcon, string? Uri);
}
