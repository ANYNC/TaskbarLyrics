import { Button } from "@/components/ui/button";
import { t } from "@/lib/i18n";
import {
  getCompatibilityProfile,
  playerIconAssetUrl,
} from "@/lib/playerCompatibility";
import { cn } from "@/lib/utils";

interface PlayerCompatibilityCardProps {
  playerId: string;
  onboarding?: boolean;
  onOpenLink: (url: string) => void;
}

export function PlayerCompatibilityCard({
  playerId,
  onboarding = false,
  onOpenLink,
}: PlayerCompatibilityCardProps) {
  const profile = getCompatibilityProfile(playerId);
  const explainSetup = onboarding && profile.level === "setup";
  const mark = profile.level === "supported" ? "✓" : profile.level === "unknown" ? "?" : "!";

  const levelBadgeClass = cn(
    "inline-flex items-center gap-1 rounded-[var(--radius-sm)] border px-[7px] py-[3px] text-[11px] leading-[1.4]",
    profile.level === "supported"
      ? "border-success/35 bg-success/8 text-success"
      : "border-input bg-secondary text-foreground",
    onboarding && profile.level === "setup" && "font-semibold"
  );

  return (
    <div
      className={cn(
        "min-w-0 break-words",
        !onboarding && "rounded-[10px] border border-border bg-background px-3.5 py-3"
      )}
      data-support-level={profile.level}
      aria-label={t("UI_PlayerCompatibilityReferenceNotALiveTest")}
    >
      <div
        className={cn(
          "flex flex-wrap items-center justify-between gap-2",
          onboarding && "mb-3"
        )}
      >
        {onboarding ? (
          <div className="flex min-w-0 items-center gap-3">
            <img
              src={playerIconAssetUrl(profile.icon)}
              alt=""
              draggable={false}
              className={cn(
                "size-[44px] shrink-0 object-contain",
                profile.id === "other" && "invert dark:invert"
              )}
            />
            <h2 className="m-0 text-[23px] leading-[1.3] font-semibold">{profile.name}</h2>
          </div>
        ) : (
          <strong className="text-[12px] font-semibold">{t("UI_CompatibilityReference")}</strong>
        )}

        <span className={levelBadgeClass}>
          <span aria-hidden="true">{mark}</span>
          <span>{explainSetup ? t("UI_PluginRequired") : profile.label}</span>
        </span>
      </div>

      {onboarding ? (
        <p className="m-0 text-[14px] leading-[1.6] text-muted-foreground">{profile.summary}</p>
      ) : null}

      <div
        className={cn(
          onboarding && "my-6 border-y border-border py-5"
        )}
      >
        <dl
          className={cn(
            "grid grid-cols-1 md:grid-cols-3",
            onboarding ? "m-0 gap-4 md:gap-0" : "mt-3 mb-2.5 gap-2"
          )}
        >
          <div
            className={cn(
              "min-w-0",
              onboarding
                ? "md:pr-4"
                : "rounded-[var(--radius-sm)] border border-border px-2.5 py-[9px]"
            )}
          >
            <dt
              className={cn(
                "mb-[5px] text-muted-foreground",
                onboarding ? "text-[12px]" : "text-[11px]"
              )}
            >
              {onboarding ? t("UI_TrackRecognition") : t("UI_TrackInformation")}
            </dt>
            <dd
              className={cn(
                "m-0 leading-[1.5] font-medium text-foreground",
                onboarding ? "text-[14px]" : "text-[12px]"
              )}
            >
              {profile.information}
            </dd>
          </div>

          <div
            className={cn(
              "min-w-0",
              onboarding
                ? "md:border-l md:border-border md:px-4"
                : "rounded-[var(--radius-sm)] border border-border px-2.5 py-[9px]"
            )}
          >
            <dt
              className={cn(
                "mb-[5px] text-muted-foreground",
                onboarding ? "text-[12px]" : "text-[11px]"
              )}
            >
              {onboarding ? t("UI_LyricSynchronization") : t("UI_TimelineInformation")}
            </dt>
            <dd
              className={cn(
                "m-0 leading-[1.5] font-medium text-foreground",
                onboarding ? "text-[14px]" : "text-[12px]"
              )}
            >
              {profile.progress}
              {explainSetup ? t("UI_PluginRequired_1") : ""}
            </dd>
          </div>

          <div
            className={cn(
              "min-w-0",
              onboarding
                ? "md:border-l md:border-border md:pl-4"
                : "rounded-[var(--radius-sm)] border border-border px-2.5 py-[9px]"
            )}
          >
            <dt
              className={cn(
                "mb-[5px] text-muted-foreground",
                onboarding ? "text-[12px]" : "text-[11px]"
              )}
            >
              {t("UI_Preparation")}
            </dt>
            <dd
              className={cn(
                "m-0 leading-[1.5] font-medium text-foreground",
                onboarding ? "text-[14px]" : "text-[12px]"
              )}
            >
              {explainSetup ? t("UI_Install") : ""}
              {profile.preparation}
            </dd>
          </div>
        </dl>

        {onboarding ? (
          <p className="mt-4 mb-0 text-[12px] leading-[1.65] text-muted-foreground">
            {t("UI_CompatibilityReferenceNotALiveTest")}
          </p>
        ) : null}
      </div>

      {!onboarding ? (
        <p className="m-0 text-[12px] leading-[1.6] text-muted-foreground">{profile.summary}</p>
      ) : null}

      {profile.detailsLabel ? (
        <div className={cn(!onboarding && "mt-2.5")}>
          <h3
            className={cn(
              "m-0 leading-[1.6] font-semibold text-foreground",
              onboarding ? "text-[15px]" : "text-[12px]"
            )}
          >
            {profile.detailsLabel}
          </h3>

          {profile.steps && profile.steps.length > 0 ? (
            onboarding ? (
              <ol className="my-4 grid list-none gap-4 p-0 text-[14px] leading-[1.7] text-muted-foreground">
                {profile.steps.map((step, idx) => (
                  <li
                    key={idx}
                    className="grid grid-cols-[24px_minmax(0,1fr)] items-start gap-2.5"
                  >
                    <span
                      aria-hidden="true"
                      className="grid size-[22px] place-items-center rounded-full border border-input text-[12px] leading-none text-foreground"
                    >
                      {idx + 1}
                    </span>
                    <span>{step}</span>
                  </li>
                ))}
              </ol>
            ) : (
              <ol className="my-2.5 list-decimal space-y-[5px] pl-5 text-[12px] leading-[1.7] text-muted-foreground">
                {profile.steps.map((step, idx) => (
                  <li key={idx}>{step}</li>
                ))}
              </ol>
            )
          ) : null}

          {profile.link && !explainSetup ? (
            <div className="mt-2.5 text-[12px] leading-[1.7] text-muted-foreground">
              {profile.linkPrefix ? (
                <>
                  <span>{profile.linkPrefix}</span>
                  <button
                    type="button"
                    onClick={() => onOpenLink(profile.link!)}
                    className="cursor-pointer border-0 bg-transparent p-0 text-foreground underline underline-offset-[3px] hover:text-primary"
                  >
                    {profile.linkLabel}
                  </button>
                </>
              ) : (
                <Button
                  type="button"
                  variant="secondary"
                  size="sm"
                  className="h-7 rounded-[var(--radius-sm)] border border-input bg-secondary px-[9px] text-[11px] font-semibold text-foreground hover:bg-surface-hover"
                  onClick={() => onOpenLink(profile.link!)}
                >
                  {profile.linkLabel}
                </Button>
              )}
            </div>
          ) : null}

          {profile.note ? (
            <p
              className={cn(
                "mt-2 mb-0 text-muted-foreground",
                onboarding ? "text-[12px] leading-[1.65]" : "text-[11px] leading-[1.5]"
              )}
            >
              {profile.note}
            </p>
          ) : null}
        </div>
      ) : null}
    </div>
  );
}
