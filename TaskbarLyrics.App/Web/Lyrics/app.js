const layoutEl = document.getElementById("layout");
const lyricsLayerEl = document.getElementById("lyricsLayer");
const spectrumLayerEl = document.getElementById("spectrumLayer");
const viewportEl = document.getElementById("viewport");
const trackEl = document.getElementById("track");
const currentLineEl = document.getElementById("currentLine");
const nextLineEl = document.getElementById("nextLine");
const incomingLineEl = document.getElementById("incomingLine");
const currentLineTextEl = document.getElementById("currentLineText");
const currentLineScanTextEl = document.getElementById("currentLineScanText");
const nextLineTextEl = document.getElementById("nextLineText");
const nextLineScanTextEl = document.getElementById("nextLineScanText");
const incomingLineTextEl = document.getElementById("incomingLineText");
const incomingTranslationPairEl = document.getElementById("incomingTranslationPair");
const incomingTranslationOriginalLineEl = document.getElementById("incomingTranslationOriginalLine");
const incomingTranslationOriginalTextEl = document.getElementById("incomingTranslationOriginalText");
const incomingTranslationOriginalScanTextEl = document.getElementById("incomingTranslationOriginalScanText");
const incomingTranslationLineEl = document.getElementById("incomingTranslationLine");
const incomingTranslationTextEl = document.getElementById("incomingTranslationText");
const coverEl = document.getElementById("cover");
const panelShellEl = document.querySelector(".shell");
const panelCoverGapEl = document.querySelector(".cover-gap");
const panelLyricsEl = document.querySelector(".lyrics-pane");
let panelTriggerMethod = "Hover";
let panelTriggerCover = true;
let panelTriggerLyrics = true;
let panelTriggerEnabled = true;
let showLyricSearchStatus = true;
let fallbackDisplayConfigured = false;
const lyricBackgroundIdleInterval = 900;
const lyricBackgroundConfirmationInterval = 180;
let adaptiveForegroundEnabled = false;
let confirmingLyricBackground = false;
let lyricBackgroundPaused = false;
let adaptiveForegroundTimer = 0;
let receivedAdaptiveForeground = false;
let backgroundTextMetrics = null;
let panelHoverTimer = 0;
const coverImageEl = document.getElementById("coverImage");
const coverImageNextEl = document.getElementById("coverImageNext");
const coverFallbackEl = document.getElementById("coverFallback");
const root = document.documentElement;
const spectrumEl = document.querySelector(".spectrum");
let spectrumBarEls = Array.from(document.querySelectorAll(".spectrum span"));

let displayedCurrent = currentLineTextEl?.textContent || "";
let displayedNext = nextLineTextEl?.textContent || "";
let requestedFontSize = 13;
let currentSize = 13;
let viewportDescenderBufferPx = 2;
let layoutScaleFactor = 1;
let hostPixelsPerDip = 0;
let layoutMetricScale = 1;
const hostPixelMetrics = new Map();
let requestedSpectrumBarWidthPx = 3;
let requestedSpectrumGapPx = 3;
let requestedSpectrumBarCount = spectrumBarEls.length;
let spectrumSourceValues = [];
let rowHeightPx = 14;
let rowGapPx = 1;
let linePitchPx = 15;
let transitionStartTime = 0;
let transitionBaseNextOpacity = 0.72;
let transitionPromotedLine = "";
let transitionPromotedLineIndex = -1;
let transitionWordScanProgress = null;
let transitionUsesTranslationPair = false;
let isPlaybackPlaying = false;
let wordScanFreezeState = null;
let wordScanResumeCatchUpState = null;
let secondaryIsTranslation = false;
let secondaryOpacity = 0.72;
let lastLineProgress = Number.NaN;
let lastCurrentLineIndex = -1;
let lastTrackId = "";
let metricsUpdatePending = false;
const lineScrollElements = new WeakMap();
const horizontalScrollMetrics = new WeakMap();
let transitionDurationMs = 560;
let singleLineTransitionDurationMs = 560;
let translationPairTransitionDurationMs = 600;

function getActiveStandardTransitionDurationMs() {
  return root.classList.contains("single-line")
    ? singleLineTransitionDurationMs
    : transitionDurationMs;
}
const wordScanResumeCatchUpDurationMs = 180;
const currentLineRestOpacity = 0.98;
const leavingLineOpacity = 0;
const coverSwapDelayMs = 180;
const coverSwitchMinVisibleMs = 420;
const horizontalScrollAnchorRatio = 0.65;
const SEARCHING_TEXT = window.taskbarLyricsI18n.t("UI_SearchingForLyrics");
// A regular space is trimmed into the fallback prompt by toDisplayLine.
const BLANK_SEARCH_TEXT = "\u200b";
const LEGACY_SEARCHING_TEXT = window.taskbarLyricsI18n.t("UI_MatchingLyrics");
let trackSwitchSearchTransitionActive = false;
let spectrumExitState = null;
let coverUpdateTimer = 0;
let coverStateTimer = 0;
let coverSwitchStartedAt = 0;
let activeCoverImageEl = coverImageEl;
let standbyCoverImageEl = coverImageNextEl;
let currentCoverUri = "";
let coverGeneration = 0;

// The cover is a panel button, not an image export surface.
for (const eventName of ["dragstart", "copy", "contextmenu"]) {
  coverEl?.addEventListener(eventName, event => event.preventDefault());
}

coverEl?.addEventListener("mousedown", event => {
  if (event.button !== 0 || !root.classList.contains("floating-controls-enabled")) return;
  // The native unlock window restores WebView focus later; do not leave a pointer-focused cover behind.
  event.preventDefault();
  if (document.activeElement === coverEl) coverEl.blur();
});

function getTriggerBounds(element) {
  if (element === panelShellEl) {
    const shellBounds = panelShellEl?.getBoundingClientRect();
    if (shellBounds && shellBounds.width > 0 && shellBounds.height > 0) return shellBounds;
    const rects = [coverEl, panelLyricsEl]
      .map(el => el?.getBoundingClientRect())
      .filter(rect => rect && rect.width > 0 && rect.height > 0);
    if (rects.length > 0) {
      const left = Math.min(...rects.map(rect => rect.x));
      const top = Math.min(...rects.map(rect => rect.y));
      const right = Math.max(...rects.map(rect => rect.x + rect.width));
      const bottom = Math.max(...rects.map(rect => rect.y + rect.height));
      return { x: left, y: top, width: right - left, height: bottom - top };
    }
  }
  return element.getBoundingClientRect();
}

function postPanelTrigger(element, area, activation) {
  if (regionPhase !== "visible") return;
  const bounds = getTriggerBounds(element);
  // Only the visible intersection is an actionable trigger. Keep the V1 host's
  // strict viewport validation, including when fractional CSS pixels cross an edge.
  const x = Math.max(0, bounds.x);
  const y = Math.max(0, bounds.y);
  const width = Math.min(window.innerWidth, bounds.x + bounds.width) - x;
  const height = Math.min(window.innerHeight, bounds.y + bounds.height) - y;
  if (![x, y, width, height].every(Number.isFinite) || width <= 0 || height <= 0) return;
  const payload = {
    x, y, width, height,
    viewportWidth: window.innerWidth,
    viewportHeight: window.innerHeight
  };
  // Keep the existing cover message for default activation and floating lock/unlock.
  if (area === "Cover" && activation === "Click") window.taskbarLyricsBridge?.post("coverClick", payload);
  else window.taskbarLyricsBridge?.post("controlPanelTrigger", { ...payload, area, activation });
}

function panelAreaEnabled(area) {
  return panelTriggerEnabled && !root.classList.contains("floating-controls-enabled") &&
    (area === "Cover" ? panelTriggerCover && !root.classList.contains("cover-hidden") : panelTriggerLyrics);
}

function bothPanelAreasEnabled() {
  return panelAreaEnabled("Cover") && panelAreaEnabled("Lyrics");
}

coverEl?.addEventListener("click", event => {
  if (coverEl.disabled || root.classList.contains("cover-hidden")) return;
  if (root.classList.contains("floating-controls-enabled")) postPanelTrigger(coverEl, "Cover", "Click");
  else if (panelAreaEnabled("Cover") && (panelTriggerMethod === "Click" || event.detail === 0))
    postPanelTrigger(
      bothPanelAreasEnabled() ? panelShellEl : coverEl,
      "Cover",
      event.detail === 0 && panelTriggerMethod === "Hover" ? "Keyboard" : "Click");
});

panelCoverGapEl?.addEventListener("click", () => {
  if (!bothPanelAreasEnabled() || panelTriggerMethod !== "Click" || window.getSelection()?.toString()) return;
  postPanelTrigger(panelShellEl, "Lyrics", "Click");
});

panelLyricsEl?.addEventListener("click", () => {
  if (!panelAreaEnabled("Lyrics") || panelTriggerMethod !== "Click" || window.getSelection()?.toString()) return;
  postPanelTrigger(bothPanelAreasEnabled() ? panelShellEl : panelLyricsEl, "Lyrics", "Click");
});
panelLyricsEl?.addEventListener("keydown", event => {
  if (event.target !== panelLyricsEl || !panelAreaEnabled("Lyrics") || !["Enter", " "].includes(event.key) || event.repeat) return;
  event.preventDefault();
  postPanelTrigger(bothPanelAreasEnabled() ? panelShellEl : panelLyricsEl, "Lyrics", "Keyboard");
});
function clearPanelHover() {
  clearTimeout(panelHoverTimer);
  panelHoverTimer = 0;
  coverEl?.classList.remove("panel-trigger-hovered");
}

function startPanelHover(element, area) {
  if (regionPhase !== "visible" || panelTriggerMethod !== "Hover") return;
  const both = bothPanelAreasEnabled();
  if (!both && !panelAreaEnabled(area)) return;
  if (panelHoverTimer) return;
  // All selected regions share the same immediate cue and delayed opening.
  coverEl?.classList.add("panel-trigger-hovered");
  const triggerArea = area || "Lyrics";
  panelHoverTimer = setTimeout(() => {
    panelHoverTimer = 0;
    const stillBoth = bothPanelAreasEnabled();
    if (panelTriggerMethod === "Hover" && (stillBoth || panelAreaEnabled(triggerArea))) {
      postPanelTrigger(stillBoth ? panelShellEl : element, triggerArea, "Hover");
    }
  }, 200);
}

function handlePanelHoverLeave(event, isShell) {
  if (!isShell && bothPanelAreasEnabled() &&
      event?.relatedTarget instanceof Node &&
      panelShellEl?.contains(event.relatedTarget)) {
    return;
  }
  clearPanelHover();
}

panelShellEl?.addEventListener("mouseenter", () => {
  if (!bothPanelAreasEnabled()) return;
  startPanelHover(panelShellEl, "Lyrics");
});
panelShellEl?.addEventListener("mouseleave", event => {
  if (!bothPanelAreasEnabled()) return;
  handlePanelHoverLeave(event, true);
});
panelCoverGapEl?.addEventListener("mouseenter", () => {
  if (!bothPanelAreasEnabled()) return;
  startPanelHover(panelShellEl, "Lyrics");
});
panelCoverGapEl?.addEventListener("mouseleave", event => {
  if (!bothPanelAreasEnabled()) return;
  handlePanelHoverLeave(event, false);
});

for (const [element, area] of [[coverEl, "Cover"], [panelLyricsEl, "Lyrics"]]) {
  element?.addEventListener("mouseenter", () => {
    if (!bothPanelAreasEnabled()) clearPanelHover();
    startPanelHover(element, area);
  });
  element?.addEventListener("mouseleave", event => handlePanelHoverLeave(event, false));
}
window.addEventListener("blur", clearPanelHover);

function setControlPanelOpen(open) {
  if (!coverEl) return;
  coverEl.classList.toggle("panel-open", open === true);
  coverEl.setAttribute("aria-expanded", String(open === true));
  if (panelLyricsEl?.getAttribute("role") === "button") panelLyricsEl.setAttribute("aria-expanded", String(open === true));
}

function setFloatingLockState(locked, hovered = false) {
  const floating = root.classList.contains("floating-controls-enabled");
  const active = floating && locked === true;
  root.classList.toggle("floating-locked", active);
  root.classList.toggle("floating-lock-hovered", active && hovered === true);
  if (!coverEl) return;
  coverEl.setAttribute("aria-label", floating ? (active ? window.taskbarLyricsI18n.t("UI_UnlockFloatingWindow") : window.taskbarLyricsI18n.t("UI_LockFloatingWindow")) : window.taskbarLyricsI18n.t("UI_ExpandPlaybackControls"));
  coverEl.removeAttribute("title");
  if (floating) coverEl.setAttribute("aria-pressed", String(active));
  else coverEl.removeAttribute("aria-pressed");
  if (active) setControlPanelOpen(false);
}
let isSpectrumMode = false;
let hasAudioDrivenSpectrum = false;
let spectrumAnimationFrame = 0;
let lastSpectrumFrameTime = 0;
let spectrumTargets = spectrumBarEls.map(() => 0);
let spectrumVisuals = spectrumBarEls.map(() => 0);
let spectrumSilence = spectrumBarEls.map(() => 0);
const spectrumTuning = {
  rise: 0.56,
  fall: 0.24,
  minHeight: 5,
  heightRange: 17,
  opacity: 0.78
};

const lyricsTextAlignments = new Set(["Left", "Center", "Right"]);

const presentationApi = window.taskbarLyricsPresentation;
const presentationPlanner = new presentationApi.PresentationPlanner();
const presentationCoordinator = new presentationApi.PresentationCoordinator(presentationPlanner);
const regionCoordinator = new presentationApi.PresentationCoordinator(presentationPlanner);
let regionPhase = "visible";
let regionGeneration = -1;
let latestRegionFrame = null;
let deferredRegionCover = null;
const transitionOperations = Object.freeze({
  LYRICS_FRAME: "lyricsFrame",
  SPECTRUM_ENTRY: "spectrumEntry",
  SPECTRUM_EXIT: "spectrumExit"
});
const transitionDispatcher = new presentationApi.TransitionDispatcher({
  patchTransition: executePatchTransition,
  replaceTransition: executeReplaceTransition,
  rollTransition: executeRollTransition,
  layerTransition: executeLayerTransition
});

function clamp01(value) {
  const parsed = Number(value);
  if (Number.isNaN(parsed)) {
    return 0;
  }
  return Math.max(0, Math.min(1, parsed));
}

function prefersReducedMotion() {
  return window.matchMedia?.("(prefers-reduced-motion: reduce)").matches === true;
}

function settleRegionContent() {
  const frame = latestRegionFrame || presentationCoordinator.currentFrame;
  cancelActiveTransition();
  if (frame.scene === presentationApi.SCENES.SPECTRUM) {
    applySpectrumFrame(frame, frame.isPlaying);
  } else {
    setDisplayMode(false);
    clearSpectrumBars();
    renderLyricsFrame(frame, false);
  }
}

function applyRegionVisibility(payload) {
  if (!Number.isSafeInteger(payload?.generation) || payload.generation < 0 || payload.generation < regionGeneration ||
      !["preparing", "entering", "exiting", "visible", "hidden"].includes(payload.phase) ||
      !["top", "bottom", "left", "right"].includes(payload.edge)) return;
  if (payload.generation === regionGeneration && payload.phase === regionPhase) return;

  const previousPhase = regionPhase;
  const position = window.getComputedStyle(layoutEl);
  const frozenTransform = position.transform;
  const frozenOpacity = position.opacity;
  regionCoordinator.cancelTransition();
  regionGeneration = payload.generation;
  regionPhase = payload.phase;
  updateLyricBackgroundTimer(0);
  layoutEl.dataset.regionEdge = payload.edge;
  layoutEl.inert = regionPhase !== "visible";
  clearPanelHover();
  setControlPanelOpen(false);
  settleRegionContent();
  layoutEl.classList.remove("region-moving");

  if (regionPhase === "preparing") {
    if (previousPhase === "exiting" || previousPhase === "entering") {
      // Pause a reversed transition at its current position until the new first frame arrives.
      layoutEl.style.transform = frozenTransform;
      layoutEl.style.opacity = frozenOpacity;
    } else {
      layoutEl.classList.add("region-concealed");
      layoutEl.style.removeProperty("transform");
      layoutEl.style.removeProperty("opacity");
    }
    return;
  }

  const visible = regionPhase === "entering" || regionPhase === "visible";
  if (visible && deferredRegionCover) {
    const cover = deferredRegionCover;
    deferredRegionCover = null;
    lyricsApi.setCover(cover.dataUri, cover.fallbackText, cover.fallbackColor, cover.fallbackIconDataUri, cover.trackId);
  }
  if (regionPhase === "visible" || regionPhase === "hidden") {
    layoutEl.classList.toggle("region-concealed", !visible);
    layoutEl.style.removeProperty("transform");
    layoutEl.style.removeProperty("opacity");
    if (!visible) stopSpectrumRenderer();
    return;
  }

  const generation = regionGeneration;
  const finish = () => {
    regionPhase = visible ? "visible" : "hidden";
    layoutEl.classList.remove("region-moving");
    layoutEl.classList.toggle("region-concealed", !visible);
    layoutEl.style.removeProperty("transform");
    layoutEl.style.removeProperty("opacity");
    layoutEl.inert = !visible;
    window.taskbarLyricsBridge?.post("regionVisibilityCompleted", { generation, visible });
    updateLyricBackgroundTimer(0);
  };
  if (!visible) {
    stopSpectrumRenderer();
    ++coverGeneration;
    clearCoverUpdateTimer();
    clearTimeout(coverStateTimer);
    coverStateTimer = 0;
    coverEl?.classList.remove("switching");
  }
  if (prefersReducedMotion()) {
    finish();
    return;
  }

  // Region movement and lyric rolling use independent coordinators and transforms.
  layoutEl.style.transform = frozenTransform;
  layoutEl.style.opacity = frozenOpacity;
  void layoutEl.offsetHeight;
  layoutEl.classList.add("region-moving");
  const context = regionCoordinator.beginTransition({ kind: "regionVisibility" }, { complete: finish });
  context.listenTransitionEnd(layoutEl, event => {
    if (event.target === layoutEl && event.propertyName === "transform") context.finish();
  });
  context.requestFrame(() => {
    layoutEl.classList.toggle("region-concealed", !visible);
    layoutEl.style.removeProperty("transform");
    layoutEl.style.removeProperty("opacity");
  });
  context.scheduleFallback(context.finish, 440);
}

function normalizeWordScanProgress(value) {
  if (value === null || value === undefined || value === "") {
    return null;
  }

  const parsed = Number(value);
  return Number.isFinite(parsed) ? clamp01(parsed) : null;
}

function normalizeTrackId(trackId) {
  if (trackId === null || trackId === undefined) {
    return "";
  }

  return String(trackId);
}

function normalizeLineIndex(currentLineIndex) {
  const parsed = Number(currentLineIndex);
  return Number.isInteger(parsed) ? parsed : -1;
}

function getCurrentWordScanVisualLineIndex() {
  return transitionPromotedLineIndex >= 0
    ? transitionPromotedLineIndex
    : lastCurrentLineIndex;
}

function isCurrentWordScanVisualIdentity(trackId, currentLineIndex) {
  return normalizeTrackId(trackId) === lastTrackId &&
    normalizeLineIndex(currentLineIndex) === getCurrentWordScanVisualLineIndex();
}

function getCurrentWordScanVisualLine(trackId, currentLineIndex) {
  if (!isCurrentWordScanVisualIdentity(trackId, currentLineIndex)) {
    return null;
  }

  if (transitionPromotedLineIndex >= 0) {
    return transitionUsesTranslationPair
      ? incomingTranslationOriginalLineEl
      : nextLineEl;
  }

  return currentLineEl;
}

function readInterpolatedWordScanProgress(lineElement, targetProgress) {
  if (!lineElement?.classList.contains("word-scan-smoothing") ||
      typeof window.getComputedStyle !== "function") {
    return null;
  }

  const inlineProgress = Number.parseFloat(
    lineElement.style.getPropertyValue("--word-scan-progress")) / 100;
  if (!Number.isFinite(inlineProgress) || targetProgress === null ||
      targetProgress < inlineProgress - 0.02 ||
      targetProgress - inlineProgress > 0.35) {
    return null;
  }

  const computedValue = window.getComputedStyle(lineElement)
    .getPropertyValue("--word-scan-progress");
  const parsed = Number.parseFloat(computedValue);
  return Number.isFinite(parsed) ? clamp01(parsed / 100) : null;
}

function hasSameWordScanProgress(left, right) {
  return left === right || (left === null && right === null);
}

function smootherStep(progress) {
  const normalized = clamp01(progress);
  return normalized * normalized * normalized *
    (normalized * ((normalized * 6) - 15) + 10);
}

function startWordScanResumeCatchUp(trackId, currentLineIndex, wordScanProgress) {
  wordScanResumeCatchUpState = null;
  if (!wordScanFreezeState || prefersReducedMotion()) {
    return;
  }

  const normalizedTrackId = normalizeTrackId(trackId);
  const normalizedLineIndex = normalizeLineIndex(currentLineIndex);
  const normalizedProgress = normalizeWordScanProgress(wordScanProgress);
  const frozenProgress = wordScanFreezeState.progress;
  const hasSameIdentity = wordScanFreezeState.trackId === normalizedTrackId &&
    wordScanFreezeState.currentLineIndex === normalizedLineIndex;
  const catchUpDistance = normalizedProgress === null || frozenProgress === null
    ? 0
    : normalizedProgress - frozenProgress;
  if (!hasSameIdentity || catchUpDistance <= 0) {
    return;
  }

  wordScanResumeCatchUpState = {
    trackId: normalizedTrackId,
    currentLineIndex: normalizedLineIndex,
    correction: catchUpDistance,
    startedAt: window.performance.now()
  };
}

function updateWordScanFreezeState(
  wasPlaying,
  isPlaying,
  trackId,
  currentLineIndex,
  wordScanProgress) {
  if (isPlaying) {
    if (!wasPlaying) {
      startWordScanResumeCatchUp(trackId, currentLineIndex, wordScanProgress);
    } else if (wordScanResumeCatchUpState &&
        (wordScanResumeCatchUpState.trackId !== normalizeTrackId(trackId) ||
         wordScanResumeCatchUpState.currentLineIndex !== normalizeLineIndex(currentLineIndex))) {
      wordScanResumeCatchUpState = null;
    }
    wordScanFreezeState = null;
    return;
  }

  wordScanResumeCatchUpState = null;

  const normalizedTrackId = normalizeTrackId(trackId);
  const normalizedLineIndex = normalizeLineIndex(currentLineIndex);
  const normalizedProgress = normalizeWordScanProgress(wordScanProgress);
  const hasSameFreezeIdentity = wordScanFreezeState?.trackId === normalizedTrackId &&
    wordScanFreezeState.currentLineIndex === normalizedLineIndex;

  if (wasPlaying || !hasSameFreezeIdentity ||
      !hasSameWordScanProgress(wordScanFreezeState.authoritativeProgress, normalizedProgress)) {
    const activeLine = wasPlaying
      ? getCurrentWordScanVisualLine(trackId, currentLineIndex)
      : null;
    wordScanFreezeState = {
      trackId: normalizedTrackId,
      currentLineIndex: normalizedLineIndex,
      progress: readInterpolatedWordScanProgress(activeLine, normalizedProgress) ?? normalizedProgress,
      authoritativeProgress: normalizedProgress
    };
  }
}

function isWordScanFreezeLine(lineElement) {
  if (!wordScanFreezeState || !lineElement) {
    return false;
  }

  if (lineElement === currentLineEl) {
    return wordScanFreezeState.currentLineIndex === getCurrentWordScanVisualLineIndex();
  }

  return (lineElement === nextLineEl || lineElement === incomingTranslationOriginalLineEl) &&
    wordScanFreezeState.currentLineIndex === transitionPromotedLineIndex;
}

function resolveWordScanProgress(lineElement, normalizedProgress) {
  if (normalizedProgress === null) {
    return normalizedProgress;
  }

  if (!isPlaybackPlaying) {
    return isWordScanFreezeLine(lineElement)
      ? wordScanFreezeState.progress
      : normalizedProgress;
  }

  if (!wordScanResumeCatchUpState || !isWordScanResumeCatchUpLine(lineElement)) {
    return normalizedProgress;
  }

  const elapsed = window.performance.now() - wordScanResumeCatchUpState.startedAt;
  if (elapsed >= wordScanResumeCatchUpDurationMs) {
    wordScanResumeCatchUpState = null;
    return normalizedProgress;
  }

  const remainingCorrection = wordScanResumeCatchUpState.correction *
    (1 - smootherStep(elapsed / wordScanResumeCatchUpDurationMs));
  return clamp01(normalizedProgress - remainingCorrection);
}

function isWordScanResumeCatchUpLine(lineElement) {
  if (!wordScanResumeCatchUpState || !lineElement) {
    return false;
  }

  if (lineElement === currentLineEl) {
    return wordScanResumeCatchUpState.currentLineIndex === getCurrentWordScanVisualLineIndex();
  }

  return (lineElement === nextLineEl || lineElement === incomingTranslationOriginalLineEl) &&
    wordScanResumeCatchUpState.currentLineIndex === transitionPromotedLineIndex;
}

function toDisplayLine(line, fallback = " ") {
  const text = (line ?? "").toString().trim();
  return text.length > 0 ? text : fallbackDisplayConfigured && fallback === SEARCHING_TEXT ? " " : fallback;
}

function intersectBackgroundBounds(bounds, clip) {
  const left = Math.max(bounds.left, clip.left);
  const right = Math.min(bounds.right, clip.right);
  const top = Math.max(bounds.top, clip.top);
  const bottom = Math.min(bounds.bottom, clip.bottom);
  return right > left && bottom > top ? { left, top, right, bottom } : null;
}

function measureBackgroundInk(element, bounds, style) {
  if (root.classList.contains("vertical-taskbar")) return bounds;
  backgroundTextMetrics ??= document.createElement("canvas").getContext("2d");
  if (!backgroundTextMetrics) return bounds;
  backgroundTextMetrics.font = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
  const metrics = backgroundTextMetrics.measureText(element.textContent);
  const fontHeight = metrics.fontBoundingBoxAscent + metrics.fontBoundingBoxDescent;
  if (!(fontHeight > 0) || !Number.isFinite(metrics.actualBoundingBoxAscent) ||
      !Number.isFinite(metrics.actualBoundingBoxDescent)) return bounds;

  const baseline = (bounds.top + bounds.bottom - fontHeight) / 2 + metrics.fontBoundingBoxAscent;
  return {
    left: bounds.left,
    right: bounds.right,
    top: baseline - metrics.actualBoundingBoxAscent,
    bottom: baseline + metrics.actualBoundingBoxDescent
  };
}

function backgroundSampleOpacity(color, opacity) {
  const colorOpacity = Number(/^rgba\([^,]+,[^,]+,[^,]+,\s*([\d.]+)\)$/.exec(color)?.[1] ?? 1);
  return clamp01(colorOpacity * opacity);
}

function requestSpectrumBackground(region, normalize) {
  const text = [];
  const ink = [];
  const spectrumBounds = intersectBackgroundBounds(spectrumEl.getBoundingClientRect(), region);
  if (spectrumBounds && spectrumBarEls.length > 0) {
    const containerOpacity = Number(window.getComputedStyle(spectrumEl).opacity);
    const barStyle = window.getComputedStyle(spectrumBarEls[0]);
    const opacity = backgroundSampleOpacity(barStyle.backgroundColor, Number(barStyle.opacity) * containerOpacity);
    if (opacity > 0) text.push({ ...normalize(spectrumBounds), opacity });

    // Bar heights can change between the WebView measurement and the screen capture.
    // Mask their horizontal columns and use the gaps between them.
    for (const bar of spectrumBarEls) {
      const { left, right } = bar.getBoundingClientRect();
      const column = intersectBackgroundBounds({ left, right, top: region.top, bottom: region.bottom }, region);
      if (column) ink.push(normalize(column));
    }
  }
  window.taskbarLyricsBridge.post("lyricBackground", { region: normalize(region), text, ink, spectrum: true });
}

function requestLyricBackground() {
  if (presentationCoordinator.isTransitioning) return;

  const width = window.innerWidth;
  const height = window.innerHeight;
  if (width <= 0 || height <= 0) return;
  const sampleArea = isSpectrumMode ? spectrumEl.parentElement : viewportEl;
  const region = intersectBackgroundBounds(sampleArea.getBoundingClientRect(),
    { left: 0, top: 0, right: width, bottom: height });
  if (!region) return;
  const normalize = bounds => ({
    x: bounds.left / width,
    y: bounds.top / height,
    width: (bounds.right - bounds.left) / width,
    height: (bounds.bottom - bounds.top) / height
  });

  if (isSpectrumMode) {
    requestSpectrumBackground(region, normalize);
    return;
  }

  const text = [];
  const ink = [];
  const lines = root.classList.contains("single-line") ? [currentLineTextEl] : [currentLineTextEl, nextLineTextEl];
  const range = document.createRange();
  for (const line of lines) {
    if (!line.textContent.trim()) continue;
    range.selectNodeContents(line);
    const bounds = range.getBoundingClientRect();
    const visibleText = intersectBackgroundBounds(bounds, region);
    if (!visibleText) continue;
    const style = window.getComputedStyle(line);
    const opacity = backgroundSampleOpacity(style.color, Number(window.getComputedStyle(line.closest(".line")).opacity));
    if (opacity === 0) continue;
    text.push({ ...normalize(visibleText), opacity });
    const visibleInk = intersectBackgroundBounds(measureBackgroundInk(line, bounds, style), region);
    if (visibleInk) {
      ink.push(normalize(visibleInk));
    }
  }

  window.taskbarLyricsBridge.post("lyricBackground", { region: normalize(region), text, ink });
}

const lyricForegroundColors = [
  ["primaryColor", "--primary"], ["secondaryColor", "--secondary"],
  ["translationColor", "--translation"], ["wordScanOverlayColor", "--word-scan-overlay"]
];

function applyLyricForeground(payload) {
  for (const [key, cssVariable] of lyricForegroundColors) {
    if (typeof payload[key] === "string" && CSS.supports("color", payload[key])) {
      root.style.setProperty(cssVariable, payload[key]);
    }
  }
}

function configureLyricForeground(payload) {
  const adaptive = payload.adaptiveForeground === true;
  if (adaptive !== adaptiveForegroundEnabled) {
    adaptiveForegroundEnabled = adaptive;
    confirmingLyricBackground = false;
    lyricBackgroundPaused = false;
    receivedAdaptiveForeground = false;
    updateLyricBackgroundTimer(0);
  }
  if (!receivedAdaptiveForeground) applyLyricForeground(payload);
}

function canSampleLyricBackground() {
  return adaptiveForegroundEnabled && !lyricBackgroundPaused && !document.hidden && regionPhase === "visible" &&
    !window.matchMedia?.("(forced-colors: active)").matches;
}

function updateLyricBackgroundTimer(delay = confirmingLyricBackground
  ? lyricBackgroundConfirmationInterval : lyricBackgroundIdleInterval) {
  if (adaptiveForegroundTimer) {
    window.clearTimeout(adaptiveForegroundTimer);
    adaptiveForegroundTimer = 0;
  }
  if (!canSampleLyricBackground()) return;

  adaptiveForegroundTimer = window.setTimeout(() => {
    adaptiveForegroundTimer = 0;
    if (!canSampleLyricBackground()) return;
    requestLyricBackground();
    updateLyricBackgroundTimer();
  }, delay);
}

document.addEventListener("visibilitychange", () => updateLyricBackgroundTimer(0));
window.matchMedia?.("(forced-colors: active)")?.addEventListener?.("change", () => updateLyricBackgroundTimer(0));

function setTrackOffset(rowCount) {
  const vertical = root.classList.contains("vertical-taskbar");
  const distance = (vertical ? 1 : -1) * linePitchPx * rowCount;
  // The destination-origin text layers must travel exact CSS row pitches.
  // Rounding only this distance would restore a fractional offset at handoff.
  const offset = !vertical && trackEl.classList.contains("stable-promotion")
    ? distance
    : snapToPhysicalPixel(distance);
  if (offset === 0) {
    trackEl.style.removeProperty("transform");
    return;
  }

  trackEl.style.transform = vertical ? `translateX(${offset}px)` : `translateY(${offset}px)`;
}

function snapToPhysicalPixel(value) {
  const devicePixelRatio = Number(window.devicePixelRatio) || 1;
  return Math.round(value * devicePixelRatio) / devicePixelRatio;
}

function getLineScrollElements(lineElement) {
  if (!lineElement) {
    return null;
  }

  const cached = lineScrollElements.get(lineElement);
  if (cached) {
    return cached;
  }

  const textViewport = lineElement.querySelector(".line-text-viewport");
  const textStack = lineElement.querySelector(".line-text-stack");
  const baseText = lineElement.querySelector(".line-text-base");
  if (!textViewport || !textStack || !baseText) {
    return null;
  }

  const elements = { textViewport, textStack, baseText };
  lineScrollElements.set(lineElement, elements);
  return elements;
}

function clearLineHorizontalScroll(lineElement, discardMetrics = true) {
  if (!lineElement) {
    return;
  }

  if (discardMetrics) {
    horizontalScrollMetrics.delete(lineElement);
  }
  lineElement.classList.remove("horizontal-scrolling");
  getLineScrollElements(lineElement)?.textStack.style.removeProperty("--line-scroll-offset");
}

function measureLineHorizontalScroll(lineElement) {
  const cached = horizontalScrollMetrics.get(lineElement);
  if (cached) {
    return cached;
  }

  const elements = getLineScrollElements(lineElement);
  if (!elements) {
    return null;
  }

  const vertical = root.classList.contains("vertical-taskbar");
  const viewportWidth = vertical ? elements.textViewport.clientHeight : elements.textViewport.clientWidth;
  const contentWidth = vertical ? elements.baseText.scrollHeight : elements.baseText.scrollWidth;
  const metrics = {
    textStack: elements.textStack,
    viewportWidth,
    contentWidth,
    overflowWidth: Math.max(0, contentWidth - viewportWidth)
  };
  if (viewportWidth > 0 && contentWidth > 0) {
    horizontalScrollMetrics.set(lineElement, metrics);
  }
  return metrics;
}

function updateLineHorizontalScroll(lineElement, normalizedProgress) {
  if (normalizedProgress === null) {
    clearLineHorizontalScroll(lineElement);
    return;
  }

  const metrics = measureLineHorizontalScroll(lineElement);
  if (!metrics || metrics.viewportWidth <= 0 || metrics.overflowWidth < 0.5) {
    clearLineHorizontalScroll(lineElement, false);
    return;
  }

  const scanHeadPosition = normalizedProgress * metrics.contentWidth;
  const anchorPosition = metrics.viewportWidth * horizontalScrollAnchorRatio;
  const rawOffset = Math.max(0, Math.min(metrics.overflowWidth, scanHeadPosition - anchorPosition));
  const offset = snapToPhysicalPixel(rawOffset);
  lineElement.classList.add("horizontal-scrolling");
  metrics.textStack.style.setProperty("--line-scroll-offset", `${offset === 0 ? 0 : -offset}px`);
}

function refreshLineHorizontalScroll(lineElement) {
  horizontalScrollMetrics.delete(lineElement);
  const progress = Number.parseFloat(
    lineElement.style.getPropertyValue("--word-scan-progress")) / 100;
  updateLineHorizontalScroll(lineElement, Number.isFinite(progress) ? clamp01(progress) : null);
}

function setLineText(lineElement, baseTextElement, scanTextElement, text) {
  const isChanged = baseTextElement?.textContent !== text ||
    (scanTextElement && scanTextElement.textContent !== text);
  if (!isChanged) {
    return;
  }

  clearLineHorizontalScroll(lineElement);
  if (baseTextElement) {
    baseTextElement.textContent = text;
  }
  if (scanTextElement) {
    scanTextElement.textContent = text;
  }
}

function setCurrentLine(line) {
  const safe = toDisplayLine(line, SEARCHING_TEXT);
  setLineText(currentLineEl, currentLineTextEl, currentLineScanTextEl, safe);
  displayedCurrent = safe;
}

function setLineWordScanProgress(lineElement, progress, allowSmoothing = true) {
  const normalized = resolveWordScanProgress(
    lineElement,
    normalizeWordScanProgress(progress));
  const isScanning = normalized !== null;
  const previousProgress = Number.parseFloat(
    lineElement.style.getPropertyValue("--word-scan-progress")) / 100;
  const isContinuousProgress = Number.isFinite(previousProgress) &&
    normalized !== null &&
    normalized >= previousProgress - 0.02 &&
    normalized - previousProgress <= 0.35;
  lineElement.classList.toggle("word-scanning", isScanning);
  lineElement.classList.toggle(
    "word-scan-smoothing",
    isScanning &&
      normalized > 0 &&
      normalized < 1 &&
      isPlaybackPlaying &&
      !prefersReducedMotion() &&
      allowSmoothing &&
      isContinuousProgress);
  if (normalized === null) {
    lineElement.style.removeProperty("--word-scan-progress");
    updateLineHorizontalScroll(lineElement, null);
    return;
  }

  lineElement.style.setProperty("--word-scan-progress", `${(normalized * 100).toFixed(3)}%`);
  updateLineHorizontalScroll(lineElement, normalized);
}

function setWordScanProgress(progress, allowSmoothing = true) {
  setLineWordScanProgress(currentLineEl, progress, allowSmoothing);
}

function updateTransitionWordScanProgress(progress, allowSmoothing = true) {
  transitionWordScanProgress = progress;
  const targetLine = transitionUsesTranslationPair
    ? incomingTranslationOriginalLineEl
    : nextLineEl;
  setLineWordScanProgress(targetLine, progress, allowSmoothing);
  trackEl.classList.toggle(
    "word-scan-transition",
    !transitionUsesTranslationPair && normalizeWordScanProgress(progress) !== null);
}

function setSecondaryLine(line) {
  const safe = toDisplayLine(line, " ");
  setLineText(nextLineEl, nextLineTextEl, nextLineScanTextEl, safe);
  displayedNext = safe;
}

function getFrameSecondaryLine(frame) {
  return frame.showsTranslation ? frame.currentTranslation : frame.next;
}

function setFrameSecondaryLine(frame) {
  setTranslationRowStyle(frame.showsTranslation);
  setSecondaryLine(getFrameSecondaryLine(frame));
}

function setIncomingLine(line, isTranslation = false) {
  incomingLineEl.classList.toggle("translation-line", isTranslation);
  setLineText(incomingLineEl, incomingLineTextEl, null, toDisplayLine(line, " "));
}

function setTranslationRowStyle(enabled) {
  secondaryIsTranslation = enabled;
  layoutEl.classList.toggle("translation-mode", enabled);
  if (enabled) {
    setLineWordScanProgress(nextLineEl, null);
    nextLineEl.style.opacity = "";
  }
}

function setIncomingTranslationPair(frame) {
  incomingTranslationLineEl.classList.toggle("translation-line", frame.showsTranslation);
  incomingTranslationLineEl.classList.toggle("next-line", !frame.showsTranslation);
  incomingTranslationLineEl.style.opacity = frame.showsTranslation ? "" : getNextSecondaryOpacity(frame.progress).toFixed(3);
  setLineText(
    incomingTranslationOriginalLineEl,
    incomingTranslationOriginalTextEl,
    incomingTranslationOriginalScanTextEl,
    toDisplayLine(frame.current, SEARCHING_TEXT));
  setLineText(
    incomingTranslationLineEl,
    incomingTranslationTextEl,
    null,
    toDisplayLine(getFrameSecondaryLine(frame), " "));
  setLineWordScanProgress(incomingTranslationOriginalLineEl, frame.wordScanProgress, false);
}

function clearIncomingTranslationPair() {
  incomingTranslationPairEl.classList.remove("preparing", "entering", "no-anim");
  incomingTranslationPairEl.style.opacity = "";
  incomingTranslationPairEl.style.transform = "";
  setLineWordScanProgress(incomingTranslationOriginalLineEl, null);
  setLineText(incomingTranslationOriginalLineEl, incomingTranslationOriginalTextEl, incomingTranslationOriginalScanTextEl, " ");
  setLineText(incomingTranslationLineEl, incomingTranslationTextEl, null, " ");
  incomingTranslationLineEl.classList.remove("next-line");
  incomingTranslationLineEl.classList.add("translation-line");
  incomingTranslationLineEl.style.opacity = "";
}

function getNextSecondaryOpacity(progress) {
  const target = 0.58 + ((1 - clamp01(progress)) * 0.16);
  return secondaryOpacity + (target - secondaryOpacity) * 0.28;
}

function updateSecondaryOpacity(progress) {
  if (secondaryIsTranslation) {
    nextLineEl.style.opacity = "";
    return;
  }

  secondaryOpacity = getNextSecondaryOpacity(progress);
  nextLineEl.style.opacity = secondaryOpacity.toFixed(3);
}

function easeOutCubic(t) {
  const x = 1 - clamp01(t);
  return 1 - (x * x * x);
}

function getFadeOutEase(t) {
  const normalized = clamp01(t / 0.74);
  if (normalized >= 0.97) {
    return 1;
  }

  return easeOutCubic(normalized);
}

function getFadeInEase(t) {
  const normalized = clamp01(t / 0.72);
  if (normalized >= 0.96) {
    return 1;
  }

  return easeOutCubic(normalized);
}

function stopTransitionOpacityAnimation() {
  presentationCoordinator.clearAnimationFrames();
}

function normalizeLyricsTextAlignment(value) {
  return lyricsTextAlignments.has(value) ? value : "Left";
}

function applyLyricsTextAlignment(value) {
  const alignment = normalizeLyricsTextAlignment(value);
  layoutEl.dataset.textAlignment = alignment;
  root.style.setProperty("--line-transform-origin", `${alignment.toLowerCase()} center`);
}

function isSearchingLine(line) {
  return line === SEARCHING_TEXT || line === LEGACY_SEARCHING_TEXT;
}

function setDisplayMode(showSpectrum) {
  const shouldShowSpectrum = Boolean(showSpectrum);
  if (isSpectrumMode === shouldShowSpectrum) {
    return;
  }

  isSpectrumMode = shouldShowSpectrum;
  layoutEl.classList.toggle("spectrum-mode", shouldShowSpectrum);
}

function createPresentationFrame({
  scene: requestedScene,
  current,
  next,
  progress,
  currentLineIndex,
  trackId,
  isPureMusic,
  isPlaying,
  wordScanProgress,
  currentTranslation,
  nextTranslation,
  translationMode
}) {
  const normalizedCurrent = String(current ?? "");
  const lineIndex = Number(currentLineIndex);
  const derivedScene = isPureMusic === true
    ? presentationApi.SCENES.SPECTRUM
    : isSearchingLine(normalizedCurrent)
      ? presentationApi.SCENES.SEARCHING
      : Number.isInteger(lineIndex) && lineIndex >= 0
        ? presentationApi.SCENES.LYRICS
        : presentationApi.SCENES.MESSAGE;
  return presentationApi.normalizeFrame({
    scene: requestedScene || derivedScene,
    layout: translationMode ? presentationApi.LAYOUTS.TRANSLATION_PAIR : presentationApi.LAYOUTS.SINGLE,
    current: normalizedCurrent,
    next,
    progress,
    currentLineIndex: lineIndex,
    trackId,
    isPureMusic,
    isPlaying,
    wordScanProgress,
    currentTranslation,
    nextTranslation,
    translationMode
  });
}

function clearSpectrumTransitionStyles() {
  layoutEl.classList.remove("spectrum-transitioning", "spectrum-entry-active");
  layoutEl.style.removeProperty("--layer-transition-duration");
  lyricsLayerEl?.style.removeProperty("opacity");
  lyricsLayerEl?.style.removeProperty("transform");
  spectrumLayerEl?.style.removeProperty("opacity");
  spectrumLayerEl?.style.removeProperty("transform");
}

function clearSpectrumExitStyles() {
  layoutEl.classList.remove("spectrum-exiting", "spectrum-exit-active");
  layoutEl.style.removeProperty("--layer-transition-duration");
  lyricsLayerEl?.style.removeProperty("opacity");
  lyricsLayerEl?.style.removeProperty("transform");
  spectrumLayerEl?.style.removeProperty("opacity");
  spectrumLayerEl?.style.removeProperty("transform");
}

function setLayerTransitionDuration(durationMs) {
  const normalizedDuration = Math.max(0, Number(durationMs) || 0);
  layoutEl.style.setProperty("--layer-transition-duration", `${normalizedDuration}ms`);
}

function isSpectrumExitTransitionActive() {
  return spectrumExitState !== null &&
    presentationCoordinator.activeTransition?.plan?.kind === presentationApi.TRANSITIONS.LAYER_SWITCH;
}

function shouldKeepStableContentForSameTrackSearch(targetFrame) {
  const currentFrame = presentationCoordinator.currentFrame;
  return !isSpectrumExitTransitionActive() &&
    (currentFrame.scene === presentationApi.SCENES.LYRICS ||
      currentFrame.scene === presentationApi.SCENES.SPECTRUM) &&
    targetFrame.scene === presentationApi.SCENES.SEARCHING &&
    targetFrame.trackId.length > 0 &&
    targetFrame.trackId === currentFrame.trackId;
}

function renderSpectrumExitTarget(frame) {
  const normalized = presentationApi.normalizeFrame(frame);
  renderLyricsFrameContent(normalized, false);
  return normalized;
}

function queueSpectrumExitTarget(frame) {
  if (!spectrumExitState) {
    return null;
  }

  const normalized = presentationApi.normalizeFrame(frame);
  spectrumExitState.latestFrame = normalized;
  if (normalized.scene === presentationApi.SCENES.SEARCHING ||
      normalized.scene === presentationApi.SCENES.NO_PLAYBACK) {
    // Searching metadata and the terminal no-playback state may replace the
    // hidden exit target. Keep ordinary lyric or message frames out of the
    // layer until exit completes so fast results cannot flash through it.
    renderSpectrumExitTarget(normalized);
    if (normalized.scene === presentationApi.SCENES.SEARCHING) {
      spectrumExitState.sawSearching = true;
      spectrumExitState.searchingFrame = normalized;
    }
  }
  presentationCoordinator.queueLatest(normalized);
  return normalized;
}

function applySpectrumExitImmediately(targetFrame) {
  cancelActiveTransition();
  spectrumExitState = null;
  clearSpectrumExitStyles();
  clearSpectrumTransitionStyles();
  clearSpectrumBars();
  const normalized = presentationApi.normalizeFrame(targetFrame);
  renderLyricsFrameContent(normalized, false);
  setDisplayMode(false);
  presentationCoordinator.setCurrentFrame(normalized);
}

function completeSpectrumExitTransition(initialTargetFrame) {
  const state = spectrumExitState;
  spectrumExitState = null;
  const pending = presentationCoordinator.takeLatest();
  const finalFrame = pending?.frame || state?.latestFrame || initialTargetFrame;
  const normalizedFinal = presentationApi.normalizeFrame(finalFrame);
  const searchingFrame = state?.searchingFrame;
  const shouldResumeFromSearch = state?.sawSearching === true &&
    normalizedFinal.scene === presentationApi.SCENES.LYRICS &&
    searchingFrame;

  if (shouldResumeFromSearch) {
    renderLyricsFrameContent(searchingFrame, false);
    clearSpectrumExitStyles();
    clearSpectrumTransitionStyles();
    setDisplayMode(false);
    presentationCoordinator.setCurrentFrame(searchingFrame);
    applyFrameAfterSearchTransition({ targetFrame: normalizedFinal });
    return;
  }

  renderLyricsFrameContent(normalizedFinal, false);
  clearSpectrumExitStyles();
  clearSpectrumTransitionStyles();
  setDisplayMode(false);
  presentationCoordinator.setCurrentFrame(normalizedFinal);
}

function startSpectrumExitTransition(targetFrame, plan) {
  const normalizedTarget = presentationApi.normalizeFrame(targetFrame);
  if (isSpectrumExitTransitionActive()) {
    queueSpectrumExitTarget(normalizedTarget);
    return;
  }

  clearSpectrumTransitionStyles();
  clearSpectrumExitStyles();
  setLayerTransitionDuration(plan.durationMs);
  setDisplayMode(true);
  const preparedTarget = renderSpectrumExitTarget(normalizedTarget);
  spectrumExitState = {
    latestFrame: preparedTarget,
    searchingFrame: preparedTarget.scene === presentationApi.SCENES.SEARCHING
      ? preparedTarget
      : null,
    sawSearching: preparedTarget.scene === presentationApi.SCENES.SEARCHING
  };
  presentationCoordinator.queueLatest(preparedTarget);

  let hasFinished = false;
  const finish = () => {
    if (hasFinished) {
      return;
    }

    hasFinished = true;
    context.finish();
  };
  const context = presentationCoordinator.beginTransition(
    plan,
    {
      complete: () => completeSpectrumExitTransition(normalizedTarget)
    });

  context.listenTransitionEnd(spectrumLayerEl, event => {
    if (event?.propertyName === "transform" || event?.propertyName === "opacity") {
      finish();
    }
  });
  context.listenTransitionEnd(lyricsLayerEl, event => {
    if (event?.propertyName === "transform" || event?.propertyName === "opacity") {
      finish();
    }
  });

  layoutEl.classList.add("spectrum-exiting");
  if (lyricsLayerEl) {
    lyricsLayerEl.style.opacity = "0";
    lyricsLayerEl.style.transform = `translateY(${linePitchPx}px)`;
  }
  if (spectrumLayerEl) {
    spectrumLayerEl.style.opacity = "1";
    spectrumLayerEl.style.transform = "translateY(0)";
  }
  void layoutEl.offsetHeight;
  context.requestFrame(() => {
    if (!context.isCurrent()) {
      return;
    }

    layoutEl.classList.add("spectrum-exit-active");
    if (lyricsLayerEl) {
      lyricsLayerEl.style.opacity = "1";
      lyricsLayerEl.style.transform = "translateY(0)";
    }
    if (spectrumLayerEl) {
      spectrumLayerEl.style.opacity = "0";
      spectrumLayerEl.style.transform = `translateY(${-linePitchPx}px)`;
    }
  });
  context.scheduleFallback(context.finish, plan.durationMs + 120);
}

function applySpectrumImmediately(targetFrame = null) {
  cancelActiveTransition();
  spectrumExitState = null;
  clearSpectrumExitStyles();
  clearSpectrumTransitionStyles();
  setDisplayMode(true);
  presentationCoordinator.setCurrentFrame(targetFrame || {
    scene: presentationApi.SCENES.SPECTRUM,
    isPureMusic: true,
    current: displayedCurrent,
    currentLineIndex: -1
  });
}

function isSpectrumEntryRollPlan(plan) {
  return plan?.kind === presentationApi.TRANSITIONS.SEARCHING_TO_SPECTRUM_ROLL ||
    plan?.kind === presentationApi.TRANSITIONS.NO_PLAYBACK_TO_SPECTRUM_ROLL;
}

function startSpectrumEntryRollTransition(targetFrame, plan) {
  if (isSpectrumEntryRollPlan(presentationCoordinator.activeTransition?.plan)) {
    presentationCoordinator.queueLatest(targetFrame);
    return;
  }

  const currentScene = presentationCoordinator.currentFrame.scene;
  if ((currentScene !== presentationApi.SCENES.SEARCHING &&
       currentScene !== presentationApi.SCENES.NO_PLAYBACK) ||
      prefersReducedMotion()) {
    applySpectrumImmediately(targetFrame);
    return;
  }

  cancelActiveTransition();
  let hasFinished = false;
  const finish = () => {
    if (hasFinished) {
      return;
    }

    hasFinished = true;
    context.finish();
  };
  const context = presentationCoordinator.beginTransition(plan, {
    complete: () => {
      const latestTarget = presentationCoordinator.takeLatest()?.frame || targetFrame;
      clearSpectrumTransitionStyles();
      setDisplayMode(true);
      presentationCoordinator.setCurrentFrame(latestTarget);
    }
  });

  context.listenTransitionEnd(spectrumLayerEl, event => {
    if (event?.propertyName === "transform" || event?.propertyName === "opacity") {
      finish();
    }
  });

  clearSpectrumTransitionStyles();
  setLayerTransitionDuration(plan.durationMs);
  setDisplayMode(false);
  layoutEl.classList.add("spectrum-transitioning");
  if (lyricsLayerEl) {
    lyricsLayerEl.style.opacity = "1";
    lyricsLayerEl.style.transform = "translateY(0)";
  }
  if (spectrumLayerEl) {
    spectrumLayerEl.style.opacity = "0";
    spectrumLayerEl.style.transform = `translateY(${linePitchPx}px)`;
  }
  void layoutEl.offsetHeight;
  setDisplayMode(true);
  context.requestFrame(() => {
    if (!context.isCurrent()) {
      return;
    }

    layoutEl.classList.add("spectrum-entry-active");
    lyricsLayerEl?.style.removeProperty("opacity");
    lyricsLayerEl?.style.removeProperty("transform");
    spectrumLayerEl?.style.removeProperty("opacity");
    spectrumLayerEl?.style.removeProperty("transform");
  });
  // The class transition provides the line-pitch roll; the fallback keeps
  // the layer switch deterministic when WebView2 omits transitionend.
  context.scheduleFallback(finish, plan.durationMs + 120);
}

function ensureSpectrumBarCount(value) {
  const count = Math.max(1, Math.min(32, Math.round(value)));
  if (!spectrumEl || spectrumBarEls.length === count) {
    return;
  }

  stopSpectrumRenderer();
  const fragment = document.createDocumentFragment();
  for (let index = 0; index < count; index++) {
    const bar = document.createElement("span");
    bar.style.setProperty("--i", index.toString());
    fragment.appendChild(bar);
  }

  spectrumEl.replaceChildren(fragment);
  spectrumBarEls = Array.from(spectrumEl.querySelectorAll("span"));
  spectrumTargets = spectrumBarEls.map(() => 0);
  spectrumVisuals = spectrumBarEls.map(() => 0);
  spectrumSilence = spectrumBarEls.map(() => 0);
  setSpectrumTargetValues(spectrumSourceValues);
  if (isSpectrumMode) {
    startSpectrumRenderer();
  }
}

function alignDownToPhysicalPixel(value) {
  const pixelsPerDip = Number(window.devicePixelRatio) || 1;
  return Math.floor(Math.max(0, value) * pixelsPerDip) / pixelsPerDip;
}

function updateSpectrumGeometry() {
  if (!spectrumEl) {
    return;
  }

  const barWidth = requestedSpectrumBarWidthPx * layoutMetricScale;
  const gap = requestedSpectrumGapPx * layoutMetricScale;
  const availableWidth = spectrumEl.clientWidth;
  const maxVisibleBars = Number.isFinite(availableWidth) && availableWidth > 0
    ? Math.max(1, Math.floor((availableWidth + gap) / (barWidth + gap)))
    : requestedSpectrumBarCount;
  ensureSpectrumBarCount(Math.min(requestedSpectrumBarCount, maxVisibleBars));
  if (!Number.isFinite(availableWidth) || availableWidth <= 0) {
    return;
  }

  const barCount = spectrumBarEls.length;
  const gapCount = Math.max(0, barCount - 1);
  const desiredWidth = (barWidth * barCount) + (gap * gapCount);
  let fittedBarWidth = barWidth;
  let fittedGap = gap;

  if (desiredWidth > availableWidth) {
    const fitRatio = availableWidth / desiredWidth;
    const minimumBarWidth = 1 / (Number(window.devicePixelRatio) || 1);
    fittedBarWidth = Math.max(
      minimumBarWidth,
      alignDownToPhysicalPixel(barWidth * fitRatio));
    const remainingWidth = Math.max(0, availableWidth - (fittedBarWidth * barCount));
    fittedGap = gapCount > 0
      ? alignDownToPhysicalPixel(Math.min(gap, remainingWidth / gapCount))
      : 0;
  }

  spectrumEl.style.setProperty("--spectrum-fitted-bar-width", `${fittedBarWidth}px`);
  spectrumEl.style.setProperty("--spectrum-fitted-gap", `${fittedGap}px`);
}

function setSpectrumTargetValues(values) {
  const hasValues = Array.isArray(values) && values.length > 0;
  for (let i = 0; i < spectrumTargets.length; i++) {
    if (!hasValues) {
      spectrumTargets[i] = 0;
      continue;
    }

    const start = Math.floor(i * values.length / spectrumTargets.length);
    const end = Math.min(values.length, Math.max(start + 1,
      Math.floor((i + 1) * values.length / spectrumTargets.length)));
    let peak = 0;
    for (let sourceIndex = start; sourceIndex < end; sourceIndex++) {
      peak = Math.max(peak, clamp01(values[sourceIndex] ?? 0));
    }
    spectrumTargets[i] = peak;
  }
}

function startSpectrumRenderer() {
  if (spectrumAnimationFrame) {
    return;
  }

  lastSpectrumFrameTime = 0;
  spectrumAnimationFrame = window.requestAnimationFrame(renderSpectrumFrame);
}

function stopSpectrumRenderer() {
  if (!spectrumAnimationFrame) {
    return;
  }

  window.cancelAnimationFrame(spectrumAnimationFrame);
  spectrumAnimationFrame = 0;
  lastSpectrumFrameTime = 0;
}

function snapSymmetricSpectrumBarHeight(requestedHeight, dpr, parity) {
  const rawPhysical = requestedHeight * dpr;
  const minPhysical = parity === 0 ? 2 : 1;
  const snappedPhysical = Math.max(
    minPhysical,
    (Math.round((rawPhysical - parity) / 2) * 2) + parity
  );
  return snappedPhysical / dpr;
}

function renderSpectrumFrame(now) {
  if (!lastSpectrumFrameTime) {
    lastSpectrumFrameTime = now;
  }

  const elapsedFrames = Math.max(0.5, Math.min(2.4, (now - lastSpectrumFrameTime) / 16.67));
  lastSpectrumFrameTime = now;
  const dpr = Number(window.devicePixelRatio) || 1;
  const containerCssHeight = spectrumEl?.clientHeight ||
    Number.parseFloat(root.style.getPropertyValue("--spectrum-height")) ||
    22;
  const heightParity = Math.max(2, Math.round(containerCssHeight * dpr)) % 2;
  let isSettled = true;

  for (let i = 0; i < spectrumBarEls.length; i++) {
    const target = spectrumTargets[i] ?? 0;
    const current = spectrumVisuals[i] ?? 0;
    const baseRate = target > current ? spectrumTuning.rise : spectrumTuning.fall;
    const rate = 1 - Math.pow(1 - baseRate, elapsedFrames);
    const next = current + ((target - current) * rate);
    spectrumVisuals[i] = Math.abs(next - target) < 0.002 ? target : next;

    if (Math.abs(spectrumVisuals[i] - target) >= 0.002) {
      isSettled = false;
    }

    const level = spectrumVisuals[i];
    const requestedHeight = Math.max(
      1 / dpr,
      (spectrumTuning.minHeight + (level * spectrumTuning.heightRange)) *
        layoutScaleFactor * layoutMetricScale
    );
    const baseHeight = snapSymmetricSpectrumBarHeight(requestedHeight, dpr, heightParity);
    const scaleY = baseHeight > 0 ? requestedHeight / baseHeight : 1;
    const bar = spectrumBarEls[i];
    bar.style.height = `${baseHeight}px`;
    bar.style.transform = Math.abs(scaleY - 1) < 0.001 ? "scaleY(1)" : `scaleY(${scaleY.toFixed(4)})`;
    bar.style.opacity = spectrumTuning.opacity.toFixed(3);
  }

  if (hasAudioDrivenSpectrum || !isSettled) {
    spectrumAnimationFrame = window.requestAnimationFrame(renderSpectrumFrame);
  } else {
    spectrumAnimationFrame = 0;
    lastSpectrumFrameTime = 0;
  }
}

function setAudioDrivenSpectrum(values) {
  if (!Array.isArray(values) || values.length === 0) {
    spectrumSourceValues = [];
    hasAudioDrivenSpectrum = false;
    layoutEl.classList.remove("spectrum-audio-driven");
    setSpectrumTargetValues([]);
    startSpectrumRenderer();
    return;
  }

  hasAudioDrivenSpectrum = true;
  spectrumSourceValues = values.slice();
  layoutEl.classList.add("spectrum-audio-driven");
  setSpectrumTargetValues(values);
  startSpectrumRenderer();
}

function clearSpectrumBars() {
  hasAudioDrivenSpectrum = false;
  spectrumSourceValues = [];
  setSpectrumTargetValues([]);
  stopSpectrumRenderer();
  layoutEl.classList.remove("spectrum-audio-driven");
  for (let i = 0; i < spectrumBarEls.length; i++) {
    spectrumVisuals[i] = 0;
    const bar = spectrumBarEls[i];
    bar.style.height = "";
    bar.style.transform = "";
    bar.style.opacity = "";
  }
}

function setCoverLoadingState(isLoading) {
  if (!coverEl) {
    return;
  }

  if (coverStateTimer) {
    window.clearTimeout(coverStateTimer);
    coverStateTimer = 0;
  }

  if (isLoading) {
    coverSwitchStartedAt = window.performance.now();
    coverEl.classList.add("switching");
    return;
  }

  const elapsed = coverSwitchStartedAt > 0
    ? window.performance.now() - coverSwitchStartedAt
    : coverSwitchMinVisibleMs;
  const delay = Math.max(0, coverSwitchMinVisibleMs - elapsed);
  coverStateTimer = window.setTimeout(() => {
    coverStateTimer = 0;
    coverSwitchStartedAt = 0;
    coverEl.classList.remove("switching");
  }, delay);
}

function clearCoverUpdateTimer() {
  if (coverUpdateTimer) {
    window.clearTimeout(coverUpdateTimer);
    coverUpdateTimer = 0;
  }
}

function swapCoverImageLayers() {
  const previous = activeCoverImageEl;
  activeCoverImageEl = standbyCoverImageEl;
  standbyCoverImageEl = previous;
}

function clearImageElement(imageEl) {
  if (!imageEl) {
    return;
  }

  imageEl.onload = null;
  imageEl.onerror = null;
  imageEl.style.opacity = "0";
  imageEl.removeAttribute("src");
}

function crossfadeToCoverImage(uri, generation, isAppIcon, onDone) {
  if (!activeCoverImageEl || !standbyCoverImageEl) {
    if (typeof onDone === "function") {
      onDone();
    }
    return;
  }

  const incoming = standbyCoverImageEl;
  const outgoing = activeCoverImageEl;
  incoming.onload = null;
  incoming.onerror = null;
  incoming.style.opacity = "0";
  incoming.src = uri;
  applyCoverSurfaceMode(isAppIcon);

  window.requestAnimationFrame(() => {
    if (generation !== coverGeneration) {
      return;
    }

    incoming.style.opacity = "1";
    outgoing.style.opacity = "0";
    if (coverFallbackEl) {
      coverFallbackEl.style.opacity = "0";
    }
  });

  coverUpdateTimer = window.setTimeout(() => {
    coverUpdateTimer = 0;
    if (generation !== coverGeneration) {
      return;
    }

    clearImageElement(outgoing);
    swapCoverImageLayers();
    currentCoverUri = uri;
    if (coverFallbackEl) {
      coverFallbackEl.style.display = "none";
      coverFallbackEl.style.opacity = "1";
    }
    if (typeof onDone === "function") {
      onDone();
    }
  }, 460);
}

function applyCoverSurfaceMode(isAppIcon) {
  if (!coverEl) {
    return;
  }

  coverEl.classList.remove("tl-placeholder");
  coverEl.classList.toggle("album-art", !isAppIcon);
  coverEl.classList.toggle("app-icon", isAppIcon === true);
  coverEl.style.backgroundColor = "";
}

function applyFallbackCover(text, fallbackColor) {
  if (coverEl) {
    coverEl.classList.remove("app-icon", "album-art");
    coverEl.classList.toggle("tl-placeholder", text === "TL");
    if (text === "TL") coverEl.style.backgroundColor = "";
  }

  if (coverFallbackEl) {
    coverFallbackEl.textContent = text;
  }

  if (coverEl && text !== "TL" && fallbackColor && CSS.supports("color", fallbackColor)) {
    coverEl.style.backgroundColor = fallbackColor;
  }
}

function scheduleFallbackCoverUpdate(text, fallbackColor, onApplied) {
  clearCoverUpdateTimer();
  coverUpdateTimer = window.setTimeout(() => {
    coverUpdateTimer = 0;
    applyFallbackCover(text, fallbackColor);
    if (typeof onApplied === "function") {
      onApplied();
    }
  }, coverSwapDelayMs);
}

function showCoverFallbackLetter(text, fallbackColor) {
  scheduleFallbackCoverUpdate(text, fallbackColor, () => {
    if (coverFallbackEl) {
      coverFallbackEl.style.display = "flex";
      coverFallbackEl.style.opacity = "1";
    }
    clearImageElement(activeCoverImageEl);
    clearImageElement(standbyCoverImageEl);
    currentCoverUri = "";
    setCoverLoadingState(false);
  });
}

function resolveQueuedPresentationFrame(frame) {
  return presentationApi.normalizeFrame(frame?.targetFrame || frame);
}

function applyFrameAfterSearchTransition(frame) {
  const target = resolveQueuedPresentationFrame(frame);
  applyFrame(
    target.current,
    target.next,
    target.progress,
    target.currentLineIndex,
    target.wordScanProgress,
    target.currentTranslation,
    target.nextTranslation,
    target.translationMode,
    target);
}

function applyPendingPresentation(pending) {
  if (pending?.options?.presentation === "spectrum") {
    presentSpectrumFrame(
      pending.frame,
      pending.options.isPlaying,
      pending.options.animateTransition);
    return;
  }

  applyFrameAfterSearchTransition(pending?.frame);
}

function unsupportedTransitionOperation(primitive, operation) {
  throw new RangeError(`Unsupported ${primitive} operation: ${String(operation)}`);
}

function executePatchTransition(_plan, parameters) {
  if (parameters?.operation !== transitionOperations.LYRICS_FRAME) {
    unsupportedTransitionOperation("patchTransition", parameters?.operation);
  }

  applyProgressPatch(parameters.frame);
}

function executeReplaceTransition(_plan, parameters) {
  const frame = parameters?.frame;
  switch (parameters?.operation) {
    case transitionOperations.LYRICS_FRAME:
      applyFrameWithoutTransition(
        frame.current,
        frame.next,
        frame.progress,
        frame.currentLineIndex,
        frame.wordScanProgress,
        frame.currentTranslation,
        frame.nextTranslation,
        frame.translationMode,
        frame);
      return;
    case transitionOperations.SPECTRUM_ENTRY:
      applySpectrumFrame(frame, parameters.isPlaying);
      return;
    case transitionOperations.SPECTRUM_EXIT:
      applySpectrumExitImmediately(frame);
      return;
    default:
      unsupportedTransitionOperation("replaceTransition", parameters?.operation);
  }
}

function executeRollTransition(plan, parameters) {
  if (parameters?.operation !== transitionOperations.LYRICS_FRAME) {
    unsupportedTransitionOperation("rollTransition", parameters?.operation);
  }

  startTransition(parameters.frame, plan.kind);
}

function executeLayerTransition(plan, parameters) {
  const frame = parameters?.frame;
  switch (parameters?.operation) {
    case transitionOperations.SPECTRUM_ENTRY:
      if (isSpectrumEntryRollPlan(plan)) {
        startSpectrumEntryRollTransition(frame, plan);
        if (parameters.isPlaying === false) {
          setAudioDrivenSpectrum(spectrumSilence);
        }
      } else {
        // Preserve the existing ordinary lyrics/message-to-spectrum behavior.
        applySpectrumFrame(frame, parameters.isPlaying);
      }
      return;
    case transitionOperations.SPECTRUM_EXIT:
      startSpectrumExitTransition(frame, plan);
      return;
    default:
      unsupportedTransitionOperation("layerTransition", parameters?.operation);
  }
}

function applyFrameWithoutTransition(
  safeCurrent,
  safeNext,
  progress,
  currentLineIndex,
  wordScanProgress,
  currentTranslation = "",
  nextTranslation = "",
  translationMode = false,
  targetFrame = null) {
  const resolvedTargetFrame = targetFrame || createPresentationFrame({
    current: safeCurrent,
    next: safeNext,
    progress,
    currentLineIndex,
    currentTranslation,
    nextTranslation,
    translationMode
  });
  cancelActiveTransition();
  renderLyricsFrame(resolvedTargetFrame, false);
}

function renderLyricsFrameContent(frame, allowWordScanSmoothing = true) {
  const normalized = presentationApi.normalizeFrame(frame);
  setIncomingLine("");
  setCurrentLine(normalized.current);
  setWordScanProgress(normalized.wordScanProgress, allowWordScanSmoothing);
  setFrameSecondaryLine(normalized);
  updateSecondaryOpacity(normalized.progress);
  lastCurrentLineIndex = normalized.currentLineIndex >= 0
    ? normalized.currentLineIndex
    : -1;
  lastLineProgress = normalized.progress;
  if (normalized.trackId.length > 0) {
    lastTrackId = normalized.trackId;
  }
  return normalized;
}

function renderLyricsFrame(frame, allowWordScanSmoothing = true) {
  const normalized = renderLyricsFrameContent(frame, allowWordScanSmoothing);
  presentationCoordinator.setCurrentFrame(normalized);
  return normalized;
}

function applyProgressPatch(frame) {
  const normalized = presentationApi.normalizeFrame(frame);
  setWordScanProgress(normalized.wordScanProgress);
  setFrameSecondaryLine(normalized);
  updateSecondaryOpacity(normalized.progress);
  lastCurrentLineIndex = normalized.currentLineIndex >= 0
    ? normalized.currentLineIndex
    : -1;
  lastLineProgress = normalized.progress;
  if (normalized.trackId.length > 0) {
    lastTrackId = normalized.trackId;
  }
  presentationCoordinator.setCurrentFrame(normalized);
}

function clearRollEdgeMask() {
  lyricsLayerEl.style.removeProperty("--roll-fade-top-start");
  lyricsLayerEl.style.removeProperty("--roll-fade-top");
  lyricsLayerEl.style.removeProperty("--roll-fade-bottom");
  lyricsLayerEl.style.removeProperty("--roll-fade-bottom-end");
}

function measureRollLineBounds(lineEl, textEl, maskTop) {
  if (textEl && textEl.textContent.trim()) {
    const box = textEl.getBoundingClientRect();
    const style = window.getComputedStyle(textEl);
    if (box.height > 0 && Number.isFinite(box.top) && Number.isFinite(box.bottom)) {
      // Measure the resting line box without its descender padding, before promotion changes its metrics.
      return {
        top: box.top + (Number.parseFloat(style.paddingTop) || 0) - maskTop,
        bottom: box.bottom - (Number.parseFloat(style.paddingBottom) || 0) - maskTop,
        height: box.height
      };
    }
  }

  if (!lineEl) return null;
  const lineBox = lineEl.getBoundingClientRect();
  if (!lineBox || lineBox.height <= 0 || !Number.isFinite(lineBox.top) || !Number.isFinite(lineBox.bottom)) {
    return null;
  }

  // When a row is empty right before a roll (e.g. end of track or single-line searching status),
  // fall back to the row slot's resting text metrics so the entering row is not masked out.
  const lineStyle = window.getComputedStyle(lineEl);
  const textStyle = textEl ? window.getComputedStyle(textEl) : null;
  const padTop = Number.parseFloat(textStyle?.paddingTop) || 0;
  const padBottom = Number.parseFloat(textStyle?.paddingBottom) || 0;
  const fontSize = Number.parseFloat(lineStyle.fontSize);
  const lineHeightPx = typeof lineStyle.lineHeight === "string" && lineStyle.lineHeight.endsWith("px")
    ? Number.parseFloat(lineStyle.lineHeight)
    : NaN;
  const contentHeight = Number.isFinite(lineHeightPx) && lineHeightPx > 0
    ? lineHeightPx
    : (Number.isFinite(fontSize) && fontSize > 0 ? fontSize * 1.12 : lineBox.height);
  const outerHeight = Math.max(padTop + padBottom, Math.min(lineBox.height, contentHeight + padTop + padBottom));
  const outerTop = ((lineBox.top + lineBox.bottom - outerHeight) / 2) - maskTop;
  return {
    top: outerTop + padTop,
    bottom: outerTop + outerHeight - padBottom,
    height: outerHeight
  };
}

function captureRollEdgeMask() {
  clearRollEdgeMask();
  if (root.classList.contains("vertical-taskbar") || prefersReducedMotion()) return;
  const maskBounds = lyricsLayerEl.getBoundingClientRect();
  if (!Number.isFinite(maskBounds.height) || maskBounds.height <= 0) return;
  const isSingleLine = root.classList.contains("single-line");
  let firstBounds = measureRollLineBounds(currentLineEl, currentLineTextEl, maskBounds.top);
  let secondBounds = isSingleLine ? null : measureRollLineBounds(nextLineEl, nextLineTextEl, maskBounds.top);
  if (!isSingleLine && linePitchPx > 0) {
    if (firstBounds && !secondBounds) {
      secondBounds = {
        top: firstBounds.top + linePitchPx,
        bottom: firstBounds.bottom + linePitchPx,
        height: firstBounds.height
      };
    } else if (!firstBounds && secondBounds) {
      firstBounds = {
        top: secondBounds.top - linePitchPx,
        bottom: secondBounds.bottom - linePitchPx,
        height: secondBounds.height
      };
    }
  }
  const bounds = [firstBounds, secondBounds].filter(Boolean);
  if (!bounds.length) return;
  const topGap = Math.max(0, Math.min(maskBounds.height, Math.min(...bounds.map(box => box.top))));
  const bottomEdge = Math.max(topGap, Math.min(maskBounds.height, Math.max(...bounds.map(box => box.bottom))));
  if (bottomEdge <= topGap) return;
  const bottomGap = maskBounds.height - bottomEdge;
  const maxFade = (isSingleLine ? 4 : 2.5) * layoutScaleFactor;
  const balancedFade = topGap > 0 && bottomGap > 0 ? Math.min(topGap, bottomGap, maxFade) : null;
  const topFade = balancedFade ?? Math.min(topGap, maxFade);
  const bottomFade = balancedFade ?? Math.min(bottomGap, maxFade);
  const topStart = Math.max(0, topGap - topFade);
  const bottomEnd = Math.min(maskBounds.height, bottomEdge + bottomFade);
  lyricsLayerEl.style.setProperty("--roll-fade-top-start", `${topStart}px`);
  lyricsLayerEl.style.setProperty("--roll-fade-top", `${topGap}px`);
  lyricsLayerEl.style.setProperty("--roll-fade-bottom", `${bottomEdge}px`);
  lyricsLayerEl.style.setProperty("--roll-fade-bottom-end", `${bottomEnd}px`);
}

function cancelActiveTransition() {
  const wasSpectrumExit = isSpectrumExitTransitionActive();
  presentationCoordinator.cancelTransition();
  trackSwitchSearchTransitionActive = false;
  if (wasSpectrumExit) {
    spectrumExitState = null;
  }
  stopTransitionOpacityAnimation();
  presentationCoordinator.takeLatest();
  clearSpectrumExitStyles();
  trackEl.classList.add("no-anim");
  trackEl.classList.remove("animating", "vertical-roll", "single-line-roll", "stable-promotion");
  clearRollEdgeMask();
  trackEl.classList.remove("translation-pair-animating");
  currentLineEl.classList.remove("leaving");
  nextLineEl.classList.remove("promoting");
  setLineWordScanProgress(nextLineEl, null);
  trackEl.classList.remove("word-scan-transition");
  transitionPromotedLine = "";
  transitionPromotedLineIndex = -1;
  transitionWordScanProgress = null;
  transitionUsesTranslationPair = false;
  setTrackOffset(0);
  currentLineEl.style.opacity = "";
  nextLineEl.style.opacity = "";
  nextLineEl.style.fontSize = "";
  nextLineEl.style.removeProperty("transform");
  nextLineEl.style.removeProperty("--promotion-scale");
  setIncomingLine("");
  incomingLineEl.style.opacity = secondaryOpacity.toFixed(3);
  clearIncomingTranslationPair();
  void trackEl.offsetHeight;
  trackEl.classList.remove("no-anim");
}

function resetForTrackSwitch(
  safeCurrent,
  safeNext,
  progress,
  currentLineIndex,
  trackId,
  wordScanProgress,
  currentTranslation,
  nextTranslation,
  translationMode,
  targetFrame) {
  cancelActiveTransition();
  setTranslationRowStyle(false);
  lastTrackId = trackId;
  lastCurrentLineIndex = -1;
  lastLineProgress = 0;
  setCoverLoadingState(true);

  const target = presentationApi.normalizeFrame(targetFrame || {
    current: safeCurrent,
    next: safeNext,
    progress,
    currentLineIndex,
    trackId,
    currentTranslation,
    nextTranslation,
    translationMode
  });
  const hasLyricFrame = target.scene === presentationApi.SCENES.LYRICS &&
    Number.isInteger(target.currentLineIndex) &&
    target.currentLineIndex >= 0;
  const searchFrame = target.scene === presentationApi.SCENES.SEARCHING
    ? target
    : presentationApi.normalizeFrame({
      scene: presentationApi.SCENES.SEARCHING,
      current: showLyricSearchStatus ? SEARCHING_TEXT : BLANK_SEARCH_TEXT,
      next: " ",
      progress: 0,
      currentLineIndex: -1,
      trackId
    });
  const currentIsSearching = presentationCoordinator.currentFrame.scene ===
    presentationApi.SCENES.SEARCHING;

  if (!currentIsSearching) {
    trackSwitchSearchTransitionActive = true;
    applyFrame(
      searchFrame.current,
      searchFrame.next,
      0,
      -1,
      null,
      "",
      "",
      false,
      searchFrame);
    trackSwitchSearchTransitionActive = presentationCoordinator.isTransitioning;
    if (hasLyricFrame) {
      applyFrameAfterSearchTransition({
        current: safeCurrent,
        next: safeNext,
        progress,
        currentLineIndex,
        wordScanProgress,
        currentTranslation,
        nextTranslation,
        translationMode,
        targetFrame: target
      });
    }
  } else if (target.scene === presentationApi.SCENES.SEARCHING) {
    // A fast switch between tracks can keep the searching scene active. Apply
    // the new metadata frame so the previous track's title cannot linger.
    trackSwitchSearchTransitionActive = true;
    applyFrame(
      searchFrame.current,
      searchFrame.next,
      searchFrame.progress,
      searchFrame.currentLineIndex,
      searchFrame.wordScanProgress,
      searchFrame.currentTranslation,
      searchFrame.nextTranslation,
      searchFrame.translationMode,
      searchFrame);
    trackSwitchSearchTransitionActive = presentationCoordinator.isTransitioning;
  } else {
    presentationCoordinator.setCurrentFrame(searchFrame);
    setSecondaryLine(" ");
    updateSecondaryOpacity(0);
    if (hasLyricFrame) {
      applyFrameAfterSearchTransition({
        current: safeCurrent,
        next: safeNext,
        progress,
        currentLineIndex,
        wordScanProgress,
        currentTranslation,
        nextTranslation,
        translationMode,
        targetFrame: target
      });
    }
  }
}


function runTransitionOpacityAnimation(now) {
  if (!presentationCoordinator.isTransitioning) {
    return;
  }

  const elapsed = Math.max(0, now - transitionStartTime);
  const t = clamp01(elapsed / getActiveStandardTransitionDurationMs());
  const fadeOutE = getFadeOutEase(t);
  const fadeInE = getFadeInEase(t);

  currentLineEl.style.opacity = String(currentLineRestOpacity + ((leavingLineOpacity - currentLineRestOpacity) * fadeOutE));
  nextLineEl.style.opacity = String(transitionBaseNextOpacity + ((currentLineRestOpacity - transitionBaseNextOpacity) * fadeInE));
  if (t < 1) {
    const generation = presentationCoordinator.activeGeneration;
    presentationCoordinator.requestFrame(generation, runTransitionOpacityAnimation);
  }
}

function applyFrame(
  safeCurrent,
  safeNext,
  progress,
  currentLineIndex,
  wordScanProgress,
  currentTranslation = "",
  nextTranslation = "",
  translationMode = false,
  targetFrame = null) {
  const resolvedTargetFrame = targetFrame || createPresentationFrame({
    current: safeCurrent,
    next: safeNext,
    progress,
    currentLineIndex,
    currentTranslation,
    nextTranslation,
    translationMode
  });
  if (presentationCoordinator.isTransitioning) {
    presentationCoordinator.queueLatest(resolvedTargetFrame);
    const updatesPromotedLine = transitionPromotedLineIndex >= 0
      ? currentLineIndex === transitionPromotedLineIndex
      : safeCurrent === transitionPromotedLine;
    if (updatesPromotedLine) {
      updateTransitionWordScanProgress(wordScanProgress);
    }
    return;
  }

  const plan = presentationPlanner.plan(
    presentationCoordinator.currentFrame,
    resolvedTargetFrame,
    {
      animateTransition: true,
      reducedMotion: prefersReducedMotion()
    });
  const normalized = presentationApi.normalizeFrame(resolvedTargetFrame);
  transitionDispatcher.execute(plan, {
    operation: transitionOperations.LYRICS_FRAME,
    frame: normalized
  });
}

function updateMetrics() {
  if (presentationCoordinator.isTransitioning) {
    metricsUpdatePending = true;
    return;
  }

  metricsUpdatePending = false;
  // Exclude the host-provided descender buffer from row metrics.
  const vertical = root.classList.contains("vertical-taskbar");
  const textScaled = layoutMetricScale < 1 - 0.0001;
  const viewportBounds = textScaled ? viewportEl.getBoundingClientRect() : null;
  const measuredViewportHeight = (vertical ? viewportBounds?.width : viewportBounds?.height) ||
    (vertical ? viewportEl.clientWidth : viewportEl.clientHeight) || 30;
  const rows = root.classList.contains("single-line") ? 1 : 2;
  const minimumHostHeight = rows;
  const descenderBuffer = viewportDescenderBufferPx * layoutMetricScale;
  const hostHeight = Math.max(minimumHostHeight, measuredViewportHeight - (vertical ? 0 : descenderBuffer));
  rowHeightPx = textScaled ? alignDownToPhysicalPixel(hostHeight / rows) : Math.max(1, Math.floor(hostHeight / rows));
  rowGapPx = rows === 1 ? 0 : Math.max(0, hostHeight - (rowHeightPx * 2));
  linePitchPx = rowHeightPx + rowGapPx;
  const currentSizeMax = Math.max(11.2 * layoutScaleFactor, rowHeightPx * 0.92);
  currentSize = Math.min(requestedFontSize, currentSizeMax);
  if (textScaled) {
    const metric = name => Number.parseFloat(root.style.getPropertyValue(name)) || 0;
    const offset = vertical ? 0 : Math.max(metric("--primary-offset-y"), rows === 2 ? metric("--secondary-offset-y") : 0);
    // Fit the last row's centered line box, downward offset and descender buffer.
    const rowBudget = rowHeightPx + (vertical ? 0 : 2 * (descenderBuffer - offset)) - metric("--line-text-padding-bottom");
    const fittedSize = Math.floor(Math.max(0, rowBudget / 1.12) * 100) / 100;
    currentSize = Math.min(currentSize, fittedSize);
  }
  const nextSize = rows === 1
    ? currentSize
    : Math.min(currentSize, Math.max(9 * layoutScaleFactor, currentSize * 0.92));
  root.style.setProperty("--row-height", `${rowHeightPx}px`);
  root.style.setProperty("--row-gap", `${rowGapPx}px`);
  root.style.setProperty("--line-pitch", `${linePitchPx}px`);
  root.style.setProperty("--current-size", `${currentSize.toFixed(2)}px`);
  root.style.setProperty("--next-size", `${nextSize.toFixed(2)}px`);
  setTrackOffset(0);
  refreshLineHorizontalScroll(currentLineEl);
}

function finalizeTransition(targetFrame) {
  const incomingEndOpacity = Number.parseFloat(window.getComputedStyle(incomingLineEl).opacity || "0.72");
  trackSwitchSearchTransitionActive = false;

  // Freeze transitions while swapping layers to avoid visible "grow then shrink" rebound.
  trackEl.classList.add("no-anim");
  stopTransitionOpacityAnimation();
  currentLineEl.style.opacity = String(leavingLineOpacity);
  nextLineEl.style.opacity = String(currentLineRestOpacity);
  void trackEl.offsetHeight;
  setCurrentLine(targetFrame.current);
  setWordScanProgress(transitionWordScanProgress, false);
  setFrameSecondaryLine(targetFrame);
  setLineWordScanProgress(nextLineEl, null);
  setIncomingLine("");
  trackEl.classList.remove("animating", "vertical-roll", "single-line-roll", "stable-promotion");
  clearRollEdgeMask();
  currentLineEl.classList.remove("leaving");
  nextLineEl.classList.remove("promoting");
  trackEl.classList.remove("word-scan-transition");
  transitionPromotedLine = "";
  transitionPromotedLineIndex = -1;
  transitionWordScanProgress = null;
  transitionUsesTranslationPair = false;
  setTrackOffset(0);
  // Reset inline opacity channels while transitions are disabled; otherwise a brief flash can appear.
  currentLineEl.style.opacity = "";
  nextLineEl.style.opacity = "";
  if (!targetFrame.showsTranslation) {
    secondaryOpacity = Number.isFinite(incomingEndOpacity) ? incomingEndOpacity : 0.72;
  }
  incomingLineEl.style.opacity = "";
  nextLineEl.style.fontSize = "";
  nextLineEl.style.removeProperty("transform");
  nextLineEl.style.removeProperty("--promotion-scale");
  updateSecondaryOpacity(targetFrame.progress);
  void trackEl.offsetHeight;
  trackEl.classList.remove("no-anim");
  presentationCoordinator.setCurrentFrame(targetFrame);
  lastLineProgress = targetFrame.progress;
  if (targetFrame.currentLineIndex >= 0) {
    lastCurrentLineIndex = targetFrame.currentLineIndex;
  }
  if (metricsUpdatePending) {
    updateMetrics();
  }

  const pending = presentationCoordinator.takeLatest();
  if (pending) {
    applyPendingPresentation(pending);
  }
}

function startTransition(targetFrame, kind) {
  if (presentationCoordinator.isTransitioning) {
    presentationCoordinator.queueLatest(targetFrame);
    return;
  }

  captureRollEdgeMask();
  const singleLine = root.classList.contains("single-line");
  if (kind === presentationApi.TRANSITIONS.TRANSLATION_PAIR_ROLL && !singleLine) {
    setTranslationRowStyle(true);
    startTranslationPairTransition(targetFrame);
    return;
  }

  setTranslationRowStyle(singleLine && targetFrame.translationMode);
  startStandardTransition(targetFrame);
}

function finalizeTranslationPairTransition(targetFrame) {
  trackEl.classList.add("no-anim");
  incomingTranslationPairEl.classList.add("no-anim");
  stopTransitionOpacityAnimation();
  setCurrentLine(targetFrame.current);
  setWordScanProgress(transitionWordScanProgress, false);
  setFrameSecondaryLine(targetFrame);
  setLineWordScanProgress(nextLineEl, null);
  trackEl.classList.remove("translation-pair-animating", "animating", "word-scan-transition", "vertical-roll", "single-line-roll", "stable-promotion");
  clearRollEdgeMask();
  currentLineEl.classList.remove("leaving");
  nextLineEl.classList.remove("promoting");
  transitionPromotedLine = "";
  transitionPromotedLineIndex = -1;
  transitionWordScanProgress = null;
  transitionUsesTranslationPair = false;
  setTrackOffset(0);
  currentLineEl.style.opacity = "";
  nextLineEl.style.opacity = "";
  clearIncomingTranslationPair();
  updateSecondaryOpacity(targetFrame.progress);
  void trackEl.offsetHeight;
  trackEl.classList.remove("no-anim");
  presentationCoordinator.setCurrentFrame(targetFrame);
  lastLineProgress = targetFrame.progress;
  if (targetFrame.currentLineIndex >= 0) {
    lastCurrentLineIndex = targetFrame.currentLineIndex;
  }
  if (metricsUpdatePending) {
    updateMetrics();
  }

  const pending = presentationCoordinator.takeLatest();
  if (pending) {
    applyPendingPresentation(pending);
  }
}

function startTranslationPairTransition(targetFrame) {
  const durationMs = translationPairTransitionDurationMs || presentationApi.DEFAULT_DURATION_MS.translationPairRoll;
  transitionUsesTranslationPair = true;
  trackEl.classList.toggle("vertical-roll", root.classList.contains("vertical-taskbar"));
  transitionPromotedLine = toDisplayLine(targetFrame.current, SEARCHING_TEXT);
  transitionPromotedLineIndex = targetFrame.currentLineIndex;
  transitionWordScanProgress = targetFrame.wordScanProgress;
  stopTransitionOpacityAnimation();

  const context = presentationCoordinator.beginTransition(
    {
      kind: presentationApi.TRANSITIONS.TRANSLATION_PAIR_ROLL,
      durationMs
    },
    {
      complete: () => finalizeTranslationPairTransition(targetFrame)
    });
  trackEl.classList.add("no-anim");
  trackEl.classList.toggle("stable-promotion",
    !root.classList.contains("vertical-taskbar") && !root.classList.contains("single-line"));
  trackEl.classList.remove("animating", "translation-pair-animating");
  currentLineEl.classList.remove("leaving");
  nextLineEl.classList.remove("promoting");
  setTrackOffset(0);
  clearIncomingTranslationPair();
  incomingTranslationPairEl.classList.add("preparing", "no-anim");
  setIncomingTranslationPair(targetFrame);
  currentLineEl.style.opacity = "";
  nextLineEl.style.opacity = "";
  void incomingTranslationPairEl.offsetHeight;
  trackEl.classList.remove("no-anim");
  incomingTranslationPairEl.classList.remove("no-anim");

  let hasFinished = false;
  let rollStarted = false;
  const finish = () => {
    if (hasFinished) {
      return;
    }

    hasFinished = true;
    context.finish();
  };
  const onTransitionEnd = (event) => {
    if (!rollStarted || !event || event.target !== trackEl || event.propertyName !== "transform") {
      return;
    }

    finish();
  };

  context.listenTransitionEnd(trackEl, onTransitionEnd);
  context.requestFrame(() => {
    if (!context.isCurrent()) {
      return;
    }

    incomingTranslationPairEl.classList.remove("preparing");
    incomingTranslationPairEl.classList.add("entering");
    trackEl.classList.add("translation-pair-animating", "animating");
    context.requestFrame(() => {
      if (!context.isCurrent()) {
        return;
      }

      rollStarted = true;
      setTrackOffset(2);
      if (prefersReducedMotion()) {
        context.requestFrame(finish);
      }
    });
  });
  context.scheduleFallback(finish, durationMs + 120);
}

function startStandardTransition(targetFrame) {
  transitionUsesTranslationPair = false;
  const isSingleLine = root.classList.contains("single-line");
  trackEl.classList.toggle("vertical-roll", root.classList.contains("vertical-taskbar"));
  trackEl.classList.toggle("single-line-roll", isSingleLine);
  const promoted = toDisplayLine(targetFrame.current, SEARCHING_TEXT);
  transitionPromotedLine = promoted;
  transitionPromotedLineIndex = targetFrame.currentLineIndex;
  transitionWordScanProgress = targetFrame.wordScanProgress;
  const nextStyle = window.getComputedStyle(nextLineEl);
  const visibleNextOpacity = Number.parseFloat(nextStyle.opacity);
  transitionBaseNextOpacity = Number.isFinite(visibleNextOpacity) ? clamp01(visibleNextOpacity) : secondaryOpacity;
  const nextFontSize = Number.parseFloat(nextStyle.fontSize || "12");
  const currentFontSize = Number.parseFloat(window.getComputedStyle(currentLineEl).fontSize || "13");
  const promotionStartScale = !isSingleLine && currentFontSize > 0
    ? clamp01(nextFontSize / currentFontSize)
    : 1;
  transitionStartTime = 0;
  stopTransitionOpacityAnimation();

  const activeRollDurationMs = getActiveStandardTransitionDurationMs();
  const context = presentationCoordinator.beginTransition(
    {
      kind: presentationApi.TRANSITIONS.SINGLE_ROLL,
      durationMs: activeRollDurationMs
    },
    {
      complete: () => finalizeTransition(targetFrame)
    });

  // Render with final font metrics from the start, then animate only the visual scale.
  trackEl.classList.add("no-anim");
  trackEl.classList.toggle("stable-promotion",
    !root.classList.contains("vertical-taskbar") && !root.classList.contains("single-line"));
  trackEl.classList.remove("animating");
  currentLineEl.classList.remove("leaving");
  nextLineEl.classList.remove("promoting");
  setTrackOffset(0);
  setLineText(nextLineEl, nextLineTextEl, nextLineScanTextEl, promoted);
  setIncomingLine(getFrameSecondaryLine(targetFrame), targetFrame.showsTranslation);
  // Seed both channels before .leaving is applied. The RAF loop owns opacity
  // during this roll, so CSS must not expose its leaving opacity for one frame.
  currentLineEl.style.opacity = String(currentLineRestOpacity);
  nextLineEl.style.opacity = String(transitionBaseNextOpacity);
  nextLineEl.style.fontSize = `${currentFontSize.toFixed(3)}px`;
  if (isSingleLine) {
    nextLineEl.style.removeProperty("--promotion-scale");
    nextLineEl.style.removeProperty("transform");
  } else {
    nextLineEl.style.setProperty("--promotion-scale", promotionStartScale.toFixed(6));
    nextLineEl.style.transform = "translateY(0px) scale(var(--promotion-scale))";
  }
  updateTransitionWordScanProgress(targetFrame.wordScanProgress, false);
  incomingLineEl.style.opacity = targetFrame.showsTranslation ? "1" : secondaryOpacity.toFixed(3);
  void trackEl.offsetHeight;
  trackEl.classList.remove("no-anim");

  let rollStarted = false;
  const onTransitionEnd = (event) => {
    // A queued successor can be prepared before all of the preceding roll's
    // end events have dispatched. Ignore those events until this roll starts.
    if (!rollStarted || !event || event.propertyName !== "transform" ||
        (event.target !== trackEl && event.target !== nextLineEl)) {
      return;
    }

    // Both transforms start together. The first end event must not tear down
    // the other transform if the browser is still running it.
    const transformStillRunning = [trackEl, nextLineEl].some(element =>
      element.getAnimations?.().some(animation =>
        animation.transitionProperty === "transform" &&
        animation.playState !== "finished" && animation.playState !== "idle"));
    if (transformStillRunning) {
      return;
    }

    context.finish();
  };

  context.listenTransitionEnd(trackEl, onTransitionEnd);
  context.requestFrame(() => {
    if (!context.isCurrent()) {
      return;
    }

    rollStarted = true;
    transitionStartTime = window.performance.now();
    context.requestFrame(runTransitionOpacityAnimation);
    currentLineEl.classList.add("leaving");
    nextLineEl.classList.add("promoting");
    if (!isSingleLine) {
      nextLineEl.style.setProperty("--promotion-scale", "1");
      nextLineEl.style.removeProperty("transform");
    }
    trackEl.classList.add("animating");
    setTrackOffset(1);
  });
  context.scheduleFallback(context.finish, activeRollDurationMs + 120);
}

function applySpectrumFrame(targetFrame, isPlaying) {
  cancelActiveTransition();
  spectrumExitState = null;
  clearSpectrumExitStyles();
  setTranslationRowStyle(false);
  clearSpectrumTransitionStyles();
  setWordScanProgress(null, false);
  setSecondaryLine(" ");
  setIncomingLine("");
  lastCurrentLineIndex = -1;
  lastLineProgress = 0;
  setDisplayMode(true);
  if (isPlaying === false) {
    setAudioDrivenSpectrum(spectrumSilence);
  }
  presentationCoordinator.setCurrentFrame(targetFrame);
}

function cancelSpectrumPresentationIfActive() {
  if (!isSpectrumEntryRollPlan(presentationCoordinator.activeTransition?.plan)) {
    return;
  }

  cancelActiveTransition();
  clearSpectrumTransitionStyles();
  setDisplayMode(false);
}

function presentSpectrumFrame(targetFrame, isPlaying, animateTransition) {
  if (trackSwitchSearchTransitionActive && presentationCoordinator.isTransitioning) {
    presentationCoordinator.queueLatest(targetFrame, {
      presentation: "spectrum",
      isPlaying,
      animateTransition
    });
    return;
  }

  if (!isSpectrumMode) {
    clearSpectrumBars();
  }
  const plan = presentationPlanner.plan(
    presentationCoordinator.currentFrame,
    targetFrame,
    {
      animateTransition,
      reducedMotion: prefersReducedMotion()
    });
  transitionDispatcher.execute(plan, {
    operation: transitionOperations.SPECTRUM_ENTRY,
    frame: targetFrame,
    isPlaying,
    animateTransition
  });
}

function updateLayoutPixelMetrics() {
  const rasterScale = Number(window.devicePixelRatio) || 1;
  // WPF geometry is in DIP, while CSS pixels also include Windows text scaling.
  // Convert geometry once; requestedFontSize stays in CSS so text can grow.
  layoutMetricScale = hostPixelsPerDip > 0 ? hostPixelsPerDip / rasterScale : 1;
  for (const [name, value] of hostPixelMetrics) {
    root.style.setProperty(name, `${value * layoutMetricScale}px`);
  }
  const coverSize = hostPixelMetrics.get("--cover-size");
  const vertical = root.classList.contains("vertical-taskbar");
  const bounds = layoutEl.getBoundingClientRect();
  const crossAxis = vertical ? bounds.width || layoutEl.clientWidth : bounds.height || layoutEl.clientHeight;
  if (coverSize > 0 && crossAxis > 0) {
    const padding = vertical ? 2 * (hostPixelMetrics.get("--layout-padding-inline") || 0) : viewportDescenderBufferPx;
    const fittedCover = Math.max(0, Math.min(coverSize * layoutMetricScale, crossAxis - padding * layoutMetricScale));
    root.style.setProperty("--cover-size", `${fittedCover}px`);
  }
}

function updateResponsiveLayout() {
  updateLayoutPixelMetrics();
  updateMetrics();
  updateSpectrumGeometry();
}

updateResponsiveLayout();
setTranslationRowStyle(false);
setCurrentLine(displayedCurrent);
setWordScanProgress(null);
setSecondaryLine(displayedNext);
setIncomingLine("");
updateSecondaryOpacity(0);
presentationCoordinator.setCurrentFrame(createPresentationFrame({
  current: displayedCurrent,
  next: displayedNext,
  progress: 0,
  currentLineIndex: -1,
  trackId: "",
  isPureMusic: false,
  isPlaying: false,
  translationMode: false
}));

if (typeof ResizeObserver !== "undefined") {
  const layoutObserver = new ResizeObserver(updateResponsiveLayout);
  layoutObserver.observe(layoutEl);
  layoutObserver.observe(viewportEl);
} else {
  window.addEventListener("resize", updateResponsiveLayout);
}

if (document.fonts?.ready) {
  document.fonts.ready.then(updateResponsiveLayout).catch(() => {});
}

const lyricsApi = {
  setLyrics(
    current,
    next,
    progress,
    currentLineIndex,
    trackId,
    isPureMusic,
    isPlaying,
    wordScanProgress,
    currentTranslation,
    nextTranslation,
    translationMode,
    animateTransition = true,
    scene = null) {
    const wasPlaying = isPlaybackPlaying;
    const nextIsPlaying = Boolean(isPlaying);
    const displayCurrent = toDisplayLine(current, fallbackDisplayConfigured ? " " : SEARCHING_TEXT);
    const displayNext = toDisplayLine(next, " ");
    const suppressSearchPrompt = !showLyricSearchStatus &&
      (scene === presentationApi.SCENES.SEARCHING || (!scene && isSearchingLine(displayCurrent)));
    const safeCurrent = suppressSearchPrompt && isSearchingLine(displayCurrent) ? BLANK_SEARCH_TEXT : displayCurrent;
    const safeNext = suppressSearchPrompt && isSearchingLine(displayNext) ? BLANK_SEARCH_TEXT : displayNext;
    const safeCurrentTranslation = toDisplayLine(currentTranslation, " ");
    const safeNextTranslation = toDisplayLine(nextTranslation, " ");
    const useTranslationPair = Boolean(translationMode);
    const p = clamp01(progress);
    const lineIndex = Number(currentLineIndex);
    const normalizedTrackId = normalizeTrackId(trackId);
    updateWordScanFreezeState(
      wasPlaying,
      nextIsPlaying,
      normalizedTrackId,
      lineIndex,
      wordScanProgress);
    isPlaybackPlaying = nextIsPlaying;
    const targetFrame = createPresentationFrame({
      scene: suppressSearchPrompt ? presentationApi.SCENES.SEARCHING : scene,
      current: safeCurrent,
      next: safeNext,
      progress: p,
      currentLineIndex: lineIndex,
      trackId: normalizedTrackId,
      isPureMusic: Boolean(isPureMusic),
      isPlaying,
      wordScanProgress,
      currentTranslation: safeCurrentTranslation,
      nextTranslation: safeNextTranslation,
      translationMode: useTranslationPair
    });
    const shouldShowSpectrum = targetFrame.scene === presentationApi.SCENES.SPECTRUM;

    if (shouldShowSpectrum) {
      latestRegionFrame = targetFrame;
      if (normalizedTrackId.length > 0) {
        lastTrackId = normalizedTrackId;
      }
      presentSpectrumFrame(targetFrame, isPlaying, animateTransition);
      return;
    }

    if (!suppressSearchPrompt && shouldKeepStableContentForSameTrackSearch(targetFrame)) {
      return;
    }
    latestRegionFrame = targetFrame;

    if (presentationCoordinator.currentFrame.scene === presentationApi.SCENES.SPECTRUM ||
        isSpectrumExitTransitionActive()) {
      const plan = presentationPlanner.plan(
        presentationCoordinator.currentFrame,
        targetFrame,
        {
          animateTransition,
          reducedMotion: prefersReducedMotion()
        });
      transitionDispatcher.execute(plan, {
        operation: transitionOperations.SPECTRUM_EXIT,
        frame: targetFrame,
        isPlaying,
        animateTransition
      });
      return;
    }

    cancelSpectrumPresentationIfActive();
    setDisplayMode(false);
    clearSpectrumBars();

    if (targetFrame.scene === presentationApi.SCENES.NO_PLAYBACK &&
        presentationCoordinator.isTransitioning) {
      cancelActiveTransition();
    }

    if (animateTransition === false) {
      const plan = presentationPlanner.plan(
        presentationCoordinator.currentFrame,
        targetFrame,
        { animateTransition: false });
      transitionDispatcher.execute(plan, {
        operation: transitionOperations.LYRICS_FRAME,
        frame: targetFrame
      });
      return;
    }

    if (normalizedTrackId.length > 0 && normalizedTrackId !== lastTrackId) {
      resetForTrackSwitch(
        safeCurrent,
        safeNext,
        p,
        lineIndex,
        normalizedTrackId,
        wordScanProgress,
        safeCurrentTranslation,
        safeNextTranslation,
        useTranslationPair,
        targetFrame);
      return;
    }

    if (normalizedTrackId.length > 0) {
      lastTrackId = normalizedTrackId;
    }

    applyFrame(
      safeCurrent,
      safeNext,
      p,
      lineIndex,
      wordScanProgress,
      safeCurrentTranslation,
      safeNextTranslation,
      useTranslationPair,
      targetFrame);
  },

  setSpectrum(values) {
    if (!isSpectrumMode) {
      return;
    }

    if (Array.isArray(values) && values.length > 0) {
      requestedSpectrumBarCount = Math.max(8, Math.min(32, values.length));
    }
    setAudioDrivenSpectrum(values);
    updateSpectrumGeometry();
  },

  setSpectrumTuning(payload) {
    if (!payload || typeof payload !== "object") {
      return;
    }

    requestedSpectrumBarCount = Math.max(8, Math.min(32,
      Math.round(Number(payload.barCount) || requestedSpectrumBarCount)));
    updateSpectrumGeometry();
    spectrumTuning.rise = Math.max(0.02, Math.min(1, Number(payload.rise) || spectrumTuning.rise));
    spectrumTuning.fall = Math.max(0.02, Math.min(1, Number(payload.fall) || spectrumTuning.fall));
    spectrumTuning.minHeight = Math.max(1, Math.min(18, Number(payload.minHeight) || spectrumTuning.minHeight));
    spectrumTuning.heightRange = Math.max(2, Math.min(40, Number(payload.heightRange) || spectrumTuning.heightRange));
    spectrumTuning.opacity = Math.max(0.2, Math.min(1, Number(payload.opacity) || spectrumTuning.opacity));
    if (isSpectrumMode) {
      startSpectrumRenderer();
    }
  },

  setCover(dataUri, fallbackText, fallbackColor, fallbackIconDataUri, diagnosticTrackId) {
    const uri = (dataUri ?? "").toString().trim();
    const iconUri = (fallbackIconDataUri ?? "").toString().trim();
    const requestedText = toDisplayLine(fallbackText, "TL").toUpperCase();
    const text = requestedText === "TL" ? "TL" : requestedText.slice(0, 1);
    const trackId = (diagnosticTrackId ?? "").toString();
    const isAppIcon = uri.length === 0 && iconUri.length > 0;
    const visualUri = isAppIcon ? iconUri : uri;
    const generation = ++coverGeneration;
    clearCoverUpdateTimer();

    if (visualUri.length > 0 && visualUri === currentCoverUri) {
      setCoverLoadingState(false);
      return;
    }

    setCoverLoadingState(true);

    if (visualUri.length > 0) {
      const preloader = new Image();
      preloader.onload = () => {
        if (generation !== coverGeneration) {
          return;
        }

        crossfadeToCoverImage(visualUri, generation, isAppIcon, () => setCoverLoadingState(false));
      };
      preloader.onerror = () => {
        if (generation !== coverGeneration) {
          return;
        }

        if (uri.length > 0) {
          const mimeSeparatorIndex = uri.indexOf(";");
          const mime = uri.startsWith("data:") && mimeSeparatorIndex > 5
            ? uri.slice(5, mimeSeparatorIndex)
            : "";
          try {
            window.taskbarLyricsBridge.post("coverDecodeError", {
              trackId,
              mime,
              uriLength: uri.length,
              generation
            });
          } catch {
            // Diagnostics must not interrupt the fallback transition.
          }
        }

        showCoverFallbackLetter(text, fallbackColor);
      };
      window.setTimeout(() => {
        if (generation !== coverGeneration) {
          return;
        }

        preloader.src = visualUri;
      }, coverSwapDelayMs);
      return;
    }

    showCoverFallbackLetter(text, fallbackColor);
  },

  applyStyle(payload) {
    if (!payload || typeof payload !== "object") {
      return;
    }

    showLyricSearchStatus = payload.showLyricSearchStatus !== false;
    fallbackDisplayConfigured = payload.fallbackDisplayConfigured === true;

    if (payload.coverTheme === "light" || payload.coverTheme === "dark") {
      root.dataset.coverTheme = payload.coverTheme;
    }

    if (root.classList.contains("single-line") !== (payload.singleLine === true) ||
        root.classList.contains("vertical-taskbar") !== (payload.verticalTaskbar === true)) cancelActiveTransition();
    root.classList.toggle("single-line", payload.singleLine === true);
    root.classList.toggle("vertical-taskbar", payload.verticalTaskbar === true);

    root.style.setProperty("--font-family", payload.fontFamily || "\"SF Pro Display\", \"Segoe UI Variable Display\", \"Segoe UI Variable Text\", \"Microsoft YaHei UI\", sans-serif");
    applyLyricsTextAlignment(payload.textAlignment);
    root.dataset.coverPosition = payload.coverPosition === "Right" ? "Right" : "Left";
    root.classList.toggle("floating-controls-enabled", payload.floatingControlPanel === true && payload.enableControlPanel !== false);
    root.classList.toggle("floating-input-passthrough", root.classList.contains("floating-controls-enabled") && payload.floatingInputPassthrough === true);
    setFloatingLockState(root.classList.contains("floating-locked"), root.classList.contains("floating-lock-hovered"));
    const layoutScalePercent = Number(payload.layoutScalePercent);
    if (Number.isFinite(layoutScalePercent) && layoutScalePercent > 0) {
      layoutScaleFactor = layoutScalePercent / 100;
    }
    requestedFontSize = Number(payload.fontSize) || 13;
    const hostScale = Number(payload.hostPixelsPerDip);
    if (Number.isFinite(hostScale) && hostScale > 0) hostPixelsPerDip = hostScale;
    root.style.setProperty("--font-size", `${requestedFontSize}px`);
    root.style.setProperty("--font-weight", window.taskbarLyricsState.normalizeWeight(payload.fontWeight));
    root.classList.toggle("cover-hidden", payload.showCover === false);
    clearPanelHover();
    panelTriggerEnabled = payload.enableControlPanel !== false;
    panelTriggerMethod = payload.controlPanelTriggerMethod === "Click" ? "Click" : "Hover";
    panelTriggerCover = payload.controlPanelTriggerCover !== false;
    panelTriggerLyrics = payload.controlPanelTriggerLyrics !== false;
    panelShellEl?.classList.toggle("panel-trigger-both", bothPanelAreasEnabled());
    if (panelLyricsEl) {
      const enabled = panelAreaEnabled("Lyrics");
      panelLyricsEl.classList.toggle("panel-trigger", enabled);
      for (const [name, value] of [["role", "button"], ["tabindex", "0"], ["aria-label", window.taskbarLyricsI18n.t("UI_ExpandPlaybackControls")], ["aria-expanded", coverEl?.getAttribute("aria-expanded") || "false"]]) {
        if (enabled) panelLyricsEl.setAttribute(name, value);
        else panelLyricsEl.removeAttribute(name);
      }
    }
    if (coverEl) {
      coverEl.disabled = !panelTriggerEnabled || !root.classList.contains("floating-controls-enabled") && !panelTriggerCover;
      coverEl.classList.toggle("panel-click-trigger", panelTriggerMethod === "Click" && panelAreaEnabled("Cover"));
      if (!panelTriggerEnabled || payload.showCover === false && !panelAreaEnabled("Lyrics")) setControlPanelOpen(false);
    }

    const coverSize = Number(payload.coverSize);
    if (Number.isFinite(coverSize) && coverSize > 0) {
      hostPixelMetrics.set("--cover-size", coverSize);
    }
    const coverGap = Number(payload.coverGap);
    if (Number.isFinite(coverGap) && coverGap >= 0) {
      hostPixelMetrics.set("--cover-gap", coverGap);
    }
    const coverCornerRadius = Number(payload.coverCornerRadius);
    if (Number.isFinite(coverCornerRadius) && coverCornerRadius >= 0) {
      hostPixelMetrics.set("--cover-radius", coverCornerRadius);
    }

    const descenderBuffer = Number(payload.viewportDescenderBuffer);
    if (Number.isFinite(descenderBuffer) && descenderBuffer >= 0) {
      viewportDescenderBufferPx = descenderBuffer;
    }
    hostPixelMetrics.set("--viewport-descender-buffer", viewportDescenderBufferPx);

    const lyricsPaneHeight = Number(payload.lyricsPaneHeight);
    if (Number.isFinite(lyricsPaneHeight) && lyricsPaneHeight > 0) {
      hostPixelMetrics.set("--lyrics-pane-height", lyricsPaneHeight);
    } else {
      hostPixelMetrics.delete("--lyrics-pane-height");
      root.style.removeProperty("--lyrics-pane-height");
    }

    const pixelMetrics = {
      layoutHorizontalPadding: "--layout-padding-inline",
      lyricsPaneTopPadding: "--lyrics-pane-padding-top",
      lyricsPaneRightPadding: "--lyrics-pane-padding-right",
      lyricsPaneLeftPadding: "--lyrics-pane-padding-left",
      primaryOffsetY: "--primary-offset-y",
      secondaryOffsetY: "--secondary-offset-y",
      lineTextBottomPadding: "--line-text-padding-bottom",
      surfaceRadius: "--surface-radius",
      layerTransitionOffset: "--layer-transition-offset",
      coverFallbackFontSize: "--cover-fallback-font-size",
      spectrumWidth: "--spectrum-width",
      spectrumHeight: "--spectrum-height",
      spectrumGap: "--spectrum-gap",
      spectrumBarWidth: "--spectrum-bar-width",
      spectrumBarHeight: "--spectrum-bar-height",
      spectrumLowHeight: "--spectrum-low-height",
      spectrumHighHeight: "--spectrum-high-height",
      spectrumMiddleHeight: "--spectrum-middle-height"
    };
    Object.entries(pixelMetrics).forEach(([payloadKey, cssVariable]) => {
      const value = Number(payload[payloadKey]);
      if (Number.isFinite(value) && value >= 0) {
        hostPixelMetrics.set(cssVariable, value);
      }
    });
    const spectrumBarWidth = Number(payload.spectrumBarWidth);
    if (Number.isFinite(spectrumBarWidth) && spectrumBarWidth > 0) {
      requestedSpectrumBarWidthPx = spectrumBarWidth;
    }
    const spectrumGap = Number(payload.spectrumGap);
    if (Number.isFinite(spectrumGap) && spectrumGap >= 0) {
      requestedSpectrumGapPx = spectrumGap;
    }
    updateResponsiveLayout();

    configureLyricForeground(payload);

    if (payload.surfaceColor && CSS.supports("background-color", payload.surfaceColor)) {
      root.style.setProperty("--surface-color", payload.surfaceColor);
    }

    if (payload.surfaceShadow && CSS.supports("box-shadow", payload.surfaceShadow)) {
      root.style.setProperty("--surface-shadow", payload.surfaceShadow);
    }

    if (payload.textShadow && CSS.supports("text-shadow", payload.textShadow)) {
      root.style.setProperty("--text-shadow", payload.textShadow);
    }

    if (typeof payload.rollTimingFunction === "string" &&
        CSS.supports("transition-timing-function", payload.rollTimingFunction)) {
      root.style.setProperty("--roll-easing", payload.rollTimingFunction);
    }

    const rollDurationMs = Number(payload.rollDurationMs);
    if (Number.isFinite(rollDurationMs) && rollDurationMs >= 200 && rollDurationMs <= 1200) {
      transitionDurationMs = Math.round(rollDurationMs);
      root.style.setProperty("--roll-duration", `${transitionDurationMs}ms`);
    }

    if (typeof payload.singleLineRollTimingFunction === "string" &&
        CSS.supports("transition-timing-function", payload.singleLineRollTimingFunction)) {
      root.style.setProperty("--single-line-roll-easing", payload.singleLineRollTimingFunction);
    }

    const singleLineRollDurationMs = Number(payload.singleLineRollDurationMs);
    if (Number.isFinite(singleLineRollDurationMs) && singleLineRollDurationMs >= 200 && singleLineRollDurationMs <= 1200) {
      singleLineTransitionDurationMs = Math.round(singleLineRollDurationMs);
      root.style.setProperty("--single-line-roll-duration", `${singleLineTransitionDurationMs}ms`);
    }

    if (typeof payload.translationRollTimingFunction === "string" &&
        CSS.supports("transition-timing-function", payload.translationRollTimingFunction)) {
      root.style.setProperty("--translation-roll-easing", payload.translationRollTimingFunction);
    }

    const translationRollDurationMs = Number(payload.translationRollDurationMs);
    if (Number.isFinite(translationRollDurationMs) && translationRollDurationMs >= 200 && translationRollDurationMs <= 1200) {
      translationPairTransitionDurationMs = Math.round(translationRollDurationMs);
      root.style.setProperty("--translation-roll-duration", `${translationPairTransitionDurationMs}ms`);
    }
  }
};

window.taskbarLyrics = {
  receive(message) {
    if (message?.version !== 1 || !message.type) return;
    const payload = message.payload;
    switch (message.type) {
      case "lyrics":
        if (regionPhase === "exiting" || regionPhase === "hidden") break;
        lyricsApi.setLyrics(
          payload?.current,
          payload?.next,
          payload?.progress,
          payload?.currentLineIndex,
          payload?.trackId,
          payload?.isPureMusic,
          payload?.isPlaying,
          payload?.wordScanProgress,
          payload?.currentTranslation,
          payload?.nextTranslation,
          payload?.translationMode,
          regionPhase === "visible" ? payload?.animateTransition : false,
          payload?.scene);
        break;
      case "cover":
        if (regionPhase === "exiting" || regionPhase === "hidden") {
          deferredRegionCover = payload;
          break;
        }
        deferredRegionCover = null;
        lyricsApi.setCover(
          payload?.dataUri,
          payload?.fallbackText,
          payload?.fallbackColor,
          payload?.fallbackIconDataUri,
          payload?.trackId);
        break;
      case "spectrum":
        if (regionPhase === "exiting" || regionPhase === "hidden") break;
        lyricsApi.setSpectrum(payload);
        break;
      case "spectrumTuning":
        lyricsApi.setSpectrumTuning(payload);
        break;
      case "style":
        lyricsApi.applyStyle(payload);
        break;
      case "adaptiveForeground":
        if (adaptiveForegroundEnabled && payload &&
            (!lyricBackgroundPaused || payload.samplingPaused === true) &&
            lyricForegroundColors.every(([key]) => typeof payload[key] === "string" && CSS.supports("color", payload[key]))) {
          receivedAdaptiveForeground = true;
          applyLyricForeground(payload);
          const confirming = payload.confirming === true;
          const paused = payload.samplingPaused === true;
          if (confirming !== confirmingLyricBackground || paused !== lyricBackgroundPaused) {
            confirmingLyricBackground = confirming;
            lyricBackgroundPaused = paused;
            updateLyricBackgroundTimer();
          }
        }
        break;
      case "resampleLyricBackground":
        if (payload?.resumeSampling === true) lyricBackgroundPaused = false;
        updateLyricBackgroundTimer(lyricBackgroundConfirmationInterval);
        break;
      case "regionVisibility":
        applyRegionVisibility(payload);
        break;
      case "controlPanelState":
        setControlPanelOpen(payload?.open);
        break;
      case "floatingControlSurface":
        root.classList.toggle("floating-controls-open", payload?.open === true);
        root.style.setProperty("--floating-control-surface", payload?.light === true ? "#f8f9fb" : "#202124");
        break;
      case "floatingLockState":
        if (typeof payload?.locked === "boolean") setFloatingLockState(payload.locked, payload.hovered);
        break;
    }
  }
};
