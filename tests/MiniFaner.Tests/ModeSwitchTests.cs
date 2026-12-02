using System.Diagnostics;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Logging;

namespace MiniFaner.Tests;

public sealed class ModeSwitchTests
{
    const int LevelRegister = 0x077D;
    const int DutyRegister = 0x1805;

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
        List<int> values = new();
        List<(int Address, int Value)> writes = hardware.Writes;
        for (int index = from; index < writes.Count; index++)
        {
            if (writes[index].Address == DutyRegister)
            {
                values.Add(writes[index].Value);
            }
        }

        return values;
    }

    [Fact]
    public void AutoFromManualKeepsTheHeldDutyWithTheLevel()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetMode(FanMode.Manual);
            engine.SetManualDuty(90);
            Assert.True(WaitUntil(() => hardware.LastDuty == 90), "после ручной скорости " + hardware.LastDuty);
            Thread.Sleep(1000);

            int from = hardware.Writes.Count;
            engine.SetMode(FanMode.Auto);

            Assert.True(WaitUntil(() => DutyWrites(hardware, from).Count > 0), "записей после передачи нет");
            Thread.Sleep(300);
            List<int> duties = DutyWrites(hardware, from);
            Assert.Equal(new List<int> { 90 }, duties);
            Assert.Contains(hardware.Writes.Skip(from), write => write.Address == LevelRegister && write.Value == 6);
            Assert.DoesNotContain(hardware.Writes.Skip(from), write => write.Address == DutyRegister && write.Value == 180);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void SecondAutoClickWritesNothing()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetMode(FanMode.Manual);
            engine.SetManualDuty(90);
            Assert.True(WaitUntil(() => hardware.LastDuty == 90), "после ручной скорости " + hardware.LastDuty);

            engine.SetMode(FanMode.Auto);
            Assert.True(WaitUntil(() => DutyWrites(hardware, 0).Contains(90) && hardware.Writes.Exists(write => write.Address == LevelRegister)), "передача не записалась");
            Thread.Sleep(200);
            int settled = hardware.Writes.Count;

            engine.SetMode(FanMode.Auto);
            Thread.Sleep(300);

            Assert.Equal(settled, hardware.Writes.Count);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void AutoStateReportsTheFirmwareDuty()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetMode(FanMode.Manual);
            engine.SetManualDuty(90);
            Assert.True(WaitUntil(() => hardware.LastDuty == 90), "после ручной скорости " + hardware.LastDuty);

            engine.SetMode(FanMode.Auto);
            Assert.True(WaitUntil(() => engine.Mode == FanMode.Auto));
            hardware.Set(DutyRegister, 54);

            Assert.True(WaitUntil(() => engine.State.Duty == 54, 8000), "состояние " + engine.State.Duty);
            Assert.Equal(54, engine.State.ReadbackDuty);
            Assert.Equal(FanMode.Auto, engine.State.Mode);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void ManualFromAutoAppliesTheRequestedDutyWithoutAStaleWrite()
    {
        FakeFanHardware hardware = new();
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            engine.SetMode(FanMode.Manual);
            engine.SetManualDuty(90);
            Assert.True(WaitUntil(() => hardware.LastDuty == 90), "после ручной скорости " + hardware.LastDuty);

            engine.SetMode(FanMode.Auto);
            Assert.True(WaitUntil(() => engine.Mode == FanMode.Auto));
            Thread.Sleep(200);
            int from = hardware.Writes.Count;

            engine.SetManualDuty(120);
            engine.SetMode(FanMode.Manual);

            Assert.True(WaitUntil(() => hardware.LastDuty == 120), "скорость " + hardware.LastDuty);
            Thread.Sleep(300);
            List<int> duties = DutyWrites(hardware, from);
            Assert.True(duties.Count >= 1, "записей " + duties.Count);
            Assert.True(duties.TrueForAll(value => value == 120), "записаны " + string.Join(",", duties));
        }
        finally
        {
            engine.Dispose();
        }
    }
}
