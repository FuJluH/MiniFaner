using System.Text.Json.Serialization;

namespace MiniFaner.Core.Hardware;

public enum RpmKind
{
    None,
    RegBe,
    Counter,
}

public static class ModelRegisters
{
    public const int TemperaturePrimary = 0x0470;
    public const int TemperatureFallback = 0x0070;
    public const int DutyPrimary = 0x1805;
    public const int DutySecondary = 0x1807;
    public const int CapPrimary = 0x1801;
    public const int LevelPrimary = 0x077D;
    public const int NoRegister = 0;

    public static bool IsTemperatureAllowed(int register)
    {
        return register == TemperaturePrimary || register == TemperatureFallback;
    }

    public static bool IsDutyAllowed(int register)
    {
        return register == DutyPrimary;
    }

    public static bool IsCapAllowed(int register)
    {
        return register == NoRegister;
    }

    public static bool IsLevelAllowed(int register, int value)
    {
        if (register == NoRegister)
        {
            return value == NoRegister;
        }

        return register == LevelPrimary && value >= 1 && value <= 255;
    }
}

public sealed class RpmSpec
{
    public string Kind { get; set; } = "none";
    public int HiAddr { get; set; }
    public int LoAddr { get; set; }
    public int Divisor { get; set; }

    [JsonIgnore]
    public RpmKind ResolvedKind
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Kind))
            {
                return RpmKind.None;
            }

            if (Kind.Equals("regBe", StringComparison.OrdinalIgnoreCase) || Kind.Equals("be", StringComparison.OrdinalIgnoreCase))
            {
                return RpmKind.RegBe;
            }

            if (Kind.Equals("counter", StringComparison.OrdinalIgnoreCase) || Kind.Equals("tach", StringComparison.OrdinalIgnoreCase))
            {
                return RpmKind.Counter;
            }

            return RpmKind.None;
        }
    }

    public int Decode(int high, int low)
    {
        if (ResolvedKind == RpmKind.None || high < 0 || low < 0)
        {
            return -1;
        }

        int raw = (high << 8) | low;
        if (ResolvedKind == RpmKind.Counter)
        {
            if (raw <= 0 || Divisor <= 0)
            {
                return 0;
            }

            return Divisor / raw;
        }

        if (raw >= 0x1F40 || raw == 0xFFFF)
        {
            return -1;
        }

        return raw;
    }
}

public sealed class ModelMatch
{
    public string? SystemProductName { get; set; }
    public string? BaseBoardProduct { get; set; }
    public string? BiosVersion { get; set; }
    public int ChipIdHigh { get; set; } = EcController.ChipHigh;
    public int ChipIdLow { get; set; } = EcController.ChipLow;
}

public sealed class MachineModel
{
    public const int MaxDutyCeiling = 180;
    public const int HardDutyCeiling = 183;

    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ModelMatch Match { get; set; } = new();
    public int TempReg { get; set; } = ModelRegisters.TemperaturePrimary;
    public int DutyReg { get; set; } = ModelRegisters.DutyPrimary;
    public int CapReg { get; set; } = ModelRegisters.NoRegister;
    public int CapValue { get; set; } = 0;
    public int LevelReg { get; set; } = ModelRegisters.NoRegister;
    public int LevelValue { get; set; } = 0;
    public RpmSpec Rpm { get; set; } = new();
    public int MinDuty { get; set; } = 18;
    public int MaxDuty { get; set; } = 180;
    public List<int> KnownUnsafe { get; set; } = new();
    public List<int[]> DutyMap { get; set; } = new();
    public string? Notes { get; set; }

    [JsonIgnore]
    public string Source { get; set; } = "builtin";

    [JsonIgnore]
    public bool HasTachometer => Rpm.ResolvedKind != RpmKind.None;

    public int EffectiveMaxDuty(int profileMax)
    {
        int limit = MaxDuty;
        if (limit < 18)
        {
            limit = 18;
        }

        if (limit > MaxDutyCeiling)
        {
            limit = MaxDutyCeiling;
        }

        if (profileMax < 18)
        {
            return 18;
        }

        return profileMax > limit ? limit : profileMax;
    }

    public MachineModel Clone()
    {
        return new MachineModel
        {
            Id = Id,
            Name = Name,
            Match = new ModelMatch
            {
                SystemProductName = Match.SystemProductName,
                BaseBoardProduct = Match.BaseBoardProduct,
                BiosVersion = Match.BiosVersion,
                ChipIdHigh = Match.ChipIdHigh,
                ChipIdLow = Match.ChipIdLow,
            },
            TempReg = TempReg,
            DutyReg = DutyReg,
            CapReg = CapReg,
            CapValue = CapValue,
            LevelReg = LevelReg,
            LevelValue = LevelValue,
            Rpm = new RpmSpec { Kind = Rpm.Kind, HiAddr = Rpm.HiAddr, LoAddr = Rpm.LoAddr, Divisor = Rpm.Divisor },
            MinDuty = MinDuty,
            MaxDuty = MaxDuty,
            KnownUnsafe = new List<int>(KnownUnsafe),
            DutyMap = DutyMap,
            Notes = Notes,
            Source = Source,
        };
    }
}
