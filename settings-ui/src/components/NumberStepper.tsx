import { forwardRef, useEffect, useRef, useState } from "react";
import { Minus, Plus } from "lucide-react";
import { cn } from "@/lib/utils";

interface NumberStepperProps {
  value: number;
  min: number;
  max: number;
  step?: number;
  delta?: number;
  unit?: string;
  size?: "default" | "sm";
  disabled?: boolean;
  inputAriaLabel: string;
  decreaseLabel: string;
  increaseLabel: string;
  onCommit: (value: number) => void;
  className?: string;
  inputClassName?: string;
}

function clamp(val: number, min: number, max: number): number {
  if (!Number.isFinite(val)) return min;
  return Math.min(max, Math.max(min, val));
}

export const NumberStepper = forwardRef<HTMLInputElement, NumberStepperProps>(
  function NumberStepper(
    {
      value,
      min,
      max,
      step = 1,
      delta = 1,
      unit,
      size = "default",
      disabled = false,
      inputAriaLabel,
      decreaseLabel,
      increaseLabel,
      onCommit,
      className,
      inputClassName,
    },
    ref
  ) {
    const isSmall = size === "sm";
    const [draft, setDraft] = useState(String(value));
    const innerRef = useRef<HTMLInputElement | null>(null);

    const setInputRef = (node: HTMLInputElement | null) => {
      innerRef.current = node;
      if (typeof ref === "function") {
        ref(node);
      } else if (ref) {
        ref.current = node;
      }
    };

    useEffect(() => {
      setDraft(String(value));
    }, [value]);

    const commitDraft = () => {
      const parsed = Number(draft);
      const next = Number.isFinite(parsed) ? clamp(parsed, min, max) : value;
      setDraft(String(next));
      onCommit(next);
    };

    return (
      <div
        data-size={size}
        className={cn(
          "inline-flex min-w-0 items-center overflow-hidden rounded-[var(--radius-sm)] border border-input bg-secondary transition-[border-color,box-shadow] focus-within:border-ring focus-within:ring-[3px] focus-within:ring-ring/20",
          isSmall ? "h-8" : "h-9",
          disabled && "pointer-events-none opacity-50",
          className
        )}
      >
        <button
          type="button"
          disabled={disabled || value <= min}
          onClick={() => onCommit(clamp(value - delta, min, max))}
          aria-label={decreaseLabel}
          className={cn(
            "grid h-full shrink-0 place-items-center border-r border-border text-muted-foreground transition-colors hover:bg-surface-hover hover:text-foreground disabled:opacity-40",
            isSmall ? "w-7" : "w-9"
          )}
        >
          <Minus className={isSmall ? "size-3" : "size-3.5"} />
        </button>

        <div
          onClick={() => {
            if (!disabled) innerRef.current?.focus();
          }}
          className={cn(
            "flex h-full min-w-0 flex-1 cursor-text items-center justify-center",
            isSmall ? "px-1.5" : "px-2"
          )}
        >
          <input
            ref={setInputRef}
            type="number"
            min={min}
            max={max}
            step={step}
            inputMode="decimal"
            disabled={disabled}
            value={draft}
            aria-label={inputAriaLabel}
            onChange={(e) => setDraft(e.target.value)}
            onBlur={commitDraft}
            onKeyDown={(e) => {
              if (e.key === "Enter") {
                commitDraft();
              }
            }}
            style={unit ? { width: `${Math.max(2, draft.length)}ch` } : undefined}
            className={cn(
              "h-full border-0 bg-transparent font-mono tabular-nums text-foreground outline-none",
              isSmall ? "text-[11.5px]" : "text-[12px]",
              unit ? "max-w-full min-w-[2ch] text-right" : "w-full min-w-[44px] text-center",
              inputClassName
            )}
          />
          {unit ? (
            <span
              className={cn(
                "ml-1 shrink-0 text-muted-foreground select-none",
                isSmall ? "text-[10.5px]" : "text-[11px]"
              )}
            >
              {unit}
            </span>
          ) : null}
        </div>

        <button
          type="button"
          disabled={disabled || value >= max}
          onClick={() => onCommit(clamp(value + delta, min, max))}
          aria-label={increaseLabel}
          className={cn(
            "grid h-full shrink-0 place-items-center border-l border-border text-muted-foreground transition-colors hover:bg-surface-hover hover:text-foreground disabled:opacity-40",
            isSmall ? "w-7" : "w-9"
          )}
        >
          <Plus className={isSmall ? "size-3" : "size-3.5"} />
        </button>
      </div>
    );
  }
);
