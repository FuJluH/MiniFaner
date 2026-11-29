using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;
using MiniFaner.Core.Localization;

namespace MiniFaner.Core.Setup;

public static class AutostartTask
{
    public const string TaskName = "MiniFaner";
    public const string TaskUri = "\\MiniFaner";
    public const string TaskAuthor = "MiniFaner";
    public const string TaskArguments = "--minimized";
    const int CommandTimeoutMs = 15000;

    public static string CommandLine(string executablePath)
    {
        return "\"" + executablePath + "\" " + TaskArguments;
    }

    public static string Description()
    {
        return L.T("Запускает MiniFaner при входе в систему без запроса UAC.", "Starts MiniFaner at sign-in without a UAC prompt.");
    }

    public static string BuildXml(string executablePath, string userId, string description)
    {
        StringBuilder builder = new();
        builder.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-16\"?>");
        builder.AppendLine("<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">");
        builder.AppendLine("  <RegistrationInfo>");
        builder.AppendLine("    <Author>" + TaskAuthor + "</Author>");
        builder.AppendLine("    <Description>" + Escape(description) + "</Description>");
        builder.AppendLine("    <URI>" + TaskUri + "</URI>");
        builder.AppendLine("  </RegistrationInfo>");
        builder.AppendLine("  <Triggers>");
        builder.AppendLine("    <LogonTrigger>");
        builder.AppendLine("      <Enabled>true</Enabled>");
        builder.AppendLine("      <UserId>" + Escape(userId) + "</UserId>");
        builder.AppendLine("    </LogonTrigger>");
        builder.AppendLine("  </Triggers>");
        builder.AppendLine("  <Principals>");
        builder.AppendLine("    <Principal id=\"Author\">");
        builder.AppendLine("      <UserId>" + Escape(userId) + "</UserId>");
        builder.AppendLine("      <LogonType>InteractiveToken</LogonType>");
        builder.AppendLine("      <RunLevel>HighestAvailable</RunLevel>");
        builder.AppendLine("    </Principal>");
        builder.AppendLine("  </Principals>");
        builder.AppendLine("  <Settings>");
        builder.AppendLine("    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>");
        builder.AppendLine("    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>");
        builder.AppendLine("    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>");
        builder.AppendLine("    <AllowHardTerminate>true</AllowHardTerminate>");
        builder.AppendLine("    <StartWhenAvailable>true</StartWhenAvailable>");
        builder.AppendLine("    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>");
        builder.AppendLine("    <IdleSettings>");
        builder.AppendLine("      <StopOnIdleEnd>false</StopOnIdleEnd>");
        builder.AppendLine("      <RestartOnIdle>false</RestartOnIdle>");
        builder.AppendLine("    </IdleSettings>");
        builder.AppendLine("    <AllowStartOnDemand>true</AllowStartOnDemand>");
        builder.AppendLine("    <Enabled>true</Enabled>");
        builder.AppendLine("    <Hidden>false</Hidden>");
        builder.AppendLine("    <RunOnlyIfIdle>false</RunOnlyIfIdle>");
        builder.AppendLine("    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>");
        builder.AppendLine("    <Priority>7</Priority>");
        builder.AppendLine("  </Settings>");
        builder.AppendLine("  <Actions Context=\"Author\">");
        builder.AppendLine("    <Exec>");
        builder.AppendLine("      <Command>" + Escape(executablePath) + "</Command>");
        builder.AppendLine("      <Arguments>" + TaskArguments + "</Arguments>");
        builder.AppendLine("    </Exec>");
        builder.AppendLine("  </Actions>");
        builder.AppendLine("</Task>");
        return builder.ToString();
    }

    public static IReadOnlyList<string> CreateArguments(string xmlFilePath)
    {
        return new[] { "/Create", "/TN", TaskName, "/XML", xmlFilePath, "/F" };
    }

    public static IReadOnlyList<string> DeleteArguments()
    {
        return new[] { "/Delete", "/TN", TaskName, "/F" };
    }

    public static IReadOnlyList<string> QueryArguments()
    {
        return new[] { "/Query", "/TN", TaskName };
    }

    public static bool Exists()
    {
        return Run(QueryArguments(), out _, out _) == 0;
    }

    public static bool TryRegister(string executablePath, string userId, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
        {
            error = "task_executable_missing";
            return false;
        }

        if (string.IsNullOrWhiteSpace(userId))
        {
            error = "task_user_missing";
            return false;
        }

        string xmlPath = Path.Combine(Path.GetTempPath(), "MiniFaner-autostart-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".xml");
        try
        {
            File.WriteAllText(xmlPath, BuildXml(executablePath, userId, Description()), Encoding.Unicode);
            int code = Run(CreateArguments(xmlPath), out string output, out string runError);
            if (code == 0)
            {
                return true;
            }

            error = runError.Length > 0 ? runError : "task_create_failed:" + code.ToString(CultureInfo.InvariantCulture) + Detail(output);
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            error = exception.Message;
            return false;
        }
        finally
        {
            TryDelete(xmlPath);
        }
    }

    public static bool TryRemove(out string error)
    {
        error = string.Empty;
        if (!Exists())
        {
            return true;
        }

        int code = Run(DeleteArguments(), out string output, out string runError);
        if (code == 0)
        {
            return true;
        }

        error = runError.Length > 0 ? runError : "task_delete_failed:" + code.ToString(CultureInfo.InvariantCulture) + Detail(output);
        return false;
    }

    static string Detail(string output)
    {
        string trimmed = output.Trim().ReplaceLineEndings(" / ");
        return trimmed.Length == 0 ? string.Empty : " " + trimmed;
    }

    static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
        }
    }

    static int Run(IReadOnlyList<string> arguments, out string output, out string error)
    {
        output = string.Empty;
        error = string.Empty;
        ProcessStartInfo info = new()
        {
            FileName = Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        try
        {
            using Process? process = Process.Start(info);
            if (process == null)
            {
                error = "task_process_missing";
                return -1;
            }

            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(CommandTimeoutMs))
            {
                try
                {
                    process.Kill(true);
                }
                catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
                {
                }

                error = "task_timeout";
                return -1;
            }

            output = stdout.GetAwaiter().GetResult();
            string diagnostics = stderr.GetAwaiter().GetResult();
            if (diagnostics.Length > 0)
            {
                output = output.Length == 0 ? diagnostics : output + Environment.NewLine + diagnostics;
            }

            return process.ExitCode;
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            error = exception.Message;
            return -1;
        }
    }

    static string Escape(string value)
    {
        StringBuilder builder = new(value.Length);
        foreach (char character in value)
        {
            switch (character)
            {
                case '&':
                    builder.Append("&amp;");
                    break;
                case '<':
                    builder.Append("&lt;");
                    break;
                case '>':
                    builder.Append("&gt;");
                    break;
                case '"':
                    builder.Append("&quot;");
                    break;
                case '\'':
                    builder.Append("&apos;");
                    break;
                default:
                    builder.Append(character);
                    break;
            }
        }

        return builder.ToString();
    }
}
