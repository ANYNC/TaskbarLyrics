import "./AboutPage.css";
import { useCallback, useEffect, useMemo, useRef } from "react";
import { Github, MessageSquareText, Scale, SquareArrowOutUpRight } from "lucide-react";
import { AppLogo } from "@/components/AppLogo";
import { Button } from "@/components/ui/button";
import {
  Card,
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

const operationErrors = new Set([
  "DownloadFailed", "DownloadTimeout", "NetworkError", "InsufficientSpace", "VerificationFailed", "ApplyFailed",
]);

function releaseVersion(version: string) {
  return "v" + version.replace(/^v/i, "");
}

function openLink(value: string) {
  postHostMessage({ type: "openExternalLink", value });
}

function OutboundIcon() {
  return <SquareArrowOutUpRight className="outbound-icon" size={15} strokeWidth={1.75} aria-hidden="true" />;
}

function AboutDetails({ repoUrl }: { repoUrl: string }) {
  return (
    <>
      <Card className="project-support">
        <CardHeader divided><CardTitle>{t("UI_AboutSupport")}</CardTitle></CardHeader>
        <div className="support-links">
          {([
            [Github, "UI_GitHubRepository", "UI_AboutRepositoryHint", repoUrl],
            [MessageSquareText, "UI_AboutFeedback", "UI_AboutFeedbackHint", repoUrl + "/issues"],
          ] as const).map(([Icon, title, description, url]) => (
            <button type="button" key={url} onClick={() => openLink(url)}>
              <Icon size={19} strokeWidth={1.7} aria-hidden="true" />
              <span>
                <strong>{t(title)}</strong>
                <small>{t(description)}</small>
              </span>
              <OutboundIcon />
            </button>
          ))}
        </div>
      </Card>
      <Card className="about-tech">
        <CardHeader layout="row" divided>
          <CardTitle>{t("UI_AboutCredits")}</CardTitle>
          <span className="tech-license">
            <Scale size={15} strokeWidth={1.75} aria-hidden="true" />
            <span className="sr-only">{t("UI_OpenSourceLicense")}</span>MIT License
          </span>
        </CardHeader>
        <dl className="tech-rows">
          {([
            ["UI_AboutLanguages", ["C#", "TypeScript", "JavaScript"]],
            ["UI_AboutFrameworks", [".NET 10", "WPF", "WebView2", "React"]],
            ["UI_AboutComponents", ["Lyricify.Lyrics.Helper", "Radix UI", "Tailwind CSS"]],
          ] as const).map(([label, items]) => (
            <div key={label}>
              <dt>{t(label)}</dt>
              <dd>{items.map(item => <span key={item}>{item}</span>)}</dd>
            </div>
          ))}
        </dl>
      </Card>
      <p className="about-copyright">Copyright © 2026 ANYNC</p>
    </>
  );
}

export function AboutPage() {
  const { settings, updateStatus, checkForUpdates, updateNotesVersion, setUpdateNotesVersion } = useSettings();
  const { state: status, version, url: releaseUrl } = updateStatus;
  const repoUrl = (settings?.repositoryUrl || "https://github.com/ANYNC/TaskbarLyrics").replace(/\/$/, "");
  const manualCheck = useRef(false);
  const readingPosition = useRef({ version: "", top: 0 });
  const notesButton = useRef<HTMLButtonElement>(null);

  // Only an explicit check, navigation request or notes button should open the dialog.
  useEffect(() => {
    if (!manualCheck.current || status === "checking") return;
    manualCheck.current = false;
    if (status === "available" && updateStatus.hasUpdate) setUpdateNotesVersion(version);
  }, [status, version, updateStatus.hasUpdate, setUpdateNotesVersion]);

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
  const actionableError = operationErrors.has(updateStatus.reasonCode);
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
  // Only download progress is measurable. Verification and installation keep the completed bar.
  const downloadProgress = status === "downloading" ? updateStatus.progressPercent : 100;
  const sizeLabel =
    updateStatus.downloadSizeBytes !== null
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
  const canViewNotes = Boolean(version) && updateStatus.hasUpdate &&
    (status === "available" || operationInProgress || status === "canceled" || (failed && actionableError));
  const notesDialogOpen = canViewNotes && updateNotesVersion === version;
  const progressLabel = status === "downloading"
    ? t("Update_AutoRestartHint")
    : status === "verifying" ? t("Update_VerifyingPackage") : statusTitle;
  const download = () => postHostMessage({ type: "downloadUpdate", value: version });
  const cancel = () => postHostMessage({ type: "cancelUpdateDownload" });
  const closeNotes = () => setUpdateNotesVersion("");
  const resumeReading = useCallback((node: HTMLDivElement | null) => {
    if (node && readingPosition.current.version === version) node.scrollTop = readingPosition.current.top;
  }, [version]);
  const notesVersion = updateStatus.version ? releaseVersion(updateStatus.version) : "";
  const notesRange = updateStatus.isCumulativeUpdate && settings?.appVersion && notesVersion
    ? releaseVersion(settings.appVersion) + " → " + notesVersion
    : notesVersion;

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
      <Card className="@container/product">
        <div className="product-identity">
          <AppLogo className="product-mark" />
          <div>
            <div className="product-heading">
              <h2>TaskbarLyrics</h2>
              {settings?.appVersion && <span>{releaseVersion(settings.appVersion)}</span>}
            </div>
            <p>{t("UI_AboutTagline")}</p>
            <small>by ANYNC</small>
          </div>
        </div>

        {/* Update Status Strip */}
        <div
          id="aboutUpdateSection"
          data-update-state={status}
          className="border-t border-border bg-[color-mix(in_oklch,var(--foreground)_2.5%,var(--card))]"
        >
          <div className="about-update-row">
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
                ref={notesButton}
                disabled={status === "checking"}
                className="min-h-[34px] rounded-[var(--radius-sm)] px-3 text-[12px] font-semibold text-muted-foreground hover:bg-secondary hover:text-foreground"
                onClick={() => canViewNotes ? setUpdateNotesVersion(version) : openLink(repoUrl + "/releases")}
              >
                {canViewNotes ? t("Update_ViewNotes") : <>{t("Update_Notes")}<OutboundIcon /></>}
              </Button>

              <Button
                id="checkUpdateButton"
                type="button"
                hidden={operationInProgress || showDirectUpdate || showManualPrimary}
                disabled={busy}
                className="min-h-[34px] rounded-[var(--radius-sm)] px-3 text-[12px] font-semibold"
                onClick={() => {
                  manualCheck.current = true;
                  checkForUpdates();
                }}
              >
                {t("UI_CheckForUpdates")}
              </Button>

              {showManualButton && (
                <Button
                  id="updateManualButton"
                  type="button"
                  variant={showManualPrimary ? "default" : "ghost"}
                  className="min-h-[34px] rounded-[var(--radius-sm)] px-3 text-[12px] font-semibold"
                  onClick={() => openLink(releaseUrl)}
                >
                  {t("Update_ManualDownload")}<OutboundIcon />
                </Button>
              )}

              {showDirectUpdate && (
                <Button
                  id="updateDirectButton"
                  type="button"
                  className="min-h-[34px] rounded-[var(--radius-sm)] px-3 text-[12px] font-semibold"
                  onClick={download}
                >
                  {t(canRetryInline ? "UI_Retry" : "Update_Download")}
                </Button>
              )}
            </div>
          </div>

          {operationInProgress && (
            <div id="updateInlineOperation" className="flex flex-wrap items-center gap-x-3 gap-y-2 px-5 pb-3.5 text-[12px] text-muted-foreground">
              <Progress
                value={downloadProgress}
                aria-label={t("Update_DownloadProgress")}
                className="h-1.5 flex-1"
              />
              {hasPercent && (
                <span className="ui-caption tabular-nums whitespace-nowrap text-muted-foreground">
                  {Math.round(updateStatus.progressPercent ?? 0)}%
                </span>
              )}
              {sizeLabel && (
                <span className="ui-caption tabular-nums whitespace-nowrap text-muted-foreground">
                  {sizeLabel}
                </span>
              )}
              {transferring && updateStatus.canCancel && (
                <Button
                  type="button"
                  variant="ghost"
                  size="compact"
                  className="px-2"
                  onClick={cancel}
                >
                  {t("UI_Cancel")}
                </Button>
              )}
            </div>
          )}
        </div>
      </Card>

      <AboutDetails repoUrl={repoUrl} />

      <Dialog open={notesDialogOpen} onOpenChange={(open) => { if (!open) closeNotes(); }}>
        <DialogContent
          className="release-notes-dialog"
          showCloseButton={false}
          onCloseAutoFocus={(event) => {
            event.preventDefault();
            notesButton.current?.focus({ preventScroll: true });
          }}
          onOpenAutoFocus={(event) => {
            if (!(event.currentTarget instanceof HTMLElement)) return;
            event.preventDefault();
            event.currentTarget.focus({ preventScroll: true });
          }}
        >
          <DialogHeader className="release-notes-header">
            <DialogTitle>{t("Update_DialogTitle")}</DialogTitle>
            <DialogDescription className={notesRange ? "release-notes-version" : "sr-only"}>
              {notesRange || statusTitle}
            </DialogDescription>
            {canDownload && releaseUrl && (
              <Button className="release-page" variant="ghost" size="sm" onClick={() => openLink(releaseUrl)}>
                {t("Update_ReleasePage")}<OutboundIcon />
              </Button>
            )}
          </DialogHeader>
          <div
            key={version}
            className="release-notes-body"
            ref={resumeReading}
            onScroll={(event) => { readingPosition.current = { version, top: event.currentTarget.scrollTop }; }}
            tabIndex={0}
            role="region"
            aria-label={t("Update_Notes")}
          >
            {!sanitizedNotes.hasContent && updateStatus.notesComplete !== false && (
              <p role="status">{t(updateStatus.notesComplete === null ? "Update_NotesLoading" : "Update_NoNotes")}</p>
            )}
            {updateStatus.notesComplete === false && (
              <p className="release-notes-warning">{t("Update_NotesIncomplete")}</p>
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
            />
          </div>
          <DialogFooter className="release-notes-footer">
            <div className="flow-state">
              {operationInProgress ? (
                <>
                  <div className="flow-line">
                    <span role="status">{progressLabel}</span>
                    {hasPercent && <span>{Math.round(updateStatus.progressPercent ?? 0)}%</span>}
                  </div>
                  <Progress value={downloadProgress} aria-label={t("Update_DownloadProgress")} />
                </>
              ) : (
                <span role="status" className={failed ? "text-destructive" : undefined}>
                  {reasonText || (status === "canceled" || failed ? statusTitle : sizeLabel)}
                </span>
              )}
            </div>
            <div className="flow-actions">
              {operationInProgress ? (
                <>
                  {transferring && updateStatus.canCancel && (
                    <Button size="sm" variant="ghost" onClick={cancel}>{t("Update_CancelDownload")}</Button>
                  )}
                  <Button size="sm" variant="outline" onClick={closeNotes}>{t("Update_Hide")}</Button>
                </>
              ) : (
                <>
                  <Button size="sm" variant="ghost" onClick={closeNotes}>{t("Update_Later")}</Button>
                  {showDirectUpdate ? (
                    <Button size="sm" onClick={download}>
                      {t(canRetryInline ? "Update_RetryRestart" : "Update_Download")}
                    </Button>
                  ) : releaseUrl && (
                    <Button size="sm" onClick={() => openLink(releaseUrl)}>
                      {t("UI_OpenReleasePage")}<OutboundIcon />
                    </Button>
                  )}
                </>
              )}
            </div>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </div>
  );
}
