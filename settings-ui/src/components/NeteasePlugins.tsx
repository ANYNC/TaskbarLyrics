import { useEffect } from "react";
import { CheckCircle2, CircleDashed, Puzzle, RefreshCw, TriangleAlert } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { useSettings } from "@/context/SettingsContext";
import { postHostMessage } from "@/lib/bridge";
import { t } from "@/lib/i18n";

type Environment = {
  client: string | null;
  framework: string | null;
  infLink: string | null;
  queue: string | null;
  market: string | null;
  unverified: boolean;
  canInstall: boolean;
  queueOnline: boolean;
};

export type PluginReport = { stage: string; messageKey: string; environment: Environment | null; busy: boolean };

const check = () => postHostMessage({ type: "checkNeteasePlugins" });

export function PluginEntry({ guide = false }: { guide?: boolean }) {
  const { pluginReport, setPluginsOpen } = useSettings();
  useEffect(() => {
    if (!guide && !pluginReport) check();
  }, [guide, pluginReport]);
  const button = (
    <Button type="button" variant={guide ? "default" : "secondary"} onClick={() => setPluginsOpen(true)}>
      <Puzzle aria-hidden />{t(guide ? "UI_PluginCheck" : "UI_PluginManage")}
    </Button>
  );
  if (guide) return button;
  return (
    <section className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-input bg-card px-[13px] py-[11px]">
      <div className="flex-1 basis-40">
        <h3 className="player-settings-title">BetterNCM</h3>
        <p className="player-settings-hint text-muted-foreground" role="status">{t(pluginReport?.messageKey ?? "UI_PluginCheck")}</p>
      </div>
      {button}
    </section>
  );
}

export function NeteasePlugins() {
  const { pluginsOpen, setPluginsOpen, pluginReport } = useSettings();
  useEffect(() => {
    if (pluginsOpen) check();
  }, [pluginsOpen]);
  const env = pluginReport?.environment;
  const busy = pluginReport?.busy === true;
  const installing = busy && pluginReport?.stage !== "checking";
  const rows: [string, string | null | undefined, boolean?][] = [
    [t("UI_NetEaseCloudMusic"), env?.client],
    ["BetterNCM", env?.framework],
    ["InfLink-rs", env?.infLink],
    [t("UI_PluginQueue"), env?.queue, env?.queueOnline],
    [t("UI_PluginOptional"), env?.market],
  ];
  return (
    <Dialog open={pluginsOpen} onOpenChange={open => { if (!installing) setPluginsOpen(open); }}>
      <DialogContent className="flex flex-col overflow-hidden" showCloseButton={!installing}>
        <DialogHeader>
          <DialogTitle>{t("UI_NetEaseCloudMusic")} · {t("UI_PluginManage")}</DialogTitle>
          <DialogDescription>{t("UI_PluginInfo")}</DialogDescription>
        </DialogHeader>
        <div className="min-h-0 space-y-3 overflow-y-auto text-sm">
          {env && <ul className="divide-y rounded-lg border border-input px-3">
            {rows.map(([name, value, online]) => {
              const Icon = value === "unknown" ? TriangleAlert : value ? CheckCircle2 : CircleDashed;
              return (
                <li key={name} className="flex flex-wrap items-center gap-2 py-2.5">
                  <Icon className="size-4 text-muted-foreground" aria-hidden />
                  <span className="flex-1">{name}</span>
                  <span className="text-muted-foreground tabular-nums">
                    {online && t("UI_PluginOnline") + " · "}
                    {value === "unknown" ? t("UI_PluginUnknown") : value || t("UI_PluginMissing")}
                  </span>
                </li>
              );
            })}
          </ul>}
          <p role="status" className="rounded-md bg-muted px-3 py-2">{t(pluginReport?.messageKey ?? "UI_PluginCheck")}</p>
          {env?.unverified && <p className="text-muted-foreground">{t("UI_PluginUnverified")}</p>}
          {env?.canInstall && !env.framework && !busy && <p>{t("UI_PluginWarning")}</p>}
        </div>
        <DialogFooter className="flex-wrap">
          {installing ? (
            <Button variant="secondary" onClick={() => postHostMessage({ type: "cancelNeteasePlugins" })}>{t("UI_Cancel")}</Button>
          ) : <>
            <Button variant="ghost" onClick={() => postHostMessage({ type: "openExternalLink", value: "https://github.com/apoint123/inflink-rs" })}>
              {t("UI_ViewSetupGuide")}
            </Button>
            <Button variant="secondary" disabled={busy} onClick={check}><RefreshCw aria-hidden />{t("UI_CheckAgain")}</Button>
            {env?.canInstall && <Button disabled={busy} onClick={() => postHostMessage({ type: "installNeteasePlugins" })}>
              {t("UI_PluginFill")}
            </Button>}
          </>}
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
