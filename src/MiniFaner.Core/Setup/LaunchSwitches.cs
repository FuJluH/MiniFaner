namespace MiniFaner.Core.Setup;

public static class LaunchSwitches
{
    public const string Debug = "--debug";

    public static bool IsDebug(string? argument)
    {
        return argument != null && argument.Trim().Equals(Debug, StringComparison.OrdinalIgnoreCase);
    }

    public static bool HasDebug(IEnumerable<string> arguments)
    {
        foreach (string argument in arguments)
        {
            if (IsDebug(argument))
            {
                return true;
            }
        }

        return false;
    }
}
