using System.Diagnostics;
using System.Text.Json;
using MiniFaner.Core.Calibration;
using MiniFaner.Core.Config;
using MiniFaner.Core.Diagnostics;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Hardware;
using MiniFaner.Core.Ipc;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Logging;

namespace MiniFaner.Core.Hosting;

public sealed class FanHost : IDisposable
{
    const int ProbeHoldMs = 2000;
    const int ProbeRewriteMs = 100;
    const int ProbeDutyTolerance = 3;
    const int ProbeTempMin = 5;
    const int ProbeTempMax = 115;
    readonly ILogSink _log;
    readonly object _sync = new();
    readonly Stopwatch _clock = new();
    readonly ManualResetEventSlim _watchdogStop = new(false);
    readonly AutoResetEvent _watchdogSignal = new(false);
    readonly WaitHandle[] _watchdogHandles;
    readonly ModelVerificationCache _verification = ModelVerificationCache.Load(AppPaths.ModelVerifyFile);

    AppConfig _config = AppConfig.CreateDefault();
    ProfileStore? _profiles;
    ModelCatalog _catalog = ModelCatalog.CreateDefault();
    MachineIdentity _identity = new();
    MachineModel? _model;
    EcController? _ec;
    FanEngine? _engine;
    IpcServer? _server;
    Thread? _watchdogThread;
    EngineProfile _activeProfile = new();
    string _modulePath = string.Empty;
    string _moduleError = string.Empty;
    string _unsupportedReason = string.Empty;
    string? _lastError;
    long _watchdogIterations = -1;
    long _watchdogSeenTicks;
    int _watchdogFailures;
    int _watchdogHandlesClosed;
    volatile bool _started;
    volatile bool _stopping;
    bool _disposed;
    CalibrationStatus _calibration = new();
    CalibrationResult? _calibrationResult;
    Thread? _calibrationThread;
    CalibrationRunner? _calibrationRunner;
    CancellationTokenSource? _calibrationCts;

    public FanHost(ILogSink log)
    {
        _log = log;
        _watchdogHandles = new WaitHandle[] { _watchdogStop.WaitHandle, _watchdogSignal };
    }

    public event Action? ShutdownRequested;

    public AppConfig Config => _config;

    public MachineModel? Model => _model;

    public EngineProfile ActiveProfile => _activeProfile;

    public bool IsStarted => _started;

    public string MachineDescription => _identity.Describe();

    public MachineIdentity Identity => _identity;

    public string ModulePath
    {
        get
        {
            lock (_sync)
            {
                return _modulePath;
            }
        }
    }

    public string ModuleError
    {
        get
        {
            lock (_sync)
            {
                return string.IsNullOrEmpty(_moduleError) ? ModuleLocator.LastError : _moduleError;
            }
        }
    }

    public int ReadRegisterForDiagnostics(int address)
    {
        lock (_sync)
        {
            if (_ec == null)
            {
                return -1;
            }

            try
            {
                return _ec.ReadRegister(address);
            }
            catch
            {
                return -1;
            }
        }
    }

    public FanState CurrentState => _engine?.State ?? BuildFallbackState();

    public long DutyMismatches
    {
        get
        {
            lock (_sync)
            {
                return _engine?.DutyMismatches ?? 0;
            }
        }
    }

    public long DutyCorrections
    {
        get
        {
            lock (_sync)
            {
                return _engine?.DutyCorrections ?? 0;
            }
        }
    }

    public int DutyQuantum
    {
        get
        {
            lock (_sync)
            {
                return _engine?.DutyQuantum ?? 0;
            }
        }
    }

    public long DutyQuantumSuppressed
    {
        get
        {
            lock (_sync)
            {
                return _engine?.DutyQuantumSuppressed ?? 0;
            }
        }
    }

    public long StopCorrections
    {
        get
        {
            lock (_sync)
            {
                return _engine?.StopCorrections ?? 0;
            }
        }
    }

    public bool TimerHighResolution
    {
        get
        {
            lock (_sync)
            {
                return _engine?.TimerHighResolution ?? false;
            }
        }
    }

    public long MissedDeadlines
    {
        get
        {
            lock (_sync)
            {
                return _engine?.MissedDeadlines ?? 0;
            }
        }
    }

    public double CorrectionLatencyAverageMs
    {
        get
        {
            lock (_sync)
            {
                return _engine?.CorrectionLatencyAverageMs ?? 0;
            }
        }
    }

    public long ReadbackChecks
    {
        get
        {
            lock (_sync)
            {
                return _engine?.ReadbackChecks ?? 0;
            }
        }
    }

    public string HoldMode
    {
        get
        {
            lock (_sync)
            {
                return _engine?.HoldMode ?? string.Empty;
            }
        }
    }

    public int HoldPollMs
    {
        get
        {
            lock (_sync)
            {
                return _engine?.HoldPollMs ?? 0;
            }
        }
    }

    public long LevelCorrections
    {
        get
        {
            lock (_sync)
            {
                return _engine?.LevelCorrections ?? 0;
            }
        }
    }

    public long BusSkips
    {
        get
        {
            lock (_sync)
            {
                return _engine?.BusSkips ?? 0;
            }
        }
    }

    public double CorrectionLatencyMinMs
    {
        get
        {
            lock (_sync)
            {
                return _engine?.CorrectionLatencyMinMs ?? 0;
            }
        }
    }

    public double CorrectionLatencyMedianMs
    {
        get
        {
            lock (_sync)
            {
                return _engine?.CorrectionLatencyMedianMs ?? 0;
            }
        }
    }

    public double CorrectionLatencyMaxMs
    {
        get
        {
            lock (_sync)
            {
                return _engine?.CorrectionLatencyMaxMs ?? 0;
            }
        }
    }

    public IReadOnlyList<EngineCycle> RecentCycles
    {
        get
        {
            lock (_sync)
            {
                return _engine?.RecentCycles ?? Array.Empty<EngineCycle>();
            }
        }
    }

    public string? LastError
    {
        get
        {
            lock (_sync)
            {
                return _lastError;
            }
        }
    }

    public string UnsupportedReason
    {
        get
        {
            lock (_sync)
            {
                return _unsupportedReason;
            }
        }
    }

    public long EngineIterations
    {
        get
        {
            lock (_sync)
            {
                return _engine?.Iterations ?? 0;
            }
        }
    }

    public int EngineWriteFailures
    {
        get
        {
            lock (_sync)
            {
                return _engine?.WriteFailures ?? 0;
            }
        }
    }

    public long StopEntries
    {
        get
        {
            lock (_sync)
            {
                return _engine?.StopEntries ?? 0;
            }
        }
    }

    public long StopExitLimit
    {
        get
        {
            lock (_sync)
            {
                return _engine?.StopExitLimit ?? 0;
            }
        }
    }

    public long StopExitGuard
    {
        get
        {
            lock (_sync)
            {
                return _engine?.StopExitGuard ?? 0;
            }
        }
    }

    public long StopExitWriteFail
    {
        get
        {
            lock (_sync)
            {
                return _engine?.StopExitWriteFail ?? 0;
            }
        }
    }

    public long StopExitMode
    {
        get
        {
            lock (_sync)
            {
                return _engine?.StopExitMode ?? 0;
            }
        }
    }

    public long StopWriteFailures
    {
        get
        {
            lock (_sync)
            {
                return _engine?.StopWriteFailures ?? 0;
            }
        }
    }

    public int ChipId
    {
        get
        {
            lock (_sync)
            {
                return _ec?.ChipId ?? -1;
            }
        }
    }

    public IReadOnlyList<EngineProfile> Profiles
    {
        get
        {
            lock (_sync)
            {
                return _profiles?.Profiles.ToList() ?? new List<EngineProfile>();
            }
        }
    }

    public bool Start(out string error)
    {
        error = string.Empty;
        try
        {
            AppPaths.EnsureDirectories();
            _config = ConfigStore.Load(AppPaths.ConfigFile, out List<string> configWarnings, out string configError);
            foreach (string warning in configWarnings)
            {
                _log.Info("конфигурация: " + warning);
            }

            if (!string.IsNullOrEmpty(configError))
            {
                _log.Error("конфигурация: " + configError);
            }

            L.SetLanguage(_config.Ui.Language);
            _log.Level = LogLevels.Parse(_config.Service.LogLevel, LogLevel.Off);
            _identity = MachineIdentity.Read();
            _log.Info("служба: " + _identity.Describe() + " cpu=" + _identity.CpuName);

            _catalog = ModelCatalog.Load(AppPaths.ModelsDirectory);
            foreach (string warning in _catalog.Warnings)
            {
                _log.Info("модели: " + warning);
            }

            _moduleError = string.Empty;
            string? modulePath = ModuleLocator.Find();
            if (string.IsNullOrWhiteSpace(modulePath))
            {
                _lastError = "module_not_found";
                _moduleError = ModuleLocator.LastError;
                _log.Error("служба: модуль LpcIO.bin не найден: " + ModuleLocator.LastError);
            }
            else
            {
                _modulePath = modulePath;
                OpenEc();
            }

            int chipId = _ec?.ChipId ?? -1;
            ResolveModel(chipId);
            RepairModel();
            if (_model != null && _ec != null && !VerifyModel(_model, out string verifyReason))
            {
                MachineModel rejected = _model;
                _model = null;
                string overrideId = (_config.Machine.OverrideModel ?? string.Empty).Trim();
                if (overrideId.Length > 0 && string.Equals(rejected.Id, overrideId, StringComparison.OrdinalIgnoreCase))
                {
                    _log.Error("модель: переопределение «" + rejected.Id + "» отклонено проверкой связи (" + verifyReason + ")");
                    if (TryOverrideFallback(chipId, rejected, out string fallbackReason))
                    {
                        verifyReason = string.Empty;
                    }
                    else if (!string.IsNullOrEmpty(fallbackReason))
                    {
                        verifyReason = fallbackReason;
                    }
                }

                if (_model == null)
                {
                    _unsupportedReason = verifyReason;
                    _log.Error("модель: проверка связи не пройдена (" + verifyReason + "), управление у прошивки");
                }
            }

            int profileMaxDuty = _model != null ? _model.EffectiveMaxDuty(EngineProfile.DutyMaxCeiling) : 180;
            _profiles = new ProfileStore(AppPaths.ProfilesDirectory);
            _profiles.Load(profileMaxDuty);
            _activeProfile = _profiles.GetOrEnsure(_config.ActiveProfile, profileMaxDuty);
            SyncActiveProfileKey();
            foreach (string warning in _profiles.Warnings)
            {
                _log.Info("профили: " + warning);
            }

            if (_model != null)
            {
                if (!StartEngine(out string engineError))
                {
                    _lastError = string.IsNullOrEmpty(engineError) ? "engine_start_failed" : engineError;
                    _log.Error("служба: движок не запущен: " + engineError);
                }
            }
            else
            {
                if (string.IsNullOrEmpty(_unsupportedReason))
                {
                    _unsupportedReason = DescribeReason(chipId);
                }

                _log.Info("служба: машина не поддерживается (" + _unsupportedReason + "), управление у прошивки");
            }

            _server = new IpcServer(AppPaths.PipeName, HandleRequest, _log);
            _server.ClientsChanged += OnClientsChanged;
            if (!_server.Start(out string serverError))
            {
                error = string.IsNullOrEmpty(serverError) ? "ipc_start_failed" : serverError;
                _lastError = "ipc_error";
                _log.Error("служба: IPC не запущен: " + error);
                Stop();
                return false;
            }

            _watchdogIterations = -1;
            _watchdogSeenTicks = Environment.TickCount64;
            _watchdogThread = new Thread(WatchdogLoop)
            {
                IsBackground = true,
                Name = "minifaner-watchdog",
            };
            _watchdogThread.Start();
            _started = true;
            _clock.Start();
            _log.Info("служба: запущена, модель " + (_model?.Id ?? "не определена") + ", профиль «" + _activeProfile.Name + "»");
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            _lastError = "start_failed";
            _log.Exception("служба: запуск не удался", ex);
            return false;
        }
    }

    void OpenEc()
    {
        EcController controller = new();
        controller.Log = _log;
        try
        {
            if (!controller.Open(_modulePath, out string openError))
            {
                _lastError = "ec_error";
                _moduleError = openError;
                _log.Error("служба: PawnIO не открыт: " + openError);
                controller.Dispose();
                return;
            }

            if (!controller.EnterConfig(out string configError))
            {
                _lastError = "ec_error";
                _moduleError = configError;
                _log.Error("служба: SMFI не открыт: " + configError);
                controller.Dispose();
                return;
            }

            _ec = controller;
            _lastError = null;
            _moduleError = string.Empty;
            _log.Info("служба: EC открыт, chip id 0x" + controller.ChipId.ToString("X4") + ", PawnIO " + controller.Version);
        }
        catch (Exception ex)
        {
            controller.Dispose();
            _lastError = "ec_error";
            _moduleError = ex.Message;
            _log.Exception("служба: открытие EC", ex);
        }
    }

    void ResolveModel(int chipId)
    {
        string? overrideId = _config.Machine.OverrideModel;
        if (!string.IsNullOrWhiteSpace(overrideId))
        {
            MachineModel? overridden = _catalog.Find(overrideId);
            if (overridden != null)
            {
                if (overridden.MaxDuty < 80 || overridden.MaxDuty > 200)
                {
                    _log.Error("модель: у переопределения «" + overridden.Id + "» подозрительный предел скорости " + overridden.MaxDuty + ", модель игнорируется, выполняется автоопределение");
                }
                else
                {
                    _model = overridden;
                    _log.Info("модель: выбрана вручную «" + overridden.Id + "» (" + overridden.Name + ")");
                    return;
                }
            }

            _log.Error("модель: переопределение «" + overrideId + "» не найдено");
        }

        if (!_config.Machine.AutoDetect)
        {
            _log.Info("модель: автоопределение отключено");
            return;
        }

        DetectionResult detection = ModelDetector.Detect(_catalog, _identity, chipId);
        _model = detection.Model;
        if (detection.Model != null)
        {
            _log.Info("модель: определена «" + detection.Model.Id + "», счёт " + detection.Score);
        }
        else
        {
            _log.Info("модель: не определена, причина " + detection.Reason + ", счёт " + detection.Score);
        }
    }

    void RepairModel()
    {
        if (_model == null)
        {
            return;
        }

        try
        {
            if (!ModelRepair.Apply(_model, _identity))
            {
                return;
            }

            _log.Info("модель: параметры исправлены для FIREBAT AM02 / GMKtec M5 Plus — живой регистр скорости 0x" + _model.DutyReg.ToString("X4") + ", тахометр 0x" + _model.Rpm.HiAddr.ToString("X4") + ":0x" + _model.Rpm.LoAddr.ToString("X4") + ", предел скорости " + _model.MaxDuty);
            if (_catalog.SaveModel(AppPaths.ModelsDirectory, _model, out string path, out string error))
            {
                _log.Info("модель: исправленный файл сохранён: " + path);
            }
            else
            {
                _log.Error("модель: не удалось сохранить исправленный файл: " + error);
            }
        }
        catch (Exception ex)
        {
            _log.Exception("модель: исправление параметров", ex);
        }
    }

    bool TryOverrideFallback(int chipId, MachineModel rejected, out string reason)
    {
        reason = string.Empty;
        MachineModel? fallback = ModelDetector.Detect(_catalog, _identity, chipId).Model;
        if (fallback == null)
        {
            return false;
        }

        if (!VerifyModel(fallback, out reason))
        {
            return false;
        }

        _model = fallback;
        if (string.Equals(fallback.Id, rejected.Id, StringComparison.OrdinalIgnoreCase))
        {
            _log.Info("модель: повторная проверка «" + fallback.Id + "» после отказа переопределения пройдена");
        }
        else
        {
            _log.Info("модель: вместо переопределения «" + rejected.Id + "» принята «" + fallback.Id + "»");
        }

        return true;
    }

    bool VerifyModel(MachineModel model, out string reason)
    {
        EcController? controller = _ec;
        if (controller != null && _verification.IsVerified(model.Id, controller.ChipId, controller.Version))
        {
            reason = string.Empty;
            _log.Info("модель: «" + model.Id + "» проверена ранее, проба скорости пропущена");
            return true;
        }

        if (!VerifyModel(controller!, model, _log, _activeProfile.GuardTemp, Limits().HardReleaseTemp, out reason))
        {
            return false;
        }

        if (controller != null)
        {
            _verification.Remember(model.Id, controller.ChipId, controller.Version);
        }

        return true;
    }

    internal static bool VerifyModel(IFanHardware ec, MachineModel model, ILogSink log, int guardTemp, int hardReleaseTemp, out string reason)
    {
        reason = string.Empty;
        int temp = ec.ReadRegister(model.TempReg);
        if (temp < ProbeTempMin || temp > ProbeTempMax)
        {
            reason = "ec_no_temperature";
            return false;
        }

        if (temp >= hardReleaseTemp)
        {
            reason = "hot_start";
            log.Error("модель: температура " + temp + " °C не ниже аварийного порога " + hardReleaseTemp + " °C, проверка связи пропущена, запись запрещена (hot_start)");
            return false;
        }

        if (temp >= guardTemp)
        {
            reason = "hot_start";
            log.Error("модель: температура " + temp + " °C не ниже порога защиты профиля " + guardTemp + " °C, проверка связи пропущена из-за высокой температуры, запись не выполняется (hot_start)");
            return false;
        }

        int beforeDuty = ec.ReadRegister(model.DutyReg);
        int beforeRpm = -1;
        if (model.HasTachometer)
        {
            int high = ec.ReadRegister(model.Rpm.HiAddr);
            int low = ec.ReadRegister(model.Rpm.LoAddr);
            if (high >= 0 && low >= 0)
            {
                beforeRpm = model.Rpm.Decode(high, low);
            }
        }

        int probe = Math.Clamp(60, Math.Max(EngineProfile.DutyMinFloor, model.MinDuty), model.EffectiveMaxDuty(180));
        try
        {
            if (!WriteProbeDuty(ec, model, probe))
            {
                reason = "write_failed";
                log.Error("модель: «" + model.Id + "» запись скорости " + probe + " не выполнена, скорость до теста " + beforeDuty);
                return false;
            }

            long started = Environment.TickCount64;
            int writes = 1;
            while (Environment.TickCount64 - started < ProbeHoldMs)
            {
                Thread.Sleep(ProbeRewriteMs);
                if (!WriteProbeDuty(ec, model, probe))
                {
                    reason = "write_failed";
                    log.Error("модель: «" + model.Id + "» удержание скорости " + probe + " прервано через " + (Environment.TickCount64 - started) + " мс, записей " + writes + ", скорость до теста " + beforeDuty);
                    return false;
                }

                writes++;
            }

            long heldMs = Environment.TickCount64 - started;
            int afterDuty = ec.ReadRegister(model.DutyReg);
            int afterTemp = ec.ReadRegister(model.TempReg);
            int afterRpm = -1;
            if (model.HasTachometer)
            {
                int high = ec.ReadRegister(model.Rpm.HiAddr);
                int low = ec.ReadRegister(model.Rpm.LoAddr);
                if (high >= 0 && low >= 0)
                {
                    afterRpm = model.Rpm.Decode(high, low);
                }
            }

            bool dutyOk = afterDuty >= 0 && Math.Abs(afterDuty - probe) <= ProbeDutyTolerance;
            bool rpmOk = beforeRpm > 0 && afterRpm > 0 && Math.Abs(afterRpm - beforeRpm) > Math.Max(50, beforeRpm / 50);
            bool needRpm = model.HasTachometer && beforeRpm >= 300;
            bool tempOk = afterTemp >= ProbeTempMin && afterTemp <= ProbeTempMax;
            if (model.HasTachometer && beforeRpm == 0)
            {
                log.Info("модель: «" + model.Id + "» обороты не проверены: вентилятор стоит ниже порога включения");
            }

            if (!tempOk || !dutyOk || (needRpm && !rpmOk))
            {
                reason = "no_response";
                log.Error("модель: «" + model.Id + "» не ответила за " + heldMs + " мс удержания, температура " + temp + " -> " + afterTemp + ", скорость " + beforeDuty + " -> " + afterDuty + " (запись " + probe + ", записей " + writes + "), обороты " + beforeRpm + " -> " + afterRpm);
                return false;
            }

            log.Info("модель: «" + model.Id + "» отвечает, связь подтверждена по скорости, температура " + temp + " C, скорость " + beforeDuty + " -> " + afterDuty + " (запись " + probe + ", удержание " + heldMs + " мс), обороты " + beforeRpm + " -> " + afterRpm);
            return true;
        }
        finally
        {
            if (model.LevelReg != ModelRegisters.NoRegister && model.LevelValue > 0)
            {
                ec.WriteRegister(model.LevelReg, model.LevelValue);
            }
        }
    }

    static bool WriteProbeDuty(IFanHardware ec, MachineModel model, int duty)
    {
        if (model.LevelReg != ModelRegisters.NoRegister)
        {
            if (ec is IPairedRegisters paired)
            {
                return paired.WriteRegisters(model.LevelReg, model.LevelValue, model.DutyReg, duty);
            }

            return ec.WriteRegister(model.LevelReg, model.LevelValue) && ec.WriteRegister(model.DutyReg, duty);
        }

        return ec.WriteRegister(model.DutyReg, duty);
    }

    string DescribeReason(int chipId)
    {
        if (chipId < 0)
        {
            return "ec_chip_not_detected";
        }

        if (chipId != ((EcController.ChipHigh << 8) | EcController.ChipLow))
        {
            return "ec_chip_unexpected";
        }

        return "smbios_no_match";
    }

    EngineLimits Limits()
    {
        return new EngineLimits
        {
            MinDuty = EngineProfile.DutyMinFloor,
            MaxDuty = MachineModel.HardDutyCeiling,
            HardReleaseTemp = EngineLimits.HardReleaseTempDefault,
        };
    }

    bool StartEngine(out string error)
    {
        error = string.Empty;
        if (_ec == null || _model == null || _profiles == null)
        {
            error = "no_hardware";
            return false;
        }

        int modelMax = _model.EffectiveMaxDuty(EngineProfile.DutyMaxCeiling);
        _activeProfile = _profiles.GetOrEnsure(_config.ActiveProfile, modelMax);
        SyncActiveProfileKey();
        FanEngine engine = new(_ec, _model, _log, Limits(), _activeProfile, _config.Sync);
        if (!engine.Start(out error))
        {
            engine.Dispose();
            return false;
        }

        _engine = engine;
        engine.Published += OnEnginePublished;
        engine.SetTelemetryDemand((_server?.ClientCount ?? 0) > 0);
        _watchdogIterations = engine.Iterations;
        if (FanModes.TryParse(_activeProfile.Mode, out FanMode parsed) && parsed != FanMode.Curve)
        {
            if (parsed == FanMode.Manual)
            {
                engine.SetManualDuty(_activeProfile.ManualDuty);
            }

            engine.SetMode(parsed);
        }

        return true;
    }

    FanState BuildFallbackState()
    {
        return new FanState
        {
            Ready = _started,
            Supported = _model != null,
            ModelId = _model?.Id ?? string.Empty,
            ModelName = _model?.Name ?? string.Empty,
            Temp = -1,
            Rpm = -1,
            Duty = -1,
            Mode = FanMode.Auto,
            Profile = _engine?.ProfileName ?? _activeProfile.Name,
            Source = "firmware",
            Guard = false,
            UptimeSec = (long)_clock.Elapsed.TotalSeconds,
            Error = _lastError,
            Reason = _unsupportedReason,
        };
    }

    public IpcResponse HandleRequest(IpcRequest request)
    {
        string cmd = request.Cmd.Trim().ToLowerInvariant();
        switch (cmd)
        {
            case "get_state":
            case "subscribe":
                return WithCalibration(IpcResponse.Success(request.Id, CurrentState));
            case "set_profile":
                return SetProfile(request);
            case "set_mode":
                return SetMode(request);
            case "set_manual_duty":
                return SetManualDuty(request);
            case "list_profiles":
                return WithCalibration(IpcResponse.WithProfiles(request.Id, ListProfiles()));
            case "save_profile":
                return SaveProfile(request);
            case "delete_profile":
                return DeleteProfile(request);
            case "export_config":
                return IpcResponse.WithConfig(request.Id, _config);
            case "import_config":
                return ImportConfig(request);
            case "save_settings":
                return SaveSettings(request);
            case "export_diagnostics":
                return ExportDiagnostics(request);
            case "get_model":
                return WithCalibration(IpcResponse.Success(request.Id, CurrentState, _model == null ? string.Empty : (_model.Id + "|" + _model.Name + "|" + _model.DutyReg + "|" + _model.MaxDuty)));
            case "calibrate_start":
                return StartCalibration(request);
            case "calibrate_status":
                return WithCalibration(IpcResponse.Success(request.Id, CurrentState));
            case "calibrate_cancel":
                return CancelCalibration(request);
            case "shutdown":
                _log.Info("служба: получена команда остановки по IPC");
                ShutdownRequested?.Invoke();
                return WithCalibration(IpcResponse.Success(request.Id, CurrentState, L.T("служба останавливается", "service is stopping")));
            default:
                return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.F("неизвестная команда: {0}", "unknown command: {0}", request.Cmd));
        }
    }

    List<EngineProfile> ListProfiles()
    {
        lock (_sync)
        {
            return _profiles?.Profiles.ToList() ?? new List<EngineProfile>();
        }
    }

    IpcResponse WithCalibration(IpcResponse response)
    {
        CalibrationStatus snapshot;
        lock (_sync)
        {
            snapshot = _calibration.Clone();
        }

        return response.WithCalibration(snapshot);
    }

    IpcResponse SetProfile(IpcRequest request)
    {
        string? name = request.GetString("name");
        if (string.IsNullOrWhiteSpace(name))
        {
            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.T("не указано имя профиля", "profile name is not specified"));
        }

        lock (_sync)
        {
            EngineProfile? profile = _profiles?.Resolve(name);
            if (profile == null)
            {
                return IpcResponse.Failure(request.Id, IpcErrorCodes.BadProfile, L.F("профиль не найден: {0}", "profile not found: {0}", name));
            }

            _activeProfile = profile;
            if (_engine != null)
            {
                _engine.ApplyProfile(profile);
                FanMode mode = FanMode.Curve;
                FanModes.TryParse(profile.Mode, out mode);
                if (mode == FanMode.Auto)
                {
                    _engine.SetMode(FanMode.Auto);
                }
                else if (mode == FanMode.Manual)
                {
                    _engine.SetManualDuty(profile.ManualDuty);
                    _engine.SetMode(FanMode.Manual);
                }
                else
                {
                    _engine.SetMode(FanMode.Curve);
                }
            }

            _config.ActiveProfile = StoredProfileKey(profile);
            SaveConfig();
            string message = _engine != null
                ? L.F("профиль «{0}» применён", "profile {0} applied", profile.Name)
                : L.F("профиль «{0}» выбран, управление у прошивки", "profile {0} selected, control is with firmware", profile.Name);
            return WithCalibration(IpcResponse.Success(request.Id, CurrentState, message));
        }
    }

    IpcResponse SetMode(IpcRequest request)
    {
        string? raw = request.GetString("mode");
        if (!FanModes.TryParse(raw, out FanMode mode))
        {
            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.F("неизвестный режим: {0}", "unknown mode: {0}", raw ?? "null"));
        }

        lock (_sync)
        {
            if (_engine == null)
            {
                if (mode == FanMode.Auto)
                {
                    return WithCalibration(IpcResponse.Success(request.Id, CurrentState, L.T("прошивка уже управляет вентилятором", "firmware already controls the fan")));
                }

                return IpcResponse.Failure(request.Id, IpcErrorCodes.NotReady, L.F("движок не запущен: {0}", "engine is not running: {0}", _lastError ?? L.T("машина не поддерживается", "machine is not supported")));
            }

            if (mode == FanMode.Manual)
            {
                int duty = request.GetInt("duty", -1);
                if (duty > 0)
                {
                    if (duty < EngineProfile.DutyMinFloor || duty > EngineProfile.DutyMaxCeiling)
                    {
                        return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.F("скорость вне диапазона {0}..{1}: {2}", "speed is outside the {0}..{1} range: {2}", EngineProfile.DutyMinFloor, EngineProfile.DutyMaxCeiling, duty));
                    }

                    int limit = MachineModel.HardDutyCeiling;
                    if (_model != null)
                    {
                        limit = Math.Min(limit, _model.EffectiveMaxDuty(_activeProfile.MaxDuty));
                    }

                    _engine.SetManualDuty(Math.Clamp(duty, EngineProfile.DutyMinFloor, limit));
                }
            }

            _engine.SetMode(mode);
            return WithCalibration(IpcResponse.Success(request.Id, _engine.State, L.F("режим «{0}»", "mode {0}", FanModes.ToRussian(mode))));
        }
    }

    IpcResponse SetManualDuty(IpcRequest request)
    {
        int duty = request.GetInt("duty", -1);
        if (duty < EngineProfile.DutyMinFloor || duty > EngineProfile.DutyMaxCeiling)
        {
            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.F("скорость вне диапазона {0}..{1}: {2}", "speed is outside the {0}..{1} range: {2}", EngineProfile.DutyMinFloor, EngineProfile.DutyMaxCeiling, duty));
        }

        lock (_sync)
        {
            if (_engine == null)
            {
                return IpcResponse.Failure(request.Id, IpcErrorCodes.NotReady, L.F("движок не запущен: {0}", "engine is not running: {0}", _lastError ?? L.T("машина не поддерживается", "machine is not supported")));
            }

            int max = MachineModel.HardDutyCeiling;
            if (_model != null)
            {
                int modelMax = _model.EffectiveMaxDuty(_activeProfile.MaxDuty);
                if (modelMax < max)
                {
                    max = modelMax;
                }
            }

            int applied = Math.Clamp(duty, EngineProfile.DutyMinFloor, max);
            _engine.SetManualDuty(applied);
            if (applied != duty)
            {
                return WithCalibration(IpcResponse.Success(request.Id, _engine.State, L.F("скорость ограничена моделью: {0}", "speed limited by the model: {0}", applied)));
            }

            return WithCalibration(IpcResponse.Success(request.Id, _engine.State));
        }
    }

    IpcResponse SaveProfile(IpcRequest request)
    {
        JsonElement? body = request.GetObject("profile");
        if (body == null)
        {
            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.T("не передан объект profile", "profile object is not provided"));
        }

        EngineProfile? profile;
        try
        {
            profile = JsonSerializer.Deserialize<EngineProfile>(body.Value.GetRawText(), ConfigStore.JsonOptions);
        }
        catch (JsonException ex)
        {
            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.F("профиль не разобран: {0}", "profile could not be parsed: {0}", ex.Message));
        }

        if (profile == null || string.IsNullOrWhiteSpace(profile.Name))
        {
            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadProfile, L.T("профиль без имени", "profile has no name"));
        }

        lock (_sync)
        {
            if (_profiles == null)
            {
                return IpcResponse.Failure(request.Id, IpcErrorCodes.NotReady, L.T("хранилище профилей не готово", "profile storage is not ready"));
            }

            int modelMax = _model?.EffectiveMaxDuty(EngineProfile.DutyMaxCeiling) ?? 180;
            if (!_profiles.Save(profile, modelMax, out string saveError))
            {
                return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.F("профиль не сохранён: {0}", "profile was not saved: {0}", saveError));
            }

            bool applied = false;
            if (_engine != null && ReferencesProfile(_config.ActiveProfile, profile.Name))
            {
                EngineProfile refreshed = _profiles.Find(profile.Name) ?? profile;
                _activeProfile = refreshed;
                _engine.ApplyProfile(refreshed);
                applied = true;
            }

            return WithCalibration(IpcResponse.Success(request.Id, CurrentState, applied ? L.F("профиль «{0}» сохранён и применён", "profile {0} saved and applied", profile.Name) : L.F("профиль «{0}» сохранён", "profile {0} saved", profile.Name)));
        }
    }

    IpcResponse DeleteProfile(IpcRequest request)
    {
        string? name = request.GetString("name");
        if (string.IsNullOrWhiteSpace(name))
        {
            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.T("не указано имя профиля", "profile name is not specified"));
        }

        lock (_sync)
        {
            if (_profiles == null)
            {
                return IpcResponse.Failure(request.Id, IpcErrorCodes.NotReady, L.T("хранилище профилей не готово", "profile storage is not ready"));
            }

            EngineProfile? target = _profiles.Resolve(name);
            if (target == null)
            {
                return IpcResponse.Failure(request.Id, IpcErrorCodes.BadProfile, L.F("профиль не удалён: {0}", "profile was not deleted: {0}", L.T("профиль не найден", "profile not found")));
            }

            bool wasActive = ReferencesProfile(_config.ActiveProfile, target.Name);
            if (!_profiles.Delete(target.Name, out string deleteError))
            {
                return IpcResponse.Failure(request.Id, IpcErrorCodes.BadProfile, L.F("профиль не удалён: {0}", "profile was not deleted: {0}", deleteError));
            }

            if (wasActive)
            {
                EngineProfile fallback = _profiles.FindBuiltin("quiet") ?? _profiles.Profiles.FirstOrDefault() ?? EngineProfile.CreateBuiltin("quiet", _model?.MaxDuty ?? 180);
                _config.ActiveProfile = StoredProfileKey(fallback);
                _activeProfile = fallback;
                _engine?.ApplyProfile(fallback);
                if (_engine != null)
                {
                    _engine.SetMode(FanMode.Curve);
                }

                SaveConfig();
            }

            return WithCalibration(IpcResponse.Success(request.Id, CurrentState, L.F("профиль «{0}» удалён", "profile {0} deleted", target.Name)));
        }
    }

    IpcResponse ImportConfig(IpcRequest request)
    {
        JsonElement? body = request.GetObject("config");
        if (body == null)
        {
            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.T("не передан объект config", "config object is not provided"));
        }

        AppConfig? imported;
        try
        {
            imported = JsonSerializer.Deserialize<AppConfig>(body.Value.GetRawText(), ConfigStore.JsonOptions);
        }
        catch (JsonException ex)
        {
            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.F("настройки не разобраны: {0}", "settings could not be parsed: {0}", ex.Message));
        }

        if (imported == null)
        {
            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.T("пустые настройки", "settings are empty"));
        }

        lock (_sync)
        {
            L.SetLanguage(imported.Ui?.Language);
            List<string> warnings = imported.Normalize();
            _config = imported;
            L.SetLanguage(_config.Ui?.Language);
            _log.Level = LogLevels.Parse(_config.Service.LogLevel, LogLevel.Off);
            SaveConfig();
            if (_profiles != null)
            {
                _profiles.Load(_model?.EffectiveMaxDuty(EngineProfile.DutyMaxCeiling) ?? 180);
            }

            if (_engine != null && _profiles != null)
            {
                EngineProfile profile = _profiles.GetOrEnsure(_config.ActiveProfile, _model?.EffectiveMaxDuty(EngineProfile.DutyMaxCeiling) ?? 180);
                _activeProfile = profile;
                _engine.ApplyProfile(profile);
            }

            string message = warnings.Count > 0 ? L.F("настройки применены, предупреждений: {0}", "settings applied, warnings: {0}", warnings.Count) : L.T("настройки применены", "settings applied");
            return WithCalibration(IpcResponse.Success(request.Id, CurrentState, message));
        }
    }

    IpcResponse SaveSettings(IpcRequest request)
    {
        JsonElement? body = request.GetObject("config");
        if (body == null)
        {
            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.T("не передан объект config", "config object is not provided"));
        }

        AppConfig? imported;
        try
        {
            imported = JsonSerializer.Deserialize<AppConfig>(body.Value.GetRawText(), ConfigStore.JsonOptions);
        }
        catch (JsonException ex)
        {
            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.F("настройки не разобраны: {0}", "settings could not be parsed: {0}", ex.Message));
        }

        if (imported == null)
        {
            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.T("пустые настройки", "settings are empty"));
        }

        lock (_sync)
        {
            _config.Service.LogLevel = imported.Service.LogLevel;
            _config.Ui = imported.Ui;
            L.SetLanguage(imported.Ui?.Language);
            List<string> warnings = _config.Normalize();
            L.SetLanguage(_config.Ui.Language);
            _log.Level = LogLevels.Parse(_config.Service.LogLevel, LogLevel.Off);
            SaveConfig();
            string message = warnings.Count > 0 ? L.F("настройки применены, предупреждений: {0}", "settings applied, warnings: {0}", warnings.Count) : L.T("настройки применены", "settings applied");
            return WithCalibration(IpcResponse.Success(request.Id, CurrentState, message));
        }
    }

    IpcResponse ExportDiagnostics(IpcRequest request)
    {
        string folder = DiagnosticsExport.Export(this, null, out string error);
        if (string.IsNullOrWhiteSpace(folder))
        {
            _log.Error("диагностика: экспорт не удался: " + error);
            return IpcResponse.Failure(request.Id, IpcErrorCodes.EcError, L.F("не удалось сохранить диагностику: {0}", "failed to save diagnostics: {0}", error));
        }

        _log.Info("диагностика: сохранена в " + folder);
        return WithCalibration(IpcResponse.Success(request.Id, CurrentState, folder));
    }

    internal static string StoredProfileKey(EngineProfile profile)
    {
        return ProfileStore.KeyOf(profile);
    }

    void SyncActiveProfileKey()
    {
        string canonical = ProfileStore.KeyOf(_activeProfile);
        string stored = (_config.ActiveProfile ?? string.Empty).Trim();
        if (string.Equals(stored, canonical, StringComparison.Ordinal))
        {
            return;
        }

        _config.ActiveProfile = canonical;
        SaveConfig();
        _log.Info("профили: активный профиль «" + stored + "» разрешён в «" + _activeProfile.Name + "», сохранено «" + canonical + "»");
    }

    internal static bool ReferencesProfile(string? stored, string? name)
    {
        string storedText = (stored ?? string.Empty).Trim();
        string nameText = (name ?? string.Empty).Trim();
        if (string.Equals(storedText, nameText, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string storedId = EngineProfile.BuiltinId(storedText);
        if (storedId.Length > 0 && string.Equals(storedId, EngineProfile.BuiltinId(nameText), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string storedSlug = ProfileStore.Slug(storedText);
        return storedSlug.Length > 0 && string.Equals(storedSlug, ProfileStore.Slug(nameText), StringComparison.OrdinalIgnoreCase);
    }

    void SaveConfig()
    {
        if (ConfigStore.Save(_config, AppPaths.ConfigFile, out string error))
        {
            return;
        }

        _log.Error("конфигурация: не сохранена: " + error);
    }

    IpcResponse StartCalibration(IpcRequest request)
    {
        lock (_sync)
        {
            if (_calibrationThread is { IsAlive: true })
            {
                return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.T("калибровка уже выполняется", "calibration is already running"));
            }

            if (_ec == null)
            {
                return IpcResponse.Failure(request.Id, IpcErrorCodes.EcError, L.F("нет связи с EC: {0}", "no EC connection: {0}", _lastError ?? L.T("неизвестная ошибка", "unknown error")));
            }

            if (_engine != null)
            {
                _engine.Stop();
                _engine.Dispose();
                _engine = null;
            }

            _calibrationCts = new CancellationTokenSource();
            _calibrationResult = null;
            _calibration = new CalibrationStatus
            {
                Running = true,
                Stage = "starting",
                Message = L.T("запуск калибровки", "starting calibration"),
                Total = new CalibrationOptions().Duties.Length,
            };
            _calibrationThread = new Thread(() => RunCalibration())
            {
                IsBackground = true,
                Name = "minifaner-calibration",
            };
            _calibrationThread.Start();
            _log.Info("калибровка: запущена из IPC");
            return WithCalibration(IpcResponse.Success(request.Id, CurrentState, L.T("калибровка запущена", "calibration started")));
        }
    }

    IpcResponse CancelCalibration(IpcRequest request)
    {
        lock (_sync)
        {
            if (_calibrationThread is not { IsAlive: true })
            {
                return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, L.T("калибровка не выполняется", "calibration is not running"));
            }

            _calibrationCts?.Cancel();
            _calibration.Message = L.T("отмена калибровки", "cancelling calibration");
            return WithCalibration(IpcResponse.Success(request.Id, CurrentState, L.T("отмена калибровки запрошена", "calibration cancellation requested")));
        }
    }

    void RunCalibration()
    {
        CalibrationResult result = new();
        bool restartEngine = false;
        try
        {
            EcController? controller;
            CancellationToken token;
            CalibrationOptions options = new();
            lock (_sync)
            {
                controller = _ec;
                token = _calibrationCts?.Token ?? CancellationToken.None;
            }

            if (controller == null || !_started || _stopping)
            {
                return;
            }

            CalibrationRunner runner = new(controller, _log);
            lock (_sync)
            {
                _calibrationRunner = runner;
            }

            result = runner.Run(_identity, controller.ChipHighByte, controller.ChipLowByte, options, UpdateCalibration, token);

            lock (_sync)
            {
                _calibrationResult = result;
                _calibration.Running = false;
                _calibration.Finished = true;
                _calibration.Percent = 100;
                _calibration.Success = result.Success;
                _calibration.Cancelled = result.Cancelled;
                _calibration.Error = result.Error;
                _calibration.Report = result.Report;
                _calibration.Stage = result.Success ? "done" : result.Cancelled ? "cancelled" : "failed";
                _calibration.Message = result.Success ? L.T("калибровка завершена", "calibration complete") : result.Cancelled ? L.T("калибровка отменена", "calibration cancelled") : L.T("калибровка не удалась", "calibration failed");

                if (result.Success && result.Model != null)
                {
                    _calibration.ModelId = result.Model.Id;
                    _calibration.ModelName = result.Model.Name;
                    if (_catalog.SaveModel(AppPaths.ModelsDirectory, result.Model, out string path, out string saveError))
                    {
                        result.ModelPath = path;
                        _calibration.ModelPath = path;
                        _catalog.Add(result.Model);
                        _model = result.Model;
                        _unsupportedReason = string.Empty;
                        _config.Machine.OverrideModel = result.Model.Id;
                        SaveConfig();
                        restartEngine = true;
                        _log.Info("калибровка: модель сохранена " + path);
                    }
                    else
                    {
                        _calibration.Success = false;
                        _calibration.Stage = "failed";
                        _calibration.Error = L.F("модель не сохранена: {0}", "model was not saved: {0}", saveError);
                        result.Success = false;
                        _log.Error("калибровка: модель не сохранена: " + saveError);
                    }
                }

                if (_model != null && _ec != null && _profiles != null && _started && !_stopping)
                {
                    _profiles.Load(_model.EffectiveMaxDuty(EngineProfile.DutyMaxCeiling));
                    if (StartEngine(out string startError))
                    {
                        restartEngine = false;
                        _log.Info("калибровка: движок перезапущен");
                    }
                    else
                    {
                        _lastError = string.IsNullOrEmpty(startError) ? "engine_start_failed" : startError;
                        _log.Error("калибровка: движок не перезапущен: " + startError);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _log.Exception("калибровка: аварийное завершение", ex);
            lock (_sync)
            {
                _calibration.Running = false;
                _calibration.Finished = true;
                _calibration.Success = false;
                _calibration.Error = ex.Message;
                _calibration.Stage = "failed";
                _calibration.Message = L.T("калибровка прервана ошибкой", "calibration interrupted by an error");
            }
        }
        finally
        {
            if (restartEngine)
            {
                lock (_sync)
                {
                    if (_engine == null && _model != null && _ec != null && _profiles != null && _started && !_stopping)
                    {
                        _profiles.Load(_model.EffectiveMaxDuty(EngineProfile.DutyMaxCeiling));
                        StartEngine(out _);
                    }
                }
            }
        }
    }

    void UpdateCalibration(CalibrationProgress progress)
    {
        lock (_sync)
        {
            _calibration.Running = true;
            _calibration.Stage = progress.Stage;
            _calibration.Message = progress.Message;
            _calibration.Duty = progress.Duty;
            _calibration.Temp = progress.Temp;
            _calibration.Step = progress.Step;
            _calibration.Total = progress.Total;
            _calibration.Percent = progress.Percent;
        }
    }

    void OnClientsChanged()
    {
        IpcServer? server = _server;
        int clients = server?.ClientCount ?? 0;
        _engine?.SetTelemetryDemand(clients > 0);
        if (clients > 0)
        {
            return;
        }

        lock (_sync)
        {
            if (_engine == null)
            {
                return;
            }

            if (string.Equals(_activeProfile.OnClientExit, "auto", StringComparison.OrdinalIgnoreCase) && _engine.Mode != FanMode.Auto)
            {
                _engine.SetMode(FanMode.Auto);
                _log.Info("клиенты: UI отключён, по настройке профиля управление отпущено прошивке");
            }
        }
    }

    void OnEnginePublished()
    {
        if (Volatile.Read(ref _watchdogHandlesClosed) != 0)
        {
            return;
        }

        try
        {
            _watchdogSignal.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    void WatchdogLoop()
    {
        while (true)
        {
            int index;
            try
            {
                if (Volatile.Read(ref _watchdogHandlesClosed) != 0 || _watchdogStop.IsSet)
                {
                    return;
                }

                index = WaitHandle.WaitAny(_watchdogHandles, WatchdogWaitMs());
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (index == 0)
            {
                return;
            }

            WatchdogTick();
        }
    }

    void CloseWatchdogHandles()
    {
        if (Interlocked.Exchange(ref _watchdogHandlesClosed, 1) != 0)
        {
            return;
        }

        try
        {
            _watchdogStop.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            _watchdogSignal.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    int WatchdogWaitMs()
    {
        long remaining = WatchdogGraceMs() - (Environment.TickCount64 - _watchdogSeenTicks);
        if (remaining < 100)
        {
            return 100;
        }

        return remaining > int.MaxValue ? int.MaxValue : (int)remaining;
    }

    long WatchdogGraceMs()
    {
        int interval = Math.Max(100, _activeProfile.RewriteIntervalMs);
        return Math.Max(5000, interval * 3 + 1500L);
    }

    void WatchdogTick()
    {
        if (!_started || _stopping || _disposed)
        {
            return;
        }

        FanEngine? engine = _engine;
        long iterations = engine?.Iterations ?? -1;
        long now = Environment.TickCount64;
        if (engine != null && (engine.IsIdle || iterations != _watchdogIterations))
        {
            _watchdogIterations = iterations;
            _watchdogSeenTicks = now;
            _watchdogFailures = 0;
            return;
        }

        if (engine == null && !EngineExpected())
        {
            return;
        }

        long grace = WatchdogGraceMs();
        if (now - _watchdogSeenTicks < grace)
        {
            return;
        }

        bool escalate = false;
        lock (_sync)
        {
            if (!_started || _stopping || _disposed)
            {
                return;
            }

            _watchdogFailures++;
            _log.Error("сторож: " + (engine == null ? "движок отсутствует" : "движок не продвигается, итераций " + iterations) + ", сбой " + _watchdogFailures);
            if (_watchdogFailures == 1)
            {
                _watchdogSeenTicks = now;
                ReinitializeLocked();
                return;
            }

            escalate = true;
        }

        if (!escalate)
        {
            return;
        }

        RequestWatchdogShutdown();
    }

    bool EngineExpected()
    {
        lock (_sync)
        {
            if (!_started || _stopping || _disposed || _model == null)
            {
                return false;
            }

            return _calibrationThread is not { IsAlive: true };
        }
    }

    void RequestWatchdogShutdown()
    {
        _log.Error("сторож: повторный сбой, принудительный перезапуск службы");
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                Stop();
            }
            catch (Exception ex)
            {
                _log.Exception("сторож: остановка не удалась", ex);
            }

            try
            {
                _log.Flush();
            }
            catch
            {
            }

            Action? handler = ShutdownRequested;
            if (handler != null)
            {
                try
                {
                    handler();
                    return;
                }
                catch (Exception ex)
                {
                    _log.Exception("сторож: обработчик остановки не удался", ex);
                }
            }

            Environment.Exit(2);
        });
    }

    void Reinitialize()
    {
        lock (_sync)
        {
            ReinitializeLocked();
        }
    }

    void ReinitializeLocked()
    {
        if (!_started || _stopping || _disposed)
        {
            return;
        }

        _log.Error("сторож: переинициализация PawnIO");
        if (_engine != null)
        {
            _engine.Published -= OnEnginePublished;
            _engine.Stop();
            _engine.Dispose();
            _engine = null;
        }

        if (_ec != null)
        {
            _ec.ExitConfig();
            _ec.Dispose();
            _ec = null;
        }

        if (string.IsNullOrWhiteSpace(_modulePath))
        {
            _log.Error("сторож: путь к LpcIO.bin неизвестен");
            return;
        }

        OpenEc();
        if (_ec == null)
        {
            _log.Error("сторож: EC не переоткрыт");
            return;
        }

        if (_model != null && !StartEngine(out string error))
        {
            _lastError = string.IsNullOrEmpty(error) ? "engine_start_failed" : error;
            _log.Error("сторож: движок не перезапущен: " + error);
            return;
        }

        _watchdogIterations = _engine?.Iterations ?? -1;
        _watchdogSeenTicks = Environment.TickCount64;
        _log.Info("сторож: восстановление выполнено");
    }

    public void ReleaseControl()
    {
        lock (_sync)
        {
            if (_engine == null || _engine.Mode == FanMode.Auto)
            {
                return;
            }

            _engine.SetMode(FanMode.Auto);
            _log.Info("служба: управление отпущено прошивке по завершении сеанса");
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            if (_stopping)
            {
                return;
            }

            _stopping = true;
            _started = false;
        }

        Thread? watchdogThread = _watchdogThread;
        _watchdogThread = null;
        try
        {
            _watchdogStop.Set();
            _watchdogSignal.Set();
        }
        catch (ObjectDisposedException)
        {
        }

        if (watchdogThread != null && watchdogThread != Thread.CurrentThread)
        {
            watchdogThread.Join(2000);
        }

        CancellationTokenSource? cts;
        Thread? calibrationThread;
        CalibrationRunner? calibrationRunner;
        lock (_sync)
        {
            cts = _calibrationCts;
            calibrationThread = _calibrationThread;
            calibrationRunner = _calibrationRunner;
            _calibrationCts = null;
        }

        bool calibrationStopped = true;
        try
        {
            cts?.Cancel();
            try
            {
                calibrationRunner?.Abort();
            }
            catch (Exception ex)
            {
                _log.Exception("служба: прерывание калибровки", ex);
            }

            if (calibrationThread != null)
            {
                calibrationStopped = calibrationThread.Join(2000);
                if (!calibrationStopped)
                {
                    _log.Error("служба: калибровка не завершилась за 2 с, EC не закрывается");
                }
            }
        }
        catch (Exception ex)
        {
            _log.Exception("служба: остановка калибровки", ex);
        }
        finally
        {
            cts?.Dispose();
        }

        IpcServer? server = _server;
        _server = null;
        try
        {
            server?.Stop();
            server?.Dispose();
        }
        catch (Exception ex)
        {
            _log.Exception("служба: остановка IPC", ex);
        }

        bool engineStopped = true;
        lock (_sync)
        {
            if (_engine != null)
            {
                FanEngine engine = _engine;
                _engine = null;
                engine.Published -= OnEnginePublished;
                engine.Stop();
                engineStopped = !engine.IsRunning;
                if (engineStopped)
                {
                    engine.Dispose();
                }
                else
                {
                    _log.Error("служба: поток движка не остановился, EC остаётся открытым до завершения процесса");
                }
            }

            if (_ec != null && calibrationStopped && engineStopped)
            {
                _ec.ExitConfig();
                _ec.Dispose();
                _ec = null;
            }
        }

        CloseWatchdogHandles();

        _log.Info(engineStopped
            ? "служба: остановлена, вентилятор отпущен прошивке"
            : "служба: остановлена, EC оставлен открытым до завершения процесса");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }
}
