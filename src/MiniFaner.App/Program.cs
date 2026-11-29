using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using MiniFaner.App.Localization;
using MiniFaner.App.Services;
using MiniFaner.Core.Config;
using MiniFaner.Core.Diagnostics;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Security;
using MiniFaner.Core.Setup;

namespace MiniFaner.App;

public static class Program
{
    public static bool StartMinimized { get; private set; }

    public static string? ProfileWarning { get; private set; }

    public static bool DebugMode { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            AppConfig startupConfig = ConfigStore.Load(AppPaths.ConfigFile, out _, out _);
            L.SetLanguage(startupConfig.Ui.Language);
        }
        catch
        {
            L.SetLanguage("ru");
        }

        foreach (string argument in args)
        {
            if (ElevationPlan.IsSelfCheck(argument))
            {
                return SelfCheck.Run(Console.Out);
            }
        }

        if (!ProcessLauncher.IsElevated && ElevationPlan.RequiresElevation(args))
        {
            InstanceSignal signal = UiSyncObjects.TrySignalRunningInstance();
            if (signal == InstanceSignal.Signaled)
            {
                return 0;
            }

            if (!ProcessLauncher.StartElevatedSelf(args, out string elevationError))
            {
                string message = signal == InstanceSignal.Unreachable
                    ? UiStrings.RunningInstanceUnreachable(elevationError)
                    : UiStrings.ElevationCancelled(elevationError);
                UiDialog.Warning(message, "MiniFaner");
                return 2;
            }

            return 0;
        }

        bool portable = false;
        string? profile = null;
        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index].Trim();
            if (argument.Equals("--portable", StringComparison.OrdinalIgnoreCase))
            {
                portable = true;
            }
            else if (argument.Equals("--minimized", StringComparison.OrdinalIgnoreCase))
            {
                StartMinimized = true;
            }
            else if (LaunchSwitches.IsDebug(argument))
            {
                DebugMode = true;
            }
            else if (argument.Equals("--profile", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
            {
                string? candidate = ValidateProfile(args[index + 1]);
                index++;
                if (candidate == null)
                {
                    RejectProfile();
                }
                else
                {
                    profile = candidate;
                }
            }
            else if (argument.StartsWith("--profile=", StringComparison.OrdinalIgnoreCase))
            {
                string? candidate = ValidateProfile(argument["--profile=".Length..]);
                if (candidate == null)
                {
                    RejectProfile();
                }
                else
                {
                    profile = candidate;
                }
            }
            else if (argument.Equals("--install-service", StringComparison.OrdinalIgnoreCase))
            {
                bool acceptPawnIo = !ServiceActions.PawnIoAvailable && UiDialog.Confirm(UiStrings.PawnIoInstallPrompt, L.T("Установка службы MiniFaner", "MiniFaner service installation"), false);
                return ReportServiceAction(ServiceActions.Install(acceptPawnIo), L.T("Установка службы MiniFaner", "MiniFaner service installation"));
            }
            else if (argument.Equals("--uninstall-service", StringComparison.OrdinalIgnoreCase))
            {
                return ReportServiceAction(ServiceActions.Remove(), L.T("Удаление службы MiniFaner", "MiniFaner service removal"));
            }
            else if (argument.Equals("--start-service", StringComparison.OrdinalIgnoreCase))
            {
                return ReportServiceAction(ServiceActions.Start(), L.T("Запуск службы MiniFaner", "MiniFaner service start"));
            }
            else if (argument.Equals("--stop-service", StringComparison.OrdinalIgnoreCase))
            {
                return ReportServiceAction(ServiceActions.Stop(), L.T("Остановка службы MiniFaner", "MiniFaner service stop"));
            }
        }

        using EventWaitHandle showEvent = UiSyncObjects.CreateShowEvent(out _);
        using EventWaitHandle debugEvent = UiSyncObjects.CreateDebugEvent(out _);
        Mutex? mutex = null;
        bool createdNew = false;
        for (int attempt = 0; attempt < (portable ? 100 : 1) && !createdNew; attempt++)
        {
            mutex = UiSyncObjects.CreateMutex(out createdNew);
            if (!createdNew)
            {
                mutex.Dispose();
                mutex = null;
                if (attempt + 1 < (portable ? 100 : 1))
                {
                    Thread.Sleep(100);
                }
            }
        }

        if (!createdNew || mutex == null)
        {
            try
            {
                showEvent.Set();
            }
            catch
            {
            }

            if (DebugMode)
            {
                UiSyncObjects.TrySignalDebugHint(UiSyncObjects.DebugEventName);
            }

            return 0;
        }

        using (mutex)
        {
            App app = new()
            {
                ShowEvent = showEvent,
                DebugEvent = debugEvent,
                PortableRequested = portable,
                PendingProfile = profile,
            };
            app.InitializeComponent();
            try
            {
                return app.Run();
            }
            catch (Exception exception)
            {
                App.LogCrash(exception);
                return 1;
            }
        }
    }

    static string? ValidateProfile(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.TrimStart();
        if (trimmed.Length > 0 && trimmed[0] == '-')
        {
            return null;
        }

        foreach (char character in value)
        {
            if (character == '"' || char.IsControl(character))
            {
                return null;
            }
        }

        return value;
    }

    static void RejectProfile()
    {
        string warning = UiStrings.ProfileRejected;
        ProfileWarning ??= warning;
        try
        {
            Directory.CreateDirectory(AppPaths.LogsDirectory);
            File.AppendAllText(AppPaths.AppLogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + warning + Environment.NewLine);
        }
        catch (Exception)
        {
        }
    }

    static int ReportServiceAction(ServiceActionResult result, string title)
    {
        if (result.Ok)
        {
            return 0;
        }

        if (result.Cancelled)
        {
            UiDialog.Inform(result.Message, title);
        }
        else
        {
            UiDialog.Warning(result.Message, title);
        }

        return 1;
    }
}
