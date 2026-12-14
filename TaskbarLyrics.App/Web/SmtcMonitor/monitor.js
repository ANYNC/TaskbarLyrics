(() => {
  window.taskbarLyricsI18n.translateDocument();

  const $ = (selector) => document.querySelector(selector);
  const t = (key) => window.taskbarLyricsI18n.t(key);
  const fmt = (key, ...args) => window.taskbarLyricsI18n.format(key, ...args);

  const bridge = {
    post(type, payload = {}) {
      window.chrome?.webview?.postMessage(JSON.stringify({ version: 1, type, payload }));
    }
  };

  let paused = false;
  let state = null;
  let lastUpdatedDisplay = "";

  const fields = Object.fromEntries(
    [...document.querySelectorAll("[data-field]")].map((el) => [el.dataset.field, el])
  );
  const advFields = Object.fromEntries(
    [...document.querySelectorAll("[data-adv]")].map((el) => [el.dataset.adv, el])
  );

  const els = {
    live: $("#live"),
    trackTitle: $("#trackTitle"),
    sourceName: $("#sourceName"),
    trackSub: $("#trackSub"),
    progressBar: $("#progressBar"),
    progressFill: $("#progressFill"),
    clock: $("#clock"),
    playStat: $("#playStat"),
    playDot: $("#playStat .status-dot"),
    playText: $("#playText"),
    playSub: $("#playSub"),
    matchPath: $("#matchPath"),
    lyricSourceSub: $("#lyricSourceSub"),
    cacheBadge: $("#cacheBadge"),
    timelineStat: $("#timelineStat"),
    timelineDot: $("#timelineDot"),
    timelineSub: $("#timelineSub"),
    fallbackBanner: $("#fallbackBanner"),
    advFailureRow: $("#advFailureRow"),
    updatedAt: $("#updatedAt"),
    pauseBtn: $("#pauseBtn"),
    pauseLabel: $("#pauseLabel"),
    copyBtn: $("#copyBtn"),
    toast: $("#toast"),
    hoverTooltip: $("#hoverTooltip")
  };

  const pad = (n, width = 2) => String(Math.floor(n)).padStart(width, "0");

  function fmtMs(ms) {
    if (!Number.isFinite(ms)) return "—";
    const sign = ms < 0 ? "-" : "";
    const abs = Math.abs(ms);
    const m = Math.floor(abs / 60000);
    const s = Math.floor((abs % 60000) / 1000);
    const f = Math.floor(abs % 1000);
    return `${sign}${pad(m)}:${pad(s)}.${pad(f, 3)}`;
  }

  function fmtClock(ms) {
    if (!Number.isFinite(ms) || ms < 0) return "--:--";
    const m = Math.floor(ms / 60000);
    const s = Math.floor((ms % 60000) / 1000);
    return `${pad(m)}:${pad(s)}`;
  }

  function fmtAge(ms) {
    if (!Number.isFinite(ms) || ms < 0) return "—";
    if (ms < 1000) return `${Math.round(ms)} ms`;
    if (ms < 60000) return `${(ms / 1000).toFixed(2)} s`;
    return `${(ms / 60000).toFixed(1)} min`;
  }

  function fmtSignedMs(ms) {
    if (!Number.isFinite(ms)) return "—";
    const rounded = Math.round(ms);
    if (rounded === 0) return "0 ms";
    return `${rounded > 0 ? "+" : ""}${rounded} ms`;
  }

  function fmtSignedOffset(ms) {
    if (!Number.isFinite(ms)) return "0";
    const rounded = Math.round(ms);
    if (rounded === 0) return "0";
    return `${rounded > 0 ? "+" : ""}${rounded}`;
  }

  function fmtDuration(ms) {
    return Number.isFinite(ms) && ms > 0 ? fmtMs(ms) : "—";
  }

  function setText(el, value, fullValue) {
    if (!el) return;
    const text = value === null || value === undefined || value === "" ? "—" : String(value);
    if (el.textContent !== text) {
      el.textContent = text;
    }
    if (el.classList.contains("truncated-value")) {
      const full = fullValue ?? (text === "—" ? "" : text);
      if (full) {
        if (el.dataset.fullValue !== full) {
          el.dataset.fullValue = full;
        }
      } else if ("fullValue" in el.dataset) {
        delete el.dataset.fullValue;
        el.tabIndex = -1;
      }
    }
  }

  function setClass(el, className) {
    if (el && el.className !== className) {
      el.className = className;
    }
  }

  const providerKeys = {
    QQMusic: "UI_QQMusic",
    QQMusicV2: "UI_MonitorQqMusicV2",
    Netease: "UI_NetEaseCloudMusic",
    Kugou: "UI_KugouMusic",
    SodaMusic: "UI_SodaMusic",
    Browser: "UI_Browser",
    Local: "UI_LocalFile"
  };

  function localizeSource(name) {
    if (!name) return "—";
    if (Object.hasOwn(providerKeys, name)) return t(providerKeys[name]);
    return name;
  }

  const matchPathKeys = {
    OfficialDirect: "UI_MonitorOfficialDirect",
    KeywordSearch: "UI_MonitorKeywordSearch",
    KeywordFallback: "UI_MonitorKeywordFallback",
    LocalFile: "UI_LocalFile",
    SongMapping: "UI_RuleMapping",
    RememberedSelection: "UI_SavedSelection",
    ManualSelection: "UI_MonitorManualSelection"
  };

  const fallbackKeys = {
    SourceDisabled: "UI_MonitorOfficialSourceDisabled",
    IdentifierUnavailable: "UI_MonitorTrackIdUnavailable",
    IdentifierChanged: "UI_MonitorTrackIdChanged",
    TimedOut: "UI_MonitorDirectTimeout",
    NoUsableLyrics: "UI_MonitorNoUsableLyrics",
    RequestFailed: "UI_MonitorDirectFailed"
  };

  const triggerKeys = {
    TrackChanged: "UI_MonitorTrackChanged",
    DurationReported: "UI_MonitorDurationReported",
    DurationCorrected: "UI_MonitorDurationCorrected",
    ManualSelection: "UI_MonitorManualSelection"
  };

  const timingKeys = {
    LineTimed: "UI_MonitorLine",
    WordTimed: "UI_MonitorWord",
    CharacterTimed: "UI_MonitorCharTimed",
    Mixed: "UI_MonitorMixed",
    Unsynced: "UI_MonitorUnsynced"
  };

  const strategyKeys = {
    CommonExtrapolated: "UI_MonitorEstimate",
    DefaultExtrapolated: "UI_MonitorDefaultEstimate",
    AppleMusicContinuous: "UI_MonitorContinuous",
    KugouPlayerMemoryTimeline: "UI_MonitorSample",
    KugouLocalFileTimeline: "UI_MonitorFile"
  };

  const labelFor = (map, value) => (value && Object.hasOwn(map, value) ? t(map[value]) : "");

  function acquisitionMeta(kind) {
    switch (kind) {
      case "MemoryCache": return { label: t("UI_MemoryCacheHit"), cls: "ok" };
      case "DiskCache": return { label: t("UI_DiskCacheHit"), cls: "ok" };
      case "Remote": return { label: t("UI_OnlineFetch"), cls: "muted" };
      case "LocalFile": return { label: t("UI_LocalFile"), cls: "ok" };
      case "SongMapping": return { label: t("UI_RuleMapping"), cls: "muted" };
      case "UserBinding": return { label: t("UI_SavedSelection"), cls: "ok" };
      case "Searching": return { label: t("UI_Searching_18"), cls: "warn" };
      case "NotFound": return { label: t("UI_NotFound"), cls: "bad" };
      default: return { label: t("UI_Waiting"), cls: "muted" };
    }
  }

  function resolveTimelineSource(s) {
    const kind = s.timelineSource ||
      (s.strategy === "KugouPlayerMemoryTimeline" ? "KugouMemory" :
       s.strategy === "KugouLocalFileTimeline" ? "KugouLocalFile" :
       s.isFallback ? "None" : "NativeSmtc");

    switch (kind) {
      case "KugouMemory":
        return {
          kind,
          cardLabel: t("UI_MonitorTimelineKugouMemory"),
          fieldLabel: t("UI_MonitorMemory"),
          dot: "ok",
          health: `${t("UI_MonitorTimelineLive")} · kugou.dll`,
          isExtrapolated: false
        };
      case "KugouLocalFile":
        return {
          kind,
          cardLabel: t("UI_MonitorTimelineKugouFile"),
          fieldLabel: t("UI_MonitorFile"),
          dot: "warn",
          health: `${t("UI_MonitorFile")} · ${t("UI_MonitorTimelineLimited")}`,
          isExtrapolated: false
        };
      case "NativeSmtc": {
        if (s.strategy === "AppleMusicContinuous") {
          return {
            kind,
            cardLabel: t("UI_MonitorTimelineApple"),
            fieldLabel: t("UI_MonitorNative"),
            dot: "ok",
            health: t("UI_MonitorTimelineContinuous"),
            isExtrapolated: true
          };
        }
        const ageText = Number.isFinite(s.lastUpdateAgeMs)
          ? fmt("UI_MonitorReportedAgo", fmtAge(s.lastUpdateAgeMs))
          : "";
        return {
          kind,
          cardLabel: t("UI_MonitorNative"),
          fieldLabel: t("UI_MonitorNative"),
          dot: s.isFallback ? "warn" : "ok",
          health: ageText ? `${t("UI_MonitorTimelineHealthy")} · ${ageText}` : t("UI_MonitorTimelineHealthy"),
          isExtrapolated: true
        };
      }
      default:
        return {
          kind: "None",
          cardLabel: s.isFallback ? t("UI_MonitorFallback") : "—",
          fieldLabel: s.isFallback ? t("UI_MonitorFallback") : "—",
          dot: s.isFallback ? "warn" : "muted",
          health: s.isFallback ? t("UI_MonitorFallback") : "—",
          isExtrapolated: false
        };
    }
  }

  function renderEmpty() {
    state = null;
    lastUpdatedDisplay = "";
    setText(els.trackTitle, t("UI_WaitingForSMTCDiagnostics"), "");
    setText(els.sourceName, "—", "");
    setText(els.trackSub, "—", "");
    els.progressFill.style.width = "0%";
    els.progressBar.setAttribute("aria-valuenow", "0");
    setText(els.clock, "--:-- / --:--");

    setClass(els.playDot, "status-dot muted");
    setText(els.playText, t("UI_Waiting"));
    setText(els.playSub, "—", "");

    setText(els.matchPath, t("UI_Waiting"), "");
    setText(els.lyricSourceSub, "—", "");
    setText(els.cacheBadge, t("UI_Waiting"));
    setClass(els.cacheBadge, "badge compact muted");

    setText(els.timelineStat, "—", "");
    setClass(els.timelineDot, "status-dot muted");
    setText(els.timelineSub, "—", "");

    Object.values(fields).forEach((el) => {
      setText(el, "—", "");
      el.classList.remove("dim", "ok", "warn", "bad");
    });
    els.fallbackBanner.hidden = true;

    Object.values(advFields).forEach((el) => setText(el, "—", ""));
    els.advFailureRow.hidden = true;

    setText(els.updatedAt, "—");
    hideHoverTooltip();
  }

  function renderMeta(s) {
    const rawSource = s.resolvedSource || s.normalizedSource || s.sourceAppUserModelId || "";
    const localizedPlayer = localizeSource(rawSource);
    const fullSource = rawSource && rawSource !== localizedPlayer
      ? `${localizedPlayer} (${rawSource})`
      : rawSource;

    setText(els.trackTitle, s.title || "—");
    setText(els.sourceName, localizedPlayer, fullSource);

    const subParts = [s.artist, s.album].filter((part) => typeof part === "string" && part.trim() !== "");
    setText(els.trackSub, subParts.length ? subParts.join(" · ") : "—");

    // Lyrics KPI card + section
    const acquisition = acquisitionMeta(s.lyricAcquisition);
    const fallbackLabel = labelFor(fallbackKeys, s.lyricOfficialFallback);
    const effectiveMatchKey = s.lyricMatchPath === "KeywordSearch" && fallbackLabel
      ? "KeywordFallback"
      : s.lyricMatchPath;
    const pathLabel = labelFor(matchPathKeys, effectiveMatchKey);

    if (s.skipLyricSearch) {
      const modeBadge = s.displayMode === "Spectrum" ? t("UI_MonitorModeSpectrum") : t("UI_MonitorModeText");
      setText(els.matchPath, t("UI_MonitorSkippedSearch"));
      setText(els.lyricSourceSub, modeBadge);
      setText(els.cacheBadge, modeBadge);
      setClass(els.cacheBadge, "badge compact muted");
    } else if (s.lyricIsPureMusic) {
      setText(els.matchPath, t("UI_MonitorPureMusic"));
      setText(els.lyricSourceSub, localizeSource(s.lyricSource));
      setText(els.cacheBadge, acquisition.label);
      setClass(els.cacheBadge, `badge compact ${acquisition.cls}`);
    } else {
      setText(els.matchPath, pathLabel || acquisition.label);
      setText(els.lyricSourceSub, localizeSource(s.lyricSource));
      setText(els.cacheBadge, acquisition.label);
      setClass(els.cacheBadge, `badge compact ${acquisition.cls}`);
    }

    setText(fields.lyricSource, localizeSource(s.lyricSource), s.lyricSource || "");
    setText(fields.lyricAcquisition, s.skipLyricSearch ? t("UI_MonitorSkippedSearch") : acquisition.label);
    setText(fields.lyricMatchPath, s.skipLyricSearch ? t("UI_MonitorSkippedSearch") : (pathLabel || "—"));
    setText(
      fields.lyricElapsed,
      Number.isFinite(s.lyricResolutionElapsedMs) ? `${Math.round(s.lyricResolutionElapsedMs)} ms` : "—"
    );

    const formatText = s.lyricFormat && s.lyricFormat !== "Unknown" ? String(s.lyricFormat).toUpperCase() : "";
    const timingText = labelFor(timingKeys, s.lyricTiming);
    let formatTiming = [formatText, timingText].filter(Boolean).join(" · ");
    if (s.lyricIsPureMusic) {
      formatTiming = formatTiming ? `${formatTiming} · ${t("UI_MonitorPureMusic")}` : t("UI_MonitorPureMusic");
    }
    setText(fields.lyricFormatTiming, formatTiming || "—");

    const translationText = s.lyricTranslation === true
      ? t("UI_MonitorProvided")
      : s.lyricTranslation === false
        ? t("UI_MonitorNotProvided")
        : "—";
    setText(fields.lyricTranslation, translationText);

    const showScore = s.lyricMatchPath === "KeywordSearch" && s.lyricScore !== null && s.lyricScore !== undefined && s.lyricScore !== "";
    setText(fields.lyricScore, showScore ? String(s.lyricScore) : "—");
    setText(fields.lyricTrigger, labelFor(triggerKeys, s.lyricLookupTrigger) || "—");
    setText(fields.lyricLookupCount, Number.isFinite(s.lyricLookupCount) && s.lyricLookupCount > 0 ? String(s.lyricLookupCount) : "—");

    if (fallbackLabel) {
      els.fallbackBanner.hidden = false;
      setText(fields.fallbackReason, fallbackLabel);
    } else {
      els.fallbackBanner.hidden = true;
      setText(fields.fallbackReason, "—", "");
    }

    // Offsets summary
    const playerOff = Number.isFinite(s.playerOffsetMs) ? s.playerOffsetMs : 0;
    const trackOff = Number.isFinite(s.trackOffsetMs) ? s.trackOffsetMs : 0;
    const effectiveOff = Number.isFinite(s.effectiveOffsetMs) ? s.effectiveOffsetMs : (playerOff + trackOff);
    const offsetText = fmt(
      "UI_MonitorOffsetDetail",
      fmtSignedMs(effectiveOff),
      fmtSignedOffset(playerOff),
      fmtSignedOffset(trackOff)
    );
    setText(fields.totalOffset, offsetText);

    // Advanced section: static/low-frequency fields
    setText(advFields.SourceAppId, s.sourceAppUserModelId || "—");
    setText(advFields.NormalizedSource, s.normalizedSource || "—");
    setText(advFields.ResolvedSource, s.resolvedSource || "—");
    setText(advFields.SessionRevision, Number.isFinite(s.sessionRevision) ? String(s.sessionRevision) : "—");

    setText(advFields.IdSource, s.identitySource || "—");
    setText(advFields.IdSlot, s.moduleIdSlot || "—");
    setText(advFields.NativeTrackId, s.nativeTrackId || "—");
    setText(advFields.LyricRequestId, s.lyricIdentity || "—");
    setText(advFields.CandidateId, s.lyricCandidateId || "—");
    setText(advFields.OfficialLookup, s.officialLookupState || "—");

    if (s.officialFailureDetail) {
      els.advFailureRow.hidden = false;
      setText(advFields.OfficialFailureDetail, s.officialFailureDetail);
    } else {
      els.advFailureRow.hidden = true;
      setText(advFields.OfficialFailureDetail, "—", "");
    }

    setText(advFields.RequestId, s.lyricRequestId || "—");
    setText(advFields.Provider, s.lyricSource || "—");
    setText(advFields.QueryVariant, s.lyricQueryVariant || "—");
    const thresholdText = Number.isFinite(s.matchScoreMinimum) && Number.isFinite(s.matchScorePreferred)
      ? `${s.matchScoreMinimum} / ${s.matchScorePreferred}`
      : "—";
    setText(advFields.ScoreThreshold, thresholdText);
    setText(advFields.TimingProvenance, s.lyricTimingProvenance && s.lyricTimingProvenance !== "Unknown" ? s.lyricTimingProvenance : "—");
    setText(advFields.NetworkRetryCount, Number.isFinite(s.lyricRetryCount) ? String(s.lyricRetryCount) : "0");
    setText(advFields.DisplayMode, s.displayMode || "Lyrics");

    const firstDurText = s.firstMatchDurationMs === 0
      ? t("UI_MonitorDurationUnknown")
      : fmtDuration(s.firstMatchDurationMs);
    setText(advFields.FirstMatchDuration, firstDurText);
    setText(advFields.DurationDelta, Number.isFinite(s.durationDeltaMs) ? fmtSignedMs(s.durationDeltaMs) : "—");
    const durCorrection = s.lyricLookupTrigger === "DurationReported" || s.lyricLookupTrigger === "DurationCorrected"
      ? s.lyricLookupTrigger
      : "NotTriggered";
    setText(advFields.DurationCorrection, durCorrection);

    setText(advFields.ExtensionEnabled, typeof s.extensionEnabled === "boolean" ? String(s.extensionEnabled) : "—");
    setText(advFields.Capabilities, s.extensionCapabilities || "None");
    setText(advFields.PlaybackOrder, s.playbackOrder || "Unsupported");
    setText(advFields.FavoriteStatus, s.favoriteStatus || "Unsupported");
    setText(advFields.ModuleName, s.moduleName || "—");
    setText(advFields.ModuleStatus, s.moduleStatus || "—");
    setText(advFields.ModuleFingerprint, s.moduleFingerprint || "—");
    setText(
      advFields.LyricHashLayout,
      typeof s.moduleLyricHashLayout === "boolean" ? String(s.moduleLyricHashLayout) : "—"
    );

    setText(advFields.LyricResolvedLocal, s.lyricResolvedAtLocal || s.lyricResolvedAtUtc || "—");
  }

  function renderTick(s) {
    // Progress bar & clock
    const durationMs = Number.isFinite(s.durationMs) && s.durationMs > 0 ? s.durationMs : 0;
    const selectedMs = Number.isFinite(s.selectedMs) && s.selectedMs >= 0 ? s.selectedMs : 0;
    const pct = durationMs > 0 ? Math.min(100, Math.max(0, (selectedMs / durationMs) * 100)) : 0;
    els.progressFill.style.width = `${pct.toFixed(2)}%`;
    els.progressBar.setAttribute("aria-valuenow", String(Math.round(pct)));
    setText(els.clock, `${fmtClock(selectedMs)} / ${durationMs > 0 ? fmtClock(durationMs) : "--:--"}`);

    // Playback KPI
    const playing = Boolean(s.isPlaying);
    setClass(els.playDot, `status-dot ${playing ? "ok" : "warn"}`);
    setText(els.playText, playing ? t("UI_Playing_19") : t("UI_Paused"));

    let sessionSub = t("UI_MonitorSessionNormal");
    if (s.isFallback) {
      sessionSub = t("UI_MonitorFallback");
    } else if (s.stabilityGateState === "PendingWeakChange") {
      sessionSub = t("UI_MonitorGateHolding");
    }
    setText(els.playSub, sessionSub);

    // Timeline KPI + fields
    const tl = resolveTimelineSource(s);
    setText(els.timelineStat, tl.cardLabel);
    setClass(els.timelineDot, `status-dot ${tl.dot}`);
    setText(els.timelineSub, tl.health);

    setText(fields.timelineSource, tl.fieldLabel);
    setText(fields.timelineStrategy, labelFor(strategyKeys, s.strategy) || s.strategy || "—", s.strategy || "");

    const smtcMissing = Boolean(s.smtcTimelineMissing) && !tl.isExtrapolated;
    setText(fields.rawPosition, smtcMissing ? "—" : fmtMs(s.rawMs));
    fields.rawPosition.classList.toggle("dim", smtcMissing);

    setText(fields.lastUpdateAge, smtcMissing || !tl.isExtrapolated ? "—" : fmtAge(s.lastUpdateAgeMs));
    fields.lastUpdateAge.classList.toggle("dim", smtcMissing || !tl.isExtrapolated);

    setText(fields.extrapolatedPosition, tl.isExtrapolated ? fmtMs(s.extrapolatedMs) : "—");
    fields.extrapolatedPosition.classList.toggle("dim", !tl.isExtrapolated);

    setText(fields.driftDelta, tl.isExtrapolated ? fmtSignedMs(s.driftMs) : "—");
    fields.driftDelta.classList.toggle("dim", !tl.isExtrapolated);

    setText(fields.selectedPosition, fmtMs(s.selectedMs));

    const effectiveOff = Number.isFinite(s.effectiveOffsetMs) ? s.effectiveOffsetMs : 0;
    const lyricPosMs = Number.isFinite(s.lyricPositionMs) ? s.lyricPositionMs : (selectedMs + effectiveOff);
    setText(fields.lyricPosition, fmtMs(lyricPosMs));

    const activeLineText = Number.isFinite(s.activeLineIndex) && s.activeLineIndex >= 0
      ? `#${s.activeLineIndex + 1}${Number.isFinite(s.totalLines) && s.totalLines > 0 ? `/${s.totalLines}` : ""}${Number.isFinite(s.activeLineTimestampMs) ? ` · ${fmtMs(s.activeLineTimestampMs)}` : ""}`
      : "—";
    setText(fields.activeLine, activeLineText);

    setText(fields.lyricDuration, fmtDuration(s.durationMs));

    // Advanced dynamic fields
    setText(advFields.FallbackSnapshot, String(Boolean(s.isFallback)));
    setText(advFields.StabilityGate, s.stabilityGateState || "Stable");
    setText(advFields.CurrentDuration, fmtDuration(s.durationMs));
    setText(advFields.LastUpdatedLocal, s.lastUpdatedLocal || s.lastUpdatedUtc || "—");
    setText(advFields.CapturedLocal, s.capturedAtLocal || s.capturedAtUtc || "—");

    const stamp = s.capturedAtLocal || s.capturedAtUtc || "";
    lastUpdatedDisplay = stamp;
    updateFooterTimestamp();
  }

  function updateFooterTimestamp() {
    if (!lastUpdatedDisplay) {
      setText(els.updatedAt, "—");
      return;
    }
    setText(
      els.updatedAt,
      paused ? fmt("UI_MonitorPausedAt", lastUpdatedDisplay) : fmt("UI_MonitorUpdatedAt", lastUpdatedDisplay)
    );
  }

  function refreshTruncatedTabIndices() {
    const schedule = window.requestAnimationFrame || ((cb) => cb());
    schedule(() => {
      document.querySelectorAll("[data-full-value]").forEach((element) => {
        element.tabIndex = element.scrollWidth > element.clientWidth ? 0 : -1;
      });
    });
  }

  function setData(payload) {
    if (!payload) {
      renderEmpty();
      return;
    }
    state = { ...payload };
    renderMeta(state);
    renderTick(state);
    refreshTruncatedTabIndices();
  }

  function setMeta(meta) {
    if (!meta) return;
    state = { ...(state || {}), ...meta };
    renderMeta(state);
    refreshTruncatedTabIndices();
  }

  function setTick(tick) {
    if (!tick) return;
    state = { ...(state || {}), ...tick };
    renderTick(state);
  }

  function buildCopyText() {
    if (!state) {
      return t("UI_WaitingForSMTCDiagnostics");
    }

    const s = state;
    const lines = [];
    const pushSection = (header, entries) => {
      if (lines.length > 0) lines.push("");
      lines.push(`[${header}]`);
      entries.forEach(([key, value]) => {
        if (value === undefined) return;
        const formatted = value === null || value === "" ? "—" : String(value);
        lines.push(`${key}: ${formatted}`);
      });
    };

    const tl = resolveTimelineSource(s);
    pushSection("Summary", [
      ["AppVersion", s.appVersion || "—"],
      ["CapturedAtUtc", s.capturedAtUtc || "—"],
      ["CapturedAtLocal", s.capturedAtLocal || "—"],
      ["Title", s.title || "—"],
      ["Artist", s.artist || "—"],
      ["Album", s.album || "—"],
      ["IsPlaying", String(Boolean(s.isPlaying))],
      ["DisplayMode", s.displayMode || "Lyrics"],
      ["SkipLyricSearch", String(Boolean(s.skipLyricSearch))]
    ]);

    pushSection("Session", [
      ["SourceAppId", s.sourceAppUserModelId || "—"],
      ["NormalizedSource", s.normalizedSource || "—"],
      ["ResolvedSource", s.resolvedSource || "—"],
      ["SessionRevision", Number.isFinite(s.sessionRevision) ? s.sessionRevision : "—"],
      ["FallbackSnapshot", String(Boolean(s.isFallback))],
      ["StabilityGate", s.stabilityGateState || "—"]
    ]);

    const fallbackLabel = labelFor(fallbackKeys, s.lyricOfficialFallback);
    pushSection("Lyrics", [
      ["LyricSource", s.lyricSource || "—"],
      ["LyricAcquisition", s.lyricAcquisition || "—"],
      ["LyricMatchPath", s.lyricMatchPath || "—"],
      ["OfficialLookup", s.officialLookupState || "—"],
      ["OfficialFallbackReason", fallbackLabel ? `${s.lyricOfficialFallback} (${fallbackLabel})` : (s.lyricOfficialFallback || "None")],
      ["OfficialFailureDetail", s.officialFailureDetail || undefined],
      ["LookupTrigger", s.lyricLookupTrigger || "—"],
      ["LookupCount", Number.isFinite(s.lyricLookupCount) ? s.lyricLookupCount : 0],
      ["NetworkRetryCount", Number.isFinite(s.lyricRetryCount) ? s.lyricRetryCount : 0],
      ["ResolutionElapsedMs", Number.isFinite(s.lyricResolutionElapsedMs) ? Math.round(s.lyricResolutionElapsedMs) : "—"],
      ["Format", s.lyricFormat || "—"],
      ["Timing", s.lyricTiming || "—"],
      ["TimingProvenance", s.lyricTimingProvenance || "—"],
      ["IsPureMusic", String(Boolean(s.lyricIsPureMusic))],
      ["HasTranslation", typeof s.lyricTranslation === "boolean" ? String(s.lyricTranslation) : "—"],
      ["IdentityScore", s.lyricScore || "—"],
      ["ScoreThreshold", Number.isFinite(s.matchScoreMinimum) && Number.isFinite(s.matchScorePreferred) ? `${s.matchScoreMinimum}/${s.matchScorePreferred}` : "—"],
      ["RequestId", s.lyricRequestId || "—"],
      ["QueryVariant", s.lyricQueryVariant || "—"],
      ["CandidateId", s.lyricCandidateId || "—"]
    ]);

    pushSection("TrackIdentity", [
      ["IdSource", s.identitySource || "—"],
      ["IdSlot", s.moduleIdSlot || "—"],
      ["NativeTrackId", s.nativeTrackId || "—"],
      ["OfficialLyricId", s.lyricIdentity || "—"]
    ]);

    pushSection("Timeline", [
      ["TimelineSource", tl.kind],
      ["Strategy", s.strategy || "—"],
      ["SmtcTimelineMissing", String(Boolean(s.smtcTimelineMissing))],
      ["RawPosition", fmtMs(s.rawMs)],
      ["ExtrapolatedPosition", fmtMs(s.extrapolatedMs)],
      ["ExtrapolationDeltaMs", Number.isFinite(s.driftMs) ? Math.round(s.driftMs) : "—"],
      ["SelectedPosition", fmtMs(s.selectedMs)],
      ["LastUpdateAgeMs", Number.isFinite(s.lastUpdateAgeMs) ? Math.round(s.lastUpdateAgeMs) : "—"],
      ["PlayerOffsetMs", Number.isFinite(s.playerOffsetMs) ? s.playerOffsetMs : 0],
      ["TrackOffsetMs", Number.isFinite(s.trackOffsetMs) ? s.trackOffsetMs : 0],
      ["EffectiveOffsetMs", Number.isFinite(s.effectiveOffsetMs) ? s.effectiveOffsetMs : 0],
      ["LyricPosition", fmtMs(s.lyricPositionMs)],
      ["ActiveLine", fields.activeLine?.textContent || "—"],
      ["CurrentDuration", fmtDuration(s.durationMs)],
      ["FirstMatchDuration", s.firstMatchDurationMs === 0 ? "Unknown" : fmtDuration(s.firstMatchDurationMs)],
      ["DurationDeltaMs", Number.isFinite(s.durationDeltaMs) ? Math.round(s.durationDeltaMs) : "—"]
    ]);

    pushSection("ExtensionAndModule", [
      ["ExtensionEnabled", typeof s.extensionEnabled === "boolean" ? String(s.extensionEnabled) : "—"],
      ["Capabilities", s.extensionCapabilities || "—"],
      ["PlaybackOrder", s.playbackOrder || "—"],
      ["FavoriteStatus", s.favoriteStatus || "—"],
      ["ModuleName", s.moduleName || "—"],
      ["ModuleStatus", s.moduleStatus || "—"],
      ["ModuleFingerprint", s.moduleFingerprint || "—"],
      ["LyricHashLayout", typeof s.moduleLyricHashLayout === "boolean" ? String(s.moduleLyricHashLayout) : "—"]
    ]);

    pushSection("Timestamps", [
      ["LastUpdatedUtc", s.lastUpdatedUtc || "—"],
      ["LastUpdatedLocal", s.lastUpdatedLocal || "—"],
      ["LyricResolvedAtUtc", s.lyricResolvedAtUtc || "—"],
      ["LyricResolvedAtLocal", s.lyricResolvedAtLocal || "—"]
    ]);

    return lines.join("\n");
  }

  // Viewport-clamped shared tooltip (truncated values + parameter hints)
  let tooltipTarget = null;

  function hideHoverTooltip() {
    tooltipTarget?.removeAttribute("aria-describedby");
    tooltipTarget = null;
    els.hoverTooltip.dataset.state = "closed";
  }

  function showHoverTooltip(target) {
    if (!target) {
      hideHoverTooltip();
      return;
    }

    let content = "";
    if (target.dataset.tipKey) {
      content = t(target.dataset.tipKey);
    } else if (target.dataset.fullValue && target.scrollWidth > target.clientWidth) {
      content = target.dataset.fullValue;
    }

    if (!content) {
      hideHoverTooltip();
      return;
    }

    tooltipTarget = target;
    els.hoverTooltip.textContent = content;
    els.hoverTooltip.dataset.state = "open";
    target.setAttribute("aria-describedby", "hoverTooltip");

    const margin = 12;
    const gap = 8;
    const targetRect = target.getBoundingClientRect();
    const tooltipRect = els.hoverTooltip.getBoundingClientRect();
    const left = Math.min(
      window.innerWidth - tooltipRect.width - margin,
      Math.max(margin, targetRect.left)
    );
    const below = targetRect.bottom + gap;
    const top = below + tooltipRect.height <= window.innerHeight - margin
      ? below
      : Math.max(margin, targetRect.top - tooltipRect.height - gap);
    els.hoverTooltip.style.left = `${left}px`;
    els.hoverTooltip.style.top = `${top}px`;
  }

  document.addEventListener("pointerover", (event) => {
    const target = event.target.closest?.("[data-tip-key], [data-full-value]");
    if (target) showHoverTooltip(target);
  });

  document.addEventListener("pointerout", (event) => {
    if (tooltipTarget && !event.relatedTarget?.closest?.("[data-tip-key], [data-full-value]")) {
      hideHoverTooltip();
    }
  });

  document.addEventListener("focusin", (event) => {
    const target = event.target.closest?.("[data-tip-key], [data-full-value]");
    if (target) showHoverTooltip(target);
  });

  document.addEventListener("focusout", hideHoverTooltip);
  document.addEventListener("keydown", (event) => {
    if (event.key === "Escape") hideHoverTooltip();
  });
  window.addEventListener("resize", () => {
    hideHoverTooltip();
    refreshTruncatedTabIndices();
  });
  document.addEventListener("scroll", hideHoverTooltip, true);
  window.addEventListener("blur", hideHoverTooltip);

  function setPaused(value) {
    paused = value;
    setText(els.pauseLabel, value ? t("UI_Resume") : t("UI_Pause"));
    const icon = els.pauseBtn.querySelector("svg");
    if (icon) {
      icon.innerHTML = value ? '<path d="M4 3l9 5-9 5z"/>' : '<path d="M5 3v10M11 3v10"/>';
    }
    setText(els.live, value ? t("UI_Paused") : t("UI_Live80ms"));
    els.live.classList.toggle("paused", value);
    updateFooterTimestamp();
  }

  function setTopmost(value) {
    const btn = document.querySelector(".caption-button.pin");
    if (!btn) return;
    btn.classList.toggle("active", value);
    btn.setAttribute("aria-pressed", value ? "true" : "false");
    btn.title = value ? t("UI_StopKeepingOnTop") : t("UI_KeepWindowOnTop");
  }

  let toastTimer;
  function showToast(msg) {
    clearTimeout(toastTimer);
    els.toast.textContent = msg;
    els.toast.classList.add("show");
    toastTimer = setTimeout(() => els.toast.classList.remove("show"), 1600);
  }

  els.pauseBtn.addEventListener("click", () => {
    const next = !paused;
    setPaused(next);
    bridge.post(next ? "pause" : "resume");
  });

  els.copyBtn.addEventListener("click", () => {
    bridge.post("copy", { text: buildCopyText() });
  });

  document.addEventListener("pointerdown", (event) => {
    if (event.button !== 0) return;
    const handle = event.target.closest?.("[data-window-resize]");
    if (!handle) return;
    event.preventDefault();
    event.stopImmediatePropagation();
    bridge.post("windowResizeStart", { edge: handle.dataset.windowResize });
  }, true);

  document.addEventListener("pointerdown", (event) => {
    if (event.button !== 0) return;
    const drag = event.target.closest("[data-caption-drag]");
    if (!drag || event.target.closest("button, input, select, textarea")) return;
    bridge.post("windowDrag");
  });

  document.addEventListener("click", (event) => {
    const action = event.target.closest("[data-window-action]");
    if (!action) return;
    const type = action.dataset.windowAction;
    if (type === "pin") bridge.post("toggleTopmost");
    else if (type === "minimize") bridge.post("windowMinimize");
    else if (type === "close") bridge.post("windowClose");
  });

  function isPlainObject(value) {
    return Boolean(value) && typeof value === "object" && !Array.isArray(value);
  }

  function receive(message) {
    if (message?.version !== 1 || typeof message.type !== "string") return;
    switch (message.type) {
      case "setData":
        if (message.payload === null || isPlainObject(message.payload)) {
          setData(message.payload);
        }
        break;
      case "setMeta":
        if (isPlainObject(message.payload)) {
          setMeta(message.payload);
        }
        break;
      case "setTick":
        if (isPlainObject(message.payload)) {
          setTick(message.payload);
        }
        break;
      case "setPaused":
        if (typeof message.payload === "boolean") setPaused(message.payload);
        break;
      case "setTopmost":
        if (typeof message.payload === "boolean") setTopmost(message.payload);
        break;
      case "copyResult":
        if (isPlainObject(message.payload) && typeof message.payload.success === "boolean") {
          const failureMessage = typeof message.payload.message === "string" && message.payload.message
            ? message.payload.message
            : t("UI_CopyFailedPleaseRetry");
          showToast(message.payload.success ? t("UI_CopiedToClipboard") : failureMessage);
        }
        break;
    }
  }

  window.smtcMonitor = { setData, setMeta, setTick, setPaused, setTopmost, receive, buildCopyText };
  bridge.post("ready");
})();
