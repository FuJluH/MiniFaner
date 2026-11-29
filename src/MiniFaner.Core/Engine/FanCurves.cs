namespace MiniFaner.Core.Engine;

public static class FanCurves
{
    public static List<CurvePoint> Quiet()
    {
        return new List<CurvePoint>
        {
            new(0, 0.12),
            new(62, 0.17),
            new(70, 0.25),
            new(78, 0.50),
            new(84, 0.78),
        };
    }

    public static List<CurvePoint> Balanced()
    {
        return new List<CurvePoint>
        {
            new(0, 0.25),
            new(55, 0.33),
            new(65, 0.44),
            new(75, 0.64),
            new(84, 0.89),
        };
    }

    public static List<CurvePoint> Performance()
    {
        return new List<CurvePoint>
        {
            new(0, 1.00),
            new(100, 1.00),
        };
    }

    public static List<CurvePoint> ById(string id)
    {
        switch ((id ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "quiet":
            case "тихий":
                return Quiet();
            case "balanced":
            case "сбалансированный":
                return Balanced();
            case "performance":
            case "максимальный":
                return Performance();
            default:
                return Quiet();
        }
    }

    public static double Evaluate(IReadOnlyList<CurvePoint> curve, double temperature)
    {
        if (curve == null || curve.Count == 0)
        {
            return 0.0;
        }

        if (curve.Count == 1)
        {
            return Math.Clamp(curve[0].DutyFraction, 0.0, 1.0);
        }

        if (temperature <= curve[0].TemperatureC)
        {
            return Math.Clamp(curve[0].DutyFraction, 0.0, 1.0);
        }

        int last = curve.Count - 1;
        if (temperature >= curve[last].TemperatureC)
        {
            return Math.Clamp(curve[last].DutyFraction, 0.0, 1.0);
        }

        for (int i = 1; i <= last; i++)
        {
            CurvePoint upper = curve[i];
            if (temperature > upper.TemperatureC)
            {
                continue;
            }

            CurvePoint lower = curve[i - 1];
            int span = upper.TemperatureC - lower.TemperatureC;
            if (span <= 0)
            {
                return Math.Clamp(upper.DutyFraction, 0.0, 1.0);
            }

            double ratio = (temperature - lower.TemperatureC) / span;
            double fraction = lower.DutyFraction + (upper.DutyFraction - lower.DutyFraction) * ratio;
            return Math.Clamp(fraction, 0.0, 1.0);
        }

        return Math.Clamp(curve[last].DutyFraction, 0.0, 1.0);
    }

    public static bool Validate(List<CurvePoint> curve, out string error)
    {
        error = string.Empty;
        if (curve == null || curve.Count == 0)
        {
            error = "пустая кривая";
            return false;
        }

        if (curve.Count > 16)
        {
            error = "кривая содержит больше 16 точек";
            return false;
        }

        int previousTemp = int.MinValue;
        foreach (CurvePoint point in curve)
        {
            if (point.TemperatureC < 0 || point.TemperatureC > 110)
            {
                error = "температура точки вне диапазона 0-110";
                return false;
            }

            if (point.DutyFraction < 0.0 || point.DutyFraction > 1.0)
            {
                error = "доля скорости вне диапазона 0-1";
                return false;
            }

            if (point.TemperatureC <= previousTemp)
            {
                error = "пороги температуры должны возрастать";
                return false;
            }

            previousTemp = point.TemperatureC;
        }

        return true;
    }
}