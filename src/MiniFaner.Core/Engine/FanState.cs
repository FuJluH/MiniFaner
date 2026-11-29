namespace MiniFaner.Core.Engine;

public sealed class FanState
{
    public static readonly FanState Empty = new();

    public bool Ready { get; init; }
    public bool Supported { get; init; } = true;
    public string ModelId { get; init; } = string.Empty;
    public string ModelName { get; init; } = string.Empty;
    public int Temp { get; init; } = -1;
    public int Rpm { get; init; } = -1;
    public int Duty { get; init; } = -1;
    public int ReadbackDuty { get; init; } = -1;
    public string HoldMode { get; init; } = string.Empty;
    public int HoldPollMs { get; init; } = -1;
    public long DutyCorrections { get; init; }
    public long DutyMismatches { get; init; }
    public long StopCorrections { get; init; }
    public bool TimerHighResolution { get; init; }
    public long MissedDeadlines { get; init; }
    public double CorrectionLatencyAverageMs { get; init; }
    public double CorrectionLatencyMaxMs { get; init; }
    public int DutyQuantum { get; init; }
    public long DutyQuantumSuppressed { get; init; }
    public string ReadbackVerdict { get; init; } = string.Empty;
    public long DutyReassertions { get; init; }
    public long RpmLosses { get; init; }
    public long ReadbackForeign { get; init; }
    public long Reclaims { get; init; }
    public long ReclaimPeriodMs { get; init; }
    public FanMode Mode { get; init; } = FanMode.Auto;
    public string Profile { get; init; } = string.Empty;
    public string Source { get; init; } = "firmware";
    public bool Guard { get; init; }
    public bool Stop { get; init; }
    public int StopLimitC { get; init; } = -1;
    public long UptimeSec { get; init; }
    public string? Error { get; init; }
    public string Reason { get; init; } = string.Empty;
}
