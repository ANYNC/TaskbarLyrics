import { useEffect, useMemo, useRef, useState, type PointerEvent as ReactPointerEvent } from "react";
import { Settings } from "lucide-react";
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
import { Switch } from "@/components/ui/switch";
import { Textarea } from "@/components/ui/textarea";
import { useSettings } from "@/context/SettingsContext";
import { postHostMessage } from "@/lib/bridge";
import { formatText, t } from "@/lib/i18n";
import {
  buildSourceCatalog,
  formatPlayerOffset,
  getPlayerOffset,
} from "@/lib/sourceCatalog";
import { cn } from "@/lib/utils";

export function SourcesPage() {
  const {
    settings,
    commitSetting,
    updateLocalSettings,
    markApplying,
    openAddPlayerToken,
  } = useSettings();

  const sourceCatalog = useMemo(() => buildSourceCatalog(settings), [settings]);
  const [sheetOpen, setSheetOpen] = useState(false);
  const [sheetMode, setSheetMode] = useState<"edit" | "add">("edit");
  const [activeSourceId, setActiveSourceId] = useState<string | null>(null);
  const [draggedId, setDraggedId] = useState<string | null>(null);
  const [dragOverId, setDragOverId] = useState<string | null>(null);
  const [orderAnnouncement, setOrderAnnouncement] = useState("");
  const [gridHeight, setGridHeight] = useState<number>(200);
  const gridRef = useRef<HTMLDivElement | null>(null);
  const resizeStateRef = useRef<{ startY: number; startHeight: number; maxHeight: number } | null>(
    null
  );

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
    setGridHeight(next);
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
    const fullHeight = grid ? Math.min(640, Math.max(200, grid.scrollHeight + 4)) : 200;
    setGridHeight((prev) => (prev <= 204 && fullHeight > 204 ? fullHeight : 200));
  };

  const [foldersDraft, setFoldersDraft] = useState("");

  const enableLocalLyrics = Boolean(settings?.enableLocalLyrics);

  useEffect(() => {
    const folders = Array.isArray(settings?.localMusicFolders) ? settings.localMusicFolders : [];
    setFoldersDraft(folders.join("\n"));
  }, [settings?.localMusicFolders]);

  useEffect(() => {
    if (openAddPlayerToken > 0) {
      setSheetMode("add");
      setActiveSourceId(null);
      setSheetOpen(true);
    }
  }, [openAddPlayerToken]);

  const activeSource = useMemo(
    () => sourceCatalog.find((s) => s.id === activeSourceId) ?? null,
    [sourceCatalog, activeSourceId]
  );

  const enabledCount = sourceCatalog.filter((s) => s.enabled).length;

  const commitReorder = (fromId: string, toId: string) => {
    if (fromId === toId) return;
    const fromIdx = sourceCatalog.findIndex((s) => s.id === fromId);
    const toIdx = sourceCatalog.findIndex((s) => s.id === toId);
    if (fromIdx < 0 || toIdx < 0) return;

    const next = [...sourceCatalog];
    const [moved] = next.splice(fromIdx, 1);
    next.splice(toIdx, 0, moved);
    const adapters = next.map((s) => s.adapter);

    updateLocalSettings((prev) => ({
      ...prev,
      sourceRecognitionOrder: adapters,
    }));
    markApplying();
    postHostMessage({ type: "reorderSources", value: adapters });
    setOrderAnnouncement(formatText("UI_MovedToPositionOf", moved.name, toIdx + 1, next.length));
  };

  const commitFolders = (raw: string) => {
    const folders = raw
      .split(/\r?\n/)
      .map((line) => line.trim())
      .filter(Boolean);
    commitSetting("localMusicFolders", folders);
  };

  return (
    <div className="flex flex-col gap-4">
      {/* Players Panel */}
      <Card className="relative">
        <CardHeader className="flex flex-row items-start justify-between gap-[18px] border-b border-border">
          <div className="min-w-0">
            <CardTitle>{t("UI_Players")}</CardTitle>
            <CardDescription className="mt-1">
              {t("UI_DragCardsToSetPriorityWhenMultiplePlayersAre")}
            </CardDescription>
          </div>
          <div className="flex shrink-0 items-center gap-2.5">
            <span className="text-[11px] whitespace-nowrap text-subtle">
              {formatText("UI_Enabled_6", enabledCount, sourceCatalog.length)}
            </span>
            <Button
              type="button"
              variant="secondary"
              size="sm"
              className="h-7 rounded-[var(--radius-sm)] border border-input bg-secondary px-[9px] text-[11px] font-semibold text-foreground hover:bg-surface-hover"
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
            className="grid grid-cols-[repeat(auto-fill,minmax(min(100%,240px),1fr))] content-start gap-[10px] overflow-x-hidden overflow-y-auto pr-0.5"
          >
            {sourceCatalog.map((source, idx) => {
              const offsetLabel = formatPlayerOffset(getPlayerOffset(settings, source));
              return (
                <article
                  key={source.id}
                  data-player-card={source.id}
                  onDragOver={(e) => {
                    if (!draggedId) return;
                    e.preventDefault();
                    e.dataTransfer.dropEffect = "move";
                    if (draggedId !== source.id && dragOverId !== source.id) {
                      setDragOverId(source.id);
                    }
                  }}
                  onDragLeave={() => {
                    if (dragOverId === source.id) setDragOverId(null);
                  }}
                  onDrop={(e) => {
                    e.preventDefault();
                    if (draggedId) commitReorder(draggedId, source.id);
                    setDraggedId(null);
                    setDragOverId(null);
                  }}
                  className={cn(
                    "grid min-h-[82px] min-w-0 grid-cols-[minmax(0,1fr)_auto] items-center gap-[10px] rounded-[9px] border p-3 transition-[border-color,background-color,box-shadow,transform] duration-150",
                    source.enabled
                      ? "border-input bg-accent"
                      : "border-border bg-background hover:border-input hover:bg-accent",
                    draggedId === source.id && "scale-[0.98] border-ring opacity-50",
                    dragOverId === source.id && "border-primary ring-2 ring-primary/35"
                  )}
                >
                  <button
                    type="button"
                    draggable
                    onDragStart={(e) => {
                      setDraggedId(source.id);
                      e.dataTransfer.effectAllowed = "move";
                      e.dataTransfer.setData("text/plain", source.id);
                    }}
                    onDragEnd={() => {
                      setDraggedId(null);
                      setDragOverId(null);
                    }}
                    onKeyDown={(e) => {
                      if (
                        !e.altKey ||
                        !["ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight"].includes(e.key)
                      ) {
                        return;
                      }
                      e.preventDefault();
                      const delta = e.key === "ArrowUp" || e.key === "ArrowLeft" ? -1 : 1;
                      const targetIdx = idx + delta;
                      if (targetIdx < 0 || targetIdx >= sourceCatalog.length) return;
                      commitReorder(source.id, sourceCatalog[targetIdx].id);
                    }}
                    aria-label={`${t("UI_Drag")} ${source.name} ${t("UI_ToChangePriorityDuringSimultaneousPlayback")}`}
                    aria-keyshortcuts="Alt+ArrowUp Alt+ArrowDown Alt+ArrowLeft Alt+ArrowRight"
                    title={t("UI_DragToChangePlayerPriorityOrPressAltArrow")}
                    className="grid min-w-0 cursor-grab grid-cols-[36px_minmax(0,1fr)] items-center gap-[10px] bg-transparent p-0 text-left outline-none focus-visible:rounded focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-ring active:cursor-grabbing"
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
                      <strong className="break-words text-[12px] font-semibold text-foreground">
                        {source.name}
                      </strong>
                      <small className="break-words text-[11px] text-subtle">
                        {source.enabled ? t("UI_Enabled") : t("UI_Disabled")} · {offsetLabel}
                      </small>
                    </span>
                  </button>

                  <button
                    type="button"
                    onClick={() => {
                      setSheetMode("edit");
                      setActiveSourceId(source.id);
                      setSheetOpen(true);
                    }}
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

        {/* Bottom-right resize grip matching textarea resize handle */}
        <div
          role="separator"
          aria-orientation="horizontal"
          aria-label={t("UI_Players")}
          onPointerDown={handleGridResizePointerDown}
          onPointerMove={handleGridResizePointerMove}
          onPointerUp={handleGridResizePointerUp}
          onPointerCancel={handleGridResizePointerUp}
          onDoubleClick={handleGridResizeDoubleClick}
          className="absolute right-0.5 bottom-0.5 grid size-4 cursor-ns-resize touch-none place-items-end p-0.5 text-muted-foreground/55 transition-colors select-none hover:text-foreground"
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
        <CardHeader className="border-b border-border">
          <CardTitle>{t("UI_LocalLyrics")}</CardTitle>
          <CardDescription>{t("UI_PreferMatchingLyricFilesInTheSameFolderAs")}</CardDescription>
        </CardHeader>

        <CardContent className="grid p-0">
          <div className="grid min-h-[58px] grid-cols-[minmax(0,1fr)_auto] items-center gap-6 border-b border-border px-[18px] py-2.5">
            <div className="grid min-w-0 gap-[3px]">
              <strong className="text-[13px] font-semibold text-foreground">
                {t("UI_PreferLocalLyrics")}
              </strong>
              <small className="text-[11px] leading-[1.45] text-muted-foreground">
                {t("UI_SupportsLrcQrcAndKrcFiles")}
              </small>
            </div>
            <Switch
              checked={enableLocalLyrics}
              onCheckedChange={(checked) => commitSetting("enableLocalLyrics", checked)}
              aria-label={t("UI_PreferLocalLyrics")}
            />
          </div>

          <div
            className={cn(
              "mt-0.5 mb-1.5 ml-6 grid min-h-[54px] grid-cols-1 items-center gap-6 py-[9px] pr-[18px] transition-opacity md:grid-cols-[minmax(0,1fr)_minmax(180px,300px)]",
              !enableLocalLyrics && "opacity-[0.46]"
            )}
          >
            <div className="grid min-w-0 gap-[3px]">
              <strong className="text-[13px] font-semibold text-foreground">
                {t("UI_LocalMusicFolders")}
              </strong>
              <small className="text-[11px] leading-[1.45] text-muted-foreground">
                {t("UI_OneFolderPerLineFoldersAreRetainedWhenThe")}
              </small>
            </div>
            <div className="grid min-w-0 grid-cols-[minmax(0,1fr)_auto] items-stretch gap-2">
              <Textarea
                rows={3}
                disabled={!enableLocalLyrics}
                value={foldersDraft}
                onChange={(e) => setFoldersDraft(e.target.value)}
                onBlur={() => commitFolders(foldersDraft)}
                aria-label={t("UI_LocalMusicFolders")}
                className="min-h-[66px] resize-y rounded-lg border border-input bg-secondary px-2.5 py-2 text-[12px] leading-[1.5] text-foreground shadow-none"
              />
              <Button
                type="button"
                variant="secondary"
                disabled={!enableLocalLyrics}
                onClick={() => postHostMessage({ type: "pickLocalFolder" })}
                className="h-auto min-h-[34px] rounded-[var(--radius-sm)] border border-input bg-secondary px-3 text-[12px] font-semibold text-foreground hover:bg-surface-hover"
              >
                {t("UI_Browse")}
              </Button>
            </div>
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
    </div>
  );
}
