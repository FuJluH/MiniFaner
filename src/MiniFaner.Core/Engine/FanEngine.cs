using System.Diagnostics;
using System.Globalization;
using System.Text;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Logging;
using MiniFaner.Core.Native;

namespace MiniFaner.Core.Engine;

public sealed class FanEngine : IDisposable
{
    const int TempFaultLimit = 3;
    const int ReadbackIntervalMs = 1000;
    const int CycleCapacity = 600;
    const int StopHoldMs = 1000;
    const int SafetyPollMs = 25;
    const int StopWriteFailLimit = 3;
    const int StopBlockReleaseTemp = 80;
    const int TempPollMinMs = 250;
    const int RpmPollMinMs = 250;
    const int SyncTempWarnMs = 850;
    const int ReadbackFailLimit = 3;
    const int ReadbackRecoveryGood = 5;
    const int ReadbackRecoveryQuietMs = 500;
    const int CorrectionWriteFailLimit = 3;
    const int CorrectionRateWindowMs = 1000;
    const int CorrectionRateLimit = 5;
    const int DutyQuantumTolerance = 2;
    const int CorrectionLogFirst = 20;
    const int CorrectionLogEvery = 100;
    const int SlowRecoveryMs = 10000;
    const int SlowRecoveryLimit = 10;
    const int LevelVerifyMs = 1000;
    const int CycleHeartbeatMs = 250;
    const int ReclaimWindowMs = 2000;
    const int ReclaimMinGapMs = 250;
    const int ReclaimMinHoldMs = 200;
    const int ForeignCountIntervalMs = 1000;
    const int ReclaimLogFirst = 5;
    const int ReclaimLogEvery = 60;
    const int RpmSettleMs = 900;
    const int RpmBandFloor = 300;
    const int RpmBandPercent = 12;
    const int RpmRampCapMs = 5000;
    const int RpmRampRiseFloor = 150;
    const int RpmRampRisePercent = 5;
    const int RpmConfirmSamples = 2;
    const int RpmSustainMs = 3000;
    const int RpmSeverePercent = 60;
    const int RpmTachSilentMs = 5000;
    const int RpmLossLogEvery = 10;
    const int WriteLogIntervalMs = 250;
    const int RepeatWriteFallbackMs = 900;
    const int BlindRewriteMs = 900;
    const int SafeWriteKeepaliveMs = 1000;
    const int RpmStartGraceMs = 4500;
    const int StopHoldLogIntervalMs = 10000;
    const int StopSpinDownMs = 10000;
    const int StopRpmPollMs = 20;
    const int IdleWakeMs = 60000;
    const int SafeWriteRetryMs = 10000;
    const int BusBusyLogDelayMs = 1000;
    const int StopBusHoldTimeoutMs = 2000;
    const int SummaryIntervalMs = 60000;
    const int VerdictUnknown = 0;
    const int VerdictLive = 1;
    const int VerdictEcho = 2;
    const int VerdictStale = 3;
    const int VerdictReclaim = 4;
    const string WriteReasonTargetChange = "target_change";
    const string WriteReasonDeviation = "deviation";
    const string WriteReasonCorrection = "correction";
    const string WriteReasonRpmLoss = "rpm_loss";
    const string WriteReasonGuard = "guard";
    const string WriteReasonStop = "stop";
    const string WriteReasonLevel = "level";
    const string WriteReasonKeepalive = "keepalive";
    const string WriteReasonRepeat = "repeat";
    const string WriteReasonRunaway = "runaway";
    const string WriteReasonRotorStall = "rotor_stall";
    const string WriteReasonHandover = "handover";
    const int StopJournalCapacity = 64;
    const int RotorStallWindowMs = 5000;
    const int RotorStallKickMs = 300;
    const int RotorStallRetryMs = 30000;
    const int RecoveryHoldMs = 5000;
    const int RotorStallMinDuty = 15;
    const int RunawayLogIntervalMs = 10000;
    const int HandOverCoolTempC = 45;
    const int RunawayRecoveryDuty = 180;
    static readonly int[] ReadbackBackoffMs = { 25, 50, 100, 250 };

    long _rotorStallSinceMs = -1;
    long _recoveryUntilMs = -1;
    long _rotorKickUntilMs = -1;
    long _lastRotorKickMs = -1;
    long _lastRunawayLogMs = -1;
    long _runawayEvents;
    long _rotorStallEvents;

    readonly IFanHardware _hardware;
    readonly MachineModel _model;
    readonly ILogSink _log;
    readonly EngineLimits _limits;
    readonly object _sync = new();
    readonly object _cycleSync = new();
    readonly object _writeSync = new();
    readonly object _latencySync = new();
    readonly ManualResetEventSlim _firstCycle = new(false);
    readonly CancellationTokenSource _cts = new();
    readonly ManualResetEventSlim _wake = new(false);
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly List<(long TimestampMs, int Temperature)> _tempWindow = new();
    readonly object _tempSync = new();
    readonly EngineCycle?[] _cycles = new EngineCycle?[CycleCapacity];
    readonly SyncOptions _syncOptions;

    Thread? _thread;
    EngineProfile _profile;
    volatile FanMode _mode = FanMode.Curve;
    int _manualDuty = 60;
    FanMode _guardPreviousMode = FanMode.Curve;
    int _guardPreviousManualDuty = 60;
    volatile bool _guard;
    bool _hardRelease;
    FanState _state = FanState.Empty;
    int _temp = -1;
    int _rpm = -1;
    int _duty = -1;
    int _readbackDuty = -1;
    int _target = -1;
    double _lastDecisionTemp = -1;
    volatile bool _decisionReset = true;
    int _lastWritten = -1;
    double _slewRemainder;
    int _cycleTarget = -1;
    int _cycleWritten = -1;
    int _cycleCount;
    int _cycleNext;
    long _lastGoodWriteMs = -1;
    long _dutyMismatches;
    long _readbackChecks;
    int _writeFailures;
    long _levelWriteFailures;
    int _readFailures;
    bool _tempFault;
    bool _released;
    string? _error;
    long _iterations;
    volatile bool _disposed;
    volatile bool _telemetryDemand = true;
    volatile bool _idleActive;
    bool _idleLogged;
    bool _stopActive;
    long _stopExitAtMs = -1;
    bool _stopBlocked;
    int _lastNonZeroDuty;
    long _stopEntries;
    long _stopExitLimit;
    long _stopExitGuard;
    long _stopExitWriteFail;
    long _stopExitMode;
    long _stopWriteFailures;
    int _stopWriteStreak;
    long _lastStopLogMs = -1;
    int _lastStopLogTemp = int.MinValue;
    long _dutyCorrections;
    long _stopCorrections;
    long _correctionRateStartMs = -1;
    int _correctionRateCount;
    int _correctionWriteStreak;
    int _readbackErrors;
    int _readbackGoodStreak;
    long _lastReadErrorMs = -1;
    long _busSkips;
    volatile bool _sensorUntrusted;
    bool _blindWarned;
    volatile bool _timerFallback;
    bool _slowPoll;
    int _slowPollMs;
    bool _slowWarned;
    long _slowWindowStartMs = -1;
    int _slowWindowCount;
    long _nextBlindWriteMs;
    int _dutyQuantumAsked = -1;
    int _dutyQuantumRealised = -1;
    bool _dutyQuantumLogged;
    long _dutyQuantumSuppressed;
    long _lastLevelCheckMs = -1;
    long _levelCorrections;
    readonly double[] _correctionLatencyMs = new double[32];
    int _correctionLatencyNext;
    int _correctionLatencyCount;
    double _correctionLatencyMin = double.MaxValue;
    double _correctionLatencyMax;
    double _correctionLatencyTotal;
    long _missedDeadlines;
    bool _timerHighResolution;
    bool _holdPriorityRaised;
    bool _holdWasActive;
    int _lastInputTemp = int.MinValue;
    int _lastInputRpm = int.MinValue;
    int _lastInputMode = -1;
    int _lastInputManual = int.MinValue;
    bool _lastInputGuard;
    bool _lastInputStop;
    bool _lastInputReleased;
    bool _lastInputForce;
    int _lastInputWritten = int.MinValue;
    string _lastInputProfileName = string.Empty;
    long _lastPublishMs = -1;
    bool _forceWrite;
    int _cycleIntervalMs = EngineProfile.RewriteIntervalMin;
    bool _holdAdviceLogged;
    int _holdAdviceIntervalMs;
    long _lastRecordedMs = -1;
    int _lastRecordedWritten = int.MinValue;
    int _lastRecordedTarget = int.MinValue;
    int _lastRecordedReadback = int.MinValue;
    int _lastRecordedTemp = int.MinValue;
    int _lastRecordedRpm = int.MinValue;
    bool _lastRecordedGuard;
    bool _lastRecordedStop;
    string _lastRecordedProfile = string.Empty;
    int _verdict;
    long _dutyReassertions;
    long _readbackForeign;
    long _rpmLosses;
    long _rpmCheckAtMs = -1;
    int _rpmCheckDuty = -1;
    int _rpmCheckBefore = -1;
    int _rpmLastDutyBefore = -1;
    long _rpmCheckArmMs = -1;
    long _rpmStartGraceUntilMs = -1;
    int _rpmFailStreak;
    long _rpmLowSinceMs = -1;
    int _rpmZeroHits;
    long _rpmUnreadableSinceMs = -1;
    bool _rpmUnverifiedLogged;
    long _lastMatchMs = -1;
    long _mismatchSeenMs = -1;
    long _lastStopTempLogMs = -1;
    long _stopPollLastMs = -1;
    long _stopPollIntervalMs = -1;
    long _stopPollMinMs = -1;
    long _stopPollMaxMs = -1;
    long _stopPollSumMs;
    long _stopPollCount;
    long _stopForeignMaxMs = -1;
    long _stopEnteredMs = -1;
    int _stopRpmMax = -1;
    long _stopRpmSamples;
    long _busBusySinceMs = -1;
    long _busGoodSinceMs = -1;
    bool _busBusyLogged;
    long _lastSafeWriteMs = -1;
    int _stopLimitTemp = -1;
    bool _stopBusHeld;
    bool _stopBusHoldFailed;
    readonly long[] _stopJournalAt = new long[StopJournalCapacity];
    readonly int[] _stopJournalReg = new int[StopJournalCapacity];
    readonly int[] _stopJournalValue = new int[StopJournalCapacity];
    readonly string[] _stopJournalPath = new string[StopJournalCapacity];
    readonly bool[] _stopJournalOk = new bool[StopJournalCapacity];
    int _stopJournalHead;
    int _stopJournalCount;
    long _stopJournalLastMs = -1;
    long _stopJournalDropped;
    long _lastReclaimMs = -1;
    long _lastForeignMs = -1;
    long _reclaims;
    double _reclaimPeriodMs;
    long _rpmHighLogged;
    long _lastWriteLogMs = -1;
    long _lastRepeatLogMs = -1;
    long _writeLogSuppressed;
    long _summaryAtMs = -1;
    long _summaryChecks;
    long _summaryMismatches;
    long _summaryCorrections;
    long _summaryStopCorrections;
    long _summaryReassertions;
    long _summaryRpmLosses;
    long _summaryRpmSum;
    long _summaryRpmSamples;
    long _rpmSum;
    long _rpmSamples;

    public FanEngine(IFanHardware hardware, MachineModel model, ILogSink log, EngineLimits limits, EngineProfile profile, SyncOptions? sync = null)
    {
        _hardware = hardware;
        _model = model;
        _log = log;
        _limits = limits;
        _profile = profile;
        _syncOptions = sync ?? new SyncOptions();
        _manualDuty = Math.Clamp(Math.Max(limits.MinDuty, EngineProfile.DutyMinFloor), EngineProfile.DutyMinFloor, EngineProfile.DutyMaxCeiling);
    }

    public MachineModel Model => _model;

    public bool IsRunning => _thread is { IsAlive: true };

    public FanState State => Volatile.Read(ref _state);

    public FanMode Mode => _mode;

    public int ManualDuty => _manualDuty;

    public string ProfileName => Volatile.Read(ref _profile).Name;

    public bool Guarded => _guard;

    public long DutyCorrections => Interlocked.Read(ref _dutyCorrections);

    public long StopCorrections => Interlocked.Read(ref _stopCorrections);

    public bool TimerHighResolution => _timerHighResolution;

    public long MissedDeadlines => Interlocked.Read(ref _missedDeadlines);

    public double CorrectionLatencyAverageMs
    {
        get
        {
            lock (_latencySync)
            {
                return _correctionLatencyCount == 0 ? 0 : _correctionLatencyTotal / _correctionLatencyCount;
            }
        }
    }

    public bool TimerFallback => _timerFallback;

    public bool SensorUntrusted => _sensorUntrusted;

    public int DutyQuantum => _dutyQuantumAsked >= 0 && _dutyQuantumRealised >= 0 ? _dutyQuantumRealised - _dutyQuantumAsked : 0;

    public long DutyQuantumSuppressed => Interlocked.Read(ref _dutyQuantumSuppressed);

    public string ReadbackVerdict => VerdictName(_verdict);

    public long DutyReassertions => Interlocked.Read(ref _dutyReassertions);

    public long RpmLosses => Interlocked.Read(ref _rpmLosses);

    public long ReadbackForeign => Interlocked.Read(ref _readbackForeign);

    public long Reclaims => Interlocked.Read(ref _reclaims);

    public long ReclaimPeriodMs => (long)Math.Round(_reclaimPeriodMs);

    public string HoldMode
    {
        get
        {
            if (_timerFallback)
            {
                return "timer";
            }

            if (_released)
            {
                return "safe";
            }

            if (_sensorUntrusted)
            {
                return "untrusted";
            }

            if (!_syncOptions.Enabled)
            {
                return "off";
            }

            if (_stopActive)
            {
                return "stopped";
            }

            if (_slowPoll)
            {
                return "slow";
            }

            return "poll";
        }
    }

    public int HoldPollMs => _cycleIntervalMs;

    public long LevelCorrections => Interlocked.Read(ref _levelCorrections);

    public long BusSkips => Interlocked.Read(ref _busSkips);

    public double CorrectionLatencyMinMs
    {
        get
        {
            lock (_latencySync)
            {
                return _correctionLatencyCount == 0 ? 0 : _correctionLatencyMin;
            }
        }
    }

    public double CorrectionLatencyMaxMs
    {
        get
        {
            lock (_latencySync)
            {
                return _correctionLatencyCount == 0 ? 0 : _correctionLatencyMax;
            }
        }
    }

    public double CorrectionLatencyMedianMs
    {
        get
        {
            lock (_latencySync)
            {
                if (_correctionLatencyCount == 0)
                {
                    return 0;
                }

                double[] copy = new double[_correctionLatencyCount];
                int start = (_correctionLatencyNext - _correctionLatencyCount + _correctionLatencyMs.Length) % _correctionLatencyMs.Length;
                for (int i = 0; i < copy.Length; i++)
                {
                    copy[i] = _correctionLatencyMs[(start + i) % _correctionLatencyMs.Length];
                }

                Array.Sort(copy);
                int middle = copy.Length / 2;
                return copy.Length % 2 == 0 ? (copy[middle - 1] + copy[middle]) / 2.0 : copy[middle];
            }
        }
    }

    public string? LastError => _error;

    public long Iterations => Interlocked.Read(ref _iterations);

    public bool IsIdle => _idleActive;

    public bool TelemetryDemand => _telemetryDemand;

    public void SetTelemetryDemand(bool demand)
    {
        bool changed = _telemetryDemand != demand;
        _telemetryDemand = demand;
        if (changed)
        {
            _wake.Set();
        }
    }

    public long LastGoodWriteMs => Interlocked.Read(ref _lastGoodWriteMs);

    public long DutyMismatches => Interlocked.Read(ref _dutyMismatches);

    public long ReadbackChecks => Interlocked.Read(ref _readbackChecks);

    public int WriteFailures => _writeFailures;

    public long LevelWriteFailures => Interlocked.Read(ref _levelWriteFailures);

    public bool StopActive => _stopActive;

    public long StopEntries => Interlocked.Read(ref _stopEntries);

    public long StopExitLimit => Interlocked.Read(ref _stopExitLimit);

    public long StopExitGuard => Interlocked.Read(ref _stopExitGuard);

    public long StopExitWriteFail => Interlocked.Read(ref _stopExitWriteFail);

    public long StopExitMode => Interlocked.Read(ref _stopExitMode);

    public long StopWriteFailures => Interlocked.Read(ref _stopWriteFailures);

    public EngineCycle? LatestCycle
    {
        get
        {
            lock (_cycleSync)
            {
                if (_cycleCount == 0)
                {
                    return null;
                }

                return _cycles[(_cycleNext - 1 + CycleCapacity) % CycleCapacity];
            }
        }
    }

    public EngineCycle? Snapshot => LatestCycle;

    public IReadOnlyList<EngineCycle> RecentCycles
    {
        get
        {
            lock (_cycleSync)
            {
                if (_cycleCount == 0)
                {
                    return Array.Empty<EngineCycle>();
                }

                EngineCycle[] snapshot = new EngineCycle[_cycleCount];
                int start = (_cycleNext - _cycleCount + CycleCapacity) % CycleCapacity;
                for (int i = 0; i < _cycleCount; i++)
                {
                    snapshot[i] = _cycles[(start + i) % CycleCapacity]!;
                }

                return snapshot;
            }
        }
    }

    public bool Start(out string error)
    {
        error = string.Empty;
        lock (_sync)
        {
            if (_thread != null)
            {
                error = "already_running";
                return false;
            }

            _profile.Normalize(_model.MaxDuty);
            List<string> syncWarnings = _syncOptions.Normalize();
            foreach (string warning in syncWarnings)
            {
                _log.Info("синхронизация: " + warning);
            }

            ResetTemperatureWindow();
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "minifaner-engine",
            };
            ApplyThreadPriority(_profile.ThreadPriority, _thread);
            _thread.Start();
        }

        if (!_firstCycle.Wait(3000))
        {
            error = "engine_start_timeout";
            _log.Error("движок: первый такт не выполнен за 3 с");
            return false;
        }

        _log.Info(_syncOptions.Enabled
            ? L.F("движок: удержание скорости по обратному чтению 0x{0}, опрос {1} мс", "engine: speed hold by read-back of 0x{0}, poll {1} ms", _model.DutyReg.ToString("X4"), _syncOptions.EffectivePollMs)
            : L.T("движок: удержание по обратному чтению выключено, запись по таймеру профиля", "engine: read-back hold disabled, writing on the profile timer"));
        _log.Info("движок: запущен, профиль «" + _profile.Name + "», модель " + _model.Id);
        return true;
    }

    public void Stop()
    {
        try
        {
            StopCore();
        }
        finally
        {
            HandOver(WriteReasonHandover);
        }
    }

    void StopCore()
    {
        EngineProfile stopping = Volatile.Read(ref _profile);
        if (_stopActive)
        {
            _stopActive = false;
            _stopWriteStreak = 0;
            int safe = SafeStopDuty(stopping);
            bool shutdownOk;
            lock (_writeSync)
            {
                shutdownOk = WriteLevelDuty(safe, "shutdown");
            }

            JournalStopWrite(_model.DutyReg, safe, "shutdown", shutdownOk, _clock.ElapsedMilliseconds);
            _lastWritten = safe;
            _duty = safe;
            _cycleWritten = safe;
            _lastNonZeroDuty = safe;
            _stopBlocked = true;
            _log.Info(L.F("стоп: при остановке движка записана безопасная скорость {0} ({1} %)", "stop: on engine stop the safe speed {0} ({1} %) was written", safe, EngineProfile.PercentOfDuty(safe)));
            ReleaseStopBusHold();
        }

        if (_cts.IsCancellationRequested)
        {
            return;
        }

        try
        {
            _cts.Cancel();
        }
        catch
        {
        }

        _wake.Set();
        Thread? thread = _thread;
        if (thread == null || !thread.IsAlive)
        {
            _log.Info("движок: остановлен, поток уже завершён");
            return;
        }

        if (thread.Join(1500))
        {
            _log.Info("движок: остановлен, поток завершён, запись прекращена");
            return;
        }

        _log.Error("движок: поток не завершился за 1500 мс, запись может продолжаться");
    }

    public void ApplyProfile(EngineProfile profile)
    {
        List<string> warnings = profile.Normalize(_model.MaxDuty);
        foreach (string warning in warnings)
        {
            _log.Info("профиль «" + profile.Name + "»: " + warning);
        }

        Volatile.Write(ref _profile, profile);
        long nowApply = _clock.ElapsedMilliseconds;
        bool keepStop = _stopActive && StopStillApplies(profile);
        if (_stopActive && !keepStop)
        {
            ExitStop(profile, nowApply, "profile");
        }

        if (keepStop)
        {
            _stopWriteStreak = 0;
            _lastStopLogMs = -1;
            _stopLimitTemp = profile.FanStop != null ? profile.FanStop.TempC : _stopLimitTemp;
            _log.Info(L.F("стоп: профиль «{0}» применён, остановка сохранена, temp={1} °C, limit={2} °C", "stop: profile '{0}' applied, the stop is kept, temp={1} C, limit={2} C", profile.Name, _temp, _stopLimitTemp));
        }

        if (!_stopActive)
        {
            ReleaseStopBusHold();
        }

        _stopExitAtMs = -1;
        _stopBlocked = false;
        _stopWriteStreak = 0;
        RequestDecisionReset();
        ResetTemperatureWindow();
        _slewRemainder = 0;
        _sensorUntrusted = false;
        _readbackErrors = 0;
        _correctionWriteStreak = 0;
        _correctionRateStartMs = -1;
        _correctionRateCount = 0;
        _timerFallback = false;
        _readbackGoodStreak = 0;
        _lastReadErrorMs = -1;
        _slowPoll = false;
        _slowPollMs = _syncOptions.EffectivePollMs;
        _slowWindowStartMs = -1;
        _slowWindowCount = 0;
        _dutyQuantumAsked = -1;
        _dutyQuantumRealised = -1;
        _dutyQuantumSuppressed = 0;
        _nextBlindWriteMs = 0;
        _forceWrite = true;
        _blindWarned = false;
        _rpmHighLogged = 0;
        _rpmCheckAtMs = -1;
        _rpmCheckDuty = -1;
        _rpmCheckBefore = -1;
        _rpmLastDutyBefore = -1;
        _rpmCheckArmMs = -1;
        _rpmFailStreak = 0;
        _rpmLowSinceMs = -1;
        _rpmZeroHits = 0;
        _rpmUnreadableSinceMs = -1;
        _rpmUnverifiedLogged = false;
        _lastMatchMs = -1;
        _mismatchSeenMs = -1;
        _lastStopTempLogMs = -1;
        _stopPollLastMs = -1;
        _stopPollIntervalMs = -1;
        _stopPollMinMs = -1;
        _stopPollMaxMs = -1;
        _stopPollSumMs = 0;
        _stopPollCount = 0;
        _stopForeignMaxMs = -1;
        _stopEnteredMs = -1;
        _stopRpmMax = -1;
        _stopRpmSamples = 0;
        _busBusySinceMs = -1;
        _busGoodSinceMs = -1;
        _busBusyLogged = false;
        _lastSafeWriteMs = -1;
        _stopBusHoldFailed = false;
        ResetStopJournal();
        _rpmStartGraceUntilMs = -1;
        _lastReclaimMs = -1;
        _lastForeignMs = -1;
        _lastRepeatLogMs = -1;
        _rotorStallSinceMs = -1;
        _rotorKickUntilMs = -1;
        _lastRotorKickMs = -1;
        _lastRunawayLogMs = -1;
        _recoveryUntilMs = -1;
        Thread? thread = _thread;
        if (thread != null)
        {
            try
            {
                ApplyThreadPriority(profile.ThreadPriority, thread);
            }
            catch
            {
            }
        }

        _wake.Set();
        _log.Info("движок: применён профиль «" + profile.Name + "», интервал записи " + profile.RewriteIntervalMs + " мс");
    }

    public void SetMode(FanMode mode)
    {
        bool rejected = false;
        FanMode previous;
        lock (_sync)
        {
            previous = _mode;
            EngineProfile profile = Volatile.Read(ref _profile);
            if (_guard && _temp > GuardReleaseTemp(profile))
            {
                if (mode != FanMode.Auto)
                {
                    rejected = true;
                }

                _mode = FanMode.Auto;
            }
            else
            {
                _mode = mode;
            }
        }

        _wake.Set();
        if (_mode == FanMode.Auto && previous != FanMode.Auto)
        {
            HandOver(WriteReasonHandover);
        }

        RequestDecisionReset();
        _recoveryUntilMs = -1;
        if (rejected)
        {
            _log.Error("защита: переключение режима отклонено, температура " + _temp + " °C не ниже порога защиты, остаётся «Авто»");
            return;
        }

        _log.Info("движок: режим переключён на «" + FanModes.ToRussian(mode) + "»");
    }

    public void SetManualDuty(int duty)
    {
        int min = Math.Clamp(Math.Max(_limits.MinDuty, EngineProfile.DutyMinFloor), EngineProfile.DutyMinFloor, EngineProfile.DutyMaxCeiling);
        int max = Math.Clamp(Math.Min(_limits.MaxDuty, EngineProfile.DutyMaxCeiling), min, EngineProfile.DutyMaxCeiling);
        int clamped = Math.Clamp(duty, min, max);
        lock (_sync)
        {
            _manualDuty = clamped;
            if (_mode == FanMode.Curve)
            {
                _mode = FanMode.Manual;
            }

            _recoveryUntilMs = -1;
        }

        _wake.Set();
        _log.Info(L.F("движок: ручная скорость {0} ({1} %)", "engine: manual speed {0} ({1} %)", clamped, EngineProfile.PercentOfDuty(clamped)));
    }

    static bool IsFixedGuard(EngineProfile profile)
    {
        return string.Equals(profile.OnGuard, "fixed", StringComparison.OrdinalIgnoreCase);
    }

    static bool IsPerformanceProfile(EngineProfile profile)
    {
        if (string.Equals(EngineProfile.BuiltinId(profile.Name), "performance", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        List<CurvePoint>? curve = profile.Curve;
        if (curve == null || curve.Count == 0)
        {
            return false;
        }

        foreach (CurvePoint point in curve)
        {
            if (point.DutyFraction < 0.999)
            {
                return false;
            }
        }

        return true;
    }

    static ThreadPriority PriorityFor(string priority)
    {
        switch ((priority ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "high":
                return ThreadPriority.Highest;
            case "abovenormal":
                return ThreadPriority.AboveNormal;
            default:
                return ThreadPriority.Normal;
        }
    }

    void ApplyHoldPriority(bool holding)
    {
        if (holding == _holdPriorityRaised)
        {
            return;
        }

        Thread? thread = _thread;
        if (thread == null || !thread.IsAlive)
        {
            return;
        }

        _holdPriorityRaised = holding;
        try
        {
            thread.Priority = holding ? ThreadPriority.AboveNormal : PriorityFor(Volatile.Read(ref _profile).ThreadPriority);
        }
        catch
        {
        }
    }

    static void ApplyThreadPriority(string priority, Thread thread)
    {
        thread.Priority = PriorityFor(priority);
    }

    bool ShouldIdle()
    {
        return _mode == FanMode.Auto && !_telemetryDemand && !_stopActive && !_guard && !SafeWriteActive();
    }

    void EnterIdle()
    {
        _idleActive = true;
        ApplyHoldPriority(false);
        if (!_firstCycle.IsSet)
        {
            _firstCycle.Set();
        }

        if (_idleLogged)
        {
            return;
        }

        _idleLogged = true;
        _log.Info(L.T("движок: режим «Авто» без подключённых клиентов, опрос EC остановлен", "engine: Auto mode with no clients, EC polling stopped"));
    }

    void LeaveIdle()
    {
        if (!_idleActive)
        {
            return;
        }

        _idleActive = false;
        if (!_idleLogged)
        {
            return;
        }

        _idleLogged = false;
        _log.Info(L.T("движок: простой закончен, опрос EC возобновлён", "engine: idle finished, EC polling resumed"));
    }

    void Run()
    {
        using SmfTimer timer = new();
        timer.Reset(EngineProfile.RewriteIntervalMin);
        _timerHighResolution = timer.HighResolution;
        long nextTemp = 0;
        long nextRpm = 0;
        long nextPoll = 0;
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                PumpBusRelease();
                EngineProfile profile = Volatile.Read(ref _profile);
                long nowMs = _clock.ElapsedMilliseconds;
                Interlocked.Exchange(ref _missedDeadlines, timer.MissedDeadlines);
                if (ShouldIdle())
                {
                    _wake.Reset();
                    if (ShouldIdle())
                    {
                        EnterIdle();
                        _wake.Wait(IdleWakeMs, _cts.Token);
                        Interlocked.Increment(ref _iterations);
                        continue;
                    }
                }

                LeaveIdle();
                bool holding = HoldActive();
                ApplyHoldPriority(holding);
                if (holding != _holdWasActive)
                {
                    long limit = nowMs + _syncOptions.EffectivePollMs;
                    if (nextPoll > limit)
                    {
                        nextPoll = limit;
                    }

                    _holdWasActive = holding;
                }

                bool safety = _stopActive || _guard || SafeWriteActive();
                if (safety && nowMs >= nextPoll)
                {
                    PollDuty(nowMs);
                    nextPoll = NextDeadline(nextPoll, nowMs, PollIntervalMs());
                }

                if (nowMs >= nextTemp)
                {
                    ReadTemperature(profile, nowMs);
                    nextTemp = NextDeadline(nextTemp, nowMs, TemperatureIntervalMs(profile));
                }

                if (nowMs >= nextRpm)
                {
                    ReadRpm();
                    nextRpm = NextDeadline(nextRpm, nowMs, RpmIntervalMs(profile));
                }

                TrackRpmVisibility(nowMs);
                TrackRotorStall(nowMs);

                VerifyLevel(nowMs);
                if (!safety && nowMs >= nextPoll)
                {
                    PollDuty(nowMs);
                    nextPoll = NextDeadline(nextPoll, nowMs, PollIntervalMs());
                }

                _cycleIntervalMs = LoopIntervalMs(profile);
                bool dirty = ControlDue(profile, nowMs);
                if (dirty || nowMs - _lastPublishMs >= 1000)
                {
                    if (dirty)
                    {
                        _cycleTarget = -1;
                        _cycleWritten = -1;
                        TrackHoldTemperatureAdvice(profile);
                        Control(profile, nowMs);
                    }

                    Publish(nowMs);
                    RecordCycle(profile);
                    _lastPublishMs = nowMs;
                }

                LogSummary(nowMs);
                Interlocked.Increment(ref _iterations);
                if (!_firstCycle.IsSet)
                {
                    _firstCycle.Set();
                }

                int waitMs = safety ? (int)Math.Max(0, nextPoll - _clock.ElapsedMilliseconds) : LoopIntervalMs(profile);
                timer.Wait(waitMs, _cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _error = "engine_failed";
            _log.Exception("движок: аварийное завершение цикла", ex);
            Publish(_clock.ElapsedMilliseconds);
        }
        finally
        {
            ReleaseStopBusHold();
            PumpBusRelease();
            HandOver(WriteReasonHandover);
        }
    }

    void ReadTemperature(EngineProfile profile, long nowMs)
    {
        int value = _hardware.ReadRegister(_model.TempReg);
        if (value < 5 || value > 115)
        {
            _readFailures++;
            _temp = -1;
            _tempFault = _readFailures >= TempFaultLimit;
            ResetTemperatureWindow();
            if (_readFailures == 1 || _readFailures % 100 == 0)
            {
                _log.Error("движок: недостоверная температура " + value + ", попыток " + _readFailures);
            }

            if (_readFailures >= TempFaultLimit && !_released)
            {
                if (_stopActive)
                {
                    if (_lastStopTempLogMs < 0 || nowMs - _lastStopTempLogMs >= StopHoldLogIntervalMs)
                    {
                        _lastStopTempLogMs = nowMs;
                        _log.Info(L.T("стоп: температура недостоверна, нулевая скорость удерживается", "stop: temperature is unreliable, zero speed is held"));
                    }
                }
                else
                {
                    _released = true;
                    _lastSafeWriteMs = -1;
                    int safeDuty = MaxWriteDuty(profile);
                    _log.Error(L.F("движок: нет достоверной температуры, пишется безопасная скорость {0} ({1} %) до восстановления связи", "engine: no trustworthy temperature, writing the safe speed {0} ({1} %) until the link recovers", safeDuty, EngineProfile.PercentOfDuty(safeDuty)));
                }
            }

            _error = "ec_error";
            return;
        }

        _readFailures = 0;
        _tempFault = false;
        if (_hardware is IBusContention busState && busState.LastReadBusTimeout)
        {
            MarkBusBusy(nowMs);
        }
        else
        {
            MarkBusGood(nowMs);
        }

        if (_error == "ec_error")
        {
            _error = null;
        }

        if (_released)
        {
            _released = false;
            if (_busBusySinceMs < 0)
            {
                _forceWrite = true;
                _log.Info("движок: связь с EC восстановлена, управление возвращено");
            }
        }

        _temp = value;
        int samples = Math.Clamp(profile.TempSmoothingSamples, 0, EngineProfile.SmoothingMax);
        if (samples <= 1)
        {
            ResetTemperatureWindow();
            return;
        }

        int intervalMs = TemperatureIntervalMs(profile);
        long windowMs = Math.Max((long)samples * intervalMs, EngineProfile.RewriteIntervalMin);
        long cutoff = nowMs - windowMs;
        lock (_tempSync)
        {
            _tempWindow.Add((nowMs, value));
            int expired = 0;
            while (expired < _tempWindow.Count && _tempWindow[expired].TimestampMs < cutoff)
            {
                expired++;
            }

            if (expired > 0)
            {
                _tempWindow.RemoveRange(0, expired);
            }
        }
    }

    double SmoothedTemperature()
    {
        lock (_tempSync)
        {
            if (_tempWindow.Count == 0)
            {
                return _temp;
            }

            int sum = 0;
            foreach (var sample in _tempWindow)
            {
                sum += sample.Temperature;
            }

            return (double)sum / _tempWindow.Count;
        }
    }

    void ReadRpm()
    {
        if (!_model.HasTachometer)
        {
            _rpm = -1;
            return;
        }

        RpmSpec spec = _model.Rpm;
        int high = _hardware.ReadRegister(spec.HiAddr);
        int low = _hardware.ReadRegister(spec.LoAddr);
        if (high < 0 || low < 0)
        {
            _rpm = -1;
            return;
        }

        _rpm = spec.Decode(high, low);
        long rpmNow = _clock.ElapsedMilliseconds;
        if (_stopActive && _stopEnteredMs >= 0 && rpmNow - _stopEnteredMs >= StopSpinDownMs)
        {
            _stopRpmSamples++;
            if (_rpm > _stopRpmMax)
            {
                _stopRpmMax = _rpm;
            }
        }

        if (HoldActive())
        {
            _rpmSum += _rpm;
            _rpmSamples++;
        }

        EvaluateRpmCheck(rpmNow);
    }

    static long NextDeadline(long deadline, long nowMs, int intervalMs)
    {
        long next = deadline + intervalMs;
        if (next <= nowMs)
        {
            next = nowMs + intervalMs;
        }

        return next;
    }

    bool HoldActive()
    {
        return PollingActive() && !_sensorUntrusted;
    }

    bool InputsDirty(EngineProfile profile)
    {
        bool dirty = _decisionReset
            || _temp != _lastInputTemp
            || _rpm != _lastInputRpm
            || (int)_mode != _lastInputMode
            || _manualDuty != _lastInputManual
            || _guard != _lastInputGuard
            || _stopActive != _lastInputStop
            || _released != _lastInputReleased
            || _forceWrite != _lastInputForce
            || _lastWritten != _lastInputWritten
            || !string.Equals(profile.Name, _lastInputProfileName, StringComparison.Ordinal);
        _lastInputTemp = _temp;
        _lastInputRpm = _rpm;
        _lastInputMode = (int)_mode;
        _lastInputManual = _manualDuty;
        _lastInputGuard = _guard;
        _lastInputStop = _stopActive;
        _lastInputReleased = _released;
        _lastInputForce = _forceWrite;
        _lastInputWritten = _lastWritten;
        _lastInputProfileName = profile.Name;
        return dirty;
    }

    bool PollingActive()
    {
        if (!_syncOptions.Enabled || _timerFallback)
        {
            return false;
        }

        return _mode != FanMode.Auto && !_released && !_stopActive;
    }

    bool ControlDue(EngineProfile profile, long nowMs)
    {
        if (InputsDirty(profile))
        {
            return true;
        }

        if (!PollingActive())
        {
            return true;
        }

        if (_stopActive || _stopExitAtMs >= 0 || _cycleTarget != _cycleWritten)
        {
            return true;
        }

        if (!_sensorUntrusted)
        {
            return false;
        }

        if (nowMs < _nextBlindWriteMs)
        {
            return false;
        }

        _nextBlindWriteMs = nowMs + Math.Max(profile.RewriteIntervalMs, EngineProfile.RewriteIntervalMin);
        return true;
    }

    bool SafeWriteActive()
    {
        return _released && _mode != FanMode.Auto;
    }

    int LoopIntervalMs(EngineProfile profile)
    {
        if (PollingActive() || SafeWriteActive() || _stopActive || _guard)
        {
            return PollIntervalMs();
        }

        return Math.Clamp(profile.RewriteIntervalMs, EngineProfile.RewriteIntervalMin, EngineProfile.RewriteIntervalMax);
    }

    int TemperatureIntervalMs(EngineProfile profile)
    {
        return Math.Max(profile.TempPollMs, TempPollMinMs);
    }

    int RpmIntervalMs(EngineProfile profile)
    {
        if (_stopActive && _model.HasTachometer)
        {
            return StopRpmPollMs;
        }

        return Math.Max(profile.RpmPollMs, RpmPollMinMs);
    }

    void TrackHoldTemperatureAdvice(EngineProfile profile)
    {
        if (!HoldActive())
        {
            _holdAdviceLogged = false;
            _holdAdviceIntervalMs = 0;
            return;
        }

        int interval = TemperatureIntervalMs(profile);
        if (interval != _holdAdviceIntervalMs)
        {
            _holdAdviceIntervalMs = interval;
            _holdAdviceLogged = false;
        }

        if (interval <= SyncTempWarnMs || _holdAdviceLogged)
        {
            return;
        }

        _holdAdviceLogged = true;
        _log.Info(L.F("опрос температуры {0} мс при удержании скорости — защита и кривая реагируют медленнее, рекомендуется 850 мс или чаще", "temperature poll {0} ms while holding the speed — protection and the curve react slower, 850 ms or faster is recommended", interval));
    }

    long RepeatGapMs()
    {
        if (_reclaimPeriodMs > 0)
        {
            return Math.Max(250, (long)Math.Round(_reclaimPeriodMs));
        }

        return RepeatWriteFallbackMs;
    }

    int PollIntervalMs()
    {
        if (_stopActive || _guard || SafeWriteActive())
        {
            return SafetyPollMs;
        }

        if (!PollingActive() && !_stopActive && !_guard && !SafeWriteActive())
        {
            return ReadbackIntervalMs;
        }

        if (_readbackErrors > 0)
        {
            int index = Math.Min(_readbackErrors - 1, ReadbackBackoffMs.Length - 1);
            return ReadbackBackoffMs[index];
        }

        return _slowPoll ? _slowPollMs : _syncOptions.EffectivePollMs;
    }

    bool BusTimedOut()
    {
        return _hardware is IBusContention contention && contention.LastReadBusTimeout;
    }

    void ObserveStopPoll(long nowMs)
    {
        if (!_stopActive)
        {
            return;
        }

        if (_stopPollLastMs >= 0)
        {
            long interval = Math.Max(0, nowMs - _stopPollLastMs);
            _stopPollIntervalMs = interval;
            if (_stopPollMinMs < 0 || interval < _stopPollMinMs)
            {
                _stopPollMinMs = interval;
            }

            if (interval > _stopPollMaxMs)
            {
                _stopPollMaxMs = interval;
            }

            _stopPollSumMs += interval;
            _stopPollCount++;
        }

        _stopPollLastMs = nowMs;
    }

    bool WriteRegisterLogged(int register, int value, string path)
    {
        bool ok = _hardware.WriteRegister(register, value);
        if (_stopActive)
        {
            JournalStopWrite(register, value, path, ok, _clock.ElapsedMilliseconds);
        }

        return ok;
    }

    void JournalStopWrite(int register, int value, string path, bool ok, long nowMs)
    {
        long delta = _stopJournalLastMs >= 0 ? Math.Max(0, nowMs - _stopJournalLastMs) : 0;
        _stopJournalLastMs = nowMs;
        if (_stopJournalCount >= StopJournalCapacity)
        {
            _stopJournalDropped++;
            return;
        }

        int slot = (_stopJournalHead + _stopJournalCount) % StopJournalCapacity;
        _stopJournalAt[slot] = delta;
        _stopJournalReg[slot] = register;
        _stopJournalValue[slot] = value;
        _stopJournalPath[slot] = path;
        _stopJournalOk[slot] = ok;
        _stopJournalCount++;
    }

    long StopJournalWrites => _stopJournalCount + _stopJournalDropped;

    string StopJournalText()
    {
        if (StopJournalWrites == 0)
        {
            return L.T("записей не было", "no writes");
        }

        StringBuilder text = new();
        for (int index = 0; index < _stopJournalCount; index++)
        {
            int slot = (_stopJournalHead + index) % StopJournalCapacity;
            if (index > 0)
            {
                text.Append("; ");
            }

            text.Append("0x").Append(_stopJournalReg[slot].ToString("X4")).Append('=').Append(_stopJournalValue[slot].ToString(CultureInfo.InvariantCulture));
            text.Append(" (").Append(_stopJournalPath[slot]).Append(", +").Append(_stopJournalAt[slot].ToString(CultureInfo.InvariantCulture)).Append(L.T(" мс", " ms"));
            if (!_stopJournalOk[slot])
            {
                text.Append(L.T(", сбой", ", failed"));
            }

            text.Append(')');
        }

        if (_stopJournalDropped > 0)
        {
            text.Append(L.T("; отброшено ", "; dropped ")).Append(_stopJournalDropped.ToString(CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    void ResetStopJournal()
    {
        _stopJournalHead = 0;
        _stopJournalCount = 0;
        _stopJournalLastMs = -1;
        _stopJournalDropped = 0;
    }

    bool Recovering(long nowMs)
    {
        if (_recoveryUntilMs < 0)
        {
            return false;
        }

        if (_rpm > 0 || nowMs >= _recoveryUntilMs)
        {
            _recoveryUntilMs = -1;
            return false;
        }

        return true;
    }

    void HandleRunaway(long nowMs, int value)
    {
        if (Recovering(nowMs))
        {
            if (_lastGoodWriteMs < 0 || nowMs - _lastGoodWriteMs >= RepeatGapMs())
            {
                WriteDutyValue(RunawayRecoveryDuty, nowMs, WriteReasonRunaway, true);
            }

            return;
        }

        long events = Interlocked.Increment(ref _runawayEvents);

        if (WriteDutyValue(RunawayRecoveryDuty, nowMs, WriteReasonRunaway, true))
        {
            _recoveryUntilMs = nowMs + RecoveryHoldMs;
        }

        if (events > 1 && _lastRunawayLogMs >= 0 && nowMs - _lastRunawayLogMs < RunawayLogIntervalMs)
        {
            return;
        }

        _lastRunawayLogMs = nowMs;
        _log.Error(L.F("движок: прошивка выставила скорость {0} выше предела {1} при нулевых оборотах, записано {2} ({3} %), температура {4} °C, событий {5}", "engine: firmware set speed {0} above the {1} limit with zero rpm, wrote {2} ({3} %), temperature {4} C, events {5}", value, MachineModel.HardDutyCeiling, RunawayRecoveryDuty, EngineProfile.PercentOfDuty(RunawayRecoveryDuty), _temp, events));
    }

    void TrackRotorStall(long nowMs)
    {
        if (_rotorKickUntilMs >= 0)
        {
            if (nowMs < _rotorKickUntilMs)
            {
                return;
            }

            _rotorKickUntilMs = -1;
            if (WriteDutyValue(RunawayRecoveryDuty, nowMs, WriteReasonRotorStall))
            {
                _recoveryUntilMs = nowMs + RecoveryHoldMs;
                _log.Error(L.F("движок: после паузы записана скорость {0} ({1} %), температура {2} °C", "engine: after the pause speed {0} ({1} %) was written, temperature {2} C", RunawayRecoveryDuty, EngineProfile.PercentOfDuty(RunawayRecoveryDuty), _temp));
            }

            _rotorStallSinceMs = nowMs;
            return;
        }

        if (!_model.HasTachometer || _stopActive || _released || (!HoldActive() && !_guard) || _lastWritten < RotorStallMinDuty || _rpm != 0)
        {
            _rotorStallSinceMs = -1;
            return;
        }

        int stalled = _lastWritten;
        if (_rotorStallSinceMs < 0)
        {
            _rotorStallSinceMs = nowMs;
            return;
        }

        if (nowMs - _rotorStallSinceMs < RotorStallWindowMs)
        {
            return;
        }

        if (_lastRotorKickMs >= 0 && nowMs - _lastRotorKickMs < RotorStallRetryMs)
        {
            _rotorStallSinceMs = nowMs;
            return;
        }

        _lastRotorKickMs = nowMs;
        _rotorStallSinceMs = -1;
        if (!WriteDutyValue(0, nowMs, WriteReasonRotorStall))
        {
            return;
        }

        _rotorKickUntilMs = nowMs + RotorStallKickMs;
        long events = Interlocked.Increment(ref _rotorStallEvents);
        _log.Error(L.F("движок: обороты равны нулю при скорости {0} ({1} %) дольше {2} мс, скорость обнулена на {3} мс, затем {4} ({5} %), температура {6} °C, повторов {7}", "engine: rpm is zero at speed {0} ({1} %) for more than {2} ms, speed zeroed for {3} ms, then {4} ({5} %), temperature {6} C, repeats {7}", stalled, EngineProfile.PercentOfDuty(stalled), RotorStallWindowMs, RotorStallKickMs, RunawayRecoveryDuty, EngineProfile.PercentOfDuty(RunawayRecoveryDuty), _temp, events));
    }

    void PollDuty(long nowMs)
    {
        ObserveStopPoll(nowMs);
        EvaluateSlowPoll(nowMs);
        int value = _hardware.ReadRegister(_model.DutyReg);
        if (value < 0)
        {
            if (BusTimedOut())
            {
                long skips = Interlocked.Increment(ref _busSkips);
                if (skips == 1 || skips % 100 == 0)
                {
                    _log.Info(L.F("движок: шина EC занята ({2}), опрос скорости 0x{0} пропущен, пропусков {1}", "engine: EC bus busy ({2}), speed poll of 0x{0} skipped, skips {1}", _model.DutyReg.ToString("X4"), skips, BusHolderText()));
                }

                return;
            }

            _lastReadErrorMs = nowMs;
            _readbackGoodStreak = 0;
            _readbackErrors++;
            if (_sensorUntrusted || _readbackErrors >= ReadbackFailLimit)
            {
                BlindWrite(nowMs);
            }

            if (_readbackErrors == 1 || _readbackErrors % 100 == 0)
            {
                _log.Error(L.F("движок: чтение скорости 0x{0} не удалось, попыток {1}", "engine: speed read of 0x{0} failed, attempts {1}", _model.DutyReg.ToString("X4"), _readbackErrors));
            }

            if (_readbackErrors >= ReadbackFailLimit && !_sensorUntrusted)
            {
                _sensorUntrusted = true;
                _log.Error(L.T("движок: три подряд неудачных чтения скорости, обратное чтение недостоверно, опрос продолжается с паузой", "engine: three consecutive speed read failures, read-back untrusted, polling continues with a pause"));
            }

            return;
        }

        _readbackErrors = 0;
        _readbackGoodStreak++;
        _blindWarned = false;
        if (_sensorUntrusted && _readbackGoodStreak >= ReadbackRecoveryGood && nowMs - _lastReadErrorMs >= ReadbackRecoveryQuietMs)
        {
            _sensorUntrusted = false;
            _log.Info(L.T("движок: обратное чтение скорости восстановлено, удержание продолжено", "engine: speed read-back restored, hold resumed"));
        }

        _readbackDuty = value;
        if (!_stopActive && value > MachineModel.HardDutyCeiling && _rpm == 0)
        {
            HandleRunaway(nowMs, value);
            return;
        }

        if (_mode == FanMode.Auto || _lastWritten < 0 || (_released && !_stopActive) || _rotorKickUntilMs >= 0)
        {
            return;
        }

        Interlocked.Increment(ref _readbackChecks);
        int expected = ExpectedDuty(_lastWritten);
        bool exactOnly = _stopActive || _lastWritten <= 0;
        if (value == _lastWritten || (!exactOnly && (value == expected || QuantumExplains(value))))
        {
            _lastMatchMs = nowMs;
            _mismatchSeenMs = -1;
            ConfirmLive();
            if (value != _lastWritten)
            {
                Interlocked.Increment(ref _dutyQuantumSuppressed);
            }

            return;
        }

        bool reclaimed = !_stopActive && _lastWritten > 0 && _lastMatchMs >= 0 && nowMs - _lastMatchMs <= ReclaimWindowMs && _lastGoodWriteMs >= 0 && nowMs - _lastGoodWriteMs >= ReclaimMinHoldMs;
        if (reclaimed)
        {
            CountReclaim(nowMs, value);
            if (_lastForeignMs < 0 || nowMs - _lastForeignMs >= ForeignCountIntervalMs)
            {
                _lastForeignMs = nowMs;
                Interlocked.Increment(ref _readbackForeign);
            }
        }

        Interlocked.Increment(ref _dutyMismatches);
        if (_mismatchSeenMs < 0)
        {
            _mismatchSeenMs = nowMs;
        }

        if (!HoldActive() && !_stopActive && !_guard)
        {
            return;
        }

        if (_stopActive)
        {
            long stopDelay = _mismatchSeenMs >= 0 ? Math.Max(0, nowMs - _mismatchSeenMs) : 0;
            if (_mismatchSeenMs >= 0)
            {
                RecordCorrectionLatency(stopDelay);
            }

            _mismatchSeenMs = -1;
            if (reclaimed)
            {
                Interlocked.Increment(ref _dutyReassertions);
            }

            if (!WriteStopZero(_profile, nowMs, true))
            {
                return;
            }

            if (_stopPollIntervalMs > _stopForeignMaxMs)
            {
                _stopForeignMaxMs = _stopPollIntervalMs;
            }

            long stopCorrections = Interlocked.Increment(ref _stopCorrections);
            if (stopCorrections <= CorrectionLogFirst || stopCorrections % CorrectionLogEvery == 0)
            {
                _log.Info(L.F("коррекция остановки: задержка {0} мс, прочитано {1}, коррекций остановки {2}", "stop correction: delay {0} ms, read {1}, stop corrections {2}", stopDelay, value, stopCorrections));
            }

            return;
        }

        int target = _lastWritten;
        bool tracking = _lastMatchMs >= 0 && nowMs - _lastMatchMs <= ReclaimWindowMs;
        long gap = tracking ? _syncOptions.EffectivePollMs : RepeatGapMs();
        if (target < 0 || (_lastGoodWriteMs >= 0 && nowMs - _lastGoodWriteMs < gap))
        {
            return;
        }

        RegisterCorrectionAttempt(nowMs, tracking);
        if (!WriteDutyValue(target, nowMs, WriteReasonCorrection))
        {
            return;
        }

        long delayMs = _mismatchSeenMs >= 0 ? Math.Max(0, nowMs - _mismatchSeenMs) : 0;
        if (_mismatchSeenMs >= 0)
        {
            RecordCorrectionLatency(delayMs);
        }

        _mismatchSeenMs = -1;
        if (reclaimed)
        {
            Interlocked.Increment(ref _dutyReassertions);
        }

        if (_stopActive)
        {
            long stopCorrections = Interlocked.Increment(ref _stopCorrections);
            if (stopCorrections <= CorrectionLogFirst || stopCorrections % CorrectionLogEvery == 0)
            {
                _log.Info(L.F("коррекция остановки: задержка {0} мс, прочитано {1}, коррекций остановки {2}", "stop correction: delay {0} ms, read {1}, stop corrections {2}", delayMs, value, stopCorrections));
            }

            return;
        }

        long corrections = Interlocked.Increment(ref _dutyCorrections);
        if (corrections <= CorrectionLogFirst || corrections % CorrectionLogEvery == 0)
        {
            _log.Info(L.F("коррекция скорости: с начала работы {0} мс, задержка {1} мс, цель {2} ({3} %), прочитано {4} ({5} %), температура {6} °C, обороты {7}, коррекций {8}", "speed correction: uptime {0} ms, delay {1} ms, target {2} ({3} %), read {4} ({5} %), temperature {6} C, rpm {7}, corrections {8}", nowMs, delayMs, target, EngineProfile.PercentOfDuty(target), value, EngineProfile.PercentOfDuty(value), _temp, _rpm, corrections));
        }
    }

    void BlindWrite(long nowMs)
    {
        if (_mode == FanMode.Auto || _stopActive || _released || _lastWritten <= 0)
        {
            return;
        }

        if (_lastGoodWriteMs >= 0 && nowMs - _lastGoodWriteMs < BlindRewriteMs)
        {
            return;
        }

        int target = Math.Clamp(_lastWritten, EngineProfile.DutyMinFloor, EngineProfile.DutyMaxCeiling);
        int min = MinWriteDuty(_profile);
        int max = Math.Max(min, MaxWriteDuty(_profile));
        target = Math.Clamp(target, min, max);
        if (!WriteDutyValue(target, nowMs, WriteReasonKeepalive))
        {
            return;
        }

        if (!_blindWarned)
        {
            _blindWarned = true;
            _log.Error(L.F("движок: обратное чтение недостоверно, скорость {0} ({1} %) переписывается вслепую, чтобы прошивка не забрала вентилятор", "engine: read-back untrusted, speed {0} ({1} %) is rewritten blindly so the firmware does not take the fan over", target, EngineProfile.PercentOfDuty(target)));
        }
    }

    void CountReclaim(long nowMs, int value)
    {
        if (_lastReclaimMs >= 0 && nowMs - _lastReclaimMs < ReclaimMinGapMs)
        {
            return;
        }

        long held = _lastMatchMs >= 0 ? nowMs - _lastMatchMs : -1;
        long period = _lastReclaimMs >= 0 ? nowMs - _lastReclaimMs : -1;
        _lastReclaimMs = nowMs;
        UpdateReclaimPeriod(period);
        long reclaims = Interlocked.Increment(ref _reclaims);
        int target = _lastWritten;
        if (reclaims <= ReclaimLogFirst || reclaims % ReclaimLogEvery == 0)
        {
            string periodText = ReclaimPeriodText(period);
            string heldText = held >= 0 ? held.ToString(CultureInfo.InvariantCulture) : L.T("неизвестно", "unknown");
            _log.Info(L.F("движок: прошивка вернула свою скорость в 0x{0} — цель {1} ({2} %), прочитано {3} ({4} %), держалось {5} мс, период {6}, обороты {7}, ожидалось {8} для цели и {9} для прочитанного, температура {10} °C", "engine: the firmware put its own speed back into 0x{0} - target {1} ({2} %), read {3} ({4} %), held {5} ms, period {6}, rpm {7}, expected {8} for the target and {9} for the read value, temp {10} C", _model.DutyReg.ToString("X4"), target, EngineProfile.PercentOfDuty(target), value, EngineProfile.PercentOfDuty(value), heldText, periodText, _rpm, ExpectedRpm(target), ExpectedRpm(value), _temp));
        }
    }

    string ReclaimPeriodText(long period)
    {
        if (_reclaimPeriodMs > 0)
        {
            return L.T("около " + ReclaimPeriodMs.ToString(CultureInfo.InvariantCulture) + " мс", "about " + ReclaimPeriodMs.ToString(CultureInfo.InvariantCulture) + " ms");
        }

        if (period > 0)
        {
            return L.T("около " + period.ToString(CultureInfo.InvariantCulture) + " мс, первое измерение", "about " + period.ToString(CultureInfo.InvariantCulture) + " ms, first measurement");
        }

        return L.T("пока не измерен", "not measured yet");
    }

    void UpdateReclaimPeriod(long period)
    {
        if (period <= 0)
        {
            return;
        }

        double alpha = _syncOptions.PeriodEma;
        if (alpha <= 0 || alpha > 1)
        {
            alpha = 0.15;
        }

        _reclaimPeriodMs = _reclaimPeriodMs <= 0 ? period : _reclaimPeriodMs + ((period - _reclaimPeriodMs) * alpha);
    }


    void SetVerdict(int verdict)
    {
        _verdict = verdict;
    }

    void TrackRpmVisibility(long nowMs)
    {
        if (!_model.HasTachometer || !HoldActive() || _rpm >= 0)
        {
            _rpmUnreadableSinceMs = -1;
            _rpmUnverifiedLogged = false;
            return;
        }

        if (_rpmUnreadableSinceMs < 0)
        {
            _rpmUnreadableSinceMs = nowMs;
            return;
        }

        if (!_rpmUnverifiedLogged && nowMs - _rpmUnreadableSinceMs >= RpmTachSilentMs)
        {
            _rpmUnverifiedLogged = true;
            _log.Info(L.F("движок: обороты не читаются {0} мс при удержании — соответствие скорости проверить нельзя", "engine: rpm unreadable for {0} ms while holding - the speed cannot be verified", nowMs - _rpmUnreadableSinceMs));
        }
    }

    static string RpmCauseText(int rpm, int rpmBefore, int duty, int dutyBefore, bool risingLow)
    {
        if (rpm == 0)
        {
            return "no_airflow";
        }

        if (risingLow)
        {
            return "ramp";
        }

        if (rpmBefore > 0 && rpm == rpmBefore && dutyBefore >= 0 && Math.Abs(duty - dutyBefore) >= 20)
        {
            return "tach_stale";
        }

        return "ec_reclaim";
    }

    void ConfirmLive()
    {
        if (_verdict == VerdictUnknown)
        {
            SetVerdict(VerdictLive);
        }
    }

    void ArmRpmCheck(long nowMs, int duty)
    {
        if (!_model.HasTachometer || !HoldActive())
        {
            _rpmCheckAtMs = -1;
            ResetRpmEpisode();
            return;
        }

        bool newEpisode = _rpmCheckArmMs < 0 || Math.Abs(duty - _rpmCheckDuty) > DutyQuantumTolerance;
        if (!newEpisode && _rpmCheckAtMs >= 0)
        {
            return;
        }

        if (newEpisode)
        {
            if (_rpmCheckDuty >= 0)
            {
                _rpmLastDutyBefore = _rpmCheckDuty;
            }

            ResetRpmEpisode();
            _rpmCheckArmMs = nowMs;
        }

        _rpmCheckAtMs = nowMs + RpmSettleMs;
        _rpmCheckDuty = duty;
        _rpmCheckBefore = _rpm;
    }

    void ResetRpmEpisode()
    {
        _rpmCheckArmMs = -1;
        _rpmFailStreak = 0;
        _rpmLowSinceMs = -1;
        _rpmZeroHits = 0;
    }

    void EvaluateRpmCheck(long nowMs)
    {
        if (_rpmCheckAtMs < 0 || nowMs < _rpmCheckAtMs)
        {
            return;
        }

        _rpmCheckAtMs = -1;
        if (!HoldActive())
        {
            ResetRpmEpisode();
            return;
        }

        int duty = _rpmCheckDuty;
        int expected = ExpectedRpm(duty);
        if (duty < 0 || expected <= 0)
        {
            ArmRpmCheck(nowMs, _lastWritten);
            return;
        }

        if (_rpm < 0)
        {
            ArmRpmCheck(nowMs, duty);
            return;
        }

        if (_rpmStartGraceUntilMs > nowMs)
        {
            _rpmFailStreak = 0;
            _rpmZeroHits = 0;
            _rpmLowSinceMs = -1;
            ArmRpmCheck(nowMs, duty);
            return;
        }

        int band = Math.Max(RpmBandFloor, expected * RpmBandPercent / 100);
        int delta = _rpm - expected;
        if (Math.Abs(delta) <= band)
        {
            _rpmFailStreak = 0;
            _rpmLowSinceMs = -1;
            _rpmZeroHits = 0;
            ArmRpmCheck(nowMs, duty);
            return;
        }

        int rise = Math.Max(RpmRampRiseFloor, expected * RpmRampRisePercent / 100);
        bool risingLow = delta < 0 && _rpm > _rpmCheckBefore + rise;
        long armMs = _rpmCheckArmMs >= 0 ? _rpmCheckArmMs : nowMs;
        if (risingLow && nowMs - armMs < RpmRampCapMs)
        {
            _rpmFailStreak = 0;
            ArmRpmCheck(nowMs, duty);
            return;
        }

        if (delta > 0)
        {
            LogHighRpm(duty, expected, band, delta);
            ArmRpmCheck(nowMs, duty);
            return;
        }

        _rpmZeroHits = _rpm == 0 ? _rpmZeroHits + 1 : 0;
        _rpmFailStreak++;
        bool sustained = _rpmLowSinceMs >= 0 && nowMs - _rpmLowSinceMs >= RpmSustainMs;
        if (_rpmFailStreak < RpmConfirmSamples && !sustained)
        {
            _log.Info(L.F("движок: обороты вне допуска {0} из {1} проверок — ниже нормы, цель {2} ({3} %), обороты {4}, ожидалось {5} ± {6}, температура {7} °C", "engine: rpm out of band on {0} of {1} checks - below the band, target {2} ({3} %), rpm {4}, expected {5} +/- {6}, temp {7} C", _rpmFailStreak, RpmConfirmSamples, duty, EngineProfile.PercentOfDuty(duty), _rpm, expected, band, _temp));
            ArmRpmCheck(nowMs, duty);
            return;
        }

        if (_rpm < expected * RpmSeverePercent / 100)
        {
            if (_rpmLowSinceMs < 0)
            {
                _rpmLowSinceMs = nowMs;
            }
        }
        else
        {
            _rpmLowSinceMs = -1;
        }

        string cause = RpmCauseText(_rpm, _rpmCheckBefore, duty, _rpmLastDutyBefore, risingLow);
        long losses = Interlocked.Increment(ref _rpmLosses);
        if (losses == 1 || losses % RpmLossLogEvery == 0)
        {
            long age = _lastGoodWriteMs >= 0 ? nowMs - _lastGoodWriteMs : -1;
            long lowMs = _rpmLowSinceMs >= 0 ? nowMs - _rpmLowSinceMs : -1;
            _log.Info(L.F("движок: потеря оборотов — цель {0} ({1} %), прочитано {2} ({3} %), обороты были {4}, стали {5}, ожидалось {6} ± {7}, удержание {8} мс, ниже нормы {9} мс, температура {10} °C, причина {11}, потерь {12}", "engine: rpm loss - target {0} ({1} %), read {2} ({3} %), rpm was {4}, now {5}, expected {6} +/- {7}, hold age {8} ms, below band {9} ms, temp {10} C, cause {11}, losses {12}", duty, EngineProfile.PercentOfDuty(duty), _readbackDuty, EngineProfile.PercentOfDuty(_readbackDuty), _rpmCheckBefore, _rpm, expected, band, age, lowMs, _temp, cause, losses));
        }

        sustained = _rpmLowSinceMs >= 0 && nowMs - _rpmLowSinceMs >= RpmSustainMs;
        if (sustained || _rpmZeroHits >= RpmConfirmSamples)
        {
            ForceAutoMode(L.T("движок: обороты вне допуска дольше трёх секунд или дважды нулевые, управление отпущено прошивке", "engine: rpm stayed out of band for more than three seconds or hit zero twice, control released to firmware"));
            return;
        }

        ArmRpmCheck(nowMs, duty);
    }

    void LogHighRpm(int duty, int expected, int band, int delta)
    {
        long high = Interlocked.Increment(ref _rpmHighLogged);
        if (high > ReclaimLogFirst && high % ReclaimLogEvery != 0)
        {
            return;
        }

        _log.Info(L.F("движок: обороты выше допуска — цель {0} ({1} %), обороты {2} на {3} выше ожидаемых {4} ± {5}, прочитано {6} ({7} %), температура {8} °C, случаев {9}", "engine: rpm above the band - target {0} ({1} %), rpm {2} is {3} above the expected {4} +/- {5}, read {6} ({7} %), temp {8} C, cases {9}", duty, EngineProfile.PercentOfDuty(duty), _rpm, delta, expected, band, _readbackDuty, EngineProfile.PercentOfDuty(_readbackDuty), _temp, high));
    }


    int ExpectedRpm(int duty)
    {
        List<int[]> map = _model.DutyMap;
        if (map.Count == 0 || duty < 0)
        {
            return -1;
        }

        int[] first = map[0];
        if (duty <= first[0])
        {
            return first[1];
        }

        int[] last = map[^1];
        if (duty >= last[0])
        {
            return last[1];
        }

        for (int i = 1; i < map.Count; i++)
        {
            int[] right = map[i];
            if (duty > right[0])
            {
                continue;
            }

            int[] left = map[i - 1];
            int span = right[0] - left[0];
            if (span <= 0)
            {
                return right[1];
            }

            double ratio = (double)(duty - left[0]) / span;
            return (int)Math.Round(left[1] + ((right[1] - left[1]) * ratio));
        }

        return last[1];
    }

    void LogWrite(int value, int previous, string reason, long busUs, long nowMs)
    {
        if (reason == WriteReasonDeviation)
        {
            return;
        }

        if (reason == WriteReasonRepeat)
        {
            if (_lastRepeatLogMs >= 0 && nowMs - _lastRepeatLogMs < SummaryIntervalMs)
            {
                Interlocked.Increment(ref _writeLogSuppressed);
                return;
            }

            _lastRepeatLogMs = nowMs;
        }

        if (_lastWriteLogMs >= 0 && nowMs - _lastWriteLogMs < WriteLogIntervalMs)
        {
            Interlocked.Increment(ref _writeLogSuppressed);
            return;
        }

        _lastWriteLogMs = nowMs;
        long suppressed = Interlocked.Read(ref _writeLogSuppressed);
        if (reason == WriteReasonStop)
        {
            _log.Info(L.F("запись остановки: 0x{0}={1}, причина: {2}, было {3}, шина {4} мкс, обороты {5}, подавлено {6}", "stop write: 0x{0}={1}, reason: {2}, was {3}, bus {4} us, rpm {5}, suppressed {6}", _model.DutyReg.ToString("X4"), value, ReasonText(reason), previous, busUs, _rpm, suppressed));
            return;
        }

        _log.Info(L.F("запись скорости: 0x{0}={1} ({2} %), причина: {3}, было {4}, шина {5} мкс, обороты {6}, подавлено {7}", "speed write: 0x{0}={1} ({2} %), reason: {3}, was {4}, bus {5} us, rpm {6}, suppressed {7}", _model.DutyReg.ToString("X4"), value, EngineProfile.PercentOfDuty(value), ReasonText(reason), previous, busUs, _rpm, suppressed));
    }

    static string ReasonText(string reason)
    {
        return reason switch
        {
            WriteReasonGuard => L.T("защита", "guard"),
            WriteReasonStop => L.T("остановка", "stop"),
            WriteReasonDeviation => L.T("расхождение", "deviation"),
            WriteReasonCorrection => L.T("коррекция", "correction"),
            WriteReasonRpmLoss => L.T("расхождение после возврата", "deviation_after_reclaim"),
            WriteReasonLevel => L.T("уровень", "level"),
            WriteReasonKeepalive => L.T("вслепую", "keepalive"),
            WriteReasonRepeat => L.T("повтор", "repeat"),
            WriteReasonRunaway => L.T("предел прошивки", "firmware_limit"),
            WriteReasonRotorStall => L.T("остановка ротора", "rotor_stall"),
            WriteReasonHandover => L.T("передача управления", "handover"),
            _ => L.T("смена цели", "target_change"),
        };
    }

    static string VerdictName(int verdict)
    {
        return verdict switch
        {
            VerdictLive => "live",
            VerdictEcho => "echo",
            VerdictStale => "stale",
            VerdictReclaim => "reclaim",
            _ => "unknown",
        };
    }

    static string VerdictText(int verdict)
    {
        return verdict switch
        {
            VerdictLive => L.T("достоверное", "live"),
            VerdictEcho => L.T("эхо", "echo"),
            VerdictStale => L.T("замороженное", "stale"),
            VerdictReclaim => L.T("возврат прошивкой", "firmware reclaim"),
            _ => L.T("неизвестно", "unknown"),
        };
    }

    void LogSummary(long nowMs)
    {
        if (_summaryAtMs < 0)
        {
            _summaryAtMs = nowMs;
            SnapshotSummary();
            return;
        }

        if (nowMs - _summaryAtMs < SummaryIntervalMs)
        {
            return;
        }

        long seconds = (nowMs - _summaryAtMs) / 1000;
        long checks = Interlocked.Read(ref _readbackChecks) - _summaryChecks;
        long mismatches = Interlocked.Read(ref _dutyMismatches) - _summaryMismatches;
        long corrections = Interlocked.Read(ref _dutyCorrections) - _summaryCorrections;
        long reassertions = Interlocked.Read(ref _dutyReassertions) - _summaryReassertions;
        long stopCorrections = Interlocked.Read(ref _stopCorrections) - _summaryStopCorrections;
        long losses = Interlocked.Read(ref _rpmLosses) - _summaryRpmLosses;
        long samples = _rpmSamples - _summaryRpmSamples;
        long sum = _rpmSum - _summaryRpmSum;
        int average = samples > 0 ? (int)(sum / samples) : -1;
        _summaryAtMs = nowMs;
        SnapshotSummary();
        _log.Info(L.F("движок: итог {0} с — проверок {1}, расхождений {2}, коррекций {3} (остановки {4}), перезаписей {5}, потерь оборотов {6}, средние обороты {7}, вердикт чтения {8}", "engine: {0} s summary - checks {1}, mismatches {2}, corrections {3} (stop {4}), reassertions {5}, rpm losses {6}, average rpm {7}, read-back verdict {8}", seconds, checks, mismatches, corrections, stopCorrections, reassertions, losses, average, VerdictName(_verdict)));
        if (_stopPollCount > 0)
        {
            long averagePoll = _stopPollSumMs / _stopPollCount;
            _log.Info(L.F("стоп: интервал опроса {0}-{1} мс, средний {2} мс, чужое значение до {3} мс, коррекций остановки {4}", "stop: poll interval {0}-{1} ms, average {2} ms, foreign value up to {3} ms, stop corrections {4}", Math.Max(0, _stopPollMinMs), _stopPollMaxMs, averagePoll, _stopForeignMaxMs, stopCorrections));
            _log.Info(L.F("стоп: записи EC {0}: {1}", "stop: EC writes {0}: {1}", StopJournalWrites.ToString(CultureInfo.InvariantCulture), StopJournalText()));
            ResetStopJournal();
            if (_model.HasTachometer && _stopRpmSamples > 0)
            {
                _log.Info(L.F("стоп: обороты после выбега макс {0}, выборок {1}", "stop: rpm after spin-down max {0}, samples {1}", _stopRpmMax, _stopRpmSamples));
                _stopRpmMax = -1;
                _stopRpmSamples = 0;
            }

            _stopPollLastMs = -1;
            _stopPollIntervalMs = -1;
            _stopPollMinMs = -1;
            _stopPollMaxMs = -1;
            _stopPollSumMs = 0;
            _stopPollCount = 0;
            _stopForeignMaxMs = -1;
        }
    }

    void SnapshotSummary()
    {
        _summaryChecks = Interlocked.Read(ref _readbackChecks);
        _summaryMismatches = Interlocked.Read(ref _dutyMismatches);
        _summaryCorrections = Interlocked.Read(ref _dutyCorrections);
        _summaryStopCorrections = Interlocked.Read(ref _stopCorrections);
        _summaryReassertions = Interlocked.Read(ref _dutyReassertions);
        _summaryRpmLosses = Interlocked.Read(ref _rpmLosses);
        _summaryRpmSum = _rpmSum;
        _summaryRpmSamples = _rpmSamples;
    }

    int ExpectedDuty(int requested)
    {
        return requested >= 0 && requested == _dutyQuantumAsked ? _dutyQuantumRealised : requested;
    }

    bool QuantumExplains(int value)
    {
        if (_lastWritten < 0)
        {
            return false;
        }

        if (_lastWritten < 2 * DutyQuantumTolerance)
        {
            return false;
        }

        int delta = value - _lastWritten;
        if (delta == 0 || Math.Abs(delta) > DutyQuantumTolerance)
        {
            return false;
        }

        LearnDutyQuantum(_lastWritten, value);
        return true;
    }

    void LearnDutyQuantum(int asked, int realised)
    {
        if (asked < 2 * DutyQuantumTolerance)
        {
            return;
        }

        if (_dutyQuantumAsked == asked && _dutyQuantumRealised == realised)
        {
            return;
        }

        _dutyQuantumAsked = asked;
        _dutyQuantumRealised = realised;
        if (_dutyQuantumLogged)
        {
            return;
        }

        _dutyQuantumLogged = true;
        _log.Info(L.F("регистр 0x{0} не принимает значение {1}: записано {1}, прочитано {2} — коррекция учитывает округление", "register 0x{0} does not accept {1}: wrote {1}, read {2} - the correction accounts for rounding", _model.DutyReg.ToString("X4"), asked, realised));
    }

    void RecordCorrectionLatency(double latency)
    {
        lock (_latencySync)
        {
            _correctionLatencyMs[_correctionLatencyNext] = latency;
            _correctionLatencyNext = (_correctionLatencyNext + 1) % _correctionLatencyMs.Length;
            if (_correctionLatencyCount < _correctionLatencyMs.Length)
            {
                _correctionLatencyCount++;
            }

            _correctionLatencyTotal += latency;
            if (_correctionLatencyCount == 1 || latency < _correctionLatencyMin)
            {
                _correctionLatencyMin = latency;
            }

            if (latency > _correctionLatencyMax)
            {
                _correctionLatencyMax = latency;
            }
        }
    }

    void RegisterCorrectionAttempt(long nowMs, bool tracking)
    {
        _slowWindowCount++;
        if (!tracking)
        {
            return;
        }

        if (_correctionRateStartMs < 0 || nowMs - _correctionRateStartMs >= CorrectionRateWindowMs)
        {
            _correctionRateStartMs = nowMs;
            _correctionRateCount = 0;
        }

        _correctionRateCount++;
        if (_correctionRateCount <= CorrectionRateLimit)
        {
            return;
        }

        _correctionRateStartMs = nowMs;
        _correctionRateCount = 0;
        _slowWindowStartMs = nowMs;
        if (_slowPoll)
        {
            _slowPollMs = Math.Min(_slowPollMs * 2, SyncOptions.PollMax);
            return;
        }

        _slowPoll = true;
        _slowPollMs = Math.Min(_syncOptions.EffectivePollMs * 2, SyncOptions.PollMax);
        if (!_slowWarned)
        {
            _slowWarned = true;
            _log.Error(L.F("движок: скорость меняется чаще пяти раз в секунду, опрос замедлен до {0} мс", "engine: the speed changes more than five times per second, poll slowed to {0} ms", _slowPollMs));
        }
    }

    void EvaluateSlowPoll(long nowMs)
    {
        if (!_slowPoll)
        {
            return;
        }

        if (_slowWindowStartMs < 0)
        {
            _slowWindowStartMs = nowMs;
            _slowWindowCount = 0;
            return;
        }

        if (nowMs - _slowWindowStartMs < SlowRecoveryMs)
        {
            return;
        }

        if (_slowWindowCount <= SlowRecoveryLimit)
        {
            _slowPoll = false;
            _slowPollMs = _syncOptions.EffectivePollMs;
            _log.Info(L.F("движок: скорость стабильна, опрос возвращён к {0} мс", "engine: the speed is stable, poll restored to {0} ms", _slowPollMs));
            return;
        }

        _slowWindowStartMs = nowMs;
        _slowWindowCount = 0;
    }

    void VerifyLevel(long nowMs)
    {
        if (_model.LevelReg == ModelRegisters.NoRegister)
        {
            return;
        }

        if (!HoldActive() || _lastWritten < 0)
        {
            _lastLevelCheckMs = nowMs;
            return;
        }

        if (nowMs - _lastLevelCheckMs < LevelVerifyMs)
        {
            return;
        }

        _lastLevelCheckMs = nowMs;
        int expected = _model.LevelValue;
        int sample = _hardware.ReadRegister(_model.LevelReg);
        if (sample < 0 || sample == expected)
        {
            return;
        }

        bool repaired;
        lock (_writeSync)
        {
            repaired = WriteRegisterLogged(_model.LevelReg, expected, "level");
        }

        if (repaired)
        {
            Interlocked.Increment(ref _levelCorrections);
            _log.Info(L.F("движок: уровень 0x{0} изменён прошивкой с {1} на {2}, уровень перезаписан", "engine: level 0x{0} changed by firmware from {1} to {2}, level rewritten", _model.LevelReg.ToString("X4"), sample, expected));
        }
    }

    void TrackCorrectionWriteFailure()
    {
        _correctionWriteStreak++;
        if (_correctionWriteStreak < CorrectionWriteFailLimit)
        {
            return;
        }

        _correctionWriteStreak = 0;
        ForceAutoMode(L.T("движок: три подряд неудачных записи при удержании скорости, управление отпущено прошивке", "engine: three consecutive write failures while holding the speed, control released to firmware"));
    }

    void Control(EngineProfile profile, long nowMs)
    {
        if (_temp < 0)
        {
            if (_readFailures >= TempFaultLimit)
            {
                if (_stopActive)
                {
                    if (_lastStopTempLogMs < 0 || nowMs - _lastStopTempLogMs >= StopHoldLogIntervalMs)
                    {
                        _lastStopTempLogMs = nowMs;
                        _log.Info(L.T("стоп: температура недостоверна, нулевая скорость удерживается", "stop: temperature is unreliable, zero speed is held"));
                    }

                    return;
                }

                ReleaseStopBusHold();
                WriteSafeDuty(profile, nowMs);
                return;
            }

            if (_stopActive)
            {
                return;
            }

            if (_mode != FanMode.Auto && _lastWritten >= 0)
            {
                ApplyDuty(_lastWritten, _lastWritten, nowMs);
            }

            return;
        }

        ApplyDecisionReset();
        bool fixedGuard = IsFixedGuard(profile);

        if (_temp >= profile.GuardTemp)
        {
            if (_stopActive)
            {
                ExitStop(profile, nowMs, "guard");
            }

            _stopBlocked = true;
        }
        else if (_stopBlocked && _temp < StopBlockReleaseTemp)
        {
            _stopBlocked = false;
        }

        if (_guard)
        {
            if (_temp >= _limits.HardReleaseTemp)
            {
                _hardRelease = true;
            }

            if (_temp > GuardReleaseTemp(profile))
            {
                if (_hardRelease || !fixedGuard)
                {
                    ForceAutoMode();
                }
                else
                {
                    int hold = GuardHoldDuty(profile);
                    ApplyDuty(hold, hold, nowMs, WriteReasonGuard);
                }

                return;
            }

            ReleaseGuard(profile);
        }

        if (_temp >= _limits.HardReleaseTemp)
        {
            EnterGuard(profile, true);
            ForceAutoMode();
            return;
        }

        if (_mode != FanMode.Auto && _temp >= profile.GuardTemp)
        {
            EnterGuard(profile, false);
            if (_guard && fixedGuard)
            {
                int hold = GuardHoldDuty(profile);
                ApplyDuty(hold, hold, nowMs, WriteReasonGuard);
            }
            else
            {
                ForceAutoMode();
            }

            return;
        }

        FanMode mode = _mode;
        EngineProfile.FanStopSettings? stop = profile.FanStop;
        bool stopEligible = mode == FanMode.Curve && !IsPerformanceProfile(profile);
        if (!stopEligible && _stopActive)
        {
            ExitStop(profile, nowMs, "mode");
        }

        if (mode == FanMode.Auto)
        {
            return;
        }

        bool stopReady = stopEligible && stop != null && stop.Enabled && !_stopBlocked;
        if (_stopActive)
        {
            if (!stopReady)
            {
                ExitStop(profile, nowMs, "mode");
            }
            else if (_temp >= stop!.TempC)
            {
                ExitStop(profile, nowMs, "limit");
                int first = StartDuty(profile, stop);
                ApplyDuty(first, first, nowMs, WriteReasonStop);
                return;
            }
            else
            {
                LogStopHold(stop!, nowMs);
                return;
            }
        }

        if (stopReady && SmoothedTemperature() <= stop!.TempC - stop.HystC)
        {
            AcquireStopBusHold();
            EnterStop(profile, stop, nowMs);
            WriteStopZero(profile, nowMs);
            LogStopHold(stop, nowMs);
            return;
        }

        if (_stopExitAtMs >= 0)
        {
            long holdElapsed = nowMs - _stopExitAtMs;
            if (holdElapsed >= 0 && holdElapsed < StopHoldMs && stopReady && _rpm <= 0)
            {
                int hold = StartDuty(profile, stop!);
                ApplyDuty(hold, hold, nowMs, WriteReasonStop);
                return;
            }

            if (holdElapsed < 0 || holdElapsed >= StopHoldMs)
            {
                _stopExitAtMs = -1;
            }
        }

        int target = ComputeTarget(profile, mode);
        if (target < 0)
        {
            return;
        }

        bool instant = mode == FanMode.Manual || IsPerformanceProfile(profile);
        int duty = instant ? target : LimitSlew(profile, target);
        ApplyDuty(target, duty, nowMs);
    }

    int ComputeTarget(EngineProfile profile, FanMode mode)
    {
        int maxWrite = MaxWriteDuty(profile);
        int minWrite = MinWriteDuty(profile);
        if (mode == FanMode.Manual)
        {
            return Math.Clamp(_manualDuty, minWrite, maxWrite);
        }

        if (profile.Curve.Count == 0)
        {
            return maxWrite;
        }

        double smoothed = SmoothedTemperature();
        bool instant = IsPerformanceProfile(profile);
        if (!instant && _target >= 0 && _lastDecisionTemp >= 0 && Math.Abs(smoothed - _lastDecisionTemp) < profile.HysteresisC)
        {
            return _target;
        }

        double fraction = Math.Clamp(FanCurves.Evaluate(profile.Curve, smoothed), 0.0, 1.0);
        int target = (int)Math.Round(fraction * maxWrite, MidpointRounding.AwayFromZero);
        _target = Math.Clamp(target, minWrite, maxWrite);
        _lastDecisionTemp = smoothed;
        return _target;
    }

    int MaxWriteDuty(EngineProfile profile)
    {
        int floor = Math.Clamp(Math.Max(_limits.MinDuty, EngineProfile.DutyMinFloor), EngineProfile.DutyMinFloor, EngineProfile.DutyMaxCeiling);
        int ceiling = Math.Clamp(Math.Min(_limits.MaxDuty, EngineProfile.DutyMaxCeiling), floor, EngineProfile.DutyMaxCeiling);
        int value = Math.Min(_model.EffectiveMaxDuty(profile.MaxDuty), ceiling);
        if (value < floor)
        {
            value = floor;
        }

        return Math.Clamp(value, EngineProfile.DutyMinFloor, EngineProfile.DutyMaxCeiling);
    }

    int MinWriteDuty(EngineProfile profile)
    {
        int floor = Math.Clamp(Math.Max(_limits.MinDuty, EngineProfile.DutyMinFloor), EngineProfile.DutyMinFloor, EngineProfile.DutyMaxCeiling);
        int modelFloor = Math.Clamp(_model.MinDuty, EngineProfile.DutyMinFloor, EngineProfile.DutyMaxCeiling);
        if (modelFloor > floor)
        {
            floor = modelFloor;
        }

        int max = MaxWriteDuty(profile);
        int value = Math.Max(profile.MinDuty, floor);
        if (value > max)
        {
            value = max;
        }

        return Math.Clamp(value, EngineProfile.DutyMinFloor, EngineProfile.DutyMaxCeiling);
    }

    int GuardHoldDuty(EngineProfile profile)
    {
        int min = MinWriteDuty(profile);
        int max = MaxWriteDuty(profile);
        return Math.Clamp(profile.GuardDuty, min, max);
    }

    int LimitSlew(EngineProfile profile, int target)
    {
        if (profile.SlewLimitPerSec <= 0 || _lastWritten < 0)
        {
            _slewRemainder = 0;
            return target;
        }

        double perCycle = profile.SlewLimitPerSec * (double)Math.Clamp(_cycleIntervalMs, 1, EngineProfile.RewriteIntervalMax) / 1000.0;
        double allowance = perCycle + _slewRemainder;
        int whole = (int)Math.Floor(allowance);
        _slewRemainder = allowance - whole;
        int delta = target - _lastWritten;
        int step = Math.Abs(delta);
        if (step > whole)
        {
            step = whole;
        }

        int next = step <= 0 ? _lastWritten : _lastWritten + Math.Sign(delta) * step;
        return Math.Clamp(next, MinWriteDuty(profile), MaxWriteDuty(profile));
    }

    bool WriteLevelDuty(int duty, string path)
    {
        if (_model.LevelReg == ModelRegisters.NoRegister || _model.LevelValue <= 0)
        {
            return WriteRegisterLogged(_model.DutyReg, ClampDutyWrite(duty), path);
        }

        return WriteRegisterPairLogged(_model.LevelReg, _model.LevelValue, ClampDutyWrite(duty), path);
    }

    bool WriteRegisterPairLogged(int levelRegister, int level, int duty, string path)
    {
        bool ok;
        if (_hardware is IPairedRegisters paired)
        {
            ok = paired.WriteRegisters(levelRegister, level, _model.DutyReg, duty);
            if (_stopActive)
            {
                JournalStopWrite(levelRegister, level, "level", ok, _clock.ElapsedMilliseconds);
                JournalStopWrite(_model.DutyReg, duty, path, ok, _clock.ElapsedMilliseconds);
            }
        }
        else
        {
            ok = WriteRegisterLogged(levelRegister, level, "level") && WriteRegisterLogged(_model.DutyReg, duty, path);
        }

        if (ok)
        {
            return true;
        }

        long attempts = Interlocked.Increment(ref _levelWriteFailures);
        if (attempts == 1 || attempts % 50 == 0)
        {
            _log.Error(L.F("движок: общая запись уровня 0x{0}={1} и скорости 0x{2}={3} не удалась, попыток {4}", "engine: joint write of level 0x{0}={1} and speed 0x{2}={3} failed, attempts {4}", levelRegister.ToString("X4"), level, _model.DutyReg.ToString("X4"), duty, attempts));
        }

        return false;
    }

    static int ClampDutyWrite(int value)
    {
        return Math.Clamp(value, 0, MachineModel.HardDutyCeiling);
    }

    void HandOver(string path, int? dutyOverride = null)
    {
        EngineProfile profile = Volatile.Read(ref _profile);
        int held = _lastWritten;
        int duty = ClampDutyWrite(dutyOverride ?? (held >= 0
            ? held
            : _temp >= HandOverCoolTempC || _temp < 0 ? MaxWriteDuty(profile) : 0));
        long nowMs = _clock.ElapsedMilliseconds;
        if (_lastWritten == duty && _lastGoodWriteMs >= 0 && nowMs - _lastGoodWriteMs < RepeatGapMs())
        {
            return;
        }

        bool written;
        lock (_writeSync)
        {
            written = WriteLevelDuty(duty, path);
        }

        if (!written)
        {
            _writeFailures++;
            _log.Error(L.T("движок: передача управления прошивке не удалась, запись уровня и скорости отклонена", "engine: hand-over to firmware failed, the level and speed write was rejected"));
            return;
        }

        _lastWritten = duty;
        _duty = duty;
        _cycleWritten = duty;
        if (duty > 0)
        {
            _lastNonZeroDuty = duty;
        }

        Interlocked.Exchange(ref _lastGoodWriteMs, nowMs);
        _log.Info(L.F("движок: управление передано прошивке, уровень 0x{0}={1}, скорость {2} ({3} %), температура {4} °C", "engine: control handed over to firmware, level 0x{0}={1}, speed {2} ({3} %), temperature {4} C", _model.LevelReg.ToString("X4"), _model.LevelValue, duty, EngineProfile.PercentOfDuty(duty), _temp));
    }

    void WriteSafeDuty(EngineProfile profile, long nowMs)
    {
        if (!_released || _mode == FanMode.Auto)
        {
            return;
        }

        int safe = MaxWriteDuty(profile);
        _cycleTarget = safe;
        if (_busBusySinceMs >= 0 && _lastSafeWriteMs >= 0 && nowMs - _lastSafeWriteMs < SafeWriteRetryMs)
        {
            _cycleWritten = _lastWritten;
            return;
        }

        if (!_forceWrite && _lastWritten == safe && _lastGoodWriteMs >= 0)
        {
            long gap = _readbackDuty < 0 ? _syncOptions.EffectivePollMs : _readbackDuty == safe ? SafeWriteKeepaliveMs : 0;
            if (nowMs - _lastGoodWriteMs < gap)
            {
                _cycleWritten = _lastWritten;
                return;
            }
        }

        if (WriteDutyValue(safe, nowMs, WriteReasonKeepalive))
        {
            _lastSafeWriteMs = nowMs;
        }
    }

    void ApplyDuty(int target, int duty, long nowMs, string reason = WriteReasonTargetChange)
    {
        _cycleTarget = target;
        if (_rotorKickUntilMs >= 0 || Recovering(nowMs))
        {
            _cycleWritten = _lastWritten;
            return;
        }

        int clamped = ClampDutyWrite(Math.Clamp(duty, EngineProfile.DutyMinFloor, EngineProfile.DutyMaxCeiling));
        if (!_forceWrite && _lastWritten >= 0 && clamped == _lastWritten && nowMs - _lastGoodWriteMs < RepeatGapMs())
        {
            _cycleWritten = clamped;
            return;
        }

        string effectiveReason = clamped == _lastWritten && reason == WriteReasonTargetChange ? WriteReasonRepeat : reason;
        WriteDutyValue(clamped, nowMs, effectiveReason);
    }

    bool WriteDutyValue(int clamped, long nowMs, string reason = WriteReasonTargetChange, bool allowAuto = false)
    {
        bool written;
        int previous = _lastWritten;
        clamped = ClampDutyWrite(clamped);
        long started = Stopwatch.GetTimestamp();
        lock (_writeSync)
        {
            if (_mode == FanMode.Auto && !allowAuto)
            {
                return false;
            }

            written = WriteLevelDuty(clamped, "duty");
        }

        long busUs = (Stopwatch.GetTimestamp() - started) * 1000000L / Stopwatch.Frequency;
        if (written)
        {
            _forceWrite = false;
            _correctionWriteStreak = 0;
            _writeFailures = 0;
            _lastWritten = clamped;
            _duty = clamped;
            _cycleWritten = clamped;
            if (clamped > 0)
            {
                _lastNonZeroDuty = clamped;
            }
            Interlocked.Exchange(ref _lastGoodWriteMs, nowMs);
            if (_error == "write_failed" || (_error == "ec_error" && _temp >= 0))
            {
                _error = null;
            }

            if (clamped == 0)
            {
                _dutyQuantumAsked = -1;
                _dutyQuantumRealised = -1;
            }

            if (previous <= 0 && clamped > 0)
            {
                _rpmStartGraceUntilMs = nowMs + RpmStartGraceMs;
            }

            LogWrite(clamped, previous, reason, busUs, nowMs);
            ArmRpmCheck(nowMs, clamped);
            return true;
        }

        if (_hardware is IBusContention busy && busy.LastWriteBusTimeout)
        {
            long skips = Interlocked.Increment(ref _busSkips);
            if (skips == 1 || skips % 100 == 0)
            {
                _log.Info(L.F("движок: шина EC занята ({2}), запись скорости 0x{0} пропущена, пропусков {1}", "engine: EC bus busy ({2}), speed write of 0x{0} skipped, skips {1}", _model.DutyReg.ToString("X4"), skips, BusHolderText()));
            }

            return false;
        }

        _writeFailures++;
        _error = "write_failed";
        if (_writeFailures == 1 || _writeFailures % 50 == 0)
        {
            _log.Error(L.F("движок: запись скорости не удалась, попыток {0}", "engine: speed write failed, attempts {0}", _writeFailures));
        }

        if (HoldActive())
        {
            TrackCorrectionWriteFailure();
        }

        return false;
    }

    bool CycleChanged(EngineProfile profile, long nowMs)
    {
        if (nowMs - _lastRecordedMs >= CycleHeartbeatMs)
        {
            return true;
        }

        return _cycleWritten != _lastRecordedWritten
            || _cycleTarget != _lastRecordedTarget
            || _readbackDuty != _lastRecordedReadback
            || _temp != _lastRecordedTemp
            || _rpm != _lastRecordedRpm
            || _guard != _lastRecordedGuard
            || _stopActive != _lastRecordedStop
            || !string.Equals(profile.Name, _lastRecordedProfile, StringComparison.Ordinal);
    }

    void RecordCycle(EngineProfile profile)
    {
        long nowMs = _clock.ElapsedMilliseconds;
        if (!CycleChanged(profile, nowMs))
        {
            return;
        }

        EngineCycle cycle = new()
        {
            TimestampMs = nowMs,
            RawTemp = _temp,
            SmoothedTemp = _temp < 0 ? -1 : SmoothedTemperature(),
            WrittenDuty = _cycleWritten,
            ReadbackDuty = _readbackDuty,
            Rpm = _rpm,
            Target = _cycleTarget,
            ProfileName = profile.Name,
            Guard = _guard,
            Stop = _stopActive,
            StopLimitC = StopLimitC(profile),
        };

        lock (_cycleSync)
        {
            _cycles[_cycleNext] = cycle;
            _cycleNext = (_cycleNext + 1) % CycleCapacity;
            if (_cycleCount < CycleCapacity)
            {
                _cycleCount++;
            }
        }

        _lastRecordedMs = nowMs;
        _lastRecordedWritten = _cycleWritten;
        _lastRecordedTarget = _cycleTarget;
        _lastRecordedReadback = _readbackDuty;
        _lastRecordedTemp = _temp;
        _lastRecordedRpm = _rpm;
        _lastRecordedGuard = _guard;
        _lastRecordedStop = _stopActive;
        _lastRecordedProfile = profile.Name;
    }

    void RequestDecisionReset()
    {
        _decisionReset = true;
    }

    void ResetTemperatureWindow()
    {
        lock (_tempSync)
        {
            _tempWindow.Clear();
        }
    }

    void ApplyDecisionReset()
    {
        if (!_decisionReset)
        {
            return;
        }

        _decisionReset = false;
        _target = -1;
        _lastDecisionTemp = -1;
    }

    static int GuardReleaseTemp(EngineProfile profile)
    {
        return profile.GuardTemp - Math.Max(1, profile.HysteresisC);
    }

    void ForceAutoMode(string? cause = null)
    {
        if (_mode == FanMode.Auto)
        {
            return;
        }

        lock (_sync)
        {
            _mode = FanMode.Auto;
        }

        HandOver(WriteReasonHandover);
        RequestDecisionReset();
        _log.Error(cause ?? ("защита: температура " + _temp + " °C не ниже порога, режим принудительно переключён на «Авто»"));
    }

    void EnterGuard(EngineProfile profile, bool hardRelease)
    {
        ReleaseStopBusHold();
        if (_guard)
        {
            _hardRelease |= hardRelease;
            if (hardRelease)
            {
                lock (_sync)
                {
                    _mode = FanMode.Auto;
                }
            }

            if (_mode == FanMode.Auto)
            {
                HandOver(WriteReasonHandover, MaxWriteDuty(profile));
            }

            return;
        }

        bool fixedGuard = IsFixedGuard(profile);
        int holdDuty = GuardHoldDuty(profile);
        lock (_sync)
        {
            _guardPreviousMode = _mode;
            _guardPreviousManualDuty = _manualDuty;
            _guard = true;
            _hardRelease = hardRelease;
            if (hardRelease || !fixedGuard)
            {
                _mode = FanMode.Auto;
            }
            else
            {
                _mode = FanMode.Manual;
                _manualDuty = holdDuty;
            }
        }

        if (_mode == FanMode.Auto)
        {
            HandOver(WriteReasonHandover, MaxWriteDuty(profile));
        }

        RequestDecisionReset();
        string cause = hardRelease ? "аварийный порог " + _limits.HardReleaseTemp : "порог защиты " + profile.GuardTemp;
        if (hardRelease || !fixedGuard)
        {
            _log.Error("защита: температура " + _temp + " °C достигла " + cause + ", передача управления прошивке");
        }
        else
        {
            _log.Error(L.F("защита: температура {0} °C достигла {1}, удержание скорости {2} ({3} %)", "protection: temperature {0} C reached {1}, holding the speed {2} ({3} %)", _temp, cause, holdDuty, EngineProfile.PercentOfDuty(holdDuty)));
        }
    }

    void ReleaseGuard(EngineProfile profile)
    {
        if (!_guard)
        {
            return;
        }

        lock (_sync)
        {
            _guard = false;
            _hardRelease = false;
            _mode = _guardPreviousMode;
            _manualDuty = _guardPreviousManualDuty;
        }

        if (_mode == FanMode.Auto)
        {
            HandOver(WriteReasonHandover);
        }

        RequestDecisionReset();
        _log.Info("защита: температура " + _temp + " °C вернулась ниже " + GuardReleaseTemp(profile) + " °C, управление возвращено");
    }

    static int StopLimitC(EngineProfile profile)
    {
        EngineProfile.FanStopSettings? stop = profile.FanStop;
        return stop != null && stop.Enabled ? stop.TempC : -1;
    }

    int StartDuty(EngineProfile profile, EngineProfile.FanStopSettings stop)
    {
        int min = Math.Max(EngineProfile.FanStopDutyMin, MinWriteDuty(profile));
        int max = Math.Max(min, MaxWriteDuty(profile));
        return Math.Clamp(stop.StartDuty, min, max);
    }

    int SafeStopDuty(EngineProfile profile)
    {
        int min = MinWriteDuty(profile);
        int max = Math.Max(min, MaxWriteDuty(profile));
        int value = Math.Max(_lastNonZeroDuty, profile.MinDuty);
        value = Math.Max(value, _model.MinDuty);
        value = Math.Clamp(value, min, max);
        return Math.Clamp(value, EngineProfile.DutyMinFloor, EngineProfile.DutyMaxCeiling);
    }

    bool StopStillApplies(EngineProfile profile)
    {
        EngineProfile.FanStopSettings? stop = profile.FanStop;
        if (stop == null || !stop.Enabled || _stopBlocked)
        {
            return false;
        }

        if (_mode != FanMode.Curve || IsPerformanceProfile(profile))
        {
            return false;
        }

        if (_temp < 0)
        {
            return false;
        }

        if (SmoothedTemperature() > stop.TempC - stop.HystC)
        {
            return false;
        }

        _stopLimitTemp = stop.TempC;
        return true;
    }

    string BusHolderText()
    {
        return _hardware is IBusHoldable holder && (holder.HoldIsOurs || holder.BusReleasePending)
            ? L.T("держатель: этот процесс", "holder: this process")
            : L.T("держатель: чужой", "holder: other process");
    }

    void MarkBusBusy(long nowMs)
    {
        _busGoodSinceMs = -1;
        if (_busBusySinceMs < 0)
        {
            _busBusySinceMs = nowMs;
            _busBusyLogged = false;
            return;
        }

        if (_busBusyLogged || nowMs - _busBusySinceMs < BusBusyLogDelayMs)
        {
            return;
        }

        _busBusyLogged = true;
        _log.Info(L.T("движок: шина EC недоступна, безопасная скорость пишется не чаще раза в 10 с", "engine: the EC bus is unreachable, the safe speed is written at most once every 10 s"));
    }

    void MarkBusGood(long nowMs)
    {
        if (_busBusySinceMs < 0)
        {
            return;
        }

        if (_busGoodSinceMs < 0)
        {
            _busGoodSinceMs = nowMs;
            return;
        }

        if (nowMs - _busGoodSinceMs < SafeWriteRetryMs)
        {
            return;
        }

        _busBusySinceMs = -1;
        _busGoodSinceMs = -1;
        _busBusyLogged = false;
        _lastSafeWriteMs = -1;
        _forceWrite = true;
        _log.Info(L.T("движок: шина EC снова доступна, обычная запись восстановлена", "engine: the EC bus is reachable again, regular writing is restored"));
    }

    void AcquireStopBusHold()
    {
        if (_stopBusHeld || _stopBusHoldFailed)
        {
            return;
        }

        if (_hardware is not IBusHoldable bus)
        {
            _stopBusHoldFailed = true;
            return;
        }

        if (bus.HoldBus(StopBusHoldTimeoutMs))
        {
            _stopBusHeld = true;
            _log.Info(L.T("остановка: шина EC удержана", "stop: EC bus held"));
            return;
        }

        _stopBusHoldFailed = true;
        _log.Error(L.T("остановка: шина EC занята другим процессом", "stop: EC bus is held by another process"));
    }

    void PumpBusRelease()
    {
        if (_hardware is IBusHoldable bus)
        {
            bus.PumpBusRelease();
        }
    }

    void ReleaseStopBusHold()
    {
        bool held = _stopBusHeld;
        _stopBusHeld = false;
        _stopBusHoldFailed = false;
        if (!held)
        {
            return;
        }

        if (_hardware is IBusHoldable bus)
        {
            bus.ReleaseHold();
        }

        _log.Info(L.T("остановка: шина EC освобождена", "stop: EC bus released"));
    }

    void EnterStop(EngineProfile profile, EngineProfile.FanStopSettings stop, long nowMs)
    {
        _stopActive = true;
        _stopEnteredMs = nowMs;
        _stopRpmMax = -1;
        _stopRpmSamples = 0;
        _stopExitAtMs = -1;
        _stopWriteStreak = 0;
        _lastStopLogMs = -1;
        _stopLimitTemp = stop.TempC;
        ResetStopJournal();
        if (_lastWritten > 0)
        {
            _lastNonZeroDuty = _lastWritten;
        }
        else if (_manualDuty > 0)
        {
            _lastNonZeroDuty = _manualDuty;
        }
        else
        {
            _lastNonZeroDuty = Math.Max(profile.MinDuty, MinWriteDuty(profile));
        }

        Interlocked.Increment(ref _stopEntries);
        _log.Info("стоп: вентилятор остановлен, temp=" + _temp + " limit=" + stop.TempC);
    }

    void ExitStop(EngineProfile profile, long nowMs, string reason)
    {
        if (!_stopActive)
        {
            return;
        }

        _stopActive = false;
        _stopWriteStreak = 0;
        _lastStopLogMs = -1;
        _stopLimitTemp = -1;
        _stopEnteredMs = -1;
        _stopRpmMax = -1;
        _stopRpmSamples = 0;
        ReleaseStopBusHold();
        switch (reason)
        {
            case "limit":
                Interlocked.Increment(ref _stopExitLimit);
                break;
            case "guard":
                Interlocked.Increment(ref _stopExitGuard);
                break;
            case "write_fail":
                Interlocked.Increment(ref _stopExitWriteFail);
                break;
            case "mode":
                Interlocked.Increment(ref _stopExitMode);
                break;
        }

        _stopExitAtMs = reason == "limit" ? nowMs : -1;
        RequestDecisionReset();
        int limit = profile.FanStop != null ? profile.FanStop.TempC : -1;
        _log.Info("стоп: stop=0 temp=" + _temp + " limit=" + limit + " reason=" + reason);
    }

    bool WriteStopZero(EngineProfile profile, long nowMs, bool immediate = false)
    {
        _cycleTarget = 0;
        if (!immediate && !_forceWrite && _lastWritten == 0 && _readbackDuty == 0 && _lastGoodWriteMs >= 0)
        {
            _cycleWritten = 0;
            return true;
        }

        if (!immediate && !_forceWrite && _lastWritten == 0 && _lastGoodWriteMs >= 0 && nowMs - _lastGoodWriteMs < RepeatGapMs())
        {
            _cycleWritten = 0;
            return true;
        }

        bool written;
        int previous = _lastWritten;
        long started = Stopwatch.GetTimestamp();
        lock (_writeSync)
        {
            written = WriteLevelDuty(0, immediate ? "poll_correction" : "entry");
        }

        long busUs = (Stopwatch.GetTimestamp() - started) * 1000000L / Stopwatch.Frequency;
        if (written)
        {
            _lastWritten = 0;
            _duty = 0;
            _cycleWritten = 0;
            _dutyQuantumAsked = -1;
            _dutyQuantumRealised = -1;
            _writeFailures = 0;
            _stopWriteStreak = 0;
            Interlocked.Exchange(ref _lastGoodWriteMs, nowMs);
            LogWrite(0, previous, WriteReasonStop, busUs, nowMs);
            if (_error == "ec_error" || _error == "write_failed")
            {
                _error = null;
            }

            return true;
        }

        _writeFailures++;
        Interlocked.Increment(ref _stopWriteFailures);
        _stopWriteStreak++;
        _error = "write_failed";
        if (_stopWriteStreak >= StopWriteFailLimit)
        {
            _stopWriteStreak = 0;
            ExitStop(profile, nowMs, "write_fail");
            ForceAutoMode();
            _error = "STOP_WRITE_FAIL";
            _log.Error(L.T("стоп: три подряд неудачных записи нулевой скорости, управление отпущено прошивке, ошибка STOP_WRITE_FAIL", "stop: three consecutive zero speed write failures, control released to firmware, error STOP_WRITE_FAIL"));
        }

        return false;
    }

    void LogStopHold(EngineProfile.FanStopSettings stop, long nowMs)
    {
        bool tempChanged = _lastStopLogTemp == int.MinValue || Math.Abs(_temp - _lastStopLogTemp) >= 1;
        if (!tempChanged && _lastStopLogMs >= 0 && nowMs - _lastStopLogMs < StopHoldLogIntervalMs)
        {
            return;
        }

        _lastStopLogMs = nowMs;
        _lastStopLogTemp = _temp;
        string spin = _model.HasTachometer && _stopRpmSamples > 0 ? L.F(", обороты после выбега: макс {0}", ", rpm after spin-down: max {0}", _stopRpmMax) : string.Empty;
        _log.Info(L.F("стоп: stop=1 temp={0} limit={1}, записей EC {2}: {3}{4}", "stop: stop=1 temp={0} limit={1}, EC writes {2}: {3}{4}", _temp, stop.TempC, StopJournalWrites.ToString(CultureInfo.InvariantCulture), StopJournalText(), spin));
        ResetStopJournal();
    }

    void Publish(long nowMs)
    {
        string source = _mode != FanMode.Auto && _lastGoodWriteMs >= 0 && nowMs - _lastGoodWriteMs < 3000 ? "program" : "firmware";
        string reason = _hardRelease ? "hard_release" : _tempFault ? "temp_fault" : _guard ? "guard" : string.Empty;
        FanState previous = Volatile.Read(ref _state);
        EngineProfile published = Volatile.Read(ref _profile);
        long uptime = (long)_clock.Elapsed.TotalSeconds;
        string holdMode = HoldMode;
        long corrections = Interlocked.Read(ref _dutyCorrections);
        long stopCorrections = Interlocked.Read(ref _stopCorrections);
        long mismatches = Interlocked.Read(ref _dutyMismatches);
        long missed = Interlocked.Read(ref _missedDeadlines);
        double latencyAverage = CorrectionLatencyAverageMs;
        double latencyMax = CorrectionLatencyMaxMs;
        int dutyQuantum = DutyQuantum;
        long quantumSuppressed = Interlocked.Read(ref _dutyQuantumSuppressed);
        string verdict = VerdictName(_verdict);
        long reassertions = Interlocked.Read(ref _dutyReassertions);
        long rpmLosses = Interlocked.Read(ref _rpmLosses);
        long foreign = Interlocked.Read(ref _readbackForeign);
        long reclaims = Interlocked.Read(ref _reclaims);
        long reclaimPeriod = ReclaimPeriodMs;
        int duty = _mode == FanMode.Auto && _readbackDuty >= 0 ? _readbackDuty : _duty;
        if (previous.Ready
            && previous.Temp == _temp
            && previous.Rpm == _rpm
            && previous.Duty == duty
            && previous.ReadbackDuty == _readbackDuty
            && previous.HoldMode == holdMode
            && previous.HoldPollMs == _cycleIntervalMs
            && previous.DutyCorrections == corrections
            && previous.DutyMismatches == mismatches
            && previous.StopCorrections == stopCorrections
            && previous.DutyQuantum == dutyQuantum
            && previous.DutyQuantumSuppressed == quantumSuppressed
            && previous.ReadbackVerdict == verdict
            && previous.DutyReassertions == reassertions
            && previous.RpmLosses == rpmLosses
            && previous.ReadbackForeign == foreign
            && previous.Reclaims == reclaims
            && previous.ReclaimPeriodMs == reclaimPeriod
            && previous.TimerHighResolution == _timerHighResolution
            && previous.MissedDeadlines == missed
            && previous.CorrectionLatencyAverageMs == latencyAverage
            && previous.CorrectionLatencyMaxMs == latencyMax
            && previous.Mode == _mode
            && previous.Guard == _guard
            && previous.Stop == _stopActive
            && previous.StopLimitC == StopLimitC(published)
            && previous.Source == source
            && previous.Error == _error
            && previous.Reason == reason
            && previous.UptimeSec == uptime
            && previous.Profile == published.Name)
        {
            return;
        }

        FanState state = new()
        {
            Ready = true,
            Supported = true,
            ModelId = _model.Id,
            ModelName = _model.Name,
            Temp = _temp,
            Rpm = _rpm,
            Duty = duty,
            ReadbackDuty = _readbackDuty,
            HoldMode = holdMode,
            HoldPollMs = _cycleIntervalMs,
            DutyCorrections = corrections,
            DutyMismatches = mismatches,
            StopCorrections = stopCorrections,
            DutyQuantum = dutyQuantum,
            DutyQuantumSuppressed = quantumSuppressed,
            ReadbackVerdict = verdict,
            DutyReassertions = reassertions,
            RpmLosses = rpmLosses,
            ReadbackForeign = foreign,
            Reclaims = reclaims,
            ReclaimPeriodMs = reclaimPeriod,
            TimerHighResolution = _timerHighResolution,
            MissedDeadlines = missed,
            CorrectionLatencyAverageMs = latencyAverage,
            CorrectionLatencyMaxMs = latencyMax,
            Mode = _mode,
            Profile = published.Name,
            Source = source,
            Guard = _guard,
            Stop = _stopActive,
            StopLimitC = StopLimitC(published),
            UptimeSec = uptime,
            Error = _error,
            Reason = reason,
        };
        Volatile.Write(ref _state, state);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _wake.Set();
        Stop();
        _cts.Dispose();
        _firstCycle.Dispose();
        _wake.Dispose();
    }
}
