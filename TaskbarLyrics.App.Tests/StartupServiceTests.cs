using TaskbarLyrics.App;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class StartupServiceTests
{
    private const string InstalledPath = @"D:\Program Files\TaskbarLyrics\TaskbarLyrics.exe";

    [Theory]
    [InlineData("\"D:\\Program Files\\TaskbarLyrics\\TaskbarLyrics.exe\"", true)]
    [InlineData("\"d:\\program files\\taskbarlyrics\\TASKBARLYRICS.EXE\"", true)]
    [InlineData("\"D:\\Portable Apps\\TaskbarLyrics.exe\"", false)]
    [InlineData("\"D:\\Program Files\\TaskbarLyrics\\TaskbarLyrics.exe\" --other", false)]
    [InlineData(null, false)]
    public void RegistrationBelongsToTheExactExecutable(string? startupCommand, bool expected)
    {
        Assert.Equal(expected, StartupService.MatchesExecutable(startupCommand, InstalledPath));
    }
}
