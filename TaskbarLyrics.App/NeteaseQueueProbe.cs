using System.IO;

namespace TaskbarLyrics.App;

// CheckRemove validates the whole queue order. Never carry its permissions to another list.
internal sealed class NeteaseQueueProbe(
    string manifest, Func<PlaybackQueue, CancellationToken, Task<NeteaseQueueBridge.Reply>> probe,
    TimeProvider? clock = null)
{
    private sealed record Entry(WeakReference<QueueSong[]> Songs, PlaylistFileStamp Manifest,
        long VerifiedAt, HashSet<int>? Playable, HashSet<int>? Removable, QueuePlayLimit Limit);

    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(30);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private Entry? _cached;

    internal static NeteaseQueueProbe CreateDefault() => new(
        Path.Combine(NeteaseQueueBridge.DirectoryPath, "manifest.json"), NeteaseQueueBridge.ProbeAsync);

    internal void Invalidate() => Volatile.Write(ref _cached, null);

    internal async Task<QueueSnapshot> ApplyAsync(QueueSnapshot snapshot, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (PlaylistFileStamp.Read(manifest) is not { } stamp)
        {
            Invalidate();
            return snapshot with { Limit = QueuePlayLimit.BridgeOffline };
        }

        var songs = snapshot.Queue.Songs;
        var cached = Volatile.Read(ref _cached);
        if (cached is null || cached.Manifest != stamp || !cached.Songs.TryGetTarget(out var previous) ||
            !ReferenceEquals(previous, songs) || _clock.GetElapsedTime(cached.VerifiedAt) >= RetryInterval)
        {
            var reply = await probe(snapshot.Queue, token);
            token.ThrowIfCancellationRequested();
            HashSet<int>? unique = reply is NeteaseQueueBridge.Reply.Ready or NeteaseQueueBridge.Reply.PlayOnly
                ? songs.GroupBy(s => s.Id).Where(group => group.Count() == 1)
                    .Select(group => group.First().Number).ToHashSet()
                : null;
            var limit = reply switch
            {
                NeteaseQueueBridge.Reply.Offline => QueuePlayLimit.BridgeOffline,
                NeteaseQueueBridge.Reply.Ready or NeteaseQueueBridge.Reply.PlayOnly or NeteaseQueueBridge.Reply.Ambiguous
                    => QueuePlayLimit.Ambiguous,
                _ => QueuePlayLimit.Unavailable
            };
            cached = new(new(songs), stamp, _clock.GetTimestamp(), unique,
                reply == NeteaseQueueBridge.Reply.Ready ? unique : null, limit);
            Volatile.Write(ref _cached, cached);
        }
        return snapshot with
        {
            Playable = cached.Playable,
            Removable = cached.Removable,
            Limit = cached.Limit
        };
    }
}
