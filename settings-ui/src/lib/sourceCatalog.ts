import { formatText, getLocale, t } from "@/lib/i18n";
import { resolveSourceProfile } from "@/lib/playerCompatibility";
import type { LyricProviderPreference, SettingsState } from "@/lib/types";

export interface SourceCatalogItem {
  id: string;
  name: string;
  adapter: string;
  settingKey?: string;
  icon: string;
  presetIconId?: string;
  presetIconColor?: string;
  custom?: boolean;
  defaultOffset: number;
  enabled: boolean;
}

export interface LyricProviderMeta {
  providerId: string;
  name: string;
}

const qqLyricSearchDomains = new Map([
  ["qqmusic", "c.y.qq.com"],
  ["qqmusicv2", "u.y.qq.com"],
]);

export function getSourceCatalogDefaults(): Array<{
  id: string;
  name: string;
  adapter: string;
  settingKey: string;
  icon: string;
}> {
  return [
    {
      id: "qqmusic",
      name: t("UI_QQMusic"),
      adapter: "QQMusic",
      settingKey: "enableQQMusic",
      icon: "/Assets/PlayerIcons/QQ音乐.png",
    },
    {
      id: "netease",
      name: t("UI_NetEaseCloudMusic"),
      adapter: "Netease",
      settingKey: "enableNetease",
      icon: "/Assets/PlayerIcons/网易云音乐.png",
    },
    {
      id: "kugou",
      name: t("UI_KugouMusic"),
      adapter: "Kugou",
      settingKey: "enableKugou",
      icon: "/Assets/PlayerIcons/酷狗音乐.png",
    },
    {
      id: "spotify",
      name: "Spotify",
      adapter: "Spotify",
      settingKey: "enableSpotify",
      icon: "/Assets/PlayerIcons/spotify.png",
    },
    {
      id: "applemusic",
      name: "Apple Music",
      adapter: "AppleMusic",
      settingKey: "enableAppleMusic",
      icon: "/Assets/PlayerIcons/Apple Music.png.png",
    },
    {
      id: "sodamusic",
      name: t("UI_SodaMusic"),
      adapter: "SodaMusic",
      settingKey: "enableSodaMusic",
      icon: "/Assets/PlayerIcons/Soda Music.png",
    },
    {
      id: "foobar2000",
      name: "foobar2000",
      adapter: "Foobar2000",
      settingKey: "enableFoobar2000",
      icon: "/Assets/PlayerIcons/Foobar2000.png",
    },
    {
      id: "browser",
      name: t("UI_Browser"),
      adapter: "Browser",
      settingKey: "enableBrowser",
      icon: "/Assets/PlayerIcons/Browser.png",
    },
  ];
}

export function getLyricProviderDefaults(): LyricProviderMeta[] {
  return [
    { providerId: "QQMusic", name: lyricProviderDisplayName("QQMusic") },
    { providerId: "QQMusicV2", name: lyricProviderDisplayName("QQMusicV2") },
    { providerId: "Kugou", name: t("UI_KugouMusic") },
    { providerId: "Netease", name: t("UI_NetEaseCloudMusic") },
    { providerId: "LRCLIB", name: "LRCLIB" },
  ];
}

export function normalizeLyricProviders(
  items: LyricProviderPreference[] | undefined,
  sourceApp?: string
): LyricProviderPreference[] {
  const defaults = getLyricProviderDefaults();
  if (Array.isArray(items)) {
    const ids = new Set(items.map((item) => item?.providerId));
    if (ids.size === items.length && defaults.filter((item) => ids.has(item.providerId)).length === ids.size) {
      const normalized = items.map((item) => ({ providerId: item.providerId, enabled: item.enabled === true }));
      if (ids.size === defaults.length) return normalized;
      if (ids.size === defaults.length - 1 && !ids.has("QQMusicV2")) {
        const qqIndex = normalized.findIndex((item) => item.providerId === "QQMusic");
        normalized.splice(qqIndex + 1, 0, { providerId: "QQMusicV2", enabled: normalized[qqIndex].enabled });
        return normalized;
      }
    }
  }
  const officialProvider =
    sourceApp && ["QQMusic", "Netease", "Kugou"].includes(sourceApp) ? sourceApp : undefined;
  return defaults
    .sort((a, b) => Number(b.providerId === officialProvider) - Number(a.providerId === officialProvider))
    .map((item) => ({ providerId: item.providerId, enabled: true }));
}

export function buildSourceCatalog(settings: SettingsState | null): SourceCatalogItem[] {
  const defaults = getSourceCatalogDefaults();
  if (!settings) {
    return defaults.map((item) => ({ ...item, defaultOffset: 0, enabled: false }));
  }

  const incomingDefaults = settings.defaultPlayerLyricOffsets ?? {};
  const defaultOffsetFor = (adapter: string): number => {
    const val = Number(incomingDefaults[adapter]);
    return Number.isFinite(val) ? Math.max(-5000, Math.min(5000, Math.round(val))) : 0;
  };

  const customSources = Array.isArray(settings.customPlayerSources)
    ? settings.customPlayerSources
    : [];
  const customProfiles = new Set(
    customSources.map((src) => resolveSourceProfile(src.sourceAppUserModelId))
  );

  const filteredDefaults: SourceCatalogItem[] = defaults
    .filter(
      (src) => !["applemusic", "sodamusic", "foobar2000"].includes(src.id) || !customProfiles.has(src.id)
    )
    .map((src) => ({
      ...src,
      defaultOffset: defaultOffsetFor(src.adapter),
      enabled: Boolean(settings[src.settingKey]),
    }));

  const customItems: SourceCatalogItem[] = customSources.map((src) => ({
    id: `custom-${encodeURIComponent(src.sourceAppUserModelId)}`,
    adapter: src.sourceAppUserModelId,
    name: src.displayName,
    icon: src.iconDataUrl ?? "",
    presetIconId: src.presetIconId ?? "",
    presetIconColor: src.presetIconColor ?? "",
    custom: true,
    defaultOffset: defaultOffsetFor(src.sourceAppUserModelId),
    enabled: src.enabled === true,
  }));

  const allSources = [...filteredDefaults, ...customItems];

  const order = (
    Array.isArray(settings.sourceRecognitionOrder) ? settings.sourceRecognitionOrder : []
  )
    .map((adapter) =>
      typeof adapter === "string"
        ? allSources.find((src) => src.adapter.toLowerCase() === adapter.toLowerCase())?.adapter
        : undefined
    )
    .filter((a): a is string => Boolean(a));

  for (const src of allSources) {
    if (order.includes(src.adapter)) continue;
    const browserIdx = order.indexOf("Browser");
    if (!src.custom && src.id !== "browser" && browserIdx >= 0) {
      order.splice(browserIdx, 0, src.adapter);
    } else {
      order.push(src.adapter);
    }
  }

  return allSources.sort((a, b) => order.indexOf(a.adapter) - order.indexOf(b.adapter));
}

export function sourceDisplayName(source: unknown): string {
  const raw = String(source ?? "");
  const known = getSourceCatalogDefaults().find(
    (item) => item.adapter.toLowerCase() === raw.toLowerCase()
  );
  if (known) return known.name;
  if (raw.toLowerCase() === "local") return t("UI_LocalLyrics");
  return raw || t("UI_UnknownSource");
}

export function lyricProviderDisplayName(source: unknown, fallback?: string): string {
  const domain = qqLyricSearchDomains.get(String(source ?? "").toLowerCase());
  return domain ? `${t("UI_QQMusic")} (${domain})` : fallback ?? sourceDisplayName(source);
}

export function getPlayerOffset(
  settings: SettingsState | null,
  source: Pick<SourceCatalogItem, "adapter" | "defaultOffset">
): number {
  const value = Number(settings?.playerLyricOffsets?.[source.adapter]);
  return Number.isFinite(value)
    ? Math.max(-5000, Math.min(5000, Math.round(value)))
    : source.defaultOffset;
}

export function formatPlayerOffset(value: number): string {
  if (value > 0) return formatText("UI_AdvanceMs", value);
  if (value < 0) return formatText("UI_DelayMs", Math.abs(value));
  return t("UI_InSync");
}

export function normalizeTrackOffset(value: unknown, fallback = 0): number {
  const numeric = Number(value);
  if (!Number.isFinite(numeric)) return fallback;
  return Math.max(-5000, Math.min(5000, Math.round(numeric / 10) * 10));
}

export function formatTrackDuration(seconds: unknown): string {
  const value = Math.max(0, Number(seconds) || 0);
  if (!value) return t("UI_UnknownDuration");
  const minutes = Math.floor(value / 60);
  return `${String(minutes).padStart(2, "0")}:${String(Math.round(value % 60)).padStart(2, "0")}`;
}

export function formatTrackOffsetDate(value: unknown): string {
  if (!value) return "--";
  const date = new Date(String(value));
  if (Number.isNaN(date.getTime())) return "--";
  return new Intl.DateTimeFormat(getLocale(), {
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
  }).format(date);
}
