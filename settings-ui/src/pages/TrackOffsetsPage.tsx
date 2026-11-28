import { useEffect, useMemo, useRef, useState } from "react";
import {
  ChevronLeft,
  ChevronRight,
  ListMusic,
  Loader2,
  Music,
  Search,
  SlidersHorizontal,
  Trash2,
} from "lucide-react";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { Collapsible, CollapsibleContent } from "@/components/ui/collapsible";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import { useSettings } from "@/context/SettingsContext";
import { formatText, getLocale, t } from "@/lib/i18n";
import {
  formatPlayerOffset,
  formatTrackDuration,
  formatTrackOffsetDate,
  sourceDisplayName,
} from "@/lib/sourceCatalog";
import type { TrackOffsetEntry, TrackOffsetKey } from "@/lib/types";
import { cn } from "@/lib/utils";

function trackOffsetKeyId(key: TrackOffsetKey): string {
  return JSON.stringify([
    key?.normalizedTitle ?? "",
    key?.normalizedArtist ?? "",
    key?.normalizedLyricSource ?? "",
    Number(key?.durationBucketSeconds) || 0,
  ]);
}

export function TrackOffsetsPage() {
  const {
    currentTrackOffset,
    trackOffsetEntries,
    focusCurrentTrackToken,
    queryTrackOffsets,
    commitCurrentTrackOffset,
    commitStoredTrackOffset,
    deleteTrackOffset,
    clearTrackOffsets,
  } = useSettings();

  const [search, setSearch] = useState("");
  const [debouncedSearch, setDebouncedSearch] = useState("");
  const [sourceFilter, setSourceFilter] = useState("All");
  const [sort, setSort] = useState("updated");
  const [page, setPage] = useState(1);
  const [expandedKeyId, setExpandedKeyId] = useState<string | null>(null);
  const [pendingDeleteKey, setPendingDeleteKey] = useState<TrackOffsetKey | null>(null);
  const [clearAllDialogOpen, setClearAllDialogOpen] = useState(false);

  const [currentDraft, setCurrentDraft] = useState<string>("0");
  const currentInputRef = useRef<HTMLInputElement | null>(null);
  const listTopRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    setCurrentDraft(String(Number(currentTrackOffset?.trackOffsetMilliseconds) || 0));
  }, [currentTrackOffset?.trackOffsetMilliseconds]);

  useEffect(() => {
    if (focusCurrentTrackToken > 0 && currentTrackOffset?.lyricSourceReady) {
      requestAnimationFrame(() => currentInputRef.current?.focus({ preventScroll: true }));
    }
  }, [focusCurrentTrackToken, currentTrackOffset?.lyricSourceReady]);

  useEffect(() => {
    const timer = window.setTimeout(() => {
      setDebouncedSearch(search);
      setPage(1);
      setExpandedKeyId(null);
    }, 200);
    return () => window.clearTimeout(timer);
  }, [search]);

  useEffect(() => {
    queryTrackOffsets({
      page,
      search: debouncedSearch,
      lyricSource: sourceFilter,
      sort,
    });
  }, [debouncedSearch, page, queryTrackOffsets, sort, sourceFilter]);

  const sourceFilterOptions = useMemo(() => {
    const unique = [...new Set(trackOffsetEntries.lyricSources.filter(Boolean))].sort((a, b) =>
      sourceDisplayName(a).localeCompare(sourceDisplayName(b), getLocale())
    );
    return [
      { value: "All", label: t("UI_AllLyricSources") },
      ...unique.map((src) => ({ value: src, label: sourceDisplayName(src) })),
    ];
  }, [trackOffsetEntries.lyricSources]);

  useEffect(() => {
    if (
      sourceFilter !== "All" &&
      !trackOffsetEntries.loading &&
      !sourceFilterOptions.some((opt) => opt.value === sourceFilter)
    ) {
      setSourceFilter("All");
      setPage(1);
    }
  }, [sourceFilter, sourceFilterOptions, trackOffsetEntries.loading]);

  const totalCount = trackOffsetEntries.totalCount;
  const unfilteredCount = trackOffsetEntries.unfilteredCount;
  const pageCount = Math.max(1, trackOffsetEntries.pageCount);
  const activePageNum = Math.min(pageCount, Math.max(1, trackOffsetEntries.page));

  const countLabel =
    totalCount === unfilteredCount
      ? formatText("UI_Tracks", unfilteredCount)
      : formatText("UI_Tracks_8", totalCount, unfilteredCount);

  const changePage = (delta: number) => {
    const next = Math.min(pageCount, Math.max(1, activePageNum + delta));
    if (next === activePageNum) return;
    setExpandedKeyId(null);
    setPage(next);
    listTopRef.current?.scrollIntoView?.({ block: "start", behavior: "smooth" });
  };

  const currentReady = Boolean(currentTrackOffset?.lyricSourceReady);
  const currentBadgeLabel = !currentTrackOffset
    ? t("UI_WaitingForPlayback")
    : currentReady
      ? sourceDisplayName(currentTrackOffset.lyricSource)
      : t("UI_SearchingForLyrics_7");

  const playerOffset = Number(currentTrackOffset?.playerOffsetMilliseconds) || 0;
  const trackOffset = Number(currentTrackOffset?.trackOffsetMilliseconds) || 0;
  const effectiveOffset = Number(currentTrackOffset?.effectiveOffsetMilliseconds) || 0;

  return (
    <div className="flex flex-col gap-4">
      {/* Current Track Panel */}
      <Card>
        <CardHeader className="flex flex-row items-start justify-between gap-[18px] border-b border-border">
          <div className="min-w-0">
            <CardTitle>{t("UI_CurrentTrack")}</CardTitle>
            <CardDescription className="mt-1">
              {t("UI_OffsetsAreSavedPerTrackAndLyricSourceAnd")}
            </CardDescription>
          </div>
          <span className="shrink-0 text-[11px] whitespace-nowrap text-subtle">
            {currentBadgeLabel}
          </span>
        </CardHeader>

        <CardContent className="p-0">
          {!currentTrackOffset ? (
            <div className="grid min-h-[154px] place-items-center p-6 text-center">
              <div className="grid justify-items-center gap-[5px]">
                <Music className="mb-1 size-[22px] stroke-[1.6] text-muted-foreground" />
                <strong className="text-[12px] font-semibold">
                  {t("UI_NoTrackAvailableToAdjust")}
                </strong>
                <small className="max-w-[420px] text-[11px] leading-[1.55] text-muted-foreground">
                  {t("UI_PlayATrackAndLoadLyricsToAdjustIts")}
                </small>
              </div>
            </div>
          ) : !currentReady ? (
            <div className="grid min-h-[154px] place-items-center p-6 text-center">
              <div className="grid justify-items-center gap-[5px]">
                <Loader2 className="mb-1 size-5 animate-spin text-muted-foreground" />
                <strong className="text-[12px] font-semibold">
                  {currentTrackOffset.title || t("UI_CurrentTrack")}
                </strong>
                <small className="max-w-[420px] text-[11px] leading-[1.55] text-muted-foreground">
                  {t("UI_TrackOffsetsBecomeAvailableOnceALyricSourceIs")}
                </small>
              </div>
            </div>
          ) : (
            <div className="grid grid-cols-1 items-stretch lg:grid-cols-[minmax(180px,0.8fr)_minmax(360px,1.2fr)]">
              <div className="grid min-w-0 content-center gap-[5px] border-b border-border p-[18px] lg:border-r lg:border-b-0">
                <strong
                  className="truncate text-[15px] font-semibold"
                  title={currentTrackOffset.title}
                >
                  {currentTrackOffset.title || t("UI_UnknownSong")}
                </strong>
                <small
                  className="truncate text-[11px] text-muted-foreground"
                  title={currentTrackOffset.artist}
                >
                  {currentTrackOffset.artist || t("UI_UnknownArtist")} ·{" "}
                  {formatTrackDuration(currentTrackOffset.durationSeconds)}
                </small>
                <div className="mt-1 flex flex-wrap items-center gap-1.5">
                  <span className="inline-flex min-h-[22px] items-center rounded-full border border-border bg-secondary px-2 text-[10px] font-semibold text-secondary-foreground">
                    {sourceDisplayName(currentTrackOffset.sourceApp)}
                  </span>
                  <span className="inline-flex min-h-[22px] items-center rounded-full border border-border bg-secondary px-2 text-[10px] font-semibold text-secondary-foreground">
                    {t("UI_LyricSource")} {sourceDisplayName(currentTrackOffset.lyricSource)}
                  </span>
                </div>
              </div>

              <div className="grid min-w-0 content-center gap-[11px] px-[18px] py-3.5">
                <div className="grid grid-cols-3">
                  <div className="grid min-w-0 gap-[3px] border-r border-border pr-3">
                    <span className="text-[10px] text-muted-foreground">
                      {t("UI_PlayerOffset")}
                    </span>
                    <strong className="truncate text-[12px] font-semibold">
                      {formatPlayerOffset(playerOffset)}
                    </strong>
                  </div>
                  <div className="grid min-w-0 gap-[3px] border-r border-border px-3">
                    <span className="text-[10px] text-muted-foreground">
                      {t("UI_TrackOffsets")}
                    </span>
                    <strong className="truncate text-[12px] font-semibold">
                      {formatPlayerOffset(trackOffset)}
                    </strong>
                  </div>
                  <div className="grid min-w-0 gap-[3px] pl-3">
                    <span className="text-[10px] text-muted-foreground">
                      {t("UI_EffectiveOffset")}
                    </span>
                    <strong className="truncate text-[12px] font-semibold">
                      {formatPlayerOffset(effectiveOffset)}
                    </strong>
                  </div>
                </div>

                <div className="grid grid-cols-[minmax(180px,1fr)_auto] items-center gap-2.5 border-t border-border pt-[11px]">
                  <div className="grid grid-cols-[38px_minmax(96px,1fr)_38px] gap-[5px]">
                    <button
                      type="button"
                      onClick={() => commitCurrentTrackOffset(trackOffset - 100)}
                      aria-label={t("UI_DelayCurrentTrackLyricsBy100Milliseconds")}
                      className="h-9 rounded-[var(--radius-sm)] border border-input bg-secondary text-sm text-muted-foreground transition-colors hover:bg-surface-hover hover:text-foreground"
                    >
                      −
                    </button>
                    <input
                      ref={currentInputRef}
                      type="number"
                      min={-5000}
                      max={5000}
                      step={10}
                      inputMode="numeric"
                      value={currentDraft}
                      onChange={(e) => setCurrentDraft(e.target.value)}
                      onBlur={() => commitCurrentTrackOffset(Number(currentDraft))}
                      onKeyDown={(e) => {
                        if (e.key === "Enter") {
                          commitCurrentTrackOffset(Number(currentDraft));
                        }
                      }}
                      aria-label={t("UI_CurrentTrackOffsetInMilliseconds")}
                      className="h-9 min-w-0 rounded-lg border border-input bg-secondary px-2.5 text-center font-mono text-[12px] text-foreground outline-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                    />
                    <button
                      type="button"
                      onClick={() => commitCurrentTrackOffset(trackOffset + 100)}
                      aria-label={t("UI_AdvanceCurrentTrackLyricsBy100Milliseconds")}
                      className="h-9 rounded-[var(--radius-sm)] border border-input bg-secondary text-sm text-muted-foreground transition-colors hover:bg-surface-hover hover:text-foreground"
                    >
                      +
                    </button>
                  </div>

                  <Button
                    type="button"
                    variant="ghost"
                    size="sm"
                    disabled={trackOffset === 0}
                    className="h-7 px-[9px] text-[11px] font-semibold text-muted-foreground hover:bg-secondary hover:text-foreground"
                    onClick={() => commitCurrentTrackOffset(0)}
                  >
                    {t("UI_ResetTo0")}
                  </Button>
                </div>
              </div>
            </div>
          )}
        </CardContent>
      </Card>

      {/* Configured Tracks Panel */}
      <Card ref={listTopRef}>
        <CardHeader className="flex flex-row items-start justify-between gap-[18px] border-b border-border">
          <div className="min-w-0">
            <CardTitle>{t("UI_ConfiguredTracks")}</CardTitle>
            <CardDescription className="mt-1">
              {t("UI_SearchAdjustOrDeleteSavedTrackLyricOffsets")}
            </CardDescription>
          </div>
          <span className="shrink-0 text-[11px] whitespace-nowrap text-subtle">{countLabel}</span>
        </CardHeader>

        <CardContent className="p-0">
          {/* Toolbar */}
          <div className="grid grid-cols-1 gap-2 border-b border-border px-[18px] py-3 sm:grid-cols-[minmax(220px,1fr)_150px_150px]">
            <div className="relative">
              <Search className="pointer-events-none absolute top-1/2 left-[11px] size-[15px] -translate-y-1/2 text-muted-foreground" />
              <input
                type="search"
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                placeholder={t("UI_SearchSongsOrArtists")}
                aria-label={t("UI_SearchSongsOrArtists")}
                className="h-9 w-full rounded-lg border border-input bg-secondary pr-2.5 pl-[34px] text-[12px] text-foreground outline-none placeholder:text-muted-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
              />
            </div>

            <Select
              value={sourceFilter}
              onValueChange={(value) => {
                setSourceFilter(value);
                setPage(1);
                setExpandedKeyId(null);
              }}
            >
              <SelectTrigger
                className="h-9 w-full rounded-lg border-input bg-secondary text-[12px]"
                aria-label={t("UI_FilterLyricSources")}
              >
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {sourceFilterOptions.map((opt) => (
                  <SelectItem key={opt.value} value={opt.value}>
                    {opt.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>

            <Select
              value={sort}
              onValueChange={(value) => {
                setSort(value);
                setPage(1);
                setExpandedKeyId(null);
              }}
            >
              <SelectTrigger
                className="h-9 w-full rounded-lg border-input bg-secondary text-[12px]"
                aria-label={t("UI_SortTrackOffsets")}
              >
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="updated">{t("UI_RecentlyModified")}</SelectItem>
                <SelectItem value="title">{t("UI_TrackTitle")}</SelectItem>
                <SelectItem value="offset">{t("UI_Offset")}</SelectItem>
              </SelectContent>
            </Select>
          </div>

          {/* List */}
          <div aria-busy={trackOffsetEntries.loading}>
            {trackOffsetEntries.entries.length === 0 ? (
              <div className="grid min-h-[180px] place-items-center p-6 text-center">
                <div className="grid justify-items-center gap-[5px]">
                  <ListMusic className="mb-1 size-[22px] stroke-[1.6] text-muted-foreground" />
                  <strong className="text-[12px] font-semibold">
                    {unfilteredCount > 0
                      ? t("UI_NoMatchingTracks")
                      : t("UI_NoTrackOffsetsConfiguredYet")}
                  </strong>
                  <small className="max-w-[420px] text-[11px] leading-[1.55] text-muted-foreground">
                    {unfilteredCount > 0
                      ? t("UI_TryAnotherSearchOrLyricSourceFilter")
                      : t("UI_MakeYourFirstAdjustmentAboveOrFromTheTray")}
                  </small>
                </div>
              </div>
            ) : (
              <div>
                <div className="grid min-h-[34px] grid-cols-[minmax(190px,1.6fr)_minmax(110px,0.8fr)_110px_116px_72px] items-center gap-3 border-b border-border bg-muted px-[18px] text-[10px] text-muted-foreground">
                  <span>{t("UI_Track")}</span>
                  <span>{t("UI_LyricSource_9")}</span>
                  <span>{t("UI_TrackOffsets")}</span>
                  <span>{t("UI_RecentlyModified")}</span>
                  <span />
                </div>

                <div className="divide-y divide-border">
                  {trackOffsetEntries.entries.map((entry) => {
                    const keyId = trackOffsetKeyId(entry.key);
                    const isExpanded = expandedKeyId === keyId;
                    return (
                      <TrackOffsetRow
                        key={keyId}
                        entry={entry}
                        isExpanded={isExpanded}
                        onToggleExpand={() => setExpandedKeyId(isExpanded ? null : keyId)}
                        onCommit={(val) => commitStoredTrackOffset(entry, val)}
                        onDelete={() => setPendingDeleteKey(entry.key)}
                      />
                    );
                  })}
                </div>
              </div>
            )}
          </div>

          {/* Footer */}
          <div className="grid min-h-[48px] grid-cols-1 items-center gap-4 border-t border-border px-[18px] py-[9px] sm:grid-cols-[minmax(0,1fr)_auto_minmax(0,1fr)]">
            <p className="m-0 text-[10px] leading-[1.5] text-muted-foreground">
              {t("UI_TrackOffsetsAreUserDataRestoringDefaultsOrClearing")}
            </p>

            <nav
              className="flex items-center justify-center gap-[5px]"
              aria-label={t("UI_ConfiguredTracksPagination")}
            >
              <button
                type="button"
                disabled={activePageNum <= 1}
                onClick={() => changePage(-1)}
                aria-label={t("UI_PreviousPage")}
                className="grid size-7 place-items-center rounded-[var(--radius-sm)] border border-input bg-secondary text-foreground transition-colors hover:bg-nav-hover disabled:cursor-default disabled:text-muted-foreground disabled:opacity-45"
              >
                <ChevronLeft className="size-3.5" />
              </button>
              <span
                className="min-w-[48px] text-center text-[10px] tabular-nums text-muted-foreground"
                aria-live="polite"
              >
                {activePageNum} / {pageCount}
              </span>
              <button
                type="button"
                disabled={activePageNum >= pageCount}
                onClick={() => changePage(1)}
                aria-label={t("UI_NextPage")}
                className="grid size-7 place-items-center rounded-[var(--radius-sm)] border border-input bg-secondary text-foreground transition-colors hover:bg-nav-hover disabled:cursor-default disabled:text-muted-foreground disabled:opacity-45"
              >
                <ChevronRight className="size-3.5" />
              </button>
            </nav>

            <div className="flex justify-end">
              <Button
                type="button"
                variant="destructive"
                size="sm"
                disabled={unfilteredCount === 0}
                className="h-7 rounded-[var(--radius-sm)] px-[9px] text-[11px] font-semibold"
                onClick={() => setClearAllDialogOpen(true)}
              >
                {t("UI_ClearAllOffsets")}
              </Button>
            </div>
          </div>
        </CardContent>
      </Card>

      {/* Delete Single Track Offset Dialog */}
      <Dialog
        open={Boolean(pendingDeleteKey)}
        onOpenChange={(open) => {
          if (!open) setPendingDeleteKey(null);
        }}
      >
        <DialogContent className="sm:max-w-[420px]">
          <DialogHeader>
            <DialogTitle>{t("UI_DeleteThisTrackOffset")}</DialogTitle>
            <DialogDescription>
              {t("UI_ThisTrackAndLyricSourceWillRevertToUsing")}
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button type="button" variant="ghost" onClick={() => setPendingDeleteKey(null)}>
              {t("UI_Cancel")}
            </Button>
            <Button
              type="button"
              variant="destructive"
              onClick={() => {
                if (pendingDeleteKey) deleteTrackOffset(pendingDeleteKey);
                setPendingDeleteKey(null);
              }}
            >
              {t("UI_DeleteOffset")}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {/* Clear All Track Offsets Dialog */}
      <Dialog open={clearAllDialogOpen} onOpenChange={setClearAllDialogOpen}>
        <DialogContent className="sm:max-w-[420px]">
          <DialogHeader>
            <DialogTitle>{t("UI_ClearAllTrackOffsets")}</DialogTitle>
            <DialogDescription>
              {t("UI_DeletesIndividualAdjustmentsForAllTracksAndLyricSources")}
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button type="button" variant="ghost" onClick={() => setClearAllDialogOpen(false)}>
              {t("UI_Cancel")}
            </Button>
            <Button
              type="button"
              variant="destructive"
              onClick={() => {
                clearTrackOffsets();
                setClearAllDialogOpen(false);
              }}
            >
              {t("UI_ClearAll")}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </div>
  );
}

function TrackOffsetRow({
  entry,
  isExpanded,
  onToggleExpand,
  onCommit,
  onDelete,
}: {
  entry: TrackOffsetEntry;
  isExpanded: boolean;
  onToggleExpand: () => void;
  onCommit: (value: number) => void;
  onDelete: () => void;
}) {
  const offset = Number(entry.offsetMilliseconds) || 0;
  const [draft, setDraft] = useState(String(offset));

  useEffect(() => {
    setDraft(String(offset));
  }, [offset]);

  return (
    <Collapsible open={isExpanded} onOpenChange={onToggleExpand}>
      <div className="grid min-h-[58px] grid-cols-[minmax(190px,1.6fr)_minmax(110px,0.8fr)_110px_116px_72px] items-center gap-3 px-[18px] py-2 transition-colors hover:bg-nav-hover">
        <div className="grid min-w-0 gap-[3px]">
          <strong className="truncate text-[12px] font-semibold" title={entry.title}>
            {entry.title || t("UI_UnknownSong")}
          </strong>
          <small className="truncate text-[10px] text-muted-foreground" title={entry.artist}>
            {entry.artist || t("UI_UnknownArtist")} · {sourceDisplayName(entry.sourceApp)} ·{" "}
            {formatTrackDuration(entry.durationSeconds)}
          </small>
        </div>

        <span className="truncate text-[10px] text-muted-foreground">
          {sourceDisplayName(entry.lyricSource)}
        </span>

        <span className="text-[11px] font-semibold">{formatPlayerOffset(offset)}</span>

        <span className="truncate text-[10px] text-muted-foreground">
          {formatTrackOffsetDate(entry.updatedAtUtc)}
        </span>

        <div className="flex justify-end gap-[3px]">
          <button
            type="button"
            aria-expanded={isExpanded}
            aria-label={`${t("UI_Adjust")} ${entry.title ?? ""} ${t("UI_Offset_10")}`}
            onClick={onToggleExpand}
            className={cn(
              "grid size-[30px] place-items-center rounded-[var(--radius-sm)] text-muted-foreground transition-colors hover:bg-secondary hover:text-foreground",
              isExpanded && "bg-secondary text-foreground"
            )}
          >
            <SlidersHorizontal className="size-3.5" />
          </button>
          <button
            type="button"
            aria-label={`${t("UI_Delete")} ${entry.title ?? ""} ${t("UI_Offset_10")}`}
            onClick={onDelete}
            className="grid size-[30px] place-items-center rounded-[var(--radius-sm)] text-muted-foreground transition-colors hover:bg-destructive/12 hover:text-destructive"
          >
            <Trash2 className="size-3.5" />
          </button>
        </div>
      </div>

      <CollapsibleContent className="overflow-hidden data-[state=closed]:animate-collapsible-up data-[state=open]:animate-collapsible-down">
        <div className="grid grid-cols-[minmax(0,1fr)_minmax(220px,360px)_auto] items-center gap-3 border-t border-border bg-muted px-[18px] py-[11px]">
          <span className="text-[11px] text-muted-foreground">
            {t("UI_PositiveValuesAdvanceLyricsNegativeValuesDelayThem")}
          </span>
          <div className="grid grid-cols-[38px_minmax(96px,1fr)_38px] gap-[5px]">
            <button
              type="button"
              onClick={() => onCommit(offset - 100)}
              aria-label={t("UI_DelayLyricsBy100Milliseconds")}
              className="h-9 rounded-[var(--radius-sm)] border border-input bg-secondary text-sm text-muted-foreground hover:bg-surface-hover hover:text-foreground"
            >
              −
            </button>
            <input
              type="number"
              min={-5000}
              max={5000}
              step={10}
              inputMode="numeric"
              value={draft}
              onChange={(e) => setDraft(e.target.value)}
              onBlur={() => onCommit(Number(draft))}
              onKeyDown={(e) => {
                if (e.key === "Enter") onCommit(Number(draft));
              }}
              aria-label={`${entry.title ?? ""} ${t("UI_TrackOffsetInMilliseconds")}`}
              className="h-9 min-w-0 rounded-lg border border-input bg-secondary px-2.5 text-center font-mono text-[12px] text-foreground outline-none"
            />
            <button
              type="button"
              onClick={() => onCommit(offset + 100)}
              aria-label={t("UI_AdvanceLyricsBy100Milliseconds")}
              className="h-9 rounded-[var(--radius-sm)] border border-input bg-secondary text-sm text-muted-foreground hover:bg-surface-hover hover:text-foreground"
            >
              +
            </button>
          </div>
          <span className="text-[11px] text-muted-foreground">ms</span>
        </div>
      </CollapsibleContent>
    </Collapsible>
  );
}
