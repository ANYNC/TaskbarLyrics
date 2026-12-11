(() => {
  const textAlignments = new Set(["Left", "Center", "Right"]);
  const panelMaterialDefaults = Object.freeze({
    embeddedPanelBrightness: 0.25,
    embeddedPanelTintOpacity: 0.55,
    embeddedPanelBlurAmount: 32,
    floatingPanelBrightness: 0.25,
    floatingPanelTintOpacity: 0.55,
    floatingPanelBlurAmount: 32
  });

  function normalizeLyricsTextAlignment(value) {
    return textAlignments.has(value) ? value : "Left";
  }

  function normalizeControlPanelTriggers(state) {
    state.controlPanelTriggerMethod = state.controlPanelTriggerMethod === "Click" ? "Click" : "Hover";
    state.controlPanelTriggerCover = state.controlPanelTriggerCover !== false;
    state.controlPanelTriggerLyrics = state.controlPanelTriggerLyrics !== false;
    if (!state.controlPanelTriggerLyrics && (!state.controlPanelTriggerCover || state.showCover === false)) {
      if (state.showCover === false) state.controlPanelTriggerLyrics = true;
      else state.controlPanelTriggerCover = true;
    }
    return state;
  }

  window.taskbarLyricsSettingsState = {
    panelMaterialDefaults,
    normalizeControlPanelTriggers,
    create(nextState, previousState, foregroundColor, floatingForegroundColor = foregroundColor) {
      return normalizeControlPanelTriggers({
        ...nextState,
        floatingWindowLayer: ["Desktop", "Window", "Fullscreen"].includes(nextState?.floatingWindowLayer)
          ? nextState.floatingWindowLayer : nextState?.forceAlwaysOnTop === false ? "Window" : "Fullscreen",
        floatingWindowWidth: nextState?.floatingWindowWidth ?? nextState?.windowWidth ?? 420,
        enableFloatingControlPanel: nextState?.enableFloatingControlPanel ?? nextState?.enableControlPanel ?? true,
        showPlayerExtensions: nextState?.showPlayerExtensions !== false,
        showFloatingPlayerExtensions: nextState?.showFloatingPlayerExtensions ?? nextState?.showPlayerExtensions ?? true,
        showFloatingBackground: nextState?.showFloatingBackground === true,
        floatingLyricsLayoutScalePercent: nextState?.floatingLyricsLayoutScalePercent ?? nextState?.lyricsLayoutScalePercent ?? 100,
        floatingFontFamily: nextState?.floatingFontFamily ?? nextState?.fontFamily ?? "Source Han Sans SC",
        floatingFontWeight: nextState?.floatingFontWeight ?? nextState?.fontWeight ?? "Bold",
        floatingForegroundColorMode: nextState?.floatingForegroundColorMode ?? nextState?.foregroundColorMode ?? "Background",
        floatingForegroundColor: floatingForegroundColor ?? foregroundColor,
        floatingShowTextShadow: nextState?.floatingShowTextShadow !== undefined
          ? nextState.floatingShowTextShadow === true
          : nextState?.showTextShadow === true,
        lyricsTextAlignment: normalizeLyricsTextAlignment(nextState?.lyricsTextAlignment),
        singleLineLyrics: nextState?.singleLineLyrics === true,
        showLyricSearchStatus: nextState?.showLyricSearchStatus !== false,
        lyricMatchScoreThreshold: Number.isFinite(Number(nextState?.lyricMatchScoreThreshold))
          ? Math.min(95, Math.max(30, Math.round(Number(nextState.lyricMatchScoreThreshold))))
          : 80,
        lyricMatchPreferredScoreThreshold: (() => {
          const admit = Number.isFinite(Number(nextState?.lyricMatchScoreThreshold))
            ? Math.min(95, Math.max(30, Math.round(Number(nextState.lyricMatchScoreThreshold))))
            : 80;
          const rawPref = Number.isFinite(Number(nextState?.lyricMatchPreferredScoreThreshold))
            ? Math.min(100, Math.max(30, Math.round(Number(nextState.lyricMatchPreferredScoreThreshold))))
            : 95;
          return Math.max(admit, rawPref);
        })(),
        taskbarAvoidanceEnabled: nextState?.taskbarAvoidanceEnabled !== false,
        coverPosition: nextState?.coverPosition === "Right" ? "Right" : "Left",
        embeddedPanelBrightness: Number.isFinite(Number(nextState?.embeddedPanelBrightness)) ? Math.min(1, Math.max(0, Number(nextState.embeddedPanelBrightness))) : panelMaterialDefaults.embeddedPanelBrightness,
        embeddedPanelTintOpacity: Number.isFinite(Number(nextState?.embeddedPanelTintOpacity)) ? Math.min(1, Math.max(0, Number(nextState.embeddedPanelTintOpacity))) : panelMaterialDefaults.embeddedPanelTintOpacity,
        embeddedPanelBlurAmount: Number.isFinite(Number(nextState?.embeddedPanelBlurAmount)) ? Math.min(64, Math.max(0, Number(nextState.embeddedPanelBlurAmount))) : panelMaterialDefaults.embeddedPanelBlurAmount,
        floatingPanelBrightness: Number.isFinite(Number(nextState?.floatingPanelBrightness)) ? Math.min(1, Math.max(0, Number(nextState.floatingPanelBrightness))) : panelMaterialDefaults.floatingPanelBrightness,
        floatingPanelTintOpacity: Number.isFinite(Number(nextState?.floatingPanelTintOpacity)) ? Math.min(1, Math.max(0, Number(nextState.floatingPanelTintOpacity))) : panelMaterialDefaults.floatingPanelTintOpacity,
        floatingPanelBlurAmount: Number.isFinite(Number(nextState?.floatingPanelBlurAmount)) ? Math.min(64, Math.max(0, Number(nextState.floatingPanelBlurAmount))) : panelMaterialDefaults.floatingPanelBlurAmount,
        page: previousState?.page ?? "sources",
        foregroundColor,
        trackOffsetSourceFilter: previousState?.trackOffsetSourceFilter ?? "All",
        trackOffsetSort: previousState?.trackOffsetSort ?? "updated"
      });
    }
  };
})();
