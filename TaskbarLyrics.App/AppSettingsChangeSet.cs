namespace TaskbarLyrics.App;

internal readonly record struct AppSettingsChangeSet(
    bool IsInitialApplication,
    bool PlayerRecognitionChanged,
    bool LocalMediaLibraryChanged,
    bool LyricSyncServiceChanged,
    bool WordScanningChanged,
    bool TranslationDisplayChanged,
    bool SearchStatusDisplayChanged,
    bool AutoHideWhenNoPlaybackChanged,
    bool SpectrumDisplayChanged,
    bool VisualStyleChanged,
    bool LyricsLayoutChanged,
    bool WindowLayoutChanged,
    bool TaskbarEmbeddingChanged,
    bool GlobalMediaHotkeysChanged)
{
    public bool RequiresLyricsWindowApply =>
        IsInitialApplication ||
        PlayerRecognitionChanged ||
        LocalMediaLibraryChanged ||
        LyricSyncServiceChanged ||
        WordScanningChanged ||
        TranslationDisplayChanged ||
        SearchStatusDisplayChanged ||
        AutoHideWhenNoPlaybackChanged ||
        SpectrumDisplayChanged ||
        VisualStyleChanged ||
        LyricsLayoutChanged ||
        WindowLayoutChanged ||
        TaskbarEmbeddingChanged;

    public static AppSettingsChangeSet Create(
        AppSettings current,
        AppSettings next,
        bool isInitialApplication = false)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(next);

        var playerRecognitionChanged = isInitialApplication ||
            current.EnableNetease != next.EnableNetease ||
            current.EnableQQMusic != next.EnableQQMusic ||
            current.EnableKugou != next.EnableKugou ||
            current.EnableSpotify != next.EnableSpotify ||
            current.EnableAppleMusic != next.EnableAppleMusic ||
            current.EnableSodaMusic != next.EnableSodaMusic ||
            current.EnableFoobar2000 != next.EnableFoobar2000 ||
            current.EnableBrowser != next.EnableBrowser ||
            !current.CustomPlayerSources.SequenceEqual(next.CustomPlayerSources) ||
            !AreSameStrings(current.SourceRecognitionOrder, next.SourceRecognitionOrder);

        var localMediaLibraryChanged = isInitialApplication ||
            current.EnableLocalLyrics != next.EnableLocalLyrics ||
            !AreSameStrings(current.LocalMusicFolders, next.LocalMusicFolders);

        var lyricSyncServiceChanged = isInitialApplication ||
            localMediaLibraryChanged ||
            current.GetLyricMatchScoreThreshold() != next.GetLyricMatchScoreThreshold() ||
            current.GetLyricMatchPreferredScoreThreshold() != next.GetLyricMatchPreferredScoreThreshold() ||
            !AreSamePlayerSourceSettings(current.PlayerSources, next.PlayerSources);

        var wordScanningChanged = isInitialApplication ||
            current.EnableWordScanning != next.EnableWordScanning;

        var translationDisplayChanged = isInitialApplication ||
            current.ShowLyricTranslation != next.ShowLyricTranslation;

        var searchStatusDisplayChanged = isInitialApplication ||
            current.ShowLyricSearchStatus != next.ShowLyricSearchStatus ||
            !Equals(current.LyricsFallback, next.LyricsFallback);

        var autoHideWhenNoPlaybackChanged = isInitialApplication ||
            current.AutoHideWhenNoPlayback != next.AutoHideWhenNoPlayback;

        var spectrumDisplayChanged = isInitialApplication ||
            current.SpectrumDisplayMode != next.SpectrumDisplayMode ||
            current.SpectrumAudioAccessGranted != next.SpectrumAudioAccessGranted ||
            !Equals(current.LyricsFallback, next.LyricsFallback);

        var visualStyleChanged = isInitialApplication ||
            current.SingleLineLyrics != next.SingleLineLyrics ||
            current.UseFloatingWindow != next.UseFloatingWindow ||
            current.FontSize != next.FontSize ||
            current.ShowCover != next.ShowCover ||
            current.GetEnableControlPanel() != next.GetEnableControlPanel() ||
            AppCompositionRoot.BuiltInPlayerExtensions.SettingsChanged(current, next) ||
            (!next.UseFloatingWindow && (current.ControlPanelTriggerMethod != next.ControlPanelTriggerMethod ||
                current.ControlPanelTriggerCover != next.ControlPanelTriggerCover ||
                current.ControlPanelTriggerLyrics != next.ControlPanelTriggerLyrics ||
                current.EmbeddedPanelBrightness != next.EmbeddedPanelBrightness ||
                current.EmbeddedPanelTintOpacity != next.EmbeddedPanelTintOpacity ||
                current.EmbeddedPanelBlurAmount != next.EmbeddedPanelBlurAmount)) ||
            (next.UseFloatingWindow && (current.ShowFloatingBackground != next.ShowFloatingBackground ||
                current.FloatingPanelBrightness != next.FloatingPanelBrightness ||
                current.FloatingPanelTintOpacity != next.FloatingPanelTintOpacity ||
                current.FloatingPanelBlurAmount != next.FloatingPanelBlurAmount)) ||
            current.CoverPosition != next.CoverPosition ||
            current.CoverSize != next.CoverSize ||
            current.CoverGap != next.CoverGap ||
            current.CoverCornerRadius != next.CoverCornerRadius ||
            current.GetLyricsLayoutScalePercent() != next.GetLyricsLayoutScalePercent() ||
            !string.Equals(current.GetFontFamily(), next.GetFontFamily(), StringComparison.Ordinal) ||
            !string.Equals(current.GetFontWeight(), next.GetFontWeight(), StringComparison.Ordinal) ||
            current.GetForegroundColorMode() != next.GetForegroundColorMode() ||
            !string.Equals(current.GetForegroundColor(), next.GetForegroundColor(), StringComparison.Ordinal) ||
            (!next.UseFloatingWindow && (current.ShowBackground != next.ShowBackground ||
                current.BackgroundOpacity != next.BackgroundOpacity || current.ShowBorder != next.ShowBorder)) ||
            current.GetShowTextShadow() != next.GetShowTextShadow() ||
            current.LyricsTextAlignment != next.LyricsTextAlignment ||
            !Equals(current.LyricRollEasing.Normalized(), next.LyricRollEasing.Normalized()) ||
            current.LyricRollDurationMs != next.LyricRollDurationMs ||
            !Equals(current.SingleLineRollEasing.Normalized(), next.SingleLineRollEasing.Normalized()) ||
            current.SingleLineRollDurationMs != next.SingleLineRollDurationMs ||
            !Equals(current.TranslationRollEasing.Normalized(), next.TranslationRollEasing.Normalized()) ||
            current.TranslationRollDurationMs != next.TranslationRollDurationMs;

        var lyricsLayoutChanged = isInitialApplication ||
            current.UseFloatingWindow != next.UseFloatingWindow ||
            current.SingleLineLyrics != next.SingleLineLyrics ||
            current.FontSize != next.FontSize ||
            current.ShowCover != next.ShowCover ||
            current.CoverPosition != next.CoverPosition ||
            current.CoverSize != next.CoverSize ||
            current.CoverGap != next.CoverGap ||
            current.CoverCornerRadius != next.CoverCornerRadius ||
            current.GetLyricsLayoutScalePercent() != next.GetLyricsLayoutScalePercent() ||
            (next.UseFloatingWindow && (current.ShowFloatingPlayerExtensions != next.ShowFloatingPlayerExtensions ||
                current.EnableFloatingControlPanel != next.EnableFloatingControlPanel));

        var windowLayoutChanged = isInitialApplication ||
            current.GetWindowWidth() != next.GetWindowWidth() ||
            (!next.UseFloatingWindow && (current.HorizontalAnchor != next.HorizontalAnchor ||
                current.TaskbarAvoidanceEnabled != next.TaskbarAvoidanceEnabled ||
                current.XOffset != next.XOffset || current.YOffset != next.YOffset ||
                current.TaskbarXAnchorPercent != next.TaskbarXAnchorPercent ||
                current.TaskbarYAnchorPercent != next.TaskbarYAnchorPercent)) ||
            (next.UseFloatingWindow && current.FloatingWindowLayer != next.FloatingWindowLayer) ||
            current.UseFloatingWindow != next.UseFloatingWindow ||
            current.LyricsDisplayMode != next.LyricsDisplayMode ||
            !AreSameStrings(current.SelectedDisplayIds, next.SelectedDisplayIds);

        var taskbarEmbeddingChanged = isInitialApplication ||
            current.UseFloatingWindow != next.UseFloatingWindow;

        var globalMediaHotkeysChanged = isInitialApplication ||
            !AreSameGlobalMediaHotkeys(current.GlobalMediaHotkeys, next.GlobalMediaHotkeys);

        return new AppSettingsChangeSet(
            isInitialApplication,
            playerRecognitionChanged,
            localMediaLibraryChanged,
            lyricSyncServiceChanged,
            wordScanningChanged,
            translationDisplayChanged,
            searchStatusDisplayChanged,
            autoHideWhenNoPlaybackChanged,
            spectrumDisplayChanged,
            visualStyleChanged,
            lyricsLayoutChanged,
            windowLayoutChanged,
            taskbarEmbeddingChanged,
            globalMediaHotkeysChanged);
    }

    private static bool AreSameStrings(List<string>? current, List<string>? next)
    {
        if (ReferenceEquals(current, next))
        {
            return true;
        }

        if (current is null || next is null || current.Count != next.Count)
        {
            return false;
        }

        for (var index = 0; index < current.Count; index++)
        {
            if (!string.Equals(current[index], next[index], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AreSamePlayerSourceSettings(
        Dictionary<string, PlayerSourceSettings>? current,
        Dictionary<string, PlayerSourceSettings>? next)
    {
        if (ReferenceEquals(current, next))
        {
            return true;
        }

        if (current is null || next is null || current.Count != next.Count)
        {
            return false;
        }

        foreach (var (source, currentSettings) in current)
        {
            if (!next.TryGetValue(source, out var nextSettings) ||
                currentSettings?.LyricOffsetMilliseconds != nextSettings?.LyricOffsetMilliseconds ||
                currentSettings?.SkipLyricSearch != nextSettings?.SkipLyricSearch ||
                !PlayerSourceSettings.NormalizeLyricProviders(currentSettings?.LyricProviders, source)
                    .SequenceEqual(PlayerSourceSettings.NormalizeLyricProviders(nextSettings?.LyricProviders, source)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AreSameGlobalMediaHotkeys(
        GlobalMediaHotkeySettings? current,
        GlobalMediaHotkeySettings? next)
    {
        var currentSettings = current ?? new GlobalMediaHotkeySettings();
        var nextSettings = next ?? new GlobalMediaHotkeySettings();
        return currentSettings.Enabled == nextSettings.Enabled &&
            string.Equals(currentSettings.TogglePlayPause, nextSettings.TogglePlayPause, StringComparison.Ordinal) &&
            string.Equals(currentSettings.PreviousTrack, nextSettings.PreviousTrack, StringComparison.Ordinal) &&
            string.Equals(currentSettings.NextTrack, nextSettings.NextTrack, StringComparison.Ordinal) &&
            string.Equals(currentSettings.SeekBackward, nextSettings.SeekBackward, StringComparison.Ordinal) &&
            string.Equals(currentSettings.SeekForward, nextSettings.SeekForward, StringComparison.Ordinal) &&
            string.Equals(currentSettings.ToggleLyricsVisibility, nextSettings.ToggleLyricsVisibility, StringComparison.Ordinal) &&
            string.Equals(currentSettings.ToggleTranslation, nextSettings.ToggleTranslation, StringComparison.Ordinal) &&
            string.Equals(currentSettings.ToggleWordScanning, nextSettings.ToggleWordScanning, StringComparison.Ordinal) &&
            string.Equals(currentSettings.ToggleDisplayMode, nextSettings.ToggleDisplayMode, StringComparison.Ordinal) &&
            MediaHotkeyCatalog.Definitions.All(definition =>
                currentSettings.IsActionEnabled(definition.Action) == nextSettings.IsActionEnabled(definition.Action));
    }
}
