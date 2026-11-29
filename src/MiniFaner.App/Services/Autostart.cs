using System.IO;
using System.Security;
using System.Security.Principal;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Setup;

namespace MiniFaner.App.Services;

public static class Autostart
{
    const long TaskCacheMilliseconds = 3000;

    static readonly CachedBoolean TaskRegistration = CachedBoolean.FromSystemClock(AutostartTask.Exists, TaskCacheMilliseconds);

    public static string ExecutablePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MiniFaner.exe");

    public static bool IsEnabled()
    {
        return TaskRegistration.Value;
    }

    public static void SetEnabled(bool enabled)
    {
        SetEnabled(enabled, out _);
    }

    public static bool SetEnabled(bool enabled, out string error)
    {
        error = string.Empty;
        if (!ProcessLauncher.IsElevated)
        {
            error = L.T("нужны права администратора", "administrator rights are required");
            return false;
        }

        if (enabled)
        {
            if (!AutostartTask.TryRegister(ExecutablePath, CurrentUserSid(), out error))
            {
                return false;
            }

            TaskRegistration.Invalidate();
            return true;
        }

        bool removed = AutostartTask.TryRemove(out error);
        TaskRegistration.Invalidate();
        return removed;
    }

    static string CurrentUserSid()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return identity.User?.Value ?? string.Empty;
        }
        catch (Exception exception) when (exception is SecurityException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }
}
