namespace TaskbarLyrics.App;

internal enum FavoriteStatus { Unknown, NotLiked, Liked }

// The panel dispatcher owns the pending update and the last index result.
internal sealed class FavoriteFeedback
{
    private FavoriteStatus _confirmed;
    private FavoriteStatus _expected;
    private DateTimeOffset? _confirmBy;

    internal bool IsPending { get; private set; }
    internal bool IsSending => IsPending && _confirmBy is null;
    internal FavoriteStatus Displayed => IsPending ? _expected : _confirmed;

    internal bool TryBegin()
    {
        if (IsPending) return false;
        _expected = _confirmed == FavoriteStatus.Liked ? FavoriteStatus.NotLiked : FavoriteStatus.Liked;
        IsPending = true;
        return true;
    }

    internal void MarkSent(DateTimeOffset now) => _confirmBy = now.AddSeconds(3);

    internal bool Observe(FavoriteStatus status)
    {
        var previous = (Displayed, IsPending);
        if (!IsPending || _confirmBy is not null && status != FavoriteStatus.Unknown)
        {
            _confirmed = status;
            if (IsPending && _expected == status) Cancel();
        }
        return previous != (Displayed, IsPending);
    }

    internal bool Expire(DateTimeOffset now)
    {
        if (_confirmBy is not { } deadline || now < deadline) return false;
        Cancel();
        return true;
    }

    internal void Cancel()
    {
        IsPending = false;
        _confirmBy = null;
    }

    internal void Reset()
    {
        Cancel();
        _confirmed = FavoriteStatus.Unknown;
    }
}
