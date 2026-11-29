namespace MiniFaner.Core.Logging;

public enum LogLevel
{
    Off = 0,
    Error = 1,
    Info = 2,
    Debug = 3,
}

public static class LogLevels
{
    public static LogLevel Parse(string? value, LogLevel fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "off":
            case "none":
                return LogLevel.Off;
            case "error":
            case "errors":
                return LogLevel.Error;
            case "info":
                return LogLevel.Info;
            case "debug":
            case "trace":
                return LogLevel.Debug;
            default:
                return fallback;
        }
    }

    public static string ToJson(LogLevel level)
    {
        switch (level)
        {
            case LogLevel.Off:
                return "off";
            case LogLevel.Error:
                return "error";
            case LogLevel.Debug:
                return "debug";
            default:
                return "info";
        }
    }

    public static string ToRussian(LogLevel level)
    {
        switch (level)
        {
            case LogLevel.Off:
                return "выключено";
            case LogLevel.Error:
                return "ошибки";
            case LogLevel.Debug:
                return "отладка";
            default:
                return "сведения";
        }
    }
}
