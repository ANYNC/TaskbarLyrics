import { useCallback, useMemo, useState } from "react";
import { ExternalLink } from "lucide-react";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { Progress } from "@/components/ui/progress";
import { useSettings } from "@/context/SettingsContext";
import { postHostMessage } from "@/lib/bridge";
import { formatText, t } from "@/lib/i18n";
import { sanitizeReleaseNotesFragment } from "@/lib/sanitizeReleaseNotes";
import { cn } from "@/lib/utils";

export function AboutPage() {
  const { settings, updateStatus, checkForUpdates } = useSettings();
  const [notesDialogOpen, setNotesDialogOpen] = useState(false);

  const status = updateStatus.state;
  const versionText = settings?.appVersion ? `Version ${settings.appVersion}` : "Version --";
  const repoUrl = settings?.repositoryUrl || "https://github.com/ANYNC/TaskbarLyrics";
  const releaseUrl = updateStatus.url;

  const transferring = status === "downloading" || status === "verifying";
  const operationInProgress = [
    "downloading",
    "verifying",
    "readyToRestart",
    "preparing",
    "applying",
  ].includes(status);
  const busy = status === "checking" || operationInProgress;
  const failed = status === "error";
  const actionableError =
    updateStatus.reasonCode === "DownloadFailed" || updateStatus.reasonCode === "ApplyFailed";
  const canDownload = updateStatus.canDownload;

  const checkFailedLabel = t("UI_UpdateCheckFailed");
  const statusTitle =
    status === "checking"
      ? updateStatus.lastAvailableMessage || t("UI_CheckingForUpdates")
      : status === "available"
        ? updateStatus.message || t("Update_Detected")
        : status === "latest"
          ? t("UI_YouAreUpToDate")
          : failed && actionableError
            ? t("Update_Failed")
            : failed
              ? checkFailedLabel
              : [
                    "downloading",
                    "verifying",
                    "readyToRestart",
                    "preparing",
                    "applying",
                    "canceled",
                  ].includes(status)
                ? t(`Update_State_${status}`)
                : t("UI_UpdatesNotCheckedYet");

  const reasonText =
    (failed && actionableError) || (status === "available" && !canDownload && updateStatus.reasonCode)
      ? t(`Update_Reason_${updateStatus.reasonCode}`)
      : "";
  const detailText =
    reasonText ||
    (failed && !actionableError && updateStatus.message && updateStatus.message !== checkFailedLabel
      ? updateStatus.message
      : "");

  const hasPercent = status === "downloading" && updateStatus.progressPercent !== null;
  const sizeLabel =
    transferring && updateStatus.downloadSizeBytes !== null
      ? formatText(
          "Update_PackageSize",
          (updateStatus.downloadSizeBytes / 1048576).toLocaleString(undefined, {
            maximumFractionDigits: 1,
          })
        )
      : "";

  const canRetryInline = (status === "canceled" || (failed && actionableError)) && canDownload;
  const showDirectUpdate = (status === "available" && canDownload) || canRetryInline;
  const showManualPrimary =
    Boolean(releaseUrl) &&
    !showDirectUpdate &&
    ((status === "available" && !canDownload) ||
      (failed && actionableError) ||
      (status === "canceled" && !canDownload));
  const showManualSecondary = Boolean(releaseUrl) && canRetryInline;
  const showManualButton = showManualPrimary || showManualSecondary;

  const sanitizedNotes = useMemo(
    () =>
      sanitizeReleaseNotesFragment(updateStatus.releaseNotesHtml, updateStatus.releaseNotes),
    [updateStatus.releaseNotesHtml, updateStatus.releaseNotes]
  );
  const hasNotes = sanitizedNotes.hasContent || updateStatus.notesComplete === false;

  const notesContainerRef = useCallback(
    (node: HTMLDivElement | null) => {
      if (!node) return;
      node.replaceChildren(sanitizedNotes.fragment.cloneNode(true));
    },
    [sanitizedNotes]
  );

  const statusDotColor =
    status === "latest"
      ? "bg-success"
      : status === "error"
        ? "bg-destructive"
        : [
              "available",
              "downloading",
              "verifying",
              "readyToRestart",
              "preparing",
              "applying",
            ].includes(status)
          ? "bg-primary"
          : "bg-muted-foreground";

  return (
    <div className="flex flex-col gap-4">
      <Card>
        <div className="grid grid-cols-[58px_minmax(0,1fr)_auto] items-center gap-4 p-5">
          <div
            aria-hidden="true"
            className="grid size-[58px] place-items-center rounded-[14px] border border-input bg-accent text-[16px] font-bold tracking-[-0.4px] text-accent-foreground"
          >
            TL
          </div>
          <div className="grid min-w-0 gap-[5px]">
            <div className="flex flex-wrap items-center gap-2">
              <h2 className="m-0 text-[19px] leading-[1.25] font-bold">TaskbarLyrics</h2>
              <span className="inline-flex min-h-[22px] items-center rounded-full border border-border bg-secondary px-2 text-[11px] font-semibold tabular-nums text-secondary-foreground">
                {versionText}
              </span>
            </div>
            <p className="m-0 text-[12px] leading-[1.6] text-muted-foreground">
              {t("UI_TaskbarLyricsIsAnOpenSource")}
              <del
                className="mx-0.5 opacity-75"
                title={t("UI_ItUsedToBeLightweightBeforeAllThoseUpdates")}
              >
                {t("UI_Lightweight")}
              </del>
              {t("UI_ModernToolThatDisplaysLyricsInUnusedTaskbarSpace")}
            </p>
          </div>

          <Button
            id="repositoryButton"
            type="button"
            variant="outline"
            className="min-h-[34px] shrink-0 gap-1.5 rounded-[var(--radius-sm)] border-input bg-transparent px-3 text-[12px] font-semibold whitespace-nowrap text-foreground hover:bg-secondary"
            onClick={() => postHostMessage({ type: "openExternalLink", value: repoUrl })}
          >
            <span>{t("UI_GitHubRepository")}</span>
            <ExternalLink className="size-3.5" />
          </Button>
        </div>

        {/* Update Status Strip */}
        <div
          id="aboutUpdateSection"
          data-update-state={status}
          className="border-t border-border bg-[color-mix(in_oklch,var(--foreground)_2.5%,var(--card))]"
        >
          <div className="grid grid-cols-1 items-center gap-x-[18px] gap-y-3 px-5 py-3.5 sm:grid-cols-[minmax(0,1fr)_auto]">
            <div className="grid min-w-0 gap-1">
              <div className="flex min-w-0 items-center gap-2">
                <span aria-hidden="true" className={cn("size-[7px] shrink-0 rounded-full", statusDotColor)} />
                <strong
                  id="updateStatusTitle"
                  role="status"
                  aria-live="polite"
                  className="min-w-0 text-[13px] leading-[1.45] font-semibold break-words"
                >
                  {statusTitle}
                </strong>
              </div>
              {detailText && (
                <p id="updateStatusDetail" className="m-0 pl-[15px] text-[12px] leading-[1.5] text-muted-foreground">
                  {detailText}
                </p>
              )}
            </div>

            <div className="flex flex-wrap items-center justify-end gap-2">
              <Button
                id="updateNotesButton"
                type="button"
                variant="ghost"
                disabled={!hasNotes || busy}
                className="min-h-[34px] rounded-[var(--radius-sm)] px-3 text-[12px] font-semibold text-muted-foreground hover:bg-secondary hover:text-foreground"
                onClick={() => setNotesDialogOpen(true)}
              >
                {t("Update_ViewNotes")}
              </Button>

              <Button
                id="checkUpdateButton"
                type="button"
                variant={showDirectUpdate || showManualPrimary ? "secondary" : "default"}
                disabled={busy}
                className="min-h-[34px] rounded-[var(--radius-sm)] px-3 text-[12px] font-semibold"
                onClick={checkForUpdates}
              >
                {t("UI_CheckForUpdates")}
              </Button>

              {showManualButton && (
                <Button
                  id="updateManualButton"
                  type="button"
                  variant={showManualPrimary ? "default" : "ghost"}
                  className="min-h-[34px] rounded-[var(--radius-sm)] px-3 text-[12px] font-semibold"
                  onClick={() => postHostMessage({ type: "openExternalLink", value: releaseUrl })}
                >
                  {t("Update_ManualDownload")}
                </Button>
              )}

              {showDirectUpdate && (
                <Button
                  id="updateDirectButton"
                  type="button"
                  className="min-h-[34px] rounded-[var(--radius-sm)] px-3 text-[12px] font-semibold"
                  onClick={() => postHostMessage({ type: "downloadUpdate" })}
                >
                  {t(canRetryInline ? "UI_Retry" : "Update_DirectUpdate")}
                </Button>
              )}
            </div>
          </div>

          {operationInProgress && (
            <div id="updateInlineOperation" className="flex flex-wrap items-center gap-x-3 gap-y-2 px-5 pb-3.5 text-[12px] text-muted-foreground">
              <Progress
                value={hasPercent ? (updateStatus.progressPercent ?? 0) : 100}
                aria-label={t("Update_Download")}
                className={cn("h-1.5 flex-1", !hasPercent && "animate-pulse")}
              />
              {hasPercent && (
                <span className="text-[11px] tabular-nums whitespace-nowrap text-muted-foreground">
                  {Math.round(updateStatus.progressPercent ?? 0)}%
                </span>
              )}
              {sizeLabel && (
                <span className="text-[11px] tabular-nums whitespace-nowrap text-muted-foreground">
                  {sizeLabel}
                </span>
              )}
              {transferring && updateStatus.canCancel && (
                <Button
                  type="button"
                  variant="ghost"
                  size="sm"
                  className="h-7 px-2 text-[11px]"
                  onClick={() => postHostMessage({ type: "cancelUpdateDownload" })}
                >
                  {t("UI_Cancel")}
                </Button>
              )}
            </div>
          )}
        </div>
      </Card>

      {/* Open Source Metadata Card (exact 2x2 hairline grid matching .about-meta-grid) */}
      <Card>
        <CardHeader className="border-b border-border">
          <CardTitle>{t("UI_OpenSourceTechnology")}</CardTitle>
          <CardDescription>{t("UI_SourceCodeLicenseAndKeyTechnologies")}</CardDescription>
        </CardHeader>
        <CardContent className="p-0">
          <dl className="m-0 grid grid-cols-1 sm:grid-cols-2">
            {(
              [
                [t("UI_OpenSourceLicense"), "MIT License"],
                [t("UI_SourceCode"), "GitHub"],
                [t("UI_UITechnology"), "WPF + WebView2"],
                [t("UI_MainDependencies"), "WPF-UI / WebView2 / Lyricify"],
              ] as const
            ).map(([label, value], idx) => (
              <div
                key={label}
                className={cn(
                  "grid min-w-0 content-start gap-1 px-5 py-3.5",
                  idx % 2 === 0 && "sm:border-r sm:border-border",
                  idx >= 2 && "border-t border-border",
                  idx === 1 && "border-t border-border sm:border-t-0"
                )}
              >
                <dt className="text-[11px] leading-[1.4] text-muted-foreground">{label}</dt>
                <dd className="m-0 text-[13px] leading-[1.45] font-semibold break-words text-foreground">
                  {value}
                </dd>
              </div>
            ))}
          </dl>
        </CardContent>
      </Card>

      {/* Release Notes Dialog */}
      <Dialog open={notesDialogOpen} onOpenChange={setNotesDialogOpen}>
        <DialogContent className="flex max-h-[82vh] flex-col sm:max-w-[580px]">
          <DialogHeader>
            <DialogTitle>{t("Update_Notes")}</DialogTitle>
            <DialogDescription className="text-xs">{statusTitle}</DialogDescription>
          </DialogHeader>
          {updateStatus.notesComplete === false && (
            <p className="m-0 text-xs text-muted-foreground">{t("Update_NotesIncomplete")}</p>
          )}
          <div
            ref={notesContainerRef}
            onClick={(event) => {
              const link = (event.target as HTMLElement | null)?.closest("a[data-release-url]");
              if (!link) return;
              event.preventDefault();
              const url = link.getAttribute("data-release-url");
              if (url) postHostMessage({ type: "openExternalLink", value: url });
            }}
            className="min-h-0 flex-1 overflow-y-auto rounded-[var(--radius-sm)] border border-border bg-editor-bg p-3.5 text-xs leading-relaxed [&_a]:underline [&_code]:rounded [&_code]:bg-muted [&_code]:px-1 [&_h1]:text-sm [&_h1]:font-bold [&_h2]:mt-3 [&_h2]:mb-1.5 [&_h2]:text-[13px] [&_h2]:font-bold [&_h3]:mt-2.5 [&_h3]:mb-1 [&_h3]:font-semibold [&_li]:my-0.5 [&_p]:my-1.5 [&_ul]:list-disc [&_ul]:pl-5"
          />
          <DialogFooter>
            {releaseUrl && (
              <Button
                type="button"
                variant="ghost"
                size="sm"
                onClick={() => postHostMessage({ type: "openExternalLink", value: releaseUrl })}
              >
                {t("Update_ManualDownload")}
              </Button>
            )}
            <Button type="button" size="sm" onClick={() => setNotesDialogOpen(false)}>
              {t("UI_Close")}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </div>
  );
}
