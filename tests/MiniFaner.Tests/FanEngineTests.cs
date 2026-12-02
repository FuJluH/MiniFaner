using System.Diagnostics;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Logging;

namespace MiniFaner.Tests;

public sealed class FanEngineTests
{
    static MachineModel Am02()
    {
        return ModelCatalog.CreateAm02();
    }

    static EngineProfile Profile()
    {
        EngineProfile profile = EngineProfile.CreateBuiltin("quiet", 180);
        profile.FanStop.Enabled = false;
        profile.RewriteIntervalMs = 50;
        profile.TempPollMs = EngineProfile.TempPollMin;
        profile.RpmPollMs = 250;
        return profile;
    }

    static EngineProfile LinearProfile(int intervalMs, string builtin = "quiet")
    {
        EngineProfile profile = EngineProfile.CreateBuiltin(builtin, 180);
        profile.FanStop.Enabled = false;
        profile.RewriteIntervalMs = intervalMs;
        profile.TempPollMs = EngineProfile.TempPollMin;
        profile.RpmPollMs = 250;
        profile.TempSmoothingSamples = 1;
        profile.HysteresisC = 3;
        profile.SlewLimitPerSec = 20;
        profile.Curve = new List<CurvePoint> { new(0, 0.1), new(100, 0.9) };
        return profile;
    }

    static bool WaitUntil(Func<bool> predicate, int timeoutMs = 4000)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            if (predicate())
            {
                return true;
            }

            Thread.Sleep(20);
        }

        return predicate();
    }

    [Fact]
    public void EngineWritesQuietDutyAtIdleTemperature()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => engine.State.Ready && engine.State.Temp == 50));
            Assert.InRange(hardware.LastDuty, 18, 30);
            Assert.Equal(2000, engine.State.Rpm);
            Assert.Equal("Тихий", engine.State.Profile);
            Assert.Equal(0x1805, engine.Model.DutyReg);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void ManualDutyIsWrittenAndClampedToModel()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(300);
            Assert.Equal(180, engine.ManualDuty);
            Assert.True(WaitUntil(() => hardware.LastDuty == 180));
            Assert.Equal(FanMode.Manual, engine.Mode);

            engine.SetManualDuty(10);
            Assert.True(WaitUntil(() => hardware.LastDuty == 18));
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void GuardReleasesControlAndRestoresManualDuty()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(100);
            Assert.True(WaitUntil(() => hardware.LastDuty == 100));

            hardware.Temp = 90;
            Assert.True(WaitUntil(() => engine.Guarded && engine.Mode == FanMode.Auto));
            Assert.True(WaitUntil(() => engine.State.Reason == "guard"));
            Thread.Sleep(200);
            Assert.Equal(180, hardware.LastDuty);

            hardware.Temp = 80;
            Assert.True(WaitUntil(() => !engine.Guarded && engine.Mode == FanMode.Manual));
            Assert.True(WaitUntil(() => hardware.LastDuty == 100));
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void HardReleaseTriggersAtNinetyFiveDegrees()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(60);
            Assert.True(WaitUntil(() => hardware.LastDuty == 60));

            hardware.Temp = 96;
            Assert.True(WaitUntil(() => engine.Guarded && engine.Mode == FanMode.Auto));
            Assert.True(WaitUntil(() => engine.State.Reason == "hard_release"));
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void FixedGuardStillReleasesAtNinetyFiveDegrees()
    {
        FakeFanHardware hardware = new();
        EngineProfile profile = Profile();
        profile.OnGuard = "fixed";
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, profile);
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(60);
            Assert.True(WaitUntil(() => hardware.LastDuty == 60));

            hardware.Temp = 96;
            Assert.True(WaitUntil(() => engine.Guarded && engine.Mode == FanMode.Auto));
            Assert.True(WaitUntil(() => engine.State.Reason == "hard_release"));
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void InvalidTemperatureReleasesControl()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(60);
            Assert.True(WaitUntil(() => hardware.LastDuty == 60));

            hardware.Temp = 0;
            Assert.True(WaitUntil(() => engine.State.Reason == "temp_fault" && engine.Mode == FanMode.Manual));
            int writes = hardware.Writes.Count;
            Thread.Sleep(300);
            Assert.True(hardware.Writes.Skip(writes).All(write => write.Address != 0x1805 || write.Value == 180), "записана не безопасная скорость");
            Assert.Equal(180, hardware.LastDuty);
            Assert.Equal(FanMode.Manual, engine.Mode);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void SingleBadTemperatureReadKeepsLastDuty()
    {
        FakeFanHardware hardware = new();
        EngineProfile profile = Profile();
        profile.TempPollMs = 400;
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, profile);
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(60);
            Assert.True(WaitUntil(() => hardware.LastDuty == 60));

            hardware.Temp = 0;
            Thread.Sleep(150);
            hardware.Temp = 55;
            Assert.True(WaitUntil(() => hardware.LastDuty == 60));
            Assert.Equal(FanMode.Manual, engine.Mode);
            Assert.True(hardware.Writes.Count > 0);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void GuardRejectsModeChangeAndKeepsWritesOff()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(100);
            Assert.True(WaitUntil(() => hardware.LastDuty == 100));

            hardware.Temp = 88;
            Assert.True(WaitUntil(() => engine.Guarded && engine.State.Reason == "guard" && engine.State.Mode == FanMode.Auto));
            int writes = hardware.Writes.Count;
            long iterations = engine.Iterations;

            engine.SetMode(FanMode.Curve);
            Assert.True(engine.Guarded);
            Assert.Equal(FanMode.Auto, engine.Mode);
            Assert.True(WaitUntil(() => engine.Iterations >= iterations + 3));

            Assert.True(engine.Guarded);
            Assert.Equal(FanMode.Auto, engine.Mode);
            Assert.True(WaitUntil(() => engine.State.Mode == FanMode.Auto && engine.State.Reason == "guard"));
            Assert.Equal(writes, hardware.Writes.Count);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void TempFaultWritesTheSafeSpeedOnM5()
    {
        FakeFanHardware hardware = new();
        EngineProfile profile = Profile();
        profile.RewriteIntervalMs = 1000;
        FanEngine engine = new(hardware, M5(), NullLog.Instance, EngineLimits.Default, profile);
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(120);
            Assert.True(WaitUntil(() => hardware.LastDuty == 120 && LastLevelWrite(hardware) == 6));

            hardware.Temp = 0;
            Assert.True(WaitUntil(() => engine.State.Reason == "temp_fault" && hardware.LastDuty == 180));
            Assert.Equal(6, LastLevelWrite(hardware));
            Assert.Equal("safe", engine.HoldMode);
            int writes = hardware.Writes.Count;
            Thread.Sleep(1500);
            Assert.InRange(hardware.Writes.Count - writes, 1, 6);
            Assert.Equal(180, hardware.LastDuty);
            Assert.Equal(6, LastLevelWrite(hardware));
            Assert.Equal(FanMode.Manual, engine.Mode);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void HardGuardHandsOverLevelSixOnM5()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, M5(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(100);
            Assert.True(WaitUntil(() => hardware.LastDuty == 100 && LastLevelWrite(hardware) == 6));

            hardware.Temp = 96;
            Assert.True(WaitUntil(() => engine.Guarded && engine.Mode == FanMode.Auto));
            Assert.True(WaitUntil(() => engine.State.Reason == "hard_release"));
            Assert.True(WaitUntil(() => hardware.LastDuty == 180 && LastLevelWrite(hardware) == 6));
            int writes = hardware.Writes.Count;
            Thread.Sleep(300);
            Assert.Equal(6, LastLevelWrite(hardware));
            Assert.Equal(writes, hardware.Writes.Count);
            Assert.DoesNotContain(hardware.Writes, write => write.Address == ModelRegisters.LevelPrimary && write.Value == 0);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void InvalidTemperatureIsDebouncedBeforeReleasingControl()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(60);
            Assert.True(WaitUntil(() => hardware.LastDuty == 60));

            hardware.Temp = 0;
            Thread.Sleep(40);
            hardware.Temp = 50;
            Thread.Sleep(600);
            Assert.NotEqual("safe", engine.HoldMode);
            Assert.NotEqual("temp_fault", engine.State.Reason);
            Assert.Equal(60, hardware.LastDuty);
            Assert.Equal(FanMode.Manual, engine.State.Mode);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void TempFaultKeepsTheSafeSpeedAndResumesOnRecovery()
    {
        FakeFanHardware hardware = new();
        RecordingLog log = new();
        EngineProfile profile = Profile();
        profile.RewriteIntervalMs = 1000;
        FanEngine engine = new(hardware, Am02(), log, EngineLimits.Default, profile);
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(60);
            Assert.True(WaitUntil(() => hardware.LastDuty == 60));
            Assert.Equal(FanMode.Manual, engine.Mode);

            hardware.Temp = 0;
            Assert.True(WaitUntil(() => engine.State.Reason == "temp_fault"), "temp_fault timeout");
            Assert.True(WaitUntil(() => hardware.LastDuty == 180), "safe speed timeout");
            Assert.Equal(FanMode.Manual, engine.Mode);
            Assert.Equal(FanMode.Manual, engine.State.Mode);
            Assert.Equal("ec_error", engine.LastError);
            Assert.Equal("safe", engine.HoldMode);
            Assert.Equal(1, log.Messages.Count(message => message.Contains("пишется безопасная скорость")));

            int writes = hardware.Writes.Count;
            Thread.Sleep(1500);
            Assert.InRange(hardware.Writes.Count - writes, 1, 6);
            Assert.Equal(180, hardware.LastDuty);
            Assert.Equal(FanMode.Manual, engine.Mode);

            hardware.Temp = 50;
            Assert.True(WaitUntil(() => log.Messages.Any(message => message.Contains("связь с EC восстановлена"))));
            Assert.True(WaitUntil(() => hardware.LastDuty == 60), "target return timeout");
            Assert.Equal(FanMode.Manual, engine.Mode);
            Assert.Equal(FanMode.Manual, engine.State.Mode);
            Assert.Equal(1, log.Messages.Count(message => message.Contains("связь с EC восстановлена")));
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void ModelMinDutyOverridesProfileMinimum()
    {
        FakeFanHardware hardware = new();
        MachineModel model = ModelCatalog.CreateAm02();
        model.MinDuty = 40;
        FanEngine engine = new(hardware, model, NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(18);
            Assert.True(WaitUntil(() => hardware.LastDuty == 40));
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void MissingTachometerReportsNoRpm()
    {
        FakeFanHardware hardware = new();
        MachineModel model = ModelCatalog.CreateM5Plus().Clone();
        model.Rpm = new RpmSpec { Kind = "none" };
        Assert.False(model.HasTachometer);
        FanEngine engine = new(hardware, model, NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => engine.State.Ready && engine.State.Temp == 50));
            engine.SetMode(FanMode.Auto);
            Assert.True(WaitUntil(() => engine.Mode == FanMode.Auto && engine.State.Duty >= 18));
            Assert.Equal(-1, engine.State.Rpm);
            Assert.True(engine.State.Duty >= 18);
            Assert.True(hardware.LastDuty >= 18);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void HysteresisHoldsTargetUntilThreeDegrees()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, LinearProfile(100));
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => engine.LatestCycle is { Target: 90 }));
            Assert.Equal(90, hardware.LastDuty);

            hardware.Temp = 51;
            long iterations = engine.Iterations;
            Assert.True(WaitUntil(() => engine.State.Temp == 51 && engine.Iterations >= iterations + 3));
            Assert.True(engine.LatestCycle is { Target: 90 });

            hardware.Temp = 53;
            Assert.True(WaitUntil(() => engine.LatestCycle is { Target: 94 }));
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void SlewRaisesDutyByTwoUnitsPerCycleAtHundredMilliseconds()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, LinearProfile(100));
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => hardware.LastDuty == 90));

            hardware.Temp = 80;
            Assert.True(WaitUntil(() => engine.LatestCycle is { Target: 133 }));

            int before = hardware.Writes.Count;
            Assert.True(WaitUntil(() => hardware.Writes.Count >= before + 3));

            List<int> values = hardware.Writes.Where(write => write.Address == 0x1805).Select(write => write.Value).ToList();
            int startIndex = values.LastIndexOf(90);
            Assert.True(startIndex >= 0);
            Assert.True(values.Count - startIndex > 2);
            int checkedDeltas = 0;
            for (int i = startIndex + 1; i < values.Count && checkedDeltas < 3; i++)
            {
                Assert.InRange(values[i] - values[i - 1], 1, 2);
                checkedDeltas++;
            }

            Assert.Equal(3, checkedDeltas);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void PerformanceProfileAppliesTargetInstantly()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, LinearProfile(100, "performance"));
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => engine.LatestCycle is { Target: 90, WrittenDuty: 90 }));

            hardware.Temp = 51;
            Assert.True(WaitUntil(() => engine.LatestCycle is { Target: 91, WrittenDuty: 91 }));

            hardware.Temp = 80;
            Assert.True(WaitUntil(() => engine.LatestCycle is { Target: 133, WrittenDuty: 133 }));
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void ManualDutyAppliesInstantly()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, LinearProfile(100));
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => hardware.LastDuty == 90));

            engine.SetManualDuty(150);
            Assert.True(WaitUntil(() => engine.LatestCycle is { Target: 150, WrittenDuty: 150 }, 1500));
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void FixedGuardHoldsMaximumDutyUntilHardRelease()
    {
        FakeFanHardware hardware = new();
        EngineProfile profile = LinearProfile(100);
        profile.OnGuard = "fixed";
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, profile);
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(60);
            Assert.True(WaitUntil(() => hardware.LastDuty == 60));

            hardware.Temp = 88;
            Assert.True(WaitUntil(() => engine.Guarded && hardware.LastDuty == 180));
            Assert.Equal(FanMode.Manual, engine.Mode);
            Assert.True(WaitUntil(() => engine.State.Reason == "guard"));

            int before = hardware.Writes.Count;
            long iterations = engine.Iterations;
            Assert.True(WaitUntil(() => engine.Iterations >= iterations + 4));
            Assert.True(hardware.Writes.Skip(before).All(write => write.Address != 0x1805 || write.Value == 180), "посторонняя запись");
            Assert.Equal(180, hardware.LastDuty);

            engine.SetMode(FanMode.Curve);
            Assert.True(engine.Guarded);
            Assert.Equal(FanMode.Auto, engine.Mode);
            Assert.True(WaitUntil(() => hardware.LastDuty == 180));

            hardware.Temp = 96;
            Assert.True(WaitUntil(() => engine.Mode == FanMode.Auto && engine.State.Reason == "hard_release"));

            hardware.Temp = 80;
            Assert.True(WaitUntil(() => !engine.Guarded && engine.Mode == FanMode.Manual));
            Assert.True(WaitUntil(() => hardware.LastDuty == 60));
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void FixedGuardHoldsConfiguredDuty()
    {
        FakeFanHardware hardware = new();
        EngineProfile profile = LinearProfile(100);
        profile.OnGuard = "fixed";
        profile.GuardDuty = 140;
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, profile);
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(60);
            Assert.True(WaitUntil(() => hardware.LastDuty == 60));

            hardware.Temp = 88;
            Assert.True(WaitUntil(() => engine.Guarded && hardware.LastDuty == 140));
            Assert.Equal(FanMode.Manual, engine.Mode);
            Assert.True(WaitUntil(() => engine.State.Reason == "guard"));
            Assert.Equal(140, engine.ManualDuty);

            hardware.Temp = 80;
            Assert.True(WaitUntil(() => !engine.Guarded && engine.Mode == FanMode.Manual));
            Assert.True(WaitUntil(() => hardware.LastDuty == 60));
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void FixedGuardConfiguredDutyStillReleasesAtNinetyFiveDegrees()
    {
        FakeFanHardware hardware = new();
        EngineProfile profile = LinearProfile(100);
        profile.OnGuard = "fixed";
        profile.GuardDuty = 140;
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, profile);
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(60);
            Assert.True(WaitUntil(() => hardware.LastDuty == 60));

            hardware.Temp = 96;
            Assert.True(WaitUntil(() => engine.Guarded && engine.Mode == FanMode.Auto));
            Assert.True(WaitUntil(() => engine.State.Reason == "hard_release"));
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void ReadbackMismatchIsCountedWhileControlling()
    {
        StaleDutyHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(120);
            Assert.True(WaitUntil(() => hardware.WrittenDuty == 120));
            Assert.True(WaitUntil(() => engine.DutyMismatches >= 1, 5000));
            Assert.True(hardware.DutyReads >= 2);
            Assert.Equal(120, hardware.WrittenDuty);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void RecentCyclesExposeHotLoopSamples()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => engine.RecentCycles.Count >= 5, 8000));

            EngineCycle? latest = engine.LatestCycle;
            Assert.NotNull(latest);
            Assert.Equal("Тихий", latest!.ProfileName);
            Assert.Equal(50, latest.RawTemp);
            Assert.Equal(50.0, latest.SmoothedTemp, 3);
            Assert.InRange(latest.WrittenDuty, 18, 30);
            Assert.Equal(latest.WrittenDuty, latest.Target);
            Assert.False(latest.Guard);
            Assert.True(latest.TimestampMs >= 0);

            IReadOnlyList<EngineCycle> cycles = engine.RecentCycles;
            Assert.True(cycles.Count <= 600);
            for (int i = 1; i < cycles.Count; i++)
            {
                Assert.True(cycles[i].TimestampMs >= cycles[i - 1].TimestampMs);
            }

            int before = hardware.Writes.Count;
            long iterations = engine.Iterations;
            Assert.True(WaitUntil(() => engine.Iterations >= iterations + 4));
            Assert.True(hardware.Writes.Skip(before).All(write => write.Address != 0x1805 || write.Value == latest.WrittenDuty), "посторонняя запись");
            Assert.Equal(engine.LatestCycle!.WrittenDuty, hardware.LastDuty);
        }
        finally
        {
            engine.Dispose();
        }
    }

    static MachineModel M5()
    {
        return ModelCatalog.CreateM5Plus();
    }

    static int LastLevelWrite(FakeFanHardware hardware)
    {
        List<(int Address, int Value)> writes = hardware.Writes;
        for (int index = writes.Count - 1; index >= 0; index--)
        {
            if (writes[index].Address == ModelRegisters.LevelPrimary)
            {
                return writes[index].Value;
            }
        }

        return -1;
    }

    [Fact]
    public void LevelIsWrittenImmediatelyBeforeEveryDutyWriteOnM5()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, M5(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(120);
            Assert.True(WaitUntil(() => hardware.LastDuty == 120));
            engine.SetManualDuty(130);
            Assert.True(WaitUntil(() => hardware.LastDuty == 130));
            engine.SetManualDuty(140);
            Assert.True(WaitUntil(() => hardware.LastDuty == 140));
            Assert.True(WaitUntil(() => hardware.Writes.Count(write => write.Address == 0x1805) >= 3));

            List<(int Address, int Value)> writes = hardware.Writes;
            int dutyWrites = 0;
            for (int index = 0; index < writes.Count; index++)
            {
                if (writes[index].Address != 0x1805)
                {
                    continue;
                }

                dutyWrites++;
                Assert.True(index > 0);
                Assert.Equal(ModelRegisters.LevelPrimary, writes[index - 1].Address);
                int expectedLevel = writes[index].Value > 0 ? 6 : 0;
                Assert.Equal(expectedLevel, writes[index - 1].Value);
            }

            Assert.True(dutyWrites >= 3);
            Assert.Equal(0, engine.LevelWriteFailures);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void StopHandsOverLevelSixOnM5()
    {
        FakeFanHardware hardware = new();
        EngineProfile profile = Profile();
        profile.FanStop = new EngineProfile.FanStopSettings { Enabled = true, TempC = 90, HystC = 3, StartDuty = 30 };
        FanEngine engine = new(hardware, M5(), NullLog.Instance, EngineLimits.Default, profile);
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(100);
            Assert.True(WaitUntil(() => hardware.LastDuty == 100));
            engine.Stop();

            Assert.True(WaitUntil(() => LastLevelWrite(hardware) == 6));
            List<(int Address, int Value)> writes = hardware.Writes;
            int lastLevelIndex = writes.FindLastIndex(write => write.Address == ModelRegisters.LevelPrimary);
            Assert.True(lastLevelIndex >= 0);
            Assert.Equal(6, writes[lastLevelIndex].Value);
            Assert.True(lastLevelIndex + 1 < writes.Count);
            Assert.Equal(0x1805, writes[lastLevelIndex + 1].Address);
            Assert.True(writes[lastLevelIndex + 1].Value > 0);
            Assert.DoesNotContain(writes, write => write.Address == ModelRegisters.LevelPrimary && write.Value == 0);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void SwitchingToAutoKeepsTheHeldSpeedOnM5()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, M5(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(100);
            Assert.True(WaitUntil(() => hardware.LastDuty == 100));

            engine.SetMode(FanMode.Auto);
            Assert.Equal(FanMode.Auto, engine.Mode);
            Thread.Sleep(300);
            Assert.Equal(100, hardware.LastDuty);
            Assert.Equal(6, LastLevelWrite(hardware));
            int mark = hardware.Writes.Count;
            Thread.Sleep(300);
            List<(int Address, int Value)> later = hardware.Writes.Skip(mark).ToList();
            Assert.DoesNotContain(later, write => write.Address == 0x1805);
            Assert.DoesNotContain(hardware.Writes, write => write.Address == ModelRegisters.LevelPrimary && write.Value != 6);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void Am02WritesLevelOnEveryDutyWrite()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(100);
            Assert.True(WaitUntil(() => hardware.LastDuty == 100 && LastLevelWrite(hardware) == 6));

            List<(int Address, int Value)> writes = hardware.Writes;
            for (int index = 0; index < writes.Count; index++)
            {
                if (writes[index].Address != 0x1805)
                {
                    continue;
                }

                Assert.True(index > 0);
                Assert.Equal(ModelRegisters.LevelPrimary, writes[index - 1].Address);
                Assert.Equal(6, writes[index - 1].Value);
            }

            engine.SetMode(FanMode.Auto);
            Thread.Sleep(300);
            Assert.Equal(100, hardware.LastDuty);
            Assert.Equal(6, LastLevelWrite(hardware));
            Assert.Equal(0, engine.LevelWriteFailures);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void LevelWriteFailureEscalatesToControlFailure()
    {
        FakeFanHardware hardware = new() { WriteFailure = address => address == ModelRegisters.LevelPrimary };
        FanEngine engine = new(hardware, M5(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(120);
            Assert.True(WaitUntil(() => engine.LevelWriteFailures >= 3), "попыток " + engine.LevelWriteFailures);
            Assert.True(WaitUntil(() => engine.Mode == FanMode.Auto, 8000), "режим " + engine.Mode);
            Assert.DoesNotContain(hardware.Writes, write => write.Address == 0x1805);
            Assert.True(engine.State.ReadbackDuty >= 0 || hardware.Writes.Count == 0);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void ZeroRpmAtNonZeroDutyIsNotAnError()
    {
        FakeFanHardware hardware = new() { DutyMetric = _ => 0 };
        FanEngine engine = new(hardware, M5(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetManualDuty(120);
            Assert.True(WaitUntil(() => hardware.LastDuty == 120));
            Assert.True(WaitUntil(() => engine.State.Rpm == 0));
            Assert.True(hardware.LastDuty > 0);
            Assert.Null(engine.LastError);
            Assert.False(engine.State.Guard);
        }
        finally
        {
            engine.Dispose();
        }
    }

    sealed class RecordingLog : ILogSink
    {
        readonly object _sync = new();
        readonly List<string> _messages = new();

        public LogLevel Level { get; set; } = LogLevel.Debug;

        public List<string> Messages
        {
            get
            {
                lock (_sync)
                {
                    return new List<string>(_messages);
                }
            }
        }

        public bool IsEnabled(LogLevel level)
        {
            return Level != LogLevel.Off && level <= Level;
        }

        public void Write(LogLevel level, string message)
        {
            lock (_sync)
            {
                _messages.Add(message);
            }
        }

        public void Flush()
        {
        }
    }

    sealed class StaleDutyHardware : IFanHardware
    {
        readonly object _sync = new();
        int _temp = 50;
        int _written = -1;
        int _dutyReads;

        public int Temp
        {
            get
            {
                lock (_sync)
                {
                    return _temp;
                }
            }
            set
            {
                lock (_sync)
                {
                    _temp = value;
                }
            }
        }

        public int WrittenDuty
        {
            get
            {
                lock (_sync)
                {
                    return _written;
                }
            }
        }

        public int DutyReads
        {
            get
            {
                lock (_sync)
                {
                    return _dutyReads;
                }
            }
        }

        public bool IsOpen => true;

        public int ReadRegister(int address)
        {
            lock (_sync)
            {
                if (address == 0x0470)
                {
                    return _temp;
                }

                if (address == 0x1805)
                {
                    _dutyReads++;
                    return 40;
                }

                if (address == 0x0298)
                {
                    return (2000 >> 8) & 0xFF;
                }

                if (address == 0x0299)
                {
                    return 2000 & 0xFF;
                }

                return 0;
            }
        }

        public bool WriteRegister(int address, int value)
        {
            lock (_sync)
            {
                if (address == 0x1805)
                {
                    _written = value;
                }

                return true;
            }
        }
    }
}
