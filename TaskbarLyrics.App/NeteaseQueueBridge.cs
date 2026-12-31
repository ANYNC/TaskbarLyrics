using System.Globalization;
using System.IO;
using System.Text.Json;

namespace TaskbarLyrics.App;

// Only existing queue items can be selected or removed. No shell, playback
// URLs, generic dispatch, or remote listener.
internal static class NeteaseQueueBridge
{
    internal enum Command { Play, CheckRemove, Remove, Ping }
    internal enum Reply { PlayOnly, Sent, Changed, Ready, Removed, Unconfirmed, Offline, Ambiguous }
    internal static readonly string DirectoryPath = new BetterNcmPaths(null, BetterNcmPaths.DataDirectory).Queue;
    private static readonly SemaphoreSlim Writer = new(1, 1);

    internal static async Task<Reply> ProbeAsync(PlaybackQueue queue, CancellationToken token)
    {
        if (!File.Exists(Path.Combine(DirectoryPath, "manifest.json"))) return Reply.Offline;
        var target = queue.Songs.GroupBy(song => song.Id).FirstOrDefault(group => group.Count() == 1)?.First();
        if (target is null) return Reply.Ambiguous;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(1250));
        try
        {
            await Writer.WaitAsync(deadline.Token);
            try { return await ExchangeAsync(DirectoryPath, queue, target, Command.CheckRemove, deadline.Token); }
            finally { Writer.Release(); }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Reply.Offline; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Reply.Offline; }
    }

    internal static async Task<PlayResult> SendAsync(PlaybackQueue queue, QueueSong target, CancellationToken token)
    {
        if (queue.Source != "Netease" || !ContainsOnlyOnce(queue, target))
            return PlayResult.Changed;
        if (!File.Exists(Path.Combine(DirectoryPath, "manifest.json"))) return PlayResult.BridgeOffline;
        await Writer.WaitAsync(token);
        try
        {
            return await ExchangeAsync(DirectoryPath, queue, target, Command.Play, token) switch
            {
                Reply.Sent => PlayResult.Sent,
                Reply.Changed => PlayResult.Changed,
                _ => PlayResult.BridgeOffline
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return PlayResult.BridgeOffline;
        }
        finally { Writer.Release(); }
    }

    internal static bool ContainsOnlyOnce(PlaybackQueue queue, QueueSong target) =>
        long.TryParse(target.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 &&
        target.Id == id.ToString(CultureInfo.InvariantCulture) && queue.Songs.Contains(target) &&
        queue.Songs.Count(s => s.Id == target.Id) == 1;

    internal static async Task<Reply> RemoveAsync(PlaybackQueue queue, QueueSong target,
        CancellationToken token)
    {
        if (queue.Source != "Netease" || !ContainsOnlyOnce(queue, target)) return Reply.Changed;
        if (!File.Exists(Path.Combine(DirectoryPath, "manifest.json"))) return Reply.Offline;
        await Writer.WaitAsync(token);
        try
        {
            // Recheck after waiting for other actions. A menu can outlive a
            // shuffle, reorder, source change, or a deletion in the client.
            if (PlaybackQueueReader.ReadNetease(token) is not { } live || !live.Songs.SequenceEqual(queue.Songs))
                return Reply.Changed;
            return await ExchangeAsync(DirectoryPath, queue, target, Command.Remove, token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Reply.Unconfirmed;
        }
        finally { Writer.Release(); }
    }

    internal static async Task<Reply> ExchangeAsync(string directory, PlaybackQueue queue, QueueSong target,
        Command action, CancellationToken token)
    {
        if (queue.Source != "Netease" || !ContainsOnlyOnce(queue, target)) return Reply.Changed;
        var id = target.Id;
        var count = queue.Songs.Length;
        var nonce = Guid.NewGuid().ToString("N");
        var expires = DateTimeOffset.UtcNow.AddSeconds(4).ToUnixTimeMilliseconds();
        var command = action == Command.Play
            ? JsonSerializer.Serialize(new { version = 1, nonce, expires, id, count, mode = "play" })
            : JsonSerializer.Serialize(new
            {
                version = 2,
                nonce,
                expires,
                id,
                count,
                mode = action == Command.Remove ? "remove" : "checkRemove",
                index = Array.IndexOf(queue.Songs, target),
                expected = queue.Songs.Select(s => s.Id).ToArray()
            });
        return await ExchangeCommandAsync(directory, nonce, command, action, token);
    }

    internal static async Task<bool> PingAsync(string directory, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(1500));
        try
        {
            if (!await Writer.WaitAsync(0, token)) return false;
            try
            {
                var nonce = Guid.NewGuid().ToString("N");
                var expires = DateTimeOffset.UtcNow.AddSeconds(2).ToUnixTimeMilliseconds();
                var request = JsonSerializer.Serialize(new { version = 3, mode = "ping", nonce, expires });
                return await ExchangeCommandAsync(directory, nonce, request, Command.Ping, timeout.Token) == Reply.Ready;
            }
            finally { Writer.Release(); }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static async Task<Reply> ExchangeCommandAsync(string directory, string nonce, string command,
        Command action, CancellationToken token)
    {
        var request = Path.Combine(directory, "request.json");
        var pending = Path.Combine(directory, nonce + ".tmp");
        var reply = Path.Combine(directory, "reply.json");
        try
        {
            File.Delete(reply);
            await File.WriteAllTextAsync(pending, command, token);
            token.ThrowIfCancellationRequested();
            File.Move(pending, request, true);
            for (var i = 0; i < (action == Command.Remove ? 75 : 50); i++)
            {
                await Task.Delay(100, token);
                if (!File.Exists(reply)) continue;
                try
                {
                    if (new FileInfo(reply).Length is <= 0 or > 512) continue;
                    using var response = JsonDocument.Parse(await File.ReadAllTextAsync(reply, token));
                    var root = response.RootElement;
                    if (root.ValueKind != JsonValueKind.Object ||
                        !root.TryGetProperty("nonce", out var key) || key.ValueKind != JsonValueKind.String ||
                        key.GetString() != nonce || !root.TryGetProperty("status", out var status) ||
                        status.ValueKind != JsonValueKind.String) continue;
                    return status.GetString() switch
                    {
                        "pong" when action == Command.Ping => Reply.Ready,
                        "sent" when action == Command.Play => Reply.Sent,
                        "ready" when action == Command.CheckRemove => Reply.PlayOnly,
                        "registered" when action == Command.CheckRemove => Reply.Ready,
                        "removed" when action == Command.Remove => Reply.Removed,
                        "unconfirmed" when action == Command.Remove => Reply.Unconfirmed,
                        "changed" => Reply.Changed,
                        _ => Reply.Offline
                    };
                }
                catch (Exception e) when (e is JsonException or IOException) { /* Reply still being written. */ }
            }
            return action == Command.Remove ? Reply.Unconfirmed : Reply.Offline;
        }
        finally
        {
            foreach (var file in new[] { pending, request, reply })
            {
                try { File.Delete(file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
