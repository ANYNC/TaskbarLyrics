import { useCallback } from "react";
import { RotateCcw, X } from "lucide-react";
import { HotkeyRecorderButton } from "@/components/HotkeyRecorderButton";
import { useHotkeyRecorder } from "@/hooks/useHotkeyRecorder";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { Switch } from "@/components/ui/switch";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { useSettings } from "@/context/SettingsContext";
import { postHostMessage } from "@/lib/bridge";
import { t } from "@/lib/i18n";
import type { MediaHotkeyDefinition } from "@/lib/types";
import { cn } from "@/lib/utils";
import "./ShortcutsPage.css";

function getHotkeyStatusLabel(status: string): string {
  switch (status) {
    case "pending":
      return "";
    case "paused":
      return t("UI_Paused");
    case "disabled":
      return t("UI_Off");
    case "unassigned":
      return t("UI_NotSet");
    case "invalid":
      return t("UI_InvalidCombination");
    case "duplicate":
      return t("UI_ShortcutDuplicate");
    case "registered":
      return t("UI_Registered");
    case "occupied":
      return t("UI_ShortcutInUse");
    case "notRegistered":
    default:
      return t("UI_NotRegistered");
  }
}

const PLAYBACK_HOTKEY_ACTIONS = new Set([
  "TogglePlayPause",
  "PlayPause",
  "PreviousTrack",
  "NextTrack",
  "SeekBackward",
  "SeekForward",
]);

function getHotkeyVisualState(status: string): "ready" | "off" | "pending" | "warning" {
  if (status === "registered") return "ready";
  if (status === "pending") return "pending";
  if (status === "paused" || status === "disabled" || status === "unassigned") return "off";
  return "warning";
}

export function ShortcutsPage() {
  const { settings, commitSetting, updateLocalSettings, markApplying } = useSettings();

  const masterEnabled = Boolean(settings?.enableGlobalMediaHotkeys);
  const hotkeys = settings?.mediaHotkeys ?? [];
  const playbackHotkeys = hotkeys.filter((item) => PLAYBACK_HOTKEY_ACTIONS.has(item.action));
  const lyricsHotkeys = hotkeys.filter((item) => !PLAYBACK_HOTKEY_ACTIONS.has(item.action));
  const groups =
    playbackHotkeys.length > 0 && lyricsHotkeys.length > 0
      ? [
          { id: "playback", title: t("UI_PlaybackControls"), items: playbackHotkeys },
          { id: "lyrics", title: t("UI_LyricsAndDisplayControls"), items: lyricsHotkeys },
        ]
      : [{ id: "all", title: null as string | null, items: hotkeys }];

  const commitBinding = useCallback(
    (settingKey: string, binding: string) => {
      updateLocalSettings((prev) => {
        const def = prev.mediaHotkeys?.find((item) => item.settingKey === settingKey);
        const statuses = { ...(prev.mediaHotkeyStatuses ?? {}) };
        if (def) statuses[def.statusKey] = binding ? "pending" : "unassigned";
        return {
          ...prev,
          [settingKey]: binding,
          mediaHotkeyStatuses: statuses,
        };
      });
      markApplying();
      postHostMessage({ type: "update", key: settingKey, value: binding });
    },
    [markApplying, updateLocalSettings]
  );

  const { recordingKey, recordingHint, toggleRecording, cancelRecording } = useHotkeyRecorder(commitBinding);

  const toggleMasterEnabled = useCallback(
    (checked: boolean) => {
      cancelRecording();
      updateLocalSettings((prev) => {
        const statuses = { ...(prev.mediaHotkeyStatuses ?? {}) };
        for (const def of prev.mediaHotkeys ?? []) {
          const binding = String(prev[def.settingKey] ?? "");
          if (!checked || def.isEnabled === false) {
            statuses[def.statusKey] = "disabled";
          } else if (!binding) {
            statuses[def.statusKey] = "unassigned";
          } else if (statuses[def.statusKey] !== "registered") {
            statuses[def.statusKey] = "pending";
          }
        }
        return {
          ...prev,
          enableGlobalMediaHotkeys: checked,
          mediaHotkeyStatuses: statuses,
        };
      });
      commitSetting("enableGlobalMediaHotkeys", checked);
    },
    [cancelRecording, commitSetting, updateLocalSettings]
  );

  const toggleHotkeyEnabled = useCallback(
    (definition: MediaHotkeyDefinition, checked: boolean) => {
      cancelRecording();
      updateLocalSettings((prev) => {
        const nextHotkeys = (prev.mediaHotkeys ?? []).map((item) =>
          item.settingKey === definition.settingKey ? { ...item, isEnabled: checked } : item
        );
        const statuses = { ...(prev.mediaHotkeyStatuses ?? {}) };
        const binding = String(prev[definition.settingKey] ?? "");
        statuses[definition.statusKey] = !checked
          ? "disabled"
          : binding
            ? "pending"
            : "unassigned";
        return {
          ...prev,
          mediaHotkeys: nextHotkeys,
          mediaHotkeyStatuses: statuses,
        };
      });
      markApplying();
      postHostMessage({
        type: "update",
        key: definition.enabledSettingKey || `${definition.settingKey}Enabled`,
        value: checked,
      });
    },
    [cancelRecording, markApplying, updateLocalSettings]
  );

  const resetHotkey = useCallback(
    (definition: MediaHotkeyDefinition) => {
      cancelRecording();
      updateLocalSettings((prev) => {
        const statuses = { ...(prev.mediaHotkeyStatuses ?? {}) };
        statuses[definition.statusKey] = "pending";
        return {
          ...prev,
          mediaHotkeyStatuses: statuses,
        };
      });
      markApplying();
      postHostMessage({ type: "resetMediaHotkey", value: definition.action });
    },
    [cancelRecording, markApplying, updateLocalSettings]
  );

  return (
    <div className="flex flex-col gap-4">
      <Card>
        <CardHeader divided layout="row" className="items-center">
          <div className="min-w-0">
            <CardTitle>{t("UI_GlobalShortcuts")}</CardTitle>
            <CardDescription className="mt-1">
              {t("UI_KeepsExistingShortcutsWhenOffWithoutRegisteringThemWith")}
            </CardDescription>
          </div>
          <div className="flex shrink-0 items-center gap-2.5">
            <span className="ui-status whitespace-nowrap text-subtle">
              {masterEnabled ? t("UI_Enabled") : t("UI_Off")}
            </span>
            <Switch
              size="sm"
              checked={masterEnabled}
              onCheckedChange={toggleMasterEnabled}
              aria-label={t("UI_EnableGlobalShortcuts")}
            />
          </div>
        </CardHeader>

        <CardContent className="@container p-0">
          {/* Hotkey groups (gently dimmed when master switch is off while keeping editability) */}
          <div
            className={cn(
              "grid transition-opacity",
              !masterEnabled && "opacity-85 hover:opacity-100 focus-within:opacity-100"
            )}
          >
            {groups.map((group, groupIdx) => (
              <div key={group.id} className={cn(groupIdx > 0 && "border-t border-border")}>
                {group.title ? (
                  <div className="shortcut-group-title border-b border-border px-[18px] py-1.5 text-[12px] leading-[18px] font-semibold tracking-[0.01em] text-muted-foreground">
                    {group.title}
                  </div>
                ) : null}

                <div className="grid divide-y divide-border">
                  {group.items.map((def) => {
                    const isRecording = recordingKey === def.settingKey;
                    const binding = String(settings?.[def.settingKey] ?? "");
                    const rowEnabled = def.isEnabled !== false;
                    const rawStatus =
                      !rowEnabled
                        ? "disabled"
                        : !binding
                          ? "unassigned"
                          : !masterEnabled
                            ? "paused"
                            : settings?.mediaHotkeyStatuses?.[def.statusKey] || "notRegistered";
                    const visualState = isRecording ? "pending" : getHotkeyVisualState(rawStatus);
                    const detail = isRecording ? undefined
                      : rawStatus === "occupied" ? t("UI_InUseByWindowsOrAnotherApp")
                      : rawStatus === "duplicate" ? t("UI_DuplicateShortcut")
                      : undefined;

                    return (
                      <div
                        key={def.settingKey}
                        className="shortcut-row transition-colors hover:bg-nav-hover/50"
                      >
                        <strong
                          className={cn(
                            "min-w-0 text-[13px] leading-[19px] font-semibold wrap-anywhere transition-colors",
                            rowEnabled ? "text-foreground" : "text-muted-foreground"
                          )}
                        >
                          {def.displayName}
                        </strong>

                        <div className="contents">
                          {/* Keybinding recorder + tightly paired key actions */}
                          <div className="shortcut-binding">
                            <HotkeyRecorderButton settingKey={def.settingKey} name={def.displayName} binding={binding}
                              emptyLabel={t("UI_ClickToRecord")}
                              className={cn("shortcut-recorder h-auto min-h-8 w-auto flex-1 py-[5px]", (isRecording || !binding) && "font-sans")}
                              recording={isRecording} hint={recordingHint} dimmed={!rowEnabled}
                              onClick={() => toggleRecording(def.settingKey)} />

                            <div className="shortcut-actions flex items-center gap-px">
                              <Tooltip delayDuration={200}>
                                <TooltipTrigger asChild>
                                  <Button
                                    type="button"
                                    variant="ghost"
                                    size="icon"
                                    className="size-7 rounded-[var(--radius-sm)] text-muted-foreground hover:bg-surface-hover hover:text-foreground"
                                    onClick={() => resetHotkey(def)}
                                    aria-label={`${t("UI_Restore")}${def.displayName}${t("UI_DefaultShortcut")}`}
                                  >
                                    <RotateCcw className="size-3.5" />
                                  </Button>
                                </TooltipTrigger>
                                <TooltipContent side="top">{t("UI_Restore")}</TooltipContent>
                              </Tooltip>

                              <Tooltip delayDuration={200}>
                                <TooltipTrigger asChild>
                                  <Button
                                    type="button"
                                    variant="ghost"
                                    size="icon"
                                    disabled={!binding}
                                    className="size-7 rounded-[var(--radius-sm)] text-muted-foreground hover:bg-surface-hover hover:text-destructive disabled:opacity-30"
                                    onClick={() => {
                                      cancelRecording();
                                      commitBinding(def.settingKey, "");
                                    }}
                                    aria-label={`${t("UI_Clear")}${def.displayName}${t("UI_Shortcuts")}`}
                                  >
                                    <X className="size-3.5" />
                                  </Button>
                                </TooltipTrigger>
                                <TooltipContent side="top">{t("UI_Clear")}</TooltipContent>
                              </Tooltip>
                            </div>
                          </div>

                          <output
                            aria-live="polite"
                            data-state={visualState}
                            title={detail}
                            aria-label={detail}
                            className={cn(
                              "ui-status flex min-w-0 items-center gap-1.5 wrap-anywhere",
                              visualState === "warning" ? "text-foreground"
                                : !isRecording && (visualState === "off" || visualState === "pending") ? "text-subtle"
                                : "text-muted-foreground"
                            )}
                          >
                            {visualState === "ready" || visualState === "warning" ? (
                              <span
                                aria-hidden="true"
                                className={cn("size-1.5 shrink-0 rounded-full", visualState === "ready" ? "bg-success" : "bg-warning")}
                              />
                            ) : null}
                            <span>{isRecording ? t("UI_EscToCancel") : getHotkeyStatusLabel(rawStatus)}</span>
                          </output>

                          <Switch
                            size="sm"
                            className="shortcut-toggle"
                            checked={rowEnabled}
                            onCheckedChange={(checked) => toggleHotkeyEnabled(def, checked)}
                            aria-label={`${t("UI_Enable")}${def.displayName}${t("UI_Shortcuts")}`}
                          />
                        </div>
                      </div>
                    );
                  })}
                </div>
              </div>
            ))}
          </div>
        </CardContent>
      </Card>
    </div>
  );
}
