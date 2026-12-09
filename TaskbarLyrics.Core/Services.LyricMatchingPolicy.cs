namespace TaskbarLyrics.Core.Services;

public static class LyricMatchingPolicy
{
    public const int MinimumAcceptedMatchScore = 80;
    public const int MinimumConfigurableMatchScore = 30;
    public const int MaximumConfigurableMatchScore = 95;
    public const int ImmediateAcceptanceScore = 95;
    public const int MinimumConfigurableImmediateScore = 30;
    public const int MaximumConfigurableImmediateScore = 100;

    // 跨语言歌手候选只是未验证的别名假设：保持可准入（>= MinimumAcceptedMatchScore），
    // 但封顶在立即接受线之下，避免其压过歌手证据确凿的同语言候选。
    public const int CrossScriptArtistMaxScore = ImmediateAcceptanceScore - 1;

    public static readonly TimeSpan DurationConflictThreshold = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan OnlineSourceTimeout = TimeSpan.FromSeconds(5);

    public static int NormalizeMinimumAcceptedMatchScore(int score) =>
        Math.Clamp(score, MinimumConfigurableMatchScore, MaximumConfigurableMatchScore);

    public static int NormalizeImmediateAcceptanceScore(
        int score,
        int minimumAcceptedMatchScore = MinimumAcceptedMatchScore)
    {
        var minAccepted = NormalizeMinimumAcceptedMatchScore(minimumAcceptedMatchScore);
        return Math.Clamp(score, Math.Max(MinimumConfigurableImmediateScore, minAccepted), MaximumConfigurableImmediateScore);
    }

    public static (int MinimumAccepted, int ImmediateAcceptance) NormalizeScoreThresholds(
        int minimumAcceptedMatchScore,
        int immediateAcceptanceScore)
    {
        var minAccepted = NormalizeMinimumAcceptedMatchScore(minimumAcceptedMatchScore);
        var immediate = NormalizeImmediateAcceptanceScore(immediateAcceptanceScore, minAccepted);
        return (minAccepted, immediate);
    }

    public static int GetCrossScriptArtistMaxScore(int immediateAcceptanceScore = ImmediateAcceptanceScore) =>
        Math.Max(
            0,
            Math.Clamp(immediateAcceptanceScore, MinimumConfigurableImmediateScore, MaximumConfigurableImmediateScore) - 1);
}
