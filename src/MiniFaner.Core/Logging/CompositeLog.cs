namespace MiniFaner.Core.Logging;

public sealed class CompositeLog : ILogSink, IDisposable
{
    readonly ILogSink[] _sinks;
    LogLevel _level;

    public CompositeLog(params ILogSink[] sinks)
    {
        _sinks = sinks;
    }

    public LogLevel Level
    {
        get => _level;
        set
        {
            _level = value;
            foreach (ILogSink sink in _sinks)
            {
                sink.Level = value;
            }
        }
    }

    public bool IsEnabled(LogLevel level)
    {
        return _level != LogLevel.Off && level <= _level;
    }

    public void Write(LogLevel level, string message)
    {
        foreach (ILogSink sink in _sinks)
        {
            try
            {
                if (sink.IsEnabled(level))
                {
                    sink.Write(level, message);
                }
            }
            catch
            {
            }
        }
    }

    public void Flush()
    {
        foreach (ILogSink sink in _sinks)
        {
            try
            {
                sink.Flush();
            }
            catch
            {
            }
        }
    }

    public void Dispose()
    {
        foreach (ILogSink sink in _sinks)
        {
            if (sink is IDisposable disposable)
            {
                try
                {
                    disposable.Dispose();
                }
                catch
                {
                }
            }
        }
    }
}
