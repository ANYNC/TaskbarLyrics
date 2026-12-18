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
        <DialogContent showCloseButton={false} className="sm:max-w-[420px]">
          <DialogHeader>
            <DialogTitle>{t("UI_EnableSystemAudioSpectrum")}</DialogTitle>
            <DialogDescription className="text-xs leading-relaxed">
              {t("UI_TaskbarLyricsNeedsSpeakerOrHeadphoneOutputToGenerateThe")}
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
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
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {/* System Audio Capture Failure Dialog */}
      <Dialog open={failureDialogOpen} onOpenChange={setFailureDialogOpen}>
        <DialogContent showCloseButton={false} className="sm:max-w-[420px]">
          <DialogHeader>
            <DialogTitle>{t("UI_CannotCaptureSystemAudio")}</DialogTitle>
            <DialogDescription className="text-xs leading-relaxed">
              {spectrumCaptureState.message ||
                t("UI_AudioCaptureIsBlockedByWindowsOrSecuritySoftware")}
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button type="button" variant="ghost" size="sm" onClick={disableSpectrum}>
              {t("UI_TurnOffSpectrum")}
            </Button>
            <Button type="button" size="sm" onClick={retrySpectrumCapture}>
              {t("UI_Retry")}
            </Button>
          </DialogFooter>
        </DialogContent>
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
      <DialogContent showCloseButton={false} className="w-[calc(100%-2rem)] max-w-[420px] gap-5 p-5 sm:max-w-[420px]">
        <DialogHeader className="gap-2.5 text-left">
          <DialogTitle className="text-[15px] leading-[22px]">{title}</DialogTitle>
          <DialogDescription className="text-xs leading-5 font-normal text-foreground">
            <span className="block">{impact}</span>
            <span className="mt-1.5 block text-muted-foreground">{note}</span>
          </DialogDescription>
        </DialogHeader>
        <DialogFooter className="flex-row justify-end">
          <Button type="button" variant="ghost" size="sm" className="min-w-[68px] text-xs" onClick={() => onOpenChange(false)}>
            {t("UI_Cancel")}
          </Button>
          <Button id={confirmId} type="button" variant="destructive" size="sm" className="min-w-[68px] text-xs" onClick={onConfirm}>
            {action}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
