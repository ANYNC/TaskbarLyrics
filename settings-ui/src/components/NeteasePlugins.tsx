import { useEffect, useRef, useState } from "react";
import {
  CheckCircle2,
  CircleAlert,
  CircleDashed,
  Info,
  Loader2,
  Puzzle,
  RefreshCw,
  SquareArrowOutUpRight,
  TriangleAlert,
} from "lucide-react";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { useSettings } from "@/context/SettingsContext";
import { postHostMessage } from "@/lib/bridge";
import { t } from "@/lib/i18n";
import { cn } from "@/lib/utils";

type Environment = {
  client: string | null;
  framework: string | null;
  infLink: string | null;
  queue: string | null;
  unverified: boolean;
  canInstall: boolean;
  queueOnline: boolean;
};

export type PluginReport = { stage: string; messageKey: string; environment: Environment | null; busy: boolean };

type ReportTone = "loading" | "success" | "warning" | "error" | "neutral";

const check = () => postHostMessage({ type: "checkNeteasePlugins" });

function getReportTone(report: PluginReport | null): ReportTone {
  if (!report) return "neutral";
  if (report.busy) return "loading";
  if (["network", "access", "integrity", "failed"].includes(report.stage)) return "error";
  if (report.messageKey === "UI_PluginInstalled") return "success";
  if (
    report.environment?.canInstall ||
    ["restart", "incomplete", "planChanged"].includes(report.stage) ||
    ["UI_PluginReview", "UI_PluginClient", "UI_PluginUnsupported", "UI_PluginPartial"].includes(report.messageKey)
  ) {
    return "warning";
  }
  return "neutral";
}

export function PluginEntry({ guide = false }: { guide?: boolean }) {
  const { pluginReport, pluginsOpen, setPluginsOpen } = useSettings();
  const busyRef = useRef(pluginReport?.busy === true);
  busyRef.current = pluginReport?.busy === true;
  useEffect(() => {
    if (!guide && !busyRef.current) postHostMessage({ type: "previewNeteasePlugins" });
  }, [guide]);
  const tone = getReportTone(pluginReport);
  const button = (
    <Button
      type="button"
      size={guide ? "default" : "compact"}
      variant={guide || tone === "warning" || tone === "error" ? "default" : "secondary"}
      className={cn(!guide && "text-xs font-medium", !guide && tone !== "warning" && tone !== "error" && "border border-border")}
      onClick={() => setPluginsOpen(true)}
    >
      <Puzzle className={guide ? undefined : "size-3.5"} strokeWidth={1.75} aria-hidden />{t(guide ? "UI_PluginCheck" : "UI_PluginManage")}
    </Button>
  );
  if (guide) return button;
  return (
    <section
      aria-label={t("UI_PluginCardTitle")}
      className="player-settings-group flex flex-wrap items-center justify-between gap-3 px-[13px] py-[11px]"
    >
      <div className="min-w-0 flex-1 basis-40 space-y-0.5">
        <div className="flex items-center gap-1.5">
          <h3 className="player-settings-title">{t("UI_PluginCardTitle")}</h3>
          {tone === "loading" ? (
            <Loader2 className="size-3.5 shrink-0 animate-spin text-muted-foreground motion-reduce:animate-none" strokeWidth={1.75} aria-hidden />
          ) : tone !== "neutral" ? (
            <span
              aria-hidden
              className={cn(
                "size-1.5 shrink-0 rounded-full",
                tone === "success" && "bg-[var(--success)]",
                tone === "warning" && "bg-warning",
                tone === "error" && "bg-destructive"
              )}
            />
          ) : null}
        </div>
        <p className="player-settings-hint text-muted-foreground" role={pluginsOpen ? undefined : "status"}>
          {t(pluginReport?.messageKey ?? "UI_PluginCheck")}
        </p>
      </div>
      {button}
    </section>
  );
}

export function NeteasePlugins() {
  const { pluginsOpen, setPluginsOpen, pluginReport } = useSettings();
  const [cachedEnv, setCachedEnv] = useState<Environment | null>(null);
  const [cancelling, setCancelling] = useState(false);

  useEffect(() => {
    if (pluginsOpen) check();
    else {
      setCachedEnv(null);
      setCancelling(false);
    }
  }, [pluginsOpen]);

  useEffect(() => {
    if (pluginReport?.environment) setCachedEnv(pluginReport.environment);
  }, [pluginReport?.environment]);

  const env = pluginReport?.environment ?? cachedEnv;
  const busy = pluginReport?.busy === true;
  const installing = busy && pluginReport?.stage !== "checking";

  useEffect(() => {
    if (!installing) setCancelling(false);
  }, [installing]);

  const tone = getReportTone(pluginReport);
  const StatusIcon =
    tone === "loading"
      ? Loader2
      : tone === "success"
        ? CheckCircle2
        : tone === "warning"
          ? TriangleAlert
          : tone === "error"
            ? CircleAlert
            : Info;

  const rows: { name: string; value: string | null | undefined; online?: boolean }[] = [
    { name: t("UI_NetEaseCloudMusic"), value: env?.client },
    { name: "BetterNCM", value: env?.framework },
    { name: "InfLink-rs", value: env?.infLink },
    { name: t("UI_PluginQueue"), value: env?.queue, online: env?.queueOnline },
  ];

  const installLabel = env?.framework ? t("UI_PluginFill") : t("UI_PluginFillWithInstaller");

  return (
    <Dialog open={pluginsOpen} onOpenChange={open => { if (!installing) setPluginsOpen(open); }}>
      <DialogContent
        showCloseButton={false}
        onOpenAutoFocus={(event) => {
          if (!(event.currentTarget instanceof HTMLElement)) return;
          event.preventDefault();
          event.currentTarget.focus({ preventScroll: true });
        }}
        className="flex w-[calc(100%-2rem)] max-w-[460px] flex-col gap-0 overflow-hidden p-0 sm:max-w-[460px]"
      >
        <DialogHeader className="shrink-0 gap-1.5 px-5 pt-4 pb-3 text-left">
          <div className="flex items-center justify-between gap-2">
            <DialogTitle className="text-[15px] leading-[22px] font-semibold">
              {t("UI_NetEaseCloudMusic")} · {t("UI_PluginManage")}
            </DialogTitle>
            <Button
              type="button"
              variant="ghost"
              size="compact"
              className="h-6 shrink-0 gap-1 -mr-1.5 px-1.5 has-[>svg]:px-1.5 text-[11px] font-medium text-muted-foreground hover:text-foreground"
              onClick={() => postHostMessage({ type: "openExternalLink", value: "https://github.com/apoint123/inflink-rs" })}
            >
              {t("UI_ViewSetupGuide")}
              <SquareArrowOutUpRight className="size-[15px]" strokeWidth={1.75} aria-hidden />
            </Button>
          </div>
          <DialogDescription className="ui-description text-xs">{t("UI_PluginInfo")}</DialogDescription>
        </DialogHeader>
        <div className="min-h-0 space-y-2.5 overflow-y-auto overscroll-contain px-5 pt-1 pb-4 [scrollbar-width:thin]">
          <div
            role="status"
            className={cn(
              "ui-feedback flex items-start gap-2 rounded-[var(--radius-sm)] px-3 py-2",
              tone === "success" && "bg-[var(--success)]/10 text-foreground",
              tone === "warning" && "bg-warning/10 text-foreground",
              tone === "error" && "bg-destructive/10 text-foreground",
              (tone === "loading" || tone === "neutral") && "bg-muted text-foreground"
            )}
          >
            <StatusIcon
              aria-hidden
              strokeWidth={1.75}
              className={cn(
                "mt-0.5 size-4 shrink-0",
                tone === "loading" && "animate-spin text-muted-foreground motion-reduce:animate-none",
                tone === "success" && "text-[var(--success)]",
                tone === "warning" && "text-warning",
                tone === "error" && "text-destructive",
                tone === "neutral" && "text-muted-foreground"
              )}
            />
            <span className="min-w-0 flex-1">{t(pluginReport?.messageKey ?? "UI_PluginCheck")}</span>
          </div>

          {env?.canInstall && !env.framework && !busy && (
            <div className="ui-description flex items-start gap-2 rounded-[var(--radius-sm)] border border-warning/25 bg-warning/10 px-3 py-2 text-foreground">
              <TriangleAlert className="mt-0.5 size-4 shrink-0 text-warning" strokeWidth={1.75} aria-hidden />
              <p className="min-w-0 flex-1">{t("UI_PluginWarning")}</p>
            </div>
          )}

          {env && (
            <ul
              className={cn(
                "divide-y divide-border rounded-[var(--radius)] border border-border transition-opacity duration-150",
                busy && pluginReport?.stage === "checking" && "opacity-60"
              )}
            >
              {rows.map(({ name, value, online }) => {
                const isUnknown = value === "unknown";
                const isPresent = Boolean(value) && !isUnknown;
                const Icon = isUnknown ? TriangleAlert : isPresent ? CheckCircle2 : CircleDashed;
                return (
                  <li key={name} className="ui-description flex flex-wrap items-center gap-2 px-3 py-2.5">
                    <Icon
                      aria-hidden
                      strokeWidth={1.75}
                      className={cn(
                        "size-4 shrink-0",
                        isPresent ? "text-[var(--success)]" : "text-warning"
                      )}
                    />
                    <span className="min-w-0 flex-1 font-medium text-foreground">
                      {name}
                    </span>
                    <span
                      className={cn(
                        "tabular-nums",
                        isUnknown ? "font-medium text-warning" : "text-muted-foreground"
                      )}
                    >
                      {online && <span className="font-medium text-[var(--success)]">{t("UI_PluginOnline")} · </span>}
                      {isUnknown
                        ? t("UI_PluginUnknown")
                        : value || t("UI_PluginMissing")}
                    </span>
                  </li>
                );
              })}
            </ul>
          )}

          {env?.unverified && (
            <p className="ui-description flex items-start gap-2 text-muted-foreground">
              <Info className="mt-0.5 size-3.5 shrink-0 text-muted-foreground" strokeWidth={1.75} aria-hidden />
              <span className="min-w-0 flex-1">{t("UI_PluginUnverified")}</span>
            </p>
          )}
        </div>
        <DialogFooter className="shrink-0 flex-row flex-wrap items-center justify-end gap-2 border-t border-border bg-[color-mix(in_srgb,var(--card)_60%,var(--background))] px-5 py-3">
          {installing ? (
            <Button
              type="button"
              variant="secondary"
              size="sm"
              className="min-w-[72px] text-xs font-medium"
              disabled={cancelling}
              onClick={() => {
                setCancelling(true);
                postHostMessage({ type: "cancelNeteasePlugins" });
              }}
            >
              {cancelling && <Loader2 className="size-3.5 animate-spin motion-reduce:animate-none" strokeWidth={1.75} aria-hidden />}
              {t(cancelling ? "UI_PluginCancelling" : "UI_Cancel")}
            </Button>
          ) : (
            <>
              <Button
                type="button"
                variant="secondary"
                size="sm"
                className="mr-auto text-xs font-medium"
                disabled={busy}
                onClick={check}
              >
                <RefreshCw className={cn("size-3.5", busy && "animate-spin motion-reduce:animate-none")} strokeWidth={1.75} aria-hidden />
                {t("UI_CheckAgain")}
              </Button>
              {env?.canInstall ? (
                <>
                  <Button
                    type="button"
                    variant="ghost"
                    size="sm"
                    className="min-w-[64px] text-xs font-medium"
                    onClick={() => setPluginsOpen(false)}
                  >
                    {t("UI_Close")}
                  </Button>
                  <Button
                    type="button"
                    size="sm"
                    className="min-w-[76px] max-w-full whitespace-normal text-xs font-medium"
                    disabled={busy}
                    onClick={() => postHostMessage({ type: "installNeteasePlugins" })}
                  >
                    {installLabel}
                  </Button>
                </>
              ) : (
                <Button
                  type="button"
                  variant="secondary"
                  size="sm"
                  className="min-w-[72px] border border-border text-xs font-medium"
                  onClick={() => setPluginsOpen(false)}
                >
                  {t("UI_Close")}
                </Button>
              )}
            </>
          )}
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
