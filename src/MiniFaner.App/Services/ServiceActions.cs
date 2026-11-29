using System.Collections.Generic;
using System.IO;
using MiniFaner.App.Localization;
using MiniFaner.Core.Config;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Setup;

namespace MiniFaner.App.Services;

public sealed class ServiceActionResult
{
    public ServiceActionResult(bool ok, bool cancelled, int exitCode, string message)
    {
        Ok = ok;
        Cancelled = cancelled;
        ExitCode = exitCode;
        Message = message;
    }

    public bool Ok { get; }

    public bool Cancelled { get; }

    public int ExitCode { get; }

    public string Message { get; }
}

public static class ServiceActions
{
    public static bool PawnIoAvailable => MiniFaner.Core.Native.PawnIoInstaller.IsAvailable();

    public static string ResolveInstallTarget()
    {
        if (InstallTarget.TryNormalize(AppContext.BaseDirectory, out string path, out _, out _) && AppPaths.IsProtectedPath(path))
        {
            return path;
        }

        return InstallTarget.Default;
    }

    public static string? ResolveServiceExecutable()
    {
        ServiceSnapshot snapshot = ServiceControl.Query();
        if (snapshot.Installed && snapshot.ImagePath.Length > 0)
        {
            try
            {
                if (File.Exists(snapshot.ImagePath))
                {
                    return snapshot.ImagePath;
                }
            }
            catch
            {
            }
        }

        string adjacent = ProcessLauncher.ServiceExecutablePath;
        return File.Exists(adjacent) ? adjacent : null;
    }

    public static string? ResolveInstallSource()
    {
        string adjacent = ProcessLauncher.ServiceExecutablePath;
        if (File.Exists(adjacent))
        {
            return adjacent;
        }

        return ResolveServiceExecutable();
    }

    public static ServiceActionResult Install(bool acceptPawnIo)
    {
        string? executable = ResolveInstallSource();
        if (executable == null)
        {
            return new ServiceActionResult(false, false, -1, UiStrings.ServiceExecutableMissing);
        }

        List<string> arguments = new() { "--install", "--target", InstallArguments.Quote(ResolveInstallTarget()) };
        if (acceptPawnIo)
        {
            arguments.Add("--accept-pawnio");
        }

        return Run(executable, string.Join(' ', arguments), DescribeInstall);
    }

    public static ServiceActionResult Start()
    {
        return RunVerb("--start", DescribeStart);
    }

    public static ServiceActionResult Stop()
    {
        return RunVerb("--stop", DescribeStop);
    }

    public static ServiceActionResult Remove()
    {
        return RunVerb("--uninstall", DescribeRemove);
    }

    static ServiceActionResult RunVerb(string verb, Func<int, string> describe)
    {
        string? executable = ResolveServiceExecutable();
        if (executable == null)
        {
            return new ServiceActionResult(false, false, -1, UiStrings.ServiceExecutableMissing);
        }

        return Run(executable, verb, describe);
    }

    static ServiceActionResult Run(string executable, string arguments, Func<int, string> describe)
    {
        if (ProcessLauncher.IsElevated)
        {
            if (!ProcessLauncher.RunDirect(executable, arguments, out int directCode, out string output, out string directError))
            {
                Log(executable + " " + arguments, directCode, directError);
                return new ServiceActionResult(false, false, directCode, directError);
            }

            string directMessage = describe(directCode);
            Log(executable + " " + arguments + Detail(output), directCode, directMessage);
            return new ServiceActionResult(directCode == 0, false, directCode, directMessage);
        }

        if (!ProcessLauncher.RunElevatedWait(executable, arguments, out int exitCode, out string error))
        {
            Log(executable + " " + arguments, exitCode, error);
            return new ServiceActionResult(false, true, exitCode, error);
        }

        string message = describe(exitCode);
        Log(executable + " " + arguments, exitCode, message);
        return new ServiceActionResult(exitCode == 0, false, exitCode, message);
    }

    static string Detail(string output)
    {
        string trimmed = output.Trim();
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        return " | " + trimmed.ReplaceLineEndings(" / ");
    }

    static string DescribeInstall(int exitCode)
    {
        return exitCode switch
        {
            0 => UiStrings.ServiceInstallSuccess,
            2 => L.T("Не удалось установить службу: файлы поставки повреждены или не скопированы. Распакуйте архив заново и повторите.", "Failed to install the service: the distribution files are damaged or were not copied. Extract the archive again and retry."),
            3 => L.T("Не удалось установить службу: нет доступа к диспетчеру служб.", "Failed to install the service: access to the service manager was denied."),
            4 => L.T("Не удалось установить службу: Windows отклонила создание службы.", "Failed to install the service: Windows rejected service creation."),
            6 => L.T("Не удалось установить службу: каталог установки доступен для записи обычным пользователям.", "Failed to install the service: the installation folder is writable by non-administrators."),
            7 => UiStrings.ServiceInstallPawnIoDeclined,
            11 => L.T("Не удалось установить службу: работающая служба не остановилась.", "Failed to install the service: the running service did not stop."),
            13 => L.T("Не удалось установить службу: неверные параметры установки.", "Failed to install the service: the installation parameters are invalid."),
            _ => UiStrings.ServiceActionFailed(exitCode),
        };
    }

    static string DescribeStart(int exitCode)
    {
        return exitCode switch
        {
            0 => UiStrings.ServiceStartSuccess,
            3 => L.T("Не удалось запустить службу: нет доступа к диспетчеру служб.", "Failed to start the service: access to the service manager was denied."),
            7 => L.T("Служба не установлена. Установите её заново.", "The service is not installed. Install it again."),
            8 => L.T("Windows не смогла запустить службу. Подробности в журнале службы.", "Windows could not start the service. See the service log for details."),
            9 => L.T("Служба завершилась сразу после запуска. Подробности в журнале службы.", "The service exited right after starting. See the service log for details."),
            10 => L.T("Служба не перешла в рабочее состояние за 15 с.", "The service did not reach the running state within 15 s."),
            _ => UiStrings.ServiceActionFailed(exitCode),
        };
    }

    static string DescribeStop(int exitCode)
    {
        return exitCode switch
        {
            0 => UiStrings.ServiceStopSuccess,
            3 => L.T("Не удалось остановить службу: нет доступа к диспетчеру служб.", "Failed to stop the service: access to the service manager was denied."),
            7 => L.T("Служба не установлена.", "The service is not installed."),
            11 => L.T("Windows не смогла остановить службу.", "Windows could not stop the service."),
            12 => L.T("Служба не остановилась за 15 с.", "The service did not stop within 15 s."),
            _ => UiStrings.ServiceActionFailed(exitCode),
        };
    }

    static string DescribeRemove(int exitCode)
    {
        return exitCode switch
        {
            0 => UiStrings.ServiceRemoveSuccess,
            3 => L.T("Не удалось удалить службу: нет доступа к диспетчеру служб.", "Failed to remove the service: access to the service manager was denied."),
            6 => L.T("Не удалось удалить службу: Windows отклонила удаление.", "Failed to remove the service: Windows rejected the removal."),
            _ => UiStrings.ServiceActionFailed(exitCode),
        };
    }

    static void Log(string command, int exitCode, string message)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogsDirectory);
            File.AppendAllText(AppPaths.AppLogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " служба: " + command + " -> " + exitCode + " " + message + Environment.NewLine);
        }
        catch
        {
        }
    }
}
