namespace TaskbarLyrics.App;

internal sealed record LyricsRenderFrame(
    string Current, string Next, double Progress, int LineIndex, string TrackId,
    bool IsPlaying, double? WordProgress, string Translation, string NextTranslation,
    bool TranslationMode, bool Animate, LyricsPresentationScene Scene)
{
    internal bool ShowsTranslation => TranslationMode && !string.IsNullOrWhiteSpace(Translation);
    internal bool IsSameLine(LyricsRenderFrame other) =>
        TrackId == other.TrackId && LineIndex == other.LineIndex && Scene == other.Scene;

    internal string Secondary => ShowsTranslation ? Translation : Next;
}

internal enum LyricsTransitionKind { Patch, Replace, SingleRoll, PairRoll, SpectrumRoll, LayerSwitch }

internal readonly record struct LyricsTransition(LyricsTransitionKind Kind, int Duration)
{
    internal static LyricsTransition Plan(LyricsRenderFrame from, LyricsRenderFrame to, bool reduceMotion)
    {
        if (reduceMotion || !to.Animate) return new(LyricsTransitionKind.Replace, 0);
        if (to.Scene == LyricsPresentationScene.Spectrum)
        {
            if (from.Scene == to.Scene) return new(LyricsTransitionKind.Patch, 0);
            return from.Scene is LyricsPresentationScene.Searching or LyricsPresentationScene.NoPlayback
                ? new(LyricsTransitionKind.SpectrumRoll, 760) : new(LyricsTransitionKind.LayerSwitch, 300);
        }
        if (from.Scene == LyricsPresentationScene.Spectrum)
            return new(LyricsTransitionKind.LayerSwitch, to.Scene == LyricsPresentationScene.Searching ? 760 : 300);

        var sameText = from.Current == to.Current && from.Next == to.Next &&
            from.Translation == to.Translation && from.NextTranslation == to.NextTranslation;
        if (to.Scene == LyricsPresentationScene.Searching)
        {
            if (from.Scene != to.Scene || (from.TrackId.Length > 0 && to.TrackId.Length > 0 && from.TrackId != to.TrackId))
                return new(LyricsTransitionKind.SingleRoll, 560);
            return new(sameText ? LyricsTransitionKind.Patch : LyricsTransitionKind.Replace, 0);
        }
        if (to.Scene == LyricsPresentationScene.Lyrics)
        {
            if (from.IsSameLine(to) && to.LineIndex >= 0)
                return new(sameText && from.TranslationMode == to.TranslationMode ? LyricsTransitionKind.Patch : LyricsTransitionKind.Replace, 0);
            if (from.Scene is LyricsPresentationScene.Lyrics or LyricsPresentationScene.NoPlayback or LyricsPresentationScene.Searching)
            {
                var pair = from.Scene == LyricsPresentationScene.Lyrics && from.TranslationMode && to.TranslationMode
                    ? from.ShowsTranslation : to.ShowsTranslation;
                return pair ? new(LyricsTransitionKind.PairRoll, 680) : new(LyricsTransitionKind.SingleRoll, 560);
            }
        }
        if (to.Scene is LyricsPresentationScene.Message or LyricsPresentationScene.NoPlayback)
            return sameText && from.Scene == to.Scene ? new(LyricsTransitionKind.Patch, 0) : new(LyricsTransitionKind.SingleRoll, 560);

        return new(LyricsTransitionKind.Replace, 0);
    }
}

internal readonly record struct LyricsPresentationCommand(Action<NativeLyricsSurface> Apply, bool IsFrame);

internal sealed class LyricsWordScan
{
    private double? _input;
    private double? _from;
    private double? _to;
    private bool _playing;
    private double _started;
    private double _duration;
    private double _catchUpStarted;
    private double _catchUpDistance;

    internal void Update(double? progress, bool sameLine, bool playing, bool animate, double now)
    {
        var next = progress is { } value && double.IsFinite(value) ? Math.Clamp(value, 0, 1) : (double?)null;
        var visible = At(now);
        var continuous = IsContinuous(_input, next);
        if (!sameLine || next is null || !animate)
        {
            _catchUpDistance = 0;
            Set(next, next, now, 0);
        }
        else if (!playing)
        {
            if (_playing && continuous && _duration > 0 && _to is > 0 and < 1)
                Set(visible, visible, now, 0);
            else if (_playing || _input != next)
                Set(next, next, now, 0);
            _catchUpDistance = 0;
        }
        else if (!_playing)
        {
            _catchUpStarted = now;
            _catchUpDistance = visible is { } frozen && next.Value > frozen ? next.Value - frozen : 0;
            Set(next, next, now, 0);
        }
        else if (_input != next)
        {
            var smoothing = next is > 0 and < 1 && continuous;
            Set(smoothing ? visible + CatchUpAt(now) : next, next, now, smoothing ? 90 : 0);
        }
        _input = next;
        _playing = playing;
    }

    internal double? At(double now)
    {
        if (_from is not { } from || _to is not { } to) return _to;
        var progress = _duration > 0 ? Math.Clamp((now - _started) / _duration, 0, 1) : 1;
        return Math.Clamp(from + (to - from) * progress - CatchUpAt(now), 0, 1);
    }

    internal bool IsMoving(double now) =>
        (_duration > 0 && _from != _to && now - _started < _duration) ||
        (_catchUpDistance > 0 && now - _catchUpStarted < 180);

    private static bool IsContinuous(double? current, double? target) =>
        current is { } from && target is { } to && to >= from - .02 && to - from <= .35;

    private double CatchUpAt(double now)
    {
        if (_catchUpDistance <= 0) return 0;
        var t = Math.Clamp((now - _catchUpStarted) / 180, 0, 1);
        return _catchUpDistance * (1 - t * t * t * (t * (6 * t - 15) + 10));
    }

    private void Set(double? from, double? to, double now, double duration)
    {
        _from = from;
        _to = to;
        _started = now;
        _duration = duration;
    }
}
