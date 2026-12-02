using System.Diagnostics;
using System.Reflection;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Logging;

namespace MiniFaner.Tests;

public sealed class StopBusLockTests
{
    static MachineModel Am02()
    {
        return ModelCatalog.CreateAm02();
    }

    static EngineProfile Profile()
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
            TempC = 55,
            HystC = 3,
            StartDuty = 30,
        };
        return profile;
    }

    static bool WaitUntil(Func<bool> predicate, int timeoutMs = 6000)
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

    static int ZeroWrites(FakeFanHardware hardware, int from)
    {
        int count = 0;
        List<(int Address, int Value)> writes = hardware.Writes;
        for (int index = Math.Max(0, from); index < writes.Count; index++)
        {
            if (writes[index].Address == 0x1805 && writes[index].Value == 0)
            {
                count++;
            }
        }

        return count;
    }

    [Fact]
    public void StopKeepsWritingZerosOnEveryWriteDeadline()
    {
        FakeFanHardware hardware = new();
        hardware.Temp = 50;
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => engine.StopActive && hardware.LastDuty == 0));
            int from = hardware.Writes.Count;
            Thread.Sleep(1200);
            Assert.True(engine.StopActive);
            Assert.Equal(0, hardware.LastDuty);
            Assert.True(ZeroWrites(hardware, from) >= 4, "нулевых записей " + ZeroWrites(hardware, from) + " за 1200 мс");
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void BusyBusDuringStopSkipsTheTickWithoutEscalation()
    {
        BusyWriteHardware hardware = new();
        hardware.Temp = 50;
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => engine.StopActive), "стоп не включился");
            Assert.True(WaitUntil(() => engine.BusSkips >= 3, 6000), "пропусков " + engine.BusSkips);
            Thread.Sleep(600);
            Assert.True(engine.StopActive, "стоп снят занятой шиной");
            Assert.Equal(0L, engine.StopWriteFailures);
            Assert.Equal(0L, engine.StopExitWriteFail);
            Assert.True(engine.BusSkips >= 3);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void GenuineStopWriteFailureStillEscalates()
    {
        FakeFanHardware hardware = new();
        hardware.Temp = 50;
        FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, Profile());
        try
        {
            Assert.True(engine.Start(out string error), error);
            Assert.True(WaitUntil(() => engine.StopActive && hardware.LastDuty == 0));
            hardware.WriteFailure = _ => true;
            Assert.True(WaitUntil(() => !engine.StopActive && engine.StopExitWriteFail >= 1), "эскалации нет");
            Assert.True(engine.StopWriteFailures >= 3, "неудачных нулевых записей " + engine.StopWriteFailures);
        }
        finally
        {
            engine.Dispose();
        }
    }

    [Fact]
    public void EcLayerExposesNoBusHoldApi()
    {
        Assert.Null(typeof(EcController).Assembly.GetType("MiniFaner.Core.Hardware.IBusHoldable", false, false));
        Assert.DoesNotContain(typeof(EcController).GetInterfaces(), item => item.Name.Contains("BusHold", StringComparison.Ordinal));
        Assert.DoesNotContain(typeof(EcController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static), item => item.Name is "HoldBus" or "ReleaseHold" or "PumpBusRelease");
        Assert.DoesNotContain(typeof(FanEngine).GetFields(BindingFlags.NonPublic | BindingFlags.Instance), item => item.Name.Contains("BusHold", StringComparison.Ordinal));
        Assert.Equal(1000, EcController.TransactionTimeoutMs);
    }

    [Fact]
    public void StopSyncModeSourceTakesTheBusPerTransaction()
    {
        string? root = null;
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current != null)
        {
            if (File.Exists(Path.Combine(current.FullName, "MiniFaner.sln")))
            {
                root = current.FullName;
                break;
            }

            current = current.Parent;
        }

        Assert.NotNull(root);
        string source = File.ReadAllText(Path.Combine(root, "src", "MiniFaner.Service", "StopSyncMode.cs"));
        Assert.DoesNotContain("HoldBus", source);
        Assert.DoesNotContain("ReleaseHold", source);
        Assert.Contains("--hold", source);
    }

    sealed class BusyWriteHardware : IFanHardware, IBusContention
    {
        readonly FakeFanHardware _inner = new();

        public bool LastReadBusTimeout => false;

        public bool LastWriteBusTimeout { get; private set; }

        public bool IsOpen => _inner.IsOpen;

        public int Temp
        {
            get => _inner.Temp;
            set => _inner.Temp = value;
        }

        public int ReadRegister(int address)
        {
            return _inner.ReadRegister(address);
        }

        public bool WriteRegister(int address, int value)
        {
            LastWriteBusTimeout = true;
            return false;
        }
    }
}
