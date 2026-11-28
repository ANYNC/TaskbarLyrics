import { useState } from "react";
import { ChevronRight, Loader2 } from "lucide-react";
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
import { diagnosticCandidateKey, useSettings } from "@/context/SettingsContext";
import { formatText, getLocale, t } from "@/lib/i18n";
import type {
  LyricDiagnosticCandidate,
  LyricDiagnosticProvider,
  LyricDiagnosticSelection,
  LyricDiagnosticTrack,
} from "@/lib/types";
import { cn } from "@/lib/utils";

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

function diagTrackArtist(track: LyricDiagnosticTrack | null | undefined): string {
  return diagArtists(track?.artists, diagString(track?.artist));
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
  const { lyricDiagnostics, runLyricDiagnostics, applyLyricDiagnosticCandidate } = useSettings();

  const { status, report, apply } = lyricDiagnostics;
  const track = lyricDiagnostics.track ?? report?.effectiveTrack ?? report?.originalTrack ?? null;
  const title = diagString(track?.title, t("UI_CurrentTrack"));

  let statusMessage = t("UI_NoSearchYetClickFindLyricsToSeeMatches");
  if (status === "running") {
    statusMessage = formatText("UI_SearchingForLyricsFor", title);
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
            type="button"
            disabled={isBusy}
            aria-busy={isBusy}
            className="min-h-[34px] min-w-[104px] shrink-0 rounded-[var(--radius-sm)] text-[12px] font-semibold"
            onClick={runLyricDiagnostics}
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

      {/* Current Track Panel */}
      {track ? (
        <Card className="animate-in fade-in-0 duration-200">
          <CardHeader className="flex flex-row items-start justify-between gap-[18px] border-b border-border">
            <div className="min-w-0">
              <CardTitle>{t("UI_CurrentTrack")}</CardTitle>
              <CardDescription className="mt-1">
                {t("UI_UsesTheCapturedSMTCMetadataWithoutAutomaticallyChangingCaches")}
              </CardDescription>
            </div>
            {capturedAt ? (
              <span className="shrink-0 text-[11px] whitespace-nowrap text-subtle">
                {formatText("UI_CapturedAt", capturedAt)}
              </span>
            ) : null}
          </CardHeader>

          <CardContent>
            <dl className="m-0 grid grid-cols-2 gap-3 lg:grid-cols-[minmax(180px,1.3fr)_repeat(4,minmax(100px,1fr))]">
              <TrackMetaItem
                label={t("UI_Track")}
                value={diagString(track.title, t("UI_UnknownSong"))}
              />
              <TrackMetaItem label={t("UI_Artist")} value={diagTrackArtist(track)} />
              <TrackMetaItem label={t("UI_Album")} value={diagString(track.album)} />
              <TrackMetaItem label={t("UI_Players")} value={diagString(track.sourceApp)} />
              <TrackMetaItem
                label={t("UI_DurationTrackID")}
                value={`${formatDiagDuration(track.durationSeconds ?? track.duration)} · ${diagString(track.songId)}`}
              />
            </dl>
          </CardContent>
        </Card>
      ) : null}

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
                {preferredProvider || t("UI_NotSpecified")}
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
                    {diagString(report.selection.providerId, t("UI_UnknownSource"))}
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
  const providerLabel = diagString(providerIdentifier, t("UI_UnknownSource"));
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
