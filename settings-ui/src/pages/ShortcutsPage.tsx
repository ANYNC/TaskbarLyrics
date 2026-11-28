import { useCallback, useEffect, useState } from "react";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { Switch } from "@/components/ui/switch";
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

function getHotkeyVisualState(status: string): "ready" | "off" | "warning" {
  if (status === "registered") return "ready";
  if (status === "disabled" || status === "unassigned") return "off";
  return "warning";
}

export function ShortcutsPage() {
  const { settings, commitSetting, updateLocalSettings, markApplying } = useSettings();
  const [recordingKey, setRecordingKey] = useState<string | null>(null);
  const [recordingHint, setRecordingHint] = useState<string | null>(null);

  const masterEnabled = Boolean(settings?.enableGlobalMediaHotkeys);
  const hotkeys = settings?.mediaHotkeys ?? [];

  const cancelRecording = useCallback(() => {
    setRecordingKey(null);
    setRecordingHint(null);
  }, []);

  const commitBinding = useCallback(
    (settingKey: string, binding: string) => {
      updateLocalSettings((prev) => {
        const def = prev.mediaHotkeys?.find((item) => item.settingKey === settingKey);
        const statuses = { ...(prev.mediaHotkeyStatuses ?? {}) };
        if (def) statuses[def.statusKey] = "notRegistered";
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
        statuses[definition.statusKey] = "notRegistered";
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
    (action: string) => {
      cancelRecording();
      markApplying();
      postHostMessage({ type: "resetMediaHotkey", value: action });
    },
    [cancelRecording, markApplying]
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
        <CardHeader className="flex flex-row items-start justify-between gap-[18px] border-b border-border">
          <div className="min-w-0">
            <CardTitle>{t("UI_GlobalShortcuts")}</CardTitle>
            <CardDescription className="mt-1">
              {t("UI_ControlPlaybackAndLyricsDisablingAShortcutKeepsIts")}
            </CardDescription>
          </div>
          <span className="shrink-0 text-[11px] whitespace-nowrap text-subtle">
            {masterEnabled ? t("UI_Enabled") : t("UI_Off")}
          </span>
        </CardHeader>

        <CardContent className="grid p-0">
          {/* Master switch */}
          <div className="grid min-h-[58px] grid-cols-[minmax(0,1fr)_auto] items-center gap-6 border-b border-border px-[18px] py-2.5">
            <div className="grid min-w-0 gap-[3px]">
              <strong className="text-[13px] font-semibold text-foreground">
                {t("UI_EnableGlobalShortcuts")}
              </strong>
              <small className="text-[11px] leading-[1.45] text-muted-foreground">
                {t("UI_KeepsExistingShortcutsWhenOffWithoutRegisteringThemWith")}
              </small>
            </div>
            <Switch
              checked={masterEnabled}
              onCheckedChange={(checked) => commitSetting("enableGlobalMediaHotkeys", checked)}
              aria-label={t("UI_EnableGlobalShortcuts")}
            />
          </div>

          {/* Hotkey list */}
          <div className="grid">
            {hotkeys.map((def) => {
              const isRecording = recordingKey === def.settingKey;
              const binding = String(settings?.[def.settingKey] ?? "");
              const rawStatus =
                !masterEnabled || def.isEnabled === false
                  ? "disabled"
                  : !binding
                    ? "unassigned"
                    : settings?.mediaHotkeyStatuses?.[def.statusKey] || "notRegistered";
              const visualState = getHotkeyVisualState(rawStatus);

              return (
                <div
                  key={def.settingKey}
                  className="grid min-h-[62px] grid-cols-1 items-center gap-[18px] border-b border-border px-[18px] py-2.5 last:border-b-0 md:grid-cols-[minmax(0,1fr)_minmax(300px,490px)]"
                >
                  <div className="grid min-w-0 gap-[3px]">
                    <strong className="text-[13px] font-semibold text-foreground">
                      {def.displayName}
                    </strong>
                  </div>

                  <div className="grid grid-cols-[minmax(142px,1fr)_minmax(104px,auto)_auto] items-center gap-2">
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
                        "inline-flex h-9 min-w-0 items-center gap-1 overflow-hidden rounded-lg border border-input bg-secondary px-2.5 text-left font-mono text-[12px] text-foreground transition-[border-color,background-color,box-shadow] duration-150 hover:border-ring/60 hover:bg-surface-hover outline-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring",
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
                            <span key={`${part}-${idx}`} className="inline-flex items-center gap-1">
                              {idx > 0 && (
                                <span className="text-[10px] text-muted-foreground">+</span>
                              )}
                              <kbd className="rounded border border-border bg-background/80 px-1.5 py-0.5 font-mono text-[11px] leading-none font-medium text-foreground shadow-[0_1px_0_rgba(0,0,0,0.2)]">
                                {part}
                              </kbd>
                            </span>
                          ))}
                        </span>
                      ) : (
                        <span className="truncate text-muted-foreground">{t("UI_NotSet")}</span>
                      )}
                    </button>

                    <output
                      aria-live="polite"
                      data-state={visualState}
                      className={cn(
                        "min-w-0 truncate text-right text-[10px]",
                        visualState === "ready" && "text-[oklch(0.72_0.13_150)]",
                        visualState === "warning" && "text-[oklch(0.76_0.14_80)]",
                        visualState === "off" && "text-muted-foreground"
                      )}
                    >
                      {getHotkeyStatusLabel(rawStatus)}
                    </output>

                    <div className="flex items-center gap-1.5">
                      <Switch
                        checked={def.isEnabled !== false}
                        onCheckedChange={(checked) => toggleHotkeyEnabled(def, checked)}
                        aria-label={`${t("UI_Enable")}${def.displayName}${t("UI_Shortcuts")}`}
                      />
                      <Button
                        type="button"
                        variant="ghost"
                        size="sm"
                        className="h-7 rounded-[var(--radius-sm)] px-[9px] text-[11px] font-semibold text-muted-foreground hover:bg-secondary hover:text-foreground"
                        onClick={() => {
                          cancelRecording();
                          commitBinding(def.settingKey, "");
                        }}
                        aria-label={`${t("UI_Clear")}${def.displayName}${t("UI_Shortcuts")}`}
                      >
                        {t("UI_Clear")}
                      </Button>
                      <Button
                        type="button"
                        variant="ghost"
                        size="sm"
                        className="h-7 rounded-[var(--radius-sm)] px-[9px] text-[11px] font-semibold text-muted-foreground hover:bg-secondary hover:text-foreground"
                        onClick={() => resetHotkey(def.action)}
                        aria-label={`${t("UI_Restore")}${def.displayName}${t("UI_DefaultShortcut")}`}
                      >
                        {t("UI_Restore")}
                      </Button>
                    </div>
                  </div>
                </div>
              );
            })}
          </div>
        </CardContent>
      </Card>
    </div>
  );
}
