import { t } from "@/lib/i18n";

export type CompatibilityLevel = "supported" | "setup" | "limited" | "conditional" | "unknown";

export interface PlayerCompatibilityProfile {
  id: string;
  name: string;
  icon: string;
  search?: string;
  requiresAdding?: boolean;
  level: CompatibilityLevel;
  label: string;
  information: string;
  progress: string;
  preparation: string;
  summary: string;
  guideSummary?: string;
  guideLabel?: string;
  guideLevel?: CompatibilityLevel;
  extensionGuide?: string;
  detailsLabel?: string;
  steps?: string[];
  link?: string;
  linkLabel?: string;
  note?: string;
}

const SOURCE_PROFILE_MAP = new Map<string, string>([
  ["applemusic", "applemusic"],
  ["appleinc.applemusicwin_nzyj5cx40ttqa!app", "applemusic"],
  ["汽水音乐", "sodamusic"],
  ["sodamusic", "sodamusic"],
  ["com.soda.music", "sodamusic"],
  ["foobar2000", "foobar2000"],
  ["foobar2000.exe", "foobar2000"],
]);

function buildProfiles(): Record<string, Omit<PlayerCompatibilityProfile, "id">> {
  return {
    netease: {
      name: t("UI_NetEaseCloudMusic"),
      icon: "网易云音乐.png",
      search: "netease cloudmusic wangyiyun",
      level: "setup",
      label: t("UI_SetupRequired"),
      information: t("UI_Supported"),
      progress: t("UI_Supported"),
      preparation: "inflink-rs",
      guideSummary: t("UI_GuideNetease"),
      summary: t("UI_InstallInflinkRsToEnableLyricSynchronization"),
      detailsLabel: t("UI_SetupSteps"),
      steps: [
        t("UI_CheckVersionCompatibilityAndInstallBetterNCMUsingItsOfficial"),
        t("UI_InstallInflinkRsFromThePluginStoreThenRestart"),
      ],
      link: "https://github.com/apoint123/inflink-rs",
      linkLabel: t("UI_OfficialSetupGuide"),
      note: t("UI_CheckTheOfficialGuideForThirdPartyPluginRequirements"),
    },
    qqmusic: {
      name: t("UI_QQMusic"),
      icon: "QQ音乐.png",
      search: "qqmusic",
      level: "supported",
      label: t("UI_Supported"),
      information: t("UI_Supported"),
      progress: t("UI_Supported"),
      preparation: t("UI_NoSetupNeeded"),
      guideSummary: t("UI_GuideDirect"),
      extensionGuide: t("UI_GuideQQExtensions"),
      summary: t("UI_QqMusicCompatibilitySummary"),
    },
    kugou: {
      name: t("UI_KugouMusic"),
      icon: "酷狗音乐.png",
      search: "kugou",
      level: "limited",
      label: t("UI_LimitedSupport"),
      information: t("UI_Supported"),
      progress: t("UI_LimitedSupport"),
      preparation: t("UI_EnableKugouSystemPlaybackControls"),
      guideSummary: t("UI_GuideKugou"),
      extensionGuide: t("UI_GuideKugouExtensions"),
      summary: t("UI_KugouCompatibilitySummary"),
    },
    spotify: {
      name: "Spotify",
      icon: "spotify.png",
      level: "supported",
      label: t("UI_Supported"),
      information: t("UI_Supported"),
      progress: t("UI_Supported"),
      preparation: t("UI_NoSetupNeeded"),
      guideSummary: t("UI_GuideDirect"),
      summary: t("UI_FullySupportedJustStartPlaying"),
    },
    applemusic: {
      name: "Apple Music",
      icon: "Apple Music.png.png",
      search: "applemusic 苹果音乐",
      level: "supported",
      label: t("UI_Supported"),
      information: t("UI_Supported"),
      progress: t("UI_Imprecise"),
      preparation: t("UI_NoSetupNeeded"),
      guideSummary: t("UI_GuideApple"),
      guideLevel: "limited",
      guideLabel: t("UI_GuideSyncDrift"),
      summary: t("UI_PlaybackIsSupportedButTimelineDataIsImprecise"),
    },
    sodamusic: {
      name: t("UI_SodaMusic"),
      icon: "Soda Music.png",
      search: "soda music qishui",
      level: "supported",
      label: t("UI_Supported"),
      information: t("UI_Supported"),
      progress: t("UI_Supported"),
      preparation: t("UI_NoSetupNeeded"),
      guideSummary: t("UI_GuideDirect"),
      summary: t("UI_FullySupportedJustStartPlaying"),
    },
    foobar2000: {
      name: "foobar2000",
      icon: "Foobar2000.png",
      search: "foobar foobra2000",
      level: "setup",
      label: t("UI_SetupRequired"),
      information: t("UI_Supported"),
      progress: t("UI_Supported"),
      preparation: "foo_mediacontrol",
      guideSummary: t("UI_GuideFoobar"),
      summary: t("UI_InstallFooMediacontrolToProvideTimelineData"),
      detailsLabel: t("UI_SetupSteps"),
      steps: [
        t("UI_GetTheFooMediacontrolPluginMatchingYourFoobar2000Version"),
        t("UI_FollowTheProjectInstructionsToInstallThePluginAnd"),
      ],
      link: "https://github.com/ungive/foo_mediacontrol",
      linkLabel: t("UI_OfficialPluginGuide"),
      note: t("UI_CheckTheProjectGuideForThirdPartyPluginRequirements"),
    },
    browser: {
      name: t("UI_Browser"),
      icon: "Browser.png",
      search: "browser chrome edge firefox",
      level: "conditional",
      label: t("UI_DependsOnTheWebsite"),
      information: t("UI_DependsOnTheWebsite"),
      progress: t("UI_DependsOnTheWebsite"),
      preparation: t("UI_SystemMediaSession"),
      guideSummary: t("UI_GuideBrowser"),
      summary: t("UI_TheWebsiteMustProvideCompleteMediaInformationAndPlayback"),
    },
    other: {
      name: t("UI_OtherPlayer"),
      icon: "Presets/music-player.svg",
      requiresAdding: true,
      level: "unknown",
      label: t("UI_Unverified"),
      information: t("UI_Unverified"),
      progress: t("UI_Unverified"),
      preparation: t("UI_SystemMediaSession"),
      guideSummary: t("UI_GuideOther"),
      summary: t("UI_SynchronizationRequiresAPlayerThatProvidesCompleteSystemMedia"),
      detailsLabel: t("UI_HowToCheck"),
      steps: [
        t("UI_PlayASongThenSelectItsMediaSessionIn"),
        t("UI_CheckTrackInformationAndProgressInAdvancedSMTCTimeline"),
      ],
    },
  };
}

export function resolveSourceProfile(sourceAppUserModelId: unknown): string {
  return typeof sourceAppUserModelId === "string"
    ? SOURCE_PROFILE_MAP.get(sourceAppUserModelId.trim().toLowerCase()) ?? "other"
    : "other";
}

export function getCompatibilityProfile(playerId: string): PlayerCompatibilityProfile {
  const profiles = buildProfiles();
  if (Object.prototype.hasOwnProperty.call(profiles, playerId)) {
    return { id: playerId, ...profiles[playerId] };
  }
  return { id: "other", ...profiles.other };
}

export function getCompatibilityPlayers(): PlayerCompatibilityProfile[] {
  const profiles = buildProfiles();
  return Object.entries(profiles).map(([id, profile]) => ({ id, ...profile }));
}

export function playerIconAssetUrl(relativeIconPath: string): string {
  return `/Assets/PlayerIcons/${relativeIconPath}`;
}
