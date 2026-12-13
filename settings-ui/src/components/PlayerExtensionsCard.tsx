import { useEffect, useId, useRef, useState } from "react";
import { AppWindow, ChevronRight, Heart, Pencil, Repeat, RotateCcw } from "lucide-react";
import { HotkeyRecorderButton } from "@/components/HotkeyRecorderButton";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { useSettings } from "@/context/SettingsContext";
import { normalizeTypedHotkey, useHotkeyRecorder } from "@/hooks/useHotkeyRecorder";
import { t } from "@/lib/i18n";
import { cn } from "@/lib/utils";
import { playerExtensionLabels, type PlayerExtensionKind, type PlayerExtensionProfile } from "@/lib/playerExtensions";

function CapabilityIcon({ id }: { id: PlayerExtensionKind }) {
  switch (id) {
    case "openApp":
      return <AppWindow className="size-4 text-foreground/85" aria-hidden="true" />;
    case "playbackOrder":
      return <Repeat className="size-4 text-foreground/85" aria-hidden="true" />;
    case "favorite":
      return <Heart className="size-4 text-foreground/85" aria-hidden="true" />;
  }
}

export function PlayerExtensionsCard({ profile, onCloseSheet }: { profile: PlayerExtensionProfile; onCloseSheet?: () => void }) {
  const { settings, commitSetting, setActivePage } = useSettings();
  const { recordingKey, recordingHint, toggleRecording, cancelRecording } = useHotkeyRecorder(commitSetting);
  const [draft, setDraft] = useState<string | null>(null);
  const [invalid, setInvalid] = useState(false);
  const recorderRef = useRef<HTMLButtonElement | null>(null);
  const shortcut = profile.capabilities.find(({ id }) => id === "favorite")?.shortcut;
  const favoriteHintId = useId();
  const favoriteKey = shortcut?.settingKey ?? "";
  const defaultBinding = shortcut?.defaultValue ?? "";
  const recorded = settings?.[favoriteKey];
  const binding = typeof recorded === "string" ? recorded : defaultBinding;
  const favoriteLabel = t("UI_PlayerFavoriteBinding");
  const isFloating = settings?.useFloatingWindow === true;
  const globalEnabled = isFloating
    ? settings?.showFloatingPlayerExtensions !== false
    : settings?.showPlayerExtensions !== false;
  const panelEnabled = isFloating
    ? settings?.enableFloatingControlPanel !== false
    : settings?.enableControlPanel !== false;
  const activeInPanel = globalEnabled && panelEnabled;

  const focusRecorder = () => {
    requestAnimationFrame(() => recorderRef.current?.focus({ preventScroll: true }));
  };

  useEffect(() => {
    if (draft === null) return;
    const handleEscape = (event: KeyboardEvent) => {
      if (event.key !== "Escape") return;
      event.preventDefault();
      event.stopPropagation();
      setDraft(null);
      setInvalid(false);
      focusRecorder();
    };
    window.addEventListener("keydown", handleEscape, true);
    return () => window.removeEventListener("keydown", handleEscape, true);
  }, [draft]);

  const saveDraft = (value: string, restoreFocus = false) => {
    const normalized = normalizeTypedHotkey(value);
    if (normalized === null) {
      setInvalid(true);
      return;
    }
    setDraft(null);
    setInvalid(false);
    if (normalized !== binding) commitSetting(favoriteKey, normalized);
    if (restoreFocus) focusRecorder();
  };

  const navigateToDisplayArea = () => {
    cancelRecording();
    setDraft(null);
    setInvalid(false);
    onCloseSheet?.();
    setActivePage("displayArea", { focusPlayerExtensions: true });
  };

  const statusDescription = activeInPanel
    ? t("UI_PlayerExtensionsEnabledInPanel")
    : t("UI_PlayerExtensionsGlobalSetting");

  return (
    <section
      aria-label={t("UI_PlayerExtensions")}
      className="shrink-0 overflow-hidden rounded-[var(--radius)] border border-border bg-background"
    >
      <div className="grid gap-1 border-b border-border px-3.5 py-3">
        <div className="flex items-center justify-between gap-2">
          <div className="flex min-w-0 items-center gap-2">
            <h3 className="text-[13px] font-semibold">{t("UI_PlayerExtensions")}</h3>
            <span
              className={cn(
                "inline-flex shrink-0 items-center gap-1 text-[11px] leading-none font-medium",
                activeInPanel ? "text-[var(--success)]" : "text-muted-foreground"
              )}
            >
              <span
                aria-hidden="true"
                className={cn(
                  "size-1.5 rounded-full",
                  activeInPanel ? "bg-[var(--success)]" : "bg-muted-foreground/60"
                )}
              />
              <span>{activeInPanel ? t("UI_Enabled") : t("UI_Off")}</span>
            </span>
          </div>
          <Button
            type="button"
            variant="ghost"
            size="sm"
            className="h-6 shrink-0 gap-0.5 px-1.5 text-[11px] text-muted-foreground hover:text-foreground"
            onClick={navigateToDisplayArea}
          >
            <span>{!activeInPanel ? t("UI_GoToEnable") : t("UI_GoToSettings")}</span>
            <ChevronRight className="size-3.5" aria-hidden="true" />
          </Button>
        </div>
        <p className="text-[11px] leading-[1.45] text-muted-foreground">{statusDescription}</p>
      </div>

      <div className="grid gap-2.5 p-3">
        <div className="grid grid-cols-3 gap-2" role="list" aria-label={t("UI_PlayerExtensions")}>
          {(Object.keys(playerExtensionLabels) as PlayerExtensionKind[]).map((id) => {
            const capability = profile.capabilities.find((item) => id === item.id);
            const supported = capability !== undefined;
            const supportLabel = capability?.shortcut?.addOnly === true
              ? "UI_FavoriteAddOnly"
              : supported ? "UI_CapabilitySupported" : "UI_CapabilityUnsupported";
            return (
              <div
                key={id}
                role="listitem"
                data-extension-capability={id}
                data-supported={supported ? "true" : "false"}
                className={cn(
                  "flex flex-col items-center gap-1.5 rounded-[var(--radius-sm)] border px-2 py-2.5 text-center",
                  supported
                    ? "border-border bg-card/75"
                    : "border-dashed border-border bg-muted/25 opacity-55"
                )}
              >
                <CapabilityIcon id={id} />
                <span className="text-[12px] leading-none font-medium text-foreground">
                  {t(playerExtensionLabels[id])}
                </span>
                <span
                  className={cn(
                    "text-[10px] leading-none",
                    supported ? "text-[var(--success)]" : "text-muted-foreground"
                  )}
                >
                  {t(supportLabel)}
                </span>
              </div>
            );
          })}
        </div>

        {shortcut && (
          <div className="grid gap-1.5 rounded-[var(--radius-sm)] border border-border bg-card/55 p-2.5">
            <span className="text-[12px] font-medium text-muted-foreground">{favoriteLabel}</span>
            <div className="flex min-w-0 items-center gap-1.5">
              {draft === null ? (
                <HotkeyRecorderButton
                  buttonRef={recorderRef}
                  settingKey={favoriteKey}
                  name={favoriteLabel}
                  ariaLabel={`${t("UI_Record")}${favoriteLabel}`}
                  binding={binding}
                  recording={recordingKey === favoriteKey}
                  hint={recordingHint}
                  showTooltip={false}
                  onClick={() => toggleRecording(favoriteKey)}
                  className="w-auto min-w-0 flex-1"
                />
              ) : (
                <Input
                  autoFocus
                  aria-label={favoriteLabel}
                  aria-invalid={invalid}
                  aria-describedby={favoriteHintId}
                  maxLength={64}
                  value={draft}
                  className="h-8 min-w-0 flex-1 font-mono text-[12px]"
                  onChange={(event) => { setDraft(event.target.value); setInvalid(false); }}
                  onBlur={(event) => saveDraft(event.target.value)}
                  onKeyDown={(event) => {
                    if (event.key === "Enter") { event.preventDefault(); saveDraft(event.currentTarget.value, true); }
                  }}
                />
              )}
              {draft === null && (
                <Button
                  type="button"
                  size="icon"
                  variant="outline"
                  className="size-8 shrink-0 border-input bg-secondary text-muted-foreground hover:border-ring/60 hover:bg-surface-hover hover:text-foreground"
                  aria-label={t("UI_PlayerFavoriteEditBinding")}
                  onClick={() => { cancelRecording(); setDraft(binding); setInvalid(false); }}
                >
                  <Pencil className="size-3.5" aria-hidden="true" />
                </Button>
              )}
              <Button
                type="button"
                size="icon"
                variant="outline"
                className="size-8 shrink-0 border-input bg-secondary text-muted-foreground hover:border-ring/60 hover:bg-surface-hover hover:text-foreground"
                aria-label={t("UI_Restore")}
                onMouseDown={(event) => event.preventDefault()}
                onClick={() => { cancelRecording(); setDraft(null); setInvalid(false); commitSetting(favoriteKey, defaultBinding); }}
              >
                <RotateCcw className="size-3.5" aria-hidden="true" />
              </Button>
            </div>
            <small
              id={favoriteHintId}
              role={invalid ? "alert" : undefined}
              className={cn("text-[11px] leading-[1.45]", invalid ? "text-destructive" : "text-muted-foreground")}
            >
              {t(invalid ? "UI_InvalidCombination" : shortcut.hintKey)}
            </small>
          </div>
        )}
      </div>
    </section>
  );
}
