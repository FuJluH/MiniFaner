using MiniFaner.Core.Localization;

namespace MiniFaner.Core.Calibration;

public enum MetricKind
{
    None,
    Be298,
    Be181E,
    Be1820,
    Be35,
    Be181ECounter,
}

public static class MetricKinds
{
    public const int TachCounterDivisor = 2160000;
    const int MinTachCounter = 100;

    public static bool IsCounter(MetricKind kind)
    {
        return kind == MetricKind.Be181ECounter;
    }

    public static bool IsAbsolute(MetricKind kind)
    {
        return kind == MetricKind.Be298 || kind == MetricKind.Be181E || kind == MetricKind.Be1820 || kind == MetricKind.Be35;
    }

    public static int SampleValue(CalibrationSample sample, MetricKind kind)
    {
        switch (kind)
        {
            case MetricKind.Be298:
                return sample.Be298;
            case MetricKind.Be181E:
                return sample.Be181E;
            case MetricKind.Be1820:
                return sample.Be1820;
            case MetricKind.Be35:
                return sample.Be35;
            case MetricKind.Be181ECounter:
                return sample.Be181E < MinTachCounter ? -1 : TachCounterDivisor / sample.Be181E;
            default:
                return -1;
        }
    }

    public static string ToJson(MetricKind kind)
    {
        return kind switch
        {
            MetricKind.Be298 => "be298",
            MetricKind.Be181E => "be181e",
            MetricKind.Be1820 => "be1820",
            MetricKind.Be35 => "be35",
            MetricKind.Be181ECounter => "be181e-counter",
            _ => "none",
        };
    }

    public static string ToRussian(MetricKind kind)
    {
        return kind switch
        {
            MetricKind.Be298 => "0x0298:0x0299",
            MetricKind.Be181E => "0x181E:0x181F",
            MetricKind.Be1820 => "0x1820:0x1821",
            MetricKind.Be35 => "0x0035:0x0036",
            MetricKind.Be181ECounter => L.F("0x181E:0x181F, счётчик {0}/значение", "0x181E:0x181F, counter {0}/value", TachCounterDivisor),
            _ => L.T("нет", "none"),
        };
    }
}

public sealed class CalibrationOptions
{
    public int HoldMs { get; set; } = 4000;
    public int ProbeHoldMs { get; set; } = 2500;
    public int WriteIntervalMs { get; set; } = 100;
    public int[] Duties { get; set; } = { 20, 40, 60, 80, 100, 120, 140, 160, 180 };
    public int AbortTemp { get; set; } = 90;
    public int ProbeDuty { get; set; } = 180;
    public int[] DutyRegisters { get; set; } = { 0x1805 };
    public int TempRegisterPrimary { get; set; } = 0x0470;
    public int TempRegisterFallback { get; set; } = 0x0070;
    public int CapRegister { get; set; } = 0;
    public int MinDuty { get; set; } = 18;
    public double MaxDutyFactor { get; set; } = 0.93;
    public int RpmRiseThreshold { get; set; } = 300;
    public int RpmRiseMinSteps { get; set; } = 6;
    public double MetricMinCorrelation { get; set; } = 0.8;
}

public sealed class CalibrationSample
{
    public int Duty { get; set; }
    public int Temp { get; set; }
    public int Be298 { get; set; }
    public int Be181E { get; set; }
    public int Be1820 { get; set; }
    public int Be35 { get; set; }

    public int Metric(MetricKind kind)
    {
        return kind switch
        {
            MetricKind.Be298 => Be298,
            MetricKind.Be181E => Be181E,
            MetricKind.Be1820 => Be1820,
            MetricKind.Be35 => Be35,
            _ => -1,
        };
    }
}

public sealed class CalibrationProgress
{
    public bool Running { get; set; }
    public string Stage { get; set; } = "idle";
    public string Message { get; set; } = string.Empty;
    public int Duty { get; set; }
    public int Temp { get; set; }
    public int Step { get; set; }
    public int Total { get; set; }
    public int Metric { get; set; }
    public int Percent { get; set; }
    public long UpdatedTicks { get; set; }

    public CalibrationProgress Clone()
    {
        return (CalibrationProgress)MemberwiseClone();
    }
}

public sealed class CalibrationResult
{
    public bool Success { get; set; }
    public bool Cancelled { get; set; }
    public string Error { get; set; } = string.Empty;
    public string Report { get; set; } = string.Empty;
    public string ModelPath { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;
    public int DutyRegister { get; set; }
    public int TempRegister { get; set; }
    public MetricKind ChosenMetric { get; set; }
    public List<CalibrationSample> Samples { get; set; } = new();
    public Hardware.MachineModel? Model { get; set; }
}
