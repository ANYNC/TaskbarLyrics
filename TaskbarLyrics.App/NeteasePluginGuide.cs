using TaskbarLyrics.Core.Models;

namespace TaskbarLyrics.App;

// One gate per app, including when the lyrics STA recreates its window.
internal sealed class NeteasePluginGuide
{
    private int _started;

    internal bool TryBegin(AppSettings settings, TrackInfo? track, bool playing) =>
        Volatile.Read(ref _started) == 0 && playing && track?.SourceApp == "Netease" &&
        settings.EnableNetease && !settings.HasCheckedNeteasePlugins &&
        Interlocked.Exchange(ref _started, 1) == 0;

    internal static bool TryComplete(AppSettings current, BetterNcmEnvironment environment, Func<bool> notify)
    {
        if (!current.EnableNetease || current.HasCheckedNeteasePlugins || !environment.Supported)
            return false;

        // Unknown or unreadable components are not proof of a missing plugin.
        return environment.CanInstall ? notify() : environment.Ready;
    }
}
