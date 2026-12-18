using System.IO;
using System.Net;
using System.Net.Http;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class UpdateDownloadPolicyTests
{
    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout, true)]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.BadGateway, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    public void OnlyTransientHttpStatusCodesAreRetried(HttpStatusCode status, bool expected) =>
        Assert.Equal(expected, AppUpdateService.IsTransientDownloadFailure(new HttpRequestException("response", null, status)));

    [Fact]
    public void NetworkReadFailuresCanRetryWithoutRetryingSecurityAndFileErrors()
    {
        Assert.True(AppUpdateService.IsTransientDownloadFailure(new HttpIOException(HttpRequestError.ResponseEnded, "incomplete response", null)));
        Assert.True(AppUpdateService.IsTransientDownloadFailure(new HttpRequestException(HttpRequestError.ConnectionError, "connection failed")));
        Assert.False(AppUpdateService.IsTransientDownloadFailure(new HttpRequestException(HttpRequestError.SecureConnectionError, "TLS validation failed")));
        Assert.False(AppUpdateService.IsTransientDownloadFailure(new HttpRequestException(HttpRequestError.InvalidResponse, "unexpected response")));
        Assert.False(AppUpdateService.IsTransientDownloadFailure(new InvalidDataException("bad digest")));
    }

    [Fact]
    public void FailureReasonsDistinguishTimeoutSpaceNetworkAndVerification()
    {
        Assert.Equal("DownloadTimeout", AppUpdateService.DownloadErrorCode(new TimeoutException()));
        Assert.Equal("InsufficientSpace", AppUpdateService.DownloadErrorCode(new IOException("full", unchecked((int)0x80070070))));
        Assert.Equal("NetworkError", AppUpdateService.DownloadErrorCode(new HttpRequestException()));
        Assert.Equal("VerificationFailed", AppUpdateService.DownloadErrorCode(new InvalidDataException()));
    }
}
