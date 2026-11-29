namespace MiniFaner.Core.Logging;

public interface ILogSink
{
    LogLevel Level { get; set; }
    bool IsEnabled(LogLevel level);
    void Write(LogLevel level, string message);
    void Flush();
}

public static class LogSinkExtensions
{
    public static void Error(this ILogSink sink, string message)
    {
        if (sink.IsEnabled(LogLevel.Error))
        {
            sink.Write(LogLevel.Error, message);
        }
    }

    public static void Info(this ILogSink sink, string message)
    {
        if (sink.IsEnabled(LogLevel.Info))
        {
            sink.Write(LogLevel.Info, message);
        }
    }

    public static void Debug(this ILogSink sink, string message)
    {
        if (sink.IsEnabled(LogLevel.Debug))
        {
            sink.Write(LogLevel.Debug, message);
        }
    }

    public static void Exception(this ILogSink sink, string context, Exception ex)
    {
        sink.Error(context + ": " + ex.GetType().Name + ": " + ex.Message);
        if (sink.IsEnabled(LogLevel.Debug) && ex.StackTrace != null)
        {
            sink.Write(LogLevel.Debug, ex.StackTrace);
        }
    }
}
