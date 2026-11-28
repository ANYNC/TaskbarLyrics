import { t } from "./i18n";
import type {
  FallbackLineKind,
  FallbackStateKey,
  LyricsFallbackLine,
  LyricsFallbackSettings,
  LyricsFallbackState,
  PrimaryDisplayMode,
  SettingsState,
  SpectrumDisplayMode,
} from "./types";

export const FALLBACK_SPECTRUM_BARS = [
  5, 8, 14, 10, 18, 12, 6, 15, 20, 11, 7, 16, 19, 9, 13, 17, 8, 5, 14, 11, 16, 8, 6, 4,
] as const;

export function createDefaultTextModeRule(): LyricsFallbackState {
  return {
    useSpectrum: false,
    firstLine: { kind: "Metadata", showTitle: true, showArtist: false, customText: null },
    secondLine: { kind: "Metadata", showTitle: false, showArtist: true, customText: null },
  };
}

export function normalizeFallbackLine(
  line: Partial<LyricsFallbackLine> | null | undefined,
  fallback: LyricsFallbackLine
): LyricsFallbackLine {
  const merged = {
    ...fallback,
    ...(line && typeof line === "object" ? line : {}),
  };
  const showArtist = merged.showArtist === true;
  const showTitle = merged.showTitle === true || !showArtist;
  const kind: FallbackLineKind =
    merged.kind === "Metadata" || merged.kind === "Text" || merged.kind === "None"
      ? merged.kind
      : fallback.kind;
  const customText =
    typeof merged.customText === "string"
      ? merged.customText.replace(/\r|\n/g, "").slice(0, 120)
      : merged.customText === null
        ? null
        : fallback.customText;

  return { kind, showTitle, showArtist, customText };
}

export function normalizeFallbackRules(
  rules: Partial<LyricsFallbackSettings> | null | undefined,
  legacy: LyricsFallbackSettings
): LyricsFallbackSettings {
  if (!rules || typeof rules !== "object") return legacy;

  const hasExplicitPrimary =
    rules.primaryMode === "Lyrics" ||
    rules.primaryMode === "Spectrum" ||
    rules.primaryMode === "Text";
  const spectrumWithLyrics = rules.spectrumWithLyrics === true;
  const primaryMode: PrimaryDisplayMode = hasExplicitPrimary
    ? rules.primaryMode!
    : spectrumWithLyrics
      ? "Spectrum"
      : legacy.primaryMode;

  return {
    version: 1,
    primaryMode,
    searching: {
      useSpectrum: false,
      firstLine: normalizeFallbackLine(rules.searching?.firstLine, legacy.searching.firstLine),
      secondLine: normalizeFallbackLine(rules.searching?.secondLine, legacy.searching.secondLine),
    },
    instrumental: {
      useSpectrum:
        rules.instrumental?.useSpectrum === true ||
        (!rules.instrumental && legacy.instrumental.useSpectrum),
      firstLine: normalizeFallbackLine(rules.instrumental?.firstLine, legacy.instrumental.firstLine),
      secondLine: normalizeFallbackLine(
        rules.instrumental?.secondLine,
        legacy.instrumental.secondLine
      ),
    },
    notFound: {
      useSpectrum:
        rules.notFound?.useSpectrum === true || (!rules.notFound && legacy.notFound.useSpectrum),
      firstLine: normalizeFallbackLine(rules.notFound?.firstLine, legacy.notFound.firstLine),
      secondLine: normalizeFallbackLine(rules.notFound?.secondLine, legacy.notFound.secondLine),
    },
    textMode: {
      useSpectrum: false,
      firstLine: normalizeFallbackLine(rules.textMode?.firstLine, legacy.textMode.firstLine),
      secondLine: normalizeFallbackLine(rules.textMode?.secondLine, legacy.textMode.secondLine),
    },
    spectrumWithLyrics,
  };
}

export function getFallbackRules(state: SettingsState | null): LyricsFallbackSettings {
  const makeLine = (kind: FallbackLineKind, artist = false): LyricsFallbackLine => ({
    kind,
    showTitle: true,
    showArtist: artist,
    customText: null,
  });
  const mode = state?.spectrumDisplayMode ?? "Disabled";
  const legacy: LyricsFallbackSettings = {
    version: 1,
    primaryMode: mode === "Always" ? "Spectrum" : "Lyrics",
    searching: {
      useSpectrum: false,
      firstLine: makeLine("Metadata", true),
      secondLine: makeLine(state?.showLyricSearchStatus === false ? "None" : "Text"),
    },
    instrumental: {
      useSpectrum: mode !== "Disabled",
      firstLine: makeLine("Text"),
      secondLine: makeLine("None"),
    },
    notFound: {
      useSpectrum: mode === "Always" || mode === "PureMusicOrNoLyrics",
      firstLine: makeLine("Text"),
      secondLine: makeLine("None"),
    },
    textMode: createDefaultTextModeRule(),
    spectrumWithLyrics: mode === "Always",
  };
  return normalizeFallbackRules(state?.lyricsFallback, legacy);
}

export function deriveSpectrumDisplayMode(rules: LyricsFallbackSettings): SpectrumDisplayMode {
  if (rules.primaryMode === "Spectrum") return "Always";
  if (rules.primaryMode === "Text") return "Disabled";
  const pure = rules.instrumental.useSpectrum;
  const missing = rules.notFound.useSpectrum;
  const lyrics = rules.spectrumWithLyrics;
  if (lyrics && pure && missing) return "Always";
  if (!lyrics && pure && missing) return "PureMusicOrNoLyrics";
  if (!lyrics && pure && !missing) return "PureMusicOnly";
  if (!lyrics && !pure && !missing) return "Disabled";
  return "Custom";
}

export function fallbackDefaultMessage(key: FallbackStateKey | "textMode"): string {
  if (key === "textMode") return "";
  if (key === "searching") return t("UI_SearchingForLyrics");
  if (key === "instrumental") return t("UI_Instrumental");
  return t("Lyrics_NotFound");
}

export function resolveFallbackLinePreview(
  line: LyricsFallbackLine,
  key: FallbackStateKey | "textMode"
): string {
  if (line.kind === "None") return "";
  if (line.kind === "Text") return line.customText ?? fallbackDefaultMessage(key);
  return [
    line.showTitle ? t("UI_FallbackExampleTitle") : "",
    line.showArtist ? t("UI_FallbackExampleArtist") : "",
  ]
    .filter(Boolean)
    .join(" - ");
}

export function fallbackLineSummary(line: LyricsFallbackLine): string {
  if (line.kind === "None") return t("UI_FallbackNone");
  if (line.kind === "Text") return t("UI_FallbackCustom");
  return [line.showTitle ? t("UI_FallbackTitle") : "", line.showArtist ? t("UI_Artist") : ""]
    .filter(Boolean)
    .join(" · ");
}

export function cloneFallbackRules(rules: LyricsFallbackSettings): LyricsFallbackSettings {
  return JSON.parse(JSON.stringify(rules)) as LyricsFallbackSettings;
}
