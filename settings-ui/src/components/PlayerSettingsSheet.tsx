import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { keepOpenWhileEditingNumber } from "@/hooks/useNumberDraft";
import {
  CircleAlert,
  GripVertical,
  Loader2,
  RefreshCw,
  RotateCcw,
  Trash2,
  Upload,
} from "lucide-react";
import { NumberStepper } from "@/components/NumberStepper";
import { PluginEntry } from "@/components/NeteasePlugins";
import { PlayerExtensionsCard } from "@/components/PlayerExtensionsCard";
import { findPlayerExtensionProfile } from "@/lib/playerExtensions";
import { Button } from "@/components/ui/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import "./PlayerSettingsSheet.css";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet";
import { Switch } from "@/components/ui/switch";
import { useSettings } from "@/context/SettingsContext";
import { useSortableFlip } from "@/hooks/useSortableFlip";
import { postHostMessage } from "@/lib/bridge";
import { formatText, t } from "@/lib/i18n";
import {
  formatPlayerOffset,
  getLyricProviderDefaults,
  getPlayerOffset,
  normalizeLyricProviders,
  type SourceCatalogItem,
} from "@/lib/sourceCatalog";
import type { AvailablePlayerSession, LyricProviderPreference } from "@/lib/types";
import { cn } from "@/lib/utils";

const DEFAULT_PLAYER_ICON_URL = "/Assets/PlayerIcons/Presets/music-player.svg";

const PRESET_PLAYER_PATHS: Record<string, string> = {
  note: "M16 3.3 8 5v10.1a4.7 4.7 0 0 0-2-.4c-2.5 0-4.5 1.5-4.5 3.4s2 3.4 4.5 3.4 4.5-1.5 4.5-3.4V8.2l9-1.9v6.8a4.7 4.7 0 0 0-2-.4c-2.5 0-4.5 1.5-4.5 3.4s2 3.4 4.5 3.4 4.5-1.5 4.5-3.4V2.1L16 3.3Z",
  disc: "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20Zm0 7a3 3 0 1 0 0 6 3 3 0 0 0 0-6Z",
};

function isValidHexColor(color: string | undefined): boolean {
  return typeof color === "string" && /^#[0-9a-f]{6}$/i.test(color);
}

function safeSessionIcon(value: unknown): string {
  return typeof value === "string" &&
    value.length <= 180000 &&
    /^data:image\/(?:png|jpeg|webp);base64,[A-Za-z0-9+/=]+$/.test(value)
    ? value
    : "";
}

export function PlayerIconGlyph({
  icon,
  presetIconId,
  presetIconColor,
  className = "size-6",
}: {
  icon?: string;
  presetIconId?: string;
  presetIconColor?: string;
  className?: string;
}) {
  if (icon) {
    return (
      <img
        src={icon}
        alt=""
        draggable={false}
        className={cn("object-contain", className)}
      />
    );
  }
  if (presetIconId && PRESET_PLAYER_PATHS[presetIconId] && isValidHexColor(presetIconColor)) {
    return (
      <svg
        viewBox="0 0 24 24"
        aria-hidden="true"
        style={{ color: presetIconColor }}
        className={className}
      >
        <path fill="currentColor" fillRule="evenodd" d={PRESET_PLAYER_PATHS[presetIconId]} />
      </svg>
    );
  }
  return (
    <img
      src={DEFAULT_PLAYER_ICON_URL}
      alt=""
      draggable={false}
      className={cn("object-contain opacity-[var(--player-icon-opacity,0.75)] dark:invert", className)}
    />
  );
}

interface PlayerSettingsSheetProps {
  open: boolean;
  mode: "edit" | "add";
  source: SourceCatalogItem | null;
  sourceCatalog: SourceCatalogItem[];
  onOpenChange: (open: boolean) => void;
}

export function PlayerSettingsSheet({
  open,
  mode,
  source,
  sourceCatalog,
  onOpenChange,
}: PlayerSettingsSheetProps) {
  const {
    settings,
    updateLocalSettings,
    markApplying,
    playerSessions,
    requestPlayerSessions,
    playerSourceActionResult,
    showToast,
    playerExtensionProfiles,
  } = useSettings();
  const extensionProfile = findPlayerExtensionProfile(playerExtensionProfiles, source);

  const providerDefaults = useMemo(() => getLyricProviderDefaults(), []);

  // Add / custom player form state
  const [selectedSessionId, setSelectedSessionId] = useState<string | null>(null);
  const [autoIconDataUrl, setAutoIconDataUrl] = useState("");
  const [iconMode, setIconMode] = useState<"custom" | "preset">("preset");
  const [iconDataUrl, setIconDataUrl] = useState("");
  const [presetIconId, setPresetIconId] = useState("");
  const [presetIconColor, setPresetIconColor] = useState("");
  const [displayName, setDisplayName] = useState("");
  const [iconStatus, setIconStatus] = useState(t("UI_ClickToUploadAPNGJPEGOrWebPImage"));
  const [iconReading, setIconReading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [discoveryBanner, setDiscoveryBanner] = useState("");
  const [newPlayerEnabled, setNewPlayerEnabled] = useState(true);
  const [newPlayerProviders, setNewPlayerProviders] = useState<LyricProviderPreference[]>(() =>
    normalizeLyricProviders(undefined)
  );
  const [removeDialogOpen, setRemoveDialogOpen] = useState(false);
  const [providerAnnouncement, setProviderAnnouncement] = useState("");

  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const readTokenRef = useRef(0);
  const pendingActionAdapterRef = useRef<string | null>(null);
  const lastResultSeqRef = useRef(0);

  // Initialize form whenever sheet opens or source changes
  useEffect(() => {
    if (!open) {
      pendingActionAdapterRef.current = null;
      setBusy(false);
      return;
    }

    setBusy(false);
    setIconReading(false);
    setDiscoveryBanner("");
    pendingActionAdapterRef.current = null;

    if (mode === "add") {
      setSelectedSessionId(null);
      setAutoIconDataUrl("");
      setIconMode("preset");
      setIconDataUrl("");
      setPresetIconId("");
      setPresetIconColor("");
      setDisplayName("");
      setIconStatus(t("UI_ClickToUploadAPNGJPEGOrWebPImage"));
      setNewPlayerEnabled(true);
      setNewPlayerProviders(normalizeLyricProviders(undefined));
      requestPlayerSessions(false);
    } else if (source) {
      if (source.custom) {
        setSelectedSessionId(source.adapter);
        setAutoIconDataUrl("");
        setDisplayName(source.name);
        if (source.icon) {
          setIconMode("custom");
          setIconDataUrl(source.icon);
          setPresetIconId("");
          setPresetIconColor("");
          setIconStatus(t("UI_CurrentCustomImage"));
        } else if (
          source.presetIconId &&
          PRESET_PLAYER_PATHS[source.presetIconId] &&
          isValidHexColor(source.presetIconColor)
        ) {
          setIconMode("preset");
          setIconDataUrl("");
          setPresetIconId(source.presetIconId);
          setPresetIconColor((source.presetIconColor ?? "").toUpperCase());
          setIconStatus(t("UI_ClickToUploadAPNGJPEGOrWebPImage"));
        } else {
          setIconMode("preset");
          setIconDataUrl("");
          setPresetIconId("");
          setPresetIconColor("");
          setIconStatus(t("UI_ClickToUploadAPNGJPEGOrWebPImage"));
        }
      }
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, mode, source?.id]);

  // Close sheet automatically when add/update/remove succeeds via settings update
  useEffect(() => {
    if (!open) return;
    if (mode === "add" && pendingActionAdapterRef.current) {
      const added = sourceCatalog.some(
        (s) => s.adapter.toLowerCase() === pendingActionAdapterRef.current?.toLowerCase()
      );
      if (added) {
        pendingActionAdapterRef.current = null;
        setBusy(false);
        onOpenChange(false);
      }
    } else if (mode === "edit" && source && !sourceCatalog.some((s) => s.id === source.id)) {
      onOpenChange(false);
    } else if (mode === "edit" && pendingActionAdapterRef.current) {
      pendingActionAdapterRef.current = null;
      setBusy(false);
    }
  }, [open, mode, source, sourceCatalog, onOpenChange]);

  // React to playerSourceActionResult failures/messages
  useEffect(() => {
    if (
      !open ||
      !playerSourceActionResult ||
      playerSourceActionResult.sequence === lastResultSeqRef.current
    ) {
      return;
    }
    lastResultSeqRef.current = playerSourceActionResult.sequence;
    pendingActionAdapterRef.current = null;
    setBusy(false);
    const msg = playerSourceActionResult.message || t("UI_OperationIncompletePleaseRetry");
    if (mode === "add") {
      setDiscoveryBanner(msg);
    } else {
      showToast(msg);
    }
  }, [open, mode, playerSourceActionResult, showToast]);

  const availableSessions = useMemo(() => {
    return playerSessions.sessions.filter(
      (session) =>
        !session.isBuiltIn &&
        !sourceCatalog.some(
          (src) => src.adapter.toLowerCase() === String(session.sourceAppUserModelId).toLowerCase()
        )
    );
  }, [playerSessions.sessions, sourceCatalog]);

  // Clear selected session if it vanished after refresh
  useEffect(() => {
    if (
      mode === "add" &&
      selectedSessionId &&
      playerSessions.status === "ready" &&
      !availableSessions.some((s) => s.sourceAppUserModelId === selectedSessionId)
    ) {
      setSelectedSessionId(null);
      setAutoIconDataUrl("");
      setDisplayName("");
      setIconMode("preset");
      setIconDataUrl("");
      setPresetIconId("");
      setPresetIconColor("");
      setIconStatus(t("UI_ClickToUploadAPNGJPEGOrWebPImage"));
    }
  }, [mode, selectedSessionId, playerSessions.status, availableSessions]);

  const currentProviders: LyricProviderPreference[] = useMemo(() => {
    if (mode === "add") return newPlayerProviders;
    if (!source) return normalizeLyricProviders(undefined);
    return normalizeLyricProviders(settings?.playerLyricProviders?.[source.adapter], source.adapter);
  }, [mode, newPlayerProviders, settings?.playerLyricProviders, source]);
  const skipLyricSearch = source ? settings?.playerSkipLyricSearch?.[source.adapter] : undefined;

  const commitProviders = useCallback(
    (nextProviders: LyricProviderPreference[]) => {
      if (mode === "add") {
        setNewPlayerProviders(nextProviders);
        return;
      }
      if (!source) return;
      updateLocalSettings((prev) => ({
        ...prev,
        playerLyricProviders: {
          ...(prev.playerLyricProviders ?? {}),
          [source.adapter]: nextProviders,
        },
      }));
      markApplying();
      postHostMessage({
        type: "update",
        key: `playerLyricProviders:${source.adapter}`,
        value: nextProviders,
      });
    },
    [markApplying, mode, source, updateLocalSettings]
  );

  const getProviderId = useCallback((item: LyricProviderPreference) => item.providerId, []);

  const providerSortable = useSortableFlip({
    items: currentProviders,
    getId: getProviderId,
    axis: "y",
    enabled: open,
    overlayScale: 1.02,
    onCommitOrder: (nextProviders, movedItem, toIndex) => {
      commitProviders(nextProviders);
      const label =
        providerDefaults.find((d) => d.providerId === movedItem.providerId)?.name ??
        movedItem.providerId;
      setProviderAnnouncement(formatText("UI_MovedToPositionOf", label, toIndex + 1, nextProviders.length));
    },
  });

  useEffect(() => {
    providerSortable.cancelDrag();
  }, [open, mode, source?.id, providerSortable.cancelDrag]);

  const commitPlayerOffset = (rawVal: number) => {
    if (!source) return;
    const clamped = Number.isFinite(rawVal)
      ? Math.max(-5000, Math.min(5000, Math.round(rawVal)))
      : getPlayerOffset(settings, source);
    updateLocalSettings((prev) => ({
      ...prev,
      playerLyricOffsets: {
        ...(prev.playerLyricOffsets ?? {}),
        [source.adapter]: clamped,
      },
    }));
    markApplying();
    postHostMessage({
      type: "update",
      key: `playerLyricOffset:${source.adapter}`,
      value: clamped,
    });
  };

  const toggleRecognition = (checked: boolean) => {
    if (mode === "add") {
      setNewPlayerEnabled(checked);
      return;
    }
    if (!source) return;
    if (source.custom) {
      updateLocalSettings((prev) => ({
        ...prev,
        customPlayerSources: (prev.customPlayerSources ?? []).map((s) =>
          s.sourceAppUserModelId === source.adapter ? { ...s, enabled: checked } : s
        ),
      }));
      markApplying();
      postHostMessage({
        type: "update",
        key: `customPlayerEnabled:${source.adapter}`,
        value: checked,
      });
    } else if (source.settingKey) {
      updateLocalSettings((prev) => ({ ...prev, [source.settingKey!]: checked }));
      markApplying();
      postHostMessage({ type: "update", key: source.settingKey, value: checked });
      if (checked && source.id === "netease") postHostMessage({ type: "previewNeteasePlugins" });
    }
  };

  const selectSession = (session: AvailablePlayerSession) => {
    const autoIcon = safeSessionIcon(session.iconDataUrl);
    setSelectedSessionId(session.sourceAppUserModelId);
    setAutoIconDataUrl(autoIcon);
    setDisplayName(session.displayName);
    setIconDataUrl(autoIcon);
    setIconMode(autoIcon ? "custom" : "preset");
    setPresetIconId("");
    setPresetIconColor("");
    setIconStatus(
      autoIcon
        ? t("UI_UsingTheSystemDetectedIconClickToUploadAnother")
        : t("UI_ClickToUploadAPNGJPEGOrWebPImage")
    );
    setDiscoveryBanner("");
  };

  const clearCustomIcon = () => {
    readTokenRef.current += 1;
    setIconReading(false);
    const fallbackIcon = mode === "add" ? autoIconDataUrl : "";
    setIconDataUrl(fallbackIcon);
    setIconMode(fallbackIcon ? "custom" : "preset");
    setPresetIconId("");
    setPresetIconColor("");
    if (fileInputRef.current) fileInputRef.current.value = "";
    setIconStatus(
      fallbackIcon
        ? t("UI_UsingTheSystemDetectedIconClickToUploadAnother")
        : t("UI_ClickToUploadAPNGJPEGOrWebPImage")
    );
  };

  const handleFileChange = (event: React.ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    if (!file) return;
    if (
      !["image/png", "image/jpeg", "image/webp"].includes(file.type) ||
      file.size > 128 * 1024 ||
      file.size === 0
    ) {
      setIconStatus(t("UI_ChooseAPNGJPEGOrWebPImageUpTo"));
      event.target.value = "";
      return;
    }
    const token = ++readTokenRef.current;
    setIconReading(true);
    const reader = new FileReader();
    reader.onload = () => {
      if (token !== readTokenRef.current || typeof reader.result !== "string") return;
      setIconReading(false);
      setIconMode("custom");
      setIconDataUrl(reader.result);
      setIconStatus(file.name);
      if (fileInputRef.current) fileInputRef.current.value = "";
    };
    reader.onerror = () => {
      if (token !== readTokenRef.current) return;
      setIconReading(false);
      setIconStatus(t("UI_CannotReadTheIconPleaseRetry"));
      if (fileInputRef.current) fileInputRef.current.value = "";
    };
    reader.readAsDataURL(file);
  };

  const buildPlayerInfoPayload = () => {
    const isPreset = iconMode === "preset" && Boolean(presetIconId);
    return {
      sourceAppUserModelId: selectedSessionId,
      displayName: displayName.trim(),
      iconDataUrl: iconMode === "custom" ? iconDataUrl : "",
      presetIconId: isPreset ? presetIconId : "",
      presetIconColor: isPreset ? presetIconColor : "",
      ...(mode === "add"
        ? { enabled: newPlayerEnabled, lyricProviders: newPlayerProviders }
        : {}),
    };
  };

  const formInvalid =
    !selectedSessionId ||
    !displayName.trim() ||
    busy ||
    iconReading ||
    (iconMode === "custom" && !iconDataUrl) ||
    (iconMode === "preset" && Boolean(presetIconId) && !isValidHexColor(presetIconColor));

  const canClearIcon =
    (iconMode === "custom" || Boolean(presetIconId)) &&
    !(mode === "add" && iconDataUrl === autoIconDataUrl);

  const awaitingSession = mode === "add" && !selectedSessionId;
  const currentOffset = source ? getPlayerOffset(settings, source) : 0;
  const activeOverlayProvider = providerSortable.overlay
    ? currentProviders.find((p) => p.providerId === providerSortable.overlay?.id) ?? null
    : null;

  const enabledProviderCount = currentProviders.filter((provider) => provider.enabled).length;

  function addPlayerHint() {
    if (discoveryBanner) return discoveryBanner;
    if (awaitingSession) return t("UI_SelectAMediaSessionFirst");
    if (formInvalid && !iconReading) return t("UI_CheckPlayerInformation");
    return formatText("UI_PlayerToAdd", displayName.trim());
  }

  return (
    <>
      <Sheet open={open} onOpenChange={onOpenChange}>
        <SheetContent side="right" className="flex flex-col gap-0 p-0 [--player-icon-opacity:0.66]" onEscapeKeyDown={keepOpenWhileEditingNumber}>
          <SheetHeader className="flex min-h-16 shrink-0 flex-row items-center gap-[11px] border-b border-border px-4 py-2.5 pr-12 text-left">
            <span className="grid size-[30px] shrink-0 place-items-center">
              {mode === "add" ? (
                <PlayerIconGlyph className="size-7" />
              ) : (
                <PlayerIconGlyph
                  icon={source?.icon}
                  presetIconId={source?.presetIconId}
                  presetIconColor={source?.presetIconColor}
                  className="size-7 rounded-[5px]"
                />
              )}
            </span>
            <div className="min-w-0 flex-1">
              <SheetTitle className="truncate text-[15px] font-bold">
                {mode === "add" ? t("UI_AddPlayer") : source?.name ?? t("UI_PlayerSettings")}
              </SheetTitle>
              <SheetDescription className="truncate text-[11px]">
                {mode === "add"
                  ? t("UI_ChooseAPlayerFromMediaSessions")
                  : source?.custom
                    ? source.adapter
                    : t("UI_PlayerSettings")}
              </SheetDescription>
            </div>
          </SheetHeader>

          <div className="player-settings-body">
            {/* Media Sessions Discovery (Add mode) */}
            {mode === "add" ? (
              <section className="flex flex-col gap-[7px]">
                <div className="flex items-center justify-between gap-2">
                  <strong className="player-settings-title">{t("UI_DetectedMediaSessions")}</strong>
                  <Button
                    type="button"
                    variant="ghost"
                    size="sm"
                    disabled={playerSessions.status === "loading"}
                    onClick={() => requestPlayerSessions(true)}
                  >
                    <RefreshCw
                      className={cn(
                        "size-3.5",
                        playerSessions.status === "loading" && "animate-spin"
                      )}
                    />
                    <span>{t("UI_Refresh")}</span>
                  </Button>
                </div>

                {availableSessions.length > 0 ? (
                  <div className="flex flex-col gap-1.5" role="group" aria-label={t("UI_DetectedMediaSessions")}>
                    {availableSessions.map((session) => {
                      const pressed = session.sourceAppUserModelId === selectedSessionId;
                      const sessionIcon = safeSessionIcon(session.iconDataUrl);
                      return (
                        <button
                          key={session.sourceAppUserModelId}
                          type="button"
                          aria-pressed={pressed}
                          title={session.sourceAppUserModelId}
                          onClick={() => selectSession(session)}
                          className={cn(
                            "flex items-center gap-[9px] rounded-[var(--radius-sm)] border px-[11px] py-2 text-left transition-[background-color,border-color] duration-150 outline-none focus-visible:ring-2 focus-visible:ring-ring",
                            pressed
                              ? "border-choice-selected-border bg-choice-selected-bg"
                              : "border-choice-border bg-choice-bg hover:border-choice-hover-border hover:bg-choice-hover-bg"
                          )}
                        >
                          <span className="grid size-6 shrink-0 place-items-center">
                            <PlayerIconGlyph icon={sessionIcon} className="size-5" />
                          </span>
                          <span className="flex min-w-0 flex-1 flex-col">
                            <strong className="truncate text-xs font-semibold">
                              {session.displayName}
                            </strong>
                            <span className="truncate text-[11px] leading-4 text-muted-foreground">
                              {session.isPlaying ? t("UI_Playing") : t("UI_Paused")}
                              {session.trackTitle ? ` · ${session.trackTitle}` : ""}
                            </span>
                            {session.displayName !== session.sourceAppUserModelId ? (
                              <span className="truncate font-mono text-[10px] leading-4 text-muted-foreground/80">
                                {session.sourceAppUserModelId}
                              </span>
                            ) : null}
                          </span>
                          <span
                            aria-hidden="true"
                            className={cn(
                              "size-3.5 shrink-0 rounded-full",
                              pressed ? "border-4 border-foreground" : "border border-muted-foreground"
                            )}
                          />
                        </button>
                      );
                    })}
                  </div>
                ) : playerSessions.status === "loading" ? (
                  <div className="flex items-center justify-center gap-2 rounded-[var(--radius-sm)] border border-border bg-muted/20 py-6 text-xs text-muted-foreground">
                    <Loader2 className="size-4 animate-spin" />
                    <span>{t("UI_DetectingMediaSessions")}</span>
                  </div>
                ) : playerSessions.status === "error" ? (
                  <div className="rounded-[var(--radius-sm)] border border-destructive/35 bg-destructive/10 p-3 text-xs text-destructive">
                    {t("UI_CannotReadMediaSessionsPleaseRetryLater")}
                  </div>
                ) : (
                  <div className="flex flex-col items-center gap-1.5 rounded-[var(--radius-sm)] border border-dashed border-border py-6 text-center">
                    <PlayerIconGlyph className="size-7" />
                    <strong className="text-xs font-medium">
                      {t("UI_NoPlayersAvailableToAdd")}
                    </strong>
                    <span className="max-w-[260px] player-settings-hint text-muted-foreground">
                      {t("UI_OpenAPlayerAndPlayASongThenRefresh")}
                    </span>
                  </div>
                )}
              </section>
            ) : null}

            {/* Player Card Info (Add mode or Custom Player edit mode) */}
            {mode === "add" || source?.custom ? (
              <section
                className="player-settings-group flex flex-col gap-2 px-[13px] py-3"
                aria-label={t("UI_PlayerCardInformation")}
              >
                <div className="flex items-center gap-3">
                  <button
                    type="button"
                    disabled={awaitingSession}
                    onClick={() => fileInputRef.current?.click()}
                    aria-label={t("UI_UploadPlayerIcon")}
                    className="group relative flex size-14 shrink-0 items-center justify-center rounded-[var(--radius)] border border-dashed border-border bg-muted/30 transition-colors hover:border-primary/50 hover:bg-muted/60 disabled:cursor-not-allowed disabled:opacity-50"
                  >
                    <PlayerIconGlyph
                      icon={iconMode === "custom" ? iconDataUrl : ""}
                      presetIconId={presetIconId}
                      presetIconColor={presetIconColor}
                      className="size-8"
                    />
                    <span className="absolute inset-0 flex items-center justify-center rounded-[var(--radius)] bg-background/75 opacity-0 transition-opacity group-hover:opacity-100">
                      <Upload className="size-4" />
                    </span>
                  </button>
                  <input
                    ref={fileInputRef}
                    type="file"
                    accept="image/png,image/jpeg,image/webp"
                    hidden
                    tabIndex={-1}
                    onChange={handleFileChange}
                  />

                  <div className="flex min-w-0 flex-1 flex-col gap-1.5">
                    <label htmlFor="customPlayerNameInput" className="text-xs font-medium">
                      {t("UI_DisplayName")}
                    </label>
                    <Input
                      id="customPlayerNameInput"
                      type="text"
                      maxLength={80}
                      disabled={awaitingSession}
                      value={displayName}
                      onChange={(e) => setDisplayName(e.target.value)}
                      placeholder={
                        awaitingSession
                          ? t("UI_SelectAMediaSessionFirst")
                          : t("UI_EnterADisplayName")
                      }
                      className="h-8 text-xs"
                    />
                  </div>
                </div>

                <div className="flex flex-wrap items-center justify-between gap-2">
                  <small className="player-settings-hint text-muted-foreground" role="status" aria-live="polite">
                    {iconStatus}
                  </small>
                  {canClearIcon ? (
                    <Button type="button" variant="ghost" size="sm" onClick={clearCustomIcon}>
                      {t("UI_RestoreDefaultIcon")}
                    </Button>
                  ) : null}
                </div>

                {mode === "edit" ? (
                  <div className="flex justify-end">
                    <Button
                      type="button"
                      size="sm"
                      disabled={formInvalid}
                      onClick={() => {
                        pendingActionAdapterRef.current = selectedSessionId;
                        setBusy(true);
                        postHostMessage({
                          type: "updatePlayerSource",
                          value: buildPlayerInfoPayload(),
                        });
                      }}
                    >
                      {busy ? <Loader2 className="size-3.5 animate-spin" /> : null}
                      <span>{t("UI_SavePlayerInformation")}</span>
                    </Button>
                  </div>
                ) : null}
              </section>
            ) : null}

            <div className="player-settings-group">
              <section className="player-settings-toggle">
                <div className="flex flex-col gap-0.5">
                  <strong className="player-settings-title">{t("UI_PlayerRecognition")}</strong>
                  <span className="player-settings-hint text-muted-foreground">
                    {mode === "add"
                      ? t("UI_RecognizePlayerOnAdd")
                      : t("UI_StopMonitoringThisPlayerWhenOffExistingOffsetSettings")}
                  </span>
                </div>
                <Switch
                  checked={mode === "add" ? newPlayerEnabled : Boolean(source?.enabled)}
                  onCheckedChange={toggleRecognition}
                  aria-label={t("UI_EnablePlayerRecognition")}
                />
              </section>

              {/* Per-player Lyric Sync Offset (Edit mode) */}
              {mode === "edit" && source ? (
                <section className="flex flex-col gap-2 px-[13px] py-[11px]">
                  <div className="flex items-baseline justify-between gap-2">
                    <div className="flex flex-col gap-0.5">
                      <strong className="player-settings-title">
                        {t("UI_LyricSynchronizationOffset")}
                      </strong>
                      <span className="player-settings-hint text-muted-foreground">
                        {t("UI_PositiveValuesAdvanceLyricsNegativeValuesDelayThem")}
                      </span>
                    </div>
                    <output className="shrink-0 text-xs font-semibold whitespace-nowrap tabular-nums">
                      {formatPlayerOffset(currentOffset)}
                    </output>
                  </div>

                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <NumberStepper
                      size="sm"
                      value={currentOffset}
                      min={-5000}
                      max={5000}
                      step={10}
                      delta={100}
                      unit="ms"
                      inputAriaLabel={t("UI_LyricSynchronizationOffsetInMilliseconds")}
                      decreaseLabel={t("UI_DelayBy100Milliseconds")}
                      increaseLabel={t("UI_AdvanceBy100Milliseconds")}
                      onCommit={commitPlayerOffset}
                      className="w-[144px]"
                    />

                    <Button
                      type="button"
                      variant="ghost"
                      size="sm"
                      className="h-8 gap-[5px] px-[5px] text-[11px] text-muted-foreground hover:text-foreground"
                      aria-label={t("UI_RestoreRecommendedOffset")}
                      title={t("UI_RestoreRecommendedOffset")}
                      disabled={currentOffset === source.defaultOffset}
                      onClick={() => commitPlayerOffset(source.defaultOffset)}
                    >
                      <RotateCcw className="size-3.5" />
                      <span>{t("UI_RestoreRecommended")}</span>
                    </Button>
                  </div>
                </section>
              ) : null}
            </div>

            <div className="player-settings-group">
              {mode === "edit" && source && typeof skipLyricSearch === "boolean" ? (
                <section className="player-settings-toggle">
                  <div className="flex flex-col gap-0.5">
                    <strong className="player-settings-title">{t("UI_SkipLyricSearch")}</strong>
                    <span id="skip-lyric-search-description" className="player-settings-hint text-muted-foreground">
                      {t("UI_SkipLyricSearchDescription")}
                    </span>
                  </div>
                  <Switch
                    aria-label={t("UI_SkipLyricSearch")}
                    aria-describedby="skip-lyric-search-description"
                    checked={skipLyricSearch}
                    onCheckedChange={(checked) => {
                      updateLocalSettings((prev) => ({
                        ...prev,
                        playerSkipLyricSearch: { ...prev.playerSkipLyricSearch, [source.adapter]: checked },
                      }));
                      markApplying();
                      postHostMessage({ type: "update", key: `playerSkipLyricSearch:${source.adapter}`, value: checked });
                    }}
                  />
                </section>
              ) : null}

              <section className="px-[13px] pt-2.5 pb-3" aria-labelledby="player-provider-title">
                <div className="flex items-center justify-between gap-2">
                  <strong id="player-provider-title" className="player-settings-title">
                    {t("UI_OnlineLyricSources")}
                  </strong>
                  <span className="player-settings-hint shrink-0 font-medium text-muted-foreground tabular-nums">
                    {formatText("UI_LyricSourcesEnabled", enabledProviderCount, currentProviders.length)}
                  </span>
                </div>
                <p className="player-settings-hint mt-0.5 mb-[9px] text-muted-foreground">
                  {t("UI_LyricSourceOrderHint")}
                </p>
                {mode === "edit" && source?.id === "netease" ? (
                  <p className="player-settings-hint mb-2 flex items-start gap-2 rounded-sm bg-warning/10 px-2.5 py-2 text-foreground">
                    <CircleAlert aria-hidden="true" className="mt-px size-4 shrink-0 text-warning" />
                    <span>{t("UI_NeteaseLyricSourceNotice")}</span>
                  </p>
                ) : null}
                <div className="flex flex-col gap-1.5" role="group" aria-label={t("UI_OnlineLyricSourceTrustOrder")}>
                  {providerSortable.displayItems.map((item, idx) => {
                    const providerName =
                      providerDefaults.find((p) => p.providerId === item.providerId)?.name ??
                      item.providerId;
                    const isDragging = providerSortable.activeId === item.providerId;
                    return (
                      <div
                        key={item.providerId}
                        ref={providerSortable.setItemRef(item.providerId)}
                        data-provider-row={item.providerId}
                        data-dragging={isDragging ? "true" : undefined}
                        className={cn(
                          "flex items-center gap-1.5 rounded-[var(--radius-sm)] border px-2.5 py-2 transition-[border-color,background-color,opacity,box-shadow] duration-150 select-none",
                          isDragging
                            ? "border-dashed border-ring/60 bg-accent/30 opacity-35"
                            : "border-border bg-muted/20 hover:border-input hover:bg-muted/35",
                          !isDragging && !item.enabled && "opacity-60"
                        )}
                      >
                        <button
                          type="button"
                          aria-label={`${t("UI_Drag")} ${providerName} ${t("UI_AdjustTrustOrder")}`}
                          aria-keyshortcuts="Alt+ArrowUp Alt+ArrowDown"
                          onPointerDown={(e) => providerSortable.handlePointerDown(item.providerId, e)}
                          onKeyDown={(e) => {
                            if (!e.altKey || (e.key !== "ArrowUp" && e.key !== "ArrowDown")) return;
                            e.preventDefault();
                            const targetIdx = idx + (e.key === "ArrowUp" ? -1 : 1);
                            providerSortable.reorderByIndex(idx, targetIdx);
                          }}
                          className="-ml-1 grid size-6 shrink-0 cursor-grab touch-none place-items-center rounded-[5px] bg-transparent p-0 text-muted-foreground transition-colors hover:bg-muted/60 hover:text-foreground outline-none focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-ring active:cursor-grabbing"
                        >
                          <GripVertical className="size-4" />
                        </button>

                        <span className="min-w-0 flex-1 truncate text-xs font-medium text-foreground">
                          {providerName}
                        </span>

                        <Switch
                          size="sm"
                          checked={item.enabled}
                          onCheckedChange={(checked) => {
                            const next = currentProviders.map((p) =>
                              p.providerId === item.providerId ? { ...p, enabled: checked } : p
                            );
                            commitProviders(next);
                          }}
                          aria-label={`${t("UI_Enable")} ${providerName} ${t("UI_OnlineLyricSource")}`}
                        />
                      </div>
                    );
                  })}
                </div>

                <span className="sr-only" aria-live="polite">
                  {providerAnnouncement}
                </span>

                {enabledProviderCount === 0 ? (
                  <p className="player-settings-hint mt-2 text-muted-foreground" role="status">
                    {t("UI_AllOnlineSourcesAreOffOnlyLocalLyricsWill")}
                  </p>
                ) : null}
              </section>
            </div>

            {open && mode === "edit" && source?.id === "netease" && <PluginEntry />}
            {open && mode === "edit" && extensionProfile ? (
              <PlayerExtensionsCard
                key={extensionProfile.settingsSourceId}
                profile={extensionProfile}
                onCloseSheet={() => onOpenChange(false)}
              />
            ) : null}

            {/* Remove Custom Player */}
            {mode === "edit" && source?.custom ? (
              <div className="flex justify-end">
                <Button
                  type="button"
                  variant="ghost"
                  size="sm"
                  className="text-destructive hover:bg-destructive/10 hover:text-destructive"
                  onClick={() => setRemoveDialogOpen(true)}
                >
                  <Trash2 className="size-3.5" />
                  <span>{t("UI_RemoveThisPlayer_3")}</span>
                </Button>
              </div>
            ) : null}
          </div>

          {mode === "add" ? (
            <div className="flex shrink-0 items-center justify-between gap-3 border-t border-border px-[15px] py-3">
              <span
                role="status"
                className={cn(
                  "player-settings-hint min-w-0 text-muted-foreground",
                  discoveryBanner ? "max-h-16 overflow-y-auto break-words" : "truncate"
                )}
              >
                {addPlayerHint()}
              </span>
              <Button
                className="h-8 min-w-[102px]"
                type="button"
                size="sm"
                disabled={formInvalid}
                onClick={() => {
                  pendingActionAdapterRef.current = selectedSessionId;
                  setBusy(true);
                  setDiscoveryBanner(t("UI_AddingPlayer"));
                  postHostMessage({
                    type: "addPlayerSource",
                    value: buildPlayerInfoPayload(),
                  });
                }}
              >
                {busy ? <Loader2 className="size-3.5 animate-spin" /> : null}
                <span>{t("UI_AddPlayer")}</span>
              </Button>
            </div>
          ) : null}
        </SheetContent>
      </Sheet>

      {/* Confirm Remove Custom Player Dialog */}
      <Dialog open={removeDialogOpen} onOpenChange={setRemoveDialogOpen}>
        <DialogContent className="sm:max-w-[420px]">
          <DialogHeader>
            <DialogTitle>{t("UI_RemoveThisPlayer")}</DialogTitle>
            <DialogDescription>
              {t("UI_DeletesThisPlayerSLyricSourceOrderAndSynchronization")}
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button type="button" variant="ghost" onClick={() => setRemoveDialogOpen(false)}>
              {t("UI_Cancel")}
            </Button>
            <Button
              type="button"
              variant="destructive"
              onClick={() => {
                if (source?.custom) {
                  postHostMessage({ type: "removePlayerSource", value: source.adapter });
                }
                setRemoveDialogOpen(false);
              }}
            >
              {t("UI_Remove")}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {open && providerSortable.overlay && activeOverlayProvider
        ? createPortal(
            <div
              ref={providerSortable.setOverlayRef}
              data-drag-overlay="provider"
              aria-hidden="true"
              style={{
                position: "fixed",
                left: 0,
                top: 0,
                width: `${providerSortable.overlay.width}px`,
                height: `${providerSortable.overlay.height}px`,
                transform: `translate3d(${providerSortable.overlay.left}px, ${providerSortable.overlay.top}px, 0) scale(1.02)`,
              }}
              className="pointer-events-none z-[100] flex items-center gap-2.5 rounded-[var(--radius-sm)] border border-ring bg-card px-2.5 py-2 shadow-[0_12px_28px_rgba(0,0,0,0.42)] will-change-transform"
            >
              <GripVertical className="size-4 shrink-0 text-foreground" />
              <span className="min-w-0 flex-1 truncate text-xs font-medium text-foreground">
                {providerDefaults.find((p) => p.providerId === activeOverlayProvider.providerId)
                  ?.name ?? activeOverlayProvider.providerId}
              </span>
              <Switch size="sm" checked={activeOverlayProvider.enabled} tabIndex={-1} />
            </div>,
            document.body
          )
        : null}
    </>
  );
}
