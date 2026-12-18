import { SettingRow } from "@/components/SettingRow";
import { Button } from "@/components/ui/button";
import { SettingsGroup } from "@/components/SettingsGroup";
import { useSettings } from "@/context/SettingsContext";
import { postHostMessage } from "@/lib/bridge";
import { deriveSpectrumDisplayMode } from "@/lib/fallbackRules";
import { t } from "@/lib/i18n";

const maintenanceButtonClass =
  "min-h-9 min-w-[74px] shrink-0 rounded-[var(--radius-sm)] border border-input bg-secondary px-3 text-[12px] font-semibold text-foreground shadow-none hover:bg-surface-hover";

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
      <SettingsGroup title={t("UI_DiagnosticTools")}>
        <SettingRow>
          <div className="grid min-w-0 gap-[3px]">
            <strong className="text-[13px] font-semibold">{t("UI_SMTCTimelineMonitor")}</strong>
            <small className="ui-description text-muted-foreground">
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
        </SettingRow>

        <SettingRow>
          <div className="grid min-w-0 gap-[3px]">
            <strong className="text-[13px] font-semibold">{t("UI_SpectrumTuning")}</strong>
            <small
              id="spectrumTuningDescription"
              className="ui-description text-muted-foreground"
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
        </SettingRow>
      </SettingsGroup>

      <SettingsGroup title={t("UI_DataMaintenance")}>
        <div className="max-[461px]:[&>div]:gap-2.5">
          <SettingRow>
            <div className="grid min-w-0 gap-[3px]">
              <strong className="text-[13px] leading-[19px] font-semibold">{t("UI_LyricCoverCache")}</strong>
              <small className="ui-description text-muted-foreground">
                {t("UI_ClearCacheSummary")}
              </small>
            </div>
            <Button
              id="clearCacheButton"
              type="button"
              variant="secondary"
              className={maintenanceButtonClass}
              onClick={() => setClearCacheDialogOpen(true)}
            >
              {t("UI_ClearCache")}
            </Button>
          </SettingRow>

          <SettingRow>
            <div className="grid min-w-0 gap-[3px]">
              <strong className="text-[13px] leading-[19px] font-semibold">{t("UI_ResetAppSettings")}</strong>
              <small className="ui-description text-muted-foreground">
                {t("UI_ResetDefaultsSummary")}
              </small>
            </div>
            <Button
              id="restoreButton"
              type="button"
              variant="secondary"
              className={maintenanceButtonClass}
              onClick={() => setRestoreDialogOpen(true)}
            >
              {t("UI_RestoreDefaults")}
            </Button>
          </SettingRow>
        </div>
      </SettingsGroup>
    </div>
  );
}
