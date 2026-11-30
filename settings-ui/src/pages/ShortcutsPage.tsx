import { useCallback, useEffect, useState } from "react";
import { RotateCcw, X } from "lucide-react";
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

const SPECIAL_KEYS: Record<string, string> = {
  ArrowLeft: "Left",
  ArrowUp: "Up",
  ArrowRight: "Right",
  ArrowDown: "Down",
  Home: "Home",
  End: "End",
  PageUp: "PageUp",
  PageDown: "PageDown",
  Insert: "Insert",
  Delete: "Delete",
  " ": "Space",
};

function getRecordedHotkey(event: KeyboardEvent): string | null {
  const modifiers: string[] = [];
  if (event.ctrlKey) modifiers.push("Ctrl");
  if (event.altKey) modifiers.push("Alt");
  if (event.shiftKey) modifiers.push("Shift");
  if (modifiers.length === 0) return null;

  const key =
    SPECIAL_KEYS[event.key] ??
    (/^[a-z0-9]$/i.test(event.key)
      ? event.key.toUpperCase()
      : /^F(?:[1-9]|1\d|2[0-4])$/i.test(event.key)
        ? event.key.toUpperCase()
        : null);
  return key ? [...modifiers, key].join("+") : null;
}

function getHotkeyStatusLabel(status: string): string {
  switch (status) {
    case "pending":
      return "";
    case "disabled":
      return t("UI_Off");
    case "unassigned":
      return t("UI_NotSet");
    case "invalid":
      return t("UI_InvalidCombination");
    case "duplicate":
      return t("UI_DuplicateShortcut");
    case "registered":
      return t("UI_Registered");
    case "occupied":
      return t("UI_InUseByWindowsOrAnotherApp");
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
  if (status === "disabled" || status === "unassigned") return "off";
  return "warning";
}

export function ShortcutsPage() {
  const { settings, commitSetting, updateLocalSettings, markApplying } = useSettings();
  const [recordingKey, setRecordingKey] = useState<string | null>(null);
  const [recordingHint, setRecordingHint] = useState<string | null>(null);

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

  const cancelRecording = useCallback(() => {
    setRecordingKey(null);
    setRecordingHint(null);
  }, []);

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

  useEffect(() => {
    if (!recordingKey) return;

    const handleKeyDown = (event: KeyboardEvent) => {
      event.preventDefault();
      event.stopPropagation();
      if (event.key === "Escape") {
        cancelRecording();
        return;
      }
      if (
        !event.ctrlKey &&
        !event.altKey &&
        !event.shiftKey &&
        !event.metaKey &&
        (event.key === "Backspace" || event.key === "Delete")
      ) {
        const key = recordingKey;
        cancelRecording();
        commitBinding(key, "");
        return;
      }
      const binding = getRecordedHotkey(event);
      if (!binding) {
        if (!["Control", "Alt", "Shift", "Meta"].includes(event.key)) {
          setRecordingHint(t("UI_UseCtrlAltOrShift"));
        }
        return;
      }
      const key = recordingKey;
      cancelRecording();
      commitBinding(key, binding);
    };

    const handleBlur = () => cancelRecording();

    window.addEventListener("keydown", handleKeyDown, true);
    window.addEventListener("blur", handleBlur);
    return () => {
      window.removeEventListener("keydown", handleKeyDown, true);
      window.removeEventListener("blur", handleBlur);
    };
  }, [cancelRecording, commitBinding, recordingKey]);

  return (
    <div className="flex flex-col gap-4">
      <Card>
        <CardHeader className="flex flex-row items-center justify-between gap-[18px] border-b border-border">
          <div className="min-w-0">
            <CardTitle>{t("UI_GlobalShortcuts")}</CardTitle>
            <CardDescription className="mt-1">
              {t("UI_KeepsExistingShortcutsWhenOffWithoutRegisteringThemWith")}
            </CardDescription>
          </div>
          <div className="flex shrink-0 items-center gap-2.5">
            <span className="text-[11px] whitespace-nowrap text-subtle">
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

        <CardContent className="grid p-0">
          {/* Hotkey groups (gently dimmed when master switch is off while keeping editability) */}
          <div
            className={cn(
              "grid transition-opacity",
              !masterEnabled && "opacity-50 hover:opacity-85 focus-within:opacity-85"
            )}
          >
            {groups.map((group, groupIdx) => (
              <div key={group.id} className={cn(groupIdx > 0 && "border-t border-border")}>
                {group.title ? (
                  <div className="border-b border-border bg-muted/45 px-[18px] py-1.5 text-[11px] font-semibold tracking-[0.01em] text-muted-foreground">
                    {group.title}
                  </div>
                ) : null}

                <div className="grid divide-y divide-border">
                  {group.items.map((def) => {
                    const isRecording = recordingKey === def.settingKey;
                    const binding = String(settings?.[def.settingKey] ?? "");
                    const rowEnabled = def.isEnabled !== false;
                    const rawStatus =
                      !masterEnabled || !rowEnabled
                        ? "disabled"
                        : !binding
                          ? "unassigned"
                          : settings?.mediaHotkeyStatuses?.[def.statusKey] || "notRegistered";
                    const visualState = getHotkeyVisualState(rawStatus);

                    return (
                      <div
                        key={def.settingKey}
                        className="group/hk grid min-h-[56px] grid-cols-1 items-center gap-3 px-[18px] py-2.5 transition-colors hover:bg-nav-hover/50 md:grid-cols-[minmax(0,1fr)_auto]"
                      >
                        <div className="grid min-w-0 gap-[3px]">
                          <strong
                            className={cn(
                              "truncate text-[13px] font-semibold transition-colors",
                              rowEnabled ? "text-foreground" : "text-muted-foreground"
                            )}
                          >
                            {def.displayName}
                          </strong>
                        </div>

                        <div className="flex flex-wrap items-center justify-end gap-3">
                          {/* Keybinding recorder + tightly paired key actions */}
                          <div className="flex items-center gap-1">
                            <button
                              type="button"
                              data-hotkey-binding={def.settingKey}
                              onClick={() => {
                                if (isRecording) {
                                  cancelRecording();
                                } else {
                                  setRecordingKey(def.settingKey);
                                  setRecordingHint(null);
                                }
                              }}
                              aria-label={`${t("UI_Record")}${def.displayName}${t("UI_Shortcuts")}`}
                              className={cn(
                                "inline-flex h-8 w-[216px] min-w-0 items-center gap-1 overflow-hidden rounded-[var(--radius-sm)] border border-input bg-secondary px-2.5 text-left font-mono text-[12px] text-foreground transition-[border-color,background-color,box-shadow,opacity] duration-150 hover:border-ring/60 hover:bg-surface-hover outline-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring",
                                !rowEnabled && !isRecording && "opacity-50",
                                isRecording &&
                                  "border-ring bg-accent shadow-[0_0_0_3px_color-mix(in_oklab,var(--ring)_20%,transparent)]"
                              )}
                            >
                              {isRecording ? (
                                <>
                                  <span
                                    aria-hidden="true"
                                    className="mr-1 size-2 shrink-0 animate-pulse rounded-full bg-primary"
                                  />
                                  <span className="truncate">
                                    {recordingHint || t("UI_PressAKeyCombination")}
                                  </span>
                                </>
                              ) : binding ? (
                                <span className="flex min-w-0 items-center gap-1 truncate">
                                  {binding.split("+").map((part, idx) => (
                                    <span
                                      key={`${part}-${idx}`}
                                      className="inline-flex items-center gap-1"
                                    >
                                      {idx > 0 && (
                                        <span className="text-[10px] text-muted-foreground">+</span>
                                      )}
                                      <kbd className="rounded border border-border bg-background/85 px-1.5 py-0.5 font-mono text-[11px] leading-none font-medium text-foreground shadow-[0_1px_0_rgba(0,0,0,0.2)]">
                                        {part}
                                      </kbd>
                                    </span>
                                  ))}
                                </span>
                              ) : (
                                <span className="truncate text-muted-foreground">
                                  {t("UI_NotSet")}
                                </span>
                              )}
                            </button>

                            <div className="flex items-center gap-0.5 opacity-40 transition-opacity group-hover/hk:opacity-100 group-focus-within/hk:opacity-100">
                              <Tooltip delayDuration={200}>
                                <TooltipTrigger asChild>
                                  <Button
                                    type="button"
                                    variant="ghost"
                                    size="icon"
                                    className="size-7 rounded-[var(--radius-sm)] text-muted-foreground hover:bg-secondary hover:text-foreground"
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
                                    className="size-7 rounded-[var(--radius-sm)] text-muted-foreground hover:bg-destructive/12 hover:text-destructive disabled:opacity-25"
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

                          {/* Status + far-right Switch aligned vertically with header master switch */}
                          <div className="flex items-center justify-end gap-2.5">
                            <output
                              aria-live="polite"
                              data-state={visualState}
                              className={cn(
                                "inline-flex min-w-[74px] items-center justify-end gap-1.5 text-[11px] whitespace-nowrap",
                                visualState === "ready" && "text-muted-foreground",
                                visualState === "warning" &&
                                  "rounded-full border border-warning/35 bg-warning/12 px-2 py-0.5 font-medium text-warning",
                                (visualState === "off" || visualState === "pending") && "text-subtle"
                              )}
                            >
                              {visualState === "ready" ? (
                                <span
                                  aria-hidden="true"
                                  className="size-1.5 shrink-0 rounded-full bg-success"
                                />
                              ) : null}
                              <span className="truncate">{getHotkeyStatusLabel(rawStatus)}</span>
                            </output>

                            <Switch
                              size="sm"
                              checked={rowEnabled}
                              onCheckedChange={(checked) => toggleHotkeyEnabled(def, checked)}
                              aria-label={`${t("UI_Enable")}${def.displayName}${t("UI_Shortcuts")}`}
                            />
                          </div>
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
