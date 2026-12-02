using System.Diagnostics;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Logging;
using MiniFaner.Core.Transport;

namespace MiniFaner.Tests;

public sealed class LevelRegisterTests
{
    [Fact]
    public void FirmwareSpeedAboveTheHardLimitWithZeroRpmIsCorrected()
    {
        using FakeEc ec = new() { Temp = 50, FirmwareDuty = 229, RpmOverride = 0, FirmwareRewriteMs = 200 };
        CountingLog log = new();
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(120);

        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 180, 8000), "записано " + ec.LastWrittenDuty);
        Assert.True(log.CountEither("обороты равны нулю", "rpm is zero") >= 1);
        List<int> duties = DutyWrites(ec, 0);
        Assert.Contains(180, duties);
        Assert.DoesNotContain(duties, duty => duty > MachineModel.HardDutyCeiling);
    }

    [Fact]
    public void StalledRotorIsZeroedAndKickedBackToTheSafeSpeed()
    {
        using FakeEc ec = new() { Temp = 50, RpmOverride = 0 };
        CountingLog log = new();
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(150);

        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 150, 4000), "скорость " + ec.LastWrittenDuty);
        int from = ec.WriteCount;
        Assert.True(WaitUntil(() => DutyWrites(ec, from).Contains(0), 12000), "нулевой записи нет");
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 180, 4000), "после паузы " + ec.LastWrittenDuty);
        List<int> duties = DutyWrites(ec, from);
        Assert.Contains(180, duties);
        Assert.True(log.CountEither("обороты равны нулю", "rpm is zero") >= 1);
    }

    [Fact]
    public void HandOverWritesLevelSixAndTheHeldSpeed()
    {
        using FakeEc ec = new() { Temp = 60, FirmwareRewriteMs = 60000 };
        CountingLog log = new();
        using FanEngine engine = new(ec, ModelCatalog.CreateAm02(), log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(100);
        Assert.True(WaitUntil(() => ec.LastWrittenDuty == 100, 4000), "скорость " + ec.LastWrittenDuty);
        Thread.Sleep(1200);

        int from = ec.WriteCount;
        engine.SetMode(FanMode.Auto);
        Assert.True(WaitUntil(() => ec.WriteCount > from, 4000), "передачи нет");
        Thread.Sleep(300);
        Assert.Equal(100, ec.LastWrittenDuty);
        List<(int Address, int Value)> later = ec.Writes.Skip(from).ToList();
        Assert.Contains(later, write => write.Address == ModelRegisters.LevelPrimary && write.Value == 6);
        Assert.Contains(later, write => write.Address == FakeEc.DutyAddress && write.Value == 100);
        Assert.DoesNotContain(later, write => write.Address == ModelRegisters.LevelPrimary && write.Value == 0);
    }

    [Fact]
    public void LevelWriteFailureEscalatesToTheControlFailurePath()
    {
        MachineModel model = ModelCatalog.CreateAm02();
        FakeFanHardware hardware = new() { Temp = 50, WriteFailure = address => address == ModelRegisters.LevelPrimary };
        CountingLog log = new();
        using FanEngine engine = new(hardware, model, log, EngineLimits.Default, HoldProfile(), new SyncOptions());
        Assert.True(engine.Start(out string error), error);
        engine.SetMode(FanMode.Manual);
        engine.SetManualDuty(120);

        Assert.True(WaitUntil(() => engine.LevelWriteFailures >= 3, 8000), "попыток " + engine.LevelWriteFailures);
        Assert.True(WaitUntil(() => engine.Mode == FanMode.Auto, 8000), "режим " + engine.Mode);
        Assert.DoesNotContain(hardware.Writes, write => write.Address == model.DutyReg);
        Assert.True(log.CountEither("не удалась", "failed") >= 1);
    }

    static EngineProfile HoldProfile()
    {
        EngineProfile profile = EngineProfile.CreateBuiltin("quiet", 180);
        profile.FanStop.Enabled = false;
        profile.RewriteIntervalMs = 100;
        profile.TempPollMs = 250;
        profile.RpmPollMs = 250;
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
            if (writes[index].Address == ec.DutyRegister)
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

    sealed class CountingLog : ILogSink
    {
        readonly object _sync = new();
        readonly List<string> _lines = new();

        public LogLevel Level { get; set; } = LogLevel.Debug;

        public bool IsEnabled(LogLevel level)
        {
            return Level != LogLevel.Off && level <= Level;
        }

        public void Write(LogLevel level, string message)
        {
            lock (_sync)
            {
                _lines.Add(message ?? string.Empty);
            }
        }

        public void Flush()
        {
        }

        public int CountEither(string russian, string english)
        {
            lock (_sync)
            {
                int count = 0;
                foreach (string line in _lines)
                {
                    if (line.Contains(russian, StringComparison.Ordinal) || line.Contains(english, StringComparison.Ordinal))
                    {
                        count++;
                    }
                }

                return count;
            }
        }
    }
}
