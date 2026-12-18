import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { ChevronDown, Folder, FolderOpen, FolderPlus, Undo2, X } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";
import { Switch } from "@/components/ui/switch";
import { useSettings } from "@/context/SettingsContext";
import { postHostMessage } from "@/lib/bridge";
import { formatText, t } from "@/lib/i18n";
import "./LocalLyricsCard.css";

function FolderPath({ path }: { path: string }) {
  const [expanded, setExpanded] = useState(false);
  const [hiddenPrefix, setHiddenPrefix] = useState(0);
  const label = useRef<HTMLSpanElement>(null);
  const measurePath = useRef<HTMLSpanElement>(null);
  const last = path.replace(/[\\/]+$/, "");
  const start = Math.max(last.lastIndexOf("\\"), last.lastIndexOf("/")) + 1;
  const parent = path.slice(0, start);
  const root = parent.match(/^(?:[a-z]:[\\/]|\\\\[^\\]+\\)/i)?.[0] ?? "";

  useLayoutEffect(() => {
    const row = label.current;
    const probe = measurePath.current;
    if (!row || !probe || expanded) return;
    const measure = () => {
      const ellipsis = probe.querySelector("i")?.offsetWidth ?? 0;
      if (probe.offsetWidth - ellipsis <= row.clientWidth) {
        setHiddenPrefix(0);
        return;
      }

      // Keep complete trailing folders so similar paths can be distinguished at a glance.
      const suffixes = probe.querySelectorAll("span");
      const room = row.clientWidth - (probe.firstElementChild?.clientWidth ?? 0);
      const end = probe.getBoundingClientRect().right;
      let prefix = 0;
      for (const part of suffixes) {
        if (end - part.getBoundingClientRect().left <= room) break;
        prefix += part.textContent?.length ?? 0;
      }
      setHiddenPrefix(Math.max(1, prefix));
    };
    const observer = new ResizeObserver(measure);
    observer.observe(row);
    observer.observe(probe);
    measure();
    return () => observer.disconnect();
  }, [path, expanded]);

  const rest = parent.slice(root.length);
  const shortened = hiddenPrefix > 0 && !expanded;
  const name = path.slice(start);
  return (
    <div className="local-folder-path" data-expanded={expanded} title={path}>
      <span className="local-folder-measure" ref={measurePath} aria-hidden>
        <bdi>{root}<i>{"…\\"}</i></bdi>
        {rest.match(/[^\\/]*[\\/]/g)?.map((part, index) => <span key={index}>{part}</span>)}
        <strong>{name}</strong>
      </span>
      <span ref={label} className="local-folder-label">
        <span>{root}</span>
        <span>{shortened && rest ? "…\\" + rest.slice(hiddenPrefix) : rest}</span>
        <strong>{name}</strong>
      </span>
      {hiddenPrefix > 0 && (
        <button
          type="button"
          aria-label={formatText(expanded ? "UI_CollapseLocalPath" : "UI_ExpandLocalPath", path)}
          aria-expanded={expanded}
          onClick={() => setExpanded(!expanded)}
        >
          <ChevronDown size={14} strokeWidth={1.65} aria-hidden />
        </button>
      )}
    </div>
  );
}

interface RemovedFolder {
  path: string;
  index: number;
  remaining: string[];
}

export function LocalLyricsCard() {
  const { settings, commitSetting } = useSettings();
  const enabled = Boolean(settings?.enableLocalLyrics);
  const folders = Array.isArray(settings?.localMusicFolders) ? settings.localMusicFolders.filter(Boolean) : [];
  const [removed, setRemoved] = useState<RemovedFolder | null>(null);
  const list = useRef<HTMLUListElement>(null);
  const addButton = useRef<HTMLButtonElement>(null);
  const focusIndex = useRef<number | null>(null);

  // Keep undo across host refreshes only while the folder list still matches the edit.
  const canUndo = enabled && removed && removed.remaining.length === folders.length &&
    removed.remaining.every((path, index) => path === folders[index]);
  useEffect(() => {
    if (removed && !canUndo) setRemoved(null);
  }, [removed, canUndo]);

  useLayoutEffect(() => {
    if (focusIndex.current === null) return;
    const index = Math.min(focusIndex.current, folders.length - 1);
    const button = list.current?.children[index]?.querySelector<HTMLButtonElement>(".local-folder-remove");
    (button ?? addButton.current)?.focus();
    focusIndex.current = null;
  }, [folders.length]);

  function removeFolder(index: number) {
    const remaining = folders.filter((_, i) => i !== index);
    focusIndex.current = index;
    setRemoved({ path: folders[index], index, remaining });
    commitSetting("localMusicFolders", remaining);
  }

  function undoRemoval() {
    if (!removed || !canUndo) return;
    const next = [...folders];
    next.splice(removed.index, 0, removed.path);
    focusIndex.current = removed.index;
    setRemoved(null);
    commitSetting("localMusicFolders", next);
  }

  return (
    <Card className="local-lyrics" data-enabled={enabled}>
      <CardHeader divided layout="row" className="items-center">
        <div className="grid min-w-0 gap-1">
          <CardTitle>{t("UI_LocalLyrics")}</CardTitle>
          <CardDescription>{t("UI_LocalLyricsSummary")}</CardDescription>
        </div>
        <Switch
          aria-label={t("UI_PreferLocalLyrics")}
          checked={enabled}
          onCheckedChange={(value) => commitSetting("enableLocalLyrics", value)}
        />
      </CardHeader>
      <CardContent className="grid min-w-0 grid-cols-1 gap-2.5 pt-3 pb-4">
        <div className="flex flex-wrap items-center justify-between gap-2.5">
          <div className="flex flex-wrap items-center gap-x-[9px] gap-y-0.5">
            <strong className="text-[13px] leading-[19px] font-semibold">{t("UI_LocalMusicFolders")}</strong>
            <span className="ui-caption text-muted-foreground tabular-nums" role="status">
              {enabled
                ? formatText("UI_LocalFolderCount", folders.length)
                : folders.length ? formatText("UI_LocalFoldersOff", folders.length) : t("UI_Off")}
            </span>
          </div>
          <Button
            ref={addButton}
            type="button"
            variant="secondary"
            size="sm"
            disabled={!enabled}
            onClick={() => postHostMessage({ type: "pickLocalFolder" })}
            className="h-8 gap-1.5 rounded-[var(--radius-sm)] border border-input px-2.5 text-xs font-semibold"
          >
            <FolderPlus className="size-3.5" strokeWidth={1.7} aria-hidden />
            {t("UI_AddFolder")}
          </Button>
        </div>

        {folders.length === 0 ? (
          <div className="local-folder-empty">
            <FolderOpen size={20} strokeWidth={1.5} aria-hidden />
            {t(enabled ? "UI_NoLocalFoldersAdded" : "UI_EnableToAddLocalFolders")}
          </div>
        ) : (
          <ul ref={list} className="local-folder-list" aria-label={t("UI_LocalMusicFolders")}>
            {folders.map((path, index) => (
              <li key={path}>
                <Folder className="shrink-0 text-muted-foreground" size={15} strokeWidth={1.65} aria-hidden />
                <FolderPath path={path} />
                <button
                  type="button"
                  className="local-folder-remove"
                  disabled={!enabled}
                  aria-label={t("UI_RemoveFolder") + " " + path}
                  title={t("UI_RemoveFolder")}
                  onClick={() => removeFolder(index)}
                >
                  <X size={15} strokeWidth={1.65} aria-hidden />
                </button>
              </li>
            ))}
          </ul>
        )}

        {canUndo && (
          <div className="flex items-center justify-between gap-2.5">
            <span role="status" className="ui-caption min-w-0 text-muted-foreground [overflow-wrap:anywhere]">
              {formatText("UI_RemovedLocalFolder", removed.path)}
            </span>
            <Button type="button" variant="ghost" size="sm" onClick={undoRemoval}>
              <Undo2 className="size-3.5" aria-hidden />
              {t("UI_Undo")}
            </Button>
          </div>
        )}
      </CardContent>
    </Card>
  );
}
