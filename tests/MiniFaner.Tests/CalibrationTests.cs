using System.Diagnostics;
using MiniFaner.Core.Calibration;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Logging;

namespace MiniFaner.Tests;

public sealed class CalibrationTests
{
    [Fact]
    public void RunnerFindsLiveRegisterMetricAndLimit()
    {
        FakeFanHardware hardware = new()
        {
            DutyMetric = duty => 887 + duty * 19,
        };

        CalibrationOptions options = new()
        {
            HoldMs = 240,
            ProbeHoldMs = 150,
            WriteIntervalMs = 40,
            AbortTemp = 90,
        };

        MachineIdentity identity = new()
        {
            SystemProductName = "FIREBAT AM02",
            SystemManufacturer = "Firebat Computer",
            BaseBoardProduct = "ACB19D-P12-CH-F",
            BiosVersion = "1.05",
        };

        List<string> stages = new();
        CalibrationRunner runner = new(hardware, NullLog.Instance);
        CalibrationResult result = runner.Run(identity, 0x55, 0x70, options, progress => stages.Add(progress.Stage), CancellationToken.None);

        Assert.True(result.Success, result.Error + Environment.NewLine + result.Report);
        Assert.Equal(0x1805, result.DutyRegister);
        Assert.Equal(0x0470, result.TempRegister);
        Assert.Equal(MetricKind.Be298, result.ChosenMetric);
        Assert.Equal(9, result.Samples.Count);
        Assert.NotNull(result.Model);
        Assert.Equal("cal-firebat-am02", result.ModelId);
        Assert.Equal(180, result.Model!.MaxDuty);
        Assert.Equal(0x1805, result.Model.DutyReg);
        Assert.Equal(ModelRegisters.NoRegister, result.Model.CapReg);
        Assert.Equal(0, result.Model.CapValue);
        Assert.All(hardware.Writes, write => Assert.True(write.Address == 0x1805 || (write.Address == ModelRegisters.LevelPrimary && write.Value == 6), "запись в 0x" + write.Address.ToString("X4") + "=" + write.Value));
        Assert.Equal(RpmKind.RegBe, result.Model.Rpm.ResolvedKind);
        Assert.Equal(0x0298, result.Model.Rpm.HiAddr);
        Assert.Equal(0x0299, result.Model.Rpm.LoAddr);
        Assert.Contains(200, result.Model.KnownUnsafe);
        Assert.Contains(220, result.Model.KnownUnsafe);
        Assert.Contains(255, result.Model.KnownUnsafe);
        Assert.Equal(9, result.Model.DutyMap.Count);
        Assert.Equal(1, result.Model.Rpm.Divisor);
        Assert.True(ModelCatalog.Validate(result.Model, out string validation), validation);
        Assert.Equal(73, hardware.LastDuty);
        Assert.Contains("калибровка", result.Report, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Спирмена", result.Report);
        Assert.Contains("sweep", stages);
        Assert.Contains("analyze", stages);
        Assert.Contains("done", stages);
    }

    [Fact]
    public void RunnerAbortsInsideHoldWhenTemperatureRises()
    {
        FakeFanHardware hardware = new();
        hardware.DutyMetric = duty =>
        {
            if (duty >= 80)
            {
                hardware.Temp = 92;
            }

            return 1000 + duty;
        };

        CalibrationOptions options = new()
        {
            HoldMs = 400,
            ProbeHoldMs = 150,
            WriteIntervalMs = 40,
            AbortTemp = 90,
            Duties = new[] { 20, 40, 60, 80, 100, 120 },
        };

        CalibrationRunner runner = new(hardware, NullLog.Instance);
        CalibrationResult result = runner.Run(new MachineIdentity { SystemProductName = "AM02" }, 0x55, 0x70, options, null, CancellationToken.None);
        Assert.False(result.Success);
        Assert.False(result.Cancelled);
        Assert.Contains("температура", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ModelValidationRejectsUnsafeRegisters()
    {
        MachineModel model = ModelCatalog.CreateAm02();
        Assert.True(ModelCatalog.Validate(model, out string valid), valid);

        MachineModel badTemp = ModelCatalog.CreateAm02();
        badTemp.TempReg = 0x2000;
        Assert.False(ModelCatalog.Validate(badTemp, out string tempError));
        Assert.Contains("температуры", tempError);

        MachineModel badDuty = ModelCatalog.CreateAm02();
        badDuty.DutyReg = 0x0471;
        Assert.False(ModelCatalog.Validate(badDuty, out string dutyError));
        Assert.Contains("скорости", dutyError);

        MachineModel badRpm = ModelCatalog.CreateAm02();
        badRpm.Rpm.HiAddr = 0x0500;
        badRpm.Rpm.LoAddr = 0x0500;
        Assert.False(ModelCatalog.Validate(badRpm, out string rpmError));
        Assert.Contains("оборотов", rpmError);
    }

    [Fact]
    public void RunnerFailsWithoutEcConnection()
    {
        FakeFanHardware hardware = new() { IsOpen = false };
        CalibrationRunner runner = new(hardware, NullLog.Instance);
        CalibrationResult result = runner.Run(new MachineIdentity(), 0x55, 0x70, new CalibrationOptions(), null, CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains("нет связи", result.Error);
    }

    [Fact]
    public void RunnerCancelsByToken()
    {
        FakeFanHardware hardware = new();
        CalibrationOptions options = new()
        {
            HoldMs = 300,
            WriteIntervalMs = 50,
            ProbeHoldMs = 150,
        };

        using CancellationTokenSource cts = new();
        cts.CancelAfter(200);
        CalibrationRunner runner = new(hardware, NullLog.Instance);
        CalibrationResult result = runner.Run(new MachineIdentity { SystemProductName = "AM02" }, 0x55, 0x70, options, null, cts.Token);
        Assert.True(result.Cancelled);
        Assert.False(result.Success);
    }

    [Fact]
    public void RunnerWithoutRpmUsesSafeLimitAndRestoresBaseline()
    {
        FakeFanHardware hardware = new()
        {
            DutyMetric = _ => 0,
        };

        CalibrationOptions options = new()
        {
            HoldMs = 200,
            ProbeHoldMs = 120,
            WriteIntervalMs = 40,
            AbortTemp = 90,
        };

        CalibrationRunner runner = new(hardware, NullLog.Instance);
        CalibrationResult result = runner.Run(new MachineIdentity { SystemProductName = "M5 Plus" }, 0x55, 0x70, options, null, CancellationToken.None);

        Assert.True(result.Success, result.Error + Environment.NewLine + result.Report);
        Assert.Equal(MetricKind.None, result.ChosenMetric);
        Assert.NotNull(result.Model);
        Assert.Equal(RpmKind.RegBe, result.Model!.Rpm.ResolvedKind);
        Assert.Equal(0x0298, result.Model.Rpm.HiAddr);
        Assert.Equal(0x0299, result.Model.Rpm.LoAddr);
        Assert.Equal(1, result.Model.Rpm.Divisor);
        Assert.Equal(0x1805, result.Model.DutyReg);
        Assert.Equal(ModelRegisters.NoRegister, result.Model.CapReg);
        Assert.Equal(0, result.Model.CapValue);
        Assert.Equal(180, result.Model.MaxDuty);
        Assert.True(result.Model.MaxDuty >= 120);
        Assert.NotEqual(20, result.Model.MaxDuty);
        Assert.Equal(73, hardware.LastDuty);
        Assert.Contains("безопасный предел", result.Report);
        Assert.Contains("слухов", result.Report, StringComparison.OrdinalIgnoreCase);
        Assert.True(ModelCatalog.Validate(result.Model, out string validation), validation);
    }

    [Fact]
    public void RunnerRejectsNoisyMetricByRankCorrelation()
    {
        FakeFanHardware hardware = new()
        {
            DutyMetric = duty => duty switch
            {
                20 => 500,
                40 => 1500,
                60 => 800,
                80 => 1600,
                100 => 900,
                120 => 1700,
                140 => 1000,
                160 => 1800,
                180 => 1100,
                _ => 2000,
            },
        };

        CalibrationOptions options = new()
        {
            HoldMs = 200,
            ProbeHoldMs = 120,
            WriteIntervalMs = 40,
            AbortTemp = 90,
        };

        CalibrationRunner runner = new(hardware, NullLog.Instance);
        CalibrationResult result = runner.Run(new MachineIdentity { SystemProductName = "AM02" }, 0x55, 0x70, options, null, CancellationToken.None);

        Assert.True(result.Success, result.Error + Environment.NewLine + result.Report);
        Assert.Equal(MetricKind.None, result.ChosenMetric);
        Assert.NotNull(result.Model);
        Assert.Equal(180, result.Model!.MaxDuty);
        Assert.Equal(RpmKind.RegBe, result.Model.Rpm.ResolvedKind);
        Assert.Equal(0x0298, result.Model.Rpm.HiAddr);
        Assert.Equal(73, hardware.LastDuty);
        Assert.Contains("Спирмена", result.Report);
        Assert.Contains("не выбрана", result.Report);
        Assert.True(ModelCatalog.Validate(result.Model, out string validation), validation);
    }

    [Fact]
    public void RunnerAcceptsCleanLinearMetric()
    {
        FakeFanHardware hardware = new()
        {
            DutyMetric = duty => 200 + (duty <= 200 ? duty * 20 : 4200 - (duty - 200) * 35),
        };

        CalibrationOptions options = new()
        {
            HoldMs = 200,
            ProbeHoldMs = 120,
            WriteIntervalMs = 40,
            AbortTemp = 90,
        };

        CalibrationRunner runner = new(hardware, NullLog.Instance);
        CalibrationResult result = runner.Run(new MachineIdentity { SystemProductName = "AM02" }, 0x55, 0x70, options, null, CancellationToken.None);

        Assert.True(result.Success, result.Error + Environment.NewLine + result.Report);
        Assert.Equal(MetricKind.Be298, result.ChosenMetric);
        Assert.NotNull(result.Model);
        Assert.Equal(0x0298, result.Model!.Rpm.HiAddr);
        Assert.Equal(0x0299, result.Model.Rpm.LoAddr);
        Assert.Equal(RpmKind.RegBe, result.Model.Rpm.ResolvedKind);
        Assert.Equal(180, result.Model.MaxDuty);
        Assert.Equal(73, hardware.LastDuty);
        Assert.Contains("Спирмена", result.Report);
        Assert.True(ModelCatalog.Validate(result.Model, out string validation), validation);
    }

    [Fact]
    public void RunnerMapsTachometerCounterToModel()
    {
        CounterFanHardware hardware = new();

        CalibrationOptions options = new()
        {
            HoldMs = 200,
            ProbeHoldMs = 120,
            WriteIntervalMs = 40,
            AbortTemp = 90,
        };

        CalibrationRunner runner = new(hardware, NullLog.Instance);
        CalibrationResult result = runner.Run(new MachineIdentity { SystemProductName = "M5 Plus" }, 0x55, 0x70, options, null, CancellationToken.None);

        Assert.True(result.Success, result.Error + Environment.NewLine + result.Report);
        Assert.Equal(MetricKind.Be181ECounter, result.ChosenMetric);
        Assert.NotNull(result.Model);
        Assert.Equal(RpmKind.Counter, result.Model!.Rpm.ResolvedKind);
        Assert.Equal(MetricKinds.TachCounterDivisor, result.Model.Rpm.Divisor);
        Assert.Equal(0x181F, result.Model.Rpm.HiAddr);
        Assert.Equal(0x181E, result.Model.Rpm.LoAddr);
        Assert.Equal(180, result.Model.MaxDuty);
        Assert.Equal(1914, result.Model.Rpm.Decode(0x04, 0x68));
        Assert.Equal(73, hardware.LastDuty);
        Assert.Contains("counter", result.Report, StringComparison.OrdinalIgnoreCase);
        Assert.True(ModelCatalog.Validate(result.Model, out string validation), validation);
    }

    [Fact]
    public void RunnerAbortStopsWritesAndRestoresBaseline()
    {
        FakeFanHardware hardware = new()
        {
            DutyMetric = duty => 900 + duty * 12,
        };

        CalibrationOptions options = new()
        {
            HoldMs = 5000,
            ProbeHoldMs = 150,
            WriteIntervalMs = 100,
            AbortTemp = 90,
        };

        CalibrationRunner runner = new(hardware, NullLog.Instance);
        CalibrationResult? result = null;
        Thread thread = new(() => result = runner.Run(new MachineIdentity { SystemProductName = "AM02" }, 0x55, 0x70, options, null, CancellationToken.None));
        thread.Start();

        Assert.True(SpinWait.SpinUntil(() => hardware.Writes.Count >= 4, 8000));
        int abortedAt = hardware.Writes.Count;
        runner.Abort();
        Assert.True(thread.Join(8000));
        Assert.NotNull(result);
        Assert.True(result!.Cancelled);
        Assert.False(result.Success);
        Assert.Equal("остановлено", result.Error);
        Assert.Equal(73, hardware.LastDuty);

        List<(int Address, int Value)> after = hardware.Writes.Skip(abortedAt).ToList();
        Assert.True(after.Count <= 5, "после остановки записей: " + after.Count);
        Assert.All(after.Skip(1), write => Assert.True(write == (0x1805, 73) || write == (ModelRegisters.LevelPrimary, 6), "запись 0x" + write.Address.ToString("X4") + "=" + write.Value));
    }

    [Fact]
    public void RunnerUsesFixedDutyRegisterAndNeverWritesShadowOrCap()
    {
        VolatileDutyHardware hardware = new();
        CalibrationOptions options = new()
        {
            HoldMs = 240,
            ProbeHoldMs = 150,
            WriteIntervalMs = 40,
            AbortTemp = 90,
            Duties = new[] { 20, 40, 60, 80, 100, 120 },
            DutyRegisters = new[] { 0x1807 },
        };

        CalibrationRunner runner = new(hardware, NullLog.Instance);
        CalibrationResult result = runner.Run(new MachineIdentity { SystemProductName = "M5 PLUS", BaseBoardProduct = "GMKtec" }, 0x55, 0x70, options, null, CancellationToken.None);

        Assert.True(result.Success, result.Error + Environment.NewLine + result.Report);
        Assert.Equal(0x1805, result.DutyRegister);
        Assert.Equal(0x1805, result.Model!.DutyReg);
        Assert.Contains("живой регистр скорости", result.Report);
        Assert.Contains("фиксированный", result.Report);
        Assert.Equal(73, hardware.LastDuty);
        Assert.All(hardware.Writes, write => Assert.True(write.Address == 0x1805 || write.Address == ModelRegisters.LevelPrimary, "запись в 0x" + write.Address.ToString("X4")));
        Assert.Contains(hardware.Writes, write => write.Address == ModelRegisters.LevelPrimary && write.Value == 6);
        Assert.DoesNotContain(hardware.Writes, write => write.Address == ModelRegisters.LevelPrimary && write.Value != 6);
        Assert.DoesNotContain(hardware.Writes, write => write.Address == 0x1807 || write.Address == 0x1801);
        int firstDuty = hardware.Writes.FindIndex(write => write.Address == 0x1805);
        Assert.True(firstDuty > 0, "первая запись скважности без уровня");
        Assert.Equal((ModelRegisters.LevelPrimary, 6), hardware.Writes[firstDuty - 1]);
    }

    [Fact]
    public void RunnerStoresLevelRegisterInModelByIdentity()
    {
        CalibrationOptions options = new()
        {
            HoldMs = 200,
            ProbeHoldMs = 120,
            WriteIntervalMs = 40,
            AbortTemp = 90,
            Duties = new[] { 20, 40, 60, 80, 100, 120 },
        };

        FakeFanHardware m5Hardware = new()
        {
            DutyMetric = duty => 200 + (duty <= 200 ? duty * 20 : 4200 - (duty - 200) * 35),
        };
        CalibrationRunner m5Runner = new(m5Hardware, NullLog.Instance);
        CalibrationResult m5 = m5Runner.Run(new MachineIdentity { SystemProductName = "M5 PLUS", BaseBoardProduct = "GMKtec" }, 0x55, 0x70, options, null, CancellationToken.None);

        Assert.True(m5.Success, m5.Error + Environment.NewLine + m5.Report);
        Assert.NotNull(m5.Model);
        Assert.Equal(ModelRegisters.LevelPrimary, m5.Model!.LevelReg);
        Assert.Equal(6, m5.Model.LevelValue);
        Assert.True(ModelCatalog.Validate(m5.Model, out string m5Validation), m5Validation);

        FakeFanHardware am02Hardware = new()
        {
            DutyMetric = duty => 200 + (duty <= 200 ? duty * 20 : 4200 - (duty - 200) * 35),
        };
        CalibrationRunner am02Runner = new(am02Hardware, NullLog.Instance);
        CalibrationResult am02 = am02Runner.Run(new MachineIdentity { SystemProductName = "FIREBAT AM02", BaseBoardProduct = "ACB19D-P12-CH-F" }, 0x55, 0x70, options, null, CancellationToken.None);

        Assert.True(am02.Success, am02.Error + Environment.NewLine + am02.Report);
        Assert.NotNull(am02.Model);
        Assert.Equal(ModelRegisters.LevelPrimary, am02.Model!.LevelReg);
        Assert.Equal(6, am02.Model.LevelValue);
        Assert.True(ModelCatalog.Validate(am02.Model, out string am02Validation), am02Validation);
        Assert.Contains(am02Hardware.Writes, write => write.Address == ModelRegisters.LevelPrimary && write.Value == 6);
    }

    sealed class VolatileDutyHardware : IFanHardware
    {
        const int FirmwareDuty = 73;
        const int RevertMs = 600;
        readonly object _sync = new();
        readonly Dictionary<int, int> _registers = new();
        readonly List<(int Address, int Value)> _writes = new();
        readonly Stopwatch _sinceLiveWrite = Stopwatch.StartNew();

        public VolatileDutyHardware()
        {
            _registers[0x0470] = 50;
            _registers[0x0070] = 49;
            _registers[0x1801] = 200;
            _registers[0x1805] = FirmwareDuty;
            _registers[0x1807] = 0;
        }

        public bool IsOpen => true;

        public int LastDuty
        {
            get
            {
                lock (_sync)
                {
                    return _registers.TryGetValue(0x1805, out int value) ? value : -1;
                }
            }
        }

        public List<(int Address, int Value)> Writes
        {
            get
            {
                lock (_sync)
                {
                    return new List<(int Address, int Value)>(_writes);
                }
            }
        }

        int LiveDuty()
        {
            if (_sinceLiveWrite.ElapsedMilliseconds > RevertMs)
            {
                _registers[0x1805] = FirmwareDuty;
            }

            return _registers[0x1805];
        }

        static int RpmFor(int duty)
        {
            return duty <= 0 ? 0 : 400 + duty * 25;
        }

        public int ReadRegister(int address)
        {
            lock (_sync)
            {
                if (address == 0x1805)
                {
                    return LiveDuty();
                }

                if (address == 0x0298)
                {
                    return (RpmFor(LiveDuty()) >> 8) & 0xFF;
                }

                if (address == 0x0299)
                {
                    return RpmFor(LiveDuty()) & 0xFF;
                }

                if (address == 0x181E || address == 0x181F)
                {
                    int raw = 32000000 / Math.Max(1, RpmFor(LiveDuty()));
                    return address == 0x181F ? (raw >> 8) & 0xFF : raw & 0xFF;
                }

                return _registers.TryGetValue(address, out int value) ? value : 0;
            }
        }

        public bool WriteRegister(int address, int value)
        {
            lock (_sync)
            {
                _writes.Add((address, value));
                _registers[address] = value;
                if (address == 0x1805)
                {
                    _sinceLiveWrite.Restart();
                }

                return true;
            }
        }
    }

    sealed class CounterFanHardware : IFanHardware
    {
        readonly object _sync = new();
        readonly Dictionary<int, int> _registers = new();
        readonly List<(int Address, int Value)> _writes = new();

        public CounterFanHardware()
        {
            _registers[0x0470] = 50;
            _registers[0x0070] = 49;
            _registers[0x1801] = 200;
            _registers[0x1805] = 73;
            _registers[0x1807] = 0;
        }

        public bool IsOpen => true;

        public int LastDuty
        {
            get
            {
                lock (_sync)
                {
                    return _registers.TryGetValue(0x1805, out int value) ? value : -1;
                }
            }
        }

        public List<(int Address, int Value)> Writes
        {
            get
            {
                lock (_sync)
                {
                    return new List<(int Address, int Value)>(_writes);
                }
            }
        }

        public int ReadRegister(int address)
        {
            lock (_sync)
            {
                if (address == 0x181E || address == 0x181F)
                {
                    int duty = _registers.TryGetValue(0x1805, out int current) ? current : 73;
                    int raw = RawFor(duty);
                    return address == 0x181F ? (raw >> 8) & 0xFF : raw & 0xFF;
                }

                return _registers.TryGetValue(address, out int value) ? value : 0;
            }
        }

        public bool WriteRegister(int address, int value)
        {
            lock (_sync)
            {
                if (address == 0x1807)
                {
                    return true;
                }

                _registers[address] = value;
                _writes.Add((address, value));
                return true;
            }
        }

        static int RawFor(int duty)
        {
            int rpm = duty <= 200 ? 600 + duty * 18 : Math.Max(600, 4200 - (duty - 200) * 30);
            return MetricKinds.TachCounterDivisor / rpm;
        }
    }
}
