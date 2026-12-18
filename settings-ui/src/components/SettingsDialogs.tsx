import type { ReactNode } from "react";
import { Button } from "@/components/ui/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { useSettings } from "@/context/SettingsContext";
import { t } from "@/lib/i18n";

function SettingsDialogContent({ title, description, children, onOpenAutoFocus }: {
  title: string;
  description: ReactNode;
  children: ReactNode;
  onOpenAutoFocus?: (event: Event) => void;
}) {
  return (
    <DialogContent
      showCloseButton={false}
      onOpenAutoFocus={onOpenAutoFocus}
      className="w-[calc(100%-2rem)] max-w-[420px] gap-5 p-5 sm:max-w-[420px]"
    >
      <DialogHeader className="gap-2.5 text-left">
        <DialogTitle className="text-[15px] leading-[22px]">{title}</DialogTitle>
        <DialogDescription className="text-xs leading-5">{description}</DialogDescription>
      </DialogHeader>
      <DialogFooter className="flex-row flex-wrap justify-end max-[351px]:flex-col-reverse [&>button]:min-w-[72px]">
        {children}
      </DialogFooter>
    </DialogContent>
  );
}

export function SettingsDialogs() {
  const {
    pendingConsent,
    confirmSpectrumConsent,
    cancelSpectrumConsent,
    failureDialogOpen,
    setFailureDialogOpen,
    spectrumCaptureState,
    retrySpectrumCapture,
    disableSpectrum,
    restoreDialogOpen,
    setRestoreDialogOpen,
    confirmRestoreDefaults,
    clearCacheDialogOpen,
    setClearCacheDialogOpen,
    confirmClearCache,
  } = useSettings();

  return (
    <>
      {/* System Audio Consent Dialog */}
      <Dialog
        open={pendingConsent !== null}
        onOpenChange={(open) => {
          if (!open) cancelSpectrumConsent();
        }}
      >
        <SettingsDialogContent
          title={t("UI_EnableSystemAudioSpectrum")}
          description={t("UI_TaskbarLyricsNeedsSpeakerOrHeadphoneOutputToGenerateThe")}
        >
          <Button type="button" variant="ghost" size="sm" onClick={cancelSpectrumConsent}>
            {t("UI_NotNow")}
          </Button>
          <Button
            id="confirmSpectrumAudioAccess"
            type="button"
            size="sm"
            onClick={confirmSpectrumConsent}
          >
            {t("UI_EnableSpectrum")}
          </Button>
        </SettingsDialogContent>
      </Dialog>

      {/* System Audio Capture Failure Dialog */}
      <Dialog open={failureDialogOpen} onOpenChange={setFailureDialogOpen}>
        <SettingsDialogContent
          title={t("UI_CannotCaptureSystemAudio")}
          description={spectrumCaptureState.message || t("UI_AudioCaptureIsBlockedByWindowsOrSecuritySoftware")}
          onOpenAutoFocus={(event) => {
            // Capture can fail asynchronously while the user is pressing Enter.
            if (!(event.currentTarget instanceof HTMLElement)) return;
            event.preventDefault();
            event.currentTarget.focus({ preventScroll: true });
          }}
        >
          <Button type="button" variant="ghost" size="sm" onClick={disableSpectrum}>
            {t("UI_TurnOffSpectrum")}
          </Button>
          <Button type="button" size="sm" onClick={retrySpectrumCapture}>
            {t("UI_Retry")}
          </Button>
        </SettingsDialogContent>
      </Dialog>

      <MaintenanceDialog
        open={restoreDialogOpen}
        onOpenChange={setRestoreDialogOpen}
        title={t("UI_RestoreDefaultSettings")}
        impact={t("UI_ResetDefaultsImpact")}
        note={t("UI_ResetDefaultsNote")}
        action={t("UI_RestoreDefaults")}
        confirmId="confirmRestore"
        onConfirm={confirmRestoreDefaults}
      />
      <MaintenanceDialog
        open={clearCacheDialogOpen}
        onOpenChange={setClearCacheDialogOpen}
        title={t("UI_ClearLyricAndCoverCache")}
        impact={t("UI_ClearCacheImpact")}
        note={t("UI_ClearCacheNote")}
        action={t("UI_ClearCache")}
        confirmId="confirmClear"
        onConfirm={confirmClearCache}
      />
    </>
  );
}

function MaintenanceDialog({
  open, onOpenChange, title, impact, note, action, confirmId, onConfirm,
}: {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  title: string;
  impact: string;
  note: string;
  action: string;
  confirmId: string;
  onConfirm: () => void;
}) {
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <SettingsDialogContent
        title={title}
        description={
          <>
            <span className="block text-foreground">{impact}</span>
            <span className="mt-1.5 block">{note}</span>
          </>
        }
      >
        <Button type="button" variant="ghost" size="sm" className="text-xs" onClick={() => onOpenChange(false)}>
          {t("UI_Cancel")}
        </Button>
        <Button id={confirmId} type="button" variant="destructive" size="sm" className="text-xs" onClick={onConfirm}>
          {action}
        </Button>
      </SettingsDialogContent>
    </Dialog>
  );
}
