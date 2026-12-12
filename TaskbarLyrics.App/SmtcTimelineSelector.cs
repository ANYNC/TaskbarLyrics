namespace TaskbarLyrics.App;

internal readonly record struct PlayerTimelineSample(TimeSpan Position, TimeSpan Duration);

internal readonly record struct TimelineTrackKey(long SessionRevision, string TrackId, string Album, string? SongId);

internal readonly record struct TimelineSelection(string StrategyName, TimeSpan Position, TimeSpan Duration);

internal sealed class SmtcTimelineSelector(TimeProvider? timeProvider = null)
{
    private const double MaximumTrackDurationSeconds = 86_400;
    private static readonly TimeSpan MaximumPositionOvershoot = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan HoldDuration = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly TimelinePositionStrategyRegistry _strategies = TimelinePositionStrategyRegistry.CreateDefault(timeProvider);
    private readonly object _gate = new();
    private TimelineTrackKey? _track;
    private uint? _nativeTrackId;
    private TimelineSource? _source;
    private TimelineSelection? _lastTrusted;
    private long _lastTrustedTimestamp;

    internal static bool NeedsSupplement(TimeSpan start, TimeSpan end, TimeSpan position, DateTimeOffset updated) =>
        !HasValidDuration(start, end) || position < start || position > end || updated <= DateTimeOffset.UnixEpoch;

    internal static bool HasValidDuration(TimeSpan start, TimeSpan end) =>
        start >= TimeSpan.Zero && end > start && end.TotalSeconds <= MaximumTrackDurationSeconds;

    internal TimelineSelection Select(SmtcTimelineDiagnostics diagnostics, TimelineTrackKey track, uint? nativeTrackId,
        TimeSpan nativeDuration, bool needsSupplement, PlayerTimelineSample? supplement)
    {
        lock (_gate)
        {
            ObserveTrack(track, nativeTrackId);
            if (!needsSupplement)
            {
                UseSource(TimelineSource.Smtc);
                var (strategy, position) = _strategies.Select(diagnostics);
                return Remember(new(strategy, position, nativeDuration));
            }

            if (supplement is { } sample && TryUseSupplement(sample, nativeDuration) is { } selection)
            {
                UseSource(TimelineSource.Player);
                return Remember(selection);
            }

            if (_lastTrusted is { } previous && _clock.GetElapsedTime(_lastTrustedTimestamp) < HoldDuration)
                return previous with { StrategyName = "HoldLastTimeline" };

            _lastTrusted = null;
            UseSource(TimelineSource.Unavailable);
            var fallback = diagnostics.RawPosition;
            if (fallback < TimeSpan.Zero || fallback.TotalSeconds > MaximumTrackDurationSeconds ||
                (nativeDuration > TimeSpan.Zero && fallback > nativeDuration)) fallback = TimeSpan.Zero;
            return new("TimelineUnavailable", fallback, nativeDuration);
        }
    }

    internal void NotifySeek(string sourceAppUserModelId, TimeSpan position, DateTimeOffset updated)
    {
        lock (_gate)
        {
            _strategies.NotifySeek(sourceAppUserModelId, position, updated);
            _lastTrusted = null;
        }
    }

    internal void Reset()
    {
        lock (_gate)
        {
            _track = null;
            _nativeTrackId = null;
            _lastTrusted = null;
            _source = null;
            _strategies.Reset();
        }
    }

    private void ObserveTrack(TimelineTrackKey track, uint? nativeTrackId)
    {
        var nativeTrackChanged = nativeTrackId.HasValue && _nativeTrackId.HasValue && nativeTrackId != _nativeTrackId;
        if (_track != track || nativeTrackChanged)
        {
            if (_source.HasValue && (_track?.SessionRevision != track.SessionRevision || nativeTrackChanged))
            {
                _strategies.Reset();
                _source = null;
            }
            _lastTrusted = null;
            _nativeTrackId = null;
        }

        _track = track;
        _nativeTrackId = nativeTrackId ?? _nativeTrackId;
    }

    private void UseSource(TimelineSource source)
    {
        if (_source == source) return;
        if (_source.HasValue) _strategies.Reset();
        _source = source;
    }

    private TimelineSelection Remember(TimelineSelection selection)
    {
        _lastTrusted = selection;
        _lastTrustedTimestamp = _clock.GetTimestamp();
        return selection;
    }

    private static TimelineSelection? TryUseSupplement(PlayerTimelineSample sample, TimeSpan nativeDuration)
    {
        var duration = nativeDuration > TimeSpan.Zero ? nativeDuration : sample.Duration;
        if (duration > TimeSpan.Zero && sample.Position > duration + MaximumPositionOvershoot) return null;
        var position = duration > TimeSpan.Zero && sample.Position > duration ? duration : sample.Position;
        return new("KugouReadOnlyTimeline", position, duration);
    }

    private enum TimelineSource { Smtc, Player, Unavailable }
}
