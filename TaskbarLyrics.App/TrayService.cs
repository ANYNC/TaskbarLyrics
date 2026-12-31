using System.Drawing;
using System.Windows;

namespace TaskbarLyrics.App;

public readonly record struct TrayToggleState(bool Lyrics, bool Translation, bool WordScanning, bool ControlPanel);

public sealed class TrayService : IDisposable
{
    private readonly Icon _icon;
    private readonly NativeTrayIcon _notifyIcon;
    private TrayMenuWindow? _menuWindow;
    private Action? _notificationClick;

    public TrayService(
        Action toggleLyricsWindow,
        Func<string> getToggleLyricsHotkey,
        Action toggleTranslation,
        Func<string> getToggleTranslationHotkey,
        Action toggleWordScanning,
        Func<string> getToggleWordScanningHotkey,
        Action toggleControlPanel,
        Func<TrayToggleState> getToggleState,
        Action<SpectrumDisplayMode> setSpectrumDisplayMode,
        Func<SpectrumDisplayMode> getSpectrumDisplayMode,
        Action openLyricMatching,
        Action openSettings,
        Action exitApp,
        Action<bool> setUseFloatingWindow,
        Func<bool> getUseFloatingWindow,
        Func<string> getToggleDisplayModeHotkey)
    {
        _icon = AppIconProvider.LoadTrayIcon();
        _notifyIcon = new NativeTrayIcon(_icon, "TaskbarLyrics");

        _notifyIcon.DoubleClicked += toggleLyricsWindow;
        _notifyIcon.BalloonTipClicked += () =>
        {
            var onClick = _notificationClick;
            _notificationClick = null;
            if (onClick is not null) Application.Current.Dispatcher.BeginInvoke(onClick);
        };
        _notifyIcon.RightClicked += invocationPoint =>
        {
            Application.Current.Dispatcher.BeginInvoke(() =>
                ShowMenu(
                    toggleLyricsWindow,
                    getToggleLyricsHotkey(),
                    toggleTranslation,
                    getToggleTranslationHotkey(),
                    toggleWordScanning,
                    getToggleWordScanningHotkey(),
                    toggleControlPanel,
                    getToggleState,
                    setSpectrumDisplayMode,
                    getSpectrumDisplayMode,
                    openLyricMatching,
                    openSettings,
                    exitApp,
                    setUseFloatingWindow,
                    getUseFloatingWindow,
                    getToggleDisplayModeHotkey(),
                    invocationPoint));
        };
    }

    public void Dispose()
    {
        _notifyIcon.Dispose();
        _menuWindow?.Close();
        _icon.Dispose();
    }

    public void ShowNotification(string title, string message, TrayNotificationIcon icon = TrayNotificationIcon.Info,
        Action? onClick = null)
    {
        TryShowNotification(title, message, icon, onClick);
    }

    internal bool TryShowNotification(string title, string message, TrayNotificationIcon icon, Action? onClick)
    {
        if (!_notifyIcon.ShowBalloonTip(title, message, icon)) return false;
        _notificationClick = onClick;
        return true;
    }

    private void ShowMenu(
        Action toggleLyricsWindow,
        string toggleLyricsHotkey,
        Action toggleTranslation,
        string toggleTranslationHotkey,
        Action toggleWordScanning,
        string toggleWordScanningHotkey,
        Action toggleControlPanel,
        Func<TrayToggleState> getToggleState,
        Action<SpectrumDisplayMode> setSpectrumDisplayMode,
        Func<SpectrumDisplayMode> getSpectrumDisplayMode,
        Action openLyricMatching,
        Action openSettings,
        Action exitApp,
        Action<bool> setUseFloatingWindow,
        Func<bool> getUseFloatingWindow,
        string toggleDisplayModeHotkey,
        System.Drawing.Point invocationPoint)
    {
        _menuWindow?.Close();
        var menu = new TrayMenuWindow(
            toggleLyricsWindow,
            toggleLyricsHotkey,
            toggleTranslation,
            toggleTranslationHotkey,
            toggleWordScanning,
            toggleWordScanningHotkey,
            toggleControlPanel,
            getToggleState,
            setSpectrumDisplayMode,
            getSpectrumDisplayMode,
            openLyricMatching,
            openSettings,
            exitApp,
            setUseFloatingWindow,
            getUseFloatingWindow,
            toggleDisplayModeHotkey);
        _menuWindow = menu;
        menu.Closed += (_, _) => _menuWindow = null;
        menu.ShowAt(invocationPoint);
    }
}
