namespace MiniFaner.Core.Diagnostics;

public sealed class ConnectionLossGate
{
    public const int DefaultDelayMs = 4000;

    readonly long _delayMs;
    long _lostAt = -1;
    bool _reported;

    public ConnectionLossGate(int delayMs = DefaultDelayMs)
    {
        _delayMs = delayMs < 0 ? 0 : delayMs;
    }

    public bool IsPending => _lostAt >= 0;

    public void Reset()
    {
        _lostAt = -1;
        _reported = false;
    }

    public bool Observe(bool connected, bool suppressed, long nowMs)
    {
        if (connected || suppressed)
        {
            Reset();
            return false;
        }

        if (_reported)
        {
            return false;
        }

        if (_lostAt < 0)
        {
            _lostAt = nowMs;
            return false;
        }

        if (nowMs - _lostAt < _delayMs)
        {
            return false;
        }

        _reported = true;
        return true;
    }
}
