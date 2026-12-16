import { useMemo, useRef, useState } from "react";
import { Activity, ExternalLink } from "lucide-react";
import { PlayerCompatibilityCard } from "@/components/PlayerCompatibilityCard";
import { SearchInput } from "@/components/SearchInput";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { useSettings } from "@/context/SettingsContext";
import { postHostMessage } from "@/lib/bridge";
import { formatText, t } from "@/lib/i18n";
import {
  getCompatibilityPlayers,
  getCompatibilityProfile,
  playerIconAssetUrl,
  resolveSourceProfile,
  type CompatibilityLevel,
} from "@/lib/playerCompatibility";
import { buildSourceCatalog } from "@/lib/sourceCatalog";
import { cn } from "@/lib/utils";

function supportDotClass(level: CompatibilityLevel): string {
  if (level === "supported") return "bg-success";
  if (level === "setup" || level === "limited") return "bg-warning";
  return "bg-subtle";
}

export function GettingStartedPage() {
  const { settings, setActivePage } = useSettings();
  const players = useMemo(() => getCompatibilityPlayers(), []);
  const [selectedPlayerId, setSelectedPlayerId] = useState<string>(players[0]?.id ?? "netease");
  const [search, setSearch] = useState("");
  const optionRefs = useRef<Record<string, HTMLButtonElement | null>>({});

  const sourceCatalog = useMemo(() => buildSourceCatalog(settings), [settings]);

  const normalizedQuery = search.trim().toLowerCase().replace(/\s+/g, "");
  const primaryPlayers = useMemo(
    () =>
      players.filter((p) => {
        if (p.id === "other") return false;
        if (!normalizedQuery) return true;
        const haystack = `${p.name} ${p.search ?? ""}`.toLowerCase().replace(/\s+/g, "");
        return haystack.includes(normalizedQuery);
      }),
    [players, normalizedQuery]
  );

  const otherPlayer = useMemo(() => players.find((p) => p.id === "other"), [players]);
  const visiblePlayers = useMemo(
    () => [...primaryPlayers, ...(otherPlayer ? [otherPlayer] : [])],
    [primaryPlayers, otherPlayer]
  );

  const selectedProfile = useMemo(
    () => getCompatibilityProfile(selectedPlayerId),
    [selectedPlayerId]
  );

  const matchingSource = useMemo(() => {
    if (selectedPlayerId === "other") return null;
    return (
      sourceCatalog.find(
        (source) =>
          source.id === selectedPlayerId ||
          (source.custom && resolveSourceProfile(source.adapter) === selectedPlayerId)
      ) ?? null
    );
  }, [selectedPlayerId, sourceCatalog]);

  const needsPlayer = useMemo(() => {
    if (!selectedProfile.requiresAdding) return false;
    if (selectedPlayerId === "other") return true;
    return !matchingSource;
  }, [selectedPlayerId, selectedProfile.requiresAdding, matchingSource]);

  const sourceStatusLabel = matchingSource
    ? matchingSource.enabled
      ? t("UI_Enabled")
      : t("UI_Disabled")
    : null;

  const handleOpenExternal = (url: string) => {
    if (url) postHostMessage({ type: "openExternalLink", value: url });
  };

  const handleOpenLyricsOrAdd = () => {
    if (needsPlayer) {
      setActivePage("sources", { openAddPlayer: true });
    } else {
      postHostMessage({ type: "showLyricsWindow" });
      setActivePage("sources");
    }
  };

  const handlePrimaryAction = () => {
    if (selectedProfile.level === "setup" && selectedProfile.link) {
      handleOpenExternal(selectedProfile.link);
      return;
    }
    handleOpenLyricsOrAdd();
  };

  const primaryActionLabel =
    selectedProfile.level === "setup"
      ? t("UI_ViewSetupGuide")
      : needsPlayer
        ? t("UI_AddPlayer")
        : t("UI_ShowLyrics");

  const handleOptionKeyDown = (event: React.KeyboardEvent, playerId: string) => {
    if (!["ArrowUp", "ArrowDown", "Home", "End"].includes(event.key)) return;
    const len = visiblePlayers.length;
    if (len === 0) return;
    event.preventDefault();
    const currentIdx = visiblePlayers.findIndex((p) => p.id === playerId);
    const nextIdx =
      event.key === "Home"
        ? 0
        : event.key === "End"
          ? len - 1
          : (Math.max(0, currentIdx) + (event.key === "ArrowDown" ? 1 : -1) + len) % len;
    const nextId = visiblePlayers[nextIdx].id;
    setSelectedPlayerId(nextId);
    const option = optionRefs.current[nextId];
    option?.focus({ preventScroll: true });
    option?.scrollIntoView?.({ block: "nearest", inline: "nearest" });
  };

  const tabStop = visiblePlayers.find((p) => p.id === selectedPlayerId) ?? visiblePlayers[0];
  const renderPlayerOption = (player: (typeof players)[number]) => {
    const active = player.id === selectedPlayerId;
    return (
      <button
        key={player.id}
        ref={(el) => {
          optionRefs.current[player.id] = el;
        }}
        type="button"
        role="radio"
        aria-checked={active}
        aria-label={player.name}
        tabIndex={player === tabStop ? 0 : -1}
        title={`${player.name} · ${player.label}`}
        onClick={() => setSelectedPlayerId(player.id)}
        onKeyDown={(e) => handleOptionKeyDown(e, player.id)}
        className={cn(
          "flex min-h-[48px] w-full items-center gap-2.5 rounded-[var(--radius-sm)] border px-2.5 py-2 text-left transition-colors outline-none focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-ring",
          active
            ? "border-input bg-accent text-foreground"
            : "border-transparent bg-transparent text-foreground hover:bg-nav-hover"
        )}
      >
        <img
          src={playerIconAssetUrl(player.icon)}
          alt=""
          draggable={false}
          className={cn(
            "size-7 shrink-0 object-contain",
            player.id === "other" && "dark:invert"
          )}
        />
        <span className="grid min-w-0 flex-1 gap-0.5">
          <span className="truncate text-[12px] font-semibold text-foreground">{player.name}</span>
          <span className="inline-flex items-center gap-1.5 truncate ui-status text-muted-foreground">
            <span
              aria-hidden="true"
              className={cn("size-1.5 shrink-0 rounded-full", supportDotClass(player.level))}
            />
            <span className="truncate">{player.label}</span>
          </span>
        </span>
      </button>
    );
  };

  return (
    <div className="w-full">
      <Card className="grid min-h-[480px] grid-cols-1 md:grid-cols-[236px_minmax(0,1fr)]">
        {/* Left Player Selector */}
        <aside className="flex min-h-0 min-w-0 flex-col gap-3.5 border-b border-border bg-background px-3 pt-4 pb-3 md:border-r md:border-b-0">
          <div className="flex items-center justify-between gap-2 px-1.5">
            <h2 className="m-0 text-[13px] font-semibold text-foreground">
              {t("UI_ChooseAPlayer")}
            </h2>
            <span
              aria-label={t("UI_PlayerCount")}
              className="rounded-[var(--radius-sm)] bg-secondary px-[7px] py-0.5 ui-caption tabular-nums text-muted-foreground"
            >
              {players.length}
            </span>
          </div>

          <SearchInput
            value={search}
            onChange={setSearch}
            placeholder={t("UI_SearchPlayers")}
            ariaLabel={t("UI_SearchPlayers_2")}
          />

          <div
            role="radiogroup"
            aria-label={t("UI_WhichPlayerDoYouUseMost")}
            className="flex min-h-0 flex-1 flex-col gap-2.5"
          >
            <div className="grid max-h-[clamp(156px,calc(100dvh-280px),540px)] min-h-0 auto-rows-min gap-1 overflow-y-auto p-[2px] [scrollbar-gutter:stable]">
              {primaryPlayers.map(renderPlayerOption)}
              {primaryPlayers.length === 0 ? (
                <p className="m-0 px-2 py-2 text-[12px] leading-[1.6] text-muted-foreground">
                  {t("UI_NoMatchesYouCanChooseOtherPlayerBelow")}
                </p>
              ) : null}
            </div>
            {otherPlayer ? (
              <div className="border-t border-border pt-2.5">
                {renderPlayerOption(otherPlayer)}
              </div>
            ) : null}
          </div>

          <span className="sr-only" role="status">
            {normalizedQuery
              ? formatText("UI_FoundPlayersOtherPlayerRemainsAvailable", primaryPlayers.length)
              : ""}
          </span>
        </aside>

        {/* Right Guidance Content */}
        <div className="flex min-h-0 min-w-0 flex-col gap-6 px-7 py-6">
          <div aria-live="polite" className="shrink-0">
            <PlayerCompatibilityCard
              playerId={selectedPlayerId}
              onboarding
              sourceStatusLabel={sourceStatusLabel}
              sourceStatusEnabled={Boolean(matchingSource?.enabled)}
              onOpenLink={handleOpenExternal}
            />
          </div>

          <div className="grid shrink-0 justify-items-start gap-2.5 border-t border-border pt-4">
            {needsPlayer ? (
              <p className="m-0 text-[12px] leading-[1.55] text-muted-foreground">
                {t("UI_PlayASongThenSelectAndAddThePlayer")}
              </p>
            ) : null}
            <div className="flex flex-wrap items-center gap-2">
              <Button
                type="button"
                className="h-9 px-3.5 text-[12px] font-semibold"
                onClick={handlePrimaryAction}
              >
                <span>{primaryActionLabel}</span>
                {selectedProfile.level === "setup" ? (
                  <ExternalLink className="size-3.5" />
                ) : null}
              </Button>

              {selectedProfile.level === "setup" ? (
                <Button
                  type="button"
                  variant="secondary"
                  className="h-9 border border-input bg-secondary px-3.5 text-[12px] font-semibold text-foreground hover:bg-surface-hover"
                  onClick={handleOpenLyricsOrAdd}
                >
                  {needsPlayer ? t("UI_AddPlayer") : t("UI_ShowLyrics")}
                </Button>
              ) : null}

              {selectedPlayerId === "other" ? (
                <Button
                  type="button"
                  variant="secondary"
                  className="h-9 gap-1.5 border border-input bg-secondary px-3.5 text-[12px] font-semibold text-foreground hover:bg-surface-hover"
                  onClick={() => postHostMessage({ type: "openSmtcMonitor" })}
                >
                  <Activity className="size-3.5 shrink-0" />
                  <span>{t("UI_OpenMonitor")}</span>
                </Button>
              ) : null}

              <Button
                type="button"
                variant="ghost"
                className="h-9 px-3 text-[12px] font-semibold text-muted-foreground hover:bg-secondary hover:text-foreground"
                onClick={() => setActivePage("sources")}
              >
                {t("UI_SkipSetup")}
              </Button>
            </div>
            <p className="m-0 ui-description text-muted-foreground">
              {t("UI_ThisSelectionOnlyChangesTheGuideNotYourSource")}
            </p>
          </div>
        </div>
      </Card>
    </div>
  );
}
