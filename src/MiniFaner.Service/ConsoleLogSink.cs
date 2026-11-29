using MiniFaner.Core.Logging;

namespace MiniFaner.Service;

public sealed class ConsoleLogSink : ILogSink
{
    readonly object _sync = new();

    public LogLevel Level { get; set; } = LogLevel.Info;

    public bool IsEnabled(LogLevel level)
    {
        return Level != LogLevel.Off && level <= Level;
    }

    public void Write(LogLevel level, string message)
    {
        lock (_sync)
        {
            try
            {
                Console.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + " [" + Tag(level) + "] " + message);
            }
            catch
            {
            }
        }
    }

    static string Tag(LogLevel level)
    {
        switch (level)
        {
            case LogLevel.Error:
                return "ERR";
            case LogLevel.Debug:
                return "DBG";
            default:
                return "INF";
        }
    }

    public void Flush()
    {
        try
        {
            Console.Out.Flush();
        }
        catch
        {
        }
    }
}
