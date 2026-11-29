using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using MiniFaner.App.Localization;
using MiniFaner.App.Services;
using MiniFaner.App.ViewModels;
using MiniFaner.Core.Config;
using MiniFaner.Core.Hosting;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Logging;
using MiniFaner.Core.Setup;

namespace MiniFaner.App;

public partial class App : Application
{
    bool _shown;
    Thread? _showThread;
    FanHost? _portableHost;
    FileLogSink? _portableLog;
    FileLogSink? _appLog;
    string? _portableNotice;
    int _portableStarting;

    public static new App Current => (App)Application.Current;

    public IpcBridge? Bridge { get; private set; }

    public MainViewModel? ViewModel { get; private set; }

    public MainWindow? Window { get; private set; }

    public TrayIcon? Tray { get; private set; }

    public EventWaitHandle? DebugEvent { get; set; }

    public EventWaitHandle? ShowEvent { get; set; }

    public bool PortableRequested { get; set; }

    public bool PawnIoConsentGranted { get; private set; }

    public string? PendingProfile { get; set; }

    public bool PortableActive => _portableHost != null || PortableRequested;

    public bool IsExiting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnDispatcherUnhandled;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandled;
        PawnIoConsentGranted = PortableRequested && e.Args.Any(static argument => argument.Equals("--pawnio-consent", StringComparison.OrdinalIgnoreCase));

        try
        {
            L.SetLanguage(StartupLanguage());
        }
        catch
        {
            L.SetLanguage("ru");
        }

        Bridge = new IpcBridge();
        ViewModel = new MainViewModel(Bridge);
        if (PortableRequested)
        {
            if (ServicePipeAvailable())
            {
                ViewModel.SetPortableMode(false);
            }
            else if (EnsurePortableConsent())
            {
                ViewModel.SetPortableMode(true);
                StartPortableHost();
            }
            else
            {
                PortableRequested = false;
            }
        }
        else if (!ServicePipeAvailable() && !ServiceControl.Query().Installed)
        {
            if (EnsurePortableConsent())
            {
                if (ProcessLauncher.IsElevated)
                {
                    PortableRequested = true;
                    ViewModel.SetPortableMode(true);
                    StartPortableHost();
                }
                else if (RelaunchInPortableMode())
                {
                    return;
                }
            }
        }

        _appLog = CreateAppLog();
        Window = new MainWindow(ViewModel);
        Tray = new TrayIcon(ViewModel, ShowMainWindow, ExitApplication, _appLog);
        ShowStartupNotices();
        ViewModel.Ready += OnReady;
        ViewModel.SettingsSaved += OnSettingsSaved;
        ViewModel.Initialize();
        StartShowThread();

        DispatcherTimer fallback = new() { Interval = TimeSpan.FromSeconds(3) };
        fallback.Tick += (sender, args) =>
        {
            fallback.Stop();
            if (!_shown)
            {
                ShowMainWindow();
            }
        };
        fallback.Start();
    }

    string StartupLanguage()
    {
        if (!PortableRequested && ServiceControl.Query().Installed)
        {
            string shared = Path.Combine(InstallTarget.SharedDataRoot, "config.json");
            if (File.Exists(shared))
            {
                AppConfig config = ConfigStore.Load(shared, out _, out string error);
                if (string.IsNullOrEmpty(error))
                {
                    return config.Ui.Language;
                }
            }
        }

        return ConfigStore.Load(AppPaths.ConfigFile, out _, out _).Ui.Language;
    }

    public void ShowMainWindow()
    {
        if (Window == null)
        {
            return;
        }

        _shown = true;
        if (!Window.IsVisible)
        {
            Window.Show();
        }

        if (Window.WindowState == WindowState.Minimized)
        {
            Window.WindowState = WindowState.Normal;
        }

        Window.Activate();
        Window.Topmost = true;
        Window.Topmost = false;
        Window.Focus();
    }

    public void ExitApplication()
    {
        if (IsExiting)
        {
            return;
        }

        IsExiting = true;
        Tray?.Dispose();
        Tray = null;
        _appLog?.Dispose();
        _appLog = null;
        StopPortableHost();
        ViewModel?.Dispose();
        ViewModel = null;
        Bridge = null;
        Window?.AllowClose();
        Window?.Close();
        Window = null;
        Shutdown();
    }

    public void StartPortableMode()
    {
        if (_portableHost != null || Volatile.Read(ref _portableStarting) != 0)
        {
            return;
        }

        if (!EnsurePortableConsent())
        {
            ShowPortableNotice();
            return;
        }

        if (!ProcessLauncher.IsElevated)
        {
            string executable = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MiniFaner.exe");
            if (!ProcessLauncher.RunElevated(executable, PortableArguments(true), out string error))
            {
                UiDialog.Warning(UiStrings.PortableStartFailed(error), "MiniFaner");
                return;
            }

            ExitApplication();
            return;
        }

        if (ServicePipeAvailable())
        {
            ViewModel?.SetPortableMode(false);
            return;
        }

        ViewModel?.SetPortableMode(true);
        StartPortableHost();
    }

    public bool PrepareForServiceInstall()
    {
        if (_portableHost == null && !PortableRequested)
        {
            return false;
        }

        StopPortableHost();
        for (int attempt = 0; attempt < 20 && ServicePipeAvailable(); attempt++)
        {
            Thread.Sleep(50);
        }

        PortableRequested = false;
        ViewModel?.SetPortableMode(false);
        return true;
    }

    public void RestartPortableHost()
    {
        if (IsExiting)
        {
            return;
        }

        PortableRequested = true;
        ViewModel?.SetPortableMode(true);
        StartPortableHost();
    }

    public void LogDataRootHandover()
    {
        string serviceRoot = AppPaths.SharedDataRoot;
        string localRoot = AppPaths.DataRoot;
        string normalizedService = Path.GetFullPath(serviceRoot).TrimEnd(Path.DirectorySeparatorChar);
        string normalizedLocal = Path.GetFullPath(localRoot).TrimEnd(Path.DirectorySeparatorChar);
        if (string.Equals(normalizedService, normalizedLocal, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(AppPaths.LogsDirectory);
            File.AppendAllText(AppPaths.AppLogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + UiStrings.ServiceDataRootNotice(normalizedLocal, normalizedService) + Environment.NewLine);
        }
        catch
        {
        }
    }

    public bool EnsurePawnIoConsent()
    {
        if (MiniFaner.Core.Native.PawnIoInstaller.IsAvailable())
        {
            return true;
        }

        return UiDialog.Confirm(UiStrings.PawnIoInstallPrompt, "MiniFaner", false);
    }

    bool EnsurePortableConsent()
    {
        if (PawnIoConsentGranted || EnsurePawnIoConsent())
        {
            return true;
        }

        _portableNotice = UiStrings.PawnIoInstallDeclined;
        return false;
    }

    bool RelaunchInPortableMode()
    {
        string executable = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MiniFaner.exe");
        if (!ProcessLauncher.RunElevated(executable, PortableArguments(true), out string error))
        {
            _portableNotice = UiStrings.PortableAutoStartFailed(error);
            return false;
        }

        Dispatcher.BeginInvoke(new Action(ExitApplication));
        return true;
    }

    string PortableArguments(bool pawnIoConsent)
    {
        List<string> arguments = new() { "--portable" };
        if (pawnIoConsent)
        {
            arguments.Add("--pawnio-consent");
        }

        if (Program.StartMinimized)
        {
            arguments.Add("--minimized");
        }

        if (!string.IsNullOrWhiteSpace(PendingProfile))
        {
            arguments.Add("--profile");
            arguments.Add(InstallArguments.Quote(PendingProfile));
        }

        if (Program.DebugMode)
        {
            arguments.Add(LaunchSwitches.Debug);
        }

        return string.Join(' ', arguments);
    }

    void ShowStartupNotices()
    {
        ShowPortableNotice();
        string? warning = Program.ProfileWarning;
        if (string.IsNullOrEmpty(warning))
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() => Tray?.ShowBalloon("MiniFaner", warning)));
    }

    void ShowPortableNotice()
    {
        string? notice = _portableNotice;
        if (notice == null)
        {
            return;
        }

        _portableNotice = null;
        Dispatcher.BeginInvoke(new Action(() => Tray?.ShowBalloon("MiniFaner", notice)));
    }

    static bool ServicePipeAvailable()
    {
        try
        {
            using NamedPipeClientStream client = new(".", AppPaths.PipeName, PipeDirection.InOut);
            client.Connect(300);
            return MiniFaner.Core.Ipc.PipeServerIdentity.IsTrusted(client.SafePipeHandle, out _);
        }
        catch
        {
            return false;
        }
    }

    FileLogSink? CreateAppLog()
    {
        try
        {
            AppPaths.EnsureDirectories();
            AppConfig config = ConfigStore.Load(AppPaths.ConfigFile, out _, out _);
            return new FileLogSink(AppPaths.AppLogFile) { Level = config.LogLevel };
        }
        catch (Exception)
        {
            return null;
        }
    }

    void StartPortableHost()
    {
        if (Interlocked.CompareExchange(ref _portableStarting, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            string failure = string.Empty;
            try
            {
                AppPaths.EnsureDirectories();
                FileLogSink log = new(AppPaths.AppLogFile);
                _portableLog = log;
                EnsurePawnIo(log);
                FanHost host = new(log);
                host.ShutdownRequested += () => Dispatcher.BeginInvoke(ExitApplication);
                if (!host.Start(out string error))
                {
                    failure = error;
                    log.Error("автономный режим: запуск не удался: " + error);
                    host.Dispose();
                    return;
                }

                if (IsExiting)
                {
                    host.Stop();
                    host.Dispose();
                    return;
                }

                _portableHost = host;
                log.Info("автономный режим: управление вентилятором запущено");
            }
            catch (Exception exception)
            {
                failure = exception.Message;
                _portableLog?.Exception("автономный режим: ошибка запуска", exception);
            }
            finally
            {
                Interlocked.Exchange(ref _portableStarting, 0);
                if (failure.Length > 0)
                {
                    ReportPortableFailure(failure);
                }
            }
        });
    }

    static void EnsurePawnIo(ILogSink log)
    {
        if (!ProcessLauncher.IsElevated)
        {
            return;
        }

        try
        {
            if (!MiniFaner.Core.Native.PawnIoInstaller.TryEnsureInstalled(log, out string error))
            {
                log.Error("автономный режим: подготовка PawnIO не удалась: " + error);
            }
        }
        catch (Exception exception)
        {
            log.Exception("автономный режим: ошибка подготовки PawnIO", exception);
        }
    }

    void ReportPortableFailure(string error)
    {
        try
        {
            Dispatcher.BeginInvoke(new Action(() => OnPortableStartFailed(error)));
        }
        catch (InvalidOperationException)
        {
        }
    }

    void OnPortableStartFailed(string error)
    {
        if (IsExiting)
        {
            return;
        }

        string message = UiStrings.PortableStartFailed(error);
        ViewModel?.SetPortableFailure(message);
        Tray?.ShowBalloon("MiniFaner", message);
    }

    void StopPortableHost()
    {
        FanHost? host = Interlocked.Exchange(ref _portableHost, null);
        if (host != null)
        {
            try
            {
                host.Stop();
                host.Dispose();
            }
            catch (Exception exception)
            {
                _portableLog?.Exception("автономный режим: ошибка остановки", exception);
            }
        }

        _portableLog?.Dispose();
        _portableLog = null;
    }

    void OnReady(bool connected)
    {
        if (connected && !string.IsNullOrWhiteSpace(PendingProfile) && ViewModel != null)
        {
            string profile = PendingProfile;
            PendingProfile = null;
            _ = ViewModel.ApplyProfileByNameAsync(profile);
        }

        if (_shown)
        {
            return;
        }

        if (connected && ViewModel != null && (ViewModel.Settings.StartMinimized || Program.StartMinimized))
        {
            _shown = true;
            Tray?.ShowBalloon("MiniFaner", L.T("Программа свёрнута в трей. Значок MiniFaner остаётся в области уведомлений.", "The program is minimized to the tray. The MiniFaner icon remains in the notification area."));
            return;
        }

        ShowMainWindow();
    }

    void OnSettingsSaved()
    {
        Window?.ReRegisterHotkey();
    }

    void StartShowThread()
    {
        _showThread = new Thread(() =>
        {
            while (!IsExiting)
            {
                WaitHandle? source;
                try
                {
                    source = WaitForSignal();
                }
                catch
                {
                    return;
                }

                if (source == null)
                {
                    continue;
                }

                if (IsExiting)
                {
                    return;
                }

                if (ReferenceEquals(source, DebugEvent))
                {
                    Dispatcher.BeginInvoke(ShowDebugHint);
                    continue;
                }

                Dispatcher.BeginInvoke(ShowMainWindow);
            }
        })
        {
            IsBackground = true,
            Name = "minifaner-show",
        };
        _showThread.Start();
    }

    WaitHandle? WaitForSignal()
    {
        List<WaitHandle> handles = new();
        if (ShowEvent != null)
        {
            handles.Add(ShowEvent);
        }

        if (DebugEvent != null)
        {
            handles.Add(DebugEvent);
        }

        if (handles.Count == 0)
        {
            Thread.Sleep(500);
            return null;
        }

        int index = WaitHandle.WaitAny(handles.ToArray(), 500);
        if (index == WaitHandle.WaitTimeout)
        {
            return null;
        }

        return handles[index];
    }

    void ShowDebugHint()
    {
        if (IsExiting)
        {
            return;
        }

        ShowMainWindow();
        Tray?.ShowBalloon("MiniFaner", UiStrings.CalibrationDebugRequired);
    }

    void OnDispatcherUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogCrash(e.Exception);
        e.Handled = true;
        UiDialog.Warning(L.F("Внутренняя ошибка MiniFaner: {0}", "Internal MiniFaner error: {0}", e.Exception.Message), "MiniFaner");
    }

    void OnDomainUnhandled(object sender, UnhandledExceptionEventArgs e)
    {
        LogCrash(e.ExceptionObject as Exception);
    }

    public static void LogCrash(Exception? exception)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogsDirectory);
            StringBuilder builder = new();
            builder.AppendLine("=== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===");
            builder.AppendLine(exception?.ToString() ?? "unknown error");
            File.AppendAllText(Path.Combine(AppPaths.LogsDirectory, "ui-crash.log"), builder.ToString());
        }
        catch
        {
        }
    }
}
