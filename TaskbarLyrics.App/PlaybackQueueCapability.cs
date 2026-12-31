using System.Runtime.InteropServices;
using TaskbarLyrics.Core.Models;
using Windows.Media.Control;

namespace TaskbarLyrics.App;

internal enum QueuePlayLimit { Unavailable, BridgeOffline, AdjacentOnly, Shuffle, Ambiguous, Refreshing }

internal sealed record QueueSnapshot(PlaybackQueue Queue, int Current, bool Replay = false,
    IReadOnlySet<int>? Playable = null, IReadOnlySet<int>? Removable = null,
    QueuePlayLimit Limit = QueuePlayLimit.Unavailable)
{
    internal bool Matches(QueueSnapshot other) =>
        ReferenceEquals(Queue.Songs, other.Queue.Songs) && Current == other.Current && Replay == other.Replay && Limit == other.Limit &&
        SameActions(Playable, other.Playable) && SameActions(Removable, other.Removable);

    private static bool SameActions(IReadOnlySet<int>? first, IReadOnlySet<int>? second) =>
        ReferenceEquals(first, second) || (first is not null && second is not null && first.SetEquals(second));

    internal QueueSong? CurrentSong => Current >= 0 ? Queue.Songs[Current] : null;
    internal bool CanPlay(QueueSong song) => song == CurrentSong ? Replay : Playable?.Contains(song.Number) == true;

    internal string PlayHint(QueueSong song)
    {
        if (Limit == QueuePlayLimit.Refreshing) return "UI_QueueLoading";
        if (song == CurrentSong) return "UI_QueueReplayUnavailable";
        if (Limit == QueuePlayLimit.BridgeOffline) return "UI_QueueBridgeOffline";
        if (Limit == QueuePlayLimit.Ambiguous) return "UI_QueueAmbiguous";
        if (CurrentSong is null) return "UI_QueueUnknownCurrent";
        return Limit switch
        {
            QueuePlayLimit.Shuffle => "UI_QueueShuffle",
            QueuePlayLimit.AdjacentOnly => "UI_QueueAdjacentOnly",
            _ => "UI_QueuePlayFailed"
        };
    }

    internal bool CanRemove(QueueSong song) => Removable?.Contains(song.Number) == true;
}

// A reader alone is sufficient. Optional commands are advertised per row on the same snapshot.
internal interface IPlaybackQueueCapability
{
    Task<QueueSnapshot?> ReadAsync(PlayerExtensionContext context, CancellationToken token);

    // Null selects polling. A failed subscription must be replaced after an error or overflow.
    IDisposable? Watch(Action changed, Action failed) => null;

    Task<PlayResult> PlayAsync(PlayerExtensionContext context, QueueSnapshot snapshot, QueueSong song,
        CancellationToken token) => Task.FromResult(PlayResult.Unavailable);

    Task<QueueActionResult> RemoveAsync(PlayerExtensionContext context, QueueSnapshot snapshot, QueueSong song,
        CancellationToken token) => Task.FromResult(QueueActionResult.Unsupported);
}

internal abstract class SessionPlaybackQueue(SmtcMusicSessionProvider? provider, PlaybackQueueCache reader)
    : IPlaybackQueueCapability
{
    protected PlaybackQueueCache Reader { get; } = reader;

    public IDisposable? Watch(Action changed, Action failed) => Reader.Watch(changed, failed);

    protected abstract string? SongId(GlobalSystemMediaTransportControlsSession session,
        GlobalSystemMediaTransportControlsSessionMediaProperties media, CancellationToken token);

    protected abstract Task<PlayResult> SwitchAsync(SmtcMusicSessionProvider selectedProvider, PlayerExtensionContext context,
        GlobalSystemMediaTransportControlsSession session, GlobalSystemMediaTransportControlsSessionPlaybackInfo playback,
        PlaybackQueue queue, QueueSong song, TrackInfo track, CancellationToken token);

    protected async Task<TrackInfo?> ReadTrackAsync(GlobalSystemMediaTransportControlsSession session,
        string source, CancellationToken token)
    {
        var media = await session.TryGetMediaPropertiesAsync().AsTask(token);
        if (media is null || string.IsNullOrWhiteSpace(media.Title)) return null;
        var id = SongId(session, media, token);
        return new TrackInfo("", SmtcMusicSessionProvider.NormalizeMediaTitle(media.Title),
            SmtcMusicSessionProvider.NormalizeMediaArtist(media.Artist), "", source,
            SmtcSessionReadBoundary.ReadTimeline(session.GetTimelineProperties, canSupplement: true)?.EndTime ?? TimeSpan.Zero, id);
    }

    private async Task<PlayResult> DispatchAsync(SmtcMusicSessionProvider provider,
        PlayerExtensionContext context, QueueSnapshot snapshot, QueueSong song, CancellationToken token)
    {
        var queue = snapshot.Queue;
        var session = await provider.FindExtensionSessionAsync(context, token);
        if (session is null) return PlayResult.Changed;
        var track = await ReadTrackAsync(session, queue.Source, token);
        var playback = session.GetPlaybackInfo();
        if (track is null || playback is null || queue.Find(track) != snapshot.Current ||
            !provider.IsCurrentExtensionSession(context, session)) return PlayResult.Changed;
        token.ThrowIfCancellationRequested();
        bool playing = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        if (snapshot.CurrentSong == song)
        {
            if (playback.Controls is not { } controls ||
                !(playing ? controls.IsPlaybackPositionEnabled : controls.IsPlayEnabled)) return PlayResult.Unavailable;
            bool accepted = playing ? await session.TryChangePlaybackPositionAsync(0).AsTask(token)
                : await session.TryPlayAsync().AsTask(token);
            return !accepted ? PlayResult.Unavailable : playing ? PlayResult.Confirmed : PlayResult.Sent;
        }
        return await SwitchAsync(provider, context, session, playback, queue, song, track, token);
    }

    protected abstract Task<QueueSnapshot> GetActionsAsync(QueueSnapshot snapshot, TrackInfo? track,
        GlobalSystemMediaTransportControlsSessionPlaybackInfo playback, CancellationToken token);

    protected async Task<GlobalSystemMediaTransportControlsSession?> FindSessionAsync(
        PlayerExtensionContext context, CancellationToken token) =>
        provider is null ? null : await provider.FindExtensionSessionAsync(context, token);

    public async Task<QueueSnapshot?> ReadAsync(PlayerExtensionContext context, CancellationToken token)
    {
        var session = await FindSessionAsync(context, token);
        if (session is null || Reader.Read(token) is not { } queue) return null;
        var result = new QueueSnapshot(queue, -1);
        try
        {
            var track = await ReadTrackAsync(session, queue.Source, token);
            result = new(queue, queue.Find(track));
            if (!provider!.IsCurrentExtensionSession(context, session)) return null;
            var playback = session.GetPlaybackInfo();
            if (track is not null && playback?.Controls is { } controls)
            {
                var replay = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                    ? controls.IsPlaybackPositionEnabled : controls.IsPlayEnabled;
                result = await GetActionsAsync(result with { Replay = replay }, track, playback, token);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException ||
            ex is OperationCanceledException && !token.IsCancellationRequested)
        {
            // A transient failure of the media session must not erase a readable local list.
        }
        token.ThrowIfCancellationRequested();
        return provider!.IsCurrentExtensionSession(context, session) ? result : null;
    }

    public async Task<PlayResult> PlayAsync(PlayerExtensionContext context, QueueSnapshot snapshot,
        QueueSong song, CancellationToken token)
    {
        if (provider is null || !snapshot.CanPlay(song) || Reader.Read(token, force: true) is not { } latest ||
            !latest.Songs.SequenceEqual(snapshot.Queue.Songs)) return PlayResult.Changed;
        var result = await DispatchAsync(provider, context, snapshot, song, token);
        if (result != PlayResult.Sent) return result;

        // Dispatch is not confirmation. Observe the originally selected SMTC session only.
        for (int i = 0; i < 24; i++)
        {
            await Task.Delay(250, token);
            var session = await FindSessionAsync(context, token);
            if (session is null) return PlayResult.Changed;
            if (session.GetPlaybackInfo()?.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                continue;
            var track = await ReadTrackAsync(session, latest.Source, token);
            if (QueuePlayback.IsTarget(latest, song, track) && provider.IsCurrentExtensionSession(context, session))
                return PlayResult.Confirmed;
        }
        return PlayResult.Unconfirmed;
    }
}

internal sealed class QqMusicPlaybackQueue(SmtcMusicSessionProvider? provider, QqMusicPlaylistIndex index)
    : SessionPlaybackQueue(provider, index.CreateQueueReader())
{
    protected override string? SongId(GlobalSystemMediaTransportControlsSession session,
        GlobalSystemMediaTransportControlsSessionMediaProperties media, CancellationToken token)
    {
        var native = QqMusicCurrentSongReader.Shared.Read(QqMusicCurrentSongReader.CanUseRestoredId(session), token);
        return native is > 0 ? native.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    protected override async Task<PlayResult> SwitchAsync(SmtcMusicSessionProvider selectedProvider, PlayerExtensionContext context,
        GlobalSystemMediaTransportControlsSession session, GlobalSystemMediaTransportControlsSessionPlaybackInfo playback,
        PlaybackQueue queue, QueueSong song, TrackInfo track, CancellationToken token)
    {
        if (playback.IsShuffleActive == true) return PlayResult.Shuffle;
        var step = QueuePlayback.AdjacentStep(queue, song, track, playback.AutoRepeatMode == Windows.Media.MediaPlaybackAutoRepeatMode.List);
        if (step == 0) return PlayResult.AdjacentOnly;
        if (playback.Controls is not { } controls) return PlayResult.Unavailable;
        bool sent = step > 0 ? controls.IsNextEnabled && await session.TrySkipNextAsync().AsTask(token)
            : controls.IsPreviousEnabled && await session.TrySkipPreviousAsync().AsTask(token);
        if (!sent) return PlayResult.Unavailable;
        if (playback.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
        {
            for (var attempt = 0; attempt < 15; attempt++)
            {
                await Task.Delay(160, token);
                if (!selectedProvider.IsCurrentExtensionSession(context, session)) return PlayResult.Changed;
                var status = session.GetPlaybackInfo()?.PlaybackStatus;
                if (status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) break;
                if (status != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused) continue;
                var after = await ReadTrackAsync(session, queue.Source, token);
                if (!QueuePlayback.IsTarget(queue, song, after)) continue;
                token.ThrowIfCancellationRequested();
                if (!selectedProvider.IsCurrentExtensionSession(context, session)) return PlayResult.Changed;
                if (session.GetPlaybackInfo()?.Controls?.IsPlayEnabled == true)
                    await session.TryPlayAsync().AsTask(token);
                break;
            }
        }
        return PlayResult.Sent;
    }

    protected override Task<QueueSnapshot> GetActionsAsync(QueueSnapshot snapshot, TrackInfo? track,
        GlobalSystemMediaTransportControlsSessionPlaybackInfo playback, CancellationToken token)
    {
        if (snapshot.Current < 0 || playback.Controls is not { } controls) return Task.FromResult(snapshot);
        if (playback.IsShuffleActive == true) return Task.FromResult(snapshot with { Limit = QueuePlayLimit.Shuffle });
        var songs = snapshot.Queue.Songs;
        var wrap = playback.AutoRepeatMode == Windows.Media.MediaPlaybackAutoRepeatMode.List;
        var available = new HashSet<int>();
        foreach (int index in new[] { snapshot.Current - 1, snapshot.Current + 1, 0, songs.Length - 1 }.Distinct())
        {
            if (index < 0 || index >= songs.Length) continue;
            var step = QueuePlayback.AdjacentStep(snapshot.Queue, songs[index], track, wrap);
            if (step > 0 && controls.IsNextEnabled || step < 0 && controls.IsPreviousEnabled)
                available.Add(songs[index].Number);
        }
        return Task.FromResult(snapshot with { Playable = available, Limit = QueuePlayLimit.AdjacentOnly });
    }
}

internal sealed class NeteasePlaybackQueue(SmtcMusicSessionProvider? provider)
    : SessionPlaybackQueue(provider, PlaybackQueueReader.CreateNeteaseReader()), IPlaybackQueueCapability
{
    private readonly NeteaseQueueProbe _probe = NeteaseQueueProbe.CreateDefault();

    protected override string? SongId(GlobalSystemMediaTransportControlsSession session,
        GlobalSystemMediaTransportControlsSessionMediaProperties media, CancellationToken token) =>
        SmtcMusicSessionProvider.ExtractNeteaseSongId(media.Genres);

    protected override async Task<PlayResult> SwitchAsync(SmtcMusicSessionProvider selectedProvider, PlayerExtensionContext context,
        GlobalSystemMediaTransportControlsSession session, GlobalSystemMediaTransportControlsSessionPlaybackInfo playback,
        PlaybackQueue queue, QueueSong song, TrackInfo track, CancellationToken token)
    {
        var result = await NeteaseQueueBridge.SendAsync(queue, song, token);
        if (result is PlayResult.BridgeOffline or PlayResult.Changed) _probe.Invalidate();
        return result;
    }

    protected override Task<QueueSnapshot> GetActionsAsync(QueueSnapshot snapshot, TrackInfo? track,
        GlobalSystemMediaTransportControlsSessionPlaybackInfo playback, CancellationToken token) =>
        _probe.ApplyAsync(snapshot, token);

    public async Task<QueueActionResult> RemoveAsync(PlayerExtensionContext context, QueueSnapshot snapshot,
        QueueSong song, CancellationToken token)
    {
        if (!snapshot.CanRemove(song) || await FindSessionAsync(context, token) is null) return QueueActionResult.Changed;
        try
        {
            var change = await QueueRemoval.ExecuteAsync(snapshot.Queue, song, token);
            return change.Result;
        }
        finally
        {
            Reader.Invalidate();
            _probe.Invalidate();
        }
    }
}
