using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Setup;
using Microsoft.Win32;

namespace MiniFaner.App.Services;

public static class ProcessLauncher
{

    public static string ServiceExecutablePath => Path.Combine(AppContext.BaseDirectory, "MiniFanerSvc.exe");

    public static bool IsElevated
    {
        get
        {
            try
            {
                using WindowsIdentity identity = WindowsIdentity.GetCurrent();
                WindowsPrincipal principal = new(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }


    public static bool StartElevatedSelf(IReadOnlyList<string> arguments, out string error)
    {
        string executable = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MiniFaner.exe");
        return RunElevated(executable, ElevationPlan.QuoteArguments(arguments), out error);
    }

    public static bool RunElevated(string fileName, string arguments, out string error)
    {
        error = string.Empty;
        if (!File.Exists(fileName))
        {
            error = L.F("файл не найден: {0}", "file not found: {0}", fileName);
            return false;
        }

        try
        {
            ProcessStartInfo info = new(fileName, arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Environment.SystemDirectory,
            };
            Process.Start(info);
            return true;
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            error = L.T("запуск отменён пользователем", "launch cancelled by the user");
            return false;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }

    public static bool RunElevatedWait(string fileName, string arguments, out int exitCode, out string error)
    {
        exitCode = -1;
        error = string.Empty;
        if (!File.Exists(fileName))
        {
            error = L.F("файл не найден: {0}", "file not found: {0}", fileName);
            return false;
        }

        try
        {
            ProcessStartInfo info = new(fileName, arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Environment.SystemDirectory,
            };
            using Process? process = Process.Start(info);
            if (process == null)
            {
                error = L.T("процесс не запущен", "the process did not start");
                return false;
            }

            if (!process.WaitForExit(300000))
            {
                error = L.T("истекло время ожидания операции", "the operation timed out");
                return false;
            }

            exitCode = process.ExitCode;
            return true;
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            error = L.T("запуск отменён пользователем", "launch cancelled by the user");
            return false;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }

    public static bool RunDirect(string fileName, string arguments, out int exitCode, out string output, out string error)
    {
        exitCode = -1;
        output = string.Empty;
        error = string.Empty;
        if (!File.Exists(fileName))
        {
            error = L.F("файл не найден: {0}", "file not found: {0}", fileName);
            return false;
        }

        try
        {
            ProcessStartInfo info = new(fileName, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Environment.SystemDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            using Process? process = Process.Start(info);
            if (process == null)
            {
                error = L.T("процесс не запущен", "the process did not start");
                return false;
            }

            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(300000))
            {
                try
                {
                    process.Kill(true);
                }
                catch
                {
                }

                error = L.T("истекло время ожидания операции", "the operation timed out");
                return false;
            }

            output = stdout.GetAwaiter().GetResult();
            string diagnostics = stderr.GetAwaiter().GetResult();
            if (diagnostics.Length > 0)
            {
                output = output.Length == 0 ? diagnostics : output + Environment.NewLine + diagnostics;
            }

            exitCode = process.ExitCode;
            return true;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }
}
