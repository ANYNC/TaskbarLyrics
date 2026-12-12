import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { useSettings } from "@/context/SettingsContext";
import { postHostMessage } from "@/lib/bridge";
import { deriveSpectrumDisplayMode } from "@/lib/fallbackRules";
import { t } from "@/lib/i18n";

export function AdvancedPage() {
  const { settings, fallbackRules, setClearCacheDialogOpen, setRestoreDialogOpen } = useSettings();
  const granted = Boolean(settings?.spectrumAudioAccessGranted);
  const modeEnabled = deriveSpectrumDisplayMode(fallbackRules) !== "Disabled";
  const tuningAvailable = granted && modeEnabled;

  const tuningDescription = tuningAvailable
    ? t("UI_OpenSlidersToAdjustSpectrumParametersLiveChangesSave")
    : granted
      ? t("UI_ChooseASpectrumModeOtherThanOffOnThe")
      : t("UI_EnableTheSpectrumAndAllowSystemAudioCaptureOn");

  return (
    <div className="flex flex-col gap-4">
      <Card>
        <CardHeader className="border-b border-border">
          <CardTitle>{t("UI_DiagnosticTools")}</CardTitle>
          <CardDescription>
            {t("UI_TheseToolsHelpDiagnosePlaybackSynchronizationAndSpectrumIssues")}
          </CardDescription>
        </CardHeader>
        <CardContent className="grid p-0">
          <div className="grid min-h-[58px] grid-cols-[minmax(0,1fr)_auto] items-center gap-6 border-b border-border px-[18px] py-2.5">
            <div className="grid min-w-0 gap-[3px]">
              <strong className="text-[13px] font-semibold">{t("UI_SMTCTimelineMonitor")}</strong>
              <small className="text-[11px] leading-[1.45] text-muted-foreground">
                {t("UI_OpensATemporaryMonitorItStopsRunningWhenClosed")}
              </small>
            </div>
            <Button
              id="smtcMonitorButton"
              type="button"
              variant="secondary"
              className="min-h-[34px] shrink-0 rounded-[var(--radius-sm)] border border-input bg-secondary px-3 text-[12px] font-semibold text-foreground hover:bg-surface-hover"
              onClick={() => postHostMessage({ type: "openSmtcMonitor" })}
            >
              {t("UI_OpenMonitor")}
            </Button>
          </div>

          <div className="grid min-h-[58px] grid-cols-[minmax(0,1fr)_auto] items-center gap-6 px-[18px] py-2.5">
            <div className="grid min-w-0 gap-[3px]">
              <strong className="text-[13px] font-semibold">{t("UI_SpectrumTuning")}</strong>
              <small
                id="spectrumTuningDescription"
                className="text-[11px] leading-[1.45] text-muted-foreground"
              >
                {tuningDescription}
              </small>
            </div>
            <Button
              id="spectrumTuningButton"
              type="button"
              variant="secondary"
              disabled={!tuningAvailable}
              aria-describedby="spectrumTuningDescription"
              className="min-h-[34px] shrink-0 rounded-[var(--radius-sm)] border border-input bg-secondary px-3 text-[12px] font-semibold text-foreground hover:bg-surface-hover"
              onClick={() => postHostMessage({ type: "openSpectrumTuning" })}
            >
              {t("UI_OpenTuning")}
            </Button>
          </div>
        </CardContent>
      </Card>

      <Card>
        <CardHeader className="border-b border-border">
          <CardTitle>{t("UI_DataMaintenance")}</CardTitle>
          <CardDescription>{t("UI_DataMaintenanceDescription")}</CardDescription>
        </CardHeader>
        <CardContent className="grid p-0">
          <div className="grid min-h-[58px] grid-cols-[minmax(0,1fr)_auto] items-center gap-6 border-b border-border px-[18px] py-2.5">
            <div className="grid min-w-0 gap-[3px]">
              <strong className="text-[13px] font-semibold">{t("UI_LyricCoverCache")}</strong>
              <small className="text-[11px] leading-[1.45] text-muted-foreground">
                {t("UI_TheFirstMatchMayBeSlowerAfterClearingSaved")}
              </small>
            </div>
            <Button
              id="clearCacheButton"
              type="button"
              variant="destructive"
              className="min-h-[34px] shrink-0 rounded-[var(--radius-sm)] px-3 text-[12px] font-semibold"
              onClick={() => setClearCacheDialogOpen(true)}
            >
              {t("UI_ClearCache")}
            </Button>
          </div>

          <div className="grid min-h-[58px] grid-cols-[minmax(0,1fr)_auto] items-center gap-6 px-[18px] py-2.5">
            <div className="grid min-w-0 gap-[3px]">
              <strong className="text-[13px] font-semibold">{t("UI_ResetAppSettings")}</strong>
              <small className="text-[11px] leading-[1.45] text-muted-foreground">
                {t("UI_SettingsWillResetAndApplyImmediatelyExistingSystemAudio")}
              </small>
            </div>
            <Button
              id="restoreButton"
              type="button"
              variant="destructive"
              className="min-h-[34px] shrink-0 rounded-[var(--radius-sm)] px-3 text-[12px] font-semibold"
              onClick={() => setRestoreDialogOpen(true)}
            >
              {t("UI_RestoreDefaults")}
            </Button>
          </div>
        </CardContent>
      </Card>
    </div>
  );
}
