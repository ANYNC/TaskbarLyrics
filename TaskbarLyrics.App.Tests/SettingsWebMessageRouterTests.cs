using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class SettingsWebMessageRouterTests
{
    [Theory]
    [InlineData("floatingPanelBrightness")]
    [InlineData("floatingPanelTintOpacity")]
    [InlineData("embeddedPanelBrightness")]
    [InlineData("embeddedPanelTintOpacity")]
    [InlineData("embeddedPanelBlurAmount")]
    public void ParsesFloatingAppearancePreviewAndCommit(string key)
    {
        foreach (var type in new[] { "previewUpdate", "update" })
        {
            var message = SettingsWebMessageRouter.Parse($"{{\"version\":1,\"type\":\"{type}\",\"payload\":{{\"key\":\"{key}\",\"value\":0.7}}}}");
            Assert.NotNull(message);
            Assert.Equal(key, message.Key);
            Assert.Equal(0.7, message.Value!.Value.GetDouble());
        }
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ParseControlPanelSwitchThroughTheV1Envelope(bool enabled)
    {
        var message = SettingsWebMessageRouter.Parse(
            $"{{\"version\":1,\"type\":\"update\",\"payload\":{{\"key\":\"enableControlPanel\",\"value\":{enabled.ToString().ToLowerInvariant()}}}}}");

        Assert.NotNull(message);
        Assert.Equal("enableControlPanel", message.Key);
        Assert.Equal(enabled, message.Value!.Value.GetBoolean());
    }

    [Fact]
    public void ParseDeserializesTheV1UpdateEnvelope()
    {
        var message = SettingsWebMessageRouter.Parse("{\"version\":1,\"type\":\"update\",\"payload\":{\"key\":\"fontSize\",\"value\":18}}");

        Assert.NotNull(message);
        Assert.Equal("update", message.Type);
        Assert.Equal("fontSize", message.Key);
        Assert.Equal(18, message.Value!.Value.GetInt32());
    }

    [Theory]
    [InlineData("taskbarXAnchorPercent", "72.5", 72.5)]
    [InlineData("taskbarXAnchorPercent", "120", 100)]
    [InlineData("taskbarYAnchorPercent", "-20", 0)]
    [InlineData("taskbarYAnchorPercent", "null", 50)]
    public void ParseTaskbarAnchorPreviewThroughTheV1Envelope(string key, string value, double expected)
    {
        var message = SettingsWebMessageRouter.Parse($"{{\"version\":1,\"type\":\"previewUpdate\",\"payload\":{{\"key\":\"{key}\",\"value\":{value}}}}}");

        Assert.NotNull(message);
        Assert.Equal("previewUpdate", message.Type);
        Assert.Equal(key, message.Key);
        Assert.Equal(expected, SettingsWindow.ReadTaskbarAnchorPercent(message.Value ?? default, 50));
    }

    [Fact]
    public void ParseDeserializesTheFloatingWindowSettingThroughTheV1Envelope()
    {
        var message = SettingsWebMessageRouter.Parse(
            "{\"version\":1,\"type\":\"update\",\"payload\":{\"key\":\"useFloatingWindow\",\"value\":true}}");

        Assert.NotNull(message);
        Assert.Equal("useFloatingWindow", message.Key);
        Assert.True(message.Value!.Value.GetBoolean());
    }

    [Fact]
    public void ParsePreservesTheLyricDiagnosticCandidateModeWithoutFetchMetadata()
    {
        var message = SettingsWebMessageRouter.Parse(
            "{\"version\":1,\"type\":\"applyLyricDiagnosticCandidate\",\"payload\":{\"providerId\":\"QQMusic\",\"candidateId\":\"candidate-1\",\"mode\":\"remember\"}}");

        Assert.NotNull(message);
        Assert.Equal("applyLyricDiagnosticCandidate", message.Type);
        Assert.Equal("QQMusic", message.Payload!.Value.GetProperty("providerId").GetString());
        Assert.Equal("candidate-1", message.Payload!.Value.GetProperty("candidateId").GetString());
        Assert.Equal("remember", message.Payload!.Value.GetProperty("mode").GetString());
        Assert.False(message.Payload.Value.TryGetProperty("fetchMetadata", out _));
    }

    [Theory]
    [InlineData("current")]
    [InlineData("remember")]
    public void TryParseLyricDiagnosticCandidateApplyRequestAcceptsKnownModes(string mode)
    {
        var message = SettingsWebMessageRouter.Parse(
            $"{{\"version\":1,\"type\":\"applyLyricDiagnosticCandidate\",\"payload\":{{\"providerId\":\"QQMusic\",\"candidateId\":\"candidate-1\",\"mode\":\"{mode}\"}}}}");

        Assert.True(SettingsWebMessageRouter.TryParseLyricDiagnosticCandidateApplyRequest(
            message!.Value,
            out var request));
        Assert.Equal(mode, request!.Mode.ToString(), ignoreCase: true);
        Assert.Equal("QQMusic", request.ProviderId);
        Assert.Equal("candidate-1", request.CandidateId);
    }

    [Fact]
    public void TryParseLyricDiagnosticCandidateApplyRequestDefaultsLegacyPayloadToCurrent()
    {
        var message = SettingsWebMessageRouter.Parse(
            "{\"version\":1,\"type\":\"applyLyricDiagnosticCandidate\",\"payload\":{\"providerId\":\"QQMusic\",\"candidateId\":\"candidate-1\"}}");

        Assert.True(SettingsWebMessageRouter.TryParseLyricDiagnosticCandidateApplyRequest(
            message!.Value,
            out var request));
        Assert.Equal(LyricDiagnosticApplyMode.Current, request!.Mode);
    }

    [Theory]
    [InlineData("forever")]
    [InlineData("")]
    public void TryParseLyricDiagnosticCandidateApplyRequestRejectsUnknownModes(string mode)
    {
        var message = SettingsWebMessageRouter.Parse(
            $"{{\"version\":1,\"type\":\"applyLyricDiagnosticCandidate\",\"payload\":{{\"providerId\":\"QQMusic\",\"candidateId\":\"candidate-1\",\"mode\":\"{mode}\"}}}}");

        Assert.False(SettingsWebMessageRouter.TryParseLyricDiagnosticCandidateApplyRequest(
            message!.Value,
            out _));
    }

    [Fact]
    public void TryParseLyricDiagnosticRunRequestSupportsDefaultAndCustomQueryPayloads()
    {
        var defaultMessage = SettingsWebMessageRouter.Parse(
            "{\"version\":1,\"type\":\"runLyricDiagnostics\",\"payload\":{}}");
        Assert.True(SettingsWebMessageRouter.TryParseLyricDiagnosticRunRequest(
            defaultMessage!.Value,
            out var defaultQuery));
        Assert.Null(defaultQuery);

        var customMessage = SettingsWebMessageRouter.Parse(
            "{\"version\":1,\"type\":\"runLyricDiagnostics\",\"payload\":{\"customQuery\":{\"title\":\"  晴天  \",\"artist\":\" 周杰伦 \",\"album\":\"\"}}}");
        Assert.True(SettingsWebMessageRouter.TryParseLyricDiagnosticRunRequest(
            customMessage!.Value,
            out var customQuery));
        Assert.NotNull(customQuery);
        Assert.Equal("晴天", customQuery!.Title);
        Assert.Equal("周杰伦", customQuery.Artist);
        Assert.Equal(string.Empty, customQuery.Album);
    }

    [Theory]
    [InlineData("{\"version\":1,\"type\":\"runLyricDiagnostics\",\"payload\":{\"customQuery\":{\"title\":\"   \"}}}")]
    [InlineData("{\"version\":1,\"type\":\"runLyricDiagnostics\",\"payload\":{\"customQuery\":{\"title\":\"Song\\nNext\"}}}")]
    [InlineData("{\"version\":1,\"type\":\"runLyricDiagnostics\",\"payload\":{\"customQuery\":{\"title\":\"Song\",\"artist\":123}}}")]
    [InlineData("{\"version\":1,\"type\":\"runLyricDiagnostics\",\"payload\":\"invalid\"}")]
    public void TryParseLyricDiagnosticRunRequestRejectsInvalidPayloads(string json)
    {
        var message = SettingsWebMessageRouter.Parse(json);
        Assert.False(SettingsWebMessageRouter.TryParseLyricDiagnosticRunRequest(
            message!.Value,
            out _));
    }

    [Fact]
    public void ParseWhenMessageIsEmptyReturnsNull()
    {
        Assert.Null(SettingsWebMessageRouter.Parse(""));
    }

    [Fact]
    public void ParseWhenVersionIsUnsupportedReturnsNull()
    {
        Assert.Null(SettingsWebMessageRouter.Parse("{\"version\":2,\"type\":\"ready\",\"payload\":{}}"));
        Assert.Null(SettingsWebMessageRouter.Parse("{\"version\":1,\"type\":\"ready\",\"payload\":"));
    }
    [Theory]
    [InlineData("Left")]
    [InlineData("Right")]
    public void ParseCoverPositionThroughV1Envelope(string position)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            version = 1,
            type = "update",
            payload = new { key = "coverPosition", value = position }
        });
        var message = SettingsWebMessageRouter.Parse(json);
        Assert.NotNull(message);
        Assert.Equal("coverPosition", message.Key);
        Assert.Equal(position, message.Value!.Value.GetString());
    }

}
