import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type PointerEvent as ReactPointerEvent,
} from "react";
import { createPortal } from "react-dom";
import { Folder, FolderPlus, Settings, X } from "lucide-react";
import {
  PlayerIconGlyph,
  PlayerSettingsSheet,
} from "@/components/PlayerSettingsSheet";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { SettingRow } from "@/components/SettingRow";
import { Switch } from "@/components/ui/switch";
import { useSettings } from "@/context/SettingsContext";
import { useSortableFlip } from "@/hooks/useSortableFlip";
import { postHostMessage } from "@/lib/bridge";
import { formatText, t } from "@/lib/i18n";
import {
  buildSourceCatalog,
  formatPlayerOffset,
  getPlayerOffset,
  type SourceCatalogItem,
} from "@/lib/sourceCatalog";
import { cn } from "@/lib/utils";
import { findPlayerExtensionProfile } from "@/lib/playerExtensions";

export function SourcesPage() {
  const {
    settings,
    commitSetting,
    updateLocalSettings,
    markApplying,
    openAddPlayerToken,
    playerSettingsSourceId,
    playerExtensionProfiles,
    clearPlayerSettingsRequest,
  } = useSettings();

  const sourceCatalog = useMemo(() => buildSourceCatalog(settings), [settings]);
  const [sheetOpen, setSheetOpen] = useState(false);
  const [sheetMode, setSheetMode] = useState<"edit" | "add">("edit");
  const [activeSourceId, setActiveSourceId] = useState<string | null>(null);
  const [orderAnnouncement, setOrderAnnouncement] = useState("");
  const [customHeight, setCustomHeight] = useState<number | null>(null);
  const [defaultHeight, setDefaultHeight] = useState(266);
  const [playersBelow, setPlayersBelow] = useState(0);
  const gridHeight = customHeight ?? defaultHeight;
  const gridRef = useRef<HTMLDivElement | null>(null);
  const resizeStateRef = useRef<{ startY: number; startHeight: number; maxHeight: number } | null>(
    null
  );

  useEffect(() => {
    const grid = gridRef.current;
    if (!grid) return;
    const updateCount = () => {
      const bottom = grid.scrollTop + grid.clientHeight;
      const cards = Array.from(grid.querySelectorAll<HTMLElement>("[data-player-card]"));
      setPlayersBelow(cards.filter((card) => card.offsetTop + card.offsetHeight > bottom + 1).length);
    };
    const updateVisibleRows = () => {
      // Measure layout positions, ignoring temporary transforms during drag sorting.
      const count = window.innerHeight < 640 ? 2 : 3;
      const rows = new Set<number>();
      for (const card of grid.querySelectorAll<HTMLElement>("[data-player-card]")) {
        rows.add(card.offsetTop);
        if (rows.size === count) {
          setDefaultHeight(Math.min(640, card.offsetTop + card.offsetHeight));
          break;
        }
      }
      if (rows.size < count) setDefaultHeight(count === 2 ? 174 : 266);
      updateCount();
    };
    const observer = new ResizeObserver(updateVisibleRows);
    observer.observe(grid);
    for (const card of grid.children) observer.observe(card);
    window.addEventListener("resize", updateVisibleRows);
    grid.addEventListener("scroll", updateCount);
    return () => {
      observer.disconnect();
      window.removeEventListener("resize", updateVisibleRows);
      grid.removeEventListener("scroll", updateCount);
    };
  }, [sourceCatalog.length]);

  const handleGridResizePointerDown = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (event.button !== 0) return;
    event.preventDefault();
    event.stopPropagation();
    const grid = gridRef.current;
    const currentHeight = grid ? Math.round(grid.getBoundingClientRect().height) : gridHeight;
    const contentHeight = grid ? Math.max(200, grid.scrollHeight + 4) : 520;
    resizeStateRef.current = {
      startY: event.clientY,
      startHeight: currentHeight,
      maxHeight: Math.min(640, contentHeight),
    };
    event.currentTarget.setPointerCapture(event.pointerId);
  };

  const handleGridResizePointerMove = (event: ReactPointerEvent<HTMLDivElement>) => {
    const state = resizeStateRef.current;
    if (!state) return;
    const next = Math.round(
      Math.max(96, Math.min(state.maxHeight, state.startHeight + (event.clientY - state.startY)))
    );
    setCustomHeight(next);
  };

  const handleGridResizePointerUp = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (!resizeStateRef.current) return;
    resizeStateRef.current = null;
    if (event.currentTarget.hasPointerCapture(event.pointerId)) {
      event.currentTarget.releasePointerCapture(event.pointerId);
    }
  };

  const handleGridResizeDoubleClick = () => {
    const grid = gridRef.current;
    const fullHeight = Math.min(640, grid?.scrollHeight ?? defaultHeight);
    setCustomHeight(customHeight === null && fullHeight > defaultHeight ? fullHeight : null);
  };

  const enableLocalLyrics = Boolean(settings?.enableLocalLyrics);
  const localMusicFolders = useMemo(
    () => (Array.isArray(settings?.localMusicFolders) ? settings.localMusicFolders.filter(Boolean) : []),
    [settings?.localMusicFolders]
  );

  useEffect(() => {
    if (openAddPlayerToken > 0) {
      setSheetMode("add");
      setActiveSourceId(null);
      setSheetOpen(true);
    }
  }, [openAddPlayerToken]);

  const openPlayerSettings = useCallback((sourceId: string) => {
    setSheetMode("edit");
    setActiveSourceId(sourceId);
    setSheetOpen(true);
  }, []);

  useEffect(() => {
    if (!settings || !playerSettingsSourceId) return;
    if (sourceCatalog.some((source) => source.id === playerSettingsSourceId)) openPlayerSettings(playerSettingsSourceId);
    clearPlayerSettingsRequest();
  }, [settings, playerSettingsSourceId, sourceCatalog, openPlayerSettings, clearPlayerSettingsRequest]);

  const activeSource = useMemo(
    () => sourceCatalog.find((s) => s.id === activeSourceId) ?? null,
    [sourceCatalog, activeSourceId]
  );

  const enabledCount = sourceCatalog.filter((s) => s.enabled).length;

  const getSourceId = useCallback((item: SourceCatalogItem) => item.id, []);

  const sourceSortable = useSortableFlip({
    items: sourceCatalog,
    getId: getSourceId,
    axis: "both",
    enabled: !sheetOpen,
    overlayScale: 1.025,
    onCommitOrder: (nextItems, moved, toIdx) => {
      const adapters = nextItems.map((s) => s.adapter);
      updateLocalSettings((prev) => ({
        ...prev,
        sourceRecognitionOrder: adapters,
      }));
      markApplying();
      postHostMessage({ type: "reorderSources", value: adapters });
      setOrderAnnouncement(formatText("UI_MovedToPositionOf", moved.name, toIdx + 1, nextItems.length));
    },
  });

  const activeOverlaySource = sourceSortable.overlay
    ? sourceCatalog.find((s) => s.id === sourceSortable.overlay?.id) ?? null
    : null;

  const removeLocalFolder = (indexToRemove: number) => {
    commitSetting(
      "localMusicFolders",
      localMusicFolders.filter((_, idx) => idx !== indexToRemove)
    );
  };

  return (
    <div className="flex flex-col gap-4">
      {/* Players Panel */}
      <Card className="relative">
        <CardHeader divided layout="row">
          <div className="min-w-0">
            <CardTitle>{t("UI_Players")}</CardTitle>
            <CardDescription className="mt-1">
              {t("UI_DragCardsToSetPriorityWhenMultiplePlayersAre")}
            </CardDescription>
          </div>
          <div className="flex shrink-0 items-center gap-2.5">
            <span className="ui-caption whitespace-nowrap text-subtle">
              {formatText("UI_Enabled_6", enabledCount, sourceCatalog.length)}
            </span>
            <Button
              type="button"
              variant="secondary"
              size="compact"
              className="border border-input bg-secondary px-[9px] font-semibold text-foreground hover:bg-surface-hover"
              onClick={() => {
                setSheetMode("add");
                setActiveSourceId(null);
                setSheetOpen(true);
              }}
            >
              {t("UI_AddPlayer")}
            </Button>
          </div>
        </CardHeader>

        <CardContent>
          <div
            ref={gridRef}
            style={{ maxHeight: `${gridHeight}px` }}
            className="relative grid grid-cols-[repeat(auto-fill,minmax(min(100%,240px),1fr))] content-start gap-[10px] overflow-x-hidden overflow-y-auto pr-0.5"
          >
            {sourceSortable.displayItems.map((source, idx) => {
              const offsetLabel = formatPlayerOffset(getPlayerOffset(settings, source));
              const isDragging = sourceSortable.activeId === source.id;
              const extensions = findPlayerExtensionProfile(playerExtensionProfiles, source);
              return (
                <article
                  key={source.id}
                  ref={sourceSortable.setItemRef(source.id)}
                  data-player-card={source.id}
                  data-dragging={isDragging ? "true" : undefined}
                  className={cn(
                    "grid min-h-[82px] min-w-0 grid-cols-[minmax(0,1fr)_auto] items-center gap-[10px] rounded-[var(--radius-sm)] border p-3 transition-[border-color,background-color,box-shadow,opacity] duration-150 select-none",
                    isDragging
                      ? "border-dashed border-ring/60 bg-accent/35 opacity-35"
                      : source.enabled
                        ? "border-input bg-accent"
                        : "border-border bg-background hover:border-input hover:bg-accent"
                  )}
                >
                  <button
                    type="button"
                    onPointerDown={(e) => sourceSortable.handlePointerDown(source.id, e)}
                    onKeyDown={(e) => {
                      if (
                        !e.altKey ||
                        !["ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight"].includes(e.key)
                      ) {
                        return;
                      }
                      e.preventDefault();
                      const delta = e.key === "ArrowUp" || e.key === "ArrowLeft" ? -1 : 1;
                      sourceSortable.reorderByIndex(idx, idx + delta);
                    }}
                    aria-label={`${t("UI_Drag")} ${source.name} ${t("UI_ToChangePriorityDuringSimultaneousPlayback")}`}
                    aria-keyshortcuts="Alt+ArrowUp Alt+ArrowDown Alt+ArrowLeft Alt+ArrowRight"
                    title={t("UI_DragToChangePlayerPriorityOrPressAltArrow")}
                    className="grid min-w-0 cursor-grab touch-none grid-cols-[36px_minmax(0,1fr)] items-center gap-[10px] bg-transparent p-0 text-left outline-none focus-visible:rounded focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-ring active:cursor-grabbing"
                  >
                    <span className="grid size-9 shrink-0 place-items-center rounded-[10px] border border-input bg-secondary">
                      <PlayerIconGlyph
                        icon={source.icon}
                        presetIconId={source.presetIconId}
                        presetIconColor={source.presetIconColor}
                        className="size-6 rounded-[5px]"
                      />
                    </span>
                    <span className="grid min-w-0 gap-[3px]">
                      <span className="flex min-w-0 flex-wrap items-center gap-1.5">
                        <strong className="break-words text-[12px] font-semibold text-foreground">
                          {source.name}
                        </strong>
                        {extensions ? (() => {
                          const isFloating = settings?.useFloatingWindow === true;
                          const extensionsEnabledInMode = isFloating
                            ? settings?.showFloatingPlayerExtensions !== false &&
                              settings?.enableFloatingControlPanel !== false
                            : settings?.showPlayerExtensions !== false &&
                              settings?.enableControlPanel !== false;
                          return (
                            <span
                              data-player-extensions-badge=""
                              title={
                                extensionsEnabledInMode
                                  ? t("UI_PlayerExtensionsEnabledInPanel")
                                  : t("UI_PlayerExtensionsGlobalSetting")
                              }
                              className={cn(
                                "inline-flex shrink-0 items-center rounded-full border px-1.5 py-0.5 text-[11px] leading-none font-medium",
                                extensionsEnabledInMode &&
                                  extensions.capabilities.some(({ settingKey }) => !settingKey || settings?.[settingKey] !== false)
                                  ? "border-input bg-background/80 text-foreground"
                                  : "border-border bg-secondary/75 text-muted-foreground"
                              )}
                            >
                              {t("UI_PlayerExtensionsSupported")}
                            </span>
                          );
                        })() : null}
                      </span>
                      <small className="break-words ui-status text-subtle">
                        {source.enabled ? t("UI_Enabled") : t("UI_Disabled")} · {offsetLabel}
                      </small>
                    </span>
                  </button>

                  <button
                    type="button"
                    onClick={() => openPlayerSettings(source.id)}
                    aria-label={`${t("UI_Open")} ${source.name} ${t("UI_Settings")}`}
                    className="group/gear grid size-8 shrink-0 place-items-center rounded-[7px] text-muted-foreground transition-colors hover:bg-surface-hover hover:text-foreground outline-none focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-ring"
                  >
                    <Settings className="size-[17px] stroke-[1.7] transition-transform duration-200 group-hover/gear:rotate-45" />
                  </button>
                </article>
              );
            })}
          </div>
          <span className="sr-only" aria-live="polite">
            {orderAnnouncement}
          </span>
        </CardContent>

        {playersBelow > 0 && (
          <span className="pointer-events-none absolute bottom-0.5 left-1/2 -translate-x-1/2 text-[10px] leading-3 text-muted-foreground">
            {formatText("UI_MorePlayersBelow", playersBelow)}
          </span>
        )}

        {/* Bottom-right resize grip matching textarea resize handle */}
        <div
          role="separator"
          tabIndex={0}
          aria-orientation="horizontal"
          aria-valuemin={96}
          aria-valuemax={640}
          aria-valuenow={gridHeight}
          onKeyDown={(event) => {
            if (event.key === "Home") setCustomHeight(96);
            else if (event.key === "End") setCustomHeight(Math.min(640, gridRef.current?.scrollHeight ?? 640));
            else if (event.key === "Enter") handleGridResizeDoubleClick();
            else if (event.key === "ArrowDown") setCustomHeight(Math.min(640, gridHeight + 16));
            else if (event.key === "ArrowUp") setCustomHeight(Math.max(96, gridHeight - 16));
            else return;
            event.preventDefault();
          }}
          aria-label={t("UI_Players")}
          onPointerDown={handleGridResizePointerDown}
          onPointerMove={handleGridResizePointerMove}
          onPointerUp={handleGridResizePointerUp}
          onPointerCancel={handleGridResizePointerUp}
          onDoubleClick={handleGridResizeDoubleClick}
          className="absolute right-0.5 bottom-0.5 grid size-4 cursor-ns-resize touch-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring place-items-end p-0.5 text-muted-foreground/55 transition-colors select-none hover:text-foreground"
        >
          <svg
            viewBox="0 0 12 12"
            aria-hidden="true"
            className="size-2.5"
            fill="none"
            stroke="currentColor"
            strokeWidth="1.35"
            strokeLinecap="round"
          >
            <path d="M10.5 3.5 3.5 10.5" />
            <path d="M10.5 7.5 7.5 10.5" />
          </svg>
        </div>
      </Card>

      {/* Local Lyrics Panel */}
      <Card>
        <CardHeader divided>
          <CardTitle>{t("UI_LocalLyrics")}</CardTitle>
          <CardDescription>{t("UI_PreferMatchingLyricFilesInTheSameFolderAs")}</CardDescription>
        </CardHeader>

        <CardContent className="grid p-0">
          <SettingRow>
            <div className="grid min-w-0 gap-[3px]">
              <strong className="text-[13px] font-semibold text-foreground">
                {t("UI_PreferLocalLyrics")}
              </strong>
              <small className="ui-description text-muted-foreground">
                {t("UI_SupportsLrcQrcAndKrcFiles")}
              </small>
            </div>
            <Switch
              checked={enableLocalLyrics}
              onCheckedChange={(checked) => commitSetting("enableLocalLyrics", checked)}
              aria-label={t("UI_PreferLocalLyrics")}
            />
          </SettingRow>

          <div className="grid gap-3 px-[18px] py-3.5">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <div className="grid min-w-0 gap-[3px]">
                <strong className={cn("text-[13px] font-semibold transition-opacity", !enableLocalLyrics && "opacity-65")}>
                  {t("UI_LocalMusicFolders")}
                </strong>
                <small className="ui-description text-muted-foreground">
                  {t("UI_LocalFoldersRetainedWhenOff")}
                </small>
              </div>
              <Button
                type="button"
                variant="secondary"
                size="sm"
                disabled={!enableLocalLyrics}
                onClick={() => postHostMessage({ type: "pickLocalFolder" })}
                className="h-8 gap-1.5 rounded-[var(--radius-sm)] border border-input bg-secondary px-2.5 text-[12px] font-semibold text-foreground hover:bg-surface-hover"
              >
                <FolderPlus className="size-3.5 shrink-0" />
                <span>{t("UI_AddFolder")}</span>
              </Button>
            </div>

            {localMusicFolders.length === 0 ? (
              <div className={cn(
                "rounded-[var(--radius-sm)] border border-dashed border-border px-3 py-4 text-center ui-description text-muted-foreground transition-opacity",
                !enableLocalLyrics && "opacity-80"
              )}>
                {t("UI_NoLocalFoldersAdded")}
              </div>
            ) : (
              <ul
                aria-label={t("UI_LocalMusicFolders")}
                className={cn("m-0 grid list-none gap-1.5 p-0 transition-opacity", !enableLocalLyrics && "opacity-80")}
              >
                {localMusicFolders.map((folder, idx) => (
                  <li
                    key={`${folder}-${idx}`}
                    className="flex min-h-[38px] min-w-0 items-center justify-between gap-2.5 rounded-[var(--radius-sm)] border border-border bg-background px-3 py-1.5"
                  >
                    <Folder className="size-3.5 shrink-0 text-muted-foreground" aria-hidden="true" />
                    <span
                      className="min-w-0 flex-1 truncate font-mono text-[12px] text-foreground"
                      title={folder}
                    >
                      {folder}
                    </span>
                    <button
                      type="button"
                      disabled={!enableLocalLyrics}
                      aria-label={`${t("UI_RemoveFolder")} ${folder}`}
                      onClick={() => removeLocalFolder(idx)}
                      className="grid size-6 shrink-0 place-items-center rounded-[5px] text-muted-foreground transition-colors hover:bg-destructive/12 hover:text-destructive disabled:pointer-events-none"
                    >
                      <X className="size-3.5" />
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </div>
        </CardContent>
      </Card>

      <PlayerSettingsSheet
        open={sheetOpen}
        mode={sheetMode}
        source={activeSource}
        sourceCatalog={sourceCatalog}
        onOpenChange={setSheetOpen}
      />

      {!sheetOpen && sourceSortable.overlay && activeOverlaySource
        ? createPortal(
            <div
              ref={sourceSortable.setOverlayRef}
              data-drag-overlay="player"
              aria-hidden="true"
              style={{
                position: "fixed",
                left: 0,
                top: 0,
                width: `${sourceSortable.overlay.width}px`,
                height: `${sourceSortable.overlay.height}px`,
                transform: `translate3d(${sourceSortable.overlay.left}px, ${sourceSortable.overlay.top}px, 0) scale(1.025)`,
              }}
              className="pointer-events-none z-[100] grid grid-cols-[minmax(0,1fr)_auto] items-center gap-[10px] rounded-[var(--radius-sm)] border border-ring bg-card p-3 shadow-[0_14px_34px_rgba(0,0,0,0.45)] will-change-transform"
            >
              <div className="grid min-w-0 grid-cols-[36px_minmax(0,1fr)] items-center gap-[10px]">
                <span className="grid size-9 shrink-0 place-items-center rounded-[10px] border border-input bg-secondary">
                  <PlayerIconGlyph
                    icon={activeOverlaySource.icon}
                    presetIconId={activeOverlaySource.presetIconId}
                    presetIconColor={activeOverlaySource.presetIconColor}
                    className="size-6 rounded-[5px]"
                  />
                </span>
                <span className="grid min-w-0 gap-[3px]">
                  <strong className="break-words text-[12px] font-semibold text-foreground">
                    {activeOverlaySource.name}
                  </strong>
                  <small className="break-words ui-status text-subtle">
                    {activeOverlaySource.enabled ? t("UI_Enabled") : t("UI_Disabled")} ·{" "}
                    {formatPlayerOffset(getPlayerOffset(settings, activeOverlaySource))}
                  </small>
                </span>
              </div>
              <span className="grid size-8 shrink-0 place-items-center rounded-[7px] text-muted-foreground">
                <Settings className="size-[17px] stroke-[1.7]" />
              </span>
            </div>,
            document.body
          )
        : null}
    </div>
  );
}
