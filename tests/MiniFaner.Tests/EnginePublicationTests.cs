using System.Diagnostics;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Logging;

namespace MiniFaner.Tests;

public sealed class EnginePublicationTests
{
    [Fact]
    public void EngineCountsPublicationsAndNotifiesSubscribers()
    {
        FakeFanHardware hardware = new();
        EngineProfile profile = EngineProfile.CreateBuiltin("quiet", 180);
        profile.FanStop.Enabled = false;
        profile.RewriteIntervalMs = 50;
        profile.TempPollMs = EngineProfile.TempPollMin;
        profile.RpmPollMs = 250;
        int signals = 0;
        using FanEngine engine = new(hardware, ModelCatalog.CreateAm02(), NullLog.Instance, EngineLimits.Default, profile);
        engine.Published += () => Interlocked.Increment(ref signals);
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => engine.Publications >= 1), "публикаций " + engine.Publications);
        Assert.True(WaitUntil(() => Volatile.Read(ref signals) >= 1), "сигналов " + signals);
    }

    static bool WaitUntil(Func<bool> predicate)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 4000)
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
