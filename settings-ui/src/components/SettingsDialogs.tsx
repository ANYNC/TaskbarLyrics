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

      {/* Restore Defaults Dialog */}
      <Dialog open={restoreDialogOpen} onOpenChange={setRestoreDialogOpen}>
        <DialogContent showCloseButton={false} className="sm:max-w-[420px]">
          <DialogHeader>
            <DialogTitle>{t("UI_RestoreDefaultSettings")}</DialogTitle>
            <DialogDescription className="text-xs leading-relaxed">
              {t("UI_SettingsWillResetAndApplyImmediatelyExistingSystemAudio")}
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button
              type="button"
              variant="ghost"
              size="sm"
              onClick={() => setRestoreDialogOpen(false)}
            >
              {t("UI_Cancel")}
            </Button>
            <Button
              id="confirmRestore"
              type="button"
              variant="destructive"
              size="sm"
              onClick={confirmRestoreDefaults}
            >
              {t("UI_RestoreDefaults")}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {/* Clear Cache Dialog */}
      <Dialog open={clearCacheDialogOpen} onOpenChange={setClearCacheDialogOpen}>
        <DialogContent showCloseButton={false} className="sm:max-w-[420px]">
          <DialogHeader>
            <DialogTitle>{t("UI_ClearLyricAndCoverCache")}</DialogTitle>
            <DialogDescription className="text-xs leading-relaxed">
              {t("UI_DeletesCachedLyricsCoversAndSavedUseAndRemember")}
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button
              type="button"
              variant="ghost"
              size="sm"
              onClick={() => setClearCacheDialogOpen(false)}
            >
              {t("UI_Cancel")}
            </Button>
            <Button
              id="confirmClear"
              type="button"
              variant="destructive"
              size="sm"
              onClick={confirmClearCache}
            >
              {t("UI_ClearCache")}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  );
}
