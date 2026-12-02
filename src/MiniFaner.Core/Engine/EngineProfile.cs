using MiniFaner.Core.Hardware;
using MiniFaner.Core.Localization;

namespace MiniFaner.Core.Engine;

public sealed class EngineProfile
{
    public const int RewriteIntervalMin = 50;
    public const int RewriteIntervalMax = 2000;
    public const int TempPollMin = 100;
    public const int TempPollMax = 5000;
    public const int TempPollDefault = 500;
    public const int TempPollStep = 50;
    public const int RpmPollMin = 250;
    public const int RpmPollMax = 10000;
    public const int DutyMinFloor = 18;
    public const int DutyMaxCeiling = MachineModel.MaxDutyCeiling;
    public const int DutyHardCeiling = MachineModel.HardDutyCeiling;
    public const int GuardDutyMin = 18;
    public const int GuardTempMin = 70;
    public const int GuardTempMax = 95;
    public const int HysteresisMax = 10;
    public const int HysteresisDefault = 3;
    public const int SmoothingMax = 10;
    public const int SmoothingDefault = 6;
    public const int SlewLimitDefault = 20;
    public const int SlewLimitStep = 5;
    public const int RpmPollDefault = 1000;
    public const int RpmPollStep = 250;
    public const int CurveMaxPoints = 16;
    public const int FanStopTempMin = 30;
    public const int FanStopTempMax = 70;
    public const int FanStopTempDefault = 55;
    public const int FanStopHystMin = 2;
    public const int FanStopHystMax = HysteresisMax;
    public const int FanStopHystDefault = 8;
    public const int FanStopDutyMin = 20;
    public const int FanStopDutyMax = 60;
    public const int FanStopDutyDefault = 30;
    public const int QuietStopTempC = 65;

    public string Name { get; set; } = BuiltinName("quiet");
    public string Mode { get; set; } = "curve";
    public List<CurvePoint> Curve { get; set; } = FanCurves.Quiet();
    public int MinDuty { get; set; } = 18;
    public int MaxDuty { get; set; } = 180;
    public int ManualDuty { get; set; } = 120;
    public int RewriteIntervalMs { get; set; } = 100;
    public int TempPollMs { get; set; } = TempPollDefault;
    public int RpmPollMs { get; set; } = RpmPollDefault;
    public int GuardTemp { get; set; } = 86;
    public int GuardDuty { get; set; } = 180;
    public int HysteresisC { get; set; } = HysteresisDefault;
    public int SlewLimitPerSec { get; set; } = SlewLimitDefault;
    public int TempSmoothingSamples { get; set; } = SmoothingDefault;
    public string OnGuard { get; set; } = "auto";
    public string OnClientExit { get; set; } = "continue";
    public string ThreadPriority { get; set; } = "normal";
    public FanStopSettings FanStop { get; set; } = new();

    public sealed class FanStopSettings
    {
        public bool Enabled { get; set; }
        public int TempC { get; set; } = FanStopTempDefault;
        public int HystC { get; set; } = FanStopHystDefault;
        public int StartDuty { get; set; } = FanStopDutyDefault;

        public FanStopSettings Clone()
        {
            return new FanStopSettings
            {
                Enabled = Enabled,
                TempC = TempC,
                HystC = HystC,
                StartDuty = StartDuty,
            };
        }
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string ModeText => string.Equals(Mode, "manual", StringComparison.OrdinalIgnoreCase) ? L.T("ручной", "manual") : L.T("кривая", "curve");

    public static EngineProfile CreateBuiltin(string id, int modelMaxDuty)
    {
        return CreateBuiltin(id, modelMaxDuty, L.IsEnglish);
    }

    public static EngineProfile CreateBuiltin(string id, int modelMaxDuty, bool english)
    {
        int maxDuty = Math.Clamp(modelMaxDuty, DutyMinFloor, DutyMaxCeiling);
        switch ((id ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "balanced":
            case "сбалансированный":
                return new EngineProfile
                {
                    Name = BuiltinName("balanced", english),
                    Curve = FanCurves.Balanced(),
                    MaxDuty = maxDuty,
                    TempPollMs = TempPollDefault,
                };
            case "performance":
            case "maximum":
            case "максимальный":
                return new EngineProfile
                {
                    Name = BuiltinName("performance", english),
                    Curve = FanCurves.Performance(),
                    MaxDuty = maxDuty,
                    TempPollMs = TempPollDefault,
                };
            default:
                return new EngineProfile
                {
                    Name = BuiltinName("quiet", english),
                    Curve = FanCurves.Quiet(),
                    MaxDuty = maxDuty,
                    TempPollMs = TempPollDefault,
                    FanStop = new FanStopSettings
                    {
                        Enabled = true,
                        TempC = QuietStopTempC,
                        HystC = FanStopHystDefault,
                        StartDuty = FanStopDutyDefault,
                    },
                };
        }
    }

    public static string BuiltinId(string name)
    {
        switch ((name ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "тихий":
            case "quiet":
                return "quiet";
            case "сбалансированный":
            case "balanced":
                return "balanced";
            case "максимальный":
            case "performance":
            case "maximum":
                return "performance";
            default:
                return string.Empty;
        }
    }

    public static string BuiltinName(string id)
    {
        return BuiltinName(id, L.IsEnglish);
    }

    public static string BuiltinName(string id, bool english)
    {
        switch (BuiltinId(id))
        {
            case "balanced":
                return english ? "Balanced" : "Сбалансированный";
            case "performance":
                return english ? "Maximum" : "Максимальный";
            case "quiet":
                return english ? "Quiet" : "Тихий";
            default:
                return (id ?? string.Empty).Trim();
        }
    }

    public EngineProfile Clone()
    {
        return new EngineProfile
        {
            Name = Name,
            Mode = Mode,
            Curve = new List<CurvePoint>(Curve),
            MinDuty = MinDuty,
            MaxDuty = MaxDuty,
            ManualDuty = ManualDuty,
            RewriteIntervalMs = RewriteIntervalMs,
            TempPollMs = TempPollMs,
            RpmPollMs = RpmPollMs,
            GuardTemp = GuardTemp,
            GuardDuty = GuardDuty,
            HysteresisC = HysteresisC,
            SlewLimitPerSec = SlewLimitPerSec,
            TempSmoothingSamples = TempSmoothingSamples,
            OnGuard = OnGuard,
            OnClientExit = OnClientExit,
            ThreadPriority = ThreadPriority,
            FanStop = FanStop == null ? new FanStopSettings() : FanStop.Clone(),
        };
    }

    public List<string> Normalize(int modelMaxDuty)
    {
        List<string> warnings = new();
        if (string.IsNullOrWhiteSpace(Name))
        {
            Name = "Профиль";
            warnings.Add(L.F("имя профиля пустое, подставлено «{0}»", "profile name is empty, the default name was substituted", Name));
        }

        if (!string.Equals(Mode, "curve", StringComparison.OrdinalIgnoreCase) && !string.Equals(Mode, "manual", StringComparison.OrdinalIgnoreCase))
        {
            Mode = "curve";
            warnings.Add(L.T("режим профиля неизвестен, подставлен curve", "profile mode is unknown, curve substituted"));
        }

        Curve ??= new List<CurvePoint>();
        if (!FanCurves.Validate(Curve, out string curveError))
        {
            Curve = FanCurves.Quiet();
            warnings.Add(L.F("кривая некорректна ({0}), подставлена тихая кривая", "curve is invalid ({0}), quiet curve substituted", curveError));
        }

        int modelMax = Math.Clamp(modelMaxDuty, DutyMinFloor, DutyMaxCeiling);
        int max = ClampInt(MaxDuty, DutyMinFloor, modelMax, modelMax, "maxDuty", warnings);
        int min = ClampInt(MinDuty, DutyMinFloor, modelMax, DutyMinFloor, "minDuty", warnings);
        if (min > max)
        {
            min = max;
            warnings.Add(L.T("minDuty выше maxDuty, minDuty приравнен к maxDuty", "minDuty is above maxDuty, minDuty set equal to maxDuty"));
        }

        MinDuty = min;
        MaxDuty = max;
        int guardFloor = Math.Max(GuardDutyMin, min);
        int guardCeiling = Math.Max(max, guardFloor);
        int guardDuty = Math.Clamp(GuardDuty, guardFloor, guardCeiling);
        if (guardDuty != GuardDuty)
        {
            warnings.Add(L.F("guardDuty={0} вне диапазона {1}-{2}, подставлено {3}", "guardDuty={0} is outside the {1}-{2} range, {3} substituted", GuardDuty, guardFloor, guardCeiling, guardDuty));
        }

        GuardDuty = guardDuty;
        int manual = Math.Clamp(ManualDuty, min, max);
        if (manual != ManualDuty)
        {
            warnings.Add(L.F("manualDuty={0} вне диапазона {1}-{2}, подставлено {3}", "manualDuty={0} is outside the {1}-{2} range, {3} substituted", ManualDuty, min, max, manual));
        }

        ManualDuty = manual;
        RewriteIntervalMs = ClampInt(RewriteIntervalMs, RewriteIntervalMin, RewriteIntervalMax, 100, "rewriteIntervalMs", warnings);
        TempPollMs = Quantize(ClampInt(TempPollMs, TempPollMin, TempPollMax, TempPollDefault, "tempPollMs", warnings), TempPollMin, TempPollStep, "tempPollMs", warnings);
        RpmPollMs = Quantize(ClampInt(RpmPollMs, RpmPollMin, RpmPollMax, RpmPollDefault, "rpmPollMs", warnings), RpmPollMin, RpmPollStep, "rpmPollMs", warnings);
        GuardTemp = ClampInt(GuardTemp, GuardTempMin, GuardTempMax, 86, "guardTemp", warnings);
        HysteresisC = ClampInt(HysteresisC, 0, HysteresisMax, HysteresisDefault, "hysteresisC", warnings);
        SlewLimitPerSec = Quantize(ClampInt(SlewLimitPerSec, 0, 255, SlewLimitDefault, "slewLimitPerSec", warnings), 0, SlewLimitStep, "slewLimitPerSec", warnings);
        TempSmoothingSamples = ClampInt(TempSmoothingSamples, 0, SmoothingMax, SmoothingDefault, "tempSmoothingSamples", warnings);

        string guard = (OnGuard ?? string.Empty).Trim().ToLowerInvariant();
        if (guard != "auto" && guard != "fixed")
        {
            OnGuard = "auto";
            warnings.Add(L.T("onGuard неизвестен, подставлен auto", "onGuard is unknown, auto substituted"));
        }
        else
        {
            OnGuard = guard;
        }

        string clientExit = (OnClientExit ?? string.Empty).Trim().ToLowerInvariant();
        if (clientExit != "continue" && clientExit != "auto")
        {
            OnClientExit = "continue";
            warnings.Add(L.T("onClientExit неизвестен, подставлен continue", "onClientExit is unknown, continue substituted"));
        }
        else
        {
            OnClientExit = clientExit;
        }

        string priority = (ThreadPriority ?? string.Empty).Trim().ToLowerInvariant();
        if (priority != "normal" && priority != "abovenormal" && priority != "high")
        {
            ThreadPriority = "normal";
            warnings.Add(L.T("threadPriority неизвестен, подставлен normal", "threadPriority is unknown, normal substituted"));
        }
        else
        {
            ThreadPriority = priority;
        }

        return warnings;
    }

    public List<string> ValidateFanStop()
    {
        List<string> errors = new();
        FanStopSettings? settings = FanStop;
        if (settings == null)
        {
            return errors;
        }

        if (settings.TempC < FanStopTempMin || settings.TempC > FanStopTempMax)
        {
            if (settings.TempC > FanStopTempMax)
            {
                errors.Add(L.F("fanStop.tempC={0} вне диапазона {1}-{2}: предел {3} °C, требуется снижение, значение не приводится", "fanStop.tempC={0} is outside the {1}-{2} range: the limit is {3} °C, lowering is required, the value is not adjusted", settings.TempC, FanStopTempMin, FanStopTempMax, FanStopTempMax));
            }
            else
            {
                errors.Add(L.F("fanStop.tempC={0} вне диапазона {1}-{2}: минимум {3} °C, значение не приводится", "fanStop.tempC={0} is outside the {1}-{2} range: the minimum is {3} °C, the value is not adjusted", settings.TempC, FanStopTempMin, FanStopTempMax, FanStopTempMin));
            }
        }

        if (settings.HystC < FanStopHystMin || settings.HystC > FanStopHystMax)
        {
            errors.Add(L.F("fanStop.hystC={0} вне диапазона {1}-{2}, значение не приводится", "fanStop.hystC={0} is outside the {1}-{2} range, the value is not adjusted", settings.HystC, FanStopHystMin, FanStopHystMax));
        }

        if (settings.StartDuty < FanStopDutyMin || settings.StartDuty > FanStopDutyMax)
        {
            errors.Add(L.F("fanStop.startDuty={0} вне диапазона {1}-{2}, значение не приводится", "fanStop.startDuty={0} is outside the {1}-{2} range, the value is not adjusted", settings.StartDuty, FanStopDutyMin, FanStopDutyMax));
        }

        return errors;
    }

    static int ClampInt(int value, int min, int max, int fallback, string name, List<string> warnings)
    {
        if (value < min || value > max)
        {
            return Substitute(value, min, max, fallback, name, warnings);
        }

        return value;
    }

    static int Quantize(int value, int anchor, int step, string name, List<string> warnings)
    {
        if (step <= 1)
        {
            return value;
        }

        int snapped = (int)Math.Round((value - anchor) / (double)step) * step + anchor;
        if (snapped != value)
        {
            warnings.Add(L.F("{0}={1} приведено к шагу {2}: {3}", "{0}={1} snapped to the step {2}: {3}", name, value, step, snapped));
        }

        return snapped;
    }

    public static int PercentOfDuty(int duty)
    {
        if (duty < 0)
        {
            return -1;
        }

        return (int)Math.Round(Math.Clamp(duty, 0, MachineModel.MaxDutyCeiling) * 100.0 / MachineModel.MaxDutyCeiling, MidpointRounding.AwayFromZero);
    }

    static int Substitute(int value, int min, int max, int replacement, string name, List<string> warnings)
    {
        warnings.Add(L.F("{0}={1} вне диапазона {2}-{3}, подставлено {4}", "{0}={1} is outside the {2}-{3} range, {4} substituted", name, value, min, max, replacement));
        return replacement;
    }
}