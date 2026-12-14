using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class PlayerModuleVersionTests
{
    private static readonly PlayerModuleVersion Qq2192 = new(0x68D89F15, 0xC46000);
    private static readonly PlayerModuleVersion Qq2290 = new(0x6B1BAAAF, 0xE52000);

    [Fact]
    public void EmptyAllowlistAcceptsAnyModuleVersion()
    {
        Assert.True(Qq2192.IsAllowed([]));
        Assert.True(Qq2290.IsAllowed([]));
    }

    [Fact]
    public void NonemptyAllowlistRequiresBothPartsOfTheModuleVersion()
    {
        Assert.True(Qq2192.IsAllowed([Qq2192]));
        Assert.False(Qq2192.IsAllowed([Qq2290]));
        Assert.False(Qq2192.IsAllowed([Qq2192 with { ImageSize = Qq2290.ImageSize }]));
        Assert.False(Qq2192.IsAllowed([Qq2192 with { TimeStamp = Qq2290.TimeStamp }]));
    }
}
