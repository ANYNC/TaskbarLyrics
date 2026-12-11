using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TaskbarLyrics.Core.Abstractions;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.Core.Services;

internal static class ResolvedLyricCacheRecords
{
    private const string CacheKeyVersion = "resolved-lyrics-key-v1";
    private const string ScopedCacheKeyVersion = "resolved-lyrics-key-v2";
    internal static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    internal static ResolvedLyricCacheStoreResult PrepareStore(
        TrackInfo track, ResolvedLyrics resolvedLyrics, string? context,
        out string key, out ResolvedLyricCacheEntry entry)
    {
        key = string.Empty;
        entry = null!;
        if (track is null || resolvedLyrics is null)
        {
            return new(false, "当前歌曲或歌词内容不可用。");
        }

        if (!TryCreateCacheKey(track.Title, track.Artist, context, out key))
        {
            Log.Warn($"Resolved lyric cache rejected track '{track.Id}', candidate '{resolvedLyrics.CandidateId}': title or artist is invalid.");
            return new(false, "当前歌曲缺少有效的标题或歌手。");
        }

        if (!TryCreateEntry(track, resolvedLyrics, context, out entry))
        {
            var reason = GetContentValidationFailure(resolvedLyrics.Content) ?? "歌词来源或候选信息无效";
            Log.Warn($"Resolved lyric cache rejected track '{track.Id}', candidate '{resolvedLyrics.CandidateId}': {reason}.");
            return new(false, $"{reason}。");
        }

        return new(true, null);
    }

    private static bool TryCreateEntry(
        TrackInfo track,
        ResolvedLyrics resolvedLyrics,
        string? context,
        out ResolvedLyricCacheEntry entry)
    {
        entry = new ResolvedLyricCacheEntry(
            track.Id,
            track.Title,
            track.Artist,
            track.Album,
            track.SourceApp,
            track.Duration,
            track.SongId,
            resolvedLyrics.ProviderId.Value,
            resolvedLyrics.CandidateId,
            resolvedLyrics.Acquisition,
            resolvedLyrics.Diagnostics is null
                ? null
                : new Dictionary<string, string>(resolvedLyrics.Diagnostics, StringComparer.Ordinal),
            resolvedLyrics.Content,
            context);
        return IsValidEntryForTrack(track, entry);
    }

    internal static bool TryConvertLegacyBinding(
        LegacyBindingRecord? binding,
        out string key,
        out ResolvedLyricCacheEntry? entry)
    {
        key = string.Empty;
        entry = null;
        if (binding is null ||
            !TryCreateCacheKey(binding.Title, binding.Artist, out key) ||
            binding.Duration <= TimeSpan.Zero)
        {
            return false;
        }

        entry = new ResolvedLyricCacheEntry(
            binding.TrackId,
            binding.Title,
            binding.Artist,
            binding.Album,
            binding.SourceApp,
            binding.Duration,
            binding.SongId,
            binding.ProviderId,
            binding.CandidateId,
            binding.Acquisition,
            binding.Diagnostics,
            binding.Content);
        if (!IsValidEntry(key, entry))
        {
            entry = null;
            return false;
        }

        return true;
    }

    internal static bool IsValidEntry(string key, ResolvedLyricCacheEntry? entry)
    {
        return entry is not null &&
            TryCreateCacheKey(entry.Title, entry.Artist, entry.SelectionContext, out var expectedKey) &&
            string.Equals(key, expectedKey, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(entry.ProviderId) &&
            !string.IsNullOrWhiteSpace(entry.CandidateId) &&
            Enum.IsDefined(entry.Acquisition) &&
            entry.Diagnostics is not null &&
            entry.Diagnostics.All(pair =>
                !string.IsNullOrWhiteSpace(pair.Key) && pair.Value is not null) &&
            IsValidContent(entry.Content);
    }

    private static bool IsValidEntryForTrack(TrackInfo track, ResolvedLyricCacheEntry entry) =>
        TryCreateCacheKey(track.Title, track.Artist, entry.SelectionContext, out var key) &&
        IsValidEntry(key, entry);

    internal static bool TryCreateResolvedLyrics(
        ResolvedLyricCacheEntry entry,
        LyricAcquisitionKind acquisition,
        out ResolvedLyrics? resolvedLyrics)
    {
        resolvedLyrics = null;
        if (!IsValidContent(entry.Content) ||
            string.IsNullOrWhiteSpace(entry.ProviderId) ||
            string.IsNullOrWhiteSpace(entry.CandidateId) ||
            entry.Diagnostics is null)
        {
            return false;
        }

        try
        {
            resolvedLyrics = CreateResolvedLyrics(entry, acquisition);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static ResolvedLyrics CreateResolvedLyrics(
        ResolvedLyricCacheEntry entry,
        LyricAcquisitionKind acquisition) =>
        new(
            entry.Content!,
            new LyricProviderId(entry.ProviderId!),
            entry.CandidateId!,
            acquisition,
            new Dictionary<string, string>(entry.Diagnostics!, StringComparer.Ordinal));

    private static bool IsValidContent(ParsedLyrics? content) => GetContentValidationFailure(content) is null;

    private static string? GetContentValidationFailure(ParsedLyrics? content)
    {
        if (content is null)
        {
            return "歌词内容缺失";
        }

        if (!Enum.IsDefined(content.TimingKind) ||
            !Enum.IsDefined(content.TimingProvenance) ||
            !Enum.IsDefined(content.Format) ||
            content.Lines is null ||
            (!content.IsPureMusic && content.Lines.Count == 0))
        {
            return "歌词结构无效";
        }

        for (var lineIndex = 0; lineIndex < content.Lines.Count; lineIndex++)
        {
            var line = content.Lines[lineIndex];
            if (line is null ||
                string.IsNullOrWhiteSpace(line.Text) ||
                line.StartTime < TimeSpan.Zero ||
                (line.EndTime is { } endTime && endTime < line.StartTime) ||
                line.Segments is null)
            {
                return $"第 {lineIndex + 1} 行无效";
            }

            for (var segmentIndex = 0; segmentIndex < line.Segments.Count; segmentIndex++)
            {
                var segment = line.Segments[segmentIndex];
                if (segment is null ||
                    segment.StartTime < line.StartTime ||
                    segment.EndTime <= segment.StartTime ||
                    string.IsNullOrEmpty(segment.Text) ||
                    (line.EndTime is { } lineEnd && segment.EndTime > lineEnd))
                {
                    return $"第 {lineIndex + 1} 行的第 {segmentIndex + 1} 个片段无效";
                }
            }
        }

        return null;
    }

    private static bool TryCreateCacheKey(
        string? title,
        string? artist,
        out string key)
        => TryCreateCacheKey(title, artist, null, out key);

    internal static bool TryCreateCacheKey(
        string? title,
        string? artist,
        string? context,
        out string key)
    {
        key = string.Empty;
        var normalizedTitle = NormalizeRequired(title);
        var normalizedArtist = NormalizeRequired(artist);
        if (normalizedTitle is null || normalizedArtist is null)
        {
            return false;
        }

        var canonical = string.Concat(
            context is null ? CacheKeyVersion : ScopedCacheKeyVersion,
            ":title:", normalizedTitle.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ":", normalizedTitle,
            ":artist:", normalizedArtist.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ":", normalizedArtist,
            context is null ? "" : $":context:{context.Length}:{context}");
        key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        return true;
    }

    private static string? NormalizeRequired(string? value)
    {
        if (value is null)
        {
            return null;
        }

        string normalized;
        try
        {
            normalized = value.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException)
        {
            return null;
        }

        var builder = new StringBuilder(normalized.Length);
        var pendingWhitespace = false;
        foreach (var character in normalized)
        {
            if (char.IsWhiteSpace(character))
            {
                pendingWhitespace = builder.Length > 0;
                continue;
            }

            if (pendingWhitespace)
            {
                builder.Append(' ');
                pendingWhitespace = false;
            }

            builder.Append(character);
        }

        var result = builder.ToString().Trim();
        return string.IsNullOrEmpty(result) ? null : result.ToUpperInvariant();
    }

    internal sealed record LegacyStoreEnvelope(
        int Version,
        IReadOnlyList<LegacyBindingRecord?>? Bindings);

    internal sealed record LegacyBindingRecord(
        string? TrackId,
        string? Title,
        string? Artist,
        string? Album,
        string? SourceApp,
        TimeSpan Duration,
        string? SongId,
        string? ProviderId,
        string? CandidateId,
        LyricAcquisitionKind Acquisition,
        IReadOnlyDictionary<string, string>? Diagnostics,
        ParsedLyrics? Content);
}
