namespace TaskbarLyrics.App;

internal readonly record struct PlayerModuleVersion(int TimeStamp, int ImageSize)
{
    internal bool IsAllowed(ReadOnlySpan<PlayerModuleVersion> allowedVersions) =>
        allowedVersions.IsEmpty || allowedVersions.Contains(this);
}
