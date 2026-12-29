using TaskbarLyrics.Core.Models;
using Windows.Media.Control;

namespace TaskbarLyrics.App;

internal enum PlayResult { Sent, Confirmed, Changed, Unavailable, Unconfirmed, BridgeOffline, AdjacentOnly, Shuffle }

internal static class QueuePlayback
{
    internal static bool Contains(PlaybackQueue? queue, string source, QueueSong song) =>
        queue is { } current && current.Source == source && current.Songs.Contains(song);

    internal static bool Matches(PlaybackQueue queue, QueueSong song, TrackInfo? track, bool dispatched = false)
    {
        if (track is null || track.SourceApp != queue.Source) return false;
        if (!string.IsNullOrWhiteSpace(track.SongId)) return track.SongId == song.Id;
        int index = queue.Find(track, dispatched ? song : null);
        return index >= 0 && queue.Songs[index] == song;
    }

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

    private static async Task<TrackInfo?> ReadTrackAsync(GlobalSystemMediaTransportControlsSession session,
        string source, CancellationToken token)
    {
        var media = await session.TryGetMediaPropertiesAsync().AsTask(token);
        if (media is null || string.IsNullOrWhiteSpace(media.Title)) return null;
        return new TrackInfo("", SmtcMusicSessionProvider.NormalizeMediaTitle(media.Title),
            SmtcMusicSessionProvider.NormalizeMediaArtist(media.Artist), "", source,
            session.GetTimelineProperties().EndTime, source == "Netease" ?
                SmtcMusicSessionProvider.ExtractNeteaseSongId(media.Genres) : null);
    }

    internal static async Task<PlayResult> SendAsync(PlaybackQueue queue, QueueSong song, bool current,
        PlaybackQueueReader reader, CancellationToken token)
    {
        if (queue.Source is not ("Netease" or "QQMusic") ||
            reader.Read(queue.Source, token) is not { } latest || !latest.Songs.SequenceEqual(queue.Songs) ||
            !Contains(latest, queue.Source, song)) return PlayResult.Changed;

        if (queue.Source == "Netease" && !current)
            return await NeteaseQueueBridge.SendAsync(queue, song, token);

        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(token);
        var sessions = manager.GetSessions().Where(s =>
            SmtcMusicSessionProvider.NormalizeSource(s.SourceAppUserModelId) == queue.Source).ToArray();
        if (sessions.Length != 1) return PlayResult.Unavailable;
        var session = sessions[0];
        var track = await ReadTrackAsync(session, queue.Source, token);
        var playback = session.GetPlaybackInfo();
        if (track == null || playback == null) return PlayResult.Unavailable;
        token.ThrowIfCancellationRequested();
        if (Matches(queue, song, track))
        {
            bool playing = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            bool accepted = playing ? await session.TryChangePlaybackPositionAsync(0).AsTask(token)
                : await session.TryPlayAsync().AsTask(token);
            return !accepted ? PlayResult.Unavailable : playing ? PlayResult.Confirmed : PlayResult.Sent;
        }
        if (current) return PlayResult.Changed;
        if (queue.Source != "QQMusic") return PlayResult.Unavailable;
        if (playback.IsShuffleActive == true) return PlayResult.Shuffle;
        var step = AdjacentStep(queue, song, track, playback.AutoRepeatMode == Windows.Media.MediaPlaybackAutoRepeatMode.List);
        if (step == 0) return PlayResult.AdjacentOnly;
        bool sent = step > 0 ? playback.Controls.IsNextEnabled && await session.TrySkipNextAsync().AsTask(token)
            : playback.Controls.IsPreviousEnabled && await session.TrySkipPreviousAsync().AsTask(token);
        if (!sent) return PlayResult.Unavailable;

        // Some clients stay paused after a skip. Only resume when the
        // requested song is actually present in the same media session.
        if (playback.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
        {
            for (var attempt = 0; attempt < 15; attempt++)
            {
                await Task.Delay(160, token);
                var status = session.GetPlaybackInfo().PlaybackStatus;
                if (status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) break;
                if (status != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused) continue;
                var after = await ReadTrackAsync(session, queue.Source, token);
                if (!Matches(queue, song, after, dispatched: true)) continue;
                token.ThrowIfCancellationRequested();
                await session.TryPlayAsync().AsTask(token);
                break;
            }
        }
        return PlayResult.Sent;
    }
}
