using System.Text;

namespace MiniFaner.Core.Setup;

public sealed class InstallOptions
{
    public InstallOptions(string target, bool acceptPawnIo)
    {
        Target = target;
        AcceptPawnIo = acceptPawnIo;
    }

    public string Target { get; }

    public bool AcceptPawnIo { get; }
}

public static class InstallArguments
{
    public const string ErrorMissingTarget = "target_missing_value";
    public const string ErrorUnknown = "unknown_argument";
    public const string ErrorTargetPrefix = "target_";

    public static bool TryParse(IReadOnlyList<string> args, out InstallOptions? options, out string code, out string detail)
    {
        options = null;
        code = string.Empty;
        detail = string.Empty;
        string? target = null;
        bool acceptPawnIo = false;
        bool commandSeen = false;

        for (int index = 0; index < args.Count; index++)
        {
            string token = (args[index] ?? string.Empty).Trim();
            if (token.Length == 0)
            {
                continue;
            }

            if (IsCommand(token))
            {
                if (commandSeen)
                {
                    code = ErrorUnknown;
                    detail = token;
                    return false;
                }

                commandSeen = true;
                continue;
            }

            if (token.Equals("--accept-pawnio", StringComparison.OrdinalIgnoreCase))
            {
                acceptPawnIo = true;
                continue;
            }

            if (token.Equals("--target", StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 >= args.Count || string.IsNullOrWhiteSpace(args[index + 1]))
                {
                    code = ErrorMissingTarget;
                    return false;
                }

                target = args[index + 1];
                index++;
                continue;
            }

            if (token.StartsWith("--target=", StringComparison.OrdinalIgnoreCase))
            {
                string value = token["--target=".Length..];
                if (string.IsNullOrWhiteSpace(value))
                {
                    code = ErrorMissingTarget;
                    return false;
                }

                target = value;
                continue;
            }

            code = ErrorUnknown;
            detail = token;
            return false;
        }

        if (!InstallTarget.TryNormalize(target ?? InstallTarget.Default, out string normalized, out string targetCode, out string targetDetail))
        {
            code = ErrorTargetPrefix + targetCode;
            detail = targetDetail;
            return false;
        }

        options = new InstallOptions(normalized, acceptPawnIo);
        code = string.Empty;
        detail = string.Empty;
        return true;
    }

    public static bool IsCommand(string token)
    {
        return token.Equals("--install", StringComparison.OrdinalIgnoreCase) || token.Equals("-i", StringComparison.OrdinalIgnoreCase) || token.Equals("install", StringComparison.OrdinalIgnoreCase);
    }

    public static string Quote(string value)
    {
        if (value.Length == 0)
        {
            return "\"\"";
        }

        if (!value.Any(static character => char.IsWhiteSpace(character) || character == '"'))
        {
            return value;
        }

        StringBuilder builder = new();
        builder.Append('"');
        int backslashes = 0;
        foreach (char character in value)
        {
            if (character == '\\')
            {
                backslashes++;
                continue;
            }

            if (character == '"')
            {
                builder.Append('\\', backslashes * 2 + 1);
                builder.Append('"');
                backslashes = 0;
                continue;
            }

            builder.Append('\\', backslashes);
            backslashes = 0;
            builder.Append(character);
        }

        builder.Append('\\', backslashes * 2);
        builder.Append('"');
        return builder.ToString();
    }
}
