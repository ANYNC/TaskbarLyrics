import { useMemo, useState } from "react";
import { Check, ExternalLink, Search } from "lucide-react";
import { PlayerCompatibilityCard } from "@/components/PlayerCompatibilityCard";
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
} from "@/lib/playerCompatibility";
import { buildSourceCatalog } from "@/lib/sourceCatalog";
import { cn } from "@/lib/utils";

export function GettingStartedPage() {
  const { settings, setActivePage } = useSettings();
  const players = useMemo(() => getCompatibilityPlayers(), []);
  const [selectedPlayerId, setSelectedPlayerId] = useState<string>(players[0]?.id ?? "netease");
  const [search, setSearch] = useState("");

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
  const selectedProfile = useMemo(
    () => getCompatibilityProfile(selectedPlayerId),
    [selectedPlayerId]
  );

  const needsPlayer = useMemo(() => {
    if (!selectedProfile.requiresAdding) return false;
    if (selectedPlayerId === "other") return true;
    return !sourceCatalog.some(
      (source) =>
        source.custom && resolveSourceProfile(source.adapter) === selectedPlayerId
    );
  }, [selectedPlayerId, selectedProfile.requiresAdding, sourceCatalog]);

  const handleOpenExternal = (url: string) => {
    if (url) postHostMessage({ type: "openExternalLink", value: url });
  };

  const handlePrimaryAction = () => {
    if (selectedProfile.level === "setup" && selectedProfile.link) {
      handleOpenExternal(selectedProfile.link);
      return;
    }
    if (needsPlayer) {
      setActivePage("sources", { openAddPlayer: true });
    } else {
      postHostMessage({ type: "showLyricsWindow" });
      setActivePage("sources");
    }
  };

  const primaryActionLabel =
    selectedProfile.level === "setup"
      ? t("UI_ViewSetupGuide")
      : needsPlayer
        ? t("UI_AddPlayer")
        : t("UI_ShowLyrics");

  const renderPlayerOption = (player: (typeof players)[number]) => {
    const active = player.id === selectedPlayerId;
    return (
      <button
        key={player.id}
        type="button"
        role="radio"
        aria-checked={active}
        onClick={() => setSelectedPlayerId(player.id)}
        className={cn(
          "flex min-h-[48px] w-full items-center gap-2.5 rounded-[var(--radius-sm)] border p-2 text-left text-[12px] transition-colors outline-none focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-ring",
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
            player.id === "other" && "invert dark:invert"
          )}
        />
        <span className="min-w-0 flex-1 break-words">{player.name}</span>
        <Check
          className={cn(
            "size-3.5 shrink-0 transition-opacity",
            active ? "opacity-100" : "opacity-0"
          )}
        />
      </button>
    );
  };

  return (
    <div className="mx-auto w-full max-w-[1120px]">
      <Card className="grid max-h-[680px] min-h-[420px] grid-cols-1 md:grid-cols-[228px_minmax(0,1fr)]">
        {/* Left Player Selector */}
        <aside className="flex min-h-0 min-w-0 flex-col gap-4 border-b border-border bg-background px-3 pt-5 pb-3 md:border-r md:border-b-0">
          <div className="flex items-center justify-between gap-2 px-2">
            <h2 className="m-0 text-[14px] font-semibold">{t("UI_ChooseAPlayer")}</h2>
            <span
              aria-label={t("UI_PlayerCount")}
              className="rounded-[var(--radius-sm)] bg-secondary px-[7px] py-0.5 text-[11px] tabular-nums text-muted-foreground"
            >
              {players.length}
            </span>
          </div>

          <label className="flex min-w-0 items-center gap-2 rounded-[var(--radius-sm)] border border-input px-2.5 focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-ring">
            <Search className="size-3.5 shrink-0 text-muted-foreground" />
            <input
              type="search"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === "Escape") {
                  e.preventDefault();
                  setSearch("");
                }
              }}
              placeholder={t("UI_SearchPlayers")}
              aria-label={t("UI_SearchPlayers_2")}
              className="h-9 w-full min-w-0 border-0 bg-transparent p-0 text-[12px] text-foreground outline-none placeholder:text-muted-foreground"
            />
          </label>

          <div
            role="radiogroup"
            aria-label={t("UI_WhichPlayerDoYouUseMost")}
            className="flex min-h-0 flex-1 flex-col gap-3"
          >
            <div className="grid min-h-0 auto-rows-min gap-1 overflow-y-auto p-[3px] [scrollbar-gutter:stable]">
              {primaryPlayers.map(renderPlayerOption)}
              {primaryPlayers.length === 0 ? (
                <p className="m-0 px-2 text-[12px] leading-[1.65] text-muted-foreground">
                  {t("UI_NoMatchesYouCanChooseOtherPlayerBelow")}
                </p>
              ) : null}
            </div>
            {otherPlayer ? (
              <div className="mt-auto border-t border-border pt-3">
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
        <div className="flex min-h-0 min-w-0 flex-col gap-6 overflow-y-auto px-8 py-7 [scrollbar-gutter:stable]">
          <div
            key={selectedPlayerId}
            aria-live="polite"
            className="shrink-0 animate-in fade-in-0 duration-200"
          >
            <PlayerCompatibilityCard
              playerId={selectedPlayerId}
              onboarding
              onOpenLink={handleOpenExternal}
            />
          </div>

          <div className="grid shrink-0 justify-items-start gap-3">
            {needsPlayer ? (
              <p className="m-0 text-[12px] leading-[1.65] text-muted-foreground">
                {t("UI_PlayASongThenSelectAndAddThePlayer")}
              </p>
            ) : null}
            <div className="flex flex-wrap gap-2">
              <Button
                type="button"
                className="min-h-[40px] px-4 text-[13px] font-semibold"
                onClick={handlePrimaryAction}
              >
                <span>{primaryActionLabel}</span>
                {selectedProfile.level === "setup" ? (
                  <ExternalLink className="size-4" />
                ) : null}
              </Button>
              <Button
                type="button"
                variant="ghost"
                className="min-h-[40px] px-4 text-[13px] font-semibold text-muted-foreground hover:bg-secondary hover:text-foreground"
                onClick={() => setActivePage("sources")}
              >
                {t("UI_SkipSetup")}
              </Button>
            </div>
            <p className="m-0 text-[12px] leading-[1.65] text-muted-foreground">
              {t("UI_ThisSelectionOnlyChangesTheGuideNotYourSource")}
            </p>
          </div>
        </div>
      </Card>
    </div>
  );
}
