import { useEffect, useMemo, useRef, useState } from "react";
import {
  ArrowRight,
  Captions,
  ChevronLeft,
  ChevronRight,
  ListMusic,
  Loader2,
  MonitorPlay,
  Music,
  RotateCcw,
  SlidersHorizontal,
  Trash2,
} from "lucide-react";
import { NumberStepper } from "@/components/NumberStepper";
import { SearchInput } from "@/components/SearchInput";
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
  lyricProviderDisplayName,
  sourceDisplayName,
} from "@/lib/sourceCatalog";
import type { TrackOffsetEntry, TrackOffsetKey } from "@/lib/types";
import { cn } from "@/lib/utils";
import "./TrackOffsetsPage.css";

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
  const [pendingDelete, setPendingDelete] = useState<TrackOffsetEntry | null>(null);
  const [clearAllDialogOpen, setClearAllDialogOpen] = useState(false);

  const currentInputRef = useRef<HTMLInputElement | null>(null);
  const listTopRef = useRef<HTMLDivElement | null>(null);
  const returnToSearch = useRef(false);
  const focusAfterRemoval = (event: Event) => {
    if (!returnToSearch.current) return;
    returnToSearch.current = false;
    event.preventDefault();
    listTopRef.current?.querySelector<HTMLInputElement>('input[type="search"]')?.focus();
  };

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
      lyricProviderDisplayName(a).localeCompare(lyricProviderDisplayName(b), getLocale())
    );
    return [
      { value: "All", label: t("UI_AllLyricSources") },
      ...unique.map((src) => ({ value: src, label: lyricProviderDisplayName(src) })),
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
  const playerOffset = Number(currentTrackOffset?.playerOffsetMilliseconds) || 0;
  const trackOffset = Number(currentTrackOffset?.trackOffsetMilliseconds) || 0;
  const effectiveOffset = Number(currentTrackOffset?.effectiveOffsetMilliseconds) || 0;

  return (
    <div className="flex flex-col gap-4">
      {/* Current Track Panel */}
      <Card>
        <CardHeader divided layout="row" className="flex-wrap items-center gap-y-1">
          <div className="min-w-0 flex-[1_1_240px]">
            <CardTitle>{t("UI_CurrentTrack")}</CardTitle>
            <CardDescription className="mt-1">
              {t("UI_OffsetsAreSavedPerTrackAndLyricSourceAnd")}
            </CardDescription>
          </div>
          {!currentReady && (
            <span className="shrink-0 ui-status whitespace-nowrap text-subtle">
              {t(currentTrackOffset ? "UI_SearchingForLyrics_7" : "UI_WaitingForPlayback")}
            </span>
          )}
        </CardHeader>

        <CardContent className="@container p-0">
          {!currentTrackOffset ? (
            <div className="grid min-h-[154px] place-items-center p-6 text-center">
              <div className="grid justify-items-center gap-[5px]">
                <Music className="mb-1 size-[22px] stroke-[1.6] text-muted-foreground" />
                <strong className="text-[12px] font-semibold">
                  {t("UI_NoTrackAvailableToAdjust")}
                </strong>
                <small className="max-w-[420px] ui-description text-muted-foreground">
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
                <small className="max-w-[420px] ui-description text-muted-foreground">
                  {t("UI_TrackOffsetsBecomeAvailableOnceALyricSourceIs")}
                </small>
              </div>
            </div>
          ) : (
            <div className="current-offset tabular-nums">
              <div className="offset-song">
                <strong className="ui-card-title truncate font-semibold" title={currentTrackOffset.title}>
                  {currentTrackOffset.title || t("UI_UnknownSong")}
                </strong>
                <div className="ui-caption flex items-center gap-[7px] text-muted-foreground">
                  <span className="truncate" title={currentTrackOffset.artist}>
                    {currentTrackOffset.artist || t("UI_UnknownArtist")}
                  </span>
                  <span>·</span>
                  <span className="shrink-0">{formatTrackDuration(currentTrackOffset.durationSeconds)}</span>
                </div>
              </div>

              <div className="offset-sources ui-caption text-subtle">
                <span>
                  <MonitorPlay size={14} strokeWidth={1.8} aria-hidden />
                  {t("UI_OffsetPlayer")}
                  <b>{sourceDisplayName(currentTrackOffset.sourceApp)}</b>
                </span>
                <span>
                  <Captions size={14} strokeWidth={1.8} aria-hidden />
                  {t("UI_LyricSource_9")}
                  <b>{lyricProviderDisplayName(currentTrackOffset.lyricSource)}</b>
                </span>
              </div>

              <div className="offset-adjust">
                <div className="mb-[5px] flex items-center justify-between gap-2">
                  <span className="text-[12px] font-semibold">{t("UI_TrackOffsets")}</span>
                  <Button
                    type="button"
                    variant="ghost"
                    size="xs"
                    disabled={trackOffset === 0}
                    className="-mr-1.5 text-[11px] font-medium text-muted-foreground"
                    onClick={() => commitCurrentTrackOffset(0)}
                  >
                    <RotateCcw className="size-3" aria-hidden />
                    {t("UI_ResetTo0")}
                  </Button>
                </div>
                <NumberStepper
                  key={JSON.stringify([
                    currentTrackOffset.title,
                    currentTrackOffset.artist,
                    currentTrackOffset.lyricSource,
                    currentTrackOffset.durationSeconds,
                  ])}
                  ref={currentInputRef}
                  value={trackOffset}
                  min={-5000}
                  max={5000}
                  step={10}
                  delta={100}
                  unit="ms"
                  inputAriaLabel={t("UI_CurrentTrackOffsetInMilliseconds")}
                  decreaseLabel={t("UI_DelayCurrentTrackLyricsBy100Milliseconds")}
                  increaseLabel={t("UI_AdvanceCurrentTrackLyricsBy100Milliseconds")}
                  buttonText={{ decrease: t("UI_OffsetDelay"), increase: t("UI_OffsetAdvance") }}
                  onCommit={commitCurrentTrackOffset}
                  className="w-full"
                />
              </div>

              <div className="offset-summary">
                <div>
                  <span className="ui-status text-subtle">{t("UI_PlayerOffset")}</span>
                  <span className="ui-feedback text-muted-foreground">{formatPlayerOffset(playerOffset)}</span>
                </div>
                <ArrowRight className="text-subtle" size={16} strokeWidth={1.8} aria-hidden />
                <div>
                  <span className="ui-status text-muted-foreground">{t("UI_EffectiveOffset")}</span>
                  <strong className="ui-compact-title font-[650]" aria-live="polite">
                    {formatPlayerOffset(effectiveOffset)}
                  </strong>
                </div>
              </div>
            </div>
          )}
        </CardContent>
      </Card>

      {/* Configured Tracks Panel */}
      <Card ref={listTopRef}>
        <CardHeader divided layout="row" className="min-h-11 items-center py-[9px]">
          <CardTitle>{t("UI_ConfiguredTracks")}</CardTitle>
          <span className="shrink-0 ui-caption whitespace-nowrap text-subtle">{countLabel}</span>
        </CardHeader>

        <CardContent className="@container p-0">
          {/* Toolbar */}
          <div className="grid grid-cols-2 gap-2 border-b border-border px-[18px] py-3 @[580px]:grid-cols-[minmax(0,1fr)_150px_150px]">
            <SearchInput
              className="@max-[580px]:col-span-full"
              value={search}
              onChange={setSearch}
              placeholder={t("UI_SearchSongsOrArtists")}
              ariaLabel={t("UI_SearchSongsOrArtists")}
            />

            <Select
              value={sourceFilter}
              onValueChange={(value) => {
                setSourceFilter(value);
                setPage(1);
                setExpandedKeyId(null);
              }}
            >
              <SelectTrigger
                className="h-9 w-full rounded-[var(--radius-sm)] border-input bg-secondary text-[12px]"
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
                className="h-9 w-full rounded-[var(--radius-sm)] border-input bg-secondary text-[12px]"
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
                  <small className="max-w-[420px] ui-description text-muted-foreground">
                    {unfilteredCount > 0
                      ? t("UI_TryAnotherSearchOrLyricSourceFilter")
                      : t("UI_MakeYourFirstAdjustmentAboveOrFromTheTray")}
                  </small>
                </div>
              </div>
            ) : (
              <div>
                <div className="stored-track-grid grid min-h-[34px] border-b border-border bg-muted ui-status text-muted-foreground @max-[700px]:hidden">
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
                        onDelete={() => setPendingDelete(entry)}
                      />
                    );
                  })}
                </div>
              </div>
            )}
          </div>

          {/* Footer */}
          <div className="stored-track-footer grid min-h-12 items-center gap-2.5 border-t border-border px-[18px] py-[9px]">
            <p className="m-0 ui-caption text-muted-foreground">
              {t("UI_TrackOffsetsAreUserDataRestoringDefaultsOrClearing")}
            </p>

            {pageCount > 1 && (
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
                  className="min-w-[48px] text-center ui-caption tabular-nums text-muted-foreground"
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
            )}

            <div className="flex justify-end">
              <Button
                type="button"
                variant="destructive"
                size="compact"
                disabled={unfilteredCount === 0}
                className="px-[9px] font-semibold"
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
        open={Boolean(pendingDelete)}
        onOpenChange={(open) => {
          if (!open) setPendingDelete(null);
        }}
      >
        <DialogContent className="gap-3.5 p-[18px] sm:max-w-[420px]" onCloseAutoFocus={focusAfterRemoval}>
          <DialogHeader>
            <DialogTitle className="text-sm">{t("UI_DeleteThisTrackOffset")}</DialogTitle>
            <DialogDescription className="text-[12px] leading-[18px]">
              {pendingDelete && (
                <span className="mt-1.5 mb-3 grid gap-[3px] rounded-[var(--radius-sm)] bg-muted px-3 py-2.5 [overflow-wrap:anywhere]">
                  <strong className="text-foreground">{pendingDelete.title || t("UI_UnknownSong")}</strong>
                  <span>
                    {pendingDelete.artist || t("UI_UnknownArtist")} · {lyricProviderDisplayName(pendingDelete.lyricSource)} ·{" "}
                    {formatPlayerOffset(pendingDelete.offsetMilliseconds ?? 0)}
                  </span>
                </span>
              )}
              {t("UI_ThisTrackAndLyricSourceWillRevertToUsing")}
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button type="button" variant="ghost" onClick={() => setPendingDelete(null)}>
              {t("UI_Cancel")}
            </Button>
            <Button
              type="button"
              variant="destructive"
              onClick={() => {
                returnToSearch.current = true;
                if (pendingDelete) deleteTrackOffset(pendingDelete.key);
                setPendingDelete(null);
              }}
            >
              {t("UI_DeleteOffset")}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {/* Clear All Track Offsets Dialog */}
      <Dialog open={clearAllDialogOpen} onOpenChange={setClearAllDialogOpen}>
        <DialogContent className="gap-3.5 p-[18px] sm:max-w-[420px]" onCloseAutoFocus={focusAfterRemoval}>
          <DialogHeader>
            <DialogTitle className="text-sm">{t("UI_ClearAllTrackOffsets")}</DialogTitle>
            <DialogDescription className="text-[12px] leading-[18px]">
              {t("UI_DeletesIndividualAdjustmentsForAllTracksAndLyricSources")}{" "}
              <span className="whitespace-nowrap">({formatText("UI_Tracks", unfilteredCount)})</span>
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
                returnToSearch.current = true;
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
  const provider = lyricProviderDisplayName(entry.lyricSource);
  const detail = [
    entry.artist || t("UI_UnknownArtist"),
    sourceDisplayName(entry.sourceApp),
    formatTrackDuration(entry.durationSeconds),
  ].join(" · ");

  return (
    <Collapsible open={isExpanded} onOpenChange={onToggleExpand}>
      <div
        className={cn(
          "stored-track-grid grid min-h-14 gap-y-1.5 py-2 tabular-nums transition-colors hover:bg-nav-hover @max-[700px]:py-2.5",
          isExpanded && "bg-nav-hover"
        )}
      >
        <div className="grid min-w-0 gap-[3px]">
          <strong className="truncate text-[12px] font-semibold" title={entry.title}>
            {entry.title || t("UI_UnknownSong")}
          </strong>
          <small className="truncate ui-caption text-muted-foreground" title={detail}>
            {detail}
          </small>
        </div>

        <span className="flex min-w-0 items-center gap-1.5 ui-caption text-muted-foreground @max-[700px]:col-start-1 @max-[700px]:row-start-2" title={provider}>
          <Captions className="size-3.5 shrink-0 text-subtle" strokeWidth={1.75} aria-hidden />
          <span className="truncate">{provider}</span>
        </span>

        <span className="text-[11px] font-semibold whitespace-nowrap">{formatPlayerOffset(offset)}</span>

        <span className="truncate ui-caption text-subtle">
          {formatTrackOffsetDate(entry.updatedAtUtc)}
        </span>

        <div className="flex justify-end gap-1.5 @max-[700px]:col-start-3 @max-[700px]:row-span-2 @max-[700px]:row-start-1">
          <button
            type="button"
            aria-expanded={isExpanded}
            title={t("UI_Adjust")}
            aria-label={`${t("UI_Adjust")} ${entry.title ?? ""} ${t("UI_Offset_10")} · ${provider}`}
            onClick={onToggleExpand}
            className={cn(
              "grid size-[30px] place-items-center rounded-[var(--radius-sm)] text-muted-foreground transition-colors hover:bg-secondary hover:text-foreground",
              isExpanded && "bg-secondary text-foreground"
            )}
          >
            <SlidersHorizontal className="size-3.5" strokeWidth={1.75} aria-hidden />
          </button>
          <button
            type="button"
            aria-label={`${t("UI_Delete")} ${entry.title ?? ""} ${t("UI_Offset_10")} · ${provider}`}
            title={t("UI_Delete")}
            onClick={onDelete}
            className="grid size-[30px] place-items-center rounded-[var(--radius-sm)] text-muted-foreground transition-colors hover:bg-destructive/12 hover:text-destructive"
          >
            <Trash2 className="size-3.5" strokeWidth={1.75} aria-hidden />
          </button>
        </div>
      </div>

      <CollapsibleContent className="overflow-hidden data-[state=closed]:animate-collapsible-up data-[state=open]:animate-collapsible-down">
        <div className="stored-track-editor grid items-center gap-x-3 gap-y-1.5 border-t border-border bg-muted px-[18px] py-1.5 @max-[490px]:py-2">
          <span className="ui-description text-muted-foreground @[700px]:col-span-2">
            {t("UI_PositiveValuesAdvanceLyricsNegativeValuesDelayThem")}
          </span>
          <NumberStepper
            size="sm"
            value={offset}
            buttonText={{ decrease: t("UI_OffsetDelay"), increase: t("UI_OffsetAdvance") }}
            min={-5000}
            max={5000}
            step={10}
            delta={100}
            unit="ms"
            inputAriaLabel={`${entry.title ?? ""} ${t("UI_TrackOffsetInMilliseconds")}`}
            decreaseLabel={t("UI_DelayLyricsBy100Milliseconds")}
            increaseLabel={t("UI_AdvanceLyricsBy100Milliseconds")}
            onCommit={onCommit}
            className="w-full @[700px]:col-span-3"
          />
        </div>
      </CollapsibleContent>
    </Collapsible>
  );
}
