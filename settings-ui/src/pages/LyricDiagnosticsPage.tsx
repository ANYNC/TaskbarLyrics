import { useEffect, useRef, useState } from "react";
import { ChevronRight, Loader2, RotateCcw } from "lucide-react";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import {
  Collapsible,
  CollapsibleContent,
  CollapsibleTrigger,
} from "@/components/ui/collapsible";
import { Input } from "@/components/ui/input";
import { diagnosticCandidateKey, useSettings } from "@/context/SettingsContext";
import { formatText, getLocale, t } from "@/lib/i18n";
import { lyricProviderDisplayName } from "@/lib/sourceCatalog";
import type {
  LyricDiagnosticCandidate,
  LyricDiagnosticProvider,
  LyricDiagnosticSelection,
  LyricDiagnosticTrack,
} from "@/lib/types";
import { cn } from "@/lib/utils";

const DEFAULT_ADMIT_SCORE = 80;
const DEFAULT_PREFERRED_SCORE = 95;
const MIN_CONFIGURABLE_SCORE = 30;
const MAX_ADMIT_SCORE = 95;
const MAX_PREFERRED_SCORE = 100;

const THRESHOLD_PRESETS = [
  { id: "loose", labelKey: "UI_LyricMatchPresetLoose", admit: 70, preferred: 90 },
  { id: "balanced", labelKey: "UI_LyricMatchPresetBalanced", admit: 80, preferred: 95 },
  { id: "strict", labelKey: "UI_LyricMatchPresetStrict", admit: 88, preferred: 98 },
] as const;

const SCALE_TICKS = [30, 40, 50, 60, 70, 80, 90, 100] as const;

function clampInt(value: unknown, min: number, max: number, fallback: number): number {
  const num = Number(value);
  if (!Number.isFinite(num)) return fallback;
  return Math.min(max, Math.max(min, Math.round(num)));
}

function normalizeThresholdPair(
  rawAdmit: unknown,
  rawPreferred: unknown,
  anchor: "admit" | "preferred" = "admit"
): { admit: number; preferred: number } {
  let admit = clampInt(rawAdmit, MIN_CONFIGURABLE_SCORE, MAX_ADMIT_SCORE, DEFAULT_ADMIT_SCORE);
  let preferred = clampInt(rawPreferred, MIN_CONFIGURABLE_SCORE, MAX_PREFERRED_SCORE, DEFAULT_PREFERRED_SCORE);
  if (anchor === "admit") {
    if (admit > preferred) preferred = admit;
  } else if (preferred < admit) {
    admit = Math.min(preferred, MAX_ADMIT_SCORE);
  }
  return { admit, preferred };
}

function scoreToPercent(score: number): number {
  return ((score - MIN_CONFIGURABLE_SCORE) / (MAX_PREFERRED_SCORE - MIN_CONFIGURABLE_SCORE)) * 100;
}

interface SearchQueryDraft {
  title: string;
  artist: string;
  album: string;
}

function trackArtistText(track: LyricDiagnosticTrack | null | undefined): string {
  if (!track) return "";
  if (Array.isArray(track.artists)) {
    return track.artists
      .filter((item) => item !== null && item !== undefined)
      .map((item) => String(item).trim())
      .filter(Boolean)
      .join(" / ");
  }
  return track.artist ? String(track.artist).trim() : "";
}

function trackToDraft(track: LyricDiagnosticTrack | null | undefined): SearchQueryDraft {
  return {
    title: track?.title ? String(track.title).trim() : "",
    artist: trackArtistText(track),
    album: track?.album ? String(track.album).trim() : "",
  };
}

function trackIdentityKey(track: LyricDiagnosticTrack | null | undefined): string {
  if (!track) return "";
  const source = track.sourceApp ? String(track.sourceApp).trim().toUpperCase() : "";
  const title = track.title ? String(track.title).trim().toUpperCase() : "";
  const artist = trackArtistText(track).toUpperCase();
  if (!title) return "";
  return `${source}|${title}|${artist}`;
}

function formatTrackDisplayLabel(track: LyricDiagnosticTrack | null | undefined): string {
  const title = diagString(track?.title, t("UI_CurrentTrack"));
  const artist = trackArtistText(track);
  return artist ? `${title} - ${artist}` : title;
}

function diagString(value: unknown, fallback = "--"): string {
  if (value === null || value === undefined) return fallback;
  const text = String(value).trim();
  return text || fallback;
}

function rawId(value: unknown): string {
  return value === null || value === undefined ? "" : String(value);
}

function diagDurationSeconds(value: unknown): number {
  if (typeof value === "number" && Number.isFinite(value)) return Math.max(0, value);
  if (typeof value !== "string") return 0;
  const text = value.trim();
  const numeric = Number(text);
  if (Number.isFinite(numeric)) return Math.max(0, numeric);
  const parts = text.split(":").map(Number);
  if (parts.length === 3 && parts.every(Number.isFinite)) {
    return Math.max(0, parts[0] * 3600 + parts[1] * 60 + parts[2]);
  }
  if (parts.length === 2 && parts.every(Number.isFinite)) {
    return Math.max(0, parts[0] * 60 + parts[1]);
  }
  const iso = /^PT(?:(\d+(?:\.\d+)?)H)?(?:(\d+(?:\.\d+)?)M)?(?:(\d+(?:\.\d+)?)S)?$/i.exec(text);
  if (iso) {
    return Math.max(0, Number(iso[1] || 0) * 3600 + Number(iso[2] || 0) * 60 + Number(iso[3] || 0));
  }
  return 0;
}

function formatDiagDuration(value: unknown): string {
  const seconds = diagDurationSeconds(value);
  if (!seconds) return "--";
  const rounded = Math.round(seconds);
  const minutes = Math.floor(rounded / 60);
  const rem = String(rounded % 60).padStart(2, "0");
  return `${minutes}:${rem}`;
}

function diagArtists(value: unknown, fallback = "--"): string {
  if (!Array.isArray(value)) return fallback;
  const cleaned = value
    .filter((item) => item !== null && item !== undefined)
    .map((item) => String(item).trim())
    .filter(Boolean);
  return cleaned.length > 0 ? cleaned.join(" / ") : fallback;
}

function providerStateLabel(value: string | undefined): string {
  switch (value) {
    case "Succeeded":
      return t("UI_Success");
    case "IdentityRejected":
      return t("UI_IdentityRejected");
    case "NoLyrics":
      return t("UI_NoLyrics");
    case "InvalidContent":
      return t("UI_InvalidContent");
    case "Failed":
      return t("UI_Failed");
    case "TimedOut":
      return t("UI_TimedOut");
    case "Disabled":
      return t("UI_Disabled_11");
    case "Canceled":
      return t("UI_Canceled");
    default:
      return value ? String(value) : t("UI_Incomplete");
  }
}

function diagBadgeStyle(
  kind: "selected" | "accepted" | "success" | "rejected" | "error" | "high-confidence" | "unknown"
): string {
  if (kind === "selected" || kind === "accepted" || kind === "success") {
    return "border-success/40 bg-success/13 text-success";
  }
  if (kind === "rejected" || kind === "error") {
    return "border-destructive/40 bg-destructive/12 text-destructive";
  }
  if (kind === "high-confidence") {
    return "border-primary/40 bg-primary/10 text-foreground";
  }
  return "border-border bg-secondary text-muted-foreground";
}

function candidateMatchesSelection(
  selection: LyricDiagnosticSelection | null | undefined,
  providerId: string,
  candidateId: string
): boolean {
  if (!selection) return false;
  const selProvider = rawId(selection.providerId);
  const selCandidate = rawId(selection.candidateId);
  return (
    Boolean(selProvider && selCandidate && providerId && candidateId) &&
    selProvider.toLowerCase() === providerId.toLowerCase() &&
    selCandidate === candidateId
  );
}

function formatDiagTimestamp(value: unknown): string {
  if (!value) return "";
  const date = new Date(String(value));
  if (Number.isNaN(date.getTime())) return "";
  return new Intl.DateTimeFormat(getLocale(), {
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit",
  }).format(date);
}

export function LyricDiagnosticsPage() {
  const {
    settings,
    commitSetting,
    lyricDiagnostics,
    lyricDiagnosticsCurrentTrack,
    runLyricDiagnostics,
    applyLyricDiagnosticCandidate,
  } = useSettings();

  const { status, report, apply } = lyricDiagnostics;
  const boundTrack =
    lyricDiagnosticsCurrentTrack ??
    report?.originalTrack ??
    lyricDiagnostics.track ??
    null;
  const liveTrack = lyricDiagnosticsCurrentTrack;
  const liveTrackKey = trackIdentityKey(liveTrack);

  const [draft, setDraft] = useState<SearchQueryDraft>(() => trackToDraft(boundTrack));
  const [syncedTrackKey, setSyncedTrackKey] = useState<string>(() => trackIdentityKey(boundTrack));
  const [isDirty, setIsDirty] = useState(false);
  const [titleError, setTitleError] = useState(false);
  const titleInputRef = useRef<HTMLInputElement | null>(null);

  const { admit: committedAdmit, preferred: committedPreferred } = normalizeThresholdPair(
    settings?.lyricMatchScoreThreshold,
    settings?.lyricMatchPreferredScoreThreshold,
    "admit"
  );
  const [dragThresholds, setDragThresholds] = useState<{ admit: number; preferred: number } | null>(
    null
  );
  const [draggingThumb, setDraggingThumb] = useState<"admit" | "preferred" | null>(null);
  const admitThreshold = dragThresholds?.admit ?? committedAdmit;
  const preferredThreshold = dragThresholds?.preferred ?? committedPreferred;
  const [admitInput, setAdmitInput] = useState<string>(() => String(admitThreshold));
  const [preferredInput, setPreferredInput] = useState<string>(() => String(preferredThreshold));
  const [lastMovedThumb, setLastMovedThumb] = useState<"admit" | "preferred">("admit");
  const dualSliderRef = useRef<HTMLDivElement | null>(null);
  const sliderRectRef = useRef<DOMRect | null>(null);
  const activeThumbRef = useRef<"admit" | "preferred" | null>(null);
  const dragThresholdsRef = useRef<{ admit: number; preferred: number } | null>(null);
  const admitThumbRef = useRef<HTMLDivElement | null>(null);
  const preferredThumbRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    setAdmitInput(String(admitThreshold));
  }, [admitThreshold]);

  useEffect(() => {
    setPreferredInput(String(preferredThreshold));
  }, [preferredThreshold]);

  useEffect(() => {
    if (!isDirty) {
      setDraft(trackToDraft(liveTrack));
      setSyncedTrackKey(liveTrackKey);
      setTitleError(false);
    }
  }, [isDirty, liveTrack, liveTrackKey]);

  const liveDraft = trackToDraft(liveTrack);
  const trimmedDraft: SearchQueryDraft = {
    title: draft.title.trim(),
    artist: draft.artist.trim(),
    album: draft.album.trim(),
  };
  const isCustomDraft = Boolean(
    liveTrack &&
      (trimmedDraft.title !== liveDraft.title ||
        trimmedDraft.artist !== liveDraft.artist ||
        trimmedDraft.album !== liveDraft.album)
  );
  const hasTrackSwitchedWhileEditing = Boolean(
    isDirty && liveTrack && liveTrackKey && liveTrackKey !== syncedTrackKey
  );

  const handleFieldChange = (field: keyof SearchQueryDraft, value: string) => {
    setDraft((prev) => ({ ...prev, [field]: value }));
    setIsDirty(true);
    if (field === "title" && value.trim()) {
      setTitleError(false);
    }
  };

  const handleSyncToCurrentTrack = () => {
    setDraft(trackToDraft(liveTrack));
    setSyncedTrackKey(liveTrackKey);
    setIsDirty(false);
    setTitleError(false);
  };

  const handleSearch = () => {
    if (isBusy) return;
    if (!liveTrack && !trimmedDraft.title) {
      runLyricDiagnostics(null);
      return;
    }
    if (!trimmedDraft.title) {
      setTitleError(true);
      titleInputRef.current?.focus();
      return;
    }
    setTitleError(false);
    if (liveTrack && !isCustomDraft) {
      runLyricDiagnostics(null);
    } else {
      runLyricDiagnostics({
        title: trimmedDraft.title,
        artist: trimmedDraft.artist,
        album: trimmedDraft.album,
      });
    }
  };

  const handleInputKeyDown = (event: React.KeyboardEvent<HTMLInputElement>) => {
    if (event.key === "Enter") {
      event.preventDefault();
      handleSearch();
    }
  };

  const commitThresholds = (
    nextAdmit: unknown,
    nextPreferred: unknown,
    anchor: "admit" | "preferred" = "admit"
  ) => {
    const normalized = normalizeThresholdPair(nextAdmit, nextPreferred, anchor);
    setAdmitInput(String(normalized.admit));
    setPreferredInput(String(normalized.preferred));
    setLastMovedThumb(anchor);
    if (normalized.admit !== committedAdmit || normalized.preferred !== committedPreferred) {
      commitSetting("lyricMatchScoreThresholds", {
        minScore: normalized.admit,
        preferredScore: normalized.preferred,
      });
    }
  };

  const updateDragPreview = (
    nextAdmit: unknown,
    nextPreferred: unknown,
    anchor: "admit" | "preferred"
  ) => {
    const normalized = normalizeThresholdPair(nextAdmit, nextPreferred, anchor);
    const prev = dragThresholdsRef.current;
    if (prev && prev.admit === normalized.admit && prev.preferred === normalized.preferred) {
      return;
    }
    dragThresholdsRef.current = normalized;
    setDragThresholds(normalized);
  };

  const handleAdmitInputChange = (raw: string) => {
    setAdmitInput(raw);
    if (raw.trim() === "") return;
    const parsed = Number(raw);
    if (Number.isFinite(parsed) && parsed >= MIN_CONFIGURABLE_SCORE && parsed <= MAX_ADMIT_SCORE) {
      commitThresholds(parsed, preferredThreshold, "admit");
    }
  };

  const handleAdmitInputBlur = () => {
    const parsed = Number(admitInput);
    if (Number.isFinite(parsed)) {
      commitThresholds(parsed, preferredThreshold, "admit");
    } else {
      setAdmitInput(String(admitThreshold));
    }
  };

  const handlePreferredInputChange = (raw: string) => {
    setPreferredInput(raw);
    if (raw.trim() === "") return;
    const parsed = Number(raw);
    if (Number.isFinite(parsed) && parsed >= MIN_CONFIGURABLE_SCORE && parsed <= MAX_PREFERRED_SCORE) {
      commitThresholds(admitThreshold, parsed, "preferred");
    }
  };

  const handlePreferredInputBlur = () => {
    const parsed = Number(preferredInput);
    if (Number.isFinite(parsed)) {
      commitThresholds(admitThreshold, parsed, "preferred");
    } else {
      setPreferredInput(String(preferredThreshold));
    }
  };

  const scoreFromClientX = (clientX: number): number => {
    const rect =
      sliderRectRef.current && sliderRectRef.current.width > 0
        ? sliderRectRef.current
        : dualSliderRef.current?.getBoundingClientRect();
    if (!rect || rect.width <= 0) return admitThreshold;
    const ratio = Math.min(1, Math.max(0, (clientX - rect.left) / rect.width));
    return Math.round(MIN_CONFIGURABLE_SCORE + ratio * (MAX_PREFERRED_SCORE - MIN_CONFIGURABLE_SCORE));
  };

  const handleDualSliderPointerDown = (event: React.PointerEvent<HTMLDivElement>) => {
    if (event.button !== 0 && event.pointerType === "mouse") return;
    sliderRectRef.current = dualSliderRef.current?.getBoundingClientRect() ?? null;
    const target = event.target as HTMLElement | null;
    const clickedScore = scoreFromClientX(event.clientX);
    let chosen: "admit" | "preferred";
    if (target?.closest('[data-thumb="admit"]')) {
      chosen = "admit";
    } else if (target?.closest('[data-thumb="preferred"]')) {
      chosen = "preferred";
    } else {
      const distAdmit = Math.abs(clickedScore - admitThreshold);
      const distPreferred = Math.abs(clickedScore - preferredThreshold);
      if (distAdmit === distPreferred) {
        chosen = clickedScore < admitThreshold ? "admit" : "preferred";
      } else {
        chosen = distAdmit < distPreferred ? "admit" : "preferred";
      }
    }
    activeThumbRef.current = chosen;
    setDraggingThumb(chosen);
    setLastMovedThumb(chosen);
    event.currentTarget.setPointerCapture?.(event.pointerId);
    if (chosen === "admit") {
      updateDragPreview(clickedScore, preferredThreshold, "admit");
      admitThumbRef.current?.focus({ preventScroll: true });
    } else {
      updateDragPreview(admitThreshold, clickedScore, "preferred");
      preferredThumbRef.current?.focus({ preventScroll: true });
    }
  };

  const handleDualSliderPointerMove = (event: React.PointerEvent<HTMLDivElement>) => {
    const active = activeThumbRef.current;
    if (!active) return;
    const score = scoreFromClientX(event.clientX);
    const base = dragThresholdsRef.current ?? {
      admit: committedAdmit,
      preferred: committedPreferred,
    };
    if (active === "admit") {
      updateDragPreview(score, base.preferred, "admit");
    } else {
      updateDragPreview(base.admit, score, "preferred");
    }
  };

  const finishDualSliderDrag = (commit: boolean) => {
    const active = activeThumbRef.current;
    if (!active) return;
    const finalPair = dragThresholdsRef.current;
    activeThumbRef.current = null;
    dragThresholdsRef.current = null;
    sliderRectRef.current = null;
    setDraggingThumb(null);
    setDragThresholds(null);
    if (commit && finalPair) {
      commitThresholds(finalPair.admit, finalPair.preferred, active);
    }
  };

  const handleDualSliderPointerUp = () => {
    finishDualSliderDrag(true);
  };

  const handleDualSliderPointerCancel = () => {
    finishDualSliderDrag(true);
  };

  const handleThumbKeyDown = (kind: "admit" | "preferred", event: React.KeyboardEvent<HTMLDivElement>) => {
    if (event.key === "ArrowLeft" || event.key === "ArrowDown") {
      event.preventDefault();
      if (kind === "admit") commitThresholds(admitThreshold - 1, preferredThreshold, "admit");
      else commitThresholds(admitThreshold, preferredThreshold - 1, "preferred");
    } else if (event.key === "ArrowRight" || event.key === "ArrowUp") {
      event.preventDefault();
      if (kind === "admit") commitThresholds(admitThreshold + 1, preferredThreshold, "admit");
      else commitThresholds(admitThreshold, preferredThreshold + 1, "preferred");
    } else if (event.key === "Home") {
      event.preventDefault();
      if (kind === "admit") commitThresholds(MIN_CONFIGURABLE_SCORE, preferredThreshold, "admit");
      else commitThresholds(admitThreshold, MIN_CONFIGURABLE_SCORE, "preferred");
    } else if (event.key === "End") {
      event.preventDefault();
      if (kind === "admit") commitThresholds(MAX_ADMIT_SCORE, preferredThreshold, "admit");
      else commitThresholds(admitThreshold, MAX_PREFERRED_SCORE, "preferred");
    }
  };

  const searchingTitle = diagString(
    lyricDiagnostics.queryTrack?.title ??
      report?.effectiveTrack?.title ??
      boundTrack?.title,
    t("UI_CurrentTrack")
  );

  let statusMessage = t("UI_NoSearchYetClickFindLyricsToSeeMatches");
  if (status === "running") {
    statusMessage = formatText("UI_SearchingForLyricsFor", searchingTitle);
  } else if (status === "success") {
    statusMessage = report?.selection
      ? t("UI_MatchingCompleteUsableLyricsFound")
      : t("UI_MatchingCompleteNoCandidatePassedAllChecks");
  } else if (status === "empty") {
    statusMessage = diagString(lyricDiagnostics.message, t("UI_NoSMTCTrackAvailableForMatching"));
  } else if (status === "error") {
    statusMessage = diagString(lyricDiagnostics.message, t("UI_LyricMatchingFailedPleaseRetryLater"));
  }

  if (apply?.status === "running") {
    statusMessage = diagString(apply.message, t("UI_ApplyingCurrentLyrics"));
  } else if (apply?.status === "success") {
    statusMessage = diagString(apply.message, t("UI_CurrentLyricsApplied"));
  } else if (apply?.status === "error") {
    statusMessage = diagString(apply.message, t("UI_FailedToApplyCurrentLyrics"));
  }

  const effectiveStatusState =
    apply?.status === "running"
      ? "running"
      : apply?.status === "error"
        ? "error"
        : apply?.status === "success"
          ? "success"
          : status;

  const isBusy = status === "running" || apply?.status === "running";
  const showReport = Boolean(report && status === "success");
  const providers = Array.isArray(report?.providers) ? report.providers : [];
  const variants = Array.isArray(report?.searchVariants) ? report.searchVariants : [];
  const capturedAt = showReport ? formatDiagTimestamp(report?.capturedAtUtc) : "";
  const { admit: reportAdmitThreshold, preferred: reportPreferredThreshold } = normalizeThresholdPair(
    report?.minimumAcceptedMatchScore ?? admitThreshold,
    report?.immediateAcceptanceScore ?? preferredThreshold,
    "admit"
  );
  const thresholdChangedSinceReport =
    showReport &&
    (reportAdmitThreshold !== admitThreshold || reportPreferredThreshold !== preferredThreshold);
  const admitPct = scoreToPercent(admitThreshold);
  const preferredPct = scoreToPercent(preferredThreshold);
  const crossScriptCap = preferredThreshold - 1;
  const thumbsClose = Math.abs(preferredThreshold - admitThreshold) <= 5;
  const isDefaultThresholds =
    admitThreshold === DEFAULT_ADMIT_SCORE && preferredThreshold === DEFAULT_PREFERRED_SCORE;

  const musicKind =
    report?.isPureMusic === true
      ? t("UI_Instrumental")
      : report?.isPureMusic === false
        ? t("UI_RegularTrack")
        : t("UI_TrackTypeUnknown");
  const preferredProvider = diagString(report?.preferredProvider, "");

  return (
    <div className="flex flex-col gap-4">
      {/* Run Card */}
      <Card>
        <CardHeader className="flex flex-row items-center justify-between gap-[18px] border-b border-border">
          <div className="min-w-0">
            <CardTitle>{t("UI_LyricMatching")}</CardTitle>
            <CardDescription className="mt-1">
              {t("UI_FindLyricCandidatesForTheCurrentSMTCTrackCompare")}
            </CardDescription>
          </div>
          <Button
            id="runLyricDiagnosticsButton"
            type="button"
            disabled={isBusy}
            aria-busy={isBusy}
            className="min-h-[34px] min-w-[104px] shrink-0 rounded-[var(--radius-sm)] text-[12px] font-semibold"
            onClick={handleSearch}
          >
            {status === "running" ? <Loader2 className="size-3.5 animate-spin" /> : null}
            <span>
              {status === "running"
                ? t("UI_Searching")
                : status === "idle"
                  ? t("UI_FindLyrics")
                  : t("UI_SearchAgain")}
            </span>
          </Button>
        </CardHeader>

        <CardContent className="p-0">
          {/* Global match score thresholds (Plan 1: 3-segment dual-thumb slider + presets + dual inputs) */}
          <div className="grid gap-3.5 border-b border-border px-[18px] py-3.5">
            <div className="flex flex-wrap items-start justify-between gap-3">
              <div className="grid min-w-0 gap-1">
                <strong className="text-[13px] font-semibold text-foreground">
                  {t("UI_LyricMatchThresholdTitle")}
                </strong>
                <small className="text-[11px] leading-[1.5] text-muted-foreground">
                  {t("UI_LyricMatchThresholdDesc")}
                </small>
              </div>
              <div className="flex flex-wrap items-center gap-1.5">
                <div
                  role="group"
                  aria-label={t("UI_LyricMatchPresetsLabel")}
                  className="inline-flex items-center gap-0.5 rounded-[var(--radius-sm)] border border-border bg-seg-track p-0.5"
                >
                  {THRESHOLD_PRESETS.map((preset) => {
                    const active =
                      admitThreshold === preset.admit && preferredThreshold === preset.preferred;
                    return (
                      <button
                        key={preset.id}
                        type="button"
                        data-threshold-preset={preset.id}
                        aria-pressed={active}
                        onClick={() => commitThresholds(preset.admit, preset.preferred, "admit")}
                        className={cn(
                          "rounded-[calc(var(--radius-sm)-2px)] border px-2 py-1 text-[11px] font-medium transition-colors focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring",
                          active
                            ? "border-input bg-seg-active font-semibold text-foreground shadow-[0_1px_2px_rgba(0,0,0,0.28)]"
                            : "border-transparent text-muted-foreground hover:text-foreground"
                        )}
                      >
                        <span>{t(preset.labelKey)}</span>{" "}
                        <span className="tabular-nums opacity-75">
                          {preset.admit}/{preset.preferred}
                        </span>
                      </button>
                    );
                  })}
                </div>
                <Button
                  id="resetLyricMatchScoreThresholdButton"
                  type="button"
                  variant="ghost"
                  size="sm"
                  disabled={isDefaultThresholds}
                  onClick={() =>
                    commitThresholds(DEFAULT_ADMIT_SCORE, DEFAULT_PREFERRED_SCORE, "admit")
                  }
                  className="h-7 rounded-[var(--radius-sm)] px-2 text-[11px] font-medium text-muted-foreground hover:bg-secondary hover:text-foreground"
                >
                  {t("UI_LyricMatchThresholdReset")}
                </Button>
              </div>
            </div>

            {/* Dual-thumb 3-segment slider */}
            <div className="px-1 pt-5">
              <div
                ref={dualSliderRef}
                id="lyricMatchScoreDualSlider"
                aria-label={t("UI_LyricMatchThresholdSliderLabel")}
                onPointerDown={handleDualSliderPointerDown}
                onPointerMove={handleDualSliderPointerMove}
                onPointerUp={handleDualSliderPointerUp}
                onPointerCancel={handleDualSliderPointerCancel}
                onLostPointerCapture={handleDualSliderPointerUp}
                className={cn(
                  "relative flex h-7 touch-none items-center select-none",
                  draggingThumb ? "cursor-grabbing" : "cursor-pointer"
                )}
              >
                <div className="relative h-2 w-full overflow-hidden rounded-full border border-border bg-secondary">
                  <div
                    className="absolute inset-y-0 left-0"
                    style={{
                      width: `${admitPct}%`,
                      background: "color-mix(in oklch, var(--destructive) 18%, var(--secondary))",
                    }}
                  />
                  <div
                    className="absolute inset-y-0"
                    style={{
                      left: `${admitPct}%`,
                      width: `${Math.max(0, preferredPct - admitPct)}%`,
                      background: "color-mix(in oklch, var(--success) 55%, var(--secondary))",
                    }}
                  />
                  <div
                    className="absolute inset-y-0"
                    style={{
                      left: `${preferredPct}%`,
                      width: `${Math.max(0, 100 - preferredPct)}%`,
                      background: "var(--primary)",
                    }}
                  />
                </div>

                <div
                  ref={admitThumbRef}
                  data-thumb="admit"
                  role="slider"
                  tabIndex={0}
                  aria-label={t("UI_LyricMatchAdmitTitle")}
                  aria-valuemin={MIN_CONFIGURABLE_SCORE}
                  aria-valuemax={MAX_ADMIT_SCORE}
                  aria-valuenow={admitThreshold}
                  onKeyDown={(event) => handleThumbKeyDown("admit", event)}
                  style={{
                    left: `${admitPct}%`,
                    zIndex:
                      lastMovedThumb === "admit" ||
                      (admitThreshold === preferredThreshold && admitThreshold > 65)
                        ? 3
                        : 2,
                  }}
                  className={cn(
                    "absolute top-1/2 -ml-[9px] size-[18px] -translate-y-1/2 rounded-full border-2 border-background bg-success shadow-[0_1px_4px_rgba(0,0,0,0.45)] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring",
                    draggingThumb === "admit"
                      ? "scale-105 cursor-grabbing transition-none"
                      : draggingThumb
                        ? "cursor-grabbing transition-none"
                        : "cursor-grab transition-transform duration-150 hover:scale-110"
                  )}
                >
                  <span
                    aria-hidden="true"
                    style={{ transform: thumbsClose ? "translateX(-82%)" : "translateX(-50%)" }}
                    className="pointer-events-none absolute bottom-[calc(100%+6px)] left-1/2 rounded border border-border bg-card px-1.5 py-0.5 text-[11px] font-semibold tabular-nums whitespace-nowrap text-foreground"
                  >
                    {admitThreshold}
                  </span>
                </div>

                <div
                  ref={preferredThumbRef}
                  data-thumb="preferred"
                  role="slider"
                  tabIndex={0}
                  aria-label={t("UI_LyricMatchPreferredTitle")}
                  aria-valuemin={MIN_CONFIGURABLE_SCORE}
                  aria-valuemax={MAX_PREFERRED_SCORE}
                  aria-valuenow={preferredThreshold}
                  onKeyDown={(event) => handleThumbKeyDown("preferred", event)}
                  style={{
                    left: `${preferredPct}%`,
                    zIndex:
                      lastMovedThumb === "preferred" ||
                      (admitThreshold === preferredThreshold && admitThreshold <= 65)
                        ? 3
                        : 2,
                  }}
                  className={cn(
                    "absolute top-1/2 -ml-[9px] size-[18px] -translate-y-1/2 rounded-full border-2 border-background bg-primary shadow-[0_1px_4px_rgba(0,0,0,0.45)] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring",
                    draggingThumb === "preferred"
                      ? "scale-105 cursor-grabbing transition-none"
                      : draggingThumb
                        ? "cursor-grabbing transition-none"
                        : "cursor-grab transition-transform duration-150 hover:scale-110"
                  )}
                >
                  <span
                    aria-hidden="true"
                    style={{ transform: thumbsClose ? "translateX(-18%)" : "translateX(-50%)" }}
                    className="pointer-events-none absolute bottom-[calc(100%+6px)] left-1/2 rounded border border-border bg-card px-1.5 py-0.5 text-[11px] font-semibold tabular-nums whitespace-nowrap text-foreground"
                  >
                    {preferredThreshold}
                  </span>
                </div>
              </div>

              <div className="mt-1 flex justify-between text-[10px] tabular-nums text-subtle">
                {SCALE_TICKS.map((tick) => (
                  <span key={tick}>{tick}</span>
                ))}
              </div>
            </div>

            {/* Live zone legend */}
            <div className="flex flex-wrap items-center gap-x-4 gap-y-1.5 rounded-[var(--radius-sm)] border border-border bg-background px-3 py-2 text-[11px] tabular-nums text-muted-foreground">
              <span className="inline-flex items-center gap-1.5">
                <span
                  aria-hidden="true"
                  className="inline-block size-2 rounded-full"
                  style={{
                    background: "color-mix(in oklch, var(--destructive) 65%, var(--secondary))",
                  }}
                />
                {t("UI_LyricMatchZoneReject")}{" "}
                <strong className="font-semibold text-foreground">&lt; {admitThreshold}</strong>
              </span>
              <span className="inline-flex items-center gap-1.5">
                <span aria-hidden="true" className="inline-block size-2 rounded-full bg-success" />
                {t("UI_LyricMatchZoneAdmit")}{" "}
                <strong className="font-semibold text-foreground">
                  {admitThreshold < preferredThreshold
                    ? `${admitThreshold}–${preferredThreshold - 1}`
                    : t("UI_LyricMatchZoneNone")}
                </strong>
              </span>
              <span className="inline-flex items-center gap-1.5">
                <span aria-hidden="true" className="inline-block size-2 rounded-full bg-primary" />
                {t("UI_LyricMatchZonePreferred")}{" "}
                <strong className="font-semibold text-foreground">≥ {preferredThreshold}</strong>
              </span>
              <span className="inline-flex items-center gap-1.5">
                {formatText("UI_LyricMatchCrossScriptCap", crossScriptCap)}
              </span>
            </div>

            {/* Dual numeric inputs */}
            <div className="grid grid-cols-1 gap-2.5 md:grid-cols-2">
              <div className="flex items-center justify-between gap-3 rounded-[var(--radius-sm)] border border-border bg-background px-3 py-2">
                <div className="grid min-w-0 gap-0.5">
                  <div className="flex items-center gap-1.5">
                    <span aria-hidden="true" className="inline-block size-2 rounded-full bg-success" />
                    <label
                      htmlFor="lyricMatchScoreThresholdInput"
                      className="text-[12px] font-semibold text-foreground"
                    >
                      {t("UI_LyricMatchAdmitTitle")}
                    </label>
                  </div>
                  <small className="text-[11px] text-muted-foreground">
                    {t("UI_LyricMatchAdmitDesc")}
                  </small>
                </div>
                <div className="flex shrink-0 items-center gap-1.5">
                  <Input
                    id="lyricMatchScoreThresholdInput"
                    type="number"
                    min={MIN_CONFIGURABLE_SCORE}
                    max={MAX_ADMIT_SCORE}
                    step={1}
                    aria-label={t("UI_LyricMatchThresholdInputLabel")}
                    value={admitInput}
                    onChange={(event) => handleAdmitInputChange(event.target.value)}
                    onBlur={handleAdmitInputBlur}
                    onKeyDown={(event) => {
                      if (event.key === "Enter") {
                        event.preventDefault();
                        handleAdmitInputBlur();
                      }
                    }}
                    className="h-8 w-[64px] px-2 text-center text-[12px] font-semibold tabular-nums"
                  />
                  <span className="text-[11px] text-muted-foreground">{t("UI_Points")}</span>
                </div>
              </div>

              <div className="flex items-center justify-between gap-3 rounded-[var(--radius-sm)] border border-border bg-background px-3 py-2">
                <div className="grid min-w-0 gap-0.5">
                  <div className="flex items-center gap-1.5">
                    <span aria-hidden="true" className="inline-block size-2 rounded-full bg-primary" />
                    <label
                      htmlFor="lyricMatchPreferredScoreThresholdInput"
                      className="text-[12px] font-semibold text-foreground"
                    >
                      {t("UI_LyricMatchPreferredTitle")}
                    </label>
                  </div>
                  <small className="text-[11px] text-muted-foreground">
                    {t("UI_LyricMatchPreferredDesc")}
                  </small>
                </div>
                <div className="flex shrink-0 items-center gap-1.5">
                  <Input
                    id="lyricMatchPreferredScoreThresholdInput"
                    type="number"
                    min={MIN_CONFIGURABLE_SCORE}
                    max={MAX_PREFERRED_SCORE}
                    step={1}
                    aria-label={t("UI_LyricMatchPreferredInputLabel")}
                    value={preferredInput}
                    onChange={(event) => handlePreferredInputChange(event.target.value)}
                    onBlur={handlePreferredInputBlur}
                    onKeyDown={(event) => {
                      if (event.key === "Enter") {
                        event.preventDefault();
                        handlePreferredInputBlur();
                      }
                    }}
                    className="h-8 w-[64px] px-2 text-center text-[12px] font-semibold tabular-nums"
                  />
                  <span className="text-[11px] text-muted-foreground">{t("UI_Points")}</span>
                </div>
              </div>
            </div>
          </div>

          {admitThreshold === preferredThreshold ? (
            <div className="border-b border-border bg-secondary/40 px-[18px] py-2 text-[11px] text-muted-foreground">
              {formatText("UI_LyricMatchEqualThresholdHint", admitThreshold, crossScriptCap)}
            </div>
          ) : null}

          {thresholdChangedSinceReport ? (
            <div className="border-b border-border bg-secondary/40 px-[18px] py-2 text-[11px] text-muted-foreground">
              {formatText(
                "UI_LyricMatchThresholdChangedHint",
                admitThreshold,
                preferredThreshold
              )}
            </div>
          ) : null}

          <div
            role="status"
            aria-live="polite"
            data-state={effectiveStatusState}
            className={cn(
              "flex min-h-[48px] items-center gap-2 px-[18px] py-3 text-[11px] leading-[1.5]",
              effectiveStatusState === "running" && "text-foreground",
              effectiveStatusState === "success" && "text-success",
              (effectiveStatusState === "empty" || effectiveStatusState === "error") &&
                "text-destructive",
              effectiveStatusState === "idle" && "text-muted-foreground"
            )}
          >
            <span
              aria-hidden="true"
              className={cn(
                "size-[7px] shrink-0 rounded-full",
                effectiveStatusState === "running" &&
                  "bg-primary shadow-[0_0_0_3px_color-mix(in_oklch,var(--primary)_18%,transparent)]",
                effectiveStatusState === "success" &&
                  "bg-success shadow-[0_0_0_3px_color-mix(in_oklch,var(--success)_18%,transparent)]",
                (effectiveStatusState === "empty" || effectiveStatusState === "error") &&
                  "bg-destructive shadow-[0_0_0_3px_color-mix(in_oklch,var(--destructive)_12%,transparent)]",
                effectiveStatusState === "idle" && "bg-subtle"
              )}
            />
            <span>{statusMessage}</span>
          </div>
        </CardContent>
      </Card>

      {/* Search Query & Current Track Panel */}
      <Card className="animate-in fade-in-0 duration-200">
        <CardHeader className="flex flex-row items-start justify-between gap-[18px] border-b border-border">
          <div className="min-w-0">
            <CardTitle>{t("UI_LyricMatchSearchCriteria")}</CardTitle>
            <CardDescription className="mt-1">
              {t("UI_LyricMatchSearchCriteriaDesc")}
            </CardDescription>
          </div>
          <div className="flex shrink-0 items-center gap-2">
            {capturedAt ? (
              <span className="text-[11px] whitespace-nowrap text-subtle">
                {formatText("UI_CapturedAt", capturedAt)}
              </span>
            ) : null}
            {isCustomDraft ? (
              <Button
                id="resetLyricDiagnosticsQueryButton"
                type="button"
                variant="ghost"
                size="sm"
                disabled={isBusy}
                onClick={handleSyncToCurrentTrack}
                className="h-7 rounded-[var(--radius-sm)] px-2 text-[11px] font-medium text-muted-foreground hover:bg-secondary hover:text-foreground"
              >
                <RotateCcw className="size-3" />
                <span>{t("UI_LyricMatchResetToCurrentTrack")}</span>
              </Button>
            ) : null}
          </div>
        </CardHeader>

        <CardContent className="grid gap-3.5">
          {hasTrackSwitchedWhileEditing ? (
            <div
              role="status"
              aria-live="polite"
              className="flex flex-wrap items-center justify-between gap-2 rounded-[var(--radius-sm)] border border-border bg-secondary/55 px-3 py-2 text-[11px]"
            >
              <span className="min-w-0 text-foreground">
                {formatText("UI_LyricMatchTrackChangedNotice", formatTrackDisplayLabel(liveTrack))}
              </span>
              <Button
                id="syncLyricDiagnosticsTrackButton"
                type="button"
                variant="secondary"
                size="sm"
                disabled={isBusy}
                onClick={handleSyncToCurrentTrack}
                className="h-7 rounded-[var(--radius-sm)] border border-input bg-background px-2.5 text-[11px] font-semibold text-foreground hover:bg-surface-hover"
              >
                {t("UI_LyricMatchSyncCurrentTrack")}
              </Button>
            </div>
          ) : null}

          <div className="grid grid-cols-1 gap-3 md:grid-cols-3">
            <div className="grid min-w-0 gap-1.5">
              <label
                htmlFor="lyricDiagnosticsTitleInput"
                className="text-[11px] font-medium text-muted-foreground"
              >
                {t("UI_Track")}
              </label>
              <Input
                ref={titleInputRef}
                id="lyricDiagnosticsTitleInput"
                type="text"
                maxLength={200}
                autoComplete="off"
                disabled={isBusy}
                value={draft.title}
                placeholder={t("UI_LyricMatchTitlePlaceholder")}
                aria-invalid={titleError}
                aria-describedby={titleError ? "lyricDiagnosticsTitleError" : undefined}
                onChange={(event) => handleFieldChange("title", event.target.value)}
                onKeyDown={handleInputKeyDown}
              />
              {titleError ? (
                <small id="lyricDiagnosticsTitleError" className="text-[11px] text-destructive">
                  {t("UI_LyricMatchTitleRequired")}
                </small>
              ) : null}
            </div>

            <div className="grid min-w-0 gap-1.5">
              <label
                htmlFor="lyricDiagnosticsArtistInput"
                className="text-[11px] font-medium text-muted-foreground"
              >
                {t("UI_Artist")}
              </label>
              <Input
                id="lyricDiagnosticsArtistInput"
                type="text"
                maxLength={200}
                autoComplete="off"
                disabled={isBusy}
                value={draft.artist}
                placeholder={t("UI_LyricMatchArtistPlaceholder")}
                onChange={(event) => handleFieldChange("artist", event.target.value)}
                onKeyDown={handleInputKeyDown}
              />
            </div>

            <div className="grid min-w-0 gap-1.5">
              <label
                htmlFor="lyricDiagnosticsAlbumInput"
                className="text-[11px] font-medium text-muted-foreground"
              >
                {t("UI_Album")}
              </label>
              <Input
                id="lyricDiagnosticsAlbumInput"
                type="text"
                maxLength={200}
                autoComplete="off"
                disabled={isBusy}
                value={draft.album}
                placeholder={t("UI_LyricMatchAlbumPlaceholder")}
                onChange={(event) => handleFieldChange("album", event.target.value)}
                onKeyDown={handleInputKeyDown}
              />
            </div>
          </div>

          {isCustomDraft && liveTrack ? (
            <p className="m-0 text-[11px] leading-[1.5] text-muted-foreground">
              {formatText("UI_LyricMatchCustomQueryNotice", formatTrackDisplayLabel(liveTrack))}
            </p>
          ) : null}

          {boundTrack ? (
            <dl className="m-0 grid grid-cols-2 gap-3 border-t border-border pt-3 lg:grid-cols-[minmax(180px,1.5fr)_minmax(100px,1fr)_minmax(120px,1fr)]">
              <TrackMetaItem
                label={t("UI_LyricMatchBindingTarget").replace(/[:：]\s*$/, "")}
                value={formatTrackDisplayLabel(boundTrack)}
              />
              <TrackMetaItem label={t("UI_Players")} value={diagString(boundTrack.sourceApp)} />
              <TrackMetaItem
                label={t("UI_DurationTrackID")}
                value={`${formatDiagDuration(boundTrack.durationSeconds ?? boundTrack.duration)} · ${diagString(boundTrack.songId)}`}
              />
            </dl>
          ) : (
            <p className="m-0 text-[11px] leading-[1.5] text-muted-foreground">
              {t("UI_LyricMatchNoPlayingTrackHint")}
            </p>
          )}
        </CardContent>
      </Card>

      {/* Matching Results Panel */}
      {showReport && report ? (
        <Card className="animate-in fade-in-0 duration-200">
          <CardHeader className="flex flex-row items-start justify-between gap-[18px] border-b border-border">
            <div className="min-w-0">
              <CardTitle>{t("UI_MatchingResults")}</CardTitle>
              <CardDescription className="mt-1">
                {t("UI_CandidatesAreGroupedBySourceWithMetadataIdentityScores")}
              </CardDescription>
            </div>
            <span className="shrink-0 text-[11px] whitespace-nowrap text-subtle">
              {formatText("UI_LyricSources", providers.length)}
            </span>
          </CardHeader>

          <CardContent className="p-0">
            <div className="flex flex-wrap gap-x-3.5 gap-y-1 px-[18px] pt-2.5 text-[10px] text-muted-foreground">
              <span>{musicKind}</span>
              <span>
                {t("UI_PreferredSource")}
                {lyricProviderDisplayName(preferredProvider, preferredProvider || t("UI_NotSpecified"))}
              </span>
              <span>
                {formatText(
                  "UI_LyricMatchThresholdSummary",
                  reportAdmitThreshold,
                  reportPreferredThreshold
                )}
              </span>
            </div>

            <div className="grid gap-2.5 px-[18px] py-3.5">
              {providers.length === 0 ? (
                <div className="grid justify-items-center gap-[5px] p-3.5 text-center text-muted-foreground">
                  <strong className="text-[12px] text-foreground">
                    {t("UI_NoLyricSourceResultsReceived")}
                  </strong>
                  <small className="text-[11px]">
                    {t("UI_NoTerminalSourceStatusIsAvailableForThisRun")}
                  </small>
                </div>
              ) : (
                providers.map((provider, idx) => (
                  <ProviderGroupCard
                    key={`${rawId(provider.providerId)}-${idx}`}
                    provider={provider}
                    selection={report.selection}
                    applyState={apply}
                    onApply={applyLyricDiagnosticCandidate}
                  />
                ))
              )}
            </div>
          </CardContent>
        </Card>
      ) : null}

      {/* Search Variants Panel */}
      {showReport && variants.length > 0 ? (
        <Card className="animate-in fade-in-0 duration-200">
          <CardHeader className="border-b border-border">
            <CardTitle>{t("UI_SearchVariants")}</CardTitle>
            <CardDescription>
              {t("UI_SearchCriteriaAreRelaxedInOrderIfStrictIdentity")}
            </CardDescription>
          </CardHeader>

          <CardContent className="grid gap-[7px] px-[18px] pt-3 pb-3.5">
            {variants.map((variant, idx) => {
              const reasons = Array.isArray(variant.relaxationReasons)
                ? variant.relaxationReasons.filter(Boolean)
                : [];
              return (
                <div
                  key={idx}
                  className="grid min-w-0 grid-cols-[auto_minmax(0,1fr)_auto] items-center gap-2.5 rounded-[var(--radius-sm)] border border-border bg-background px-2.5 py-2"
                >
                  <span className="grid size-[22px] place-items-center rounded-full bg-secondary text-[10px] tabular-nums text-muted-foreground">
                    {idx + 1}
                  </span>
                  <div className="grid min-w-0 gap-0.5">
                    <strong className="truncate text-[11px] font-semibold">
                      {diagString(variant.title, t("UI_UnknownQuery"))}
                    </strong>
                    <small className="truncate text-[10px] text-muted-foreground">
                      {diagArtists(variant.artists, t("UI_UnknownArtist"))} ·{" "}
                      {diagString(variant.album)} ·{" "}
                      {formatDiagDuration(variant.durationSeconds ?? variant.duration)}
                    </small>
                  </div>
                  <span className="text-right text-[10px] text-muted-foreground">
                    {reasons.length > 0 ? reasons.join("、") : t("UI_StrictMatch")}
                  </span>
                </div>
              );
            })}
          </CardContent>
        </Card>
      ) : null}

      {/* Final Selection Panel */}
      {showReport && report ? (
        <Card className="animate-in fade-in-0 duration-200">
          <CardHeader className="border-b border-border">
            <CardTitle>{t("UI_FinalResult")}</CardTitle>
            <CardDescription>{t("UI_LyricsSelectedByThisRunAnEmptyResultMeans")}</CardDescription>
          </CardHeader>

          <CardContent>
            {!report.selection ? (
              <div className="grid justify-items-center gap-[5px] p-3.5 text-center text-muted-foreground">
                <strong className="text-[12px] text-foreground">
                  {t("UI_NoUsableLyricsFound")}
                </strong>
                <small className="text-[11px]">
                  {diagString(report.error, t("UI_NoCandidatePassedAllChecks"))}
                </small>
              </div>
            ) : (
              <div className="grid gap-2.5 rounded-[var(--radius-sm)] border border-success/45 bg-success/[0.07] p-[13px]">
                <div className="flex flex-wrap items-center gap-2">
                  <strong className="text-[13px] font-semibold">
                    {lyricProviderDisplayName(
                      report.selection.providerId, diagString(report.selection.providerId, t("UI_UnknownSource"))
                    )}
                  </strong>
                  <span
                    className={cn(
                      "inline-flex min-h-[21px] items-center rounded-full border px-[7px] text-[10px] font-semibold",
                      diagBadgeStyle("selected")
                    )}
                  >
                    {t("UI_Selected")}
                  </span>
                </div>
                <div className="flex flex-wrap gap-x-3.5 gap-y-1 text-[10px] text-muted-foreground">
                  <span>
                    {t("UI_CandidateID")}
                    <code className="font-mono text-[10px]">
                      {diagString(report.selection.candidateId)}
                    </code>
                  </span>
                  <span>
                    {t("UI_Acquisition")}
                    {diagString(report.selection.acquisition)}
                  </span>
                  <span>
                    {t("UI_Format")}
                    {diagString(report.selection.format)}
                  </span>
                  <span>
                    {t("UI_Timing")}
                    {diagString(report.selection.timingKind)} /{" "}
                    {diagString(report.selection.timingProvenance)}
                  </span>
                  <span>
                    {t("UI_LyricLines_13")}
                    {diagString(report.selection.lineCount, "0")}
                  </span>
                </div>
                {report.selection.diagnostics &&
                Object.keys(report.selection.diagnostics).length > 0 ? (
                  <div className="flex flex-wrap gap-x-3.5 gap-y-1 text-[10px] text-muted-foreground">
                    {Object.entries(report.selection.diagnostics)
                      .filter(([k, v]) => k && v !== null && v !== undefined)
                      .map(([k, v]) => (
                        <span key={k}>
                          {k}：
                          <code className="font-mono text-[10px]">{String(v)}</code>
                        </span>
                      ))}
                  </div>
                ) : null}
              </div>
            )}
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}

function TrackMetaItem({ label, value }: { label: string; value: string }) {
  return (
    <div className="grid min-w-0 content-start gap-1">
      <dt className="text-[10px] text-muted-foreground">{label}</dt>
      <dd className="m-0 min-w-0 truncate text-[12px] font-semibold" title={value}>
        {value}
      </dd>
    </div>
  );
}

function ProviderGroupCard({
  provider,
  selection,
  applyState,
  onApply,
}: {
  provider: LyricDiagnosticProvider;
  selection: LyricDiagnosticSelection | null | undefined;
  applyState: ReturnType<typeof useSettings>["lyricDiagnostics"]["apply"];
  onApply: (providerId: string, candidateId: string, mode: "current" | "remember") => void;
}) {
  const [open, setOpen] = useState(true);
  const providerIdentifier = rawId(provider.providerId);
  const providerLabel = lyricProviderDisplayName(providerIdentifier, diagString(providerIdentifier, t("UI_UnknownSource")));
  const candidates = Array.isArray(provider.candidates) ? provider.candidates : [];
  const detail = diagString(provider.detail, "");
  const stateKind =
    provider.state === "Succeeded"
      ? "success"
      : ["Failed", "TimedOut", "InvalidContent", "IdentityRejected"].includes(provider.state ?? "")
        ? "error"
        : "unknown";

  return (
    <Collapsible
      open={open}
      onOpenChange={setOpen}
      className="min-w-0 overflow-hidden rounded-[var(--radius-sm)] border border-border bg-background"
    >
      <CollapsibleTrigger asChild>
        <button
          type="button"
          className={cn(
            "flex w-full min-w-0 items-center justify-between gap-3 px-3 py-[11px] text-left transition-colors hover:bg-accent outline-none focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-ring",
            open && "border-b border-border"
          )}
        >
          <div className="grid min-w-0 gap-[3px]">
            <div className="flex min-w-0 flex-wrap items-center gap-[7px]">
              <strong className="text-[12px] font-semibold">{providerLabel}</strong>
              <span
                className={cn(
                  "inline-flex min-h-[21px] items-center rounded-full border px-[7px] text-[10px] font-semibold",
                  diagBadgeStyle(stateKind)
                )}
              >
                {providerStateLabel(provider.state)}
              </span>
              {provider.selected ? (
                <span
                  className={cn(
                    "inline-flex min-h-[21px] items-center rounded-full border px-[7px] text-[10px] font-semibold",
                    diagBadgeStyle("selected")
                  )}
                >
                  {t("UI_FinalSelection")}
                </span>
              ) : null}
            </div>
            {detail ? (
              <span className="truncate text-[10px] text-muted-foreground" title={detail}>
                {detail}
              </span>
            ) : null}
          </div>

          <span className="inline-flex shrink-0 items-center gap-1.5 text-[10px] tabular-nums whitespace-nowrap text-muted-foreground">
            <span>
              {candidates.length} {t("UI_Candidates")}
            </span>
            <ChevronRight
              className={cn("size-3.5 transition-transform duration-150", open && "rotate-90")}
            />
          </span>
        </button>
      </CollapsibleTrigger>

      <CollapsibleContent className="overflow-hidden data-[state=closed]:animate-collapsible-up data-[state=open]:animate-collapsible-down">
        <div className="grid gap-[7px] px-3 pt-[9px] pb-3">
          {candidates.length === 0 ? (
            <div className="px-2.5 py-3 text-[11px] text-muted-foreground">
              {t("UI_ThisSourceReturnedNoCandidates")}
            </div>
          ) : (
            candidates.map((candidate, idx) => (
              <CandidateCard
                key={`${rawId(candidate.candidateId)}-${idx}`}
                providerId={providerIdentifier}
                candidate={candidate}
                isSelected={candidateMatchesSelection(
                  selection,
                  providerIdentifier,
                  rawId(candidate.candidateId)
                )}
                applyState={applyState}
                onApply={onApply}
              />
            ))
          )}
        </div>
      </CollapsibleContent>
    </Collapsible>
  );
}

function CandidateCard({
  providerId,
  candidate,
  isSelected,
  applyState,
  onApply,
}: {
  providerId: string;
  candidate: LyricDiagnosticCandidate;
  isSelected: boolean;
  applyState: ReturnType<typeof useSettings>["lyricDiagnostics"]["apply"];
  onApply: (providerId: string, candidateId: string, mode: "current" | "remember") => void;
}) {
  const candidateIdentifier = rawId(candidate.candidateId);
  const admitted = candidate.isAdmitted === true;
  const score = Number.isFinite(Number(candidate.score)) ? Number(candidate.score) : null;
  const reasons = Array.isArray(candidate.rejectionReasons)
    ? candidate.rejectionReasons.filter(Boolean)
    : [];
  const metadataKeys = Array.isArray(candidate.fetchMetadataKeys)
    ? candidate.fetchMetadataKeys.filter(Boolean)
    : [];

  const getApplyBtnState = (mode: "current" | "remember") => {
    const key = diagnosticCandidateKey(providerId, candidateIdentifier, mode);
    const matches = applyState?.key === key;
    const running = matches && applyState?.status === "running";
    const busy =
      applyState?.status === "running" &&
      (["current", "remember"] as const).some(
        (m) => applyState.key === diagnosticCandidateKey(providerId, candidateIdentifier, m)
      );
    const label =
      mode === "remember"
        ? running
          ? t("UI_Remembering")
          : matches && applyState?.status === "success"
            ? t("UI_AppliedAndRemembered")
            : t("UI_UseAndRemember")
        : running
          ? t("UI_Applying")
          : matches && applyState?.status === "success"
            ? t("UI_Applied")
            : t("UI_UseThisTime");
    return { running, busy, label };
  };

  const currentBtn = getApplyBtnState("current");
  const rememberBtn = getApplyBtnState("remember");

  const statusKind = isSelected ? "selected" : admitted ? "accepted" : "rejected";
  const statusLabel = isSelected
    ? t("UI_CurrentSelection")
    : admitted
      ? t("UI_Accepted")
      : t("UI_Rejected");

  return (
    <article
      className={cn(
        "grid min-w-0 grid-cols-1 gap-2.5 rounded-[var(--radius-sm)] border p-2.5 md:grid-cols-[minmax(0,1fr)_auto]",
        isSelected
          ? "border-success/45 bg-success/[0.07]"
          : "border-border bg-card"
      )}
    >
      <div className="grid min-w-0 gap-[5px]">
        <div className="flex min-w-0 items-baseline gap-[7px]">
          <strong className="truncate text-[11px] font-semibold">
            {diagString(candidate.title, t("UI_UnknownCandidate"))}
          </strong>
          <small className="min-w-0 flex-1 truncate text-[10px] text-muted-foreground">
            {diagArtists(candidate.artists, t("UI_UnknownArtist"))}
          </small>
        </div>

        <div className="flex min-w-0 flex-wrap gap-x-2.5 gap-y-1 text-[10px] leading-[1.45] text-muted-foreground">
          <span>
            {t("UI_Album_12")}
            {diagString(candidate.album)}
          </span>
          <span>
            {t("UI_Duration")}
            {formatDiagDuration(candidate.durationSeconds ?? candidate.duration)}
          </span>
          <span>
            {t("UI_QueryVariant")}
            {diagString(candidate.queryVariantId)}
          </span>
          <span>
            {t("UI_CandidateID")}
            <code className="font-mono text-[10px]">{diagString(candidateIdentifier)}</code>
          </span>
          {metadataKeys.length > 0 ? (
            <span>
              {t("UI_Metadata")}
              {metadataKeys.join("、")}
            </span>
          ) : null}
        </div>

        {reasons.length > 0 ? (
          <ul
            aria-label={t("UI_RejectionReason")}
            className="m-0 flex list-none flex-wrap gap-1 p-0"
          >
            {reasons.map((reason, idx) => (
              <li
                key={idx}
                className="rounded bg-destructive/12 px-1.5 py-[3px] text-[10px] leading-tight text-destructive"
              >
                {reason}
              </li>
            ))}
          </ul>
        ) : null}
      </div>

      <div className="grid min-w-0 grid-cols-[136px_112px] items-center gap-2.5">
        <div className="grid min-w-0 content-center justify-items-end gap-[5px]">
          <div className="flex flex-wrap justify-end gap-x-[7px] gap-y-1">
            <span
              className={cn(
                "inline-flex min-h-[21px] items-center rounded-full border px-[7px] text-[10px] font-semibold",
                diagBadgeStyle(statusKind)
              )}
            >
              {statusLabel}
            </span>
            {admitted && candidate.isHighConfidence ? (
              <span
                className={cn(
                  "inline-flex min-h-[21px] items-center rounded-full border px-[7px] text-[10px] font-semibold",
                  diagBadgeStyle("high-confidence")
                )}
              >
                {t("UI_HighConfidence")}
              </span>
            ) : null}
          </div>
          <strong className="text-[12px] font-bold tabular-nums whitespace-nowrap text-foreground">
            {score === null ? "--" : score} {t("UI_Points")}
          </strong>
        </div>

        {providerId && candidateIdentifier ? (
          <div className="grid w-[112px] gap-1.5">
            <Button
              type="button"
              variant="secondary"
              size="sm"
              className="h-7 w-full rounded-[var(--radius-sm)] border border-input bg-secondary px-2 text-[11px] font-semibold text-foreground hover:bg-surface-hover"
              disabled={currentBtn.busy}
              aria-busy={currentBtn.running}
              onClick={() => onApply(providerId, candidateIdentifier, "current")}
            >
              {currentBtn.running ? <Loader2 className="size-3 animate-spin" /> : null}
              <span className="truncate">{currentBtn.label}</span>
            </Button>
            <Button
              type="button"
              variant="ghost"
              size="sm"
              className="h-7 w-full rounded-[var(--radius-sm)] px-2 text-[11px] font-semibold text-muted-foreground hover:bg-secondary hover:text-foreground"
              disabled={rememberBtn.busy}
              aria-busy={rememberBtn.running}
              onClick={() => onApply(providerId, candidateIdentifier, "remember")}
            >
              {rememberBtn.running ? <Loader2 className="size-3 animate-spin" /> : null}
              <span className="truncate">{rememberBtn.label}</span>
            </Button>
          </div>
        ) : null}
      </div>
    </article>
  );
}
