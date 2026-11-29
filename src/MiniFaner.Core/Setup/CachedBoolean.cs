namespace MiniFaner.Core.Setup;

public sealed class CachedBoolean
{
    readonly Func<bool> _probe;
    readonly Func<long> _clock;
    readonly long _lifetimeMilliseconds;
    bool _hasValue;
    bool _value;
    long _readAt;

    public CachedBoolean(Func<bool> probe, Func<long> clock, long lifetimeMilliseconds)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        if (lifetimeMilliseconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetimeMilliseconds));
        }

        _lifetimeMilliseconds = lifetimeMilliseconds;
    }

    public static CachedBoolean FromSystemClock(Func<bool> probe, long lifetimeMilliseconds)
    {
        return new CachedBoolean(probe, static () => Environment.TickCount64, lifetimeMilliseconds);
    }

    public bool Value
    {
        get
        {
            long now = _clock();
            if (_hasValue && now >= _readAt && now - _readAt < _lifetimeMilliseconds)
            {
                return _value;
            }

            _value = _probe();
            _readAt = now;
            _hasValue = true;
            return _value;
        }
    }

    public void Invalidate()
    {
        _hasValue = false;
    }
}
