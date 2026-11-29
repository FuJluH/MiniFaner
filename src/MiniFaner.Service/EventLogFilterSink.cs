using MiniFaner.Core.Logging;

namespace MiniFaner.Service;

public sealed class EventLogFilterSink : ILogSink
{
    readonly ILogSink _inner;

    public EventLogFilterSink(ILogSink inner)
    {
        _inner = inner;
    }

    public LogLevel Level
    {
        get => LogLevel.Info;
        set
        {
        }
    }

    public bool IsEnabled(LogLevel level)
    {
        return level != LogLevel.Debug && _inner.IsEnabled(level);
    }

    public void Write(LogLevel level, string message)
    {
        if (level != LogLevel.Debug)
        {
            _inner.Write(level, message);
        }
    }

    public void Flush()
    {
        _inner.Flush();
    }
}
