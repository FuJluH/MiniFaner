using System.Diagnostics;
using System.Text.Json;
using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Logging;
using MiniFaner.Core.Transport;

namespace MiniFaner.Tests;

public sealed class FanStopTests
{
    static MachineModel Am02()
    {
        return ModelCatalog.CreateAm02();
    }

    static EngineProfile Profile(int tempC = 55, int hystC = 3, int startDuty = 30)
    {
        EngineProfile profile = EngineProfile.CreateBuiltin("quiet", 180);
        profile.RewriteIntervalMs = 50;
        profile.TempPollMs = EngineProfile.TempPollMin;
        profile.RpmPollMs = 250;
        profile.TempSmoothingSamples = 1;
        profile.HysteresisC = 3;
        profile.SlewLimitPerSec = 20;
        profile.Curve = new List<CurvePoint> { new(0, 0.1), new(100, 0.9) };
        profile.FanStop = new EngineProfile.FanStopSettings
        {
            Enabled = true,
            TempC = tempC,
            HystC = hystC,
            StartDuty = startDuty,
        };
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

    static List<int> DutyWrites(FakeFanHardware hardware, int from)
    {
        List<int> duties = new();
        List<(int Address, int Value)> writes = hardware.Writes;
        for (int index = Math.Max(0, from); index < writes.Count; index++)
        {
            if (writes[index].Address == 0x1805)
            {
                duties.Add(writes[index].Value);
            }
        }

        return duties;
    }

    static List<int> DutyWrites(FakeEc ec, int from, int register)
    {
        List<int> duties = new();
        IReadOnlyList<(int Address, int Value)> writes = ec.Writes;
        for (int index = Math.Max(0, from); index < writes.Count; index++)
        {
            if (writes[index].Address == register)
            {
                duties.Add(writes[index].Value);
            }
        }

        return duties;
    }

    [Fact]
    public void StopDoesNotToggleAroundThreshold()
    {
        FakeFanHardware hardware = new();
        hardware.Temp = 60;
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => hardware.LastDuty > 0));

            hardware.Temp = 52;
            Assert.True(WaitUntil(() => engine.StopActive && hardware.LastDuty == 0));
            long entries = engine.StopEntries;
            Assert.Equal(1L, entries);

            foreach (int temperature in new[] { 53, 52, 54, 53, 52 })
            {
                hardware.Temp = temperature;
                Thread.Sleep(150);
                Assert.True(engine.StopActive);
                Assert.Equal(0, hardware.LastDuty);
            }

            Assert.Equal(1L, engine.StopEntries);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void StopExitHoldsStartDutyThenCurve()
    {
        FakeFanHardware hardware = new();
        hardware.DutyMetric = _ => 0;
        hardware.Temp = 50;
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => engine.StopActive && hardware.LastDuty == 0));

            int from = hardware.Writes.Count;
            hardware.Temp = 55;
            Assert.True(WaitUntil(() => !engine.StopActive && hardware.LastDuty != 0));
            List<int> duties = DutyWrites(hardware, from);
            Assert.NotEmpty(duties);
            int startIndex = duties.FindIndex(value => value != 0);
            Assert.True(startIndex >= 0, "после выхода из стопа нет ненулевых записей");
            Assert.Equal(30, duties[startIndex]);
            Assert.True(engine.StopExitLimit >= 1);

            Thread.Sleep(400);
            Assert.Equal(30, hardware.LastDuty);

            Assert.True(WaitUntil(() => hardware.LastDuty != 30, 4000));
            Assert.True(hardware.LastDuty >= 18);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void FanStopValidationRejectsBadTemperature()
    {
        string root = Path.Combine(Path.GetTempPath(), "minifaner-fanstop-" + Guid.NewGuid().ToString("N"));
        try
        {
            ProfileStore store = new(Path.Combine(root, "store"));
            store.Load(180);
            EngineProfile profile = Profile();
            profile.Name = "Стоп 71";
            profile.FanStop.TempC = 71;
            profile.FanStop.StartDuty = 70;

            List<string> errors = profile.ValidateFanStop();
            Assert.Equal(2, errors.Count);
            Assert.Contains(errors, item => item.Contains("fanStop.tempC=71") && item.Contains("70") && item.Contains("снижение"));
            Assert.Contains(errors, item => item.Contains("fanStop.startDuty=70"));

            profile.Normalize(180);
            Assert.Equal(71, profile.FanStop.TempC);
            Assert.Equal(70, profile.FanStop.StartDuty);

            Assert.False(store.Save(profile, 180, out string saveError));
            Assert.Contains("fanStop.tempC=71", saveError);
            Assert.Contains("fanStop.startDuty=70", saveError);
            Assert.DoesNotContain(store.Profiles, item => item.Name == "Стоп 71");

            string json = JsonSerializer.Serialize(profile, ConfigStore.JsonOptions);
            Assert.Contains("\"fanStop\"", json);
            Assert.Contains("\"tempC\"", json);
            Assert.Contains("\"hystC\"", json);
            Assert.Contains("\"startDuty\"", json);

            Assert.False(store.TryImport(json, 180, out EngineProfile? imported, out string importError));
            Assert.Null(imported);
            Assert.Contains("fanStop.tempC=71", importError);

            string badDirectory = Path.Combine(root, "bad");
            Directory.CreateDirectory(badDirectory);
            File.WriteAllText(Path.Combine(badDirectory, "fanstop.json"), json);
            ProfileStore refused = new(badDirectory);
            refused.Load(180);
            Assert.Contains(refused.Warnings, item => item.Contains("отклонён") && item.Contains("fanStop.tempC=71"));
            Assert.NotEmpty(refused.Profiles);
            Assert.Contains(refused.Profiles, item => item.Name == "Тихий");

            EngineProfile missing = JsonSerializer.Deserialize<EngineProfile>("{\"name\":\"Без стопа\"}", ConfigStore.JsonOptions)!;
            Assert.False(missing.FanStop.Enabled);
            Assert.Equal(55, missing.FanStop.TempC);
            Assert.Equal(3, missing.FanStop.HystC);
            Assert.Equal(30, missing.FanStop.StartDuty);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public void GuardClearsStopAndBlocksReentry()
    {
        FakeFanHardware hardware = new();
        hardware.Temp = 50;
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => engine.StopActive && hardware.LastDuty == 0));
            Assert.Equal(1L, engine.StopEntries);

            hardware.Temp = 86;
            Assert.True(WaitUntil(() => !engine.StopActive && engine.Guarded));
            Assert.True(engine.StopExitGuard >= 1);
            Assert.False(engine.State.Stop);

            hardware.Temp = 82;
            Assert.True(WaitUntil(() => !engine.Guarded));
            hardware.Temp = 70;
            Thread.Sleep(300);
            Assert.False(engine.StopActive);
            Assert.Equal(1L, engine.StopEntries);

            hardware.Temp = 50;
            Assert.True(WaitUntil(() => engine.StopActive));
            Assert.Equal(2L, engine.StopEntries);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void StopWriteFailuresReturnToAuto()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        FanEngine engine = new(ec, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => engine.StopActive && ec.LastWrittenDuty == 0));

            ec.FailWrites = true;
            Assert.True(WaitUntil(() => !engine.StopActive && engine.Mode == FanMode.Auto && engine.LastError == "STOP_WRITE_FAIL", 5000));
            Assert.True(engine.StopExitWriteFail >= 1);
            Assert.True(engine.StopWriteFailures >= 3);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void ManualAndPerformanceNeverStop()
    {
        FakeFanHardware manualHardware = new();
        manualHardware.Temp = 60;
        FanEngine manual = new(manualHardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(manual.Start(out string error), error);
            Assert.True(WaitUntil(() => manualHardware.LastDuty > 0));
            manual.SetMode(FanMode.Manual);
            manual.SetManualDuty(40);
            Assert.True(WaitUntil(() => manualHardware.LastDuty == 40));

            int manualFrom = manualHardware.Writes.Count;
            manualHardware.Temp = 40;
            Thread.Sleep(400);
            Assert.False(manual.StopActive);
            Assert.DoesNotContain(0, DutyWrites(manualHardware, manualFrom));
            Assert.Equal(40, manualHardware.LastDuty);
        }
        finally
        {
            manual.Dispose();
        }

        FakeFanHardware performanceHardware = new();
        performanceHardware.Temp = 60;
        EngineProfile performance = EngineProfile.CreateBuiltin("performance", 180);
        performance.RewriteIntervalMs = 50;
        performance.TempPollMs = EngineProfile.TempPollMin;
        performance.RpmPollMs = 250;
        performance.TempSmoothingSamples = 1;
        performance.FanStop = new EngineProfile.FanStopSettings { Enabled = true, TempC = 55, HystC = 3, StartDuty = 30 };
        FanEngine engine = new(performanceHardware, Am02(), NullLog.Instance, EngineLimits.Default, performance);
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => performanceHardware.LastDuty > 0));
            int from = performanceHardware.Writes.Count;
            performanceHardware.Temp = 40;
            Thread.Sleep(400);
            Assert.False(engine.StopActive);
            Assert.DoesNotContain(0, DutyWrites(performanceHardware, from));
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void M5StopWritesZeroToLiveRegister()
    {
        using FakeEc ec = new() { DutyRegister = FakeEc.DutyAddress };
        ec.Temp = 50;
        MachineModel model = ModelCatalog.CreateM5Plus();
        Assert.Equal(FakeEc.DutyAddress, model.DutyReg);
        FanEngine engine = new(ec, model, NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => engine.StopActive && ec.LastWrittenDuty == 0));

            int from = ec.WriteCount;
            Thread.Sleep(2200);
            List<int> zeros = DutyWrites(ec, from, FakeEc.DutyAddress);
            Assert.InRange(zeros.Count, 1, 4);
            Assert.All(zeros, value => Assert.Equal(0, value));
            Assert.DoesNotContain(ec.Writes, item => item.Address == FakeEc.ShadowAddress);
            Assert.Equal(0, ec.LastWrittenDuty);
        }
        finally
        {
            engine.Dispose();
        }
    }
}
