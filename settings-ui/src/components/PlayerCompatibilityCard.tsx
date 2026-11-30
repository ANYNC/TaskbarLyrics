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
  sourceStatusLabel?: string | null;
  sourceStatusEnabled?: boolean;
  onOpenLink: (url: string) => void;
}

export function PlayerCompatibilityCard({
  playerId,
  onboarding = false,
  sourceStatusLabel,
  sourceStatusEnabled = false,
  onOpenLink,
}: PlayerCompatibilityCardProps) {
  const profile = getCompatibilityProfile(playerId);
  const explainSetup = onboarding && profile.level === "setup";
  const mark = profile.level === "supported" ? "✓" : profile.level === "unknown" ? "?" : "!";

  const levelBadgeClass = cn(
    "inline-flex items-center gap-1 rounded-full border px-2 py-0.5 text-[11px] leading-[1.4] font-medium whitespace-nowrap",
    profile.level === "supported"
      ? "border-success/35 bg-success/10 text-success"
      : profile.level === "setup" || profile.level === "limited"
        ? "border-warning/35 bg-warning/12 text-warning"
        : "border-input bg-secondary text-muted-foreground"
  );

  return (
    <div
      className={cn(
        "min-w-0 break-words",
        !onboarding && "rounded-[var(--radius)] border border-border bg-background px-3.5 py-3"
      )}
      data-support-level={profile.level}
      aria-label={t("UI_PlayerCompatibilityReferenceNotALiveTest")}
    >
      <div
        className={cn(
          "flex flex-wrap items-center justify-between gap-2.5",
          onboarding && "mb-2.5"
        )}
      >
        {onboarding ? (
          <div className="flex min-w-0 items-center gap-3">
            <img
              src={playerIconAssetUrl(profile.icon)}
              alt=""
              draggable={false}
              className={cn(
                "size-10 shrink-0 object-contain",
                profile.id === "other" && "dark:invert"
              )}
            />
            <h2 className="m-0 truncate text-[19px] leading-[1.3] font-bold">{profile.name}</h2>
          </div>
        ) : (
          <strong className="text-[12px] font-semibold">{t("UI_CompatibilityReference")}</strong>
        )}

        <div className="flex shrink-0 flex-wrap items-center gap-1.5">
          {onboarding && sourceStatusLabel ? (
            <span className="inline-flex items-center gap-1.5 rounded-full border border-border bg-background px-2 py-0.5 text-[11px] leading-[1.4] font-medium whitespace-nowrap text-muted-foreground">
              <span
                aria-hidden="true"
                className={cn(
                  "size-1.5 rounded-full",
                  sourceStatusEnabled ? "bg-success" : "bg-subtle"
                )}
              />
              <span>{sourceStatusLabel}</span>
            </span>
          ) : null}
          <span className={levelBadgeClass}>
            <span aria-hidden="true">{mark}</span>
            <span>{explainSetup ? t("UI_PluginRequired") : profile.label}</span>
          </span>
        </div>
      </div>

      {onboarding ? (
        <p className="m-0 text-[13px] leading-[1.6] text-muted-foreground">{profile.summary}</p>
      ) : null}

      <div
        className={cn(
          onboarding && "my-5 border-y border-border py-4"
        )}
      >
        <dl
          className={cn(
            "grid grid-cols-1 md:grid-cols-3",
            onboarding ? "m-0 gap-2.5" : "mt-3 mb-2.5 gap-2"
          )}
        >
          <div
            className={cn(
              "min-w-0 rounded-[var(--radius-sm)] border border-border",
              onboarding
                ? "bg-[color-mix(in_oklch,var(--foreground)_3%,var(--card))] px-3 py-2.5"
                : "px-2.5 py-[9px]"
            )}
          >
            <dt className="mb-1 text-[11px] text-muted-foreground">
              {onboarding ? t("UI_TrackRecognition") : t("UI_TrackInformation")}
            </dt>
            <dd
              className={cn(
                "m-0 leading-[1.45] font-semibold text-foreground",
                onboarding ? "text-[13px]" : "text-[12px]"
              )}
            >
              {profile.information}
            </dd>
          </div>

          <div
            className={cn(
              "min-w-0 rounded-[var(--radius-sm)] border border-border",
              onboarding
                ? "bg-[color-mix(in_oklch,var(--foreground)_3%,var(--card))] px-3 py-2.5"
                : "px-2.5 py-[9px]"
            )}
          >
            <dt className="mb-1 text-[11px] text-muted-foreground">
              {onboarding ? t("UI_LyricSynchronization") : t("UI_TimelineInformation")}
            </dt>
            <dd
              className={cn(
                "m-0 leading-[1.45] font-semibold text-foreground",
                onboarding ? "text-[13px]" : "text-[12px]"
              )}
            >
              {profile.progress}
              {explainSetup ? t("UI_PluginRequired_1") : ""}
            </dd>
          </div>

          <div
            className={cn(
              "min-w-0 rounded-[var(--radius-sm)] border border-border",
              onboarding
                ? "bg-[color-mix(in_oklch,var(--foreground)_3%,var(--card))] px-3 py-2.5"
                : "px-2.5 py-[9px]"
            )}
          >
            <dt className="mb-1 text-[11px] text-muted-foreground">{t("UI_Preparation")}</dt>
            <dd
              className={cn(
                "m-0 leading-[1.45] font-semibold text-foreground",
                onboarding ? "text-[13px]" : "text-[12px]"
              )}
            >
              {explainSetup ? t("UI_Install") : ""}
              {profile.preparation}
            </dd>
          </div>
        </dl>

        {onboarding ? (
          <p className="mt-3 mb-0 text-[11px] leading-[1.55] text-muted-foreground">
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
              "m-0 leading-[1.5] font-semibold text-foreground",
              onboarding ? "text-[13px]" : "text-[12px]"
            )}
          >
            {profile.detailsLabel}
          </h3>

          {profile.steps && profile.steps.length > 0 ? (
            onboarding ? (
              <ol className="my-3 grid list-none gap-2.5 p-0 text-[12px] leading-[1.65] text-muted-foreground">
                {profile.steps.map((step, idx) => (
                  <li
                    key={idx}
                    className="grid grid-cols-[22px_minmax(0,1fr)] items-start gap-2.5"
                  >
                    <span
                      aria-hidden="true"
                      className="grid size-[20px] place-items-center rounded-full border border-input bg-secondary text-[11px] leading-none font-semibold text-foreground"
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
                onboarding ? "text-[11px] leading-[1.6]" : "text-[11px] leading-[1.5]"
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
