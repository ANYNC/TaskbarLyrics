using TaskbarLyrics.Core.Models;

namespace TaskbarLyrics.Core.Abstractions;

public interface ILyricPipelineCache
{
    ValueTask PrepareAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

    bool TryGetRaw(
        LyricProviderId providerId,
        string candidateId,
        out RawLyricPayload? payload,
        out LyricAcquisitionKind acquisition);

    void StoreRaw(RawLyricPayload payload, DateTimeOffset fetchedAtUtc);

    void Invalidate(LyricProviderId providerId, string candidateId);

    bool TryGetParsed(
        RawLyricPayload rawPayload,
        string parserId,
        string parserVersion,
        string normalizationVersion,
        out ParsedLyrics? parsedLyrics,
        out LyricAcquisitionKind acquisition);

    void StoreParsed(
        RawLyricPayload rawPayload,
        ParsedLyrics parsedLyrics,
        string parserId,
        string parserVersion,
        string normalizationVersion);
}
