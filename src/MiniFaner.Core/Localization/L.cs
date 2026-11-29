namespace MiniFaner.Core.Localization;

public static class L
{
    public static string Language { get; set; } = "ru";

    public static bool IsEnglish => string.Equals(Language, "en", StringComparison.OrdinalIgnoreCase);

    public static void SetLanguage(string? lang)
    {
        Language = string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "ru";
    }

    public static string T(string ru, string en)
    {
        return IsEnglish ? en : ru;
    }

    public static string F(string ru, string en, params object[] args)
    {
        return string.Format(System.Globalization.CultureInfo.CurrentCulture, T(ru, en), args);
    }
}
