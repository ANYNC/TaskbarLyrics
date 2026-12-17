import { useRef, type ReactNode } from "react";
import { Check, Info } from "lucide-react";
import { SegmentedControl } from "@/components/SegmentedControl";
import { Badge } from "@/components/ui/badge";
import {
  FALLBACK_SPECTRUM_BARS,
  fallbackDefaultMessage,
  fallbackLineSummary,
  resolveFallbackLinePreview,
} from "@/lib/fallbackRules";
import { formatText, t } from "@/lib/i18n";
import type {
  FallbackLineKind,
  FallbackStateKey,
  LyricsFallbackLine,
  LyricsFallbackState,
} from "@/lib/types";
import { cn } from "@/lib/utils";

function SpectrumBarsPreview() {
  return (
    <div className="flex h-[31px] min-w-0 flex-1 items-center overflow-hidden">
      <div className="inline-flex h-[22px] items-center gap-[2px] opacity-[0.78]" aria-hidden="true">
        {FALLBACK_SPECTRUM_BARS.map((height, index) => (
          <i
            key={index}
            style={{ height: `${height}px` }}
            className="spectrum-bar-item block w-[2px] shrink-0 rounded-full bg-foreground"
          />
        ))}
      </div>
    </div>
  );
}

function PreviewStrip({ className, children }: { className?: string; children: ReactNode }) {
  return (
    <span className={cn(
      "flex min-w-0 items-center gap-2.5 rounded-[7px] border border-border bg-preview-bg py-[5px] pr-2.5 pl-1.5",
      className
    )}>
      <span
        aria-hidden="true"
        className="grid size-[30px] shrink-0 place-items-center rounded-[6px] border border-input bg-secondary text-[11px] font-bold tracking-[0.02em] text-foreground"
      >
        TL
      </span>
      {children}
    </span>
  );
}

export function SpectrumPreview({ className }: { className?: string }) {
  return (
    <PreviewStrip className={className}>
      <SpectrumBarsPreview />
    </PreviewStrip>
  );
}

export function TaskbarMiniPreview({
  className,
  rule,
  stateKey,
  singleLine,
}: {
  rule: LyricsFallbackState;
  stateKey: FallbackStateKey | "textMode";
  singleLine: boolean;
  className?: string;
}) {
  if (rule.useSpectrum) return <SpectrumPreview className={className} />;
  const line1 = resolveFallbackLinePreview(rule.firstLine, stateKey);
  const line2 = resolveFallbackLinePreview(rule.secondLine, stateKey);
  const allEmpty = !line1 && (singleLine || !line2);

  return (
    <PreviewStrip className={className}>
      {allEmpty ? (
        <span className="grid h-[31px] min-w-0 flex-1 items-center">
          <span className="truncate text-xs italic text-subtle">
            {t("UI_FallbackEmptyPreview")}
          </span>
        </span>
      ) : (
        <span
          className={cn(
            "grid min-w-0 flex-1 items-center",
            singleLine ? "grid-rows-[31px]" : "grid-rows-[17px_14px]"
          )}
        >
          <span className="truncate text-xs font-semibold text-foreground">{line1}</span>
          {!singleLine && (
            <span className="truncate text-[11px] text-muted-foreground">{line2}</span>
          )}
        </span>
      )}
    </PreviewStrip>
  );
}

interface LineColumnProps {
  index: 1 | 2;
  lineKey: "firstLine" | "secondLine";
  stateKey: FallbackStateKey | "textMode";
  stateLabel: string;
  line: LyricsFallbackLine;
  dimmed: boolean;
  onChangeKind: (kind: FallbackLineKind) => void;
  onTogglePart: (part: "showTitle" | "showArtist") => void;
  onChangeText: (value: string) => void;
}

function LineColumn({
  index,
  lineKey,
  stateKey,
  stateLabel,
  line,
  dimmed,
  onChangeKind,
  onTogglePart,
  onChangeText,
}: LineColumnProps) {
  const inputRef = useRef<HTMLInputElement>(null);
  const lineLabel = t(lineKey === "firstLine" ? "UI_FallbackFirstLine" : "UI_FallbackSecondLine");
  const textValue = line.customText ?? fallbackDefaultMessage(stateKey);
  const onlyOneMetaSelected = Number(line.showTitle) + Number(line.showArtist) === 1;

  const kinds: readonly { kind: FallbackLineKind; labelKey: string; a11yKey: string }[] = [
    { kind: "Metadata", labelKey: "UI_FallbackMetadata", a11yKey: "UI_FallbackMetadata" },
    { kind: "Text", labelKey: "UI_FallbackCustom", a11yKey: "UI_FallbackEditable" },
    { kind: "None", labelKey: "UI_FallbackNone", a11yKey: "UI_FallbackNone" },
  ];

  const handleKindSelect = (kind: FallbackLineKind, pointer: boolean) => {
    onChangeKind(kind);
    if (kind === "Text" && pointer) {
      requestAnimationFrame(() => inputRef.current?.focus());
    }
  };

  return (
    <fieldset
      data-fallback-line={lineKey}
      className={cn(
        "m-0 grid min-w-0 content-start gap-2.5 border-0 p-0 transition-opacity",
        index === 1 ? "@min-[560px]/editor:pr-3.5" : "border-t border-border pt-3.5 @min-[560px]/editor:border-t-0 @min-[560px]/editor:border-l @min-[560px]/editor:pt-0 @min-[560px]/editor:pl-3.5",
        dimmed && "opacity-55 hover:opacity-90 focus-within:opacity-90"
      )}
    >
      <legend className="mb-2 flex w-full items-center justify-between gap-2 p-0 text-xs font-semibold">
        <span className="inline-flex min-w-0 items-center gap-1.5">
          <span
            aria-hidden="true"
            className="grid size-[17px] shrink-0 place-items-center rounded-[5px] border border-border bg-card text-[11px] font-bold tabular-nums text-muted-foreground"
          >
            {index}
          </span>
          <span>{lineLabel}</span>
        </span>
        {dimmed ? (
          <Badge variant="outline" className="px-1.5 py-0 text-[11px] font-medium text-muted-foreground">
            {t("UI_FallbackHiddenInSingleLine")}
          </Badge>
        ) : (
          <span className="text-[11px] font-medium whitespace-nowrap text-subtle">
            {fallbackLineSummary(line)}
          </span>
        )}
      </legend>

      {/* 3-option animated segmented radio */}
      <SegmentedControl
        size="sm"
        trackVariant="seg"
        thumbSurface="active"
        ariaLabel={`${stateLabel} ${lineLabel}`}
        value={line.kind}
        className="grid w-full grid-cols-3"
        itemClassName="px-1.5"
        options={kinds.map(({ kind, labelKey, a11yKey }) => ({
          value: kind,
          label: t(labelKey),
          ariaLabel: formatText("UI_FallbackControlLabel", stateLabel, lineLabel, t(a11yKey)),
          dataAttributes: { "data-fallback-kind": kind },
        }))}
        onValueChange={(nextKind, source) => handleKindSelect(nextKind as FallbackLineKind, source === "pointer")}
      />

      {/* On-demand sub-control */}
      {line.kind === "Metadata" && (
        <div
          role="group"
          aria-label={`${lineLabel} ${t("UI_FallbackMetadata")}`}
          className="grid grid-cols-2 gap-1.5"
        >
          {(
            [
              ["showTitle", "UI_FallbackTitle"],
              ["showArtist", "UI_Artist"],
            ] as const
          ).map(([part, labelKey]) => {
            const pressed = line[part];
            const disabled = pressed && onlyOneMetaSelected;
            return (
              <button
                key={part}
                type="button"
                data-fallback-part={part}
                aria-pressed={pressed}
                disabled={disabled}
                onClick={() => onTogglePart(part)}
                className={cn(
                  "inline-flex min-h-[34px] min-w-0 items-center gap-2 rounded-[7px] border px-2.5 text-xs font-semibold transition-all outline-none focus-visible:ring-2 focus-visible:ring-ring",
                  pressed
                    ? "border-input bg-card text-foreground shadow-xs"
                    : "border-border bg-background text-muted-foreground hover:border-input hover:bg-nav-hover hover:text-foreground",
                  disabled && "cursor-default"
                )}
              >
                <span
                  aria-hidden="true"
                  className={cn(
                    "grid size-3.5 shrink-0 place-items-center rounded-[4px] border transition-colors",
                    pressed
                      ? "border-primary bg-primary text-primary-foreground"
                      : "border-input bg-transparent"
                  )}
                >
                  <Check
                    className={cn(
                      "size-2.5 stroke-[3] transition-all",
                      pressed ? "scale-100 opacity-100" : "scale-75 opacity-0"
                    )}
                  />
                </span>
                <span className="truncate">{t(labelKey)}</span>
              </button>
            );
          })}
          {onlyOneMetaSelected && (
            <span className="col-span-full ui-caption text-subtle">
              {t("UI_FallbackKeepMetadata")}
            </span>
          )}
        </div>
      )}

      {line.kind === "Text" && (
        <div className="flex items-center rounded-[7px] border border-input bg-background transition-all focus-within:border-ring focus-within:ring-2 focus-within:ring-ring/20">
          <input
            ref={inputRef}
            type="text"
            maxLength={120}
            value={textValue}
            data-fallback-text=""
            placeholder={t("UI_FallbackPlaceholder")}
            aria-label={formatText(
              "UI_FallbackControlLabel",
              stateLabel,
              lineLabel,
              t("UI_FallbackEditable")
            )}
            onChange={(event) => onChangeText(event.target.value)}
            className="min-h-[32px] min-w-0 flex-1 border-0 bg-transparent pr-2 pl-2.5 text-xs text-foreground outline-none placeholder:text-subtle"
          />
          <span
            aria-hidden="true"
            className="pr-2 text-[11px] whitespace-nowrap tabular-nums text-subtle"
          >
            {textValue.length}/120
          </span>
        </div>
      )}

      {line.kind === "None" && (
        <div className="flex min-h-[34px] items-center rounded-[7px] border border-dashed border-border px-2.5 text-xs text-subtle">
          {t("UI_FallbackEmptyLine")}
        </div>
      )}
    </fieldset>
  );
}

export function FallbackLineEditor({
  stateKey,
  stateLabel,
  rule,
  singleLine,
  onMutateLine,
}: {
  stateKey: FallbackStateKey | "textMode";
  stateLabel: string;
  rule: LyricsFallbackState;
  singleLine: boolean;
  onMutateLine: (
    lineKey: "firstLine" | "secondLine",
    mutator: (line: LyricsFallbackLine) => void
  ) => void;
}) {
  return (
    <div className={cn(
      "@container/editor",
      stateKey === "textMode" && "pt-4"
    )}>
      <div className="grid grid-cols-1 gap-3.5 @min-[560px]/editor:grid-cols-2 @min-[560px]/editor:gap-0">
        <LineColumn
          index={1}
          lineKey="firstLine"
          stateKey={stateKey}
          stateLabel={stateLabel}
          line={rule.firstLine}
          dimmed={false}
          onChangeKind={(kind) => onMutateLine("firstLine", (l) => { l.kind = kind; })}
          onTogglePart={(part) =>
            onMutateLine("firstLine", (l) => {
              l.kind = "Metadata";
              l[part] = !l[part];
              if (!l.showTitle && !l.showArtist) l[part] = true;
            })
          }
          onChangeText={(value) =>
            onMutateLine("firstLine", (l) => {
              l.kind = "Text";
              l.customText = value;
            })
          }
        />
        <LineColumn
          index={2}
          lineKey="secondLine"
          stateKey={stateKey}
          stateLabel={stateLabel}
          line={rule.secondLine}
          dimmed={singleLine}
          onChangeKind={(kind) => onMutateLine("secondLine", (l) => { l.kind = kind; })}
          onTogglePart={(part) =>
            onMutateLine("secondLine", (l) => {
              l.kind = "Metadata";
              l[part] = !l[part];
              if (!l.showTitle && !l.showArtist) l[part] = true;
            })
          }
          onChangeText={(value) =>
            onMutateLine("secondLine", (l) => {
              l.kind = "Text";
              l.customText = value;
            })
          }
        />
      </div>

      {singleLine && (
        <p className="mt-3 mb-0 flex items-center gap-2 text-[11.5px] text-subtle">
          <Info className="size-3.5 shrink-0 text-subtle" />
          <span>{t("UI_FallbackSingleLineNote")}</span>
        </p>
      )}
    </div>
  );
}
