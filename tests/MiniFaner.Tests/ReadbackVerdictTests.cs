using System.Diagnostics;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Logging;
using MiniFaner.Core.Transport;

namespace MiniFaner.Tests;

public sealed class ReadbackVerdictTests
{
    [Fact]
    public void LiveReadbackKeepsTheCorrectionHold()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        CountingLog log = new();
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        engine.SetMode(FanMode.Manual);
        int from = ec.Writes.Count;
        engine.SetManualDuty(150);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 150, 3000));
        Assert.True(WaitUntil(() => engine.ReadbackChecks >= 1, 8000), "проверок " + engine.ReadbackChecks);
        Assert.True(WaitUntil(() => engine.ReadbackVerdict == "live", 4000));
        Assert.Equal(FanMode.Manual, engine.Mode);
        Assert.Equal("poll", engine.HoldMode);
        Assert.Equal(0, engine.RpmLosses);
        Assert.Equal(0, log.CountEither("потеря оборотов", "rpm loss"));
        Assert.True(DutyWrites(ec, from).TrueForAll(value => value is 150 or 0), "записаны " + string.Join(",", DutyWrites(ec, from)));
    }

    [Fact]
    public void FirmwareRewriteIsCorrectedWithinOnePollForTwentySeconds()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        CountingLog log = new();
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 150, 3000));
        Thread.Sleep(500);
        int from = ec.Writes.Count;
        List<int> rpms = new();
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 20000)
        {
            rpms.Add(engine.State.Rpm);
            Thread.Sleep(100);
        }

        int writes = DutyWrites(ec, from).Count;
        double perSecond = writes / 20.0;
        Assert.InRange(perSecond, 0.8, 1.5);
        Assert.Equal(0, log.CountEither("запись по таймеру", "timer rewrite"));
        rpms.Sort();
        int median = rpms[rpms.Count / 2];
        Assert.InRange(median, 4200 - 500, 4200 + 500);
        Assert.Equal(FanMode.Manual, engine.Mode);
        Assert.Equal("poll", engine.HoldMode);
        Assert.Equal(0, engine.RpmLosses);
        Assert.Equal(0, log.CountEither("потеря оборотов", "rpm loss"));
        Assert.Equal(0, log.CountEither("опрос замедлен", "poll slowed"));
    }

    [Fact]
    public void ForeignValueNeverSurvivesMoreThanOnePoll()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), new CountingLog(), EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 150, 3000));
        Thread.Sleep(300);
        int longest = 0;
        int run = 0;
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 3000)
        {
            int value = ec.Read(FakeEc.DutyAddress);
            if (value == 150 || value == 149 || value == 151)
            {
                run = 0;
            }
            else
            {
                run++;
                longest = Math.Max(longest, run);
            }

            Thread.Sleep(5);
        }

        Assert.InRange(longest * 5, 0, 40);
    }

    [Fact]
    public void FiveFirmwareRewritesPerSecondKeepTheCorrectionCadence()
    {
        using FakeEc ec = new() { FirmwareRewriteMs = 200 };
        ec.Temp = 50;
        CountingLog log = new();
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 150, 3000));
        Thread.Sleep(300);
        int from = ec.Writes.Count;
        Thread.Sleep(3000);
        int writes = DutyWrites(ec, from).Count;
        Assert.InRange(writes, 2, 6);
        Assert.Equal("poll", engine.HoldMode);
        Assert.False(engine.TimerFallback);
        Assert.Equal(0, log.CountEither("опрос замедлен", "poll slowed"));
        Assert.Equal(0, log.CountEither("запись по таймеру", "timer rewrite"));
        Assert.True(DutyWrites(ec, from).TrueForAll(value => value is 150 or 0), "записаны " + string.Join(",", DutyWrites(ec, from)));
    }

    [Fact]
    public void PinnedRegisterDoesNotStormAndReleasesOnTheSustainedRule()
    {
        MuteHardware hardware = new() { Foreign = 54, Rpm = _ => FakeEc.RpmFor(54) };
        CountingLog log = new();
        using FanEngine engine = new(hardware, ModelCatalog.CreateAm02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => hardware.WriteCount > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);
        Thread.Sleep(2500);
        int early = hardware.DutyWrites;
        Assert.InRange(early, 1, 4);
        Assert.True(WaitUntil(() => engine.Mode == FanMode.Auto, 8000), "режим " + FanModes.ToRussian(engine.Mode));
        Assert.True(log.CountEither("потеря оборотов", "rpm loss") >= 1);
        Assert.Equal(1, log.CountEither("обороты вне допуска дольше трёх секунд", "rpm stayed out of band for more than three seconds"));
    }

    [Fact]
    public void StagnantRpmReleasesControlAfterTheSustainedRule()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        ec.RpmOverride = 1200;
        CountingLog log = new();
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(160);
        Assert.True(WaitUntil(() => engine.Mode == FanMode.Auto, 12000), "обороты " + engine.State.Rpm + ", режим " + FanModes.ToRussian(engine.Mode));
        Assert.True(engine.RpmLosses >= 1);
        Assert.True(log.CountEither("потеря оборотов", "rpm loss") >= 1);
    }

    [Fact]
    public void HighRpmIsNotALoss()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        ec.RpmOverride = 5000;
        CountingLog log = new();
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);
        Assert.True(WaitUntil(() => log.CountEither("обороты выше допуска", "rpm above the band") >= 1, 8000));
        Thread.Sleep(2000);
        Assert.Equal(FanMode.Manual, engine.Mode);
        Assert.Equal(0, engine.RpmLosses);
        Assert.Equal(0, log.CountEither("потеря оборотов", "rpm loss"));
        Assert.Equal(0, log.CountEither("обороты вне допуска дольше трёх секунд", "rpm stayed out of band for more than three seconds"));
    }

    [Fact]
    public void GuardWritesMaximumOncePerPeriod()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        EngineProfile profile = HoldProfile();
        profile.GuardTemp = 78;
        profile.OnGuard = "fixed";
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), new CountingLog(), EngineLimits.Default, profile, new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(60);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 60, 3000));
        int from = ec.Writes.Count;
        ec.Temp = 80;
        Assert.True(WaitUntil(() => engine.Guarded && ec.LastWrittenDuty == 180, 3000));
        Thread.Sleep(2200);
        List<int> writes = DutyWrites(ec, from);
        int guarded = writes.FindAll(value => value == 180).Count;
        Assert.InRange(guarded, 1, 4);
        Assert.Equal(180, ec.LastWrittenDuty);
        Assert.True(engine.Guarded);
    }

    [Fact]
    public void StopWritesZeroMaximumOncePerPeriod()
    {
        using FakeEc ec = new();
        ec.Temp = 60;
        EngineProfile profile = HoldProfile();
        profile.FanStop = new EngineProfile.FanStopSettings { Enabled = true, TempC = 57, HystC = 3, StartDuty = 30 };
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), new CountingLog(), EngineLimits.Default, profile, new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        ec.Temp = 54;
        Assert.True(WaitUntil(() => engine.StopActive && ec.LastWrittenDuty == 0, 4000));
        int from = ec.Writes.Count;
        Thread.Sleep(2200);
        int zeros = DutyWrites(ec, from).FindAll(value => value == 0).Count;
        Assert.InRange(zeros, 1, 4);
        Assert.Equal(0, ec.LastWrittenDuty);
        Assert.True(engine.StopActive);
    }

    [Fact]
    public void UntrustedReadbackKeepsWritingTheTarget()
    {
        MuteHardware hardware = new() { Foreign = 54, MuteReads = true };
        CountingLog log = new();
        using FanEngine engine = new(hardware, ModelCatalog.CreateAm02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => hardware.WriteCount > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);
        Assert.True(WaitUntil(() => engine.SensorUntrusted, 20000), "недостоверность не отмечена");
        int from = hardware.DutyWrites;
        Thread.Sleep(2500);
        int writes = hardware.DutyWrites - from;
        Assert.InRange(writes, 1, 4);
        Assert.Equal(150, hardware.LastWritten);
        Assert.Equal(FanMode.Manual, engine.Mode);
        Assert.Equal(1, log.CountEither("три подряд неудачных чтения", "three consecutive speed read failures"));
    }

    [Fact]
    public void TemperatureFaultKeepsTheSafeSpeedWithoutStorm()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        CountingLog log = new();
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 150, 3000));

        ec.Write(FakeEc.TempAddress, 200);
        Assert.True(WaitUntil(() => engine.HoldMode == "safe", 5000), "safe hold timeout");
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 180, 3000), "safe speed timeout");
        Assert.Equal(FanMode.Manual, engine.Mode);
        Assert.Equal("ec_error", engine.State.Error);

        int from = ec.Writes.Count;
        Thread.Sleep(3000);
        List<int> duties = DutyWrites(ec, from);
        Assert.InRange(duties.Count, 1, 8);
        Assert.True(duties.TrueForAll(value => value == 180), "записаны " + string.Join(",", duties));
        Assert.Equal(180, ec.LastWrittenDuty);
        Assert.Equal("safe", engine.HoldMode);

        ec.Temp = 50;
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 150, 5000), "target return timeout");
        Assert.Equal("poll", engine.HoldMode);
        Assert.Equal(FanMode.Manual, engine.Mode);
    }

    [Fact]
    public void SafeSpeedCatchesTheFirmwareRewriteWithinOnePollOnASlowProfile()
    {
        using FakeEc ec = new();
        ec.Temp = 50;
        CountingLog log = new();
        EngineProfile profile = HoldProfile();
        profile.RewriteIntervalMs = 1000;
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), log, EngineLimits.Default, profile, new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 150, 3000));

        ec.Write(FakeEc.TempAddress, 200);
        Assert.True(WaitUntil(() => engine.HoldMode == "safe", 5000), "safe hold timeout");
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 180, 3000), "safe speed timeout");

        int from = ec.Writes.Count;
        int samples = 0;
        int safeSamples = 0;
        long foreignRun = 0;
        long currentRun = 0;
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 3000)
        {
            int value = ec.Read(FakeEc.DutyAddress);
            samples++;
            if (value == 180)
            {
                safeSamples++;
                currentRun = 0;
            }
            else
            {
                currentRun += 10;
                if (currentRun > foreignRun)
                {
                    foreignRun = currentRun;
                }
            }

            Thread.Sleep(10);
        }

        int writes = DutyWrites(ec, from).Count;
        Assert.True(safeSamples * 10 >= samples * 9, "безопасных отсчётов " + safeSamples + " из " + samples);
        Assert.True(foreignRun <= 100, "чужое значение жило " + foreignRun + " мс");
        Assert.InRange(writes, 2, 12);
        Assert.Equal(180, ec.LastWrittenDuty);
        Assert.Equal(FanMode.Manual, engine.Mode);
    }

    [Fact]
    public void StopKeepsZeroWhileTheTemperatureIsUnknown()
    {
        using FakeEc ec = new();
        ec.Temp = 54;
        CountingLog log = new();
        EngineProfile profile = HoldProfile();
        profile.FanStop = new EngineProfile.FanStopSettings { Enabled = true, TempC = 57, HystC = 3, StartDuty = 30 };
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), log, EngineLimits.Default, profile, new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        engine.SetMode(FanMode.Curve);
        Assert.True(WaitUntil(() => engine.State.Stop, 5000), "stop timeout");
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 0, 3000), "zero stop timeout");

        int from = ec.Writes.Count;
        ec.FailReads = true;
        Thread.Sleep(2500);
        ec.FailReads = false;
        List<int> duties = DutyWrites(ec, from);
        Assert.True(duties.TrueForAll(value => value == 0), "записано " + string.Join(",", duties));
        Assert.True(engine.State.Stop);
        Assert.Equal(0, ec.LastWrittenDuty);
        Assert.Equal(FanMode.Curve, engine.Mode);
    }

    [Fact]
    public void FirmwareValueOneBelowTheTargetIsLearnedWithoutCorrectionStorm()
    {
        using FakeEc ec = new() { FirmwareDuty = 149, FirmwareRewriteMs = 300 };
        ec.Temp = 50;
        CountingLog log = new();
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty > 0));
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 150, 3000));
        Assert.True(WaitUntil(() => engine.DutyQuantum == -1, 9000), "quantum timeout");
        long corrections = engine.DutyCorrections;
        int from = ec.Writes.Count;
        Thread.Sleep(6000);
        List<int> duties = DutyWrites(ec, from);
        Assert.True(duties.Count <= 8, "записано " + duties.Count + ": " + string.Join(",", duties));
        Assert.Equal(corrections, engine.DutyCorrections);
        Assert.Equal(0, engine.RpmLosses);
        Assert.Equal(FanMode.Manual, engine.Mode);
        Assert.Equal(150, ec.LastWrittenDuty);
        Assert.True(duties.TrueForAll(value => value == 150), "записаны " + string.Join(",", duties));
    }

    static EngineProfile HoldProfile()
    {
        EngineProfile profile = EngineProfile.CreateBuiltin("quiet", 180);
        profile.FanStop.Enabled = false;
        profile.RewriteIntervalMs = 1000;
        profile.TempPollMs = 250;
        profile.RpmPollMs = 1000;
        profile.TempSmoothingSamples = 0;
        profile.SlewLimitPerSec = 0;
        return profile;
    }

    static List<int> DutyWrites(FakeEc ec, int from)
    {
        List<int> duties = new();
        IReadOnlyList<(int Address, int Value)> writes = ec.Writes;
        for (int index = Math.Max(0, from); index < writes.Count; index++)
        {
            if (writes[index].Address == FakeEc.DutyAddress)
            {
                duties.Add(writes[index].Value);
            }
        }

        return duties;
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

    sealed class MuteHardware : IFanHardware, ITransport, IDisposable
    {
        readonly Stopwatch _sinceWrite = Stopwatch.StartNew();
        readonly List<(int Address, int Value)> _writes = new();

        public int Foreign { get; init; } = 54;

        public Func<int, int>? Rpm { get; init; }

        public bool MuteReads { get; init; }

        public bool IsOpen { get; private set; } = true;

        public int LastWritten { get; private set; }

        public int WriteCount { get; private set; }

        public int DutyWrites { get; private set; }

        public int ReadRegister(int address)
        {
            return Read(address);
        }

        public bool WriteRegister(int address, int value)
        {
            return Write(address, value);
        }

        public bool Open(string modulePath, out string error)
        {
            error = string.Empty;
            IsOpen = true;
            return true;
        }

        public int Read(int address)
        {
            if (address == FakeEc.DutyAddress)
            {
                return MuteReads ? -1 : Foreign;
            }

            if (address == FakeEc.RpmHighAddress || address == FakeEc.RpmLowAddress)
            {
                int rpm = Rpm is null ? FakeEc.RpmFor(LastWritten) : Rpm(LastWritten);
                return address == FakeEc.RpmHighAddress ? (rpm >> 8) & 0xFF : rpm & 0xFF;
            }

            if (address == FakeEc.TempAddress)
            {
                return 50;
            }

            return 0;
        }

        public bool Write(int address, int value)
        {
            if (!IsOpen)
            {
                return false;
            }

            _writes.Add((address, value));
            WriteCount++;
            if (address == FakeEc.DutyAddress)
            {
                LastWritten = value;
                DutyWrites++;
                _sinceWrite.Restart();
            }

            return true;
        }

        public void Close()
        {
            IsOpen = false;
        }

        public void Dispose()
        {
            IsOpen = false;
        }
    }

    sealed class CountingLog : ILogSink
    {
        readonly List<string> _lines = new();

        public LogLevel Level { get; set; } = LogLevel.Debug;

        public IReadOnlyList<string> Lines
        {
            get
            {
                lock (_lines)
                {
                    return _lines.ToArray();
                }
            }
        }

        public int Count(string fragment)
        {
            int count = 0;
            foreach (string line in Lines)
            {
                if (line.Contains(fragment, StringComparison.Ordinal))
                {
                    count++;
                }
            }

            return count;
        }

        public int CountEither(string russian, string english)
        {
            return Count(russian) + Count(english);
        }

        public bool IsEnabled(LogLevel level)
        {
            return Level != LogLevel.Off && level <= Level;
        }

        public void Write(LogLevel level, string message)
        {
            lock (_lines)
            {
                _lines.Add(message);
            }
        }

        public void Flush()
        {
        }
    }
}
