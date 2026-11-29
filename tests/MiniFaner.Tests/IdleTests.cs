using MiniFaner.Core.Engine;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Logging;
using MiniFaner.Core.Transport;

namespace MiniFaner.Tests;

public sealed class IdleTests
{
    [Fact]
    public void AutoWithoutTelemetryDoesNotTouchTheEc()
    {
        using FakeEc ec = new() { Temp = 50 };
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), NullLog.Instance, EngineLimits.Default, Profile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        engine.SetMode(FanMode.Auto);
        Assert.True(WaitUntil(() => engine.State.Temp == 50, 4000), "нет опроса в авто");
        engine.SetTelemetryDemand(false);
        Assert.True(WaitUntil(() => engine.IsIdle, 4000), "простой не наступил");
        Thread.Sleep(300);
        int reads = ec.ReadCount;
        int writes = ec.WriteCount;
        Thread.Sleep(1500);
        Assert.True(engine.IsIdle, "простой прервался");
        Assert.Equal(reads, ec.ReadCount);
        Assert.Equal(writes, ec.WriteCount);
    }

    [Fact]
    public void TelemetryDemandResumesTheReads()
    {
        using FakeEc ec = new() { Temp = 52 };
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), NullLog.Instance, EngineLimits.Default, Profile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        engine.SetMode(FanMode.Auto);
        engine.SetTelemetryDemand(false);
        Assert.True(WaitUntil(() => engine.IsIdle, 4000), "простой не наступил");
        int reads = ec.ReadCount;

        engine.SetTelemetryDemand(true);
        Assert.True(WaitUntil(() => ec.ReadCount > reads + 1, 3000), "опрос не возобновился");
        Assert.False(engine.IsIdle, "простой не закончился");
        Assert.True(WaitUntil(() => engine.State.Temp == 52, 3000), "температура не обновилась");
    }

    [Fact]
    public void ManualModeWakesTheIdleEngine()
    {
        using FakeEc ec = new() { Temp = 48 };
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), NullLog.Instance, EngineLimits.Default, Profile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        engine.SetMode(FanMode.Auto);
        engine.SetTelemetryDemand(false);
        Assert.True(WaitUntil(() => engine.IsIdle, 4000), "простой не наступил");

        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(120);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 120, 4000), "скорость " + ec.LastWrittenDuty);
        Assert.False(engine.IsIdle);
    }

    [Fact]
    public void AutoWithAClientKeepsPolling()
    {
        using FakeEc ec = new() { Temp = 55 };
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), NullLog.Instance, EngineLimits.Default, Profile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        engine.SetMode(FanMode.Auto);
        int reads = ec.ReadCount;

        Assert.True(WaitUntil(() => ec.ReadCount > reads + 3, 3000), "нет опроса при клиенте");
        Assert.True(engine.TelemetryDemand);
        Assert.False(engine.IsIdle);
        Assert.True(WaitUntil(() => engine.State.Temp == 55 && engine.State.Rpm > 0, 3000), "нет телеметрии");
    }

    static EngineProfile Profile()
    {
        EngineProfile profile = EngineProfile.CreateBuiltin("quiet", 180);
        profile.FanStop.Enabled = false;
        profile.RewriteIntervalMs = 100;
        profile.TempPollMs = 100;
        profile.RpmPollMs = 100;
        profile.TempSmoothingSamples = 0;
        profile.SlewLimitPerSec = 0;
        return profile;
    }

    static bool WaitUntil(Func<bool> predicate, int timeoutMs)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (predicate())
            {
                return true;
            }

            Thread.Sleep(20);
        }

        return predicate();
    }
}
