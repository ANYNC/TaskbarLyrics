import { useLayoutEffect, useMemo, useRef, useState } from "react";
import { Activity, ArrowRight, ExternalLink, Info } from "lucide-react";
import { PlayerCompatibilityCard } from "@/components/PlayerCompatibilityCard";
import { SearchInput } from "@/components/SearchInput";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { useSettings } from "@/context/SettingsContext";
import { postHostMessage } from "@/lib/bridge";
import { formatText, t } from "@/lib/i18n";
import {
  getCompatibilityPlayers,
  playerIconAssetUrl,
  resolveSourceProfile,
  type PlayerCompatibilityProfile,
} from "@/lib/playerCompatibility";
import { PluginEntry } from "@/components/NeteasePlugins";
import { buildSourceCatalog } from "@/lib/sourceCatalog";
import "./GettingStartedPage.css";

function normalizeQuery(value: string) {
  return value.toLowerCase().replace(/\s+/g, "");
}

export function GettingStartedPage() {
  const { settings, setActivePage } = useSettings();
  const players = useMemo(() => getCompatibilityPlayers(), []);
  const [chosen, setChosen] = useState(players[0].id);
  const [otherSelected, setOtherSelected] = useState(false);
  const [search, setSearch] = useState("");
  const searchRef = useRef<HTMLDivElement>(null);
  const optionRefs = useRef<Record<string, HTMLButtonElement | null>>({});
  const sourceCatalog = useMemo(() => buildSourceCatalog(settings), [settings]);

  const query = normalizeQuery(search);
  const otherPlayer = players.find((p) => p.id === "other")!;
  const matches = players.filter((p) =>
    p.id !== "other" && normalizeQuery(`${p.name} ${p.search ?? ""}`).includes(query)
  );
  const visible = [...matches, otherPlayer];
  // Filtering only previews a match. Clearing the query restores the last explicit choice.
  const showOther = query ? otherSelected : chosen === "other";
  const selected = showOther ? otherPlayer : matches.find((p) => p.id === chosen) ?? visible[0];
  const source = selected.id === "other" ? undefined : sourceCatalog.find(
    (item) => item.id === selected.id || (item.custom && resolveSourceProfile(item.adapter) === selected.id)
  );
  const paused = source?.enabled === false;
  const needsPlayer = selected.requiresAdding && !source;
  const setupLink = selected.level === "setup" && selected.link;
  const action = paused ? t("UI_GuideOpenSources") : needsPlayer ? t("UI_AddPlayer") : t("UI_ShowLyrics");

  useLayoutEffect(() => {
    const option = optionRefs.current[selected.id];
    const list = option?.parentElement;
    if (!option || !list || selected.id === "other") return;
    // Keep the selected row visible without scrolling the whole settings page.
    const reveal = () => {
      const box = list.getBoundingClientRect();
      const row = option.getBoundingClientRect();
      if (row.top < box.top) list.scrollTop += row.top - box.top;
      else if (row.bottom > box.bottom) list.scrollTop += row.bottom - box.bottom;
    };
    reveal();
    const observer = new ResizeObserver(reveal);
    observer.observe(list);
    return () => observer.disconnect();
  }, [selected.id, query]);

  function changeSearch(value: string) {
    setSearch(value);
    setOtherSelected(false);
    if (!value) searchRef.current?.querySelector("input")?.focus();
  }

  function selectPlayer(id: string, focus = false) {
    const temporary = !!query && id === "other";
    setOtherSelected(temporary);
    if (!temporary) setChosen(id);
    if (focus) {
      const option = optionRefs.current[id];
      option?.focus({ preventScroll: true });
      option?.scrollIntoView?.({ block: "nearest", inline: "nearest" });
    }
  }

  function handleOptionKey(event: React.KeyboardEvent) {
    const index = visible.indexOf(selected);
    const last = visible.length - 1;
    let next = index;
    switch (event.key) {
      case "Home": next = 0; break;
      case "End": next = last; break;
      case "ArrowUp": next = index === 0 ? last : index - 1; break;
      case "ArrowDown": next = index === last ? 0 : index + 1; break;
      case "Escape":
        event.preventDefault();
        changeSearch("");
        return;
      default: return;
    }
    event.preventDefault();
    selectPlayer(visible[next].id, true);
  }

  function renderOption(player: PlayerCompatibilityProfile) {
    const active = player === selected;
    const label = player.guideLabel ?? player.label;
    return (
      <button
        key={player.id}
        ref={(node) => { optionRefs.current[player.id] = node; }}
        type="button"
        role="radio"
        aria-checked={active}
        aria-label={player.name}
        aria-description={label}
        tabIndex={active ? 0 : -1}
        title={`${player.name} · ${label}`}
        data-level={player.guideLevel ?? player.level}
        className="guide-option"
        onClick={() => selectPlayer(player.id)}
        onKeyDown={handleOptionKey}
      >
        <img src={playerIconAssetUrl(player.icon)} width="23" height="23" alt="" draggable={false}
          className={player.id === "other" ? "dark:invert" : undefined} />
        <span>{player.name}</span>
        <small>{label}</small>
      </button>
    );
  }

  function handleAction() {
    if (needsPlayer) {
      setActivePage("sources", { openAddPlayer: true });
      return;
    }
    if (!paused) postHostMessage({ type: "showLyricsWindow" });
    setActivePage("sources");
  }

  return (
    <div className="guide-container">
      <Card className="player-guide">
        <aside>
          <div className="guide-selector">
            <h2>{t("UI_ChooseAPlayer")}</h2>
            <span role="status">
              {formatText(query ? "UI_GuideMatchCount" : "UI_GuidePlayerCount", matches.length)}
            </span>
          </div>
          <div ref={searchRef} onKeyDown={(event) => {
            if (event.nativeEvent.isComposing || !(event.target instanceof HTMLInputElement)) return;
            if (event.key === "ArrowDown" || event.key === "Enter") {
              event.preventDefault();
              selectPlayer(selected.id, true);
            }
          }}>
            <SearchInput
              value={search}
              onChange={changeSearch}
              placeholder={t("UI_SearchPlayers")}
              ariaLabel={t("UI_SearchPlayers_2")}
            />
          </div>
          {matches.length === 0 && (
            <div className="guide-empty">
              {t("UI_GuideNoMatches")}
              <Button size="compact" variant="ghost" onClick={() => changeSearch("")}>
                {t("UI_GuideClearSearch")}
              </Button>
            </div>
          )}
          <div role="radiogroup" aria-label={t("UI_WhichPlayerDoYouUseMost")} aria-orientation="vertical" className="guide-options">
            {matches.length > 0 && <div className="guide-scroll">{matches.map(renderOption)}</div>}
            <div className="guide-other">{renderOption(otherPlayer)}</div>
          </div>
        </aside>
        <section className="guide-reading" aria-labelledby="guide-name">
          <PlayerCompatibilityCard profile={selected} sourceEnabled={source?.enabled} />
          <div className="guide-actions">
            {paused && <p>{formatText("UI_GuideSourceHint", selected.name)}</p>}
            <div>
              {selected.id === "netease" && <PluginEntry guide />}
              {setupLink && (
                <Button variant={selected.id === "netease" ? "ghost" : "default"} onClick={() => postHostMessage({ type: "openExternalLink", value: setupLink })}>
                  {t("UI_ViewSetupGuide")}<ExternalLink aria-hidden />
                </Button>
              )}
              <Button variant={setupLink ? "secondary" : "default"} onClick={handleAction}>
                {action}{paused && <ArrowRight aria-hidden />}
              </Button>
              {selected.id === "other" && (
                <Button variant="secondary" onClick={() => postHostMessage({ type: "openSmtcMonitor" })}>
                  <Activity aria-hidden />{t("UI_OpenMonitor")}
                </Button>
              )}
              {!paused && <Button variant="ghost" onClick={() => setActivePage("sources")}>{t("UI_SkipSetup")}</Button>}
            </div>
          </div>
          <div className="guide-foot"><Info size={14} aria-hidden />{t("UI_ThisSelectionOnlyChangesTheGuideNotYourSource")}</div>
        </section>
      </Card>
    </div>
  );
}
