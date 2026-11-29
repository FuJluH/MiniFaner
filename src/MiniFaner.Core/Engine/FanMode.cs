using MiniFaner.Core.Localization;

namespace MiniFaner.Core.Engine;

public enum FanMode
{
    Auto,
    Curve,
    Manual,
}

public static class FanModes
{
    public static string ToJson(FanMode mode)
    {
        switch (mode)
        {
            case FanMode.Curve:
                return "curve";
            case FanMode.Manual:
                return "manual";
            default:
                return "auto";
        }
    }

    public static string ToRussian(FanMode mode)
    {
        switch (mode)
        {
            case FanMode.Curve:
                return L.T("Кривая", "Curve");
            case FanMode.Manual:
                return L.T("Ручной", "Manual");
            default:
                return L.T("Авто", "Auto");
        }
    }

    public static bool TryParse(string? value, out FanMode mode)
    {
        mode = FanMode.Auto;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "auto":
            case "авто":
                mode = FanMode.Auto;
                return true;
            case "curve":
            case "profile":
            case "automatic":
            case "кривая":
                mode = FanMode.Curve;
                return true;
            case "manual":
            case "fixed":
            case "ручной":
                mode = FanMode.Manual;
                return true;
            default:
                return false;
        }
    }
}
