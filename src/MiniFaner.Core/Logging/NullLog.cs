namespace MiniFaner.Core.Logging;

public sealed class NullLog : ILogSink
{
    public static readonly NullLog Instance = new();

    public LogLevel Level { get; set; } = LogLevel.Off;

    public bool IsEnabled(LogLevel level)
    {
        return false;
    }

    public void Write(LogLevel level, string message)
    {
    }

    public void Flush()
    {
    }
}
