import type { SourceCatalogItem } from "@/lib/sourceCatalog";

export const playerExtensionLabels = {
  openApp: "UI_OpenApp",
  playbackOrder: "UI_PlayerPlaybackOrder",
  favorite: "UI_PlayerFavorite",
} as const;

export type PlayerExtensionKind = keyof typeof playerExtensionLabels;

export interface PlayerExtensionShortcut {
  settingKey: string;
  defaultValue: string;
  hintKey: string;
  addOnly?: boolean;
}

export interface PlayerExtensionProfile {
  sourceApp: string;
  settingsSourceId: string;
  capabilities: Array<{
    id: PlayerExtensionKind;
    settingKey?: string;
    shortcut?: PlayerExtensionShortcut;
  }>;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

export function readPlayerExtensionProfiles(value: unknown): PlayerExtensionProfile[] {
  if (!Array.isArray(value)) return [];
  return value.flatMap((item): PlayerExtensionProfile[] => {
    if (!isRecord(item) || typeof item.sourceApp !== "string" ||
      typeof item.settingsSourceId !== "string" || !Array.isArray(item.capabilities)) return [];
    const capabilities = item.capabilities.flatMap((entry): PlayerExtensionProfile["capabilities"] => {
      if (!isRecord(entry) || typeof entry.id !== "string" ||
        !Object.hasOwn(playerExtensionLabels, entry.id)) return [];
      const { shortcut } = entry;
      return [{
        id: entry.id as PlayerExtensionKind,
        settingKey: typeof entry.settingKey === "string" ? entry.settingKey : undefined,
        shortcut: entry.id === "favorite" && isRecord(shortcut) && typeof shortcut.settingKey === "string" &&
          typeof shortcut.defaultValue === "string" && typeof shortcut.hintKey === "string"
          ? { settingKey: shortcut.settingKey, defaultValue: shortcut.defaultValue, hintKey: shortcut.hintKey, addOnly: shortcut.addOnly === true }
          : undefined,
      }];
    });
    return capabilities.length ? [{ sourceApp: item.sourceApp, settingsSourceId: item.settingsSourceId, capabilities }] : [];
  });
}

export function findPlayerExtensionProfile(profiles: PlayerExtensionProfile[], source: SourceCatalogItem | null) {
  if (!source) return undefined;
  return profiles.find((profile) => profile.settingsSourceId === source.id) ??
    profiles.find((profile) => profile.sourceApp.toLowerCase() === source.adapter.toLowerCase());
}
