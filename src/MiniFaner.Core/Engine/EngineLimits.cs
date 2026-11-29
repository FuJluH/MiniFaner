namespace MiniFaner.Core.Engine;

public sealed class EngineLimits
{
    public const int HardReleaseTempDefault = 95;

    public int MinDuty { get; init; } = EngineProfile.DutyMinFloor;
    public int MaxDuty { get; init; } = DutyMaxCeiling;
    public int HardReleaseTemp { get; init; } = HardReleaseTempDefault;

    static int DutyMaxCeiling => MiniFaner.Core.Hardware.MachineModel.HardDutyCeiling;

    public static EngineLimits Default => new();
}
