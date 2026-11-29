namespace MiniFaner.Core.Setup;

public static class ServiceImagePath
{
    public static string? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string text = value.Trim();
        if (text[0] == '"')
        {
            int end = text.IndexOf('"', 1);
            if (end <= 1)
            {
                return null;
            }

            return text.Substring(1, end - 1).Trim();
        }

        int executable = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (executable >= 0)
        {
            return text.Substring(0, executable + 4).Trim();
        }

        return text;
    }
}
