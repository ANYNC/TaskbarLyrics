using System.Windows;
using System.Windows.Media;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;

namespace TaskbarLyrics.App;

public partial class MainWindow
{
    private FloatingLyricsPanelController? _floatingControls;
    internal event Action<FloatingWindowSize, Window, Rect>? FloatingSizePreviewRequested;
    internal event Action<FloatingWindowSize>? FloatingSizeCommitted;

    private bool FloatingControlsLight => (_primaryTextColor.R + _primaryTextColor.G + _primaryTextColor.B) / 3 < 128;

    private void InitializeFloatingControls()
    {
        _floatingControls = new FloatingLyricsPanelController(Dispatcher, CreateFloatingControls,
            hasPlayerExtensions: () => _playerExtensions.State.IsVisible,
            createExtensions: CreateFloatingExtensions);
        _floatingControls.Register(this, () => PlacementDisplay, () => _isLyricsContentVisible && _isWebDocumentReady && _regionVisibility.IsInteractive,
            SetFloatingControlSurface, _floatingPlacement, RefreshAfterFloatingDrag,
            () => NativeWindowInteraction.GetScreenBounds(CoverHitSurface), SetFloatingLockState, _regionVisibility, _backgroundSampler);
        _floatingControls.RegisterSizeAdjustment(this, () => FloatingWindowSize.FromSettings(_currentSettings),
            (size, anchor) => FloatingSizePreviewRequested?.Invoke(size, this, anchor), size =>
            {
                _floatingPlacement.RememberCurrentPosition();
                FloatingSizeCommitted?.Invoke(size);
            },
            scale => LyricsLayoutMetrics.GetMinimumFloatingScalePercent(_currentSettings, scale));
    }

    internal void RegisterFloatingLyricsHost(LyricsMirrorWindow mirror)
    {
        _floatingControls?.Register(mirror, () => mirror.DisplayMonitor, () => mirror.IsContentVisible,
            (open, above) => mirror.SetFloatingControlSurface(open, mirror.BackgroundSampler.HeldDarkText ?? FloatingControlsLight),
            mirror.FloatingPlacement, mirror.RefreshAfterFloatingDrag, mirror.GetCoverBounds, mirror.SetFloatingLockState, mirror.RegionVisibility, mirror.BackgroundSampler);
        _floatingControls?.RegisterSizeAdjustment(mirror, mirror.GetFloatingSize,
            (size, anchor) => FloatingSizePreviewRequested?.Invoke(size, mirror, anchor), size =>
            {
                mirror.RememberFloatingPosition();
                FloatingSizeCommitted?.Invoke(size);
            },
            scale => LyricsLayoutMetrics.GetMinimumFloatingScalePercent(_currentSettings, scale));
    }

    internal void ResetFloatingPositions()
    {
        CloseControlPanel();
        _floatingControls?.ResetLocks();
        _floatingPlacement.ResetPositions();
    }

    internal void CancelFloatingSizeAdjustment()
    {
        if (_floatingControls?.IsAdjustingSize == true) _floatingControls.Close(immediate: true);
    }

    private void SetFloatingLockState(bool locked, bool hovered)
    {
        if (_isWebDocumentReady && Volatile.Read(ref _isDisposed) == 0)
            TaskObserver.Observe(ExecuteWebScriptAsync(LyricsWebViewScriptFactory.SetFloatingLockState(locked, hovered)), "floating lyric lock state");
    }

    private void RefreshAfterFloatingDrag()
    {
        ApplyDisplayLayoutRefresh();
        if (_currentSettings.GetForegroundColorMode() == ForegroundColorMode.Background &&
            _isWebDocumentReady && Volatile.Read(ref _isDisposed) == 0)
        {
            TaskObserver.Observe(ExecuteWebScriptAsync(LyricsStyleScriptFactory.RequestLyricBackgroundSample()),
                "refresh background sample after moving lyrics");
        }
    }

    private FloatingLyricsControlWindow CreateFloatingControls()
    {
        var panel = new FloatingLyricsControlWindow(
            action => TaskObserver.Observe(ExecuteMediaHotkeyAsync(action, CancellationToken.None), "floating control action"),
            position => TaskObserver.Observe(_mediaPlaybackController.SeekToAsync(position, CancellationToken.None), "floating control seek"));
        panel.Dismissed += (_, _) => _floatingControls?.Close();
        UpdateFloatingControls(panel);
        return panel;
    }

    private FloatingPlayerExtensionsWindow CreateFloatingExtensions()
    {
        var rail = new FloatingPlayerExtensionsWindow(_playerExtensions);
        rail.OpenPlayerSettings = _openPlayerSettings;
        rail.Dismissed += (_, _) => _floatingControls?.Close();
        return rail;
    }

    private void UpdateFloatingControls(FloatingLyricsControlWindow? panel)
    {
        panel?.Update(_currentTrack, _isCurrentPlaybackPlaying, _currentPlaybackPosition, _canSeek,
            _currentTrack is null ? default : PlayerSourceBadgeResolver.Resolve(_currentTrack.SourceApp, _currentSettings));
    }

    private void SetFloatingControlSurface(bool open, bool above)
    {
        if (Volatile.Read(ref _isDisposed) != 0) return;
        RootBorder.Background = _currentSettings.UseFloatingWindow
            ? new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) : Brushes.Transparent;
        RootBorder.CornerRadius = new CornerRadius(8);
        if (_isWebDocumentReady) TaskObserver.Observe(ExecuteWebScriptAsync(
            LyricsWebViewScriptFactory.SetFloatingControlSurface(open, _backgroundSampler.HeldDarkText ?? FloatingControlsLight)),
            "floating lyric surface");
        SetPrimaryControlPanelOpen(open);
    }
}
