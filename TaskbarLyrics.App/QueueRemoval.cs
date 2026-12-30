namespace TaskbarLyrics.App;

internal enum QueueActionResult { Located, Removed, Changed, Manual, Unconfirmed, Unsupported, Offline }

internal static class QueueRemoval
{
    internal static bool CanRemove(PlaybackQueue queue, QueueSong target) =>
        queue.Source == "Netease" && NeteaseQueueBridge.ContainsOnlyOnce(queue, target);

    internal static bool RemovedOnly(PlaybackQueue original, QueueSong target, PlaybackQueue? current)
    {
        if (current is not { } live || live.Source != original.Source ||
            live.Songs.Length != original.Songs.Length - 1) return false;
        var index = Array.IndexOf(original.Songs, target);
        if (index < 0 || original.Songs.Count(s => s.Id == target.Id) != 1) return false;
        for (int i = 0; i < live.Songs.Length; i++)
        {
            var expected = original.Songs[i < index ? i : i + 1];
            if (live.Songs[i].Id != expected.Id) return false;
        }
        return true;
    }

    internal static async Task<(QueueActionResult Result, PlaybackQueue? Queue)> ExecuteAsync(
        PlaybackQueue original, QueueSong target, PlaybackQueueReader reader, CancellationToken token)
    {
        if (original.Source != "Netease") return (QueueActionResult.Unsupported, null);
        if (!CanRemove(original, target)) return (QueueActionResult.Changed, null);
        var reply = await NeteaseQueueBridge.RemoveAsync(original, target, reader, token);
        if (reply == NeteaseQueueBridge.Reply.Changed) return (QueueActionResult.Changed, null);
        if (reply == NeteaseQueueBridge.Reply.Offline) return (QueueActionResult.Offline, null);
        // The client updates its in-memory store first, then its local queue.
        // Observe the second update without ever repeating the write request.
        for (var attempt = 0; attempt < 16; attempt++)
        {
            var observed = reader.Read(original.Source, token);
            if (RemovedOnly(original, target, observed)) return (QueueActionResult.Removed, observed);
            if (observed is { } live && !original.Songs.SequenceEqual(live.Songs))
                return (QueueActionResult.Changed, live);
            await Task.Delay(160, token);
        }
        return (QueueActionResult.Unconfirmed, null);
    }
}
