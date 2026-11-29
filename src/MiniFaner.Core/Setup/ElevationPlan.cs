namespace MiniFaner.Core.Setup;

public static class ElevationPlan
{
    public const string SelfCheckArgument = "--selfcheck";
    public const string SelfCheckShortArgument = "-s";
    public const string SelfCheckCommand = "selfcheck";

    public static bool IsSelfCheck(string argument)
    {
        string trimmed = argument.Trim();
        return trimmed.Equals(SelfCheckArgument, StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals(SelfCheckShortArgument, StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals(SelfCheckCommand, StringComparison.OrdinalIgnoreCase);
    }

    public static bool RequiresElevation(IReadOnlyList<string> arguments)
    {
        foreach (string argument in arguments)
        {
            if (IsSelfCheck(argument))
            {
                return false;
            }
        }

        return true;
    }

    public static string QuoteArguments(IReadOnlyList<string> arguments)
    {
        List<string> quoted = new(arguments.Count);
        foreach (string argument in arguments)
        {
            quoted.Add(InstallArguments.Quote(argument));
        }

        return string.Join(' ', quoted);
    }
}
