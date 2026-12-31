using TaskbarLyrics.Core.Models;

namespace TaskbarLyrics.App;

internal enum PlayResult { Sent, Confirmed, Changed, Unavailable, Unconfirmed, BridgeOffline, AdjacentOnly, Shuffle }

internal static class QueuePlayback
{
    // SMTC has no select-by-index operation. Do not synthesize a series of
    // "next" commands, change the playback mode, or reconstruct the queue.
    internal static int AdjacentStep(PlaybackQueue queue, QueueSong target, TrackInfo? track, bool wrap)
    {
        var current = queue.Find(track);
        var destination = Array.IndexOf(queue.Songs, target);
        if (current < 0 || destination < 0 || destination == current || queue.Songs.Length < 2) return 0;
        var step = destination - current;
        if (Math.Abs(step) == 1 && Math.Abs(queue.Songs[current].Number - target.Number) == 1) return step;
        if (wrap && Math.Abs(step) == queue.Songs.Length - 1 &&
            queue.Songs[0].Number == 1 && queue.Songs[^1].Number == queue.Songs.Length)
            return -Math.Sign(step);
        return 0;
    }

    internal static bool IsTarget(PlaybackQueue queue, QueueSong song, TrackInfo? track)
    {
        var index = queue.Find(track);
        return index >= 0 && queue.Songs[index] == song;
    }
}
