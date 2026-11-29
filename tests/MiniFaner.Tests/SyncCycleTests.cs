using System.Diagnostics;
using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Logging;
using MiniFaner.Core.Transport;

namespace MiniFaner.Tests;

public sealed class SyncCycleTests
{
    static MachineModel Am02()
    {
        return ModelCatalog.CreateAm02();
    }

    static EngineProfile HoldProfile()
    {
        EngineProfile profile = EngineProfile.CreateBuiltin("quiet", 180);
        profile.FanStop.Enabled = false;
        profile.RewriteIntervalMs = 100;
        profile.TempPollMs = 250;
        profile.RpmPollMs = 1000;
        profile.TempSmoothingSamples = 0;
        profile.SlewLimitPerSec = 0;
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
    public void DutyIsWrittenOnlyOnReadbackMismatch()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        CountingLog log = new();
        using FanEngine engine = new(ec, Am02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        Thread.Sleep(200);
        int before = ec.WriteCount;
        Thread.Sleep(400);
        Assert.Equal(before, ec.WriteCount);
        Assert.True(WaitUntil(() => engine.DutyCorrections >= 1, 2000));
        Assert.InRange(ec.WriteCount - before, 1, 2);
        Assert.True(engine.DutyMismatches >= 1);
        Assert.True(log.CountEither("коррекция скорости", "speed correction") >= 1);
    }

    [Fact]
    public void TargetChangeIsWrittenWithoutWaitingForThePoll()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        SyncOptions sync = new() { PollMs = 100 };
        using FanEngine engine = new(ec, Am02(), NullLog.Instance, EngineLimits.Default, HoldProfile(), sync);
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        Thread.Sleep(150);
        long corrections = engine.DutyCorrections;
        Stopwatch watch = Stopwatch.StartNew();
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 150, 1000));
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds <= 150, "задержка " + watch.ElapsedMilliseconds + " мс");
        Assert.Equal(corrections, engine.DutyCorrections);
    }

    [Fact]
    public void ChatterSlowsThePollAndRecoversWhenQuiet()
    {
        AlternateDutyHardware hardware = new();
        CountingLog log = new();
        using FanEngine engine = new(hardware, Am02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        bool slowed = WaitUntil(() => engine.HoldMode == "slow" && engine.HoldPollMs >= 40, 6000);
        Assert.True(slowed, "режим " + engine.HoldMode + " опрос " + engine.HoldPollMs + " коррекций " + engine.DutyCorrections + " таймер " + engine.TimerFallback + " записей " + hardware.WriteCount + " варнинг " + log.CountEither("чаще пяти раз в секунду", "more than five times per second"));
        Assert.Equal(1, log.CountEither("чаще пяти раз в секунду", "more than five times per second"));
        Assert.False(engine.TimerFallback);
        hardware.Chatter = false;
        long corrections = engine.DutyCorrections;
        Assert.True(WaitUntil(() => engine.HoldMode == "poll" && engine.HoldPollMs == 25, 14000));
        Assert.Equal(1, log.CountEither("опрос возвращён к", "poll restored to"));
        Assert.True(engine.DutyCorrections >= corrections);
    }

    [Fact]
    public void OffsetRegisterKeepsTheCadenceWithoutFallback()
    {
        OffsetDutyHardware hardware = new() { Offset = -20 };
        CountingLog log = new();
        using FanEngine engine = new(hardware, Am02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => hardware.WriteCount > 0));
        long corrections = engine.DutyCorrections;
        int writes = hardware.WriteCount;
        Thread.Sleep(2500);
        Assert.False(engine.TimerFallback);
        Assert.Equal("poll", engine.HoldMode);
        Assert.True(engine.DutyCorrections > corrections, "коррекций " + (engine.DutyCorrections - corrections));
        Assert.True(hardware.WriteCount > writes, "записей " + (hardware.WriteCount - writes));
        Assert.Equal(0, log.CountEither("не держится после повтора", "does not stick after a retry"));
    }

    [Fact]
    public void ReadErrorsMarkTheReadbackUntrusted()
    {
        DutyFaultHardware hardware = new();
        CountingLog log = new();
        using FanEngine engine = new(hardware, Am02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => hardware.WrittenDuty > 0));
        hardware.FailReads = true;
        Assert.True(WaitUntil(() => engine.SensorUntrusted));
        Assert.Equal(1, log.CountEither("три подряд неудачных чтения", "three consecutive speed read failures"));
        Assert.Equal("untrusted", engine.HoldMode);
        Assert.True(engine.HoldPollMs >= 40, "опрос " + engine.HoldPollMs);
        int writes = hardware.WriteCount;
        Assert.True(WaitUntil(() => hardware.WriteCount > writes, 2000), "записей " + (hardware.WriteCount - writes));
        Assert.Equal(0, engine.DutyCorrections);
        hardware.FailReads = false;
        Assert.True(WaitUntil(() => !engine.SensorUntrusted, 4000));
        Assert.True(WaitUntil(() => engine.HoldMode == "poll", 4000));
        long corrections = engine.DutyCorrections;
        hardware.Drift(7);
        Assert.True(WaitUntil(() => engine.DutyCorrections > corrections));
        Assert.True(engine.CorrectionLatencyAverageMs >= 0);
    }

    [Fact]
    public void WriteErrorsHandControlBackToTheFirmware()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        CountingLog log = new();
        using FanEngine engine = new(ec, Am02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        ec.FailWrites = true;
        Assert.True(WaitUntil(() => engine.Mode == FanMode.Auto, 4000));
        Assert.True(engine.WriteFailures >= 3);
        Assert.Equal(1, log.CountEither("три подряд неудачных записи", "three consecutive write failures"));
        int writes = ec.WriteCount;
        Thread.Sleep(400);
        Assert.Equal(writes, ec.WriteCount);
        ec.FailWrites = false;
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(60);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 60));
        Assert.Equal(0, engine.WriteFailures);
    }

    [Fact]
    public void BusTimeoutSkipsThePollWithoutEscalation()
    {
        BusyBusHardware hardware = new();
        CountingLog log = new();
        using FanEngine engine = new(hardware, Am02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => engine.BusSkips >= 2, 3000));
        Assert.False(engine.SensorUntrusted);
        Assert.False(engine.TimerFallback);
        Assert.Equal(FanMode.Curve, engine.Mode);
        Assert.Equal(0, engine.WriteFailures);
        Assert.Equal(0, log.CountEither("три подряд неудачных чтения", "three consecutive speed read failures"));
        Assert.True(log.CountEither("шина EC занята", "EC bus busy") >= 1);
    }

    [Fact]
    public void LevelRegisterIsRestoredWhileHolding()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        CountingLog log = new();
        using FanEngine engine = new(ec, ModelCatalog.CreateM5Plus(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        Assert.True(WaitUntil(() => ec.Read(0x077D) == 6));
        ec.Set(0x077D, 0);
        Assert.True(WaitUntil(() => engine.LevelCorrections >= 1, 4000));
        Assert.Equal(6, ec.Read(0x077D));
        Assert.True(log.CountEither("уровень 0x077D изменён прошивкой", "level 0x077D changed by firmware") >= 1);
    }

    [Fact]
    public void StateKeepsTargetDutySeparateFromReadback()
    {
        OffsetDutyHardware hardware = new() { Offset = -20 };
        using FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => hardware.WriteCount > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);
        Assert.True(WaitUntil(() => engine.State.Duty == 150, 3000));
        Assert.True(WaitUntil(() => engine.State.ReadbackDuty == 130, 3000));
        Assert.Equal(150, engine.State.Duty);
        Assert.True(WaitUntil(() => engine.DutyCorrections >= 1, 4000), "коррекций " + engine.DutyCorrections);
    }

    [Fact]
    public void CorrectionLogIsCappedAndLatencyMeasured()
    {
        LagDutyHardware hardware = new() { LagMs = 400, RevertMs = 250 };
        CountingLog log = new();
        using FanEngine engine = new(hardware, Am02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        engine.SetMode(FanMode.Manual);
        int target = 150;
        long start = Environment.TickCount64;
        while (Environment.TickCount64 - start < 20000 && engine.DutyCorrections < 22)
        {
            target = target == 150 ? 160 : 150;
            engine.SetManualDuty(target);
            Thread.Sleep(300);
        }

        Assert.True(engine.DutyCorrections >= 22, "коррекций " + engine.DutyCorrections);
        Assert.Equal(20, log.CountEither("коррекция скорости", "speed correction"));
        Assert.InRange(engine.CorrectionLatencyMaxMs, 0, 100);
        Assert.True(engine.CorrectionLatencyMaxMs >= engine.CorrectionLatencyMinMs);
        Assert.InRange(engine.CorrectionLatencyAverageMs, 0, 50);
    }

    [Fact]
    public void OddValueRegisterIsLearnedAndHeldWithoutRepeatingWrites()
    {
        QuantisedDutyHardware hardware = new();
        CountingLog log = new();
        EngineProfile profile = HoldProfile();
        profile.Curve = new List<CurvePoint> { new(0, 0.2), new(100, 0.2) };
        using FanEngine engine = new(hardware, Am02(), log, EngineLimits.Default, profile, new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => hardware.WrittenDuty > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(179);
        Assert.True(WaitUntil(() => engine.DutyQuantum == -1, 4000), "округление " + engine.DutyQuantum);
        int writes = hardware.WriteCount;
        long corrections = engine.DutyCorrections;
        Thread.Sleep(2500);
        Assert.Equal(writes, hardware.WriteCount);
        Assert.Equal(corrections, engine.DutyCorrections);
        Assert.Equal(0, engine.DutyCorrections);
        Assert.Equal(1, log.CountEither("не принимает значение", "does not accept"));
        Assert.True(engine.DutyQuantumSuppressed > 50, "подавлено " + engine.DutyQuantumSuppressed);
        Assert.Equal(179, engine.State.Duty);
        Assert.Equal(178, engine.State.ReadbackDuty);
        Assert.Equal(-1, engine.State.DutyQuantum);
    }

    [Fact]
    public void RegisterWithoutQuantisationKeepsCorrecting()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        CountingLog log = new();
        using FanEngine engine = new(ec, Am02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);
        Assert.True(WaitUntil(() => engine.DutyCorrections >= 1, 4000));
        Assert.Equal(0, engine.DutyQuantum);
        Assert.Equal(0, log.CountEither("не принимает значение", "does not accept"));
        Assert.Equal(150, engine.State.Duty);
    }

    [Fact]
    public void FirmwareReversionFarFromTargetIsStillCorrected()
    {
        OffsetDutyHardware hardware = new() { Offset = -20 };
        CountingLog log = new();
        using FanEngine engine = new(hardware, Am02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);
        Assert.True(WaitUntil(() => engine.DutyCorrections >= 1, 4000));
        Assert.Equal(0, engine.DutyQuantum);
        Assert.Equal(0, log.CountEither("не принимает значение", "does not accept"));
        Assert.True(engine.DutyMismatches >= 1);
        Assert.Equal(150, engine.State.Duty);
    }

    [Fact]
    public void SyncSectionClampsOutOfRangeValues()
    {
        SyncOptions defaults = new();
        Assert.True(defaults.Enabled);
        Assert.Equal(25, defaults.PollMs);
        Assert.Equal(0.15, defaults.PeriodEma, 3);
        Assert.Empty(defaults.Normalize());

        SyncOptions broken = new()
        {
            PollMs = 5,
            PeriodEma = 3.5,
        };
        List<string> warnings = broken.Normalize();
        Assert.Equal(2, warnings.Count);
        Assert.Equal(25, broken.PollMs);
        Assert.Equal(0.15, broken.PeriodEma, 3);
        Assert.Equal(20, new SyncOptions { PollMs = 20 }.EffectivePollMs);
        Assert.Equal(200, new SyncOptions { PollMs = 200 }.EffectivePollMs);
        Assert.Equal(200, new SyncOptions { PollMs = 900 }.EffectivePollMs);
    }

    [Fact]
    public void ConfigKeepsAndNormalizesTheSyncSection()
    {
        string dir = Path.Combine(Path.GetTempPath(), "minifaner-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, "{\"sync\":{\"enabled\":false,\"pollMs\":250,\"periodEma\":0.4,\"phaseLock\":true,\"customSync\":1}}");
            AppConfig config = ConfigStore.Load(path, out List<string> warnings, out string error);
            Assert.Equal(string.Empty, error);
            Assert.Single(warnings);
            Assert.False(config.Sync.Enabled);
            Assert.Equal(25, config.Sync.PollMs);
            Assert.Equal(0.4, config.Sync.PeriodEma, 3);
            Assert.True(ConfigStore.Save(config, path, out string saveError), saveError);
            string saved = File.ReadAllText(path);
            Assert.DoesNotContain("phaseLock", saved);
            Assert.DoesNotContain("customSync", saved);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SlowTemperaturePollKeepsTheProfileIntervalDuringTheHold()
    {
        PollCountingHardware hardware = new();
        CountingLog log = new();
        EngineProfile profile = HoldProfile();
        profile.TempPollMs = EngineProfile.TempPollMax;
        using FanEngine engine = new(hardware, Am02(), log, EngineLimits.Default, profile, new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => engine.Iterations >= 8));
        int temperatureReads = hardware.TemperatureReads;
        long iterations = engine.Iterations;
        Thread.Sleep(600);
        Assert.True(temperatureReads >= 1);
        Assert.Equal(temperatureReads, hardware.TemperatureReads);
        Assert.True(engine.Iterations - iterations >= 10);
        Assert.Equal(1, log.CountEither("опрос температуры", "temperature poll"));
    }

    [Fact]
    public void RpmPollKeepsTheProfileIntervalDuringTheHold()
    {
        PollCountingHardware hardware = new();
        EngineProfile profile = HoldProfile();
        profile.RpmPollMs = EngineProfile.RpmPollMin;
        using FanEngine engine = new(hardware, Am02(), NullLog.Instance, EngineLimits.Default, profile, new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => engine.Iterations >= 8));
        int rpmReads = hardware.RpmReads;
        long iterations = engine.Iterations;
        Thread.Sleep(600);
        Assert.InRange(hardware.RpmReads - rpmReads, 2, 4);
        Assert.True(engine.Iterations - iterations >= 10);
    }

    sealed class CountingLog : ILogSink
    {
        readonly object _sync = new();
        readonly List<string> _messages = new();

        public LogLevel Level { get; set; } = LogLevel.Debug;

        public int CountEither(string russian, string english)
        {
            return Count(russian) + Count(english);
        }

        public int Count(string fragment)
        {
            lock (_sync)
            {
                int count = 0;
                foreach (string message in _messages)
                {
                    if (message.Contains(fragment, StringComparison.Ordinal))
                    {
                        count++;
                    }
                }

                return count;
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

    sealed class LagDutyHardware : IFanHardware
    {
        readonly Stopwatch _sinceWrite = Stopwatch.StartNew();
        int _written = -1;
        int _writes;
        long _lagMs = 150;

        public bool IsOpen => true;

        public int WriteCount => Volatile.Read(ref _writes);

        public long LagMs
        {
            get => Interlocked.Read(ref _lagMs);
            set => Interlocked.Exchange(ref _lagMs, value);
        }

        public long RevertMs { get; set; }

        public int ReadRegister(int address)
        {
            if (address == 0x0470)
            {
                return 50;
            }

            if (address == 0x1805)
            {
                int written = Volatile.Read(ref _written);
                if (written < 0)
                {
                    return 73;
                }

                if (RevertMs > 0)
                {
                    return _sinceWrite.ElapsedMilliseconds < RevertMs ? written : 73;
                }

                if (_sinceWrite.ElapsedMilliseconds >= LagMs)
                {
                    return 73;
                }

                return written;
            }

            if (address == 0x0298)
            {
                return (1500 >> 8) & 0xFF;
            }

            if (address == 0x0299)
            {
                return 1500 & 0xFF;
            }

            return 0;
        }

        public bool WriteRegister(int address, int value)
        {
            if (address == 0x1805)
            {
                Volatile.Write(ref _written, value);
                Interlocked.Increment(ref _writes);
                _sinceWrite.Restart();
            }

            return true;
        }
    }

    sealed class AlternateDutyHardware : IFanHardware
    {
        int _written = -1;
        int _writes;
        int _dutyReads;
        volatile bool _chatter = true;

        public bool IsOpen => true;

        public int WriteCount => Volatile.Read(ref _writes);

        public bool Chatter
        {
            get => _chatter;
            set => _chatter = value;
        }

        public int ReadRegister(int address)
        {
            if (address == 0x0470)
            {
                return 50;
            }

            if (address == 0x1805)
            {
                int written = Volatile.Read(ref _written);
                if (written < 0)
                {
                    return 73;
                }

                int read = Interlocked.Increment(ref _dutyReads);
                if (Chatter && read % 2 == 1)
                {
                    return written - 20;
                }

                return written;
            }

            if (address == 0x0298)
            {
                return (1500 >> 8) & 0xFF;
            }

            if (address == 0x0299)
            {
                return 1500 & 0xFF;
            }

            return 0;
        }

        public bool WriteRegister(int address, int value)
        {
            if (address == 0x1805)
            {
                Volatile.Write(ref _written, value);
                Interlocked.Increment(ref _writes);
            }

            return true;
        }
    }

    sealed class QuantisedDutyHardware : IFanHardware
    {
        int _written = -1;
        int _writes;

        public bool IsOpen => true;

        public int WriteCount => Volatile.Read(ref _writes);

        public int WrittenDuty => Volatile.Read(ref _written);

        public int ReadRegister(int address)
        {
            if (address == 0x0470)
            {
                return 50;
            }

            if (address == 0x1805)
            {
                int written = Volatile.Read(ref _written);
                return written < 0 ? 73 : written & ~1;
            }

            if (address == 0x0298)
            {
                return (1500 >> 8) & 0xFF;
            }

            if (address == 0x0299)
            {
                return 1500 & 0xFF;
            }

            return 0;
        }

        public bool WriteRegister(int address, int value)
        {
            if (address == 0x1805)
            {
                Volatile.Write(ref _written, value);
                Interlocked.Increment(ref _writes);
            }

            return true;
        }
    }

    sealed class OffsetDutyHardware : IFanHardware
    {
        int _written = -1;
        int _writes;

        public bool IsOpen => true;

        public int Offset { get; set; }

        public int WriteCount => Volatile.Read(ref _writes);

        public int ReadRegister(int address)
        {
            if (address == 0x0470)
            {
                return 50;
            }

            if (address == 0x1805)
            {
                int written = Volatile.Read(ref _written);
                return written < 0 ? 40 : written + Offset;
            }

            if (address == 0x0298)
            {
                return (1500 >> 8) & 0xFF;
            }

            if (address == 0x0299)
            {
                return 1500 & 0xFF;
            }

            return 0;
        }

        public bool WriteRegister(int address, int value)
        {
            if (address == 0x1805)
            {
                Volatile.Write(ref _written, value);
                Interlocked.Increment(ref _writes);
            }

            return true;
        }
    }

    sealed class BusyBusHardware : IFanHardware, IBusContention
    {
        public bool IsOpen => true;

        public bool LastReadBusTimeout => true;

        public bool LastWriteBusTimeout => true;

        public int ReadRegister(int address)
        {
            if (address == 0x0470)
            {
                return 50;
            }

            if (address == 0x1805)
            {
                return -1;
            }

            if (address == 0x0298)
            {
                return (1500 >> 8) & 0xFF;
            }

            if (address == 0x0299)
            {
                return 1500 & 0xFF;
            }

            return 0;
        }

        public bool WriteRegister(int address, int value)
        {
            return true;
        }
    }

    sealed class DutyFaultHardware : IFanHardware
    {
        int _written = -1;
        int _writes;
        int _drift;

        public bool IsOpen => true;

        public bool FailReads { get; set; }

        public int WrittenDuty => _written;

        public int WriteCount => _writes;

        public void Drift(int delta)
        {
            Interlocked.Add(ref _drift, delta);
        }

        public int ReadRegister(int address)
        {
            if (address == 0x0470)
            {
                return 50;
            }

            if (address == 0x1805)
            {
                if (FailReads)
                {
                    return -1;
                }

                int written = Volatile.Read(ref _written);
                if (written < 0)
                {
                    return 40;
                }

                return written + Volatile.Read(ref _drift);
            }

            if (address == 0x0298)
            {
                return (1500 >> 8) & 0xFF;
            }

            if (address == 0x0299)
            {
                return 1500 & 0xFF;
            }

            return 0;
        }

        public bool WriteRegister(int address, int value)
        {
            if (address == 0x1805)
            {
                Volatile.Write(ref _written, value);
                Interlocked.Increment(ref _writes);
            }

            return true;
        }
    }

    sealed class PollCountingHardware : IFanHardware
    {
        int _written = -1;
        int _temperatureReads;
        int _rpmReads;

        public bool IsOpen => true;

        public int TemperatureReads => Volatile.Read(ref _temperatureReads);

        public int RpmReads => Volatile.Read(ref _rpmReads);

        public int ReadRegister(int address)
        {
            if (address == 0x0470)
            {
                Interlocked.Increment(ref _temperatureReads);
                return 50;
            }

            if (address == 0x1805)
            {
                int written = Volatile.Read(ref _written);
                return written < 0 ? 73 : written;
            }

            if (address == 0x0298)
            {
                Interlocked.Increment(ref _rpmReads);
                return (1500 >> 8) & 0xFF;
            }

            if (address == 0x0299)
            {
                return 1500 & 0xFF;
            }

            return 0;
        }

        public bool WriteRegister(int address, int value)
        {
            if (address == 0x1805)
            {
                Volatile.Write(ref _written, value);
            }

            return true;
        }
    }
}
