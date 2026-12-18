import { AudioLines, Music2, Wrench } from "lucide-react";
import { t } from "@/lib/i18n";
import { playerIconAssetUrl, type PlayerCompatibilityProfile } from "@/lib/playerCompatibility";

interface PlayerCompatibilityCardProps {
  profile: PlayerCompatibilityProfile;
  sourceEnabled?: boolean;
}

export function PlayerCompatibilityCard({ profile, sourceEnabled }: PlayerCompatibilityCardProps) {
  const setup = profile.level === "setup";
  const level = profile.guideLevel ?? profile.level;
  const metrics = [
    { icon: Music2, label: t("UI_TrackRecognition"), value: profile.information },
    { icon: AudioLines, label: t("UI_LyricSynchronization"),
      value: setup ? t("UI_GuidePluginSync") : profile.guideLabel ?? profile.progress },
    { icon: Wrench, label: t("UI_Preparation"),
      value: (setup ? t("UI_Install") : "") + profile.preparation },
  ];

  return (
    <div data-support-level={level}>
      <div className="guide-header">
        <img src={playerIconAssetUrl(profile.icon)} width="40" height="40" alt="" draggable={false}
          className={profile.id === "other" ? "dark:invert" : undefined} />
        <div aria-live="polite" aria-atomic="true">
          <h2 id="guide-name">{profile.name}</h2>
          <span className="guide-level">
            <i aria-hidden />
            {setup ? t("UI_PluginRequired") : profile.guideLabel ?? profile.label}
          </span>
        </div>
        {sourceEnabled !== undefined && (
          <span className="guide-source">{t(sourceEnabled ? "UI_GuideSourceOn" : "UI_GuideSourceOff")}</span>
        )}
      </div>
      <p className="guide-summary">{profile.guideSummary ?? profile.summary}</p>
      <div className="guide-metrics">
        <dl>
          {metrics.map(({ icon: Icon, label, value }) => (
            <div key={label}>
              <dt><Icon size={14} aria-hidden />{label}</dt>
              <dd>{value}</dd>
            </div>
          ))}
        </dl>
        <p>{t("UI_CompatibilityReferenceNotALiveTest")}</p>
      </div>
      {(profile.steps || profile.extensionGuide) && (
        <div className="guide-steps">
          <h3>{profile.extensionGuide ? t("UI_PlayerExtensions") : profile.detailsLabel}</h3>
          {profile.steps && (
            <ol>
              {profile.steps.map((step, index) => (
                <li key={step}><b aria-hidden>{index + 1}</b><span>{step}</span></li>
              ))}
            </ol>
          )}
          {profile.extensionGuide && <p>{profile.extensionGuide}</p>}
          {profile.note && <small>{profile.note}</small>}
        </div>
      )}
    </div>
  );
}
