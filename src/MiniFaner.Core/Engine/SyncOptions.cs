using System.Globalization;
using MiniFaner.Core.Localization;

namespace MiniFaner.Core.Engine;

public sealed class SyncOptions
{
    public const int PollMin = 20;
    public const int PollMax = 200;
    public const int PollDefault = 25;
    public const double PeriodEmaMin = 0.0;
    public const double PeriodEmaMax = 1.0;
    public const double PeriodEmaDefault = 0.15;

    public bool Enabled { get; set; } = true;
    public int PollMs { get; set; } = PollDefault;
    public double PeriodEma { get; set; } = PeriodEmaDefault;

    public int EffectivePollMs => Math.Clamp(PollMs, PollMin, PollMax);

    public List<string> Normalize()
    {
        List<string> warnings = new();
        PollMs = ClampInt(PollMs, PollMin, PollMax, PollDefault, "sync.pollMs", warnings);
        PeriodEma = ClampDouble(PeriodEma, PeriodEmaMin, PeriodEmaMax, PeriodEmaDefault, "sync.periodEma", warnings);
        return warnings;
    }

    static int ClampInt(int value, int min, int max, int fallback, string name, List<string> warnings)
    {
        if (value >= min && value <= max)
        {
            return value;
        }

        warnings.Add(L.F("{0}={1} вне диапазона {2}-{3}, подставлено {4}", "{0}={1} is outside the {2}-{3} range, {4} substituted", name, value, min, max, fallback));
        return fallback;
    }

    static double ClampDouble(double value, double min, double max, double fallback, string name, List<string> warnings)
    {
        if (double.IsFinite(value) && value >= min && value <= max)
        {
            return value;
        }

        warnings.Add(L.F("{0}={1} вне диапазона {2}-{3}, подставлено {4}", "{0}={1} is outside the {2}-{3} range, {4} substituted", name, value.ToString("0.00", CultureInfo.InvariantCulture), min.ToString("0.00", CultureInfo.InvariantCulture), max.ToString("0.00", CultureInfo.InvariantCulture), fallback.ToString("0.00", CultureInfo.InvariantCulture)));
        return fallback;
    }
}
