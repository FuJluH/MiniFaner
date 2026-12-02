using System.Collections.ObjectModel;
using System.Collections.Specialized;
using MiniFaner.Core;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Localization;

namespace MiniFaner.App.ViewModels;

public sealed class EditablePoint : ObservableObject
{
    int _temperature;
    double _fraction;

    public EditablePoint(int temperature, double fraction)
    {
        _temperature = temperature;
        _fraction = fraction;
    }

    public int Temperature
    {
        get => _temperature;
        set => SetProperty(ref _temperature, value);
    }

    public double Fraction
    {
        get => _fraction;
        set => SetProperty(ref _fraction, value);
    }
}

public sealed class ProfileDraft : ObservableObject
{
    string _name = EngineProfile.BuiltinName("quiet");
    int _modeIndex;
    int _manualDuty = 120;
    int _guardDuty = 180;
    int _minDuty = 18;
    int _maxDuty = 180;
    int _guardTemp = 86;
    int _hysteresis = EngineProfile.HysteresisDefault;
    int _rewriteInterval = 100;
    int _tempPoll = EngineProfile.TempPollDefault;
    int _rpmPoll = EngineProfile.RpmPollDefault;
    int _slewLimit = EngineProfile.SlewLimitDefault;
    int _smoothing = EngineProfile.SmoothingDefault;
    bool _fanStopEnabled;
    int _fanStopTempC = 55;
    int _fanStopHystC = EngineProfile.FanStopHystDefault;
    int _fanStopStartDuty = 30;
    int _onGuardIndex;
    int _onClientExitIndex;
    int _priorityIndex;
    int _modelMaxDuty = 180;
    ObservableCollection<EditablePoint> _points = new();

    public ProfileDraft()
    {
        Points.CollectionChanged += OnPointsChanged;
    }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public int ModeIndex
    {
        get => _modeIndex;
        set
        {
            if (SetProperty(ref _modeIndex, value))
            {
                RaisePropertyChanged(nameof(IsManualProfile));
            }
        }
    }

    public bool IsManualProfile => _modeIndex == 1;

    public int ManualDuty
    {
        get => _manualDuty;
        set
        {
            int clamped = Math.Clamp(value, DutyPercent.MinimumDuty, Math.Max(DutyPercent.MinimumDuty, _maxDuty));
            if (SetProperty(ref _manualDuty, clamped))
            {
                RaisePropertyChanged(nameof(ManualDutyPercent));
                RaisePropertyChanged(nameof(ManualDutyValue));
            }
        }
    }

    public int ManualDutyPercent
    {
        get => DutyPercent.ToPercent(_manualDuty, _modelMaxDuty);
        set
        {
            if (value == DutyPercent.ToPercent(_manualDuty, _modelMaxDuty))
            {
                return;
            }

            ManualDuty = DutyPercent.ToDuty(value, _modelMaxDuty);
        }
    }

    public string ManualDutyValue => DutyPercent.ToPercent(_manualDuty, _modelMaxDuty) + " %";

    public int GuardDuty
    {
        get => _guardDuty;
        set
        {
            int clamped = Math.Clamp(value, DutyPercent.MinimumDuty, Math.Max(DutyPercent.MinimumDuty, _maxDuty));
            if (SetProperty(ref _guardDuty, clamped))
            {
                RaisePropertyChanged(nameof(GuardDutyPercent));
                RaisePropertyChanged(nameof(GuardDutyValue));
            }
        }
    }

    public int GuardDutyPercent
    {
        get => DutyPercent.ToPercent(_guardDuty, _modelMaxDuty);
        set
        {
            if (value == DutyPercent.ToPercent(_guardDuty, _modelMaxDuty))
            {
                return;
            }

            GuardDuty = DutyPercent.ToDuty(value, _modelMaxDuty);
        }
    }

    public string GuardDutyValue => DutyPercent.ToPercent(_guardDuty, _modelMaxDuty) + " %";

    public int MinDuty
    {
        get => _minDuty;
        set
        {
            int clamped = Math.Clamp(value, DutyPercent.MinimumDuty, Math.Max(DutyPercent.MinimumDuty, _maxDuty));
            if (SetProperty(ref _minDuty, clamped))
            {
                RaisePropertyChanged(nameof(MinDutyPercent));
                RaisePropertyChanged(nameof(MinDutyValue));
            }
        }
    }

    public int MinDutyPercent
    {
        get => DutyPercent.ToPercent(_minDuty, _modelMaxDuty);
        set
        {
            if (value == DutyPercent.ToPercent(_minDuty, _modelMaxDuty))
            {
                return;
            }

            MinDuty = DutyPercent.ToDuty(value, _modelMaxDuty);
        }
    }

    public int MaxDuty
    {
        get => _maxDuty;
        set
        {
            int ceiling = DutyPercent.Ceiling(_modelMaxDuty);
            int clamped = Math.Clamp(value, DutyPercent.MinimumDuty, ceiling);
            if (SetProperty(ref _maxDuty, clamped))
            {
                RaisePropertyChanged(nameof(MaxDutyPercent));
                RaisePropertyChanged(nameof(MaxDutyValue));
                RaisePropertyChanged(nameof(MaxDutyLimit));
                if (_minDuty > clamped)
                {
                    MinDuty = clamped;
                }

                if (_manualDuty > clamped)
                {
                    ManualDuty = clamped;
                }

                if (_guardDuty > clamped)
                {
                    GuardDuty = clamped;
                }

                RaisePropertyChanged(nameof(ManualDutyPercent));
                RaisePropertyChanged(nameof(ManualDutyValue));
                RaisePropertyChanged(nameof(GuardDutyPercent));
                RaisePropertyChanged(nameof(GuardDutyValue));
                RaisePropertyChanged(nameof(MinDutyPercent));
            }
        }
    }

    public int MaxDutyPercent
    {
        get => DutyPercent.ToPercent(_maxDuty, _modelMaxDuty);
        set
        {
            if (value == DutyPercent.ToPercent(_maxDuty, _modelMaxDuty))
            {
                return;
            }

            MaxDuty = DutyPercent.ToDuty(value, _modelMaxDuty);
        }
    }

    public int ModelMaxDuty
    {
        get => _modelMaxDuty;
        set
        {
            if (SetProperty(ref _modelMaxDuty, value))
            {
                RaisePropertyChanged(nameof(MaxDutyLimit));
                RaisePropertyChanged(nameof(MaxDutyPercent));
                RaisePropertyChanged(nameof(MinDutyPercent));
                RaisePropertyChanged(nameof(ManualDutyPercent));
                RaisePropertyChanged(nameof(GuardDutyPercent));
                RaisePropertyChanged(nameof(FanStopStartDutyPercent));
            }
        }
    }

    public int MaxDutyLimit => DutyPercent.Ceiling(_modelMaxDuty);

    public int MaxDutyPercentLimit => DutyPercent.Maximum;

    public string MinDutyValue => DutyPercent.ToPercent(_minDuty, _modelMaxDuty) + " %";

    public string MaxDutyValue => DutyPercent.ToPercent(_maxDuty, _modelMaxDuty) + " %";

    public int GuardTemp
    {
        get => _guardTemp;
        set
        {
            if (SetProperty(ref _guardTemp, Math.Clamp(value, 70, 95)))
            {
                RaisePropertyChanged(nameof(GuardTempValue));
            }
        }
    }

    public string GuardTempValue => _guardTemp + " °C";

    public int Hysteresis
    {
        get => _hysteresis;
        set
        {
            if (SetProperty(ref _hysteresis, Math.Clamp(value, 0, 10)))
            {
                RaisePropertyChanged(nameof(HysteresisValue));
            }
        }
    }

    public string HysteresisValue => _hysteresis + " °C";

    public int RewriteInterval
    {
        get => _rewriteInterval;
        set
        {
            if (SetProperty(ref _rewriteInterval, Math.Clamp(value, 50, 2000)))
            {
                RaisePropertyChanged(nameof(RewriteIntervalValue));
            }
        }
    }

    public string RewriteIntervalValue => L.F("{0} мс", "{0} ms", _rewriteInterval);

    public int TempPoll
    {
        get => _tempPoll;
        set
        {
            if (SetProperty(ref _tempPoll, Math.Clamp(value, EngineProfile.TempPollMin, EngineProfile.TempPollMax)))
            {
                RaisePropertyChanged(nameof(TempPollValue));
            }
        }
    }

    public string TempPollValue => L.F("{0} мс", "{0} ms", _tempPoll);

    public int RpmPoll
    {
        get => _rpmPoll;
        set
        {
            if (SetProperty(ref _rpmPoll, Math.Clamp(value, EngineProfile.RpmPollMin, EngineProfile.RpmPollMax)))
            {
                RaisePropertyChanged(nameof(RpmPollValue));
            }
        }
    }

    public string RpmPollValue => L.F("{0} мс", "{0} ms", _rpmPoll);

    public int SlewLimit
    {
        get => _slewLimit;
        set
        {
            if (SetProperty(ref _slewLimit, Math.Clamp(value, 0, 255)))
            {
                RaisePropertyChanged(nameof(SlewLimitValue));
            }
        }
    }

    public string SlewLimitValue => _slewLimit == 0 ? L.T("без ограничения", "unlimited") : L.F("{0} /с", "{0} /s", _slewLimit);

    public int Smoothing
    {
        get => _smoothing;
        set
        {
            if (SetProperty(ref _smoothing, Math.Clamp(value, 0, 10)))
            {
                RaisePropertyChanged(nameof(SmoothingValue));
            }
        }
    }

    public string SmoothingValue => _smoothing == 0 ? L.T("выключено", "off") : L.F("{0} отсч.", "{0} samples", _smoothing);

    public bool FanStopEnabled
    {
        get => _fanStopEnabled;
        set => SetProperty(ref _fanStopEnabled, value);
    }

    public int FanStopTempC
    {
        get => _fanStopTempC;
        set => SetProperty(ref _fanStopTempC, Math.Clamp(value, 30, 70));
    }

    public int FanStopHystC
    {
        get => _fanStopHystC;
        set => SetProperty(ref _fanStopHystC, Math.Clamp(value, EngineProfile.FanStopHystMin, EngineProfile.FanStopHystMax));
    }

    public int FanStopStartDuty
    {
        get => _fanStopStartDuty;
        set
        {
            if (SetProperty(ref _fanStopStartDuty, Math.Clamp(value, 20, 60)))
            {
                RaisePropertyChanged(nameof(FanStopStartDutyPercent));
            }
        }
    }

    public int FanStopStartDutyPercent
    {
        get => DutyPercent.ToPercent(_fanStopStartDuty, _modelMaxDuty);
        set
        {
            if (value == DutyPercent.ToPercent(_fanStopStartDuty, _modelMaxDuty))
            {
                return;
            }

            FanStopStartDuty = DutyPercent.ToDuty(value, _modelMaxDuty);
        }
    }

    public int OnGuardIndex
    {
        get => _onGuardIndex;
        set
        {
            if (SetProperty(ref _onGuardIndex, value))
            {
                RaisePropertyChanged(nameof(IsFixedGuard));
            }
        }
    }

    public bool IsFixedGuard => _onGuardIndex == 1;

    public int OnClientExitIndex
    {
        get => _onClientExitIndex;
        set => SetProperty(ref _onClientExitIndex, value);
    }

    public int PriorityIndex
    {
        get => _priorityIndex;
        set => SetProperty(ref _priorityIndex, value);
    }

    public ObservableCollection<EditablePoint> Points
    {
        get => _points;
        private set
        {
            if (_points != null)
            {
                _points.CollectionChanged -= OnPointsChanged;
            }

            _points = value;
            _points.CollectionChanged += OnPointsChanged;
            RaisePropertyChanged();
            RaisePropertyChanged(nameof(PointCountText));
        }
    }

    public string PointCountText => L.F("{0} " + PointWord(_points.Count), "{0} points", _points.Count);

    static string PointWord(int count)
    {
        int mod100 = count % 100;
        int mod10 = count % 10;
        if (mod100 >= 11 && mod100 <= 14)
        {
            return "точек";
        }

        if (mod10 == 1)
        {
            return "точка";
        }

        return mod10 >= 2 && mod10 <= 4 ? "точки" : "точек";
    }

    void OnPointsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        RaisePropertyChanged(nameof(PointCountText));
    }

    public void Load(EngineProfile profile, int modelMaxDuty)
    {
        ModelMaxDuty = modelMaxDuty;
        Name = profile.Name;
        ModeIndex = string.Equals(profile.Mode, "manual", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        MinDuty = profile.MinDuty;
        MaxDuty = Math.Min(profile.MaxDuty, DutyPercent.Ceiling(modelMaxDuty));
        ManualDuty = profile.ManualDuty;
        GuardDuty = profile.GuardDuty;
        GuardTemp = profile.GuardTemp;
        Hysteresis = profile.HysteresisC;
        FanStopEnabled = profile.FanStop?.Enabled == true;
        FanStopTempC = profile.FanStop?.TempC ?? 55;
        FanStopHystC = profile.FanStop?.HystC ?? EngineProfile.FanStopHystDefault;
        FanStopStartDuty = profile.FanStop?.StartDuty ?? 30;
        RewriteInterval = profile.RewriteIntervalMs;
        TempPoll = profile.TempPollMs;
        RpmPoll = profile.RpmPollMs;
        SlewLimit = profile.SlewLimitPerSec;
        Smoothing = profile.TempSmoothingSamples;
        OnGuardIndex = string.Equals(profile.OnGuard, "fixed", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        OnClientExitIndex = string.Equals(profile.OnClientExit, "auto", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        PriorityIndex = (profile.ThreadPriority ?? string.Empty).ToLowerInvariant() switch
        {
            "abovenormal" => 1,
            "high" => 2,
            _ => 0,
        };

        ObservableCollection<EditablePoint> points = new();
        foreach (CurvePoint point in profile.Curve)
        {
            points.Add(new EditablePoint(point.TemperatureC, Math.Clamp(point.DutyFraction, 0, 1)));
        }

        Points = points;
    }

    public EngineProfile ToProfile()
    {
        List<CurvePoint> curve = _points
            .OrderBy(point => point.Temperature)
            .Select(point => new CurvePoint(Math.Clamp(point.Temperature, 0, 100), Math.Round(Math.Clamp(point.Fraction, 0, 1), 3)))
            .ToList();
        if (curve.Count < 2)
        {
            curve = FanCurves.Quiet();
        }

        return new EngineProfile
        {
            Name = string.IsNullOrWhiteSpace(Name) ? L.T("Профиль", "Profile") : Name.Trim(),
            Mode = _modeIndex == 1 ? "manual" : "curve",
            ManualDuty = Math.Clamp(_manualDuty, 18, Math.Max(18, _maxDuty)),
            GuardDuty = Math.Clamp(_guardDuty, 18, Math.Max(18, _maxDuty)),
            Curve = curve,
            MinDuty = Math.Clamp(_minDuty, 18, MaxDutyLimit),
            MaxDuty = Math.Clamp(_maxDuty, 18, MaxDutyLimit),
            GuardTemp = _guardTemp,
            HysteresisC = _hysteresis,
            RewriteIntervalMs = _rewriteInterval,
            TempPollMs = _tempPoll,
            RpmPollMs = _rpmPoll,
            SlewLimitPerSec = _slewLimit,
            TempSmoothingSamples = _smoothing,
            OnGuard = _onGuardIndex == 1 ? "fixed" : "auto",
            OnClientExit = _onClientExitIndex == 1 ? "auto" : "continue",
            ThreadPriority = _priorityIndex switch
            {
                1 => "aboveNormal",
                2 => "high",
                _ => "normal",
            },
            FanStop = new()
            {
                Enabled = _fanStopEnabled,
                TempC = Math.Clamp(_fanStopTempC, 30, 70),
                HystC = Math.Clamp(_fanStopHystC, EngineProfile.FanStopHystMin, EngineProfile.FanStopHystMax),
                StartDuty = Math.Clamp(_fanStopStartDuty, 20, 60),
            },
        };
    }
}
