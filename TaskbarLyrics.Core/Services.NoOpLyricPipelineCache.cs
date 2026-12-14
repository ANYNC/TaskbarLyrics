using TaskbarLyrics.Core.Abstractions;
using TaskbarLyrics.Core.Models;

namespace TaskbarLyrics.Core.Services;

internal sealed class NoOpLyricPipelineCache : ILyricPipelineCache
{
    public static NoOpLyricPipelineCache Instance { get; } = new();

    public bool TryGetRaw(
        LyricProviderId providerId,
        string candidateId,
        out RawLyricPayload? payload,
        out LyricAcquisitionKind acquisition)
    {
        payload = null;
        acquisition = LyricAcquisitionKind.Unknown;
        return false;
    }

    public void StoreRaw(RawLyricPayload payload, DateTimeOffset fetchedAtUtc)
    {
    }

    public void Invalidate(LyricProviderId providerId, string candidateId)
    {
    }

    public bool TryGetParsed(
        RawLyricPayload rawPayload,
        string parserId,
        string parserVersion,
        string normalizationVersion,
        out ParsedLyrics? parsedLyrics,
        out LyricAcquisitionKind acquisition)
    {
        parsedLyrics = null;
        acquisition = LyricAcquisitionKind.Unknown;
        return false;
    }

    public void StoreParsed(
        RawLyricPayload rawPayload,
        ParsedLyrics parsedLyrics,
        string parserId,
        string parserVersion,
        string normalizationVersion)
    {
    }
}
