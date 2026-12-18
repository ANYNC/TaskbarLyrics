export type PageId =
  | "gettingStarted"
  | "sources"
  | "lyrics"
  | "displayArea"
  | "general"
  | "shortcuts"
  | "trackOffsets"
  | "advanced"
  | "lyricDiagnostics"
  | "about";

export type PrimaryDisplayMode = "Lyrics" | "Spectrum" | "Text";
export type FallbackLineKind = "Metadata" | "Text" | "None";
export type FallbackStateKey = "searching" | "instrumental" | "notFound";
export type SpectrumDisplayMode =
  | "Disabled"
  | "PureMusicOnly"
  | "PureMusicOrNoLyrics"
  | "Always"
  | "Custom";

export type ToolWindowTheme = "System" | "Light" | "Dark";

export interface UiLanguageOption {
  value: string;
  label: string;
}

export interface FontOption {
  value: string;
  label: string;
}

export interface LyricsFallbackLine {
  kind: FallbackLineKind;
  showTitle: boolean;
  showArtist: boolean;
  customText: string | null;
}

export interface LyricsFallbackState {
  useSpectrum: boolean;
  firstLine: LyricsFallbackLine;
  secondLine: LyricsFallbackLine;
}

export interface LyricsFallbackSettings {
  version: number;
  primaryMode: PrimaryDisplayMode;
  searching: LyricsFallbackState;
  instrumental: LyricsFallbackState;
  notFound: LyricsFallbackState;
  textMode: LyricsFallbackState;
  spectrumWithLyrics: boolean;
}

export interface MediaHotkeyDefinition {
  action: string;
  settingKey: string;
  enabledSettingKey?: string;
  statusKey: string;
  displayName: string;
  defaultBinding?: string;
  isEnabled?: boolean;
}

export interface DisplayMonitorInfo {
  id: string;
  name: string;
  width: number;
  height: number;
  isPrimary: boolean;
}

export interface CustomPlayerSource {
  sourceAppUserModelId: string;
  displayName: string;
  enabled: boolean;
  iconDataUrl?: string;
  presetIconId?: string;
  presetIconColor?: string;
}

export interface LyricProviderPreference {
  providerId: string;
  enabled: boolean;
}

export interface LyricRollEasing {
  x1: number;
  y1: number;
  x2: number;
  y2: number;
}

export interface SettingsState {
  appVersion?: string;
  repositoryUrl?: string;
  hasSeenGettingStarted?: boolean;
  startWithWindows?: boolean;
  showLyricsOnStartup?: boolean;
  autoHideWhenNoPlayback?: boolean;
  showLyricTranslation?: boolean;
  showLyricSearchStatus?: boolean;
  lyricMatchScoreThreshold?: number;
  lyricMatchPreferredScoreThreshold?: number;
  enableWordScanning?: boolean;
  lyricRollEasing?: LyricRollEasing;
  lyricRollDurationMs?: number;
  singleLineRollEasing?: LyricRollEasing;
  singleLineRollDurationMs?: number;
  translationRollEasing?: LyricRollEasing;
  translationRollDurationMs?: number;
  singleLineLyrics?: boolean;
  spectrumDisplayMode?: SpectrumDisplayMode;
  spectrumAudioAccessGranted?: boolean;
  lyricsFallback?: LyricsFallbackSettings | null;
  toolWindowTheme?: ToolWindowTheme;
  uiLanguage?: string;
  enableGlobalMediaHotkeys?: boolean;
  mediaHotkeys?: MediaHotkeyDefinition[];
  mediaHotkeyStatuses?: Record<string, string>;
  enableNetease?: boolean;
  enableQQMusic?: boolean;
  enableKugou?: boolean;
  enableSpotify?: boolean;
  enableAppleMusic?: boolean;
  enableSodaMusic?: boolean;
  enableFoobar2000?: boolean;
  enableBrowser?: boolean;
  sourceRecognitionOrder?: string[];
  customPlayerSources?: CustomPlayerSource[];
  playerLyricOffsets?: Record<string, number>;
  defaultPlayerLyricOffsets?: Record<string, number>;
  playerLyricProviders?: Record<string, LyricProviderPreference[]>;
  playerSkipLyricSearch?: Record<string, boolean>;
  enableLocalLyrics?: boolean;
  localMusicFolders?: string[];
  useFloatingWindow?: boolean;
  taskbarEmbeddingAvailable?: boolean;
  taskbarEmbeddingStatus?: string;
  taskbarAvoidanceEnabled?: boolean;
  windowWidth?: number;
  effectiveWindowWidth?: number;
  taskbarMaxWidth?: number;
  taskbarMaxHeight?: number;
  taskbarMaxWindowWidth?: number;
  lyricsLayoutScalePercent?: number;
  floatingLyricsLayoutScalePercent?: number;
  floatingWindowWidth?: number;
  taskbarMaxScalePercent?: number;
  taskbarMaxFontSize?: number;
  taskbarMaxCoverSize?: number;
  taskbarMaxCoverGap?: number;
  fontSize?: number;
  coverSize?: number;
  coverGap?: number;
  coverCornerRadius?: number;
  effectiveFontSize?: number;
  effectiveCoverSize?: number;
  effectiveCoverGap?: number;
  effectiveCoverCornerRadius?: number;
  taskbarXAnchorPercent?: number;
  taskbarYAnchorPercent?: number;
  forceAlwaysOnTop?: boolean;
  floatingWindowLayer?: "Desktop" | "Window" | "Fullscreen";
  enableControlPanel?: boolean;
  enableFloatingControlPanel?: boolean;
  controlPanelTriggerMethod?: "Click" | "Hover" | string;
  controlPanelTriggerCover?: boolean;
  showPlayerExtensions?: boolean;
  showFloatingPlayerExtensions?: boolean;
  neteaseFavoriteShortcutEnabled?: boolean;
  neteaseOpenPlayerEnabled?: boolean;
  neteasePlaybackOrderEnabled?: boolean;
  neteaseFavoriteShortcut?: string;
  neteaseDefaultFavoriteShortcut?: string;
  kugouFavoriteShortcut?: string;
  qqMusicFavoriteShortcut?: string;
  controlPanelTriggerLyrics?: boolean;
  showFloatingBackground?: boolean;
  embeddedPanelBrightness?: number;
  embeddedPanelTintOpacity?: number;
  embeddedPanelBlurAmount?: number;
  floatingPanelBrightness?: number;
  floatingPanelTintOpacity?: number;
  floatingPanelBlurAmount?: number;
  showBackground?: boolean;
  backgroundOpacity?: number;
  showBorder?: boolean;
  showCover?: boolean;
  coverPosition?: "Left" | "Right";
  lyricsTextAlignment?: "Left" | "Center" | "Right";
  fontFamily?: string;
  floatingFontFamily?: string;
  fontWeight?: string;
  floatingFontWeight?: string;
  foregroundColorMode?: "System" | "Background" | "Dark" | "Light" | "Custom";
  floatingForegroundColorMode?: "System" | "Background" | "Dark" | "Light" | "Custom";
  foregroundColor?: string;
  floatingForegroundColor?: string;
  customForegroundColor?: string;
  customFloatingForegroundColor?: string;
  showTextShadow?: boolean;
  floatingShowTextShadow?: boolean;
  lyricsDisplayMode?: "All" | "Selected";
  selectedDisplayIds?: string[];
  availableDisplays?: DisplayMonitorInfo[];
  [key: string]: unknown;
}

export type SpectrumCaptureStatus =
  | "notGranted"
  | "disabled"
  | "waiting"
  | "capturing"
  | "blocked";

export interface SpectrumCaptureState {
  state: SpectrumCaptureStatus;
  message: string;
}

export type UpdateStatusKind =
  | "idle"
  | "checking"
  | "available"
  | "latest"
  | "downloading"
  | "verifying"
  | "readyToRestart"
  | "preparing"
  | "applying"
  | "canceled"
  | "error";

export interface UpdateStatusState {
  sequence: number;
  state: UpdateStatusKind;
  version: string;
  message: string;
  url: string;
  hasUpdate: boolean;
  canDownload: boolean;
  canCancel: boolean;
  reasonCode: string;
  progressPercent: number | null;
  downloadSizeBytes: number | null;
  releaseNotesHtml: string | null;
  releaseNotes: string | null;
  notesComplete: boolean | null;
  isCumulativeUpdate: boolean;
  noticeDismissed: boolean;
  noticeIgnored: boolean;
  lastAvailableMessage: string;
}

export interface TrackOffsetKey {
  normalizedTitle: string;
  normalizedArtist: string;
  normalizedLyricSource: string;
  durationBucketSeconds: number;
}

export interface CurrentTrackOffset {
  title?: string;
  artist?: string;
  durationSeconds?: number;
  sourceApp?: string;
  lyricSource?: string;
  lyricSourceReady?: boolean;
  playerOffsetMilliseconds?: number;
  trackOffsetMilliseconds?: number;
  effectiveOffsetMilliseconds?: number;
}

export interface TrackOffsetEntry {
  key: TrackOffsetKey;
  title?: string;
  artist?: string;
  sourceApp?: string;
  lyricSource?: string;
  durationSeconds?: number;
  offsetMilliseconds?: number;
  updatedAtUtc?: string;
}

export interface TrackOffsetEntriesState {
  requestId: number;
  entries: TrackOffsetEntry[];
  page: number;
  pageCount: number;
  totalCount: number;
  unfilteredCount: number;
  lyricSources: string[];
  loading: boolean;
}

export interface LyricDiagnosticTrack {
  title?: string;
  artist?: string;
  artists?: string[];
  album?: string;
  sourceApp?: string;
  songId?: string;
  durationSeconds?: number;
  duration?: number | string;
}

export interface LyricDiagnosticCandidate {
  candidateId?: string | number;
  title?: string;
  artists?: string[];
  album?: string;
  durationSeconds?: number;
  duration?: number | string;
  queryVariantId?: string;
  fetchMetadataKeys?: string[];
  rejectionReasons?: string[];
  isAdmitted?: boolean;
  isHighConfidence?: boolean;
  score?: number;
}

export interface LyricDiagnosticProvider {
  providerId?: string;
  state?: string;
  detail?: string;
  selected?: boolean;
  candidates?: LyricDiagnosticCandidate[];
}

export interface LyricDiagnosticVariant {
  title?: string;
  artists?: string[];
  album?: string;
  durationSeconds?: number;
  duration?: number | string;
  relaxationReasons?: string[];
}

export interface LyricDiagnosticSelection {
  providerId?: string;
  candidateId?: string | number;
  acquisition?: string;
  format?: string;
  timingKind?: string;
  timingProvenance?: string;
  lineCount?: number;
  diagnostics?: Record<string, unknown>;
}

export interface LyricDiagnosticCustomQuery {
  title: string;
  artist?: string;
  album?: string;
}

export interface LyricDiagnosticReport {
  capturedAtUtc?: string;
  effectiveTrack?: LyricDiagnosticTrack;
  originalTrack?: LyricDiagnosticTrack;
  preferredProvider?: string;
  isPureMusic?: boolean;
  providers?: LyricDiagnosticProvider[];
  searchVariants?: LyricDiagnosticVariant[];
  selection?: LyricDiagnosticSelection | null;
  error?: string;
  minimumAcceptedMatchScore?: number;
  immediateAcceptanceScore?: number;
  usedCustomQuery?: boolean;
}

export interface LyricDiagnosticsApplyState {
  status: "running" | "success" | "error";
  key: string;
  message: string;
}

export interface LyricDiagnosticsState {
  // Confirmations for the current search only. A new search clears both.
  appliedKey?: string;
  savedKey?: string;
  status: "idle" | "running" | "success" | "empty" | "error";
  track: LyricDiagnosticTrack | null;
  queryTrack: LyricDiagnosticCustomQuery | null;
  usedCustomQuery: boolean;
  report: LyricDiagnosticReport | null;
  message: string;
  apply: LyricDiagnosticsApplyState | null;
}

export interface AvailablePlayerSession {
  sourceAppUserModelId: string;
  displayName: string;
  isPlaying?: boolean;
  trackTitle?: string;
  iconDataUrl?: string;
  isBuiltIn?: boolean;
}

export interface PlayerSessionsState {
  status: "idle" | "loading" | "ready" | "error";
  sessions: AvailablePlayerSession[];
}

export interface PlayerSourceActionResult {
  sequence: number;
  success?: boolean;
  message?: string;
}

export interface HostMessageEnvelope {
  version: number;
  type: string;
  payload?: unknown;
}
