namespace MiniFaner.Core.Engine;

public sealed class EngineCycle
{
    public long TimestampMs { get; init; }
    public int RawTemp { get; init; }
    public double SmoothedTemp { get; init; }
    public int WrittenDuty { get; init; }
    public int ReadbackDuty { get; init; }
    public int Rpm { get; init; }
    public int Target { get; init; }
    public string ProfileName { get; init; } = string.Empty;
    public bool Guard { get; init; }
    public bool Stop { get; init; }
    public int StopLimitC { get; init; } = -1;
}
