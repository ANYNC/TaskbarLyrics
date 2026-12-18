import {
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
  type PointerEvent as ReactPointerEvent,
  type ReactNode,
} from "react";
import {
  Code2,
  Info,
  Keyboard,
  ListMusic,
  Minus,
  Monitor,
  MoreHorizontal,
  Music2,
  Play,
  ScanSearch,
  Settings,
  SlidersHorizontal,
  Square,
  X,
} from "lucide-react";
import { AppLogo } from "@/components/AppLogo";
import { Button } from "@/components/ui/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { useSettings } from "@/context/SettingsContext";
import { postHostMessage } from "@/lib/bridge";
import { formatText, t } from "@/lib/i18n";
import type { PageId } from "@/lib/types";
import { cn } from "@/lib/utils";

interface NavItemConfig {
  id: PageId;
  labelKey: string;
  subtitleKey: string;
  icon: typeof Music2;
}

export const NAV_ITEMS: readonly NavItemConfig[] = [
  {
    id: "gettingStarted",
    labelKey: "UI_GetStarted",
    subtitleKey: "UI_CheckPlayerRequirementsBeforeDisplayingLyrics",
    icon: Play,
  },
  {
    id: "sources",
    labelKey: "UI_Sources",
    subtitleKey: "UI_ChooseMusicPlayersToMonitorAndConfigureTheirLyric",
    icon: ListMusic,
  },
  {
    id: "lyrics",
    labelKey: "UI_Lyrics",
    subtitleKey: "UI_ManageLyricDisplayTranslationAndSpectrumBehavior",
    icon: Music2,
  },
  {
    id: "displayArea",
    labelKey: "UI_DisplayAppearance",
    subtitleKey: "UI_AdjustLyricSizeTextAppearanceAndPositionWithLive",
    icon: Monitor,
  },
  {
    id: "general",
    labelKey: "UI_General",
    subtitleKey: "UI_ManageStartupBehaviorAndInterfaceTheme",
    icon: Settings,
  },
  {
    id: "shortcuts",
    labelKey: "UI_Shortcuts",
    subtitleKey: "UI_SetGlobalShortcutsForPlaybackControlsAndLyricDisplay",
    icon: Keyboard,
  },
  {
    id: "trackOffsets",
    labelKey: "UI_TrackOffsets",
    subtitleKey: "UI_AdjustCurrentTrackSynchronizationAndManageOffsetsSavedPer",
    icon: SlidersHorizontal,
  },
  {
    id: "advanced",
    labelKey: "UI_Advanced",
    subtitleKey: "UI_ManageLyricHintsDiagnosticToolsAndCachedData",
    icon: Code2,
  },
  {
    id: "lyricDiagnostics",
    labelKey: "UI_LyricMatching",
    subtitleKey: "UI_FindLyricCandidatesForTheCurrentSMTCTrackCompare",
    icon: ScanSearch,
  },
  {
    id: "about",
    labelKey: "UI_About",
    subtitleKey: "UI_ViewVersionLicenseAndProjectTechnologyInformation",
    icon: Info,
  },
];

const COMPACT_SIDEBAR_QUERY = "(width < 640px)";
const SIDEBAR_WIDTH_EXPANDED = 220;
const SIDEBAR_WIDTH_COLLAPSED = 64;
const SIDEBAR_DRAG_THRESHOLD = 4;
const SIDEBAR_SNAP_OFFSET = 56;
const SIDEBAR_LABEL_FADE_START = 96;
const SIDEBAR_LABEL_FADE_END = 184;

const RESIZE_HANDLES = [
  { dir: "top", className: "top-0 left-3 right-3 h-1.5 cursor-ns-resize" },
  { dir: "right", className: "top-3 right-0 bottom-3 w-1.5 cursor-ew-resize" },
  { dir: "bottom", className: "right-3 bottom-0 left-3 h-1.5 cursor-ns-resize" },
  { dir: "left", className: "top-3 bottom-3 left-0 w-1.5 cursor-ew-resize" },
  { dir: "topLeft", className: "top-0 left-0 size-3 cursor-nwse-resize" },
  { dir: "topRight", className: "top-0 right-0 size-3 cursor-nesw-resize" },
  { dir: "bottomRight", className: "right-0 bottom-0 size-3 cursor-nwse-resize" },
  { dir: "bottomLeft", className: "bottom-0 left-0 size-3 cursor-nesw-resize" },
] as const;

export function AppShell({ children }: { children: ReactNode }) {
  const {
    activePage,
    setActivePage,
    windowMaximized,
    saveStatus,
    updateStatus,
    toastMessage,
  } = useSettings();
  const [compact, setCompact] = useState(() => window.matchMedia(COMPACT_SIDEBAR_QUERY).matches);
  const [wideCollapsed, setWideCollapsed] = useState(false);
  const [compactCollapsed, setCompactCollapsed] = useState(true);
  const sidebarCollapsed = compact ? compactCollapsed : wideCollapsed;
  const setSidebarCollapsed = compact ? setCompactCollapsed : setWideCollapsed;
  const [isDraggingSidebar, setIsDraggingSidebar] = useState(false);
  const [sidebarTooltip, setSidebarTooltip] = useState<PageId | null>(null);

  const asideRef = useRef<HTMLElement | null>(null);
  const scrollContainerRef = useRef<HTMLDivElement | null>(null);
  const pageMotionRef = useRef<HTMLDivElement | null>(null);
  const prevPageIndexRef = useRef<number | null>(null);
  const navContainerRef = useRef<HTMLElement | null>(null);
  const navItemRefs = useRef<Record<string, HTMLButtonElement | null>>({});
  const navIndicatorAnimatedRef = useRef(false);
  const suppressNextRailClickRef = useRef(false);
  const activeDragCleanupRef = useRef<(() => void) | null>(null);
  const [navIndicator, setNavIndicator] = useState<{ top: number; height: number; ready: boolean }>({
    top: 0,
    height: 40,
    ready: false,
  });

  const currentPageIndex = Math.max(
    0,
    NAV_ITEMS.findIndex((item) => item.id === activePage)
  );

  // Measure sliding sidebar active indicator
  useLayoutEffect(() => {
    const activeBtn = navItemRefs.current[activePage];
    if (!activeBtn) return;
    const top = activeBtn.offsetTop;
    const height = activeBtn.offsetHeight;
    if (height <= 0) return;
    setNavIndicator({ top, height, ready: true });
    if (!navIndicatorAnimatedRef.current) {
      const id = requestAnimationFrame(() => {
        navIndicatorAnimatedRef.current = true;
      });
      return () => cancelAnimationFrame(id);
    }
  }, [activePage]);

  // Directional slide + fade page transition via WAAPI (matches native desktop motion)
  useEffect(() => {
    const prevIdx = prevPageIndexRef.current;
    prevPageIndexRef.current = currentPageIndex;
    if (scrollContainerRef.current) {
      scrollContainerRef.current.scrollTop = 0;
    }
    if (prevIdx === null || prevIdx === currentPageIndex) return;
    const node = pageMotionRef.current;
    const reduced = window.matchMedia?.("(prefers-reduced-motion: reduce)")?.matches ?? false;
    if (!node || reduced || typeof node.animate !== "function") return;
    const dir = currentPageIndex > prevIdx ? 1 : -1;
    const anim = node.animate(
      [
        { opacity: 0, transform: `translateY(${dir * 10}px)` },
        { opacity: 1, transform: "translateY(0)" },
      ],
      { duration: 190, easing: "cubic-bezier(0.22, 1, 0.36, 1)" }
    );
    return () => anim.cancel();
  }, [currentPageIndex]);

  useEffect(() => {
    const query = window.matchMedia(COMPACT_SIDEBAR_QUERY);
    const syncLayout = () => {
      activeDragCleanupRef.current?.();
      setSidebarTooltip(null);
      setCompactCollapsed(true);
      setCompact(query.matches);
    };
    query.addEventListener("change", syncLayout);
    return () => {
      query.removeEventListener("change", syncLayout);
      activeDragCleanupRef.current?.();
    };
  }, []);

  useEffect(() => {
    if (!compact || compactCollapsed) return;

    const dismissOutside = (event: Event) => {
      if (event.target instanceof Node && !asideRef.current?.contains(event.target)) {
        setCompactCollapsed(true);
      }
    };
    const dismissOnEscape = (event: KeyboardEvent) => {
      if (event.key !== "Escape" || event.defaultPrevented) return;
      event.preventDefault();
      activeDragCleanupRef.current?.();
      setCompactCollapsed(true);
      asideRef.current?.querySelector<HTMLButtonElement>("[data-sidebar-rail]")?.focus({ preventScroll: true });
    };

    document.addEventListener("pointerdown", dismissOutside, true);
    document.addEventListener("focusin", dismissOutside);
    document.addEventListener("keydown", dismissOnEscape);
    return () => {
      document.removeEventListener("pointerdown", dismissOutside, true);
      document.removeEventListener("focusin", dismissOutside);
      document.removeEventListener("keydown", dismissOnEscape);
    };
  }, [compact, compactCollapsed]);

  const showAboutUpdateDot = updateStatus.hasUpdate && !updateStatus.noticeIgnored;
  const showUpdateNotice =
    activePage !== "about" &&
    updateStatus.state === "available" &&
    Boolean(updateStatus.version) &&
    updateStatus.hasUpdate &&
    !updateStatus.noticeDismissed &&
    !updateStatus.noticeIgnored;

  const currentMeta = NAV_ITEMS.find((item) => item.id === activePage) ?? NAV_ITEMS[1];

  const changeSidebarTooltip = (item: PageId, open: boolean) => {
    if (!sidebarCollapsed || isDraggingSidebar) return;
    setSidebarTooltip((current) => (open ? item : current === item ? null : current));
  };

  const toggleSidebar = () => {
    setSidebarTooltip(null);
    setSidebarCollapsed((previous) => !previous);
  };

  const clearSidebarDragStyles = (aside: HTMLElement | null) => {
    if (!aside) return;
    aside.style.removeProperty("--sidebar-drag-width");
    aside.style.removeProperty("--sidebar-drag-label-opacity");
    aside.style.removeProperty("--sidebar-drag-label-shift");
  };

  const applySidebarDragStyles = (aside: HTMLElement | null, width: number) => {
    if (!aside) return;
    const progress = Math.max(
      0,
      Math.min(1, (width - SIDEBAR_LABEL_FADE_START) / (SIDEBAR_LABEL_FADE_END - SIDEBAR_LABEL_FADE_START))
    );
    aside.style.setProperty("--sidebar-drag-width", `${width}px`);
    aside.style.setProperty("--sidebar-drag-label-opacity", progress.toFixed(3));
    aside.style.setProperty("--sidebar-drag-label-shift", `${(-4 * (1 - progress)).toFixed(2)}px`);
  };

  const handleRailPointerDown = (event: ReactPointerEvent<HTMLButtonElement>) => {
    if (event.button !== 0) return;
    activeDragCleanupRef.current?.();

    const startX = event.clientX;
    const startCollapsed = sidebarCollapsed;
    const startWidth = startCollapsed ? SIDEBAR_WIDTH_COLLAPSED : SIDEBAR_WIDTH_EXPANDED;
    const pointerId = event.pointerId;
    const railEl = event.currentTarget;
    let currentWidth = startWidth;
    let moved = false;
    let resetClickTimer: number | null = null;
    const previousBodyCursor = document.body.style.cursor;

    const cleanupListeners = () => {
      window.removeEventListener("pointermove", onPointerMove);
      window.removeEventListener("pointerup", onPointerEnd);
      window.removeEventListener("pointercancel", onPointerEnd);
      if (typeof railEl.releasePointerCapture === "function") {
        try {
          if (railEl.hasPointerCapture?.(pointerId)) {
            railEl.releasePointerCapture(pointerId);
          }
        } catch {
          // Ignore release errors when pointer capture was not active.
        }
      }
      document.body.style.cursor = previousBodyCursor;
      activeDragCleanupRef.current = null;
    };

    const onPointerMove = (moveEvent: PointerEvent) => {
      if (moveEvent.pointerId !== pointerId) return;
      const deltaX = moveEvent.clientX - startX;
      if (!moved) {
        if (Math.abs(deltaX) < SIDEBAR_DRAG_THRESHOLD) return;
        moved = true;
        setSidebarTooltip(null);
        setIsDraggingSidebar(true);
        document.body.style.cursor = "ew-resize";
        if (asideRef.current) {
          asideRef.current.dataset.dragging = "true";
        }
        if (typeof railEl.setPointerCapture === "function") {
          try {
            railEl.setPointerCapture(pointerId);
          } catch {
            // Ignore environments where pointer capture is unavailable (e.g. jsdom).
          }
        }
      }

      currentWidth = Math.max(
        SIDEBAR_WIDTH_COLLAPSED,
        Math.min(SIDEBAR_WIDTH_EXPANDED, startWidth + deltaX)
      );
      applySidebarDragStyles(asideRef.current, currentWidth);
    };

    const onPointerEnd = (endEvent: PointerEvent) => {
      if (endEvent.pointerId !== pointerId) return;
      cleanupListeners();

      if (!moved) return;

      suppressNextRailClickRef.current = true;
      resetClickTimer = window.setTimeout(() => {
        suppressNextRailClickRef.current = false;
      }, 0);

      const shouldCollapse = startCollapsed
        ? currentWidth < SIDEBAR_WIDTH_COLLAPSED + SIDEBAR_SNAP_OFFSET
        : currentWidth <= SIDEBAR_WIDTH_EXPANDED - SIDEBAR_SNAP_OFFSET;

      const aside = asideRef.current;
      if (aside) {
        // Re-enable CSS transition at the released width before clearing the drag override
        // so the sidebar eases smoothly from the pointer release position to the target snap width.
        delete aside.dataset.dragging;
        void aside.offsetWidth;
        clearSidebarDragStyles(aside);
      }

      setIsDraggingSidebar(false);
      setSidebarCollapsed(shouldCollapse);
    };

    activeDragCleanupRef.current = () => {
      cleanupListeners();
      if (resetClickTimer !== null) {
        window.clearTimeout(resetClickTimer);
      }
      if (asideRef.current) {
        delete asideRef.current.dataset.dragging;
        clearSidebarDragStyles(asideRef.current);
      }
      setIsDraggingSidebar(false);
    };

    window.addEventListener("pointermove", onPointerMove);
    window.addEventListener("pointerup", onPointerEnd);
    window.addEventListener("pointercancel", onPointerEnd);
  };

  const handleRailClick = () => {
    if (suppressNextRailClickRef.current) {
      suppressNextRailClickRef.current = false;
      return;
    }
    toggleSidebar();
  };

  const handleDragPointerDown = (event: ReactPointerEvent<HTMLElement>) => {
    if (event.button !== 0) return;
    const target = event.target as HTMLElement | null;
    if (target?.closest("button, input, select, textarea, a, [role='button']")) return;
    postHostMessage({ type: "windowDrag" });
  };

  const handleResizePointerDown = (dir: string) => (event: ReactPointerEvent<HTMLDivElement>) => {
    if (event.button !== 0) return;
    event.preventDefault();
    event.stopPropagation();
    postHostMessage({ type: "windowResizeStart", value: dir });
  };

  const saveLabel =
    saveStatus === "applying"
      ? t("UI_Applying")
      : saveStatus === "error"
        ? t("UI_SettingsAppliedButCouldNotBeSavedTheyMay")
        : t("UI_ChangesAppliedImmediately");

  return (
    <div className="settings-shell relative flex h-full w-full overflow-hidden bg-background text-foreground">
      {/* Native window resize edges */}
      {!windowMaximized && (
        <div className="pointer-events-none fixed inset-0 z-50" aria-hidden="true">
          {RESIZE_HANDLES.map(({ dir, className }) => (
            <div
              key={dir}
              data-window-resize={dir}
              onPointerDown={handleResizePointerDown(dir)}
              className={cn("pointer-events-auto fixed", className)}
            />
          ))}
        </div>
      )}

      {/* Fixed top-right native caption controls (matches legacy .caption-controls) */}
      <div
        role="group"
        aria-label={t("UI_WindowControls")}
        className="fixed top-0 right-0 z-40 flex h-10 items-center"
      >
        <button
          type="button"
          data-window-action="minimize"
          aria-label={t("UI_Minimize")}
          onClick={() => postHostMessage({ type: "windowMinimize" })}
          className="grid h-10 w-[46px] place-items-center text-muted-foreground transition-colors hover:bg-surface-hover hover:text-foreground"
        >
          <Minus className="size-3.5" />
        </button>
        <button
          type="button"
          data-window-action="maximize"
          aria-label={t("UI_Maximize")}
          onClick={() => postHostMessage({ type: "windowMaximize" })}
          className="grid h-10 w-[46px] place-items-center text-muted-foreground transition-colors hover:bg-surface-hover hover:text-foreground"
        >
          {windowMaximized ? (
            <svg viewBox="0 0 12 12" className="size-3" fill="none" stroke="currentColor" strokeWidth="1.2">
              <path d="M4.5 2.5h5v5" />
              <rect x="2.5" y="4.5" width="5" height="5" rx="0.8" />
            </svg>
          ) : (
            <Square className="size-3" />
          )}
        </button>
        <button
          type="button"
          data-window-action="close"
          aria-label={t("UI_Close")}
          onClick={() => postHostMessage({ type: "windowClose" })}
          className="grid h-10 w-[46px] place-items-center text-muted-foreground transition-colors hover:bg-destructive hover:text-white"
        >
          <X className="size-3.5" />
        </button>
      </div>

      <aside
        ref={asideRef}
        aria-label={t("UI_SettingsNavigation")}
        data-compact={compact}
        data-collapsed={sidebarCollapsed}
        className="settings-sidebar relative h-full shrink-0 bg-sidebar text-sidebar-foreground"
      >
        <div className="flex h-full w-full flex-col gap-[18px] overflow-x-clip px-3 pt-[18px] pb-3">
          <div
            data-caption-drag
            onPointerDown={handleDragPointerDown}
            className="flex h-[42px] shrink-0 items-center gap-[11px] overflow-hidden pr-2 pl-1"
          >
            <AppLogo className="size-8" />
            <div
              aria-hidden={sidebarCollapsed}
              className="settings-sidebar-label w-[144px] shrink-0 leading-tight"
            >
              <div className="truncate text-[13px] font-bold">TaskbarLyrics</div>
              <div className="truncate ui-caption text-subtle">{t("UI_DesktopLyrics")}</div>
            </div>
          </div>

          <nav
            id="settingsSidebarNav"
            ref={navContainerRef}
            className="relative -m-1 flex-1 space-y-[3px] overflow-x-hidden overflow-y-auto p-1"
          >
            {navIndicator.ready && (
              <span
                aria-hidden="true"
                style={{
                  height: `${navIndicator.height}px`,
                  transform: `translateY(${navIndicator.top - 4}px)`,
                }}
                className={cn(
                  "pointer-events-none absolute right-1 left-1 rounded-[var(--radius-sm)] border border-border bg-accent",
                  navIndicatorAnimatedRef.current &&
                    "transition-[transform,height] duration-200 ease-[cubic-bezier(0.22,1,0.36,1)]"
                )}
              />
            )}
            {NAV_ITEMS.map((item) => {
              const Icon = item.icon;
              const active = activePage === item.id;
              const hasUpdateDot = item.id === "about" && showAboutUpdateDot;
              const label = t(hasUpdateDot ? "UI_AboutUpdateAvailable" : item.labelKey);

              return (
                <Tooltip
                  key={item.id}
                  delayDuration={180}
                  open={sidebarCollapsed && !isDraggingSidebar && sidebarTooltip === item.id}
                  onOpenChange={(open) => changeSidebarTooltip(item.id, open)}
                >
                  <TooltipTrigger asChild>
                    <button
                      ref={(el) => {
                        navItemRefs.current[item.id] = el;
                      }}
                      type="button"
                      data-nav={item.id}
                      aria-label={label}
                      aria-current={active ? "page" : undefined}
                      onClick={() => {
                        setActivePage(item.id);
                        if (compact) setCompactCollapsed(true);
                      }}
                      className={cn(
                        "relative z-10 flex h-10 w-full items-center gap-2.5 overflow-hidden rounded-[var(--radius-sm)] border border-transparent pr-2.5 pl-[11px] text-[13px] font-semibold transition-colors outline-none focus-visible:ring-2 focus-visible:ring-ring",
                        active
                          ? cn("text-accent-foreground", !navIndicator.ready && "border-border bg-accent")
                          : "bg-transparent text-muted-foreground hover:bg-nav-hover hover:text-foreground"
                      )}
                    >
                      <Icon aria-hidden="true" className="size-4 shrink-0 stroke-[1.7]" />
                      <span
                        aria-hidden="true"
                        className={cn(
                          "settings-sidebar-label shrink-0 truncate text-left",
                          hasUpdateDot ? "w-[132px]" : "w-[144px]"
                        )}
                      >
                        {t(item.labelKey)}
                      </span>
                      {hasUpdateDot && (
                        <span
                          aria-hidden="true"
                          className="settings-sidebar-update-dot absolute top-1/2 right-[11px] size-1.5 rounded-full bg-red-600 ring-2 ring-sidebar"
                        />
                      )}
                    </button>
                  </TooltipTrigger>
                  <TooltipContent side="right" sideOffset={8}>
                    {label}
                  </TooltipContent>
                </Tooltip>
              );
            })}
          </nav>
        </div>

        <button
          id="sidebarToggle"
          type="button"
          data-sidebar-rail=""
          aria-label={sidebarCollapsed ? t("UI_ExpandSidebar") : t("UI_CollapseSidebar")}
          aria-expanded={!sidebarCollapsed}
          aria-controls="settingsSidebarNav"
          onPointerDown={handleRailPointerDown}
          onClick={handleRailClick}
          className={cn(
            "settings-sidebar-rail group/rail absolute inset-y-0 -right-[5px] z-20 flex w-[10px] items-center justify-center bg-transparent p-0 outline-none",
            isDraggingSidebar
              ? "cursor-ew-resize"
              : sidebarCollapsed
                ? "cursor-e-resize"
                : "cursor-w-resize"
          )}
        >
          <span
            aria-hidden="true"
            className={cn(
              "pointer-events-none absolute inset-y-0 left-1/2 w-px -translate-x-1/2 bg-border transition-[width,background-color] duration-150",
              "group-hover/rail:w-[2px] group-hover/rail:bg-foreground/30",
              "group-focus-visible/rail:w-[2px] group-focus-visible/rail:bg-ring",
              isDraggingSidebar && "w-[2px] bg-foreground/45"
            )}
          />
          <span
            aria-hidden="true"
            className={cn(
              "pointer-events-none relative h-8 w-[3px] rounded-full bg-muted-foreground/65 opacity-0 transition-opacity duration-150",
              "group-hover/rail:opacity-100 group-focus-visible/rail:opacity-100",
              isDraggingSidebar && "bg-foreground/75 opacity-100"
            )}
          />
        </button>
      </aside>

      {/* Main workspace */}
      <main className="@container/workspace flex min-w-0 flex-1 flex-col overflow-hidden">
        <header
          data-caption-drag
          onPointerDown={handleDragPointerDown}
          className="grid min-h-[72px] shrink-0 grid-cols-[minmax(0,1fr)_auto] items-end gap-x-6 gap-y-1 @max-[600px]/workspace:grid-cols-1 border-b border-border bg-background px-7 pt-[18px] pb-[14px]"
        >
          <div key={activePage} className="contents">
            <h1
              id="pageTitle"
              className="col-span-full m-0 pr-32 text-[24px] animate-in fade-in-0 duration-150 leading-[1.25] font-bold tracking-[-0.3px]"
            >
              {t(currentMeta.labelKey)}
            </h1>
            <p id="pageSubtitle" className="m-0 text-[12px] animate-in fade-in-0 duration-150 text-muted-foreground">
              {t(currentMeta.subtitleKey)}
            </p>
          </div>

          <div className={cn("flex items-center pb-0.5", saveStatus === "error" && "col-span-full")}>
            <span
              id="saveState"
              data-state={saveStatus}
              aria-live="polite"
              className={cn(
                "inline-flex items-center gap-1.5 ui-status",
                saveStatus === "error" ? "text-destructive" : "text-subtle"
              )}
            >
              <span
                aria-hidden="true"
                className={cn(
                  "size-1.5 rounded-full",
                  saveStatus === "error"
                    ? "bg-destructive shadow-[0_0_0_3px_color-mix(in_oklch,var(--destructive)_12%,transparent)]"
                    : saveStatus === "applying"
                      ? "bg-muted-foreground"
                      : "bg-success shadow-[0_0_0_3px_rgba(118,213,163,0.08)]"
                )}
              />
              <span>{saveLabel}</span>
            </span>
          </div>
        </header>

        {showUpdateNotice && (
          <section
            id="updateNotice"
            aria-labelledby="updateNoticeTitle"
            className="mx-7 mt-3 flex shrink-0 flex-wrap items-center justify-between gap-3 rounded-[var(--radius)] border border-border bg-card px-3.5 py-2.5 animate-in fade-in-0 slide-in-from-top-1 duration-200"
          >
            <div className="min-w-0 space-y-0.5">
              <strong
                id="updateNoticeTitle"
                role="status"
                aria-live="polite"
                className="block text-[13px] font-semibold text-foreground"
              >
                {formatText("UI_NewVersionAvailable", updateStatus.version)}
              </strong>
              {updateStatus.canDownload && (
                <p className="m-0 ui-description text-muted-foreground">
                  {t("Update_NoticeRestartHint")}
                </p>
              )}
            </div>
            <div className="flex flex-wrap items-center gap-1.5">
              <Button
                type="button"
                size="compact"
                variant="ghost"
                onClick={() => setActivePage("about", { updateVersion: updateStatus.version })}
              >
                {t("Update_ViewNotes")}
              </Button>
              <Button
                id="updateNoticePrimary"
                type="button"
                size="compact"
                className="px-2.5 text-xs"
                onClick={() => {
                  if (updateStatus.canDownload) {
                    setActivePage("about");
                    postHostMessage({ type: "downloadUpdate", value: updateStatus.version });
                  } else if (updateStatus.url) {
                    postHostMessage({ type: "openExternalLink", value: updateStatus.url });
                  }
                }}
              >
                {t(updateStatus.canDownload ? "Update_Download" : "UI_OpenReleasePage")}
              </Button>
              <DropdownMenu>
                <DropdownMenuTrigger asChild>
                  <Button
                    type="button"
                    variant="ghost"
                    size="icon"
                    className="size-7 text-muted-foreground"
                    aria-label={t("Update_NoticeActions")}
                  >
                    <MoreHorizontal className="size-4" />
                  </Button>
                </DropdownMenuTrigger>
                <DropdownMenuContent align="end">
                  <DropdownMenuItem
                    onClick={() =>
                      postHostMessage({ type: "ignoreUpdateVersion", value: updateStatus.version })
                    }
                  >
                    {t("Update_IgnoreVersion")}
                  </DropdownMenuItem>
                </DropdownMenuContent>
              </DropdownMenu>
              <Button
                type="button"
                variant="ghost"
                size="icon"
                className="size-7 text-muted-foreground"
                aria-label={t("Update_DismissNotice")}
                onClick={() =>
                  postHostMessage({ type: "dismissUpdateNotice", value: updateStatus.version })
                }
              >
                <X className="size-3.5" />
              </Button>
            </div>
          </section>
        )}

        <div
          ref={scrollContainerRef}
          className="flex-1 overflow-y-auto [scrollbar-gutter:stable] px-7 pt-[22px] pb-[30px]"
        >
          <div ref={pageMotionRef} className="w-full">
            {children}
          </div>
        </div>
      </main>

      {/* Lightweight Toast */}
      {toastMessage && (
        <div
          role="status"
          aria-live="polite"
          className="fixed bottom-6 left-1/2 z-50 w-max max-w-[calc(100%-2rem)] -translate-x-1/2 [overflow-wrap:anywhere] rounded-[var(--radius)] border border-input bg-popover px-3.5 py-2 ui-feedback text-popover-foreground shadow-(--popover-shadow) animate-in fade-in-0 slide-in-from-bottom-2 duration-150"
        >
          {toastMessage}
        </div>
      )}
    </div>
  );
}
