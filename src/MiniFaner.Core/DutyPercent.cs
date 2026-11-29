namespace MiniFaner.Core;

public static class DutyPercent
{
    public const int Minimum = 10;
    public const int Maximum = 100;
    public const int Stopped = 0;
    public const int MinimumDuty = 18;
    public const int CeilingDuty = 180;

    public static int Ceiling(int modelMaxDuty)
    {
        return Math.Clamp(modelMaxDuty, MinimumDuty, CeilingDuty);
    }

    public static int ToPercent(int duty, int modelMaxDuty)
    {
        if (duty <= 0)
        {
            return Stopped;
        }

        int ceiling = Ceiling(modelMaxDuty);
        int clamped = Math.Clamp(duty, MinimumDuty, ceiling);
        int percent = (int)Math.Round(clamped * 100.0 / ceiling, MidpointRounding.AwayFromZero);
        return Math.Clamp(percent, Minimum, Maximum);
    }

    public static int ToDuty(int percent, int modelMaxDuty)
    {
        if (percent == Stopped)
        {
            return 0;
        }

        int ceiling = Ceiling(modelMaxDuty);
        int clamped = Math.Clamp(percent, Minimum, Maximum);
        int duty = (int)Math.Round(clamped * (double)ceiling / 100.0, MidpointRounding.AwayFromZero);
        return Math.Clamp(duty, MinimumDuty, ceiling);
    }
}
