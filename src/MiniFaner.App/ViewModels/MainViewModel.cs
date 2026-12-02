using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using MiniFaner.App.Controls;
using MiniFaner.App.Localization;
using MiniFaner.App.Services;
using MiniFaner.Core;
using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Ipc;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Setup;
using Microsoft.Win32;

namespace MiniFaner.App.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    readonly IpcBridge _bridge;
    readonly Dispatcher _dispatcher;
    readonly DispatcherTimer _calibrationTimer;
    readonly DispatcherTimer _dutyTimer;
    readonly DispatcherTimer _errorTimer;
    FanState _state = FanState.Empty;
    AppConfig? _config;
    bool _connected;
    bool _settingsLoaded;
    bool _dutyDirty;
    readonly Action _connectedHandler;
    readonly Action _disconnectedHandler;
    readonly Action<FanState> _stateHandler;
    int _dutyInFlight;
    int _lastSentDuty = -1;
    int _disposed;
    bool _readyRaised;
    bool _portableMode;
    bool _startupGrace = true;
    readonly DispatcherTimer _startupGraceTimer;
    ServiceSnapshot _service = ServiceControl.Query();
    bool _serviceBusy;
    FanMode _lastOwnedMode = FanMode.Curve;
    readonly DispatcherTimer _serviceTimer;
    bool _calibrationRunning;
    bool _calibrationFinished;
    bool _calibrationSuccess;
    string _statusText = L.T("Поиск службы…", "Searching for service…");
    string _errorText = string.Empty;
    string _modelName = string.Empty;
    string _modelId = string.Empty;
    string _modelDetail = string.Empty;
    int _modelMaxDuty = 180;
    string _activeGuardText = "86 °C";
    int _manualDuty = 120;
    EngineProfile? _selectedProfile;
    string _calibrationStageText = string.Empty;
    string _calibrationMessage = string.Empty;
    double _calibrationPercent;
    string _calibrationDutyText = "--";
    string _calibrationTempText = "--";
    string _calibrationReport = string.Empty;
    string _calibrationModelPath = string.Empty;
    string _calibrationStepText = string.Empty;

    public MainViewModel(IpcBridge bridge)
    {
        _bridge = bridge;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _connectedHandler = () => OnUi(HandleConnected);
        _disconnectedHandler = () => OnUi(HandleDisconnected);
        _stateHandler = state => OnUi(() => ApplyState(state));
        _bridge.Connected += _connectedHandler;
        _bridge.Disconnected += _disconnectedHandler;
        _bridge.StateChanged += _stateHandler;
        _calibrationTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, (sender, args) => PollCalibration(), _dispatcher);
        _calibrationTimer.Stop();
        _dutyTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(180), DispatcherPriority.Background, (sender, args) => PushManualDuty(), _dispatcher);
        _dutyTimer.Stop();
        _errorTimer = new DispatcherTimer(TimeSpan.FromSeconds(8), DispatcherPriority.Background, (sender, args) => ClearError(), _dispatcher);
        _errorTimer.Stop();
        _serviceTimer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (sender, args) => RefreshServiceState(), _dispatcher);
        _serviceTimer.Start();
        _startupGraceTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(IpcBridge.StartupGraceMs), DispatcherPriority.Background, (sender, args) => EndStartupGrace(), _dispatcher);
        _startupGraceTimer.Stop();

        SetModeCommand = new RelayCommand(parameter => _ = SetModeAsync(parameter as string));
        ApplyProfileCommand = new RelayCommand(parameter => ApplyProfile(parameter as string));
        SaveProfileCommand = new RelayCommand(() => _ = SaveProfileAsync());
        DeleteProfileCommand = new RelayCommand(() => _ = DeleteProfileAsync());
        NewProfileCommand = new RelayCommand(NewProfile);
        DuplicateProfileCommand = new RelayCommand(DuplicateProfile);
        RefreshCommand = new RelayCommand(() => _ = RefreshAsync(true));
        CalibrateStartCommand = new RelayCommand(() => _ = StartCalibrationAsync());
        CalibrateCancelCommand = new RelayCommand(() => _ = CancelCalibrationAsync());
        SaveSettingsCommand = new RelayCommand(() => _ = SaveSettingsAsync());
        ExportConfigCommand = new RelayCommand(ExportConfig);
        ImportConfigCommand = new RelayCommand(() => _ = ImportConfigAsync());
        ExportDiagnosticsCommand = new RelayCommand(() => _ = ExportDiagnosticsAsync());
        OpenDataFolderCommand = new RelayCommand(OpenDataFolder);
        OpenLogCommand = new RelayCommand(OpenLog);
        OpenModelsFolderCommand = new RelayCommand(OpenModelsFolder);
        ShutdownServiceCommand = new RelayCommand(() => _ = StopServiceAsync());
        ClearErrorCommand = new RelayCommand(ClearError);
        InstallServiceCommand = new RelayCommand(() => _ = InstallServiceAsync());
        StartServiceCommand = new RelayCommand(() => _ = StartServiceAsync());
        RemoveServiceCommand = new RelayCommand(() => _ = RemoveServiceAsync());
        PortableModeCommand = new RelayCommand(() => App.Current.StartPortableMode());
        StartStandaloneCommand = new RelayCommand(StartStandalone);
    }

    public event Action<bool>? Ready;

    public event Action? SettingsSaved;

    public HistoryBuffer History { get; } = new(300);

    public ObservableCollection<EngineProfile> Profiles { get; } = new();

    public ProfileDraft Draft { get; } = new();

    public SettingsDraft Settings { get; } = new();

    public RelayCommand SetModeCommand { get; }

    public RelayCommand ApplyProfileCommand { get; }

    public RelayCommand SaveProfileCommand { get; }

    public RelayCommand DeleteProfileCommand { get; }

    public RelayCommand NewProfileCommand { get; }

    public RelayCommand DuplicateProfileCommand { get; }

    public RelayCommand RefreshCommand { get; }

    public RelayCommand CalibrateStartCommand { get; }

    public RelayCommand CalibrateCancelCommand { get; }

    public RelayCommand SaveSettingsCommand { get; }

    public RelayCommand ExportConfigCommand { get; }

    public RelayCommand ImportConfigCommand { get; }

    public RelayCommand ExportDiagnosticsCommand { get; }

    public RelayCommand OpenDataFolderCommand { get; }

    public RelayCommand OpenLogCommand { get; }

    public RelayCommand OpenModelsFolderCommand { get; }

    public RelayCommand ShutdownServiceCommand { get; }

    public RelayCommand ClearErrorCommand { get; }

    public RelayCommand InstallServiceCommand { get; }

    public RelayCommand StartServiceCommand { get; }

    public RelayCommand RemoveServiceCommand { get; }

    public RelayCommand PortableModeCommand { get; }

    public RelayCommand StartStandaloneCommand { get; }

    public bool IsConnected
    {
        get => _connected;
        private set
        {
            if (SetProperty(ref _connected, value))
            {
                RaisePropertyChanged(nameof(IsDisconnected));
                RaisePropertyChanged(nameof(IsConnectingToService));
                RaisePropertyChanged(nameof(ConnectionText));
                RaisePropertyChanged(nameof(IsUnsupported));
                RaisePropertyChanged(nameof(CanControl));
                RaisePropertyChanged(nameof(IsFanControlOwned));
                RaisePropertyChanged(nameof(CanToggleFanControl));
                RaisePropertyChanged(nameof(CanCalibrate));
                RaisePropertyChanged(nameof(CalibrationUnavailable));
                RaisePropertyChanged(nameof(CalibrationHint));
                RaiseServiceStateProperties();
            }
        }
    }

    public bool IsDisconnected => !_connected;

    public bool CanControl => _connected;

    public bool CanCalibrate => _connected && (_state.Supported || string.Equals(_state.Reason, "smbios_no_match", StringComparison.OrdinalIgnoreCase));

    public bool CalibrationUnavailable => _connected && !CanCalibrate;

    public string CalibrationHint => CanCalibrate ? string.Empty : L.T("Калибровка недоступна: контроллер IT5570E не найден.", "Calibration is unavailable: IT5570E controller not found.");

    public bool IsPortableMode => _portableMode;

    public bool ServiceInstalled => _service.Installed;

    public bool ServiceRunning => _service.Running;

    public bool ServiceBinaryMissing => _service.BinaryMissing;

    public bool IsServiceBusy => _serviceBusy;

    public bool ServiceIdle => !_serviceBusy;

    public bool IsConnectingToService => _startupGrace && !_connected && !_portableMode;

    public bool ShowInstallCard => !IsConnectingToService && IsDisconnected && !_portableMode && (!_service.Installed || _service.BinaryMissing);

    public bool ShowStoppedCard => !IsConnectingToService && IsDisconnected && !_portableMode && _service.Installed && !_service.BinaryMissing && !_service.Running;

    public bool ShowDisconnectedCard => !IsConnectingToService && IsDisconnected && !_portableMode && _service.Installed && !_service.BinaryMissing && _service.Running;

    public string ServiceCardTitle => _service.BinaryMissing ? UiStrings.OverviewServiceBroken : UiStrings.OverviewServiceDown;

    public string ServiceCardNote => _service.BinaryMissing ? UiStrings.OverviewServiceBrokenNote : UiStrings.OverviewServiceNote;

    public string ServiceInstallText => _service.BinaryMissing ? UiStrings.OverviewRepairService : UiStrings.OverviewInstallService;

    public string ServiceStateText
    {
        get
        {
            if (!_service.Installed)
            {
                return UiStrings.OverviewServiceNotInstalled;
            }

            if (_service.BinaryMissing)
            {
                return UiStrings.OverviewServiceBroken;
            }

            return _service.Running ? UiStrings.OverviewServiceRunning : UiStrings.OverviewServiceStopped;
        }
    }

    public string ServiceNoteText
    {
        get
        {
            if (!_service.Installed)
            {
                return UiStrings.OverviewServiceNote;
            }

            if (_service.BinaryMissing)
            {
                return UiStrings.OverviewServiceBrokenNote;
            }

            return _service.Running ? string.Empty : UiStrings.OverviewServiceStoppedNote;
        }
    }

    public bool ShowPortableCard => _portableMode;

    public bool CanInstallService => true;

    public bool CanStartService => !_portableMode && _service.Installed && !_service.BinaryMissing && !_service.Running;

    public bool CanStopService => !_portableMode && _service.Installed && _service.Running;

    public bool CanRemoveService => _service.Installed;

    public bool CanStartStandalone => !_portableMode && !_service.Installed && !_serviceBusy;

    public string ConnectionText => _portableMode
        ? (_connected ? L.T("Автономный режим", "Standalone mode") : L.T("Автономный режим: запуск…", "Standalone mode: starting…"))
        : _connected
            ? L.T("Служба подключена", "Service connected")
            : IsConnectingToService
                ? L.T("Подключение к службе…", "Connecting to the service…")
                : L.T("Служба не запущена", "Service is not running");

    public void SetPortableMode(bool value)
    {
        if (SetProperty(ref _portableMode, value, nameof(IsPortableMode)))
        {
            RaisePropertyChanged(nameof(ConnectionText));
            RaiseServiceStateProperties();
            if (_connected)
            {
                StatusText = ConnectionText;
            }
        }
    }

    public void SetPortableFailure(string message)
    {
        SetPortableMode(false);
        ShowError(message);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string ErrorText
    {
        get => _errorText;
        private set
        {
            if (SetProperty(ref _errorText, value))
            {
                RaisePropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(_errorText);

    public string VersionText => "MiniFaner " + typeof(MainViewModel).Assembly.GetName().Version?.ToString(3);

    public string DataRootText => EffectiveDataRoot;

    string EffectiveDataRoot => InstallTarget.EffectiveDataRoot(_portableMode, _service.Installed, AppPaths.DataRoot);

    public string HotkeyHint => L.F("Глобальная клавиша: {0}", "Global hotkey: {0}", Settings.Hotkey);

    public string ModelName
    {
        get => string.IsNullOrWhiteSpace(_modelName) ? _state.ModelName : _modelName;
        private set
        {
            if (SetProperty(ref _modelName, value))
            {
                RaisePropertyChanged(nameof(ModelDisplay));
            }
        }
    }

    public string ModelId
    {
        get => string.IsNullOrWhiteSpace(_modelId) ? _state.ModelId : _modelId;
        private set
        {
            if (SetProperty(ref _modelId, value))
            {
                RaisePropertyChanged(nameof(ModelDisplay));
            }
        }
    }

    public string ModelDetail
    {
        get => _modelDetail;
        private set => SetProperty(ref _modelDetail, value);
    }

    public string ModelDisplay => string.IsNullOrWhiteSpace(ModelName) ? L.T("Модель не определена", "Model not detected") : ModelName;

    public int ModelMaxDuty
    {
        get => _modelMaxDuty;
        private set
        {
            if (SetProperty(ref _modelMaxDuty, DutyPercent.Ceiling(value)))
            {
                Draft.ModelMaxDuty = _modelMaxDuty;
                RaisePropertyChanged(nameof(ManualDutyMax));
                RaisePropertyChanged(nameof(ManualDutyPercent));
                RaisePropertyChanged(nameof(ManualDutyText));
            }
        }
    }

    public string TempText => _state.Temp >= 0 ? _state.Temp.ToString() : "--";

    public double TempValue => _state.Temp >= 0 ? _state.Temp : 0;

    public string TempSub => L.F("защита при {0}", "protection at {0}", _activeGuardText);

    public string RpmText => _state.Rpm >= 0 ? _state.Rpm.ToString() : "--";

    public double RpmValue => _state.Rpm >= 0 ? _state.Rpm : 0;

    public string RpmSub => !_state.Ready || !_state.Supported ? L.T("нет данных", "no data") : _state.Rpm >= 0 ? L.T("об/мин", "rpm") : L.T("нет тахометра", "no tachometer");

    public string DutyText => _state.Stop ? "0" : _state.Duty >= 0 ? DutyPercent.ToPercent(_state.Duty, _modelMaxDuty).ToString() : "--";

    public double DutyValue => _state.Stop ? 0 : _state.Duty >= 0 ? DutyPercent.ToPercent(_state.Duty, _modelMaxDuty) : 0;

    public string DutySub => _state.Stop ? L.T("остановлен", "stopped") : "%";

    public bool StopActive => _state.Stop;

    public string StopText => L.F("Вентилятор остановлен: температура ниже {0} °C", "Fan stopped: temperature below {0} °C", _state.StopLimitC > 0 ? _state.StopLimitC.ToString() : "--");

    public string ModeText => ModeName(_state.Mode);

    public bool IsAutoMode => _state.Mode == FanMode.Auto;

    public bool IsCurveMode => _state.Mode == FanMode.Curve;

    public bool IsManualMode => _state.Mode == FanMode.Manual;

    public bool IsFanControlOwned => _connected && _state.Mode != FanMode.Auto;

    public bool CanToggleFanControl => _connected;

    public string ModeAndProfileText => ModeText + " · " + ActiveProfileName;

    public bool ShowCalibration => Program.DebugMode;

    public string UnsupportedNote => Program.DebugMode ? UiStrings.OverviewUnsupportedNote : UiStrings.OverviewUnsupportedNotePlain;

    public bool Guard => _state.Guard;

    public string GuardText => L.T("Температура выше порога — управление передано безопасному режиму", "Temperature is above the threshold — control was handed to the safe mode");

    public string SourceText => string.Equals(_state.Source, "program", StringComparison.OrdinalIgnoreCase) ? L.T("Управляет MiniFaner", "Controlled by MiniFaner") : L.T("Управляет прошивка", "Controlled by firmware");

    public string UptimeText => FormatUptime(_state.UptimeSec);

    public bool IsUnsupported => _connected && !_state.Supported;

    public string ReasonText => TranslateReason(_state.Reason);

    public string ActiveProfileName => string.IsNullOrWhiteSpace(_state.Profile) ? "—" : _state.Profile;

    public string ActiveProfileText => string.IsNullOrWhiteSpace(_state.Profile) ? "--" : _state.Profile;

    public int ManualDuty
    {
        get => _manualDuty;
        set
        {
            int ceiling = DutyPercent.Ceiling(_modelMaxDuty);
            int clamped = Math.Clamp(value, DutyPercent.MinimumDuty, ceiling);
            if (SetProperty(ref _manualDuty, clamped))
            {
                RaisePropertyChanged(nameof(ManualDutyPercent));
                RaisePropertyChanged(nameof(ManualDutyText));
                _dutyDirty = true;
                _dutyTimer.Stop();
                _dutyTimer.Start();
            }
        }
    }

    public int ManualDutyPercent
    {
        get => DutyPercent.ToPercent(_manualDuty, _modelMaxDuty);
        set
        {
            if (value == DutyPercent.ToPercent(_manualDuty, _modelMaxDuty))
            {
                return;
            }

            int ceiling = DutyPercent.Ceiling(_modelMaxDuty);
            int clamped = Math.Clamp(DutyPercent.ToDuty(value, _modelMaxDuty), DutyPercent.MinimumDuty, ceiling);
            if (SetProperty(ref _manualDuty, clamped))
            {
                RaisePropertyChanged(nameof(ManualDutyPercent));
                RaisePropertyChanged(nameof(ManualDutyText));
                _dutyDirty = true;
                _dutyTimer.Stop();
                _dutyTimer.Start();
            }
        }
    }

    public int ManualDutyMax => DutyPercent.Maximum;

    public string ManualDutyText => L.F("Скорость: {0} %", "Speed: {0} %", DutyPercent.ToPercent(_manualDuty, _modelMaxDuty));

    public EngineProfile? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            string? previous = _selectedProfile?.Name;
            if (!SetProperty(ref _selectedProfile, value) || value == null)
            {
                return;
            }

            _activeGuardText = value.GuardTemp + " °C";
            RaisePropertyChanged(nameof(TempSub));
            if (!string.Equals(previous, value.Name, StringComparison.OrdinalIgnoreCase))
            {
                Draft.Load(value, _modelMaxDuty);
            }
        }
    }

    public bool CalibrationRunning
    {
        get => _calibrationRunning;
        private set => SetProperty(ref _calibrationRunning, value);
    }

    public bool CalibrationFinished
    {
        get => _calibrationFinished;
        private set => SetProperty(ref _calibrationFinished, value);
    }

    public bool CalibrationSuccess
    {
        get => _calibrationSuccess;
        private set => SetProperty(ref _calibrationSuccess, value);
    }

    public bool CalibrationFailed => _calibrationFinished && !_calibrationSuccess;

    public string CalibrationStageText
    {
        get => _calibrationStageText;
        private set => SetProperty(ref _calibrationStageText, value);
    }

    public string CalibrationMessage
    {
        get => _calibrationMessage;
        private set => SetProperty(ref _calibrationMessage, value);
    }

    public double CalibrationPercent
    {
        get => _calibrationPercent;
        private set
        {
            if (SetProperty(ref _calibrationPercent, value))
            {
                RaisePropertyChanged(nameof(CalibrationPercentText));
            }
        }
    }

    public string CalibrationPercentText => Math.Round(_calibrationPercent) + "%";

    public string CalibrationDutyText
    {
        get => _calibrationDutyText;
        private set => SetProperty(ref _calibrationDutyText, value);
    }

    public string CalibrationTempText
    {
        get => _calibrationTempText;
        private set => SetProperty(ref _calibrationTempText, value);
    }

    public string CalibrationStepText
    {
        get => _calibrationStepText;
        private set => SetProperty(ref _calibrationStepText, value);
    }

    public string CalibrationReport
    {
        get => _calibrationReport;
        private set => SetProperty(ref _calibrationReport, value);
    }

    public string CalibrationModelPath
    {
        get => _calibrationModelPath;
        private set => SetProperty(ref _calibrationModelPath, value);
    }

    public string CalibrationResultText => _calibrationSuccess ? L.T("Модель успешно откалибрована", "Model calibrated successfully") : L.T("Калибровка не завершена", "Calibration not completed");

    public void Initialize()
    {
        _startupGraceTimer.Start();
        _ = RefreshAsync();
    }

    void EndStartupGrace()
    {
        _startupGraceTimer.Stop();
        if (!_startupGrace)
        {
            return;
        }

        _startupGrace = false;
        StatusText = ConnectionText;
        RaiseServiceStateProperties();
    }

    void HandleConnected()
    {
        _startupGrace = false;
        _startupGraceTimer.Stop();
        IsConnected = true;
        StatusText = ConnectionText;
        ClearError();
        _ = ReloadAsync(true);
    }

    void HandleDisconnected()
    {
        IsConnected = false;
        StatusText = ConnectionText;
        _calibrationTimer.Stop();
        CalibrationRunning = false;
        RaiseStateChanged();
        if (!_readyRaised)
        {
            _readyRaised = true;
            Ready?.Invoke(false);
        }
    }

    async Task RefreshAsync(bool force = false)
    {
        if (force)
        {
            _startupGrace = false;
            _startupGraceTimer.Stop();
        }

        RefreshServiceState();
        IpcResponse? response = await _bridge.GetStateAsync();
        if (response?.State == null)
        {
            HandleDisconnected();
            return;
        }

        ApplyState(response.State);
        if (response.Calibration != null)
        {
            ApplyCalibration(response.Calibration);
        }

        await ReloadAsync(false);
    }

    async Task ReloadAsync(bool subscribe)
    {
        if (!_bridge.IsConnected)
        {
            HandleDisconnected();
            return;
        }

        if (subscribe)
        {
            IpcResponse? sub = await _bridge.SubscribeAsync(1000);
            if (sub is { Ok: false })
            {
                ShowError(sub.ErrorMessage ?? L.T("не удалось подписаться на телеметрию", "failed to subscribe to telemetry"));
            }
        }

        IpcResponse? model = await _bridge.GetModelAsync();
        if (model?.Message != null)
        {
            string[] parts = model.Message.Split('|');
            if (parts.Length >= 2 && !string.IsNullOrWhiteSpace(parts[1]))
            {
                ModelName = parts[1];
            }

            if (parts.Length >= 1 && !string.IsNullOrWhiteSpace(parts[0]))
            {
                ModelId = parts[0];
            }

            if (parts.Length >= 4 && int.TryParse(parts[3], out int maxDuty))
            {
                ModelMaxDuty = maxDuty;
            }

            ModelDetail = parts.Length >= 3 ? L.F("регистр скорости {0}", "speed register {0}", parts[2]) : string.Empty;
        }

        IpcResponse? profiles = await _bridge.ListProfilesAsync();
        if (profiles?.Profiles != null)
        {
            string? wanted = _state.Profile;
            if (string.IsNullOrWhiteSpace(wanted))
            {
                wanted = SelectedProfile?.Name;
            }

            Profiles.Clear();
            foreach (EngineProfile profile in profiles.Profiles)
            {
                Profiles.Add(profile);
            }

            EngineProfile? match = null;
            if (!string.IsNullOrWhiteSpace(wanted))
            {
                match = Profiles.FirstOrDefault(profile => string.Equals(profile.Name, wanted, StringComparison.OrdinalIgnoreCase));
            }

            match ??= Profiles.FirstOrDefault();
            if (match != null)
            {
                SelectedProfile = match;
                _activeGuardText = match.GuardTemp + " °C";
                RaisePropertyChanged(nameof(TempSub));
            }
        }

        IpcResponse? config = await _bridge.CallAsync(client => client.ExportConfig());
        if (config?.Config != null)
        {
            _config = config.Config;
            if (!_settingsLoaded)
            {
                _settingsLoaded = true;
                Settings.Load(_config);
                RaisePropertyChanged(nameof(HotkeyHint));
            }
        }

        RaisePropertyChanged(nameof(ActiveProfileName));
        if (!_readyRaised)
        {
            _readyRaised = true;
            Ready?.Invoke(true);
        }
    }

    void ApplyState(FanState state)
    {
        _state = state;
        if (!string.IsNullOrWhiteSpace(state.ModelName))
        {
            _modelName = state.ModelName;
        }

        if (!string.IsNullOrWhiteSpace(state.ModelId))
        {
            _modelId = state.ModelId;
        }

        if (state.Mode != FanMode.Auto)
        {
            _lastOwnedMode = state.Mode;
        }

        if (state.Mode == FanMode.Manual && state.Duty >= 18 && !_dutyDirty && state.Duty != _manualDuty)
        {
            _manualDuty = Math.Clamp(state.Duty, DutyPercent.MinimumDuty, DutyPercent.Ceiling(_modelMaxDuty));
            RaisePropertyChanged(nameof(ManualDuty));
            RaisePropertyChanged(nameof(ManualDutyPercent));
            RaisePropertyChanged(nameof(ManualDutyText));
        }

        History.Add(state);
        RaiseStateChanged();
    }

    void RaiseStateChanged()
    {
        string[] names =
        {
            nameof(TempText), nameof(TempValue), nameof(TempSub), nameof(RpmText), nameof(RpmValue), nameof(RpmSub), nameof(DutyText),
            nameof(DutyValue), nameof(DutySub), nameof(StopActive), nameof(StopText),
            nameof(ModeText), nameof(IsAutoMode), nameof(IsCurveMode), nameof(IsManualMode),
            nameof(IsFanControlOwned), nameof(ModeAndProfileText),
            nameof(Guard), nameof(GuardText), nameof(SourceText), nameof(UptimeText), nameof(IsUnsupported),
            nameof(ReasonText), nameof(ModelDisplay), nameof(ModelName), nameof(ModelId), nameof(ActiveProfileName), nameof(ActiveProfileText),
            nameof(CanCalibrate), nameof(CalibrationUnavailable), nameof(CalibrationHint),
        };
        foreach (string name in names)
        {
            RaisePropertyChanged(name);
        }
    }

    public Task<bool> TakeFanControlAsync()
    {
        return SetModeAsync(FanModes.ToJson(PreferredOwnedMode()));
    }

    public Task<bool> HandOverFanControlAsync()
    {
        return SetModeAsync(FanModes.ToJson(FanMode.Auto));
    }

    FanMode PreferredOwnedMode()
    {
        foreach (EngineProfile profile in Profiles)
        {
            if (string.Equals(profile.Name, _state.Profile, StringComparison.OrdinalIgnoreCase)
                && FanModes.TryParse(profile.Mode, out FanMode preferred)
                && preferred != FanMode.Auto)
            {
                return preferred;
            }
        }

        return _lastOwnedMode;
    }

    public async Task<bool> SetModeAsync(string? mode)
    {
        if (!FanModes.TryParse(mode, out FanMode parsed))
        {
            return false;
        }

        int targetDuty = parsed == FanMode.Manual ? ManualDuty : -1;
        IpcResponse? response = await _bridge.CallAsync(client => client.SetMode(parsed, targetDuty));
        if (response == null)
        {
            ShowError(L.T("Служба не отвечает", "Service is not responding"));
            return false;
        }

        if (!response.Ok)
        {
            ShowError(response.ErrorMessage ?? L.T("не удалось переключить режим", "failed to switch mode"));
            return false;
        }

        if (parsed == FanMode.Manual)
        {
            Volatile.Write(ref _lastSentDuty, targetDuty);
            if (ManualDuty == targetDuty)
            {
                _dutyDirty = false;
            }

            _dutyTimer.Stop();
        }

        if (response.State != null)
        {
            ApplyState(response.State);
        }

        StatusText = L.F("Режим: {0}", "Mode: {0}", ModeName(parsed));
        return true;
    }

    void ApplyProfile(string? name)
    {
        _ = ApplyProfileAsync(name);
    }

    public Task ApplyProfileByNameAsync(string name)
    {
        return ApplyProfileAsync(name);
    }

    public void ToggleHotkeyProfile()
    {
        _ = ToggleHotkeyProfileAsync();
    }

    async Task ToggleHotkeyProfileAsync()
    {
        if (!_bridge.IsConnected || Profiles.Count == 0)
        {
            return;
        }

        string active = _state.Profile;
        if (string.IsNullOrWhiteSpace(active))
        {
            active = ActiveProfileName;
        }

        EngineProfile? quiet = Profiles.FirstOrDefault(profile => string.Equals(EngineProfile.BuiltinId(profile.Name), "quiet", StringComparison.OrdinalIgnoreCase));
        EngineProfile? maximum = Profiles.FirstOrDefault(profile => string.Equals(EngineProfile.BuiltinId(profile.Name), "performance", StringComparison.OrdinalIgnoreCase));
        EngineProfile? target;
        if (quiet != null && maximum != null)
        {
            target = string.Equals(active, quiet.Name, StringComparison.OrdinalIgnoreCase) ? maximum : quiet;
        }
        else
        {
            target = Profiles.FirstOrDefault(profile => !string.Equals(profile.Name, active, StringComparison.OrdinalIgnoreCase));
            target ??= Profiles.FirstOrDefault();
        }

        if (target == null || string.Equals(target.Name, active, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await ApplyProfileAsync(target.Name);
    }

    async Task ApplyProfileAsync(string? name)
    {
        string? target = name;
        if (string.IsNullOrWhiteSpace(target))
        {
            target = SelectedProfile?.Name;
        }

        if (string.IsNullOrWhiteSpace(target))
        {
            ShowError(L.T("Выберите профиль", "Select a profile"));
            return;
        }

        IpcResponse? response = await _bridge.CallAsync(client => client.SetProfile(target));
        if (response == null)
        {
            ShowError(L.T("Служба не отвечает", "Service is not responding"));
            return;
        }

        if (!response.Ok)
        {
            ShowError(response.ErrorMessage ?? L.T("не удалось применить профиль", "failed to apply the profile"));
            return;
        }

        if (response.State != null)
        {
            ApplyState(response.State);
        }

        StatusText = L.F("Применён профиль «{0}»", "Profile “{0}” applied", target);
        EngineProfile? match = Profiles.FirstOrDefault(profile => string.Equals(profile.Name, target, StringComparison.OrdinalIgnoreCase));
        if (match != null)
        {
            SelectedProfile = match;
        }
    }

    async Task SaveProfileAsync()
    {
        string name = Draft.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowError(L.T("Укажите имя профиля", "Enter a profile name"));
            return;
        }

        EngineProfile profile = Draft.ToProfile();
        IpcResponse? response = await _bridge.CallAsync(client => client.SaveProfile(profile));
        if (response == null)
        {
            ShowError(L.T("Служба не отвечает", "Service is not responding"));
            return;
        }

        if (!response.Ok)
        {
            ShowError(response.ErrorMessage ?? L.T("не удалось сохранить профиль", "failed to save the profile"));
            return;
        }

        StatusText = L.F("Профиль «{0}» сохранён", "Profile “{0}” saved", profile.Name);
        await ReloadAsync(false);
        EngineProfile? match = Profiles.FirstOrDefault(item => string.Equals(item.Name, profile.Name, StringComparison.OrdinalIgnoreCase));
        if (match != null)
        {
            SelectedProfile = match;
        }
    }

    async Task DeleteProfileAsync()
    {
        EngineProfile? profile = SelectedProfile;
        if (profile == null)
        {
            return;
        }

        if (!UiDialog.Confirm(L.F("Удалить профиль «{0}»?", "Delete the profile “{0}”?", profile.Name), "MiniFaner", false))
        {
            return;
        }

        IpcResponse? response = await _bridge.CallAsync(client => client.DeleteProfile(profile.Name));
        if (response == null)
        {
            ShowError(L.T("Служба не отвечает", "Service is not responding"));
            return;
        }

        if (!response.Ok)
        {
            ShowError(response.ErrorMessage ?? L.T("не удалось удалить профиль", "failed to delete the profile"));
            return;
        }

        StatusText = L.F("Профиль «{0}» удалён", "Profile “{0}” deleted", profile.Name);
        await ReloadAsync(false);
    }

    void NewProfile()
    {
        EngineProfile profile = Draft.ToProfile();
        profile.Name = UniqueName(L.T("Новый профиль", "New profile"));
        Draft.Load(profile, _modelMaxDuty);
        _selectedProfile = null;
        RaisePropertyChanged(nameof(SelectedProfile));
        StatusText = L.T("Настройте профиль и нажмите «Сохранить»", "Configure the profile and press “Save”");
    }

    void DuplicateProfile()
    {
        EngineProfile profile = Draft.ToProfile();
        profile.Name = UniqueName(L.F("{0} копия", "{0} copy", profile.Name));
        Draft.Load(profile, _modelMaxDuty);
        _selectedProfile = null;
        RaisePropertyChanged(nameof(SelectedProfile));
        StatusText = L.T("Копия подготовлена, нажмите «Сохранить»", "Copy prepared, press “Save”");
    }

    string UniqueName(string baseName)
    {
        string name = baseName;
        int counter = 2;
        while (Profiles.Any(profile => string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            name = baseName + " " + counter;
            counter++;
        }

        return name;
    }

    async Task StartCalibrationAsync()
    {
        if (!_bridge.IsConnected)
        {
            ShowError(L.T("Служба не запущена", "Service is not running"));
            return;
        }

        bool confirm = UiDialog.Confirm(
            L.T("Калибровка займёт около минуты: вентилятор будет несколько раз менять скорость и может шуметь. Продолжить?", "Calibration takes about a minute: the fan will change speed several times and may be noisy. Continue?"),
            L.T("Калибровка MiniFaner", "MiniFaner Calibration"),
            true);
        if (!confirm)
        {
            return;
        }

        IpcResponse? response = await _bridge.CallAsync(client => client.Send("calibrate_start"));
        if (response == null)
        {
            ShowError(L.T("Служба не отвечает", "Service is not responding"));
            return;
        }

        if (!response.Ok)
        {
            ShowError(response.ErrorMessage ?? L.T("калибровка не запущена", "calibration did not start"));
            return;
        }

        CalibrationFinished = false;
        CalibrationSuccess = false;
        CalibrationReport = string.Empty;
        CalibrationModelPath = string.Empty;
        CalibrationRunning = true;
        StatusText = L.T("Калибровка запущена", "Calibration started");
        _calibrationTimer.Start();
        if (response.Calibration != null)
        {
            ApplyCalibration(response.Calibration);
        }
    }

    async Task CancelCalibrationAsync()
    {
        IpcResponse? response = await _bridge.CallAsync(client => client.Send("calibrate_cancel"));
        if (response == null)
        {
            ShowError(L.T("Служба не отвечает", "Service is not responding"));
            return;
        }

        StatusText = response.Ok ? L.T("Калибровка отменяется…", "Cancelling calibration…") : L.T("Отмена недоступна", "Cancellation is unavailable");
    }

    async void PollCalibration()
    {
        IpcResponse? response = await _bridge.CallAsync(client => client.Send("calibrate_status"));
        if (response?.Calibration == null)
        {
            _calibrationTimer.Stop();
            CalibrationRunning = false;
            ShowError(L.T("Состояние калибровки недоступно", "Calibration state is unavailable"));
            return;
        }

        ApplyCalibration(response.Calibration);
    }

    void ApplyCalibration(CalibrationStatus status)
    {
        CalibrationRunning = status.Running;
        CalibrationStageText = TranslateStage(status.Stage);
        CalibrationMessage = status.Message;
        CalibrationPercent = Math.Clamp(status.Percent, 0, 100);
        CalibrationDutyText = status.Duty > 0 ? DutyPercent.ToPercent(status.Duty, _modelMaxDuty) + " %" : "--";
        CalibrationTempText = status.Temp > 0 ? status.Temp + " °C" : "--";
        CalibrationStepText = status.Total > 0 ? L.F("{0} из {1}", "{0} of {1}", status.Step, status.Total) : string.Empty;
        CalibrationReport = status.Report ?? string.Empty;
        CalibrationModelPath = status.ModelPath ?? string.Empty;
        CalibrationFinished = status.Finished;
        CalibrationSuccess = status.Finished && status.Success;
        RaisePropertyChanged(nameof(CalibrationFailed));
        RaisePropertyChanged(nameof(CalibrationResultText));

        if (!status.Running && !status.Finished)
        {
            _calibrationTimer.Stop();
        }

        if (status.Finished)
        {
            _calibrationTimer.Stop();
            CalibrationRunning = false;
            StatusText = status.Success ? L.T("Калибровка завершена", "Calibration complete") : status.Cancelled ? L.T("Калибровка отменена", "Calibration cancelled") : L.T("Калибровка не удалась", "Calibration failed");
            if (status.Success && !string.IsNullOrWhiteSpace(status.ModelName))
            {
                ModelName = status.ModelName;
            }

            _ = ReloadAsync(false);
        }
    }

    static string ModeName(FanMode mode)
    {
        return L.T(FanModes.ToRussian(mode), mode switch
        {
            FanMode.Curve => "Curve",
            FanMode.Manual => "Manual",
            _ => "Auto",
        });
    }

    static string TranslateStage(string? stage)
    {
        return (stage ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "start" => L.T("Подготовка", "Preparation"),
            "temp" => L.T("Поиск датчика температуры", "Searching for the temperature sensor"),
            "duty" => L.T("Поиск регистра скорости", "Searching for the speed register"),
            "probe" => L.T("Проверка отклика вентилятора", "Checking the fan response"),
            "sweep" => L.T("Замер таблицы оборотов", "Measuring the RPM table"),
            "metric" => L.T("Выбор метрики", "Selecting the metric"),
            "save" => L.T("Сохранение модели", "Saving the model"),
            "done" => L.T("Готово", "Done"),
            "failed" => L.T("Ошибка", "Error"),
            "cancelled" => L.T("Отменено", "Cancelled"),
            "" => L.T("Ожидание", "Waiting"),
            _ => stage ?? string.Empty,
        };
    }

    async Task SaveSettingsAsync()
    {
        if (_config == null)
        {
            ShowError(L.T("Настройки службы недоступны", "Service settings are unavailable"));
            return;
        }

        string previousLanguage = _config.Ui.Language;
        AppConfig config = CloneConfig(_config);
        Settings.Apply(config);
        IpcResponse? response = await _bridge.CallAsync(client => client.SaveSettings(config));
        if (response == null)
        {
            ShowError(L.T("Служба не отвечает", "Service is not responding"));
            return;
        }

        if (!response.Ok)
        {
            ShowError(response.ErrorMessage ?? L.T("не удалось сохранить настройки", "failed to save settings"));
            return;
        }

        if (!Autostart.SetEnabled(Settings.StartOnBoot, out string autostartError))
        {
            ShowError(L.F("Не удалось изменить автозапуск: {0}", "Could not change autostart: {0}", autostartError));
        }
        _config = response.Config ?? config;
        Settings.Load(_config);
        StatusText = L.T("Настройки сохранены", "Settings saved");
        RaisePropertyChanged(nameof(HotkeyHint));
        SettingsSaved?.Invoke();
        if (!string.Equals(previousLanguage, _config.Ui.Language, StringComparison.OrdinalIgnoreCase))
        {
            bool restart = UiDialog.Confirm(
                L.T("Перезапустить приложение сейчас?", "Restart the application now?"),
                "MiniFaner",
                true);
            if (restart)
            {
                RestartApplication();
            }
        }
    }

    static void RestartApplication()
    {
        try
        {
            string? executable = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(executable))
            {
                return;
            }

            ProcessStartInfo info = new(executable)
            {
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory,
            };
            foreach (string argument in Environment.GetCommandLineArgs().Skip(1))
            {
                if (argument.Equals("--portable", StringComparison.OrdinalIgnoreCase))
                {
                    if (App.Current.PortableActive)
                    {
                        info.ArgumentList.Add(argument);
                    }

                    continue;
                }

                info.ArgumentList.Add(argument);
            }

            Process.Start(info);
        }
        catch
        {
            return;
        }

        App.Current.ExitApplication();
    }

    void ExportConfig()
    {
        if (_config == null)
        {
            ShowError(L.T("Настройки недоступны", "Settings are unavailable"));
            return;
        }

        SaveFileDialog dialog = new()
        {
            Filter = L.T("Конфигурация MiniFaner (*.json)|*.json", "MiniFaner configuration (*.json)|*.json"),
            FileName = "minifaner-config.json",
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            JsonSerializerOptions options = new(ConfigStore.JsonOptions) { WriteIndented = true };
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(_config, options));
            StatusText = L.T("Настройки выгружены", "Settings exported");
        }
        catch (Exception ex)
        {
            ShowError(L.F("не удалось сохранить файл: {0}", "failed to save the file: {0}", ex.Message));
        }
    }

    async Task ImportConfigAsync()
    {
        OpenFileDialog dialog = new()
        {
            Filter = L.T("Конфигурация MiniFaner (*.json)|*.json|Все файлы (*.*)|*.*", "MiniFaner configuration (*.json)|*.json|All files (*.*)|*.*"),
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        AppConfig? config;
        try
        {
            config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(dialog.FileName), ConfigStore.JsonOptions);
        }
        catch (Exception ex)
        {
            ShowError(L.F("файл настроек не прочитан: {0}", "settings file could not be read: {0}", ex.Message));
            return;
        }

        if (config == null)
        {
            ShowError(L.T("файл настроек пустой", "settings file is empty"));
            return;
        }

        IpcResponse? response = await _bridge.CallAsync(client => client.ImportConfig(config));
        if (response == null)
        {
            ShowError(L.T("Служба не отвечает", "Service is not responding"));
            return;
        }

        if (!response.Ok)
        {
            ShowError(response.ErrorMessage ?? L.T("не удалось импортировать настройки", "failed to import settings"));
            return;
        }

        _config = response.Config ?? config;
        Settings.Load(_config);
        StatusText = L.T("Настройки импортированы", "Settings imported");
        RaisePropertyChanged(nameof(HotkeyHint));
        SettingsSaved?.Invoke();
        await ReloadAsync(false);
    }

    public async Task ExportDiagnosticsAsync()
    {
        if (!_bridge.IsConnected)
        {
            ShowError(L.T("Служба не запущена", "Service is not running"));
            return;
        }

        IpcResponse? response = await _bridge.CallAsync(client => client.ExportDiagnostics());
        if (response == null)
        {
            ShowError(L.T("Служба не отвечает", "Service is not responding"));
            return;
        }

        if (!response.Ok)
        {
            ShowError(response.ErrorMessage ?? L.T("не удалось экспортировать диагностику", "failed to export diagnostics"));
            return;
        }

        string? folder = response.Message;
        if (string.IsNullOrWhiteSpace(folder))
        {
            ShowError(L.T("Служба не вернула путь к папке диагностики", "the service did not return the diagnostics folder path"));
            return;
        }

        StatusText = L.F("Диагностика сохранена: {0}", "Diagnostics saved: {0}", folder);
        OpenFolder(folder);
    }

    void StartStandalone()
    {
        if (_portableMode || _service.Installed || _serviceBusy)
        {
            return;
        }

        string confirm = ProcessLauncher.IsElevated ? UiStrings.StandaloneStartConfirm : UiStrings.StandaloneRestartConfirm;
        if (!UiDialog.Confirm(confirm, "MiniFaner", false))
        {
            return;
        }

        App.Current.StartPortableMode();
    }

    async Task InstallServiceAsync()
    {
        if (_serviceBusy)
        {
            ShowError(UiStrings.ServiceBusy);
            return;
        }

        bool portable = _portableMode;
        if (_service.Installed && !portable)
        {
            if (!UiDialog.Confirm(UiStrings.ServiceRepairConfirm, "MiniFaner", false))
            {
                return;
            }
        }

        bool acceptPawnIo = false;
        if (!ServiceActions.PawnIoAvailable)
        {
            if (!App.Current.EnsurePawnIoConsent())
            {
                ShowError(UiStrings.ServiceInstallPawnIoDeclined);
                return;
            }

            acceptPawnIo = true;
        }

        if (portable)
        {
            if (!UiDialog.Confirm(UiStrings.ServiceInstallStopsPortable, "MiniFaner", false))
            {
                return;
            }

            SetServiceBusy(true);
            StatusText = UiStrings.ServiceOperationRunning;
            ClearError();
            App.Current.PrepareForServiceInstall();
            SetServiceBusy(false);
        }

        ServiceActionResult result = await RunServiceActionAsync(() => ServiceActions.Install(acceptPawnIo));
        if (!result.Ok)
        {
            if (portable)
            {
                App.Current.RestartPortableHost();
                StatusText = UiStrings.ServiceInstallPortableRestored;
            }

            return;
        }

        App.Current.LogDataRootHandover();
    }

    async Task StartServiceAsync()
    {
        if (_serviceBusy)
        {
            ShowError(UiStrings.ServiceBusy);
            return;
        }

        await RunServiceActionAsync(ServiceActions.Start);
    }

    async Task RemoveServiceAsync()
    {
        if (_serviceBusy)
        {
            ShowError(UiStrings.ServiceBusy);
            return;
        }

        if (!UiDialog.Confirm(UiStrings.ServiceRemoveConfirm, "MiniFaner", false, UiDialogIcon.Warning))
        {
            return;
        }

        await RunServiceActionAsync(ServiceActions.Remove);
    }

    async Task StopServiceAsync()
    {
        if (_serviceBusy)
        {
            ShowError(UiStrings.ServiceBusy);
            return;
        }

        if (_portableMode)
        {
            return;
        }

        bool confirm = UiDialog.Confirm(
            L.T("Остановить службу MiniFaner? Управление вентилятором вернётся прошивке.", "Stop the MiniFaner service? Fan control will return to the firmware."),
            "MiniFaner",
            true);
        if (!confirm)
        {
            return;
        }

        if (IsConnected)
        {
            SetServiceBusy(true);
            IpcResponse? response = await _bridge.CallAsync(client => client.Shutdown());
            SetServiceBusy(false);
            RefreshServiceState();
            if (response != null && response.Ok)
            {
                StatusText = L.T("Служба останавливается…", "Service is stopping…");
                ClearError();
            }
            else
            {
                ShowError(L.T("Не удалось остановить службу", "Failed to stop the service"));
            }

            return;
        }

        await RunServiceActionAsync(ServiceActions.Stop);
    }

    async Task<ServiceActionResult> RunServiceActionAsync(Func<ServiceActionResult> action)
    {
        SetServiceBusy(true);
        StatusText = UiStrings.ServiceOperationRunning;
        ClearError();
        ServiceActionResult result;
        try
        {
            result = await Task.Run(action);
        }
        catch (Exception exception)
        {
            SetServiceBusy(false);
            ShowError(L.F("Операция со службой не удалась: {0}", "The service operation failed: {0}", exception.Message));
            return new ServiceActionResult(false, false, -1, exception.Message);
        }

        SetServiceBusy(false);
        RefreshServiceState();
        await RefreshAsync();
        if (result.Ok)
        {
            StatusText = result.Message;
            App.Current.Tray?.ShowBalloon("MiniFaner", result.Message);
        }
        else
        {
            ShowError(result.Message);
        }

        return result;
    }

    void SetServiceBusy(bool value)
    {
        if (_serviceBusy == value)
        {
            return;
        }

        _serviceBusy = value;
        RaisePropertyChanged(nameof(IsServiceBusy));
        RaisePropertyChanged(nameof(ServiceIdle));
        RaisePropertyChanged(nameof(CanStartStandalone));
    }

    void RefreshServiceState()
    {
        _service = ServiceControl.Query();
        RaiseServiceStateProperties();
    }

    void RaiseServiceStateProperties()
    {
        RaisePropertyChanged(nameof(ServiceInstalled));
        RaisePropertyChanged(nameof(ServiceRunning));
        RaisePropertyChanged(nameof(ServiceBinaryMissing));
        RaisePropertyChanged(nameof(IsServiceBusy));
        RaisePropertyChanged(nameof(ServiceIdle));
        RaisePropertyChanged(nameof(ShowInstallCard));
        RaisePropertyChanged(nameof(ShowStoppedCard));
        RaisePropertyChanged(nameof(ShowDisconnectedCard));
        RaisePropertyChanged(nameof(ServiceCardTitle));
        RaisePropertyChanged(nameof(ServiceCardNote));
        RaisePropertyChanged(nameof(ServiceInstallText));
        RaisePropertyChanged(nameof(ServiceStateText));
        RaisePropertyChanged(nameof(ServiceNoteText));
        RaisePropertyChanged(nameof(ShowPortableCard));
        RaisePropertyChanged(nameof(CanInstallService));
        RaisePropertyChanged(nameof(CanStartService));
        RaisePropertyChanged(nameof(CanStopService));
        RaisePropertyChanged(nameof(CanRemoveService));
        RaisePropertyChanged(nameof(CanStartStandalone));
        RaisePropertyChanged(nameof(DataRootText));
    }

    void OpenDataFolder()
    {
        OpenFolder(EffectiveDataRoot);
    }

    void OpenModelsFolder()
    {
        OpenFolder(Path.Combine(EffectiveDataRoot, "models"));
    }

    void OpenLog()
    {
        string logFile = Path.Combine(EffectiveDataRoot, "logs", "service.log");
        try
        {
            if (File.Exists(logFile))
            {
                Process.Start(new ProcessStartInfo("notepad.exe", "\"" + logFile + "\"") { UseShellExecute = true });
            }
            else
            {
                OpenFolder(Path.Combine(EffectiveDataRoot, "logs"));
            }
        }
        catch (Exception ex)
        {
            ShowError(L.F("не удалось открыть журнал: {0}", "failed to open the log: {0}", ex.Message));
        }
    }

    void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowError(L.F("не удалось открыть папку: {0}", "failed to open the folder: {0}", ex.Message));
        }
    }

    void PushManualDuty()
    {
        if (!_bridge.IsConnected || !IsManualMode || !_dutyDirty)
        {
            _dutyTimer.Stop();
            return;
        }

        int target = ManualDuty;
        if (target == Volatile.Read(ref _lastSentDuty))
        {
            _dutyDirty = false;
            _dutyTimer.Stop();
            return;
        }

        if (Interlocked.CompareExchange(ref _dutyInFlight, 1, 0) != 0)
        {
            return;
        }

        _ = PushManualDutyAsync(target);
    }

    async Task PushManualDutyAsync(int target)
    {
        try
        {
            IpcResponse? response = await _bridge.CallAsync(client => client.SetManualDuty(target));
            if (response == null)
            {
                return;
            }

            if (response.Ok)
            {
                Volatile.Write(ref _lastSentDuty, target);
                if (ManualDuty == target)
                {
                    _dutyDirty = false;
                }
            }
            else
            {
                _dutyTimer.Stop();
                ShowError(response.ErrorMessage ?? L.T("не удалось задать скорость вентилятора", "failed to set the speed"));
            }
        }
        finally
        {
            Interlocked.Exchange(ref _dutyInFlight, 0);
        }
    }

    void ShowError(string message)
    {
        ErrorText = message;
        StatusText = message;
        _errorTimer.Stop();
        _errorTimer.Start();
    }

    void ClearError()
    {
        _errorTimer.Stop();
        ErrorText = string.Empty;
    }

    static AppConfig CloneConfig(AppConfig config)
    {
        return JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(config, ConfigStore.JsonOptions), ConfigStore.JsonOptions) ?? AppConfig.CreateDefault();
    }

    static string FormatUptime(long seconds)
    {
        if (seconds <= 0)
        {
            return "—";
        }

        TimeSpan span = TimeSpan.FromSeconds(seconds);
        if (span.TotalHours >= 1)
        {
            return L.F("{0} ч {1} мин", "{0} h {1} min", (int)span.TotalHours, span.Minutes);
        }

        return L.F("{0} мин {1} с", "{0} min {1} s", span.Minutes, span.Seconds);
    }

    static string TranslateReason(string? reason)
    {
        string value = (reason ?? string.Empty).Trim().ToLowerInvariant();
        return value switch
        {
            "ec_chip_not_detected" => L.T("Контроллер IT5570E не найден. Возможно, на этой машине другой чип или другой порт.", "IT5570E controller not found. This machine may have a different chip or port."),
            "ec_chip_unexpected" => L.T("Найден контроллер другого типа. Поддерживается только IT5570E.", "A different controller type was found. Only IT5570E is supported."),
            "smbios_no_match" => L.T("Модель ноутбука не найдена среди поддерживаемых. Доступна калибровка.", "The laptop model was not found among supported ones. Calibration is available."),
            "unsupported" => L.T("Машина не поддерживается.", "This machine is not supported."),
            "no_response" => L.T("Контроллер не ответил на проверку", "The controller did not respond to the probe"),
            "write_failed" => L.T("Не удалось записать регистр", "Failed to write the register"),
            "hot_start" => L.T("Запуск при высокой температуре", "Started at high temperature"),
            "temp_fault" => L.T("Нет достоверной температуры", "No reliable temperature"),
            "ec_no_temperature" => L.T("Нет достоверной температуры", "No reliable temperature"),
            "ec_error" => L.T("Ошибка обмена с контроллером", "Controller communication error"),
            "guard" => L.T("Сработала защита по температуре", "Temperature protection triggered"),
            "hard_release" => L.T("Управление отпущено: работает прошивка", "Control released: firmware is in charge"),
            "" => L.T("Причина не указана. Доступна калибровка.", "Reason not specified. Calibration is available."),
            _ => value.Any(ch => ch > '~') ? reason!.Trim() : L.T("Причина не указана. Доступна калибровка.", "Reason not specified. Calibration is available."),
        };
    }

    void OnUi(Action action)
    {
        if (Volatile.Read(ref _disposed) != 0 || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        try
        {
            _dispatcher.BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _bridge.Connected -= _connectedHandler;
        _bridge.Disconnected -= _disconnectedHandler;
        _bridge.StateChanged -= _stateHandler;
        _calibrationTimer.Stop();
        _dutyTimer.Stop();
        _errorTimer.Stop();
        _serviceTimer.Stop();
        _bridge.Dispose();
    }
}
