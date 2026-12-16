import { SettingRow } from "@/components/SettingRow";
import { Monitor, Moon, Sun } from "lucide-react";
import { SegmentedControl } from "@/components/SegmentedControl";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import { Switch } from "@/components/ui/switch";
import { useSettings } from "@/context/SettingsContext";
import { t } from "@/lib/i18n";
import type { ToolWindowTheme } from "@/lib/types";

const AUTO_LANGUAGE_SELECT_VALUE = "__auto__";

function toLanguageSelectValue(value: string): string {
  return value === "" ? AUTO_LANGUAGE_SELECT_VALUE : value;
}

function fromLanguageSelectValue(value: string): string {
  return value === AUTO_LANGUAGE_SELECT_VALUE ? "" : value;
}

export function GeneralPage() {
  const { settings, uiLanguages, commitSetting } = useSettings();
  const currentTheme: ToolWindowTheme = settings?.toolWindowTheme ?? "System";
  const currentLanguage =
    settings?.uiLanguage ?? window.taskbarLyricsInitialUiLanguage ?? uiLanguages[0]?.value ?? "";
  const selectedLanguage =
    uiLanguages.find((lang) => lang.value === currentLanguage) ?? uiLanguages[0] ?? null;
  const selectLanguageValue = selectedLanguage
    ? toLanguageSelectValue(selectedLanguage.value)
    : undefined;

  return (
    <div className="flex flex-col gap-4">
      <Card>
        <CardHeader divided>
          <CardTitle>{t("UI_StartupBackground")}</CardTitle>
          <CardDescription>{t("UI_ManageEverydayTaskbarLyricsBehavior")}</CardDescription>
        </CardHeader>
        <CardContent className="@container grid p-0">
          <SettingRow>
            <label htmlFor="startWithWindowsSwitch" className="text-[13px] font-semibold">
              {t("UI_StartWithWindows")}
            </label>
            <Switch
              id="startWithWindowsSwitch"
              checked={Boolean(settings?.startWithWindows)}
              aria-label={t("UI_StartWithWindows")}
              onCheckedChange={(checked) => commitSetting("startWithWindows", checked)}
            />
          </SettingRow>
        </CardContent>
      </Card>

      <Card>
        <CardHeader divided>
          <CardTitle>{t("UI_AppInterface")}</CardTitle>
          <CardDescription>{t("UI_SetAConsistentThemeForAppTools")}</CardDescription>
        </CardHeader>
        <CardContent className="@container grid p-0">
          <SettingRow wideControl>
            <div className="grid min-w-0 gap-[3px]">
              <strong className="text-[13px] font-semibold">{t("UI_InterfaceTheme")}</strong>
              <small className="ui-description text-muted-foreground">
                {t("UI_ApplyOneThemeToSettingsTheSMTCMonitorSpectrum")}
              </small>
            </div>

            <SegmentedControl
              ariaLabel={t("UI_InterfaceTheme")}
              value={currentTheme}
              className="grid w-full grid-cols-3"
              itemClassName="px-2"
              options={[
                {
                  value: "System",
                  label: t("UI_FollowSystem"),
                  icon: <Monitor className="size-3.5 shrink-0" />,
                },
                {
                  value: "Light",
                  label: t("UI_Light"),
                  icon: <Sun className="size-3.5 shrink-0" />,
                },
                {
                  value: "Dark",
                  label: t("UI_Dark"),
                  icon: <Moon className="size-3.5 shrink-0" />,
                },
              ]}
              onValueChange={(value) => commitSetting("toolWindowTheme", value)}
            />
          </SettingRow>

          {uiLanguages.length > 0 && (
            <SettingRow id="uiLanguageRow" wideControl>
              <strong className="text-[13px] font-semibold">{t("UI_InterfaceLanguage")}</strong>
              <Select
                value={selectLanguageValue}
                onValueChange={(value) => commitSetting("uiLanguage", fromLanguageSelectValue(value))}
              >
                <SelectTrigger
                  aria-label={t("UI_InterfaceLanguage")}
                  className="h-9 w-full rounded-[var(--radius-sm)] border-input bg-secondary text-[12px]"
                >
                  <SelectValue placeholder={t("UI_Select")}>
                    {selectedLanguage?.label}
                  </SelectValue>
                </SelectTrigger>
                <SelectContent>
                  {uiLanguages.map((lang) => {
                    const optionValue = toLanguageSelectValue(lang.value);
                    return (
                      <SelectItem key={optionValue} value={optionValue}>
                        {lang.label}
                      </SelectItem>
                    );
                  })}
                </SelectContent>
              </Select>
            </SettingRow>
          )}
        </CardContent>
      </Card>
    </div>
  );
}
