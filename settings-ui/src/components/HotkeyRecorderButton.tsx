import type { Ref } from "react";
import { cn } from "@/lib/utils";
import { t } from "@/lib/i18n";

export function HotkeyRecorderButton({
  settingKey,
  name,
  ariaLabel,
  binding,
  recording,
  hint,
  onClick,
  dimmed,
  className,
  buttonRef,
  showTooltip = true,
  emptyLabel,
}: {
  settingKey: string;
  name: string;
  ariaLabel?: string;
  binding: string;
  recording: boolean;
  hint: string | null;
  onClick: () => void;
  dimmed?: boolean;
  className?: string;
  buttonRef?: Ref<HTMLButtonElement>;
  showTooltip?: boolean;
  emptyLabel?: string;
}) {
  const titleText = recording ? (hint || t("UI_PressAKeyCombination")) : (binding || emptyLabel || t("UI_NotSet"));
  return (
    <button ref={buttonRef} type="button" data-hotkey-binding={settingKey} onClick={onClick}
      aria-label={ariaLabel ?? `${t("UI_Record")}${name}${t("UI_Shortcuts")}`}
      title={showTooltip ? titleText : undefined}
      className={cn(
        "inline-flex h-8 w-[216px] min-w-0 items-center gap-1 overflow-hidden rounded-[var(--radius-sm)] border border-input bg-secondary px-2.5 text-left font-mono text-[12px] text-foreground transition-[border-color,background-color,box-shadow,opacity] duration-150 hover:border-ring/60 hover:bg-surface-hover outline-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring",
        dimmed && !recording && "opacity-50",
        recording && "border-ring bg-accent shadow-[0_0_0_3px_color-mix(in_oklab,var(--ring)_20%,transparent)]",
        className,
      )}>
      {recording ? (
        <>
          <span aria-hidden="true" className="mr-1 size-2 shrink-0 animate-pulse rounded-full bg-primary" />
          <span className="truncate">{hint || t("UI_PressAKeyCombination")}</span>
        </>
      ) : binding ? (
        <span className="flex min-w-0 items-center gap-1 truncate">
          {binding.split("+").map((part, idx) => (
            <span key={`${part}-${idx}`} className="inline-flex items-center gap-1">
              {idx > 0 && <span className="text-[11px] text-muted-foreground">+</span>}
              <kbd className="rounded border border-border bg-background/85 px-1.5 py-0.5 font-mono text-[11px] leading-none font-medium text-foreground shadow-[0_1px_0_rgba(0,0,0,0.2)]">{part}</kbd>
            </span>
          ))}
        </span>
      ) : <span className="truncate text-muted-foreground">{emptyLabel ?? t("UI_NotSet")}</span>}
    </button>
  );
}
