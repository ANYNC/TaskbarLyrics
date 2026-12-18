import type { ReactNode } from "react";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { AlignCenter, AlignLeft, AlignRight, EyeOff } from "lucide-react";
import { SettingsGroup } from "@/components/SettingsGroup";
import { SegmentedControl, type SegmentedOption } from "@/components/SegmentedControl";
import { CardContent } from "@/components/ui/card";
import { t } from "@/lib/i18n";

type CoverChoice = "Left" | "Right" | "Hidden";

interface LayoutProps {
  fontFamily: string;
  fontWeight: string;
  fonts: { value: string; label: string }[];
  onFontChange: (value: string) => void;
  onWeightChange: (value: string) => void;
  children: ReactNode;
  singleLine: boolean;
  alignment: string;
  cover: CoverChoice;
  onLinesChange: (single: boolean) => void;
  onAlignChange: (value: string) => void;
  onCoverChange: (value: CoverChoice) => void;
}

function LayoutIcon({ kind }: { kind: "single" | "double" | "left" | "right" }) {
  return (
    <svg width="15" height="14" viewBox="0 0 16 14" stroke="currentColor" fill="none"
      strokeWidth="1.4" strokeLinecap="round" aria-hidden="true">
      {kind === "single" || kind === "double" ? (
        <path d={kind === "double" ? "M2 4.5h12M2 9.5h9" : "M2 7h12"} />
      ) : (
        <g transform={kind === "right" ? "translate(16 0) scale(-1 1)" : undefined}>
          <rect x="1" y="4" width="6" height="6" rx="1.2" />
          <path d="M10 5h5M10 9h5" />
        </g>
      )}
    </svg>
  );
}

function LayoutChoice({ label, value, options, onChange }: {
  label: string;
  value: string;
  options: SegmentedOption[];
  onChange: (value: string) => void;
}) {
  return (
    <div className="grid min-w-0 items-center gap-2 @min-[395px]/layout:@max-[692px]/layout:grid-cols-[minmax(72px,1fr)_minmax(0,320px)]">
      <strong className="text-[13px] font-semibold">{label}</strong>
      <SegmentedControl
        ariaLabel={label}
        value={value}
        onValueChange={onChange}
        options={options}
        size="sm"
        trackVariant="seg"
        thumbSurface="active"
        className={options.length === 2 ? "grid w-full grid-cols-2" : "grid w-full grid-cols-3"}
        itemClassName="whitespace-normal leading-tight min-h-7 gap-1.5 px-1 font-medium aria-checked:font-semibold @max-[768px]/layout:gap-1 @max-[768px]/layout:px-0.5 @max-[305px]/layout:text-[11px] @max-[305px]/layout:[&>svg]:hidden [&>svg]:shrink-0"
      />
    </div>
  );
}

export function LyricLayoutGroup(props: LayoutProps) {
  return (
    <SettingsGroup title={t("UI_LyricTypography")}>
      <CardContent className="@container/layout pb-[17px]">
        <div className="mb-3.5 grid gap-3 @min-[395px]/layout:grid-cols-[minmax(0,1.4fr)_minmax(0,1fr)] @min-[692px]/layout:grid-cols-[minmax(0,2fr)_minmax(0,3fr)_minmax(0,3.55fr)] @min-[692px]/layout:gap-3.5 @min-[768px]/layout:gap-5">
          <div className="grid min-w-0 gap-1.5 @min-[692px]/layout:col-span-2">
            <strong className="text-[13px] font-semibold text-foreground">
              {t("UI_Font")}
            </strong>
            <Select
              value={props.fontFamily}
              onValueChange={props.onFontChange}
            >
              <SelectTrigger
                className="h-9 w-full rounded-[var(--radius-sm)] border-input bg-secondary text-[12px]"
                aria-label={t("UI_Font")}
              >
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {props.fonts.map((font) => (
                  <SelectItem key={font.value} value={font.value}>
                    {font.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>

          <div className="grid min-w-0 gap-1.5">
            <strong className="text-[13px] font-semibold text-foreground">
              {t("UI_FontWeight")}
            </strong>
            <Select
              value={props.fontWeight}
              onValueChange={props.onWeightChange}
            >
              <SelectTrigger
                className="h-9 w-full rounded-[var(--radius-sm)] border-input bg-secondary text-[12px]"
                aria-label={t("UI_FontWeight")}
              >
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="Light">{t("UI_Light_5")}</SelectItem>
                <SelectItem value="Normal">{t("UI_FontWeightRegular")}</SelectItem>
                <SelectItem value="Medium">{t("UI_Medium")}</SelectItem>
                <SelectItem value="SemiBold">{t("UI_Semibold")}</SelectItem>
                <SelectItem value="Bold">{t("UI_Bold")}</SelectItem>
              </SelectContent>
            </Select>
          </div>
        </div>
        <div className="grid gap-3 @min-[692px]/layout:grid-cols-[minmax(0,2fr)_minmax(0,3fr)_minmax(0,3.55fr)] @min-[692px]/layout:gap-3.5 @min-[768px]/layout:gap-5">
          <LayoutChoice label={t("UI_LyricLines")} value={props.singleLine ? "single" : "double"}
            options={[
              { value: "double", label: t("UI_TwoLines"), icon: <LayoutIcon kind="double" /> },
              { value: "single", label: t("UI_SingleLine"), icon: <LayoutIcon kind="single" /> },
            ]}
            onChange={(value) => props.onLinesChange(value === "single")}
          />
          <LayoutChoice label={t("UI_LyricAlignment")} value={props.alignment}
            options={[
              { value: "Left", label: t("UI_LeftTop"), icon: <AlignLeft size={14} aria-hidden /> },
              { value: "Center", label: t("UI_Center"), icon: <AlignCenter size={14} aria-hidden /> },
              { value: "Right", label: t("UI_RightBottom"), icon: <AlignRight size={14} aria-hidden /> },
            ]}
            onChange={props.onAlignChange}
          />
          <LayoutChoice label={t("UI_CoverArt")} value={props.cover}
            options={[
              { value: "Left", label: t("UI_LeftAbove"), icon: <LayoutIcon kind="left" /> },
              { value: "Right", label: t("UI_RightBelow"), icon: <LayoutIcon kind="right" /> },
              { value: "Hidden", label: t("UI_Hide"), icon: <EyeOff size={14} aria-hidden /> },
            ]}
            onChange={(value) => props.onCoverChange(value as CoverChoice)}
          />
        </div>
      </CardContent>
      {props.children}
    </SettingsGroup>
  );
}
