import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { AlignLeft, AudioLines, ChevronDown, Music2, SlidersHorizontal } from "lucide-react";
import {
  FallbackLineEditor,
  SpectrumBarsPreview,
  TaskbarMiniPreview,
} from "@/components/FallbackLineEditor";
import {
  clampRollDurationMs,
  DEFAULT_ROLL_DURATION_MS,
  DEFAULT_SINGLE_LINE_ROLL_DURATION_MS,
  DEFAULT_SINGLE_LINE_ROLL_EASING,
  DEFAULT_TRANSLATION_ROLL_DURATION_MS,
  normalizeRollEasing,
  RollCurveEditor,
} from "@/components/RollCurveEditor";
import { SegmentedControl } from "@/components/SegmentedControl";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardAction,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible";
import { RadioGroup, RadioGroupItem } from "@/components/ui/radio-group";
import { Separator } from "@/components/ui/separator";
import { Switch } from "@/components/ui/switch";
import { useSettings } from "@/context/SettingsContext";
import { postHostMessage } from "@/lib/bridge";
import { deriveSpectrumDisplayMode } from "@/lib/fallbackRules";
import { getLocale, t } from "@/lib/i18n";
import type { FallbackStateKey, PrimaryDisplayMode } from "@/lib/types";
import { cn } from "@/lib/utils";

const PRIMARY_MODES: readonly {
  id: PrimaryDisplayMode;
  titleKey: string;
  descKey: string;
  icon: typeof Music2;
}[] = [
  {
    id: "Lyrics",
    titleKey: "UI_Lyrics",
    descKey: "UI_PrimaryModeLyricsDesc",
    icon: Music2,
  },
  {
    id: "Spectrum",
    titleKey: "UI_Spectrum",
    descKey: "UI_PrimaryModeSpectrumDesc",
    icon: AudioLines,
  },
  {
    id: "Text",
    titleKey: "UI_FallbackText",
    descKey: "UI_PrimaryModeTextDesc",
    icon: AlignLeft,
  },
];

const FALLBACK_STATES: readonly { key: FallbackStateKey; labelKey: string }[] = [
  { key: "searching", labelKey: "UI_Searching_18" },
  { key: "instrumental", labelKey: "UI_Instrumental" },
  { key: "notFound", labelKey: "UI_NoLyrics" },
];

export function LyricsPage() {
  const {
    settings,
    fallbackRules,
    spectrumCaptureState,
    commitSetting,
    mutateFallbackRules,
    retrySpectrumCapture,
    revokeSpectrumAudioAccess,
  } = useSettings();

  const [openFallbackKey, setOpenFallbackKey] = useState<FallbackStateKey | null>(null);
  const [enteringMode, setEnteringMode] = useState<PrimaryDisplayMode | null>(null);
  const [rollCurveOpen, setRollCurveOpen] = useState(false);

  const stageRef = useRef<HTMLDivElement>(null);
  const prevModeRef = useRef<PrimaryDisplayMode | null>(null);
  const prevHeightRef = useRef<number>(0);
  const activeAnimRef = useRef<Animation | null>(null);

  const primaryMode = fallbackRules.primaryMode;
  const isLyricsMode = primaryMode === "Lyrics";
  const singleLine = settings?.singleLineLyrics === true;
  const isEnglish = getLocale() === "en";
  const singleLineRollEasing = normalizeRollEasing(
    settings?.singleLineRollEasing,
    3,
    DEFAULT_SINGLE_LINE_ROLL_EASING
  );
  const singleLineRollDurationMs = clampRollDurationMs(
    settings?.singleLineRollDurationMs,
    DEFAULT_SINGLE_LINE_ROLL_DURATION_MS
  );
  const singleRollEasing = normalizeRollEasing(settings?.lyricRollEasing, 3);
  const singleRollDurationMs = clampRollDurationMs(
    settings?.lyricRollDurationMs,
    DEFAULT_ROLL_DURATION_MS
  );
  const doubleRollEasing = normalizeRollEasing(settings?.translationRollEasing, 3);
  const doubleRollDurationMs = clampRollDurationMs(
    settings?.translationRollDurationMs,
    DEFAULT_TRANSLATION_ROLL_DURATION_MS
  );

  const spectrumMode = deriveSpectrumDisplayMode(fallbackRules);
  const usesSpectrum = spectrumMode !== "Disabled";
  const audioGranted = Boolean(settings?.spectrumAudioAccessGranted);
  const captureBlocked = spectrumCaptureState.state === "blocked" && audioGranted && usesSpectrum;

  const audioStatusFallback = audioGranted
    ? usesSpectrum
      ? t("UI_AllowedSystemAudioIsCapturedOnlyWhileTheSpectrum")
      : t("UI_AllowedSystemAudioIsNotCapturedWhileTheSpectrum")
    : t("UI_SystemAudioCaptureHasNotBeenAllowed");
  const audioStatusMessage = spectrumCaptureState.message || audioStatusFallback;

  // Keep latest resting height tracked for both click switches and external host updates
  useEffect(() => {
    const stage = stageRef.current;
    if (!stage || typeof ResizeObserver === "undefined") return;
    const observer = new ResizeObserver(() => {
      if (!activeAnimRef.current) {
        const h = stage.getBoundingClientRect().height;
        if (h > 0) prevHeightRef.current = h;
      }
    });
    observer.observe(stage);
    return () => observer.disconnect();
  }, []);

  // Capture live stage height just before primaryMode changes so rapid switches interrupt seamlessly
  const captureStageHeight = () => {
    if (stageRef.current) {
      prevHeightRef.current = stageRef.current.getBoundingClientRect().height;
    }
  };

  useLayoutEffect(() => {
    const stage = stageRef.current;
    const prevMode = prevModeRef.current;
    prevModeRef.current = primaryMode;

    if (!stage || prevMode === null || prevMode === primaryMode) return;

    const prefersReducedMotion =
      typeof window.matchMedia === "function" &&
      window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    const startHeight = prevHeightRef.current;

    if (activeAnimRef.current) {
      activeAnimRef.current.cancel();
      activeAnimRef.current = null;
    }
    stage.style.overflow = "";

    if (prefersReducedMotion || startHeight <= 0 || typeof stage.animate !== "function") {
      return;
    }

    const endHeight = stage.getBoundingClientRect().height;
    if (endHeight <= 0 || Math.abs(endHeight - startHeight) < 1) {
      return;
    }

    setEnteringMode(primaryMode);
    stage.style.overflow = "hidden";
    const animation = stage.animate(
      [{ height: `${startHeight}px` }, { height: `${endHeight}px` }],
      {
        duration: 240,
        easing: "cubic-bezier(0.22, 1, 0.36, 1)",
      }
    );
    activeAnimRef.current = animation;

    const cleanup = () => {
      if (activeAnimRef.current === animation) {
        activeAnimRef.current = null;
        stage.style.overflow = "";
        prevHeightRef.current = stage.getBoundingClientRect().height;
        setEnteringMode(null);
      }
    };
    animation.onfinish = cleanup;
    animation.oncancel = cleanup;
  }, [primaryMode]);

  useEffect(() => {
    return () => {
      activeAnimRef.current?.cancel();
      activeAnimRef.current = null;
    };
  }, []);

  const handleSelectPrimaryMode = (next: string) => {
    if (next !== "Lyrics" && next !== "Spectrum" && next !== "Text") return;
    captureStageHeight();
    mutateFallbackRules((draft) => {
      draft.primaryMode = next;
      if (next !== "Spectrum") draft.spectrumWithLyrics = false;
    });
  };

  return (
    <div className="space-y-4">
      {/* Layer 1 & 2: Playback Display Card */}
      <Card className="gap-0 overflow-hidden py-0">
        <CardHeader className="items-center border-b border-border px-[18px] py-3.5">
          <CardTitle className="text-sm font-bold">{t("UI_PlaybackDisplayHeading")}</CardTitle>
          <CardDescription className="text-[11px]">
            {t("UI_PlaybackDisplayDescription")}
          </CardDescription>
          <CardAction className="self-center">
            <span
              id="lyricSearchStatusBadge"
              data-active={isLyricsMode}
              className="inline-flex items-center gap-1.5 rounded-full border border-border bg-background px-2.5 py-0.5 text-[11px] font-semibold whitespace-nowrap text-muted-foreground"
            >
              <span
                aria-hidden="true"
                className={cn(
                  "size-1.5 rounded-full",
                  isLyricsMode ? "bg-success" : "bg-subtle"
                )}
              />
              <span>{t(isLyricsMode ? "UI_LyricSearchActive" : "UI_LyricSearchSkipped")}</span>
            </span>
          </CardAction>
        </CardHeader>

        {/* Primary Mode Selector: Lyrics -> Spectrum -> Text */}
        <RadioGroup
          id="playbackPrimaryModes"
          value={primaryMode}
          onValueChange={handleSelectPrimaryMode}
          aria-label={t("UI_PlaybackDisplayHeading")}
          className="grid grid-cols-1 gap-2.5 border-b border-border px-[18px] py-3.5 sm:grid-cols-3"
        >
          {PRIMARY_MODES.map(({ id, titleKey, descKey, icon: Icon }) => {
            const active = primaryMode === id;
            const radioId = `primary-mode-${id}`;
            return (
              <label
                key={id}
                htmlFor={radioId}
                data-primary-mode={id}
                className={cn(
                  "grid cursor-pointer content-start gap-1 rounded-[var(--radius)] border p-3 text-left transition-[background-color,border-color,transform] duration-150 active:scale-[0.995]",
                  active
                    ? "border-choice-selected-border bg-choice-selected-bg text-foreground"
                    : "border-choice-border bg-choice-bg text-foreground hover:border-choice-hover-border hover:bg-choice-hover-bg"
                )}
              >
                <span className="flex items-center justify-between gap-2">
                  <span className="inline-flex items-center gap-1.5 text-[13px] font-semibold">
                    <Icon className={cn("size-3.5 shrink-0", active ? "opacity-100" : "opacity-75")} />
                    <span>{t(titleKey)}</span>
                  </span>
                  <RadioGroupItem id={radioId} value={id} />
                </span>
                <span className="text-[11px] leading-snug text-muted-foreground">{t(descKey)}</span>
              </label>
            );
          })}
        </RadioGroup>

        {/* Contextual Stage with Smooth Height Transition */}
        <div id="playbackModeStage" ref={stageRef} className="playback-mode-stage">
          {primaryMode === "Lyrics" && (
            <div
              data-primary-panel="Lyrics"
              className={cn(
                "space-y-2.5 px-[18px] pt-3.5 pb-4",
                enteringMode === "Lyrics" && "animate-in fade-in-0 slide-in-from-top-1 duration-200"
              )}
              onKeyDown={(event) => {
                if (event.key === "Escape" && openFallbackKey) {
                  setOpenFallbackKey(null);
                }
              }}
            >
              <div className="flex flex-wrap items-baseline justify-between gap-2">
                <strong className="text-xs font-semibold text-foreground">
                  {t("UI_FallbackSectionHeading")}
                </strong>
                <span className="text-[11px] text-muted-foreground">
                  {t("UI_FallbackSectionDescription")}
                </span>
              </div>

              <div id="lyricsFallbackRules" className="grid gap-2.5">
                {FALLBACK_STATES.map(({ key, labelKey }) => {
                  const rule = fallbackRules[key];
                  const stateLabel = t(labelKey);
                  const isOpen = !rule.useSpectrum && openFallbackKey === key;

                  return (
                    <Collapsible
                      key={key}
                      open={isOpen}
                      onOpenChange={(nextOpen) => {
                        if (rule.useSpectrum) return;
                        setOpenFallbackKey(nextOpen ? key : null);
                      }}
                      asChild
                    >
                      <section
                        data-fallback-state={key}
                        className={cn(
                          "overflow-hidden rounded-[var(--radius)] border bg-background transition-all",
                          isOpen ? "border-input shadow-xs" : "border-border hover:border-input"
                        )}
                      >
                        <div
                          className={cn(
                            "grid items-center gap-3 px-3.5 py-2.5",
                            isEnglish
                              ? "grid-cols-[minmax(86px,114px)_minmax(0,1fr)_158px_88px]"
                              : "grid-cols-[minmax(86px,114px)_minmax(0,1fr)_120px_66px]"
                          )}
                        >
                          <strong className="truncate text-[13px] font-semibold text-foreground">
                            {stateLabel}
                          </strong>

                          <TaskbarMiniPreview
                            rule={rule}
                            stateKey={key}
                            singleLine={singleLine}
                          />

                          {key === "searching" ? (
                            <span className="justify-self-center text-[11px] font-medium whitespace-nowrap text-subtle">
                              {t("UI_FallbackTextOnly")}
                            </span>
                          ) : (
                            <SegmentedControl
                              size="sm"
                              trackVariant="seg"
                              thumbSurface="active"
                              ariaLabel={`${stateLabel} ${t("UI_DisplayMode")}`}
                              value={rule.useSpectrum ? "spectrum" : "text"}
                              className="grid w-full grid-cols-2"
                              itemClassName="px-1.5"
                              options={[
                                {
                                  value: "spectrum",
                                  label: t("UI_Spectrum"),
                                  icon: <AudioLines className="size-3 shrink-0" />,
                                  dataAttributes: { "data-fallback-mode": "spectrum" },
                                },
                                {
                                  value: "text",
                                  label: t("UI_FallbackText"),
                                  icon: <AlignLeft className="size-3 shrink-0" />,
                                  dataAttributes: { "data-fallback-mode": "text" },
                                },
                              ]}
                              onValueChange={(nextMode) => {
                                const useSpectrum = nextMode === "spectrum";
                                if (useSpectrum && openFallbackKey === key) {
                                  setOpenFallbackKey(null);
                                }
                                mutateFallbackRules((draft) => {
                                  draft[key].useSpectrum = useSpectrum;
                                });
                              }}
                            />
                          )}

                          {rule.useSpectrum ? (
                            <span aria-hidden="true" />
                          ) : (
                            <CollapsibleTrigger asChild>
                              <button
                                type="button"
                                data-fallback-change={key}
                                aria-label={`${t("UI_FallbackChange")} ${stateLabel}`}
                                className={cn(
                                  "inline-flex min-h-[28px] items-center justify-self-end gap-1 rounded-[7px] border px-2 text-xs font-semibold whitespace-nowrap transition-colors outline-none focus-visible:ring-2 focus-visible:ring-ring",
                                  isOpen
                                    ? "border-border bg-card text-foreground"
                                    : "border-transparent text-muted-foreground hover:bg-nav-hover hover:text-foreground"
                                )}
                              >
                                <span>{t(isOpen ? "UI_FallbackCollapse" : "UI_FallbackChange")}</span>
                                <ChevronDown
                                  className={cn(
                                    "size-3.5 transition-transform duration-200",
                                    isOpen && "rotate-180"
                                  )}
                                />
                              </button>
                            </CollapsibleTrigger>
                          )}
                        </div>

                        <CollapsibleContent>
                          <FallbackLineEditor
                            stateKey={key}
                            stateLabel={stateLabel}
                            rule={rule}
                            singleLine={singleLine}
                            onMutateLine={(lineKey, mutator) =>
                              mutateFallbackRules((draft) => {
                                mutator(draft[key][lineKey]);
                              })
                            }
                          />
                        </CollapsibleContent>
                      </section>
                    </Collapsible>
                  );
                })}
              </div>
            </div>
          )}

          {primaryMode === "Spectrum" && (
            <div
              data-primary-panel="Spectrum"
              className={cn(
                "space-y-2.5 px-[18px] pt-3.5 pb-4",
                enteringMode === "Spectrum" &&
                  "animate-in fade-in-0 slide-in-from-top-1 duration-200"
              )}
            >
              <div className="flex flex-wrap items-baseline justify-between gap-2">
                <strong className="text-xs font-semibold text-foreground">
                  {t("UI_SpectrumModeSectionHeading")}
                </strong>
                <span className="text-[11px] text-muted-foreground">
                  {t("UI_SpectrumModeSectionDescription")}
                </span>
              </div>

              <article
                id="playbackSpectrumPreview"
                className="overflow-hidden rounded-[var(--radius)] border border-border bg-background"
              >
                <div className="grid grid-cols-[minmax(86px,114px)_minmax(0,1fr)] items-center gap-3 px-3.5 py-2.5">
                  <strong className="truncate text-[13px] font-semibold text-foreground">
                    {t("UI_AudioSpectrumLabel")}
                  </strong>
                  <div className="flex min-w-0 items-center gap-2.5 rounded-[7px] border border-border bg-preview-bg py-[5px] pr-2.5 pl-1.5">
                    <span
                      aria-hidden="true"
                      className="grid size-[30px] shrink-0 place-items-center rounded-[6px] border border-input bg-secondary text-[11px] font-bold tracking-[0.02em] text-foreground"
                    >
                      TL
                    </span>
                    <SpectrumBarsPreview />
                  </div>
                </div>
              </article>
            </div>
          )}

          {primaryMode === "Text" && (
            <div
              data-primary-panel="Text"
              className={cn(
                "space-y-2.5 px-[18px] pt-3.5 pb-4",
                enteringMode === "Text" && "animate-in fade-in-0 slide-in-from-top-1 duration-200"
              )}
            >
              <div className="flex flex-wrap items-baseline justify-between gap-2">
                <strong className="text-xs font-semibold text-foreground">
                  {t("UI_TextModeSectionHeading")}
                </strong>
                <span className="text-[11px] text-muted-foreground">
                  {t("UI_TextModeSectionDescription")}
                </span>
              </div>

              <section
                id="playbackTextRule"
                data-fallback-state="textMode"
                className="overflow-hidden rounded-[var(--radius)] border border-input bg-background shadow-xs"
              >
                <div className="grid grid-cols-[minmax(86px,114px)_minmax(0,1fr)] items-center gap-3 px-3.5 py-2.5">
                  <strong className="truncate text-[13px] font-semibold text-foreground">
                    {t("UI_PlaybackPreviewLabel")}
                  </strong>
                  <TaskbarMiniPreview
                    rule={fallbackRules.textMode}
                    stateKey="textMode"
                    singleLine={singleLine}
                  />
                </div>

                <FallbackLineEditor
                  stateKey="textMode"
                  stateLabel={t("UI_FallbackText")}
                  rule={fallbackRules.textMode}
                  singleLine={singleLine}
                  onMutateLine={(lineKey, mutator) =>
                    mutateFallbackRules((draft) => {
                      mutator(draft.textMode[lineKey]);
                    })
                  }
                />
              </section>
            </div>
          )}
        </div>
      </Card>

      {/* Layer 3: Compact Dual Linked Cards (aligned to 18px horizontal padding) */}
      <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
        <Card>
          <CardHeader className="items-center px-[18px] pt-3.5 pb-2">
            <CardTitle className="text-[13px] font-bold">{t("UI_LyricsBehaviorTitle")}</CardTitle>
            <CardAction className="self-center">
              <Badge
                id="lyricsBehaviorModeBadge"
                variant="outline"
                className="px-2 py-0 text-[11px] font-medium text-muted-foreground"
              >
                {t(isLyricsMode ? "UI_ModeEffectActive" : "UI_ModeEffectLyricsOnly")}
              </Badge>
            </CardAction>
          </CardHeader>
          <CardContent className="space-y-2 px-[18px] pt-1 pb-3.5">
            <div
              data-lyrics-mode-only=""
              className={cn(
                "flex min-h-[28px] items-center justify-between gap-3 transition-opacity",
                !isLyricsMode && "opacity-45 hover:opacity-85 focus-within:opacity-85"
              )}
            >
              <label htmlFor="showLyricTranslationSwitch" className="text-xs font-medium">
                {t("UI_ShowLyricTranslations")}
              </label>
              <Switch
                id="showLyricTranslationSwitch"
                size="sm"
                checked={Boolean(settings?.showLyricTranslation)}
                aria-label={t("UI_ShowLyricTranslations")}
                onCheckedChange={(checked) => commitSetting("showLyricTranslation", checked)}
              />
            </div>

            <div
              data-lyrics-mode-only=""
              className={cn(
                "flex min-h-[28px] items-center justify-between gap-3 transition-opacity",
                !isLyricsMode && "opacity-45 hover:opacity-85 focus-within:opacity-85"
              )}
            >
              <label htmlFor="enableWordScanningSwitch" className="text-xs font-medium">
                {t("UI_WordHighlighting")}
              </label>
              <Switch
                id="enableWordScanningSwitch"
                size="sm"
                checked={Boolean(settings?.enableWordScanning)}
                aria-label={t("UI_WordHighlighting")}
                onCheckedChange={(checked) => commitSetting("enableWordScanning", checked)}
              />
            </div>
          </CardContent>
        </Card>

        <Card>
          <CardHeader className="items-center px-[18px] pt-3.5 pb-2">
            <CardTitle className="text-[13px] font-bold">{t("UI_SystemAudioAccess")}</CardTitle>
            <CardAction className="self-center">
              <Badge
                id="spectrumUsageBadge"
                variant="outline"
                className="px-2 py-0 text-[11px] font-medium text-muted-foreground"
              >
                {t(usesSpectrum ? "UI_SpectrumInUseBadge" : "UI_SpectrumNotInUseBadge")}
              </Badge>
            </CardAction>
          </CardHeader>
          <CardContent className="flex flex-1 flex-col justify-between gap-2.5 px-[18px] pt-1 pb-3.5">
            <p
              id="spectrumAudioAccessStatus"
              role="status"
              aria-live="polite"
              data-state={spectrumCaptureState.state}
              className={cn(
                "m-0 text-xs leading-relaxed",
                captureBlocked ? "text-destructive" : "text-muted-foreground"
              )}
            >
              {audioStatusMessage}
            </p>
            {(captureBlocked || audioGranted) && (
              <div className="flex flex-wrap items-center justify-end gap-2">
                {captureBlocked && (
                  <Button
                    id="retrySpectrumAudioAccessButton"
                    type="button"
                    variant="secondary"
                    size="sm"
                    className="h-7 rounded-[var(--radius-sm)] border border-input px-2.5 text-xs"
                    onClick={retrySpectrumCapture}
                  >
                    {t("UI_Retry")}
                  </Button>
                )}
                {audioGranted && usesSpectrum && (
                  <Button
                    id="openSpectrumTuningFromLyricsButton"
                    type="button"
                    variant="secondary"
                    size="sm"
                    className="h-7 gap-1.5 rounded-[var(--radius-sm)] border border-input bg-secondary px-2.5 text-xs font-semibold text-foreground hover:bg-surface-hover"
                    onClick={() => postHostMessage({ type: "openSpectrumTuning" })}
                  >
                    <SlidersHorizontal className="size-3 shrink-0" />
                    <span>{t("UI_OpenTuning")}</span>
                  </Button>
                )}
                {audioGranted && (
                  <Button
                    id="revokeSpectrumAudioAccessButton"
                    type="button"
                    variant="outline"
                    size="sm"
                    className="h-7 rounded-[var(--radius-sm)] border-destructive/30 bg-transparent px-2.5 text-xs font-semibold text-destructive hover:border-destructive/50 hover:bg-destructive/10 hover:text-destructive"
                    onClick={revokeSpectrumAudioAccess}
                  >
                    {t("UI_StopAndRevoke")}
                  </Button>
                )}
              </div>
            )}
          </CardContent>
        </Card>
      </div>

      {/* Layer 4: Collapsible Lyric Roll Animation Curve Editor */}
      <Collapsible open={rollCurveOpen} onOpenChange={setRollCurveOpen}>
        <Card>
          <CollapsibleTrigger asChild>
            <button
              id="rollAnimationToggleButton"
              type="button"
              className="flex w-full items-center justify-between gap-4 px-[18px] py-3.5 text-left transition-colors outline-none hover:bg-nav-hover/50 focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-inset"
            >
              <div className="min-w-0 space-y-0.5">
                <div className="text-sm leading-snug font-bold text-foreground">
                  {t("UI_RollAnimationTitle")}
                </div>
                <div className="text-[11px] leading-[1.5] text-muted-foreground">
                  {t("UI_RollAnimationDescription")}
                </div>
              </div>

              <div className="flex shrink-0 items-center gap-2.5">
                <span
                  data-roll-summary=""
                  className="inline-flex flex-wrap items-center justify-end gap-2 rounded-[var(--radius-sm)] border border-border bg-background px-2.5 py-1 text-[11px] font-medium text-muted-foreground"
                >
                  <span className="inline-flex items-center gap-1">
                    <span className="text-foreground">{t("UI_RollModeSingle")}</span>
                    <span className="font-mono tabular-nums">{singleRollDurationMs}ms</span>
                  </span>
                  <span aria-hidden="true" className="opacity-35">
                    ·
                  </span>
                  <span className="inline-flex items-center gap-1">
                    <span className="text-foreground">{t("UI_RollModeDouble")}</span>
                    <span className="font-mono tabular-nums">{doubleRollDurationMs}ms</span>
                  </span>
                  <span aria-hidden="true" className="opacity-35">
                    ·
                  </span>
                  <span className="inline-flex items-center gap-1">
                    <span className="text-foreground">{t("UI_RollModeSingleLine")}</span>
                    <span className="font-mono tabular-nums">{singleLineRollDurationMs}ms</span>
                  </span>
                </span>
                <ChevronDown
                  className={cn(
                    "size-4 shrink-0 text-muted-foreground transition-transform duration-200",
                    rollCurveOpen && "rotate-180"
                  )}
                />
              </div>
            </button>
          </CollapsibleTrigger>

          <CollapsibleContent>
            <Separator />
            <CardContent className="px-[18px] py-4">
              <RollCurveEditor
                initialMode={singleLine ? "singleLine" : "single"}
                singleLineEasing={singleLineRollEasing}
                singleLineDurationMs={singleLineRollDurationMs}
                singleEasing={singleRollEasing}
                singleDurationMs={singleRollDurationMs}
                doubleEasing={doubleRollEasing}
                doubleDurationMs={doubleRollDurationMs}
                onCommitSingleLineEasing={(next) => commitSetting("singleLineRollEasing", next)}
                onCommitSingleLineDurationMs={(next) =>
                  commitSetting("singleLineRollDurationMs", next)
                }
                onCommitSingleEasing={(next) => commitSetting("lyricRollEasing", next)}
                onCommitSingleDurationMs={(next) => commitSetting("lyricRollDurationMs", next)}
                onCommitDoubleEasing={(next) => commitSetting("translationRollEasing", next)}
                onCommitDoubleDurationMs={(next) =>
                  commitSetting("translationRollDurationMs", next)
                }
              />
            </CardContent>
          </CollapsibleContent>
        </Card>
      </Collapsible>

      {/* Bottom Panel: Cross-mode Window Visibility */}
      <Card className="gap-0 overflow-hidden py-0">
        <CardHeader className="border-b border-border px-[18px] py-3.5">
          <CardTitle className="text-sm font-bold">{t("UI_WindowVisibilityTitle")}</CardTitle>
          <CardDescription className="text-[11px]">
            {t("UI_ChooseWhenLyricsAppearAndHowTranslationsAndWord")}
          </CardDescription>
        </CardHeader>
        <CardContent className="p-0">
          <div className="flex min-h-[54px] items-center justify-between gap-4 px-[18px] py-2.5">
            <label htmlFor="showLyricsOnStartupSwitch" className="text-[13px] font-semibold">
              {t("UI_ShowLyricsOnStartup")}
            </label>
            <Switch
              id="showLyricsOnStartupSwitch"
              checked={settings?.showLyricsOnStartup !== false}
              aria-label={t("UI_ShowLyricsOnStartup")}
              onCheckedChange={(checked) => commitSetting("showLyricsOnStartup", checked)}
            />
          </div>
          <Separator />
          <div className="flex min-h-[54px] items-center justify-between gap-4 px-[18px] py-2.5">
            <div className="min-w-0 space-y-0.5">
              <label
                htmlFor="autoHideWhenNoPlaybackSwitch"
                className="block text-[13px] font-semibold"
              >
                {t("UI_HideWhenNoMediaIsActive")}
              </label>
              <p className="m-0 text-[11px] text-muted-foreground">
                {t("UI_HideTheLyricAreaWhenNoMediaIsDetected")}
              </p>
            </div>
            <Switch
              id="autoHideWhenNoPlaybackSwitch"
              checked={Boolean(settings?.autoHideWhenNoPlayback)}
              aria-label={t("UI_HideWhenNoMediaIsActive")}
              onCheckedChange={(checked) => commitSetting("autoHideWhenNoPlayback", checked)}
            />
          </div>
        </CardContent>
      </Card>
    </div>
  );
}
