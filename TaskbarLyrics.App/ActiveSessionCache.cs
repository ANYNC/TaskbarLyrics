namespace TaskbarLyrics.App;

internal sealed class ActiveSessionCache<TSession>
    where TSession : class
{
    private TSession? _session;

    public TSession? Current => _session;
    public long Revision { get; private set; }

    public void Remember(TSession? session)
    {
        if (ReferenceEquals(_session, session)) return;
        _session = session;
        Revision++;
    }

    public TSession? FindIn(IEnumerable<TSession>? availableSessions)
    {
        if (_session is null || availableSessions is null)
        {
            return null;
        }

        foreach (var candidate in availableSessions)
        {
            if (ReferenceEquals(candidate, _session))
            {
                return _session;
            }
        }

        Clear();
        return null;
    }

    public void Clear() => Remember(null);
}
