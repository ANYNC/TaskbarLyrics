import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from "react";
import type { PluginReport } from "@/components/NeteasePlugins";
import { postHostMessage } from "@/lib/bridge";
import {
  cloneFallbackRules,
  deriveSpectrumDisplayMode,
  getFallbackRules,
} from "@/lib/fallbackRules";
import { applyDocumentLocale, t } from "@/lib/i18n";
import { normalizeTrackOffset } from "@/lib/sourceCatalog";
import { readPlayerExtensionProfiles, type PlayerExtensionProfile } from "@/lib/playerExtensions";
import type {
  AvailablePlayerSession,
  CurrentTrackOffset,
  FontOption,
  HostMessageEnvelope,
  LyricDiagnosticCustomQuery,
  LyricDiagnosticReport,
  LyricDiagnosticsState,
  LyricDiagnosticTrack,
  LyricsFallbackSettings,
  PageId,
  PlayerSessionsState,
  PlayerSourceActionResult,
  SettingsState,
  SpectrumCaptureState,
  SpectrumCaptureStatus,
  SpectrumDisplayMode,
  TrackOffsetEntriesState,
  TrackOffsetEntry,
  TrackOffsetKey,
  UiLanguageOption,
  UpdateStatusKind,
  UpdateStatusState,
} from "@/lib/types";

const VALID_PAGES = new Set<PageId>([
  "gettingStarted",
  "sources",
  "lyrics",
  "displayArea",
  "general",
  "shortcuts",
  "trackOffsets",
  "advanced",
  "lyricDiagnostics",
  "about",
]);

const ALLOWED_CAPTURE_STATES: readonly SpectrumCaptureStatus[] = [
  "notGranted",
  "disabled",
  "waiting",
  "capturing",
  "blocked",
];

const SELECTABLE_SPECTRUM_MODES: readonly SpectrumDisplayMode[] = [
  "Disabled",
  "PureMusicOnly",
  "PureMusicOrNoLyrics",
  "Always",
];

const DEFAULT_RELEASES_URL = "https://github.com/ANYNC/TaskbarLyrics/releases/latest";

const INITIAL_UPDATE_STATUS: UpdateStatusState = {
  sequence: -1,
  state: "idle",
  version: "",
  message: "",
  url: DEFAULT_RELEASES_URL,
  hasUpdate: false,
  canDownload: false,
  canCancel: true,
  reasonCode: "",
  progressPercent: null,
  downloadSizeBytes: null,
  releaseNotesHtml: null,
  releaseNotes: null,
  notesComplete: null,
  isCumulativeUpdate: false,
  noticeDismissed: false,
  noticeIgnored: false,
  lastAvailableMessage: "",
};

const INITIAL_TRACK_OFFSET_ENTRIES: TrackOffsetEntriesState = {
  requestId: 0,
  entries: [],
  page: 1,
  pageCount: 1,
  totalCount: 0,
  unfilteredCount: 0,
  lyricSources: [],
  loading: false,
};

const INITIAL_LYRIC_DIAGNOSTICS: LyricDiagnosticsState = {
  status: "idle",
  track: null,
  queryTrack: null,
  usedCustomQuery: false,
  report: null,
  message: "",
  apply: null,
};

const INITIAL_PLAYER_SESSIONS: PlayerSessionsState = {
  status: "idle",
  sessions: [],
};

export const TRACK_OFFSET_PAGE_SIZE = 50;

export type SaveStatus = "applying" | "success" | "error";

export interface PendingSpectrumConsent {
  mode: SpectrumDisplayMode;
  fallback: LyricsFallbackSettings | null;
}

export interface TrackOffsetQueryParams {
  page: number;
  search: string;
  lyricSource: string;
  sort: string;
}

export interface LiveRangeEntry {
  value: number;
  editing: boolean;
}

type SettingsNavigationOptions = {
  updateVersion?: string;
  focusCurrentTrack?: boolean;
  openAddPlayer?: boolean;
  playerSourceId?: string;
  focusPlayerExtensions?: boolean;
};

export interface SettingsContextValue {
  settings: SettingsState | null;
  fonts: FontOption[];
  uiLanguages: UiLanguageOption[];
  fallbackRules: LyricsFallbackSettings;
  activePage: PageId;
  setActivePage: (page: PageId, options?: SettingsNavigationOptions) => void;
  focusCurrentTrackToken: number;
  openAddPlayerToken: number;
  focusPlayerExtensionsPending: boolean;
  clearFocusPlayerExtensionsRequest: () => void;
  pluginsOpen: boolean;
  setPluginsOpen: (open: boolean) => void;
  pluginReport: PluginReport | null;
  playerSettingsSourceId: string | null;
  playerExtensionProfiles: PlayerExtensionProfile[];
  clearPlayerSettingsRequest: () => void;
  windowMaximized: boolean;
  saveStatus: SaveStatus;
  markApplying: () => void;
  spectrumCaptureState: SpectrumCaptureState;
  updateStatus: UpdateStatusState;
  updateNotesVersion: string;
  setUpdateNotesVersion: (version: string) => void;
  checkForUpdates: () => void;
  pendingConsent: PendingSpectrumConsent | null;
  confirmSpectrumConsent: () => void;
  cancelSpectrumConsent: () => void;
  failureDialogOpen: boolean;
  setFailureDialogOpen: (open: boolean) => void;
  retrySpectrumCapture: () => void;
  disableSpectrum: () => void;
  revokeSpectrumAudioAccess: () => void;
  restoreDialogOpen: boolean;
  setRestoreDialogOpen: (open: boolean) => void;
  confirmRestoreDefaults: () => void;
  clearCacheDialogOpen: boolean;
  setClearCacheDialogOpen: (open: boolean) => void;
  confirmClearCache: () => void;
  commitSetting: (key: string, value: unknown) => void;
  updateLocalSettings: (updater: (prev: SettingsState) => SettingsState) => void;
  mutateFallbackRules: (mutator: (draft: LyricsFallbackSettings) => void) => void;
  // Track offsets
  currentTrackOffset: CurrentTrackOffset | null;
  trackOffsetEntries: TrackOffsetEntriesState;
  queryTrackOffsets: (params: TrackOffsetQueryParams) => void;
  commitCurrentTrackOffset: (value: number) => void;
  commitStoredTrackOffset: (entry: TrackOffsetEntry, value: number) => void;
  deleteTrackOffset: (key: TrackOffsetKey) => void;
  clearTrackOffsets: () => void;
  // Lyric diagnostics
  lyricDiagnostics: LyricDiagnosticsState;
  lyricDiagnosticsCurrentTrack: LyricDiagnosticTrack | null | undefined;
  runLyricDiagnostics: (customQuery?: LyricDiagnosticCustomQuery | null) => void;
  applyLyricDiagnosticCandidate: (
    providerId: string,
    candidateId: string,
    mode: "current" | "remember"
  ) => void;
  // Sources / Player sessions
  playerSessions: PlayerSessionsState;
  requestPlayerSessions: (preserveResults?: boolean) => void;
  playerSourceActionResult: PlayerSourceActionResult | null;
  // Live layout range guard for DisplayAreaPage
  liveRangeValuesRef: React.MutableRefObject<Map<string, LiveRangeEntry>>;
  // Toast
  toastMessage: string | null;
  showToast: (message: string) => void;
}

const SettingsContext = createContext<SettingsContextValue | null>(null);

function resolveInitialPage(): PageId {
  const initial = window.taskbarLyricsInitialPage;
  if (typeof initial === "string" && VALID_PAGES.has(initial as PageId)) {
    return initial as PageId;
  }
  return "sources";
}

function normalizeFonts(raw: unknown): FontOption[] {
  if (!Array.isArray(raw)) return [];
  return raw
    .map((item) => {
      if (typeof item === "string") return { value: item, label: item };
      if (item && typeof item === "object") {
        const obj = item as Record<string, unknown>;
        const value = String(obj.value ?? obj.Value ?? "");
        const label = String(obj.label ?? obj.Label ?? value);
        return { value, label };
      }
      return { value: "", label: "" };
    })
    .filter((f) => f.value.length > 0);
}

function normalizeLanguages(raw: unknown): UiLanguageOption[] {
  if (!Array.isArray(raw)) return [];
  return raw
    .filter(
      (item): item is { value: string; name: string } =>
        Boolean(item) &&
        typeof item === "object" &&
        typeof (item as Record<string, unknown>).value === "string" &&
        typeof (item as Record<string, unknown>).name === "string" &&
        ((item as Record<string, unknown>).name as string).length > 0
    )
    .map((item) => ({ value: item.value, label: item.name }));
}

export function diagnosticCandidateKey(
  providerId: string,
  candidateId: string,
  mode: "current" | "remember" = "current"
): string {
  return `${providerId.toLowerCase()}\u0000${candidateId}\u0000${mode}`;
}

function rawId(value: unknown): string {
  return value === null || value === undefined ? "" : String(value);
}

function diagStr(value: unknown, fallback = "--"): string {
  if (value === null || value === undefined) return fallback;
  const text = String(value).trim();
  return text || fallback;
}

export function SettingsProvider({ children }: { children: ReactNode }) {
  const [settings, setSettings] = useState<SettingsState | null>(null);
  const [fonts, setFonts] = useState<FontOption[]>([]);
  const [uiLanguages, setUiLanguages] = useState<UiLanguageOption[]>(() =>
    normalizeLanguages(window.taskbarLyricsInitialUiLanguages)
  );
  const [activePage, setActivePageState] = useState<PageId>(resolveInitialPage);
  const [focusCurrentTrackToken, setFocusCurrentTrackToken] = useState(0);
  const [openAddPlayerToken, setOpenAddPlayerToken] = useState(0);
  const [focusPlayerExtensionsPending, setFocusPlayerExtensionsPending] = useState(false);
  const [pluginsOpen, setPluginsOpen] = useState(false);
  const [pluginReport, setPluginReport] = useState<PluginReport | null>(null);
  const [playerSettingsSourceId, setPlayerSettingsSourceId] = useState<string | null>(null);
  const [playerExtensionProfiles, setPlayerExtensionProfiles] = useState<PlayerExtensionProfile[]>([]);
  const [windowMaximized, setWindowMaximized] = useState(false);
  const [saveStatus, setSaveStatus] = useState<SaveStatus>("success");
  const [spectrumCaptureState, setSpectrumCaptureState] = useState<SpectrumCaptureState>({
    state: "disabled",
    message: "",
  });
  const [updateNotesVersion, setUpdateNotesVersion] = useState("");
  const [updateStatus, setUpdateStatus] = useState<UpdateStatusState>(INITIAL_UPDATE_STATUS);
  const [pendingConsent, setPendingConsent] = useState<PendingSpectrumConsent | null>(null);
  const [failureDialogOpen, setFailureDialogOpen] = useState(false);
  const [restoreDialogOpen, setRestoreDialogOpen] = useState(false);
  const [clearCacheDialogOpen, setClearCacheDialogOpen] = useState(false);
  const [currentTrackOffset, setCurrentTrackOffset] = useState<CurrentTrackOffset | null>(null);
  const [trackOffsetEntries, setTrackOffsetEntries] = useState<TrackOffsetEntriesState>(
    INITIAL_TRACK_OFFSET_ENTRIES
  );
  const [lyricDiagnostics, setLyricDiagnostics] =
    useState<LyricDiagnosticsState>(INITIAL_LYRIC_DIAGNOSTICS);
  // Undefined until the first playback snapshot. Null means the host confirmed no track.
  const [lyricDiagnosticsCurrentTrack, setLyricDiagnosticsCurrentTrack] =
    useState<LyricDiagnosticTrack | null>();
  const [playerSessions, setPlayerSessions] = useState<PlayerSessionsState>(
    INITIAL_PLAYER_SESSIONS
  );
  const [playerSourceActionResult, setPlayerSourceActionResult] =
    useState<PlayerSourceActionResult | null>(null);
  const [toastMessage, setToastMessage] = useState<string | null>(null);

  const settingsRef = useRef<SettingsState | null>(settings);
  const activePageRef = useRef<PageId>(activePage);
  const trackOffsetRequestIdRef = useRef(0);
  const playerActionSeqRef = useRef(0);
  const liveRangeValuesRef = useRef<Map<string, LiveRangeEntry>>(new Map());
  const toastTimerRef = useRef<number | null>(null);

  useEffect(() => {
    settingsRef.current = settings;
  }, [settings]);

  useEffect(() => {
    activePageRef.current = activePage;
  }, [activePage]);

  useEffect(() => {
    applyDocumentLocale();
    document.title = t("UI_TaskbarLyricsSettings");
  }, []);

  const showToast = useCallback((message: string) => {
    setToastMessage(message);
    if (toastTimerRef.current !== null) {
      window.clearTimeout(toastTimerRef.current);
    }
    toastTimerRef.current = window.setTimeout(() => {
      setToastMessage(null);
      toastTimerRef.current = null;
    }, 1800);
  }, []);

  const markApplying = useCallback(() => {
    setSaveStatus("applying");
  }, []);

  const clearPlayerSettingsRequest = useCallback(() => setPlayerSettingsSourceId(null), []);
  const clearFocusPlayerExtensionsRequest = useCallback(() => setFocusPlayerExtensionsPending(false), []);

  const setActivePage = useCallback(
    (page: PageId, options?: SettingsNavigationOptions) => {
      if (!VALID_PAGES.has(page)) return;
      const previous = activePageRef.current;
      activePageRef.current = page;
      setActivePageState(page);
      setUpdateNotesVersion(page === "about" ? options?.updateVersion ?? "" : "");
      setPlayerSettingsSourceId(page === "sources" ? options?.playerSourceId ?? null : null);
      setFocusPlayerExtensionsPending(page === "displayArea" && Boolean(options?.focusPlayerExtensions));
      if (previous !== page) {
        postHostMessage({ type: "settingsPageChanged", value: page });
      }
      if (page === "trackOffsets") {
        postHostMessage({ type: "trackOffsetsPageActivated" });
        if (options?.focusCurrentTrack) {
          setFocusCurrentTrackToken((c) => c + 1);
        }
      }
      if (page === "lyricDiagnostics") {
        postHostMessage({ type: "lyricDiagnosticsPageActivated" });
      }
      if (page === "sources" && options?.openAddPlayer) {
        setOpenAddPlayerToken((c) => c + 1);
      }
    },
    []
  );

  const updateLocalSettings = useCallback((updater: (prev: SettingsState) => SettingsState) => {
    setSettings((prev) => {
      if (!prev) return prev;
      const next = updater(prev);
      settingsRef.current = next;
      return next;
    });
  }, []);

  const commitSetting = useCallback((key: string, value: unknown) => {
    setSettings((prev) => {
      if (!prev) return prev;
      const next: SettingsState = { ...prev, [key]: value };
      if (key === "lyricsFallback" && value && typeof value === "object") {
        next.spectrumDisplayMode = deriveSpectrumDisplayMode(value as LyricsFallbackSettings);
      }
      if (key === "lyricMatchScoreThresholds" && value && typeof value === "object") {
        const pair = value as { minScore?: unknown; preferredScore?: unknown };
        if (typeof pair.minScore === "number" && Number.isFinite(pair.minScore)) {
          next.lyricMatchScoreThreshold = pair.minScore;
        }
        if (typeof pair.preferredScore === "number" && Number.isFinite(pair.preferredScore)) {
          next.lyricMatchPreferredScoreThreshold = pair.preferredScore;
        }
      }
      settingsRef.current = next;
      return next;
    });
    setSaveStatus("applying");
    postHostMessage({ type: "update", key, value });
  }, []);

  const mutateFallbackRules = useCallback(
    (mutator: (draft: LyricsFallbackSettings) => void) => {
      const current = settingsRef.current;
      if (!current) return;
      const draft = cloneFallbackRules(getFallbackRules(current));
      mutator(draft);
      draft.searching.useSpectrum = false;
      draft.textMode.useSpectrum = false;
      const nextMode = deriveSpectrumDisplayMode(draft);
      if (nextMode !== "Disabled" && !current.spectrumAudioAccessGranted) {
        setPendingConsent({ mode: nextMode, fallback: draft });
        return;
      }
      commitSetting("lyricsFallback", draft);
    },
    [commitSetting]
  );

  const requestSpectrumDisplayMode = useCallback(
    (mode: SpectrumDisplayMode) => {
      const current = settingsRef.current;
      if (!current || !SELECTABLE_SPECTRUM_MODES.includes(mode)) return;
      if (mode === "Disabled") {
        setSpectrumCaptureState({
          state: "disabled",
          message: t("UI_SpectrumIsOffSystemAudioIsNotBeingCaptured"),
        });
        commitSetting("spectrumDisplayMode", mode);
        return;
      }
      if (current.spectrumAudioAccessGranted) {
        setSpectrumCaptureState({
          state: "waiting",
          message: t("UI_AllowedSystemAudioIsCapturedOnlyWhileTheSpectrum"),
        });
        commitSetting("spectrumDisplayMode", mode);
        return;
      }
      setPendingConsent({ mode, fallback: null });
    },
    [commitSetting]
  );

  const confirmSpectrumConsent = useCallback(() => {
    if (!pendingConsent) return;
    const { mode, fallback } = pendingConsent;
    setPendingConsent(null);
    setSaveStatus("applying");
    postHostMessage({
      type: "confirmSpectrumAudioAccess",
      value: fallback ? { spectrumDisplayMode: mode, lyricsFallback: fallback } : mode,
    });
  }, [pendingConsent]);

  const cancelSpectrumConsent = useCallback(() => {
    setPendingConsent(null);
  }, []);

  const retrySpectrumCapture = useCallback(() => {
    setSpectrumCaptureState({
      state: "waiting",
      message: t("UI_RetryingSystemAudioCapture"),
    });
    setFailureDialogOpen(false);
    postHostMessage({ type: "retrySpectrumCapture" });
  }, []);

  const disableSpectrum = useCallback(() => {
    setFailureDialogOpen(false);
    setSaveStatus("applying");
    postHostMessage({ type: "disableSpectrum" });
  }, []);

  const revokeSpectrumAudioAccess = useCallback(() => {
    setSaveStatus("applying");
    postHostMessage({ type: "revokeSpectrumAudioAccess" });
  }, []);

  const confirmRestoreDefaults = useCallback(() => {
    setRestoreDialogOpen(false);
    setSaveStatus("applying");
    postHostMessage({ type: "resetDefaults" });
    showToast(t("UI_DefaultsRestored"));
  }, [showToast]);

  const confirmClearCache = useCallback(() => {
    setClearCacheDialogOpen(false);
    postHostMessage({ type: "clearCache" });
    showToast(t("UI_LyricCacheCoverCacheAndSavedSelectionsCleared"));
  }, [showToast]);

  const checkForUpdates = useCallback(() => {
    setUpdateStatus((prev) => {
      if (
        ["checking", "downloading", "verifying", "preparing", "applying", "readyToRestart"].includes(
          prev.state
        )
      ) {
        return prev;
      }
      postHostMessage({ type: "checkForUpdates" });
      return {
        ...prev,
        state: "checking",
        message: t("UI_ConnectingToGitHubReleases"),
      };
    });
  }, []);

  // Track Offsets actions
  const queryTrackOffsets = useCallback((params: TrackOffsetQueryParams) => {
    trackOffsetRequestIdRef.current += 1;
    const requestId = trackOffsetRequestIdRef.current;
    setTrackOffsetEntries((prev) => ({ ...prev, loading: true }));
    postHostMessage({
      type: "queryTrackOffsets",
      value: {
        requestId,
        page: Math.max(1, Number(params.page) || 1),
        pageSize: TRACK_OFFSET_PAGE_SIZE,
        search: params.search.trim(),
        lyricSource: params.lyricSource || "All",
        sort: params.sort || "updated",
      },
    });
  }, []);

  const commitCurrentTrackOffset = useCallback((value: number) => {
    setCurrentTrackOffset((prev) => {
      if (!prev?.lyricSourceReady) return prev;
      const offset = normalizeTrackOffset(value, Number(prev.trackOffsetMilliseconds) || 0);
      postHostMessage({ type: "setCurrentTrackOffset", value: offset });
      return {
        ...prev,
        trackOffsetMilliseconds: offset,
        effectiveOffsetMilliseconds: (Number(prev.playerOffsetMilliseconds) || 0) + offset,
      };
    });
  }, []);

  const commitStoredTrackOffset = useCallback((entry: TrackOffsetEntry, value: number) => {
    const offset = normalizeTrackOffset(value, Number(entry.offsetMilliseconds) || 0);
    setTrackOffsetEntries((prev) => ({
      ...prev,
      entries: prev.entries.map((item) =>
        JSON.stringify(item.key) === JSON.stringify(entry.key)
          ? { ...item, offsetMilliseconds: offset }
          : item
      ),
    }));
    postHostMessage({
      type: "setStoredTrackOffset",
      value: { key: entry.key, offsetMilliseconds: offset },
    });
  }, []);

  const deleteTrackOffset = useCallback((key: TrackOffsetKey) => {
    postHostMessage({ type: "deleteTrackOffset", value: key });
  }, []);

  const clearTrackOffsets = useCallback(() => {
    postHostMessage({ type: "clearTrackOffsets" });
  }, []);

  // Lyric Diagnostics actions
  const runLyricDiagnostics = useCallback((customQuery?: LyricDiagnosticCustomQuery | null) => {
    setLyricDiagnostics((prev) => {
      if (prev.status === "running" || prev.apply?.status === "running") return prev;
      const trimmedTitle = customQuery?.title?.trim() ?? "";
      const normalizedQuery =
        customQuery && trimmedTitle.length > 0
          ? {
              title: trimmedTitle,
              artist: customQuery.artist?.trim() ?? "",
              album: customQuery.album?.trim() ?? "",
            }
          : null;
      postHostMessage(
        normalizedQuery
          ? { type: "runLyricDiagnostics", value: { customQuery: normalizedQuery } }
          : { type: "runLyricDiagnostics" }
      );
      return {
        ...prev,
        status: "running",
        queryTrack: normalizedQuery,
        usedCustomQuery: Boolean(normalizedQuery),
        message: "",
        apply: null,
      };
    });
  }, []);

  const applyLyricDiagnosticCandidate = useCallback(
    (providerId: string, candidateId: string, mode: "current" | "remember") => {
      if (!providerId || !candidateId) return;
      const key = diagnosticCandidateKey(providerId, candidateId, mode);
      setLyricDiagnostics((prev) => ({
        ...prev,
        apply: {
          status: "running",
          key,
          message:
            mode === "remember"
              ? t("UI_FetchingApplyingAndCachingLyrics")
              : t("UI_FetchingAndApplyingLyrics"),
        },
      }));
      postHostMessage({
        type: "applyLyricDiagnosticCandidate",
        value: { providerId, candidateId, mode },
      });
    },
    []
  );

  // Player Sessions discovery
  const requestPlayerSessions = useCallback((preserveResults = true) => {
    setPlayerSessions((prev) => ({
      status: "loading",
      sessions: preserveResults ? prev.sessions : [],
    }));
    postHostMessage({ type: "discoverPlayerSessions" });
  }, []);

  useEffect(() => {
    const receive = (raw: unknown) => {
      const message = raw as HostMessageEnvelope | null | undefined;
      if (!message || message.version !== 1 || !message.type) return;
      const rawPayload = message.payload;
      const payload =
        rawPayload && typeof rawPayload === "object"
          ? (rawPayload as Record<string, unknown>)
          : {};

      switch (message.type) {
        case "settingsState": {
          liveRangeValuesRef.current.clear();
          const nextSettings = (payload.settings as SettingsState | undefined) ?? {};
          settingsRef.current = nextSettings;
          setSettings(nextSettings);
          setPlayerExtensionProfiles(readPlayerExtensionProfiles(payload.playerExtensionProfiles));
          if (Array.isArray(payload.fonts)) setFonts(normalizeFonts(payload.fonts));
          setUiLanguages(
            Array.isArray(payload.uiLanguages) ? normalizeLanguages(payload.uiLanguages) : []
          );
          if (
            typeof nextSettings.taskbarEmbeddingStatus === "string" &&
            nextSettings.taskbarEmbeddingStatus.trim()
          ) {
            showToast(nextSettings.taskbarEmbeddingStatus.trim());
          }
          break;
        }
        case "lyricsLayoutPreview": {
          setSettings((prev) => {
            if (!prev) return prev;
            const next = { ...prev };
            const numericKeys = [
              "scalePercent",
              "floatingLyricsLayoutScalePercent",
              "floatingWindowWidth",
              "fontSize",
              "coverSize",
              "coverGap",
              "coverCornerRadius",
              "effectiveFontSize",
              "effectiveCoverSize",
              "effectiveCoverGap",
              "effectiveCoverCornerRadius",
              "effectiveWindowWidth",
            ];
            for (const key of numericKeys) {
              const val = Number(payload[key]);
              if (!Number.isFinite(val)) continue;
              const stateKey = key === "scalePercent" ? "lyricsLayoutScalePercent" : key;
              const live = liveRangeValuesRef.current.get(stateKey);
              if (live) {
                if (live.editing || val !== live.value) continue;
                liveRangeValuesRef.current.delete(stateKey);
              }
              next[stateKey] = val;
            }
            const metaKeys = [
              "taskbarEmbeddingAvailable",
              "taskbarMaxWidth",
              "taskbarMaxHeight",
              "taskbarMaxScalePercent",
              "taskbarMaxFontSize",
              "taskbarMaxCoverSize",
              "taskbarMaxCoverGap",
              "taskbarMaxWindowWidth",
            ];
            for (const key of metaKeys) {
              if (Object.prototype.hasOwnProperty.call(payload, key)) {
                next[key] = payload[key];
              }
            }
            settingsRef.current = next;
            return next;
          });
          break;
        }
        case "settingsSaveResult": {
          setSaveStatus(payload.success === true ? "success" : "error");
          break;
        }
        case "windowState": {
          const maximized = rawPayload === "maximized" || payload.maximized === true;
          setWindowMaximized(maximized);
          break;
        }
        case "neteasePlugins":
          if (typeof payload.stage === "string" && typeof payload.messageKey === "string" && typeof payload.busy === "boolean" &&
              (payload.environment === null || typeof payload.environment === "object"))
            setPluginReport(payload as PluginReport);
          break;
        case "navigate": {
          if (payload.page === "sources" && payload.managePlugins === true) setPluginsOpen(true);
          const page = payload.page;
          if (typeof page === "string" && VALID_PAGES.has(page as PageId)) {
            setActivePage(page as PageId, {
              focusCurrentTrack: Boolean(payload.focusCurrentTrack),
              updateVersion: typeof payload.updateVersion === "string" ? payload.updateVersion : undefined,
              playerSourceId: typeof payload.playerSourceId === "string" ? payload.playerSourceId : undefined,
            });
          }
          break;
        }
        case "currentTrackOffset": {
          setCurrentTrackOffset(
            rawPayload && typeof rawPayload === "object"
              ? (rawPayload as CurrentTrackOffset)
              : null
          );
          break;
        }
        case "trackOffsetEntries": {
          const incomingReqId = Number(payload.requestId);
          if (incomingReqId !== trackOffsetRequestIdRef.current) break;
          setTrackOffsetEntries({
            requestId: incomingReqId,
            entries: Array.isArray(payload.entries) ? (payload.entries as TrackOffsetEntry[]) : [],
            page: Math.max(1, Number(payload.page) || 1),
            pageCount: Math.max(1, Number(payload.pageCount) || 1),
            totalCount: Number(payload.totalCount) || 0,
            unfilteredCount: Number(payload.unfilteredCount) || 0,
            lyricSources: Array.isArray(payload.lyricSources)
              ? (payload.lyricSources as string[]).filter(Boolean)
              : [],
            loading: false,
          });
          break;
        }
        case "trackOffsetSaveStatus": {
          if (typeof payload.message === "string" && payload.message) {
            showToast(payload.message);
          }
          break;
        }
        case "lyricDiagnosticsCurrentTrack": {
          setLyricDiagnosticsCurrentTrack(
            rawPayload && typeof rawPayload === "object"
              ? (rawPayload as LyricDiagnosticTrack)
              : null
          );
          break;
        }
        case "lyricDiagnosticsState": {
          setLyricDiagnostics((prev) => {
            const rawStatus = payload.status;
            const status: LyricDiagnosticsState["status"] =
              rawStatus === "running" ||
              rawStatus === "success" ||
              rawStatus === "empty" ||
              rawStatus === "error"
                ? rawStatus
                : "error";
            const rawApply =
              payload.apply && typeof payload.apply === "object"
                ? (payload.apply as Record<string, unknown>)
                : null;
            // A new search disposes the previous host runner. A late apply reply cannot reactivate it.
            if (rawApply && prev.status === "running") return prev;
            const report =
              status === "success" && payload.report && typeof payload.report === "object"
                ? (payload.report as LyricDiagnosticReport)
                : rawApply
                  ? prev.report
                  : null;
            const track =
              payload.track && typeof payload.track === "object"
                ? (payload.track as LyricDiagnosticTrack)
                : report?.originalTrack
                  ? report.originalTrack
                  : rawApply
                    ? prev.track
                    : null;
            const queryTrack =
              payload.queryTrack && typeof payload.queryTrack === "object"
                ? (payload.queryTrack as LyricDiagnosticCustomQuery)
                : report?.usedCustomQuery && report.effectiveTrack
                  ? {
                      title: diagStr(report.effectiveTrack.title, ""),
                      artist: Array.isArray(report.effectiveTrack.artists)
                        ? report.effectiveTrack.artists.filter(Boolean).join(" / ")
                        : diagStr(report.effectiveTrack.artist, ""),
                      album: diagStr(report.effectiveTrack.album, ""),
                    }
                  : rawApply
                    ? prev.queryTrack
                    : null;
            const usedCustomQuery =
              typeof payload.usedCustomQuery === "boolean"
                ? payload.usedCustomQuery
                : typeof report?.usedCustomQuery === "boolean"
                  ? report.usedCustomQuery
                  : rawApply
                    ? prev.usedCustomQuery
                    : false;
            const apply = rawApply
              ? {
                  status: (rawApply.status === "running" ||
                  rawApply.status === "success" ||
                  rawApply.status === "error"
                    ? rawApply.status
                    : "error") as "running" | "success" | "error",
                  key: diagnosticCandidateKey(
                    rawId(rawApply.providerId),
                    rawId(rawApply.candidateId),
                    rawApply.mode === "remember" ? "remember" : "current"
                  ),
                  message: diagStr(rawApply.message, ""),
                }
              : null;
            const confirmed = apply?.status === "success" && rawApply;
            // Keep the last report read-only through both the local and host loading states.
            const displayedReport = status === "running" ? prev.report : report;
            const sameReport = displayedReport && displayedReport === prev.report;
            return {
              appliedKey: confirmed
                ? diagnosticCandidateKey(rawId(confirmed.providerId), rawId(confirmed.candidateId))
                : sameReport ? prev.appliedKey : undefined,
              savedKey: confirmed && confirmed.mode === "remember"
                ? apply.key
                : sameReport ? prev.savedKey : undefined,
              status: status === "success" && !report ? "error" : status,
              track,
              queryTrack,
              usedCustomQuery,
              report: displayedReport,
              message: diagStr(
                payload.message,
                status === "success" && !report ? t("UI_InvalidMatchingResult") : ""
              ),
              apply,
            };
          });
          break;
        }
        case "playerSessions": {
          if (payload.status === "error") {
            setPlayerSessions((prev) => ({ status: "error", sessions: prev.sessions }));
          } else {
            const list = Array.isArray(payload.sessions)
              ? (payload.sessions as AvailablePlayerSession[])
              : [];
            setPlayerSessions({ status: "ready", sessions: list });
          }
          break;
        }
        case "playerSourceActionResult": {
          playerActionSeqRef.current += 1;
          setPlayerSourceActionResult({
            sequence: playerActionSeqRef.current,
            success: payload.success === true,
            message:
              typeof payload.message === "string"
                ? payload.message
                : t("UI_OperationIncompletePleaseRetry"),
          });
          break;
        }
        case "requestSpectrumDisplayMode": {
          const mode = payload.mode as SpectrumDisplayMode | undefined;
          if (mode) requestSpectrumDisplayMode(mode);
          break;
        }
        case "spectrumCaptureState": {
          const rawState = payload.state as SpectrumCaptureStatus;
          const nextState: SpectrumCaptureState = {
            state: ALLOWED_CAPTURE_STATES.includes(rawState) ? rawState : "waiting",
            message: typeof payload.message === "string" ? payload.message : "",
          };
          setSpectrumCaptureState(nextState);
          const current = settingsRef.current;
          if (
            nextState.state === "blocked" &&
            current?.spectrumAudioAccessGranted &&
            current.spectrumDisplayMode !== "Disabled"
          ) {
            setFailureDialogOpen(true);
          }
          break;
        }
        case "updateStatus": {
          if (typeof payload.noticeError === "string" && payload.noticeError) {
            showToast(payload.noticeError);
          }
          setUpdateStatus((prev) => {
            const seq = typeof payload.sequence === "number" ? payload.sequence : null;
            if (seq !== null && Number.isSafeInteger(seq) && seq <= prev.sequence) {
              return prev;
            }
            const nextKind = (payload.state as UpdateStatusKind | undefined) ?? "idle";
            const msg = typeof payload.message === "string" ? payload.message : "";
            const nextVersion = typeof payload.version === "string" && payload.version ? payload.version : prev.version;
            const versionChanged = nextVersion !== prev.version;
            const nextLastAvail =
              nextKind === "available"
                ? msg || t("Update_Detected")
                : nextKind === "latest" || nextKind === "error"
                  ? ""
                  : prev.lastAvailableMessage;

            return {
              sequence: seq !== null && Number.isSafeInteger(seq) ? seq : prev.sequence,
              state: nextKind,
              version: nextVersion,
              message: msg,
              url: typeof payload.url === "string" && payload.url ? payload.url : prev.url,
              hasUpdate:
                typeof payload.hasUpdate === "boolean" ? payload.hasUpdate : prev.hasUpdate,
              canDownload: Boolean(payload.canDownload),
              canCancel: payload.canCancel !== false,
              reasonCode: typeof payload.reasonCode === "string" ? payload.reasonCode : "",
              progressPercent:
                typeof payload.progressPercent === "number" &&
                Number.isFinite(payload.progressPercent) &&
                payload.progressPercent >= 0 &&
                payload.progressPercent <= 100
                  ? payload.progressPercent
                  : null,
              downloadSizeBytes:
                typeof payload.downloadSizeBytes === "number" &&
                Number.isFinite(payload.downloadSizeBytes) &&
                payload.downloadSizeBytes > 0
                  ? payload.downloadSizeBytes
                  : null,
              releaseNotesHtml:
                payload.releaseNotesHtml !== undefined
                  ? (payload.releaseNotesHtml as string | null)
                  : versionChanged ? null : prev.releaseNotesHtml,
              releaseNotes:
                payload.releaseNotes !== undefined
                  ? (payload.releaseNotes as string | null)
                  : versionChanged ? null : prev.releaseNotes,
              notesComplete:
                typeof payload.notesComplete === "boolean"
                  ? payload.notesComplete
                  : versionChanged ? null : prev.notesComplete,
              isCumulativeUpdate:
                typeof payload.isCumulativeUpdate === "boolean"
                  ? payload.isCumulativeUpdate
                  : !versionChanged && prev.isCumulativeUpdate,
              noticeDismissed: Boolean(payload.noticeDismissed),
              noticeIgnored: Boolean(payload.noticeIgnored),
              lastAvailableMessage: nextLastAvail,
            };
          });
          break;
        }
      }
    };

    window.settingsApp = { receive };
    postHostMessage({ type: "ready" });
    if (activePageRef.current === "gettingStarted") {
      postHostMessage({ type: "settingsPageChanged", value: "gettingStarted" });
    } else if (activePageRef.current === "lyricDiagnostics") {
      postHostMessage({ type: "lyricDiagnosticsPageActivated" });
    }

    return () => {
      if (toastTimerRef.current !== null) {
        window.clearTimeout(toastTimerRef.current);
      }
    };
  }, [requestSpectrumDisplayMode, setActivePage, showToast]);

  const fallbackRules = useMemo(() => getFallbackRules(settings), [settings]);

  const value = useMemo<SettingsContextValue>(
    () => ({
      settings,
      fonts,
      uiLanguages,
      fallbackRules,
      activePage,
      setActivePage,
      focusCurrentTrackToken,
      openAddPlayerToken,
      focusPlayerExtensionsPending,
      clearFocusPlayerExtensionsRequest,
      pluginsOpen,
      setPluginsOpen,
      pluginReport,
      playerSettingsSourceId,
      playerExtensionProfiles,
      clearPlayerSettingsRequest,
      windowMaximized,
      saveStatus,
      markApplying,
      spectrumCaptureState,
      updateStatus,
      updateNotesVersion,
      setUpdateNotesVersion,
      checkForUpdates,
      pendingConsent,
      confirmSpectrumConsent,
      cancelSpectrumConsent,
      failureDialogOpen,
      setFailureDialogOpen,
      retrySpectrumCapture,
      disableSpectrum,
      revokeSpectrumAudioAccess,
      restoreDialogOpen,
      setRestoreDialogOpen,
      confirmRestoreDefaults,
      clearCacheDialogOpen,
      setClearCacheDialogOpen,
      confirmClearCache,
      commitSetting,
      updateLocalSettings,
      mutateFallbackRules,
      currentTrackOffset,
      trackOffsetEntries,
      queryTrackOffsets,
      commitCurrentTrackOffset,
      commitStoredTrackOffset,
      deleteTrackOffset,
      clearTrackOffsets,
      lyricDiagnostics,
      lyricDiagnosticsCurrentTrack,
      runLyricDiagnostics,
      applyLyricDiagnosticCandidate,
      playerSessions,
      requestPlayerSessions,
      playerSourceActionResult,
      liveRangeValuesRef,
      toastMessage,
      showToast,
    }),
    [
      settings,
      fonts,
      uiLanguages,
      fallbackRules,
      activePage,
      setActivePage,
      focusCurrentTrackToken,
      openAddPlayerToken,
      focusPlayerExtensionsPending,
      clearFocusPlayerExtensionsRequest,
      pluginsOpen,
      pluginReport,
      playerSettingsSourceId,
      playerExtensionProfiles,
      clearPlayerSettingsRequest,
      windowMaximized,
      saveStatus,
      markApplying,
      spectrumCaptureState,
      updateStatus,
      updateNotesVersion,
      checkForUpdates,
      pendingConsent,
      confirmSpectrumConsent,
      cancelSpectrumConsent,
      failureDialogOpen,
      retrySpectrumCapture,
      disableSpectrum,
      revokeSpectrumAudioAccess,
      restoreDialogOpen,
      confirmRestoreDefaults,
      clearCacheDialogOpen,
      confirmClearCache,
      commitSetting,
      updateLocalSettings,
      mutateFallbackRules,
      currentTrackOffset,
      trackOffsetEntries,
      queryTrackOffsets,
      commitCurrentTrackOffset,
      commitStoredTrackOffset,
      deleteTrackOffset,
      clearTrackOffsets,
      lyricDiagnostics,
      lyricDiagnosticsCurrentTrack,
      runLyricDiagnostics,
      applyLyricDiagnosticCandidate,
      playerSessions,
      requestPlayerSessions,
      playerSourceActionResult,
      toastMessage,
      showToast,
    ]
  );

  return <SettingsContext.Provider value={value}>{children}</SettingsContext.Provider>;
}

export function useSettings(): SettingsContextValue {
  const ctx = useContext(SettingsContext);
  if (!ctx) throw new Error("useSettings must be used inside SettingsProvider");
  return ctx;
}
