import { useCallback, useEffect, useRef, useState } from "react";
import { Pause, Play } from "lucide-react";
import { Button } from "@/components/ui/button";
import { formatText, t } from "@/lib/i18n";

const MEDIA_VERSION = "showcase-windows-v13";

interface ModeDemoPreviewProps {
  mode: "embedded" | "floating";
}

export function ModeDemoPreview({ mode }: ModeDemoPreviewProps) {
  const videoRef = useRef<HTMLVideoElement | null>(null);
  const revisionRef = useRef(0);
  const userPausedRef = useRef(false);
  const [isPlaying, setIsPlaying] = useState(false);
  const [status, setStatus] = useState<string>(() => t("UI_FixedExample"));

  const isFloating = mode === "floating";
  const posterUrl = `/Web/Settings/media/${mode}-poster.png?v=${MEDIA_VERSION}`;
  const videoUrl = `/Web/Settings/media/${mode}.mp4?v=${MEDIA_VERSION}`;

  const playDemo = useCallback((restart = false) => {
    const video = videoRef.current;
    if (!video) return;
    const rev = ++revisionRef.current;
    userPausedRef.current = false;
    if (restart) {
      video.pause();
      video.currentTime = 0;
    }
    video.loop = true;
    video.muted = true;
    setIsPlaying(true);
    setStatus(t("UI_LoopingDemo"));
    video.play().catch(() => {
      if (rev === revisionRef.current) {
        setIsPlaying(false);
        setStatus(t("UI_ClickToReplayTheDemo"));
      }
    });
  }, []);

  const pauseDemo = useCallback((manual = false) => {
    const video = videoRef.current;
    if (!video) return;
    const wasPlaying = !video.paused;
    ++revisionRef.current;
    if (manual) userPausedRef.current = true;
    video.pause();
    setIsPlaying(false);
    if (wasPlaying || manual) {
      setStatus(t("UI_DemoPausedReplayAvailable"));
    }
  }, []);

  const toggleDemo = useCallback(() => {
    if (isPlaying) {
      pauseDemo(true);
    } else {
      playDemo(false);
    }
  }, [isPlaying, pauseDemo, playDemo]);

  useEffect(() => {
    const video = videoRef.current;
    if (!video) return;
    const reducedMotion = window.matchMedia?.("(prefers-reduced-motion: reduce)")?.matches ?? false;
    ++revisionRef.current;
    userPausedRef.current = false;
    video.pause();
    video.load();
    if (reducedMotion) {
      setIsPlaying(false);
      setStatus(t("UI_ReducedMotionReplayManually"));
      return;
    }
    if (!document.hidden) {
      playDemo(true);
    } else {
      setIsPlaying(false);
      setStatus(t("UI_FixedExample"));
    }
  }, [mode, playDemo]);

  useEffect(() => {
    const onVisibility = () => {
      if (document.hidden) {
        pauseDemo(false);
      } else if (!userPausedRef.current && !window.matchMedia?.("(prefers-reduced-motion: reduce)")?.matches) {
        playDemo(false);
      }
    };
    document.addEventListener("visibilitychange", onVisibility);
    return () => {
      document.removeEventListener("visibilitychange", onVisibility);
      pauseDemo(false);
    };
  }, [pauseDemo, playDemo]);

  return (
    <aside aria-labelledby="displayPreviewHeading" className="min-w-0 self-stretch">
      <div className="xl:sticky xl:top-5">
        <div className="mb-3.5 flex flex-wrap items-center justify-between gap-2">
          <h3 id="displayPreviewHeading" className="m-0 text-[14px] leading-[1.5] font-semibold">
            {t("UI_ModeDemo")}
          </h3>
          <span role="status" className="text-[12px] leading-[1.6] text-muted-foreground">
            {status}
          </span>
        </div>

        <div className="relative w-full aspect-[8/5] overflow-hidden rounded-[var(--radius)]">
          <video
            ref={videoRef}
            src={videoUrl}
            poster={posterUrl}
            loop
            muted
            playsInline
            preload="none"
            aria-label={formatText(
              "UI_Demo",
              isFloating ? t("UI_FloatingWindow") : t("UI_TaskbarEmbedded")
            )}
            onError={() => {
              setIsPlaying(false);
              setStatus(t("UI_DemoUnavailablePleaseRetry"));
            }}
            // Keep video in Skia's compositing pass instead of a Windows DWM MPO overlay,
            // which can misalign right-edge rounded clipping on fractional column widths.
            style={{
              maskImage: "linear-gradient(#000, #000)",
              WebkitMaskImage: "linear-gradient(#000, #000)",
            }}
            className="block size-full object-cover"
          />
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-0 rounded-[var(--radius)] ring-1 ring-inset ring-border"
          />
        </div>

        <div className="flex flex-wrap items-start justify-between gap-3 pt-4">
          <div className="min-w-0 flex-1 basis-[180px]">
            <strong className="text-[13px] font-semibold">
              {isFloating ? t("UI_FloatingWindow") : t("UI_TaskbarEmbedded")}
            </strong>
            <p className="mt-1.5 mb-0 text-[12px] leading-[1.6] text-muted-foreground">
              {isFloating
                ? t("UI_ExpandPlaybackControlsAndDemonstrateMovingAndResizing")
                : t("UI_LyricsStayInTheTaskbarWithPlaybackControlsNearby")}
            </p>
          </div>
          <Button
            type="button"
            variant="secondary"
            size="sm"
            className="h-7 shrink-0 gap-1.5 rounded-[var(--radius-sm)] border border-input bg-secondary px-[9px] text-[11px] font-semibold whitespace-nowrap text-foreground hover:bg-surface-hover"
            onClick={toggleDemo}
            aria-label={isPlaying ? t("UI_PauseCurrentModeDemo") : t("UI_PlayCurrentModeDemo")}
          >
            {isPlaying ? <Pause className="size-3.5" /> : <Play className="size-3.5" />}
            <span>{isPlaying ? t("UI_PauseDemo") : t("UI_PlayDemo")}</span>
          </Button>
        </div>

        <p className="mt-4 mb-0 text-[12px] leading-[1.6] text-muted-foreground">
          {t("UI_PlaysOnceWhenThisPageOpensOrTheMode")}
        </p>
      </div>
    </aside>
  );
}
