import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import { ChevronDown, RotateCcw } from "lucide-react";
import { ColorPickerPopover, fromArgb, toArgb } from "@/components/ColorPickerPopover";
import { ModeDemoPreview } from "@/components/ModeDemoPreview";
import { NumberStepper } from "@/components/NumberStepper";
import { SegmentedControl } from "@/components/SegmentedControl";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { Checkbox } from "@/components/ui/checkbox";
import {
  Collapsible,
  CollapsibleContent,
  CollapsibleTrigger,
} from "@/components/ui/collapsible";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import { Slider } from "@/components/ui/slider";
import { Switch } from "@/components/ui/switch";
import { useSettings } from "@/context/SettingsContext";
import { postHostMessage } from "@/lib/bridge";
import { formatText, getLocale, t } from "@/lib/i18n";
import { cn } from "@/lib/utils";

const PANEL_MATERIAL_DEFAULTS = {
  embeddedPanelBrightness: 0.25,
  embeddedPanelTintOpacity: 0.55,
  embeddedPanelBlurAmount: 32,
  floatingPanelBrightness: 0.25,
  floatingPanelTintOpacity: 0.55,
  floatingPanelBlurAmount: 32,
} as const;

const ECHO_GUARDED_KEYS = new Set([
  "lyricsLayoutScalePercent",
  "coverGap",
  "coverCornerRadius",
]);

function clamp(val: number, min: number, max: number): number {
  if (!Number.isFinite(val)) return min;
  return Math.min(max, Math.max(min, val));
}

function roundToStep(val: number, step: number): number {
  if (!Number.isFinite(val)) return 0;
  if (!Number.isFinite(step) || step <= 0) return val;
  const decimals = (String(step).split(".")[1] ?? "").length;
  const factor = 10 ** decimals;
  return Math.round(val * factor) / factor;
}

function roundAnchorPercent(val: number): number {
  return roundToStep(clamp(val, 0, 100), 0.01);
}

function formatMetric(value: unknown): string {
  const num = Number(value);
  return Number.isFinite(num)
    ? num.toLocaleString(getLocale(), { maximumFractionDigits: 2 })
    : "--";
}

export function DisplayAreaPage() {
  const {
    settings,
    fonts,
    commitSetting,
    updateLocalSettings,
    markApplying,
    liveRangeValuesRef,
    showToast,
    focusPlayerExtensionsPending,
    clearFocusPlayerExtensionsRequest,
  } = useSettings();

  const [advancedSizeOpen, setAdvancedSizeOpen] = useState(false);
  const [embeddedAppearanceOpen, setEmbeddedAppearanceOpen] = useState(false);
  const [lastEmbeddedCustomHex, setLastEmbeddedCustomHex] = useState("#FFFFFF");
  const [lastFloatingCustomHex, setLastFloatingCustomHex] = useState("#FFFFFF");
  const [highlightedTarget, setHighlightedTarget] = useState<"extensions" | "controlPanel" | null>(null);

  const pendingPreviewsRef = useRef<Map<string, number>>(new Map());
  const rafRef = useRef<number>(0);
  const modeStageRef = useRef<HTMLDivElement | null>(null);
  const controlPanelHeaderRef = useRef<HTMLDivElement | null>(null);
  const controlPanelSwitchRef = useRef<HTMLButtonElement | null>(null);
  const playerExtensionsRowRef = useRef<HTMLDivElement | null>(null);
  const playerExtensionsSwitchRef = useRef<HTMLButtonElement | null>(null);
  const highlightTimerRef = useRef<number | null>(null);
  const prevModeRef = useRef<"embedded" | "floating" | null>(null);
  const prevStageHeightRef = useRef<number>(0);
  const stageAnimRef = useRef<Animation | null>(null);

  useEffect(() => {
    return () => {
      if (rafRef.current) cancelAnimationFrame(rafRef.current);
      if (highlightTimerRef.current !== null) window.clearTimeout(highlightTimerRef.current);
      stageAnimRef.current?.cancel();
    };
  }, []);

  const isFloating = settings?.useFloatingWindow === true;
  const presentationMode: "embedded" | "floating" = isFloating ? "floating" : "embedded";

  // Track resting height of mode settings column for smooth embedded <-> floating height animation
  useEffect(() => {
    const stage = modeStageRef.current;
    if (!stage || typeof ResizeObserver === "undefined") return;
    const observer = new ResizeObserver(() => {
      if (!stageAnimRef.current) {
        const h = stage.getBoundingClientRect().height;
        if (h > 0) prevStageHeightRef.current = h;
      }
    });
    observer.observe(stage);
    return () => observer.disconnect();
  }, []);

  useLayoutEffect(() => {
    const stage = modeStageRef.current;
    const prevMode = prevModeRef.current;
    prevModeRef.current = presentationMode;
    if (!stage || prevMode === null || prevMode === presentationMode) return;
    const reduced = window.matchMedia?.("(prefers-reduced-motion: reduce)")?.matches ?? false;
    if (reduced || typeof stage.animate !== "function") return;
    const startHeight = prevStageHeightRef.current;
    stageAnimRef.current?.cancel();
    stageAnimRef.current = null;
    const endHeight = stage.getBoundingClientRect().height;
    if (startHeight <= 0 || endHeight <= 0 || Math.abs(endHeight - startHeight) < 1) return;
    stage.style.overflow = "hidden";
    const anim = stage.animate(
      [{ height: `${startHeight}px` }, { height: `${endHeight}px` }],
      { duration: 240, easing: "cubic-bezier(0.22, 1, 0.36, 1)" }
    );
    stageAnimRef.current = anim;
    const cleanup = () => {
      if (stageAnimRef.current === anim) {
        stageAnimRef.current = null;
        stage.style.overflow = "";
        prevStageHeightRef.current = stage.getBoundingClientRect().height;
      }
    };
    anim.onfinish = cleanup;
    anim.oncancel = cleanup;
  }, [presentationMode]);
  const showCover = settings?.showCover !== false;
  const enableControlPanel = Boolean(settings?.enableControlPanel);
  const enableFloatingControlPanel = settings?.enableFloatingControlPanel !== false;

  useEffect(() => {
    if (!focusPlayerExtensionsPending) return;
    const reduced = window.matchMedia?.("(prefers-reduced-motion: reduce)")?.matches ?? false;
    const behavior: ScrollBehavior = reduced ? "auto" : "smooth";
    const frame = requestAnimationFrame(() => {
      clearFocusPlayerExtensionsRequest();
      const panelEnabled = isFloating ? enableFloatingControlPanel : enableControlPanel;
      const targetRow = panelEnabled ? playerExtensionsRowRef.current : controlPanelHeaderRef.current;
      const targetSwitch = panelEnabled ? playerExtensionsSwitchRef.current : controlPanelSwitchRef.current;
      targetRow?.scrollIntoView?.({ behavior, block: "center" });
      targetSwitch?.focus({ preventScroll: true });
      setHighlightedTarget(panelEnabled ? "extensions" : "controlPanel");
      if (highlightTimerRef.current !== null) window.clearTimeout(highlightTimerRef.current);
      highlightTimerRef.current = window.setTimeout(() => {
        setHighlightedTarget(null);
        highlightTimerRef.current = null;
      }, 1400);
    });
    return () => cancelAnimationFrame(frame);
  }, [focusPlayerExtensionsPending, clearFocusPlayerExtensionsRequest, isFloating, enableControlPanel, enableFloatingControlPanel]);
  const showBackground = Boolean(settings?.showBackground);
  const showBorder = Boolean(settings?.showBorder);

  const limitOr = (value: unknown, fallback: number) =>
    Number.isFinite(Number(value)) ? Number(value) : fallback;

  const maxWindowWidth = isFloating ? 1400 : Math.max(100, limitOr(settings?.taskbarMaxWindowWidth, 1400));
  const maxScale = isFloating ? 300 : Math.max(25, limitOr(settings?.taskbarMaxScalePercent, 300));
  const maxFontSize = isFloating ? 96 : Math.max(6, limitOr(settings?.taskbarMaxFontSize, 96));
  const maxCoverSize = isFloating ? 200 : Math.max(12, limitOr(settings?.taskbarMaxCoverSize, 200));
  const maxCoverGap = isFloating ? 240 : Math.max(0, limitOr(settings?.taskbarMaxCoverGap, 240));

  const windowWidth = clamp(Number(settings?.windowWidth ?? 420), 100, maxWindowWidth);
  const layoutScale = clamp(Number(settings?.lyricsLayoutScalePercent ?? 100), 25, maxScale);
  const fontSize = clamp(Number(settings?.fontSize ?? 14), 6, maxFontSize);
  const coverSize = clamp(Number(settings?.coverSize ?? 34), 12, maxCoverSize);
  const coverGap = clamp(Number(settings?.coverGap ?? 8), 0, maxCoverGap);
  const maxCoverRadius = Math.floor(coverSize / 2);
  const coverCornerRadius = clamp(Number(settings?.coverCornerRadius ?? 0), 0, maxCoverRadius);

  const taskbarXAnchor = clamp(Number(settings?.taskbarXAnchorPercent ?? 0), 0, 100);
  const taskbarYAnchor = clamp(Number(settings?.taskbarYAnchorPercent ?? 50), 0, 100);

  const embeddedBlur = clamp(
    Number(settings?.embeddedPanelBlurAmount ?? PANEL_MATERIAL_DEFAULTS.embeddedPanelBlurAmount),
    0,
    64
  );
  const embeddedBrightness = clamp(
    Number(settings?.embeddedPanelBrightness ?? PANEL_MATERIAL_DEFAULTS.embeddedPanelBrightness),
    0,
    1
  );
  const embeddedTintOpacity = clamp(
    Number(settings?.embeddedPanelTintOpacity ?? PANEL_MATERIAL_DEFAULTS.embeddedPanelTintOpacity),
    0,
    1
  );

  const floatingBlur = clamp(
    Number(settings?.floatingPanelBlurAmount ?? PANEL_MATERIAL_DEFAULTS.floatingPanelBlurAmount),
    0,
    64
  );
  const floatingBrightness = clamp(
    Number(settings?.floatingPanelBrightness ?? PANEL_MATERIAL_DEFAULTS.floatingPanelBrightness),
    0,
    1
  );
  const floatingTintOpacity = clamp(
    Number(settings?.floatingPanelTintOpacity ?? PANEL_MATERIAL_DEFAULTS.floatingPanelTintOpacity),
    0,
    1
  );

  const backgroundOpacity = clamp(Number(settings?.backgroundOpacity ?? 0.5), 0, 1);

  const floatingWindowLayer =
    settings?.floatingWindowLayer === "Desktop" ||
    settings?.floatingWindowLayer === "Window" ||
    settings?.floatingWindowLayer === "Fullscreen"
      ? settings.floatingWindowLayer
      : settings?.forceAlwaysOnTop === false
        ? "Window"
        : "Fullscreen";

  const triggerMethod = settings?.controlPanelTriggerMethod === "Click" ? "Click" : "Hover";
  const triggerCoverRaw = settings?.controlPanelTriggerCover !== false;
  const triggerLyricsRaw = settings?.controlPanelTriggerLyrics !== false;
  const triggerCover =
    !triggerLyricsRaw && !showCover
      ? false
      : triggerCoverRaw || (!triggerLyricsRaw && showCover);
  const triggerLyrics =
    !triggerLyricsRaw && (!triggerCoverRaw || !showCover) ? !showCover : triggerLyricsRaw;

  const embeddedForegroundColorMode = settings?.foregroundColorMode ?? "System";
  const floatingForegroundColorMode =
    settings?.floatingForegroundColorMode ?? settings?.foregroundColorMode ?? "Background";
  const embeddedIncomingHex = fromArgb(settings?.foregroundColor);
  const floatingIncomingHex = fromArgb(
    settings?.floatingForegroundColor ?? settings?.foregroundColor
  );

  useEffect(() => {
    if (embeddedForegroundColorMode === "Custom") {
      setLastEmbeddedCustomHex(embeddedIncomingHex);
    }
  }, [embeddedForegroundColorMode, embeddedIncomingHex]);

  useEffect(() => {
    if (floatingForegroundColorMode === "Custom") {
      setLastFloatingCustomHex(floatingIncomingHex);
    }
  }, [floatingForegroundColorMode, floatingIncomingHex]);

  const foregroundColorMode = isFloating
    ? floatingForegroundColorMode
    : embeddedForegroundColorMode;
  const incomingHex = isFloating ? floatingIncomingHex : embeddedIncomingHex;
  const lastCustomHex = isFloating ? lastFloatingCustomHex : lastEmbeddedCustomHex;
  const fontFamilyKey = isFloating ? "floatingFontFamily" : "fontFamily";
  const fontWeightKey = isFloating ? "floatingFontWeight" : "fontWeight";
  const foregroundColorModeKey = isFloating
    ? "floatingForegroundColorMode"
    : "foregroundColorMode";
  const foregroundColorKey = isFloating ? "floatingForegroundColor" : "foregroundColor";
  const showTextShadowKey = isFloating ? "floatingShowTextShadow" : "showTextShadow";
  const rawActiveFontFamily = isFloating
    ? settings?.floatingFontFamily ?? settings?.fontFamily
    : settings?.fontFamily;
  const activeFontWeight = String(
    isFloating
      ? settings?.floatingFontWeight ?? settings?.fontWeight ?? "Normal"
      : settings?.fontWeight ?? "Normal"
  );
  const activeShowTextShadow = Boolean(
    isFloating
      ? settings?.floatingShowTextShadow ?? settings?.showTextShadow
      : settings?.showTextShadow
  );

  const effectivePreviewColor =
    foregroundColorMode === "Dark"
      ? "#111827"
      : foregroundColorMode === "Light"
        ? "#FFFFFF"
        : foregroundColorMode === "Custom"
          ? lastCustomHex
          : incomingHex;

  const schedulePreview = useCallback(
    (key: string, value: number) => {
      liveRangeValuesRef.current.set(key, { value, editing: true });
      updateLocalSettings((prev) => ({ ...prev, [key]: value }));
      pendingPreviewsRef.current.set(key, value);
      if (rafRef.current) return;
      rafRef.current = requestAnimationFrame(() => {
        rafRef.current = 0;
        pendingPreviewsRef.current.forEach((val, k) => {
          postHostMessage({ type: "previewUpdate", key: k, value: val });
        });
        pendingPreviewsRef.current.clear();
      });
    },
    [liveRangeValuesRef, updateLocalSettings]
  );

  const commitRangeSetting = useCallback(
    (key: string, value: number) => {
      pendingPreviewsRef.current.delete(key);
      if (ECHO_GUARDED_KEYS.has(key)) {
        const token = { value, editing: false };
        liveRangeValuesRef.current.set(key, token);
        window.setTimeout(() => {
          if (liveRangeValuesRef.current.get(key) === token) {
            liveRangeValuesRef.current.delete(key);
          }
        }, 1000);
      } else {
        liveRangeValuesRef.current.delete(key);
      }

      if (key === "coverSize") {
        const clampedRadius = Math.min(coverCornerRadius, value / 2);
        commitSetting("coverSize", value);
        if (clampedRadius !== coverCornerRadius) {
          commitSetting("coverCornerRadius", clampedRadius);
        }
        return;
      }

      commitSetting(key, value);
    },
    [commitSetting, coverCornerRadius, liveRangeValuesRef]
  );

  const handleResetModeDefaults = () => {
    pendingPreviewsRef.current.forEach((val, k) => {
      postHostMessage({ type: "update", key: k, value: val });
    });
    pendingPreviewsRef.current.clear();
    liveRangeValuesRef.current.clear();
    markApplying();
    postHostMessage({ type: "resetWindowPresentation", value: presentationMode });
  };

  const handleToggleTrigger = (area: "cover" | "lyrics", checked: boolean) => {
    if (!checked) {
      if (area === "lyrics" && !(showCover && triggerCover)) {
        showToast(t("UI_SelectAtLeastOneAvailableActivationArea"));
        return;
      }
      if (area === "cover" && !triggerLyrics) {
        showToast(t("UI_SelectAtLeastOneAvailableActivationArea"));
        return;
      }
    }
    commitSetting(
      area === "cover" ? "controlPanelTriggerCover" : "controlPanelTriggerLyrics",
      checked
    );
  };

  const handleCoverDisplayChange = (mode: "Hidden" | "Left" | "Right") => {
    const nextShowCover = mode !== "Hidden";
    if (nextShowCover && settings?.coverPosition !== mode) {
      commitSetting("coverPosition", mode);
    }
    if (showCover !== nextShowCover) {
      commitSetting("showCover", nextShowCover);
    }
  };

  const commitCustomHex = (hex: string) => {
    const upper = fromArgb(hex);
    if (isFloating) {
      setLastFloatingCustomHex(upper);
      updateLocalSettings((prev) => ({
        ...prev,
        floatingForegroundColorMode: "Custom",
        floatingForegroundColor: upper,
        customFloatingForegroundColor: upper,
      }));
    } else {
      setLastEmbeddedCustomHex(upper);
      updateLocalSettings((prev) => ({
        ...prev,
        foregroundColorMode: "Custom",
        foregroundColor: upper,
        customForegroundColor: upper,
      }));
    }
    markApplying();
    postHostMessage({ type: "update", key: foregroundColorKey, value: toArgb(upper) });
  };

  const coverDisplayValue: "Hidden" | "Left" | "Right" = !showCover
    ? "Hidden"
    : settings?.coverPosition === "Right"
      ? "Right"
      : "Left";

  const fontOptions = useMemo(() => {
    if (fonts.length > 0) return fonts;
    const current = rawActiveFontFamily || "Microsoft YaHei UI";
    return [{ value: current, label: current }];
  }, [fonts, rawActiveFontFamily]);

  const activeFontFamily = fontOptions.some((f) => f.value === rawActiveFontFamily)
    ? String(rawActiveFontFamily)
    : fontOptions[0]?.value ?? "Microsoft YaHei UI";

  const availableDisplays = Array.isArray(settings?.availableDisplays)
    ? settings.availableDisplays
    : [];
  const lyricsDisplayMode = settings?.lyricsDisplayMode === "Selected" ? "Selected" : "All";
  const selectedDisplayIds = useMemo(
    () => new Set(Array.isArray(settings?.selectedDisplayIds) ? settings.selectedDisplayIds : []),
    [settings?.selectedDisplayIds]
  );

  const connectedSelectedCount = availableDisplays.filter((d) => selectedDisplayIds.has(d.id)).length;
  const displayHint =
    availableDisplays.length === 0
      ? t("UI_ThisListUpdatesAutomaticallyWhenDisplaysAreConnected")
      : lyricsDisplayMode === "All"
        ? formatText("UI_DisplaysConnectedLyricsWillAppearOnAllDisplays", availableDisplays.length)
        : connectedSelectedCount > 0
          ? formatText("UI_DisplaysSelected", connectedSelectedCount, availableDisplays.length)
          : t("UI_IfNoneAreSelectedLyricsTemporarilyAppearOnThe");

  const appearanceSummary = formatText(
    "UI_BackgroundBorder",
    showBackground ? t("UI_On_15") : t("UI_Close"),
    showBorder ? t("UI_On_15") : t("UI_Close")
  );

  return (
    <div className="flex flex-col gap-4">
      {/* Live Apply Note (matches legacy .live-note) */}
      <div className="flex min-h-[52px] w-full flex-wrap items-center justify-between gap-[18px] rounded-[var(--radius)] border border-border bg-muted px-3.5 py-2.5">
        <div className="grid min-w-0 gap-0.5">
          <strong className="text-[11px] font-semibold">{t("UI_SettingsApplyImmediately")}</strong>
          <small className="text-[11px] text-muted-foreground">
            {t("UI_CheckTheLyricWindowToSeeChangesAsYou")}
          </small>
        </div>
        <Button
          type="button"
          variant="ghost"
          size="sm"
          className="min-h-[34px] rounded-[var(--radius-sm)] px-3 text-[12px] font-semibold text-muted-foreground hover:bg-secondary hover:text-foreground"
          onClick={() => postHostMessage({ type: "showLyricsWindow" })}
        >
          {t("UI_ShowLyricWindow")}
        </Button>
      </div>

      {/* Display Presentation Mode Card */}
      <Card className="overflow-visible">
        <CardHeader className="flex flex-row flex-wrap items-start justify-between gap-[18px] border-b border-border">
          <div className="min-w-0">
            <CardTitle>{t("UI_DisplayMode")}</CardTitle>
            <CardDescription className="mt-1">
              {t("UI_ChooseWhereLyricsAppearAndAdjustTheSizeInteraction")}
            </CardDescription>
          </div>
          <div className="flex flex-wrap items-center justify-end gap-x-3 gap-y-1.5 text-[12px] text-muted-foreground">
            <span>{t("UI_EachModeKeepsItsOwnSettings")}</span>
            <Button
              type="button"
              variant="ghost"
              size="sm"
              className="h-7 gap-1.5 px-[9px] text-[11px] font-semibold whitespace-nowrap text-muted-foreground hover:bg-secondary hover:text-foreground"
              onClick={handleResetModeDefaults}
              aria-label={
                isFloating
                  ? t("UI_RestoreModeDefaultsFloatingWindow")
                  : t("UI_RestoreModeDefaultsTaskbarEmbedded")
              }
            >
              <RotateCcw className="size-[13px] shrink-0" />
              <span>{t("UI_RestoreModeDefaults")}</span>
            </Button>
          </div>
        </CardHeader>

        {/* 2-Card Mode Picker (matches .window-mode-picker) */}
        <div
          role="radiogroup"
          aria-label={t("UI_LyricWindowDisplayMode")}
          className="grid grid-cols-1 gap-3 border-b border-border p-[18px] sm:grid-cols-2"
        >
          <ModeCard
            selected={!isFloating}
            title={t("UI_TaskbarEmbedded")}
            description={t("UI_KeepLyricsVisibleInsideTheTaskbar")}
            variant="embedded"
            onSelect={() => commitSetting("useFloatingWindow", false)}
          />
          <ModeCard
            selected={isFloating}
            title={t("UI_FloatingWindow")}
            description={t("UI_DisplayIndependentlyWithFreePositioningAndResizing")}
            variant="floating"
            onSelect={() => commitSetting("useFloatingWindow", true)}
          />
        </div>

        {!isFloating && settings?.taskbarEmbeddingStatus?.trim() ? (
          <div className="mx-[18px] pt-3">
            <small role="status" className="text-[11px] leading-[1.45] text-muted-foreground">
              {settings.taskbarEmbeddingStatus.trim()}
            </small>
          </div>
        ) : null}

        {/* Two-column Display Layout (matches .display-layout 1.1fr / 0.9fr) */}
        <div className="grid grid-cols-1 items-start gap-7 px-[18px] py-6 xl:grid-cols-[minmax(0,1.1fr)_minmax(280px,0.9fr)] xl:gap-10">
          <div ref={modeStageRef} className="min-w-0">
            <div
              key={presentationMode}
              className="flex min-w-0 flex-col gap-4 animate-in fade-in-0 slide-in-from-top-1 duration-200"
            >
            {/* SIZE GROUP */}
            <section className="min-w-0 rounded-[var(--radius-sm)] border border-border bg-[color-mix(in_oklch,var(--foreground)_3%,var(--card))]">
              <div className="flex min-h-[52px] items-center justify-between gap-3 px-4 py-3">
                <h3 className="m-0 text-[14px] leading-[1.5] font-semibold">{t("UI_Size")}</h3>
              </div>

              {!isFloating ? (
                <>
                  <div className="border-t border-border px-4 py-3">
                    <SliderNumberRow
                      label={t("UI_WindowLength")}
                      description={t("UI_AdjustsWidthOnHorizontalTaskbarsAndHeightOnVertical")}
                      value={windowWidth}
                      min={100}
                      max={maxWindowWidth}
                      step={1}
                      unit="px"
                      sliderAriaLabel={t("UI_EmbeddedWindowLengthSlider")}
                      inputAriaLabel={t("UI_EmbeddedWindowLengthValue")}
                      onPreview={(v) => schedulePreview("windowWidth", v)}
                      onCommit={(v) => commitRangeSetting("windowWidth", v)}
                    />
                  </div>

                  <div className="grid grid-cols-1 items-start gap-4 border-t border-border px-4 py-3 md:grid-cols-[minmax(100px,0.8fr)_minmax(180px,1.2fr)]">
                    <div className="grid min-w-0 gap-1 md:pt-2">
                      <strong className="text-[13px] font-semibold">{t("UI_OverallScale")}</strong>
                      <small className="text-[12px] leading-[1.5] text-muted-foreground">
                        {t("UI_ScaleTextCoverArtAndSpacingTogether")}
                      </small>
                    </div>
                    <div className="grid min-w-0 gap-1.5">
                      <SliderNumberInline
                        value={layoutScale}
                        min={25}
                        max={maxScale}
                        step={5}
                        unit="%"
                        sliderAriaLabel={t("UI_LyricAreaScale")}
                        inputAriaLabel={t("UI_LyricAreaScalePercentage")}
                        onPreview={(v) => schedulePreview("lyricsLayoutScalePercent", v)}
                        onCommit={(v) => commitRangeSetting("lyricsLayoutScalePercent", v)}
                      />
                      <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
                        <output className="flex flex-1 flex-wrap gap-x-3 gap-y-1 text-[12px] tabular-nums text-muted-foreground">
                          <span className="whitespace-nowrap">
                            {t("UI_FontSize")}{" "}
                            <strong className="font-semibold text-foreground">
                              {formatMetric(settings?.effectiveFontSize ?? fontSize)} px
                            </strong>
                          </span>
                          <span className="whitespace-nowrap">
                            {t("UI_CoverArt")}{" "}
                            <strong className="font-semibold text-foreground">
                              {showCover
                                ? `${formatMetric(settings?.effectiveCoverSize ?? coverSize)} px`
                                : t("UI_Hidden")}
                            </strong>
                          </span>
                          {showCover ? (
                            <span className="whitespace-nowrap">
                              {t("UI_Spacing")}{" "}
                              <strong className="font-semibold text-foreground">
                                {formatMetric(settings?.effectiveCoverGap ?? coverGap)} px
                              </strong>
                            </span>
                          ) : null}
                        </output>
                        <Button
                          type="button"
                          variant="ghost"
                          size="sm"
                          className="ml-auto h-7 px-1 text-[11px] font-semibold text-muted-foreground hover:bg-secondary hover:text-foreground"
                          onClick={() => commitRangeSetting("lyricsLayoutScalePercent", 100)}
                          aria-label={t("UI_ResetLyricAreaScaleTo100")}
                          title={t("UI_ResetTo100")}
                        >
                          {t("UI_Reset100")}
                        </Button>
                      </div>
                    </div>
                  </div>
                </>
              ) : (
                <>
                  <div className="flex flex-wrap gap-x-6 gap-y-2 border-t border-border px-4 py-3 text-[12px] tabular-nums text-muted-foreground">
                    <span>
                      {t("UI_Width")}{" "}
                      <strong className="ml-1.5 text-[14px] font-semibold text-foreground">
                        {formatMetric(settings?.floatingWindowWidth ?? windowWidth)} px
                      </strong>
                    </span>
                    <span>
                      {t("UI_Scale")}{" "}
                      <strong className="ml-1.5 text-[14px] font-semibold text-foreground">
                        {formatMetric(settings?.floatingLyricsLayoutScalePercent ?? layoutScale)}%
                      </strong>
                    </span>
                  </div>
                  <p className="m-0 px-4 pb-3 text-[12px] leading-[1.6] text-muted-foreground">
                    {t("UI_ResizeUsingTheUpperRightCorner")}
                  </p>
                </>
              )}

              {/* Advanced Base Size Collapsible */}
              <Collapsible
                open={advancedSizeOpen}
                onOpenChange={setAdvancedSizeOpen}
                className="border-t border-border"
              >
                <CollapsibleTrigger asChild>
                  <button
                    type="button"
                    className="flex min-h-[56px] w-full items-center justify-between gap-4 px-4 py-3 text-left transition-colors hover:bg-nav-hover outline-none focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-ring"
                  >
                    <div className="grid min-w-0 gap-[3px]">
                      <strong className="text-[13px] font-semibold">
                        {t("UI_AdvancedSizeAdjustment")}
                      </strong>
                      <small className="text-[12px] leading-[1.45] text-muted-foreground">
                        {t("UI_EditBaseValuesBeforeScalingTheOverallScaleIs")}
                      </small>
                    </div>
                    <ChevronDown
                      className={cn(
                        "size-4 shrink-0 text-muted-foreground transition-transform duration-150",
                        advancedSizeOpen && "rotate-180"
                      )}
                    />
                  </button>
                </CollapsibleTrigger>

                <CollapsibleContent className="overflow-hidden data-[state=closed]:animate-collapsible-up data-[state=open]:animate-collapsible-down">
                  <div className="grid">
                    <div className="border-t border-border px-4 py-3">
                      <StepperRow
                        label={t("UI_BaseFontSize")}
                        description={t("UI_FractionalRenderingValuesArePreservedRange696Px")}
                        value={fontSize}
                        min={6}
                        max={maxFontSize}
                        step={0.1}
                        delta={1}
                        decreaseLabel={t("UI_DecreaseBaseFontSize")}
                        increaseLabel={t("UI_IncreaseBaseFontSize")}
                        onCommit={(v) => commitRangeSetting("fontSize", Number(v.toFixed(1)))}
                      />
                    </div>

                    <div className={cn("border-t border-border px-4 py-3", !showCover && "opacity-[0.46]")}>
                      <StepperRow
                        label={t("UI_BaseCoverSize")}
                        description={t("UI_LayoutSnapsToWholePixelsRange12200Px")}
                        value={coverSize}
                        min={12}
                        max={maxCoverSize}
                        step={1}
                        delta={1}
                        disabled={!showCover}
                        decreaseLabel={t("UI_DecreaseBaseCoverSize")}
                        increaseLabel={t("UI_IncreaseBaseCoverSize")}
                        onCommit={(v) => commitRangeSetting("coverSize", Math.round(v))}
                      />
                    </div>

                    <div className={cn("border-t border-border px-4 py-3", !showCover && "opacity-[0.46]")}>
                      <SliderNumberRow
                        label={t("UI_BaseCoverSpacing")}
                        description={t("UI_DistanceBetweenCoverArtAndLyricsBeforeScaling")}
                        value={coverGap}
                        min={0}
                        max={maxCoverGap}
                        step={1}
                        unit="px"
                        disabled={!showCover}
                        sliderAriaLabel={t("UI_BaseCoverSpacingSlider")}
                        inputAriaLabel={t("UI_BaseCoverSpacingValue")}
                        onPreview={(v) => schedulePreview("coverGap", v)}
                        onCommit={(v) => commitRangeSetting("coverGap", v)}
                      />
                    </div>

                    <div className={cn("border-t border-border px-4 py-3", !showCover && "opacity-[0.46]")}>
                      <SliderNumberRow
                        label={t("UI_BaseCoverCornerRadius")}
                        description={t("UI_CannotExceedHalfTheBaseCoverSize")}
                        value={coverCornerRadius}
                        min={0}
                        max={maxCoverRadius}
                        step={1}
                        unit="px"
                        disabled={!showCover}
                        sliderAriaLabel={t("UI_BaseCoverCornerRadiusSlider")}
                        inputAriaLabel={t("UI_BaseCoverCornerRadiusValue")}
                        onPreview={(v) => schedulePreview("coverCornerRadius", v)}
                        onCommit={(v) => commitRangeSetting("coverCornerRadius", v)}
                      />
                    </div>

                    <div className="flex justify-end border-t border-border px-4 py-3">
                      <Button
                        type="button"
                        variant="ghost"
                        size="sm"
                        className="h-7 px-[9px] text-[11px] font-semibold text-muted-foreground hover:bg-secondary hover:text-foreground"
                        onClick={() => {
                          markApplying();
                          postHostMessage({ type: "resetLyricsLayoutBase" });
                        }}
                      >
                        {t("UI_ResetBaseSize")}
                      </Button>
                    </div>
                  </div>
                </CollapsibleContent>
              </Collapsible>
            </section>

            {/* TEXT STYLE GROUP (mode-specific: font, weight, color, text shadow) */}
            <section
              data-display-group="text-style"
              className="min-w-0 rounded-[var(--radius-sm)] border border-border bg-[color-mix(in_oklch,var(--foreground)_3%,var(--card))]"
            >
              <div className="flex min-h-[52px] items-center justify-between gap-3 px-4 py-3">
                <h3 className="m-0 text-[14px] leading-[1.5] font-semibold">
                  {t("UI_TextStyle")}
                </h3>
              </div>

              <div className="grid gap-3 border-t border-border px-4 py-3">
                <div className="grid grid-cols-1 gap-3 sm:grid-cols-[minmax(0,1.4fr)_minmax(0,1fr)]">
                  <div className="grid min-w-0 gap-1.5">
                    <strong className="text-[13px] font-semibold text-foreground">
                      {t("UI_Font")}
                    </strong>
                    <Select
                      value={activeFontFamily}
                      onValueChange={(v) => commitSetting(fontFamilyKey, v)}
                    >
                      <SelectTrigger
                        className="h-9 w-full rounded-[var(--radius-sm)] border-input bg-secondary text-[12px]"
                        aria-label={t("UI_Font")}
                      >
                        <SelectValue />
                      </SelectTrigger>
                      <SelectContent>
                        {fontOptions.map((font) => (
                          <SelectItem key={font.value} value={font.value}>
                            {font.label}
                          </SelectItem>
                        ))}
                      </SelectContent>
                    </Select>
                  </div>

                  <div className="grid min-w-0 gap-1.5">
                    <strong className="text-[13px] font-semibold text-foreground">
                      {t("UI_FontWeight")}
                    </strong>
                    <Select
                      value={activeFontWeight}
                      onValueChange={(v) => commitSetting(fontWeightKey, v)}
                    >
                      <SelectTrigger
                        className="h-9 w-full rounded-[var(--radius-sm)] border-input bg-secondary text-[12px]"
                        aria-label={t("UI_FontWeight")}
                      >
                        <SelectValue />
                      </SelectTrigger>
                      <SelectContent>
                        <SelectItem value="Light">{t("UI_Light_5")}</SelectItem>
                        <SelectItem value="Normal">{t("UI_General")}</SelectItem>
                        <SelectItem value="Medium">{t("UI_Medium")}</SelectItem>
                        <SelectItem value="SemiBold">{t("UI_Semibold")}</SelectItem>
                        <SelectItem value="Bold">{t("UI_Bold")}</SelectItem>
                      </SelectContent>
                    </Select>
                  </div>
                </div>

                <div className="grid grid-cols-1 items-end gap-3 sm:grid-cols-[minmax(0,1fr)_auto]">
                  <div className="grid min-w-0 gap-1.5">
                    <strong className="text-[13px] font-semibold text-foreground">
                      {t("UI_TextColor")}
                    </strong>
                    <div className="grid grid-cols-[minmax(0,1.15fr)_minmax(112px,0.85fr)] gap-2">
                      <Select
                        value={foregroundColorMode}
                        onValueChange={(v) => commitSetting(foregroundColorModeKey, v)}
                      >
                        <SelectTrigger
                          className="h-9 w-full rounded-[var(--radius-sm)] border-input bg-secondary text-[12px]"
                          aria-label={t("UI_TextColorMode")}
                        >
                          <SelectValue />
                        </SelectTrigger>
                        <SelectContent>
                          <SelectItem value="System">{t("UI_FollowSystem")}</SelectItem>
                          <SelectItem value="Background">{t("UI_FollowLyricBackground")}</SelectItem>
                          <SelectItem value="Dark">{t("UI_Dark")}</SelectItem>
                          <SelectItem value="Light">{t("UI_Light")}</SelectItem>
                          <SelectItem value="Custom">{t("UI_Custom")}</SelectItem>
                        </SelectContent>
                      </Select>

                      <ColorPickerPopover
                        color={effectivePreviewColor}
                        disabled={foregroundColorMode !== "Custom"}
                        displayLabel={
                          foregroundColorMode === "Background" ? t("UI_AutoDetect") : undefined
                        }
                        swatchStyle={
                          foregroundColorMode === "Background"
                            ? { backgroundImage: "linear-gradient(135deg, #FFFFFF 50%, #111827 50%)" }
                            : undefined
                        }
                        onApply={commitCustomHex}
                      />
                    </div>
                  </div>

                  <label className="flex h-9 cursor-pointer items-center justify-between gap-3 rounded-[var(--radius-sm)] border border-input bg-secondary px-3">
                    <span className="text-[13px] font-semibold whitespace-nowrap text-foreground">
                      {t("UI_TextShadow")}
                    </span>
                    <Switch
                      size="sm"
                      checked={activeShowTextShadow}
                      onCheckedChange={(checked) => commitSetting(showTextShadowKey, checked)}
                      aria-label={t("UI_TextShadow")}
                    />
                  </label>
                </div>
              </div>
            </section>

            {/* POSITION GROUP */}
            <section className="min-w-0 rounded-[var(--radius-sm)] border border-border bg-[color-mix(in_oklch,var(--foreground)_3%,var(--card))]">
              <div className="flex min-h-[52px] items-center justify-between gap-3 px-4 py-3">
                <h3 className="m-0 text-[14px] leading-[1.5] font-semibold">{t("UI_Position")}</h3>
              </div>

              {!isFloating ? (
                <>
                  <div className="grid min-h-[54px] grid-cols-[minmax(0,1fr)_auto] items-center gap-4 border-t border-border px-4 py-3">
                    <strong className="text-[13px] font-semibold">{t("UI_TaskbarAvoidance")}</strong>
                    <Switch
                      checked={settings?.taskbarAvoidanceEnabled !== false}
                      onCheckedChange={(checked) =>
                        commitSetting("taskbarAvoidanceEnabled", checked)
                      }
                      aria-label={t("UI_TaskbarAvoidance")}
                    />
                  </div>

                  <div className="border-t border-border px-4 py-3">
                    <SliderNumberRow
                      label={t("UI_HorizontalAnchorPosition")}
                      value={taskbarXAnchor}
                      min={0}
                      max={100}
                      step={0.01}
                      unit="%"
                      sliderAriaLabel={t("UI_XAnchorPositionSlider")}
                      inputAriaLabel={t("UI_XAnchorPositionValue")}
                      onPreview={(v) => schedulePreview("taskbarXAnchorPercent", roundAnchorPercent(v))}
                      onCommit={(v) => commitRangeSetting("taskbarXAnchorPercent", roundAnchorPercent(v))}
                    />
                  </div>

                  <div className="border-t border-border px-4 py-3">
                    <SliderNumberRow
                      label={t("UI_VerticalAnchorPosition")}
                      value={taskbarYAnchor}
                      min={0}
                      max={100}
                      step={0.01}
                      unit="%"
                      sliderAriaLabel={t("UI_YAnchorPositionSlider")}
                      inputAriaLabel={t("UI_YAnchorPositionValue")}
                      onPreview={(v) => schedulePreview("taskbarYAnchorPercent", roundAnchorPercent(v))}
                      onCommit={(v) => commitRangeSetting("taskbarYAnchorPercent", roundAnchorPercent(v))}
                    />
                  </div>
                </>
              ) : (
                <>
                  <p className="m-0 border-t border-border px-4 py-3 text-[12px] leading-[1.6] text-muted-foreground">
                    {t("UI_ExpandThePanelThenDragTheDottedHandleTo")}
                  </p>
                  <div className="grid gap-2.5 border-t border-border px-4 py-3">
                    <div className="grid gap-1">
                      <strong className="text-[13px] font-semibold">{t("UI_WindowLayer")}</strong>
                      <small className="text-[12px] leading-[1.5] text-muted-foreground">
                        {t("UI_DesktopBelowAppsWindowYieldsToFullscreenAppsFullscreen")}
                      </small>
                    </div>
                    <div className="justify-self-start">
                      <SegmentedRadio
                        ariaLabel={t("UI_WindowLayer")}
                        value={floatingWindowLayer}
                        options={[
                          { value: "Desktop", label: t("UI_Desktop") },
                          { value: "Window", label: t("UI_Window") },
                          { value: "Fullscreen", label: t("UI_Fullscreen") },
                        ]}
                        onChange={(v) => commitSetting("floatingWindowLayer", v)}
                      />
                    </div>
                  </div>
                </>
              )}
            </section>

            {/* PLAYBACK CONTROL PANEL GROUP (embedded: smooth collapse when disabled; floating: merged into Floating Card section below) */}
            {!isFloating ? (
              <Collapsible
                open={enableControlPanel}
                className="min-w-0 rounded-[var(--radius-sm)] border border-border bg-[color-mix(in_oklch,var(--foreground)_3%,var(--card))]"
              >
                <div
                  ref={controlPanelHeaderRef}
                  data-highlight={highlightedTarget === "controlPanel" ? "true" : undefined}
                  className={cn(
                    "grid min-h-[52px] grid-cols-[minmax(0,1fr)_auto] items-center gap-3 rounded-[var(--radius-sm)] px-4 py-3 transition-[background-color,box-shadow] duration-300",
                    highlightedTarget === "controlPanel" && "bg-accent/70 ring-1 ring-inset ring-ring/45"
                  )}
                >
                  <div className="grid min-w-0 gap-0.5">
                    <h3 className="m-0 text-[14px] leading-[1.4] font-semibold">
                      {t("UI_PlaybackControlPanel")}
                    </h3>
                    <small className="truncate text-[11px] text-muted-foreground">
                      {enableControlPanel
                        ? `${triggerMethod === "Hover" ? t("UI_Hover") : t("UI_Click")} · ${t("UI_Blur")} ${embeddedBlur}px · ${t("UI_Opacity")} ${Math.round(embeddedTintOpacity * 100)}%`
                        : t("UI_Off")}
                    </small>
                  </div>
                  <Switch
                    ref={controlPanelSwitchRef}
                    size="sm"
                    checked={enableControlPanel}
                    onCheckedChange={(checked) => commitSetting("enableControlPanel", checked)}
                    aria-label={t("UI_EnableTaskbarPlaybackControls")}
                  />
                </div>

                <CollapsibleContent className="overflow-hidden data-[state=closed]:animate-collapsible-up data-[state=open]:animate-collapsible-down">
                  <div className="grid min-h-[54px] grid-cols-[minmax(100px,0.8fr)_minmax(180px,1.2fr)] items-center gap-4 border-t border-border px-4 py-3">
                    <span className="text-[13px] font-semibold text-foreground">
                      {t("UI_Activation")}
                    </span>
                    <div className="justify-self-end">
                      <SegmentedRadio
                        ariaLabel={t("UI_Activation")}
                        value={triggerMethod}
                        disabled={!enableControlPanel}
                        className="grid w-[168px] grid-cols-2"
                        options={[
                          { value: "Click", label: t("UI_Click") },
                          { value: "Hover", label: t("UI_Hover") },
                        ]}
                        onChange={(v) => commitSetting("controlPanelTriggerMethod", v)}
                      />
                    </div>
                  </div>

                  <div className="grid min-h-[54px] grid-cols-[minmax(100px,0.8fr)_minmax(180px,1.2fr)] items-center gap-4 border-t border-border px-4 py-3">
                    <span className="text-[13px] font-semibold text-foreground">
                      {t("UI_ActivationArea")}
                    </span>
                    <div
                      className="grid w-[168px] grid-cols-2 gap-2 justify-self-end"
                      role="group"
                      aria-label={t("UI_ActivationArea")}
                    >
                      <label
                        className={cn(
                          "inline-flex min-h-[36px] cursor-pointer items-center justify-center gap-1.5 rounded-[var(--radius-sm)] border border-border px-2.5 text-[12px]",
                          triggerCover && "bg-accent text-foreground",
                          (!enableControlPanel || !showCover) && "cursor-default opacity-50"
                        )}
                      >
                        <Checkbox
                          checked={triggerCover}
                          disabled={!enableControlPanel || !showCover}
                          onCheckedChange={(c) => handleToggleTrigger("cover", c === true)}
                        />
                        <span>{t("UI_CoverArt")}</span>
                      </label>
                      <label
                        className={cn(
                          "inline-flex min-h-[36px] cursor-pointer items-center justify-center gap-1.5 rounded-[var(--radius-sm)] border border-border px-2.5 text-[12px]",
                          triggerLyrics && "bg-accent text-foreground",
                          !enableControlPanel && "cursor-default opacity-50"
                        )}
                      >
                        <Checkbox
                          checked={triggerLyrics}
                          disabled={!enableControlPanel}
                          onCheckedChange={(c) => handleToggleTrigger("lyrics", c === true)}
                        />
                        <span>{t("UI_Lyrics")}</span>
                      </label>
                    </div>
                  </div>

                  <div
                    ref={playerExtensionsRowRef}
                    data-player-extensions-row=""
                    data-highlight={highlightedTarget === "extensions" ? "true" : undefined}
                    className={cn(
                      "grid min-h-[54px] grid-cols-[minmax(0,1fr)_auto] items-center gap-3 border-t border-border px-4 py-3 transition-[background-color,box-shadow] duration-300",
                      highlightedTarget === "extensions" && "bg-accent/70 ring-1 ring-inset ring-ring/45"
                    )}
                  >
                    <div className="grid gap-0.5">
                      <span className="text-[13px] font-semibold">{t("UI_PlayerExtensions")}</span>
                      <small className="text-[11px] text-muted-foreground">{t("UI_PlayerExtensionsDescription")}</small>
                    </div>
                    <Switch
                      ref={playerExtensionsSwitchRef}
                      size="sm"
                      checked={settings?.showPlayerExtensions !== false}
                      disabled={!enableControlPanel}
                      aria-label={t("UI_PlayerExtensions")}
                      onCheckedChange={(checked) => commitSetting("showPlayerExtensions", checked)}
                    />
                  </div>

                  <div className="border-t border-border px-4 py-3">
                    <SliderNumberRow
                      label={t("UI_Blur")}
                      value={embeddedBlur}
                      min={0}
                      max={64}
                      step={1}
                      unit="px"
                      disabled={!enableControlPanel}
                      sliderAriaLabel={t("UI_TaskbarPanelBlur")}
                      inputAriaLabel={t("UI_TaskbarPanelBlurValue")}
                      onPreview={(v) => schedulePreview("embeddedPanelBlurAmount", v)}
                      onCommit={(v) => commitRangeSetting("embeddedPanelBlurAmount", v)}
                    />
                  </div>

                  <div className="border-t border-border px-4 py-3">
                    <SliderNumberRow
                      label={t("UI_Brightness")}
                      value={Math.round(embeddedBrightness * 100)}
                      min={0}
                      max={100}
                      step={1}
                      unit="%"
                      disabled={!enableControlPanel}
                      sliderAriaLabel={t("UI_TaskbarPanelBrightness")}
                      inputAriaLabel={t("UI_TaskbarPanelBrightnessPercentage")}
                      onPreview={(v) => schedulePreview("embeddedPanelBrightness", v / 100)}
                      onCommit={(v) => commitRangeSetting("embeddedPanelBrightness", v / 100)}
                    />
                  </div>

                  <div className="border-t border-border px-4 py-3">
                    <SliderNumberRow
                      label={t("UI_Opacity")}
                      value={Math.round(embeddedTintOpacity * 100)}
                      min={0}
                      max={100}
                      step={1}
                      unit="%"
                      disabled={!enableControlPanel}
                      sliderAriaLabel={t("UI_TaskbarPanelOpacity")}
                      inputAriaLabel={t("UI_TaskbarPanelOpacityPercentage")}
                      onPreview={(v) => schedulePreview("embeddedPanelTintOpacity", v / 100)}
                      onCommit={(v) => commitRangeSetting("embeddedPanelTintOpacity", v / 100)}
                    />
                  </div>
                </CollapsibleContent>
              </Collapsible>
            ) : null}

            {/* FLOATING APPEARANCE & INTERACTION GROUP (consolidated) */}
            {isFloating ? (
              <section className="min-w-0 rounded-[var(--radius-sm)] border border-border bg-[color-mix(in_oklch,var(--foreground)_3%,var(--card))]">
                <div className="flex min-h-[52px] items-center justify-between gap-3 px-4 py-3">
                  <h3 className="m-0 text-[14px] leading-[1.5] font-semibold">
                    {t("UI_FloatingBackground")}
                  </h3>
                </div>

                <div
                  ref={controlPanelHeaderRef}
                  data-highlight={highlightedTarget === "controlPanel" ? "true" : undefined}
                  className={cn(
                    "grid min-h-[54px] grid-cols-[minmax(0,1fr)_auto] items-center gap-4 border-t border-border px-4 py-3 transition-[background-color,box-shadow] duration-300",
                    highlightedTarget === "controlPanel" && "bg-accent/70 ring-1 ring-inset ring-ring/45"
                  )}
                >
                  <strong className="text-[13px] font-semibold">
                    {t("UI_PlaybackControlPanel")}
                  </strong>
                  <Switch
                    ref={controlPanelSwitchRef}
                    size="sm"
                    checked={enableFloatingControlPanel}
                    onCheckedChange={(checked) =>
                      commitSetting("enableFloatingControlPanel", checked)
                    }
                    aria-label={t("UI_EnableFloatingPlaybackControls")}
                  />
                </div>

                <div
                  ref={playerExtensionsRowRef}
                  data-player-extensions-row=""
                  data-highlight={highlightedTarget === "extensions" ? "true" : undefined}
                  className={cn(
                    "grid min-h-[54px] grid-cols-[minmax(0,1fr)_auto] items-center gap-3 border-t border-border px-4 py-3 transition-[background-color,box-shadow] duration-300",
                    !enableFloatingControlPanel && "opacity-[0.46]",
                    highlightedTarget === "extensions" && "bg-accent/70 ring-1 ring-inset ring-ring/45"
                  )}
                >
                  <div className="grid gap-0.5">
                    <span className="text-[13px] font-semibold">{t("UI_PlayerExtensions")}</span>
                    <small className="text-[11px] text-muted-foreground">{t("UI_PlayerExtensionsDescription")}</small>
                  </div>
                  <Switch
                    ref={playerExtensionsSwitchRef}
                    size="sm"
                    checked={settings?.showFloatingPlayerExtensions !== false}
                    disabled={!enableFloatingControlPanel}
                    aria-label={t("UI_PlayerExtensions")}
                    onCheckedChange={(checked) => commitSetting("showFloatingPlayerExtensions", checked)}
                  />
                </div>

                <div className="grid min-h-[54px] grid-cols-[minmax(0,1fr)_auto] items-center gap-4 border-t border-border px-4 py-3">
                  <div className="grid gap-1">
                    <strong className="text-[13px] font-semibold">
                      {t("UI_AlwaysShowLyricBackground")}
                    </strong>
                    <small className="text-[12px] leading-[1.5] text-muted-foreground">
                      {t("UI_KeepTheCoverAndLyricBackgroundVisibleWhenThe")}
                    </small>
                  </div>
                  <Switch
                    checked={settings?.showFloatingBackground === true}
                    onCheckedChange={(checked) =>
                      commitSetting("showFloatingBackground", checked)
                    }
                    aria-label={t("UI_AlwaysShowLyricBackground")}
                  />
                </div>

                <p className="m-0 border-t border-border px-4 py-3 text-[12px] leading-[1.6] text-muted-foreground">
                  {t("UI_ThisMaterialAppliesToTheLyricBackgroundAndExpanded")}
                </p>

                <div className="border-t border-border px-4 py-3">
                  <SliderNumberRow
                    label={t("UI_Blur")}
                    value={floatingBlur}
                    min={0}
                    max={64}
                    step={1}
                    unit="px"
                    sliderAriaLabel={t("UI_FloatingCardBlur")}
                    inputAriaLabel={t("UI_FloatingCardBlurValue")}
                    onPreview={(v) => schedulePreview("floatingPanelBlurAmount", v)}
                    onCommit={(v) => commitRangeSetting("floatingPanelBlurAmount", v)}
                  />
                </div>

                <div className="border-t border-border px-4 py-3">
                  <SliderNumberRow
                    label={t("UI_Brightness")}
                    value={Math.round(floatingBrightness * 100)}
                    min={0}
                    max={100}
                    step={1}
                    unit="%"
                    sliderAriaLabel={t("UI_FloatingCardBrightness")}
                    inputAriaLabel={t("UI_FloatingCardBrightnessPercentage")}
                    onPreview={(v) => schedulePreview("floatingPanelBrightness", v / 100)}
                    onCommit={(v) => commitRangeSetting("floatingPanelBrightness", v / 100)}
                  />
                </div>

                <div className="border-t border-border px-4 py-3">
                  <SliderNumberRow
                    label={t("UI_Opacity")}
                    value={Math.round(floatingTintOpacity * 100)}
                    min={0}
                    max={100}
                    step={1}
                    unit="%"
                    sliderAriaLabel={t("UI_FloatingCardOpacity")}
                    inputAriaLabel={t("UI_FloatingCardOpacityPercentage")}
                    onPreview={(v) => schedulePreview("floatingPanelTintOpacity", v / 100)}
                    onCommit={(v) => commitRangeSetting("floatingPanelTintOpacity", v / 100)}
                  />
                </div>
              </section>
            ) : (
              /* EMBEDDED BACKGROUND & BORDER COLLAPSIBLE */
              <Collapsible
                open={embeddedAppearanceOpen}
                onOpenChange={setEmbeddedAppearanceOpen}
                className="min-w-0 rounded-[var(--radius-sm)] border border-border bg-[color-mix(in_oklch,var(--foreground)_3%,var(--card))]"
              >
                <CollapsibleTrigger asChild>
                  <button
                    type="button"
                    className="flex min-h-[48px] w-full items-center gap-3 px-4 py-3 text-left text-[14px] font-semibold transition-colors hover:text-primary outline-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                  >
                    <span className="shrink-0">{t("UI_LyricBackgroundBorder")}</span>
                    <small className="min-w-0 flex-1 truncate text-right text-[12px] font-normal text-muted-foreground">
                      {appearanceSummary}
                    </small>
                    <ChevronDown
                      className={cn(
                        "size-4 shrink-0 text-muted-foreground transition-transform duration-150",
                        embeddedAppearanceOpen && "rotate-180"
                      )}
                    />
                  </button>
                </CollapsibleTrigger>

                <CollapsibleContent className="overflow-hidden data-[state=closed]:animate-collapsible-up data-[state=open]:animate-collapsible-down">
                  <div className="grid">
                    <div className="grid min-h-[54px] grid-cols-[minmax(0,1fr)_auto] items-center gap-4 border-t border-border px-4 py-3">
                      <strong className="text-[13px] font-semibold">{t("UI_ShowBackground")}</strong>
                      <Switch
                        checked={showBackground}
                        onCheckedChange={(checked) => commitSetting("showBackground", checked)}
                        aria-label={t("UI_ShowBackground")}
                      />
                    </div>

                    <div className={cn("border-t border-border px-4 py-3", !showBackground && "opacity-[0.46]")}>
                      <SliderNumberRow
                        label={t("UI_BackgroundOpacity")}
                        value={Math.round(backgroundOpacity * 100)}
                        min={0}
                        max={100}
                        step={5}
                        unit="%"
                        disabled={!showBackground}
                        sliderAriaLabel={t("UI_BackgroundOpacitySlider")}
                        inputAriaLabel={t("UI_BackgroundOpacityPercentage")}
                        onPreview={(v) => schedulePreview("backgroundOpacity", v / 100)}
                        onCommit={(v) => commitRangeSetting("backgroundOpacity", v / 100)}
                      />
                    </div>

                    <div className="grid min-h-[54px] grid-cols-[minmax(0,1fr)_auto] items-center gap-4 border-t border-border px-4 py-3">
                      <strong className="text-[13px] font-semibold">{t("UI_ShowBorder")}</strong>
                      <Switch
                        checked={showBorder}
                        onCheckedChange={(checked) => commitSetting("showBorder", checked)}
                        aria-label={t("UI_ShowBorder")}
                      />
                    </div>
                  </div>
                </CollapsibleContent>
              </Collapsible>
            )}
            </div>
          </div>

          {/* Right Sticky Demo Video */}
          <ModeDemoPreview mode={presentationMode} />
        </div>
      </Card>

      {/* Shared Lyric Layout Card (compact 3-column grid shared by both display modes) */}
      <Card>
        <CardHeader className="flex flex-row flex-wrap items-center justify-between gap-3 border-b border-border">
          <div className="min-w-0">
            <CardTitle>{t("UI_LyricLayout")}</CardTitle>
            <CardDescription className="mt-1">
              {t("UI_BothDisplayModesShareLineCountAlignmentAndCover")}
            </CardDescription>
          </div>
          {!showCover ? (
            <span className="inline-flex shrink-0 items-center rounded-full border border-border bg-background px-2.5 py-0.5 text-[11px] font-medium whitespace-nowrap text-muted-foreground">
              {t("UI_CoverHiddenDimensionsInactive")}
            </span>
          ) : null}
        </CardHeader>

        <CardContent className="grid gap-3 px-[18px] py-4">
          {/* 3-column Layout sub-cards */}
          <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-2 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1fr)_minmax(0,1.25fr)]">
            <div className="grid min-w-0 content-start gap-2 rounded-[var(--radius-sm)] border border-border bg-[color-mix(in_oklch,var(--foreground)_3%,var(--card))] p-3">
              <strong className="text-[13px] font-semibold text-foreground">
                {t("UI_LyricLines")}
              </strong>
              <SegmentedControl
                size="sm"
                ariaLabel={t("UI_LyricLines")}
                value={settings?.singleLineLyrics === true ? "true" : "false"}
                className="grid w-full grid-cols-2"
                itemClassName="px-2 text-[11px]"
                options={[
                  { value: "false", label: t("UI_TwoLines") },
                  { value: "true", label: t("UI_SingleLine") },
                ]}
                onValueChange={(v) => commitSetting("singleLineLyrics", v === "true")}
              />
            </div>

            <div className="grid min-w-0 content-start gap-2 rounded-[var(--radius-sm)] border border-border bg-[color-mix(in_oklch,var(--foreground)_3%,var(--card))] p-3">
              <strong className="text-[13px] font-semibold text-foreground">
                {t("UI_LyricAlignment")}
              </strong>
              <SegmentedControl
                size="sm"
                ariaLabel={t("UI_LyricAlignment")}
                value={settings?.lyricsTextAlignment ?? "Left"}
                className="grid w-full grid-cols-3"
                itemClassName="px-1.5 text-[11px]"
                options={[
                  { value: "Left", label: t("UI_LeftTop") },
                  { value: "Center", label: t("UI_Center") },
                  { value: "Right", label: t("UI_RightBottom") },
                ]}
                onValueChange={(v) => commitSetting("lyricsTextAlignment", v)}
              />
            </div>

            <div className="grid min-w-0 content-start gap-2 rounded-[var(--radius-sm)] border border-border bg-[color-mix(in_oklch,var(--foreground)_3%,var(--card))] p-3 sm:col-span-2 lg:col-span-1">
              <strong className="text-[13px] font-semibold text-foreground">
                {t("UI_CoverArt")}
              </strong>
              <SegmentedControl
                size="sm"
                ariaLabel={t("UI_CoverArt")}
                value={coverDisplayValue}
                className="grid w-full grid-cols-3"
                itemClassName="px-1.5 text-[11px]"
                options={[
                  { value: "Left", label: t("UI_LeftAbove") },
                  { value: "Right", label: t("UI_RightBelow") },
                  { value: "Hidden", label: t("UI_Hide") },
                ]}
                onValueChange={(v) => handleCoverDisplayChange(v as "Hidden" | "Left" | "Right")}
              />
            </div>
          </div>
        </CardContent>
      </Card>

      {/* Displays Card (deduplicated header with mode segmented control + full-width grid) */}
      <Card>
        <CardHeader className="flex flex-row flex-wrap items-center justify-between gap-4 border-b border-border">
          <div className="min-w-0">
            <CardTitle>{t("UI_Displays")}</CardTitle>
            <CardDescription className="mt-1">
              {t("UI_ChooseScreensForLyricsInBothModes")}
            </CardDescription>
          </div>
          <SegmentedRadio
            ariaLabel={t("UI_LyricDisplaySelectionMode")}
            value={lyricsDisplayMode}
            options={[
              { value: "All", label: t("UI_AllDisplays") },
              { value: "Selected", label: t("UI_SelectedDisplays") },
            ]}
            onChange={(v) => commitSetting("lyricsDisplayMode", v)}
          />
        </CardHeader>

        <CardContent className="grid gap-3 px-[18px] py-4">
          {availableDisplays.length === 0 ? (
            <div className="py-3 text-center text-[11px] text-muted-foreground">
              {t("UI_NoDisplaysDetected")}
            </div>
          ) : (
            <div
              className="grid grid-cols-1 gap-2 sm:grid-cols-2"
              role="group"
              aria-label={t("UI_ChooseDisplaysForLyrics")}
            >
              {availableDisplays.map((display) => {
                const checked = selectedDisplayIds.has(display.id);
                const content = (
                  <div className="grid min-w-0 gap-0.5">
                    <div className="flex min-w-0 items-center gap-1.5">
                      <strong className="truncate text-[13px] font-semibold" title={display.name}>
                        {display.name}
                      </strong>
                      {display.isPrimary ? (
                        <span className="shrink-0 rounded-full bg-muted px-1.5 py-0.5 text-[10px] font-semibold text-muted-foreground">
                          {t("UI_PrimaryDisplay")}
                        </span>
                      ) : null}
                    </div>
                    <small className="truncate text-[11px] text-muted-foreground">
                      {Number(display.width) || 0} × {Number(display.height) || 0}
                    </small>
                  </div>
                );

                if (lyricsDisplayMode === "All") {
                  return (
                    <div
                      key={display.id}
                      className="flex min-h-[54px] items-center justify-between gap-2 rounded-[var(--radius-sm)] border border-border bg-background px-3 py-[9px]"
                    >
                      {content}
                    </div>
                  );
                }

                return (
                  <label
                    key={display.id}
                    className={cn(
                      "flex min-h-[54px] cursor-pointer items-center justify-between gap-2 rounded-[var(--radius-sm)] border px-3 py-[9px] transition-[background-color,border-color] duration-150",
                      checked
                        ? "border-choice-selected-border bg-choice-selected-bg"
                        : "border-choice-border bg-choice-bg hover:border-choice-hover-border hover:bg-choice-hover-bg"
                    )}
                  >
                    {content}
                    <Checkbox
                      checked={checked}
                      aria-label={`${t("UI_On")} ${display.name} ${t("UI_ShowLyrics")}`}
                      onCheckedChange={(c) => {
                        const next = new Set(selectedDisplayIds);
                        if (c === true) next.add(display.id);
                        else next.delete(display.id);
                        commitSetting("selectedDisplayIds", [...next]);
                      }}
                    />
                  </label>
                );
              })}
            </div>
          )}

          <small className="text-[11px] text-muted-foreground" role="status">
            {displayHint}
          </small>
        </CardContent>
      </Card>
    </div>
  );
}

/* ── Subcomponents matching legacy settings.css ───────────────────── */

function ModeCard({
  selected,
  title,
  description,
  variant,
  onSelect,
}: {
  selected: boolean;
  title: string;
  description: string;
  variant: "embedded" | "floating";
  onSelect: () => void;
}) {
  return (
    <button
      type="button"
      role="radio"
      aria-checked={selected}
      onClick={onSelect}
      className={cn(
        "grid min-h-[96px] min-w-0 grid-cols-[72px_minmax(0,1fr)_16px] items-center gap-3.5 rounded-[var(--radius)] border p-3.5 text-left transition-[background-color,border-color,transform] duration-150 outline-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring active:scale-[0.995]",
        selected
          ? "border-choice-selected-border bg-choice-selected-bg"
          : "border-choice-border bg-choice-bg hover:border-choice-hover-border hover:bg-choice-hover-bg"
      )}
    >
      <svg viewBox="0 0 72 48" aria-hidden="true" className="h-12 w-[72px] shrink-0">
        <rect
          x="1"
          y="1"
          width="70"
          height="46"
          rx="5"
          className="fill-background stroke-input"
          strokeWidth="1"
        />
        <rect x="15" y="8" width="39" height="25" rx="2" className="fill-muted" />
        <path d="M2 38h68" className="stroke-input" strokeWidth="1" />
        {variant === "embedded" ? (
          <path
            d="M9 42h3m4 0h3m6 0h28"
            className="fill-none stroke-foreground"
            strokeWidth="2"
            strokeLinecap="round"
          />
        ) : (
          <>
            <rect
              x="23"
              y="20"
              width="38"
              height="14"
              rx="3"
              className="fill-card stroke-muted-foreground"
              strokeWidth="1"
            />
            <path
              d="M29 25h5m4 0h17m-26 5h23"
              className="fill-none stroke-foreground"
              strokeWidth="2"
              strokeLinecap="round"
            />
          </>
        )}
      </svg>

      <div className="grid min-w-0 gap-1.5">
        <strong className="text-[13px] font-semibold">{title}</strong>
        <small className="text-[12px] leading-[1.5] text-muted-foreground">{description}</small>
      </div>

      <span
        aria-hidden="true"
        className={cn(
          "grid size-4 shrink-0 place-items-center rounded-full border",
          selected ? "border-primary bg-primary" : "border-muted-foreground bg-card"
        )}
      >
        <span
          className={cn(
            "size-1.5 rounded-full bg-primary-foreground transition-transform duration-150",
            selected ? "scale-100 opacity-100" : "scale-50 opacity-0"
          )}
        />
      </span>
    </button>
  );
}

function SegmentedRadio({
  ariaLabel,
  value,
  options,
  disabled = false,
  className,
  onChange,
}: {
  ariaLabel: string;
  value: string;
  options: Array<{ value: string; label: string }>;
  disabled?: boolean;
  className?: string;
  onChange: (value: string) => void;
}) {
  return (
    <SegmentedControl
      ariaLabel={ariaLabel}
      value={value}
      options={options}
      disabled={disabled}
      className={className}
      onValueChange={onChange}
    />
  );
}

function SliderNumberInline({
  value,
  min,
  max,
  step,
  unit,
  disabled = false,
  sliderAriaLabel,
  inputAriaLabel,
  onPreview,
  onCommit,
}: {
  value: number;
  min: number;
  max: number;
  step: number;
  unit: string;
  disabled?: boolean;
  sliderAriaLabel: string;
  inputAriaLabel: string;
  onPreview: (value: number) => void;
  onCommit: (value: number) => void;
}) {
  const [draft, setDraft] = useState(String(value));
  const inputRef = useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    const isFocused = typeof document !== "undefined" && document.activeElement === inputRef.current;
    if (!isFocused || draft === "" || !Number.isFinite(Number(draft)) || Number(draft) !== value) {
      setDraft(String(value));
    }
  }, [value]);

  return (
    <div className="grid w-full min-w-0 grid-cols-[minmax(0,1fr)_max-content] items-center gap-2.5">
      <Slider
        value={[clamp(value, min, max)]}
        min={min}
        max={max}
        step={step}
        disabled={disabled}
        aria-label={sliderAriaLabel}
        onValueChange={([v]) => {
          if (typeof v === "number") onPreview(v);
        }}
        onValueCommit={([v]) => {
          if (typeof v === "number") onCommit(v);
        }}
      />
      <label
        className={cn(
          "relative block",
          unit === "px" || step < 1 ? "w-[86px]" : "w-[72px]"
        )}
      >
        <input
          ref={inputRef}
          type="number"
          min={min}
          max={max}
          step={step}
          inputMode={step < 1 ? "decimal" : "numeric"}
          disabled={disabled}
          value={draft}
          aria-label={inputAriaLabel}
          onChange={(e) => {
            setDraft(e.target.value);
            const n = Number(e.target.value);
            if (e.target.value !== "" && Number.isFinite(n) && n >= min && n <= max) {
              onPreview(n);
            }
          }}
          onBlur={() => {
            const raw = clamp(Number(draft), min, max);
            const n = step < 1 ? roundToStep(raw, step) : raw;
            setDraft(String(n));
            onCommit(n);
          }}
          onKeyDown={(e) => {
            if (e.key === "Enter") {
              const raw = clamp(Number(draft), min, max);
              const n = step < 1 ? roundToStep(raw, step) : raw;
              setDraft(String(n));
              onCommit(n);
            }
          }}
          className={cn(
            "min-h-[30px] w-full rounded-[var(--radius-sm)] border border-transparent bg-muted/72 pl-2 text-right font-mono text-[12px] tabular-nums text-foreground transition-colors outline-none hover:border-border hover:bg-secondary focus-visible:border-ring focus-visible:bg-secondary focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring",
            unit === "px" ? "pr-[29px]" : "pr-[27px]"
          )}
        />
        <span className="pointer-events-none absolute top-1/2 right-[9px] -translate-y-1/2 text-[11px] text-muted-foreground">
          {unit}
        </span>
      </label>
    </div>
  );
}

function SliderNumberRow({
  label,
  description,
  value,
  min,
  max,
  step,
  unit,
  disabled = false,
  sliderAriaLabel,
  inputAriaLabel,
  onPreview,
  onCommit,
}: {
  label: string;
  description?: string;
  value: number;
  min: number;
  max: number;
  step: number;
  unit: string;
  disabled?: boolean;
  sliderAriaLabel: string;
  inputAriaLabel: string;
  onPreview: (value: number) => void;
  onCommit: (value: number) => void;
}) {
  return (
    <div className="grid min-w-0 grid-cols-1 items-center gap-4 md:grid-cols-[minmax(100px,0.8fr)_minmax(180px,1.2fr)]">
      <div className="grid min-w-0 gap-1">
        <strong className="text-[13px] font-semibold">{label}</strong>
        {description ? (
          <small className="text-[12px] leading-[1.5] text-muted-foreground">{description}</small>
        ) : null}
      </div>

      <SliderNumberInline
        value={value}
        min={min}
        max={max}
        step={step}
        unit={unit}
        disabled={disabled}
        sliderAriaLabel={sliderAriaLabel}
        inputAriaLabel={inputAriaLabel}
        onPreview={onPreview}
        onCommit={onCommit}
      />
    </div>
  );
}

function StepperRow({
  label,
  description,
  value,
  min,
  max,
  step,
  delta,
  disabled = false,
  decreaseLabel,
  increaseLabel,
  onCommit,
}: {
  label: string;
  description?: string;
  value: number;
  min: number;
  max: number;
  step: number;
  delta: number;
  disabled?: boolean;
  decreaseLabel: string;
  increaseLabel: string;
  onCommit: (value: number) => void;
}) {
  return (
    <div className="grid min-w-0 grid-cols-1 items-center gap-4 md:grid-cols-[minmax(0,1fr)_auto]">
      <div className="grid min-w-0 gap-1">
        <strong className="text-[13px] font-semibold">{label}</strong>
        {description ? (
          <small className="text-[12px] leading-[1.5] text-muted-foreground">{description}</small>
        ) : null}
      </div>

      <NumberStepper
        value={value}
        min={min}
        max={max}
        step={step}
        delta={delta}
        unit="px"
        disabled={disabled}
        inputAriaLabel={label}
        decreaseLabel={decreaseLabel}
        increaseLabel={increaseLabel}
        onCommit={onCommit}
        className="w-[156px] md:justify-self-end"
      />
    </div>
  );
}
