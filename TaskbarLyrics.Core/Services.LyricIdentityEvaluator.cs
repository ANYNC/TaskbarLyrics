using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.Core.Services;

public static class LyricIdentityEvaluator
{
    public static LyricCandidateEvaluation Evaluate(
        TrackIdentity originalTrack,
        SourceTrackCandidate candidate,
        int minimumAcceptedMatchScore = LyricMatchingPolicy.MinimumAcceptedMatchScore,
        int immediateAcceptanceScore = LyricMatchingPolicy.ImmediateAcceptanceScore)
    {
        ArgumentNullException.ThrowIfNull(originalTrack);
        ArgumentNullException.ThrowIfNull(candidate);

        var (threshold, immediate) = LyricMatchingPolicy.NormalizeScoreThresholds(
            minimumAcceptedMatchScore,
            immediateAcceptanceScore);
        var track = new TrackInfo(
            originalTrack.TrackId,
            originalTrack.Title,
            string.Join(", ", originalTrack.Artists),
            originalTrack.Album,
            originalTrack.SourceApp,
            originalTrack.Duration,
            originalTrack.SongId);
        var score = LyricMatcher.Score(
            track,
            candidate.Title,
            string.Join(", ", candidate.Artists),
            (int)Math.Round(candidate.Duration.TotalSeconds),
            candidate.Album,
            immediate);
        return score > 0 && score >= threshold
            ? LyricCandidateEvaluation.Accepted(score)
            : LyricCandidateEvaluation.Rejected(
                score,
                score == 0 ? "identity-conflict" : "below-admission-threshold");
    }
}

public static class ProviderSongIdPolicy
{
    public static bool CanUseDirectSongId(
        TrackIdentity track,
        LyricProviderId providerId)
    {
        if (string.IsNullOrWhiteSpace(track.SongId))
        {
            return false;
        }

        var playerProvider = providerId == KnownLyricProviders.QQMusicV2 ? KnownLyricProviders.QQMusic : providerId;
        return LyricSourceRoutingPolicy.TryGetOfficialProvider(track.SourceApp, out var officialProvider) &&
               string.Equals(officialProvider, playerProvider.Value, StringComparison.OrdinalIgnoreCase);
    }
}
