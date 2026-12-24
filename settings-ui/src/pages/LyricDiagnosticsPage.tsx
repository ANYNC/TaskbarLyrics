import { useEffect, useRef, useState } from "react";
import { useNumberDraft } from "@/hooks/useNumberDraft";
import "./LyricDiagnosticsPage.css";
import { Check, ChevronDown, ChevronRight, Link2, Loader2, RotateCcw, Search } from "lucide-react";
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
  LyricDiagnosticReport,
  LyricDiagnosticsState,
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

type ScoreThumb = "admit" | "preferred";

const thresholdSurface =
  "rounded-[var(--radius-sm)] bg-[color-mix(in_srgb,var(--preview-bg)_56%,var(--card))] px-[13px] py-[9px]";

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
  const liveTrack = lyricDiagnosticsCurrentTrack;
  const boundTrack = liveTrack === undefined ? report?.originalTrack ?? lyricDiagnostics.track : liveTrack;
  const liveTrackKey = trackIdentityKey(liveTrack);
  // Compare the original playback identity, never the editable query or the selected candidate.
  const reportTrackKey = trackIdentityKey(report?.originalTrack);
  const expired = status === "success" && liveTrack !== undefined && !!reportTrackKey && reportTrackKey !== liveTrackKey;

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
  const [draggingThumb, setDraggingThumb] = useState<ScoreThumb | null>(null);
  const [hoveredThumb, setHoveredThumb] = useState<ScoreThumb | null>(null);
  const [keyboardThumb, setKeyboardThumb] = useState<ScoreThumb | null>(null);
  const readoutThumb = draggingThumb ?? keyboardThumb ?? hoveredThumb;
  const [typedThresholds, setTypedThresholds] = useState<typeof dragThresholds>(null);
  const admitThreshold = dragThresholds?.admit ?? typedThresholds?.admit ?? committedAdmit;
  const preferredThreshold = dragThresholds?.preferred ?? typedThresholds?.preferred ?? committedPreferred;
  const [lastMovedThumb, setLastMovedThumb] = useState<ScoreThumb>("admit");
  const dualSliderRef = useRef<HTMLDivElement | null>(null);
  const sliderRectRef = useRef<DOMRect | null>(null);
  const activeThumbRef = useRef<ScoreThumb | null>(null);
  const dragThresholdsRef = useRef<{ admit: number; preferred: number } | null>(null);
  const admitThumbRef = useRef<HTMLDivElement | null>(null);
  const preferredThumbRef = useRef<HTMLDivElement | null>(null);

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
  const canResetQuery = isCustomDraft && !hasTrackSwitchedWhileEditing;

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
    setTypedThresholds(null);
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

  // Always preview against the committed pair: a partial edit must not move the other limit permanently.
  const admitInput = useNumberDraft({
    value: admitThreshold,
    min: MIN_CONFIGURABLE_SCORE,
    max: MAX_ADMIT_SCORE,
    onPreview: (value, restoring) =>
      setTypedThresholds(restoring ? null : normalizeThresholdPair(value, committedPreferred, "admit")),
    onCommit: (value) => commitThresholds(value, committedPreferred, "admit"),
  });
  const preferredInput = useNumberDraft({
    value: preferredThreshold,
    min: MIN_CONFIGURABLE_SCORE,
    max: MAX_PREFERRED_SCORE,
    onPreview: (value, restoring) =>
      setTypedThresholds(restoring ? null : normalizeThresholdPair(committedAdmit, value, "preferred")),
    onCommit: (value) => commitThresholds(committedAdmit, value, "preferred"),
  });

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
    let chosen: ScoreThumb;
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
    setKeyboardThumb(null);
    setHoveredThumb(null);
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

  const handleThumbKeyDown = (kind: ScoreThumb, event: React.KeyboardEvent<HTMLDivElement>) => {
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
    lyricDiagnostics.queryTrack?.title ?? liveTrack?.title ?? lyricDiagnostics.track?.title,
    t("UI_CurrentTrack")
  );

  let statusMessage = t("UI_LyricMatchIdle");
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

  const searching = status === "running";
  const isBusy = searching || apply?.status === "running";
  const showReport = Boolean(report && (status === "success" || searching));
  const providers = Array.isArray(report?.providers) ? report.providers : [];
  const capturedAt = showReport ? formatDiagTimestamp(report?.capturedAtUtc) : "";
  const { admit: reportAdmitThreshold, preferred: reportPreferredThreshold } = normalizeThresholdPair(
    report?.minimumAcceptedMatchScore ?? committedAdmit,
    report?.immediateAcceptanceScore ?? committedPreferred,
    "admit"
  );
  const thresholdChangedSinceReport =
    status === "success" && report != null &&
    (reportAdmitThreshold !== committedAdmit || reportPreferredThreshold !== committedPreferred);
  const admitPct = scoreToPercent(admitThreshold);
  const preferredPct = scoreToPercent(preferredThreshold);
  const crossScriptCap = preferredThreshold - 1;
  const equal = admitThreshold === preferredThreshold;
  const feedbackState = expired ? "expired" : apply?.status ?? (thresholdChangedSinceReport ? "stale" : status);
  const isDefaultThresholds =
    admitThreshold === DEFAULT_ADMIT_SCORE && preferredThreshold === DEFAULT_PREFERRED_SCORE;

  const musicKind =
    report?.isPureMusic === true
      ? t("UI_Instrumental")
      : report?.isPureMusic === false
        ? t("UI_RegularTrack")
        : t("UI_TrackTypeUnknown");
  const preferredProvider = diagString(report?.preferredProvider, "");

  const [help, setHelp] = useState(false);
  const [details, setDetails] = useState(false);
  const thresholdRef = useRef<HTMLDivElement>(null);
  const selected = report?.selection;
  const total = providers.reduce((n, provider) => n + (provider.candidates?.length ?? 0), 0);

  function editThresholds() {
    thresholdRef.current?.focus({ preventScroll: true });
    thresholdRef.current?.scrollIntoView({ block: "center" });
  }

  return (
    <div className="match-page flex flex-col gap-4">
      <Card>
        <CardHeader divided layout="row" className="match-head">
          <div>
            <CardTitle>{t("UI_MatchSearchTitle")}</CardTitle>
            <CardDescription className="mt-1">{t("UI_MatchSearchIntro")}</CardDescription>
          </div>
          <div className="match-head-tools">
            <Button
              id="resetLyricDiagnosticsQueryButton"
              type="button"
              variant="ghost"
              size="compact"
              disabled={!canResetQuery || isBusy}
              aria-hidden={!canResetQuery}
              aria-label={t("UI_LyricMatchResetToCurrentTrack")}
              title={t("UI_LyricMatchResetToCurrentTrack")}
              onClick={handleSyncToCurrentTrack}
              className="px-2 font-medium text-muted-foreground hover:bg-secondary hover:text-foreground"
            >
              <RotateCcw className="size-3" />
              <span>{t("UI_LyricMatchResetToCurrentTrack")}</span>
            </Button>
            <button type="button" className="match-explain" aria-expanded={help} onClick={() => setHelp(!help)}>
              {t("UI_MatchHelp")}<ChevronRight size={13} />
            </button>
          </div>
        </CardHeader>
        <div className="match-qbody">
          {help && <div className="match-note-box">{t("UI_MatchHelpBody")}</div>}
          <div className="match-query-fields">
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
                <small id="lyricDiagnosticsTitleError" className="ui-feedback text-destructive">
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
          {boundTrack ? (
            <div className="match-binding" data-switched={hasTrackSwitchedWhileEditing} role="status" aria-live="polite">
              <div className="match-target">
                <Link2 size={14} aria-hidden />
                {hasTrackSwitchedWhileEditing ? (
                  <strong title={formatTrackDisplayLabel(liveTrack)}>
                    {formatText("UI_LyricMatchTrackChangedNotice", formatTrackDisplayLabel(liveTrack))}
                  </strong>
                ) : (
                  <>
                    <span className="match-target-label">{t("UI_LyricMatchBindingTarget").replace(/[:：]\s*$/, "")}</span>
                    <strong title={formatTrackDisplayLabel(boundTrack)}>{formatTrackDisplayLabel(boundTrack)}</strong>
                    {isCustomDraft && (
                      <span className="sr-only">{formatText("UI_LyricMatchCustomQueryNotice", formatTrackDisplayLabel(liveTrack))}</span>
                    )}
                  </>
                )}
              </div>
              {hasTrackSwitchedWhileEditing ? (
                <Button
                  id="syncLyricDiagnosticsTrackButton"
                  type="button"
                  variant="secondary"
                  size="compact"
                  disabled={isBusy}
                  onClick={handleSyncToCurrentTrack}
                  className="border border-input bg-background px-2.5 font-semibold text-foreground hover:bg-surface-hover"
                >
                  {t("UI_LyricMatchSyncCurrentTrack")}
                </Button>
              ) : (
                <div className="match-trackdata">
                  <span>{boundTrack.sourceApp ? lyricProviderDisplayName(boundTrack.sourceApp) : "--"}</span>
                  <span>{formatDiagDuration(boundTrack.durationSeconds ?? boundTrack.duration)}</span>
                  {boundTrack.songId && <span>{formatText("UI_MatchTrackId", boundTrack.songId)}</span>}
                </div>
              )}
            </div>
          ) : <p className="ui-caption text-muted-foreground">{t("UI_LyricMatchNoPlayingTrackHint")}</p>}
        </div>
        <div className="match-search-bar">
          <div role="status" aria-live="polite" className="match-status-line" data-state={feedbackState}>
            <i aria-hidden />
            <span>
              {expired
                ? t(liveTrackKey ? "UI_TheCurrentTrackHasChangedSearchAgain" : "UI_NoCurrentTrackToApplyLyricsToSearchAgain")
                : feedbackState !== "stale" && statusMessage}
              {!expired && thresholdChangedSinceReport && (
                <span className="block text-muted-foreground">{t("UI_LyricMatchResultsStale")}</span>
              )}
            </span>
          </div>
          <Button
            id="runLyricDiagnosticsButton"
            type="button"
            disabled={isBusy}
            aria-busy={isBusy}
            className="match-find-btn"
            onClick={handleSearch}
          >
            {searching ? <Loader2 className="size-3.5 motion-safe:animate-spin" aria-hidden /> : <Search className="size-3.5" aria-hidden />}
            <span className="match-find-label">
              <span aria-hidden={status !== "idle"}>{t("UI_FindLyrics")}</span>
              <span aria-hidden={!searching}>{t("UI_Searching")}</span>
              <span aria-hidden={searching || status === "idle"}>{t("UI_SearchAgain")}</span>
            </span>
          </Button>
        </div>
      </Card>

      {showReport && report && (
        <Card key={report.capturedAtUtc} inert={searching} aria-busy={searching}>
          <CardHeader divided layout="row" className="match-head">
            <div>
              <CardTitle>{t("UI_MatchingResults")}</CardTitle>
              <CardDescription className="match-summary mt-1">
                <span>{formatText("UI_LyricSources", providers.length)} · {formatText("UI_MatchCandidateCount", total)}</span>
                {selected && (
                  <span>{[
                    formatText("UI_MatchRecommendedSource", lyricProviderDisplayName(selected.providerId)),
                    timingText(selected.timingKind),
                    selected.lineCount != null && formatText("UI_MatchTimingLines", selected.lineCount),
                  ].filter(Boolean).join(" · ")}</span>
                )}
              </CardDescription>
            </div>
            <button type="button" className="match-explain" aria-expanded={details} onClick={() => setDetails(!details)}>
              {t("UI_MatchDetails")}<ChevronRight size={13} />
            </button>
          </CardHeader>
          {details && (
            <section className="match-details-drawer" aria-label={t("UI_MatchDetails")}>
              <div className="match-details-meta">
                <strong>{formatText("UI_LyricMatchThresholdSummary", reportAdmitThreshold, reportPreferredThreshold)}</strong>
                <span>{t("UI_PreferredSource")}{preferredProvider ? lyricProviderDisplayName(preferredProvider) : t("UI_NotSpecified")}</span>
                <span>{musicKind}</span>
                {capturedAt && <span>{formatText("UI_CapturedAt", capturedAt)}</span>}
                <button type="button" className="jump" onClick={editThresholds}>
                  {t("UI_MatchAdjust")}<ChevronDown size={12} />
                </button>
              </div>
              <MatchDetails report={report} providers={providers} admit={reportAdmitThreshold} />
            </section>
          )}
          {providers.map((provider, idx) => (
            <ProviderGroupCard
              key={rawId(provider.providerId) + "-" + idx}
              provider={provider}
              diagnostics={lyricDiagnostics}
              expired={expired}
              onApply={applyLyricDiagnosticCandidate}
            />
          ))}
          {!providers.length && <p className="match-empty-source">{t("UI_NoLyricSourceResultsReceived")}</p>}
        </Card>
      )}

      <Card ref={thresholdRef} tabIndex={-1} className="@container tabular-nums">
        <CardHeader divided layout="row" className="flex-wrap items-center gap-x-[22px] gap-y-3">
          <div className="min-w-0">
            <CardTitle>{t("UI_LyricMatchThresholdTitle")}</CardTitle>
            <CardDescription className="mt-1">{t("UI_LyricMatchThresholdIntro")}</CardDescription>
          </div>
          <div className="flex flex-wrap items-center gap-2 @max-[650px]:w-full @max-[650px]:justify-between @max-[400px]:gap-1">
            <div
              role="group"
              aria-label={t("UI_LyricMatchPresetsLabel")}
              className="inline-flex flex-wrap items-center gap-0.5 rounded-[var(--radius-sm)] border border-border bg-seg-track p-0.5"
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
                      "rounded-[calc(var(--radius-sm)-2px)] min-h-[26px] border px-2.5 py-[3px] @max-[400px]:px-1.5 text-[11px] font-medium transition-colors focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring",
                      active
                        ? "border-input bg-seg-active font-semibold text-foreground"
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
              size="compact"
              disabled={isDefaultThresholds}
              onClick={() =>
                commitThresholds(DEFAULT_ADMIT_SCORE, DEFAULT_PREFERRED_SCORE, "admit")
              }
              title={formatText("UI_LyricMatchThresholdSummary", DEFAULT_ADMIT_SCORE, DEFAULT_PREFERRED_SCORE)}
              className="gap-[5px] px-2 text-[11px] font-medium text-muted-foreground hover:bg-secondary hover:text-foreground"
            >
              <RotateCcw className="size-[13px]" aria-hidden="true" />
              {t("UI_LyricMatchThresholdReset")}
            </Button>
          </div>
        </CardHeader>

        <CardContent className="p-0">
          <div className="grid gap-3.5 px-[18px] pt-[23px] pb-[17px] @max-[400px]:px-3.5 @max-[400px]:pb-[15px]">
            <div className="relative mx-2.5">
              <div
                ref={dualSliderRef}
                id="lyricMatchScoreDualSlider"
                role="group"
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

                {(["admit", "preferred"] as const).map((kind) => {
                  const isAdmit = kind === "admit";
                  const focused = keyboardThumb === kind || (equal && keyboardThumb !== null);
                  const highlighted = draggingThumb ?? hoveredThumb;
                  return (
                    <div
                      key={kind}
                      ref={isAdmit ? admitThumbRef : preferredThumbRef}
                      data-thumb={kind}
                      role="slider"
                      tabIndex={0}
                      aria-label={t(isAdmit ? "UI_LyricMatchAdmitTitle" : "UI_LyricMatchPreferredTitle")}
                      aria-valuemin={MIN_CONFIGURABLE_SCORE}
                      aria-valuemax={isAdmit ? MAX_ADMIT_SCORE : MAX_PREFERRED_SCORE}
                      aria-valuenow={isAdmit ? admitThreshold : preferredThreshold}
                      onPointerEnter={(event) => {
                        if (event.pointerType === "mouse" && !event.buttons) setHoveredThumb(kind);
                      }}
                      onPointerLeave={() => setHoveredThumb(null)}
                      onFocus={() => {
                        if (!activeThumbRef.current) setKeyboardThumb(kind);
                      }}
                      onBlur={() => setKeyboardThumb(null)}
                      onKeyDown={(event) => {
                        if (activeThumbRef.current) return;
                        setKeyboardThumb(kind);
                        handleThumbKeyDown(kind, event);
                      }}
                      style={{ left: `${isAdmit ? admitPct : preferredPct}%` }}
                      className={cn(
                        "absolute top-1/2 -ml-[9px] size-[18px] -translate-y-1/2 rounded-full border-2 border-card shadow-[0_1px_2px_#0002]",
                        isAdmit ? "bg-success" : "bg-primary",
                        (readoutThumb ?? lastMovedThumb) === kind ? "z-30" : "z-20",
                        draggingThumb ? "cursor-grabbing" : "cursor-grab transition-transform duration-150",
                        (equal ? highlighted !== null : highlighted === kind) && "scale-110",
                        // At equal scores each half remains independently draggable.
                        equal && (isAdmit
                          ? "[clip-path:inset(-8px_50%_-8px_-8px)]"
                          : "[clip-path:inset(-8px_-8px_-8px_50%)]"),
                        focused
                          ? "outline-2 outline-offset-2 outline-ring"
                          : "outline-none"
                      )}
                    />
                  );
                })}
              </div>
              {readoutThumb && (
                <span
                  aria-hidden="true"
                  className="pointer-events-none absolute -top-[17px] z-40 -translate-x-1/2 text-[11px] font-semibold whitespace-nowrap"
                  style={{ left: `clamp(32px, ${readoutThumb === "admit" ? admitPct : preferredPct}%, 100% - 32px)` }}
                >
                  {equal
                    ? formatText("UI_LyricMatchEqualReadout", admitThreshold)
                    : readoutThumb === "admit"
                      ? formatText("UI_LyricMatchAdmitReadout", admitThreshold)
                      : formatText("UI_LyricMatchPreferredReadout", preferredThreshold)}
                </span>
              )}
              <div aria-hidden="true" className="relative mt-px h-4 text-[10px] text-subtle">
                {SCALE_TICKS.map((tick) => (
                  <span key={tick} className="absolute -translate-x-1/2" style={{ left: `${scoreToPercent(tick)}%` }}>
                    {tick}
                  </span>
                ))}
              </div>
            </div>

            {/* Live zone legend */}
            <div className={cn(thresholdSurface, "flex flex-wrap items-center gap-x-4 gap-y-1.5 ui-status tabular-nums text-muted-foreground")}>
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
              <span className="ui-caption inline-flex items-center gap-1.5">
                {formatText("UI_LyricMatchCrossScriptCap", crossScriptCap)}
              </span>
            </div>

            {/* Dual numeric inputs */}
            <div className="grid grid-cols-1 gap-2.5 @min-[650px]:grid-cols-2">
              <div className={cn(thresholdSurface, "flex items-center justify-between gap-3")}>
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
                  <small className="ui-caption text-muted-foreground">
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
                    {...admitInput}
                    className="h-8 w-[64px] px-2 shadow-none text-center text-[12px] font-semibold tabular-nums"
                  />
                  <span className="text-[11px] text-muted-foreground">{t("UI_Points")}</span>
                </div>
              </div>

              <div className={cn(thresholdSurface, "flex items-center justify-between gap-3")}>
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
                  <small className="ui-caption text-muted-foreground">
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
                    {...preferredInput}
                    className="h-8 w-[64px] px-2 shadow-none text-center text-[12px] font-semibold tabular-nums"
                  />
                  <span className="text-[11px] text-muted-foreground">{t("UI_Points")}</span>
                </div>
              </div>
            </div>
            {equal && (
              <p role="note" className="ui-caption text-muted-foreground">
                {formatText("UI_LyricMatchEqualNotice", admitThreshold)}
              </p>
            )}
          </div>
        </CardContent>
      </Card>
    </div>
  );
}

function timingText(value?: string) {
  switch (value) {
    case "WordTimed":
    case "CharacterTimed":
    case "Word":
      return t("UI_MonitorWord");
    case "LineTimed":
    case "Line":
      return t("UI_MonitorLine");
    default:
      return diagString(value, "");
  }
}

function verdict(candidate: LyricDiagnosticCandidate) {
  if (candidate.isAdmitted) {
    return t(candidate.isHighConfidence ? "UI_HighConfidence" : "UI_LyricMatchZoneAdmit");
  }
  return t(candidate.rejectionReasons?.includes("below-admission-threshold") ? "UI_MatchBelow" : "UI_MatchRejected");
}

function MatchDetails({ report, providers, admit }: {
  report: LyricDiagnosticReport;
  providers: LyricDiagnosticProvider[];
  admit: number;
}) {
  const selected = report.selection;
  const variants = Array.isArray(report.searchVariants) ? report.searchVariants : [];
  function reason(code: string) {
    if (code === "below-admission-threshold") return formatText("UI_MatchBelowReason", admit);
    if (code === "identity-conflict") return t("UI_MatchConflict");
    return code;
  }
  return (
    <>
      {selected ? (
        <div className="match-details-kv">
          <strong>{t("UI_MatchAutoPick")}</strong>
          <span>{lyricProviderDisplayName(selected.providerId)} · {diagString(selected.candidateId)}</span>
          <span>{t("UI_Acquisition")}{diagString(selected.acquisition)}</span>
          <span>{t("UI_Format")}{diagString(selected.format)}</span>
          <span>{t("UI_Timing")}{diagString(selected.timingKind)} / {diagString(selected.timingProvenance)}</span>
          <span>{t("UI_LyricLines_13")}{diagString(selected.lineCount)}</span>
          {Object.entries(selected.diagnostics ?? {}).map(([k, v]) =>
            v != null && <span key={k}>{k} {String(v)}</span>
          )}
        </div>
      ) : <p>{diagString(report.error, t("UI_NoCandidatePassedAllChecks"))}</p>}
      {variants.length > 0 && (
        <div className="diagnostic-section">
          <strong>{t("UI_MatchSteps")}</strong>
          {variants.map((v, idx) => (
            <div className="trace" key={idx}>
              <span>{idx + 1}. {Array.isArray(v.relaxationReasons) && v.relaxationReasons.length
                ? v.relaxationReasons.join(", ") : t("UI_StrictMatch")}</span>
              <span>{[v.title, diagArtists(v.artists, ""), v.album, formatDiagDuration(v.durationSeconds ?? v.duration)]
                .filter(Boolean).join(" · ")}</span>
            </div>
          ))}
        </div>
      )}
      {providers.some((p) => p.candidates?.length) && (
        <div className="diagnostic-section">
          <strong>{t("UI_MatchCandidateDetails")}</strong>
          {providers.map((provider, i) => Array.isArray(provider.candidates) && provider.candidates.map((c, j) => (
            <div className="trace candidate-detail" key={[provider.providerId, i, c.candidateId, j].join("-")}>
              <span>{lyricProviderDisplayName(provider.providerId)} · {diagString(c.score)} {t("UI_Points")}</span>
              <span>{[c.title, diagArtists(c.artists, ""), c.album].filter(Boolean).join(" · ")}</span>
              <span>{Array.isArray(c.rejectionReasons) && c.rejectionReasons.length
                ? c.rejectionReasons.map(reason).join(", ") : verdict(c)}</span>
              <span className="metadata">
                {t("UI_CandidateID")}{diagString(c.candidateId)} · {t("UI_QueryVariant")}{diagString(c.queryVariantId)}
                {Array.isArray(c.fetchMetadataKeys) && c.fetchMetadataKeys.length > 0 &&
                  <> · {t("UI_Metadata")}{c.fetchMetadataKeys.join(", ")}</>}
              </span>
            </div>
          )))}
        </div>
      )}
    </>
  );
}

interface ResultActions {
  diagnostics: LyricDiagnosticsState;
  expired: boolean;
  onApply: ReturnType<typeof useSettings>["applyLyricDiagnosticCandidate"];
}

function ProviderGroupCard({ provider, ...actions }: ResultActions & { provider: LyricDiagnosticProvider }) {
  const candidates = Array.isArray(provider.candidates) ? provider.candidates : [];
  const [open, setOpen] = useState(candidates.length > 0);
  const id = rawId(provider.providerId);
  const detail = diagString(provider.detail, "");
  return (
    <Collapsible className="match-source" open={open} onOpenChange={setOpen}>
      <CollapsibleTrigger asChild>
        <button type="button" className="match-provider-head">
          <span className="match-provider-id">
            <ChevronRight className={open ? "rotate-90" : ""} size={14} />
            <strong>{id ? lyricProviderDisplayName(id) : t("UI_UnknownSource")}</strong>
            <span className="match-provider-count">{formatText("UI_MatchCandidateCount", candidates.length)}</span>
          </span>
          <span className="match-provider-status">
            <i className={cn("match-dot", provider.state === "Succeeded" ? "admit" : "neutral")} />
            {providerStateLabel(provider.state)}
          </span>
        </button>
      </CollapsibleTrigger>
      <CollapsibleContent>
        {detail && <p className="match-empty-source">{detail}</p>}
        {!candidates.length ? (
          !detail && <p className="match-empty-source">{t("UI_ThisSourceReturnedNoCandidates")}</p>
        ) : (
          <div className="match-rows">
            {candidates.map((candidate, idx) => (
              <CandidateRow key={rawId(candidate.candidateId) + "-" + idx} providerId={id}
                candidate={candidate} {...actions} />
            ))}
          </div>
        )}
      </CollapsibleContent>
    </Collapsible>
  );
}

function CandidateRow({ candidate, providerId, diagnostics, expired, onApply }: ResultActions & {
  candidate: LyricDiagnosticCandidate;
  providerId: string;
}) {
  const { report, apply, appliedKey, savedKey } = diagnostics;
  const id = rawId(candidate.candidateId);
  const selected = candidateMatchesSelection(report?.selection, providerId, id);
  const title = diagString(candidate.title, t("UI_UnknownCandidate"));
  const artists = diagArtists(candidate.artists, t("UI_UnknownArtist"));

  function action(mode: "current" | "remember") {
    const save = mode === "remember";
    const key = diagnosticCandidateKey(providerId, id, mode);
    const running = apply?.status === "running" && apply.key === key;
    const done = (save ? savedKey : appliedKey) === key;
    const disabled = expired || done || diagnostics.status !== "success" || apply?.status === "running";
    // The spinner already indicates progress. Keep the shared translation intact elsewhere.
    const pendingLabel = t(save ? "UI_Remembering" : "UI_Applying").replace(/(?:…|\.{3})$/, "");
    return (
      <button type="button" className={cn("match-act-btn", save ? "match-act-primary" : "match-act-subtle")}
        disabled={expired} aria-disabled={disabled} aria-busy={running} data-done={done}
        onClick={() => {
          if (!disabled) onApply(providerId, id, mode);
        }}
      >
        <span aria-hidden={running || done}>{t(save ? "UI_UseAndRemember" : "UI_UseThisTime")}</span>
        <span aria-hidden={!running} className="match-act-status">
          {running && <Loader2 size={12} className="motion-safe:animate-spin" aria-hidden />}
          {pendingLabel}
        </span>
        <span aria-hidden={running || !done} className="match-act-status">
          {done && !running && <Check size={12} aria-hidden />}
          {t(save ? "UI_MatchSaved" : "UI_Applied")}
        </span>
      </button>
    );
  }

  return (
    <article className="match-cand" data-selected={selected}>
      <div className="match-song">
        <div className="match-titleline">
          <strong title={title}>{title}</strong>
          <span title={artists}>{artists}</span>
        </div>
        <div className="match-songmeta">
          <span className="match-dur">{formatDiagDuration(candidate.durationSeconds ?? candidate.duration)}</span>
          <span className="match-album" title={candidate.album}>{candidate.album}</span>
        </div>
      </div>
      <div className="match-assess">
        <strong className={cn("match-score", !candidate.isAdmitted && "match-score-low")}>
          {diagString(candidate.score)} {t("UI_Points")}
        </strong>
        <span className={cn("match-verdict", selected && "match-verdict-sel")}>
          <i className={cn("match-dot", selected ? "admit" : candidate.isAdmitted ? "neutral" : "reject")} />
          {selected ? t("UI_MatchAutoPick") : verdict(candidate)}
        </span>
      </div>
      {providerId && id && <div className="match-actions">{action("current")}{action("remember")}</div>}
    </article>
  );
}
