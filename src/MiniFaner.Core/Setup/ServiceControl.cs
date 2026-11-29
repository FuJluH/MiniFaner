using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MiniFaner.Core.Setup;

public enum ServiceState
{
    Unknown = 0,
    Stopped = 1,
    StartPending = 2,
    StopPending = 3,
    Running = 4,
    ContinuePending = 5,
    PausePending = 6,
    Paused = 7,
}

public readonly struct ServiceSnapshot
{
    public ServiceSnapshot(bool installed, ServiceState state, string imagePath)
    {
        Installed = installed;
        State = state;
        ImagePath = imagePath;
    }

    public bool Installed { get; }

    public ServiceState State { get; }

    public string ImagePath { get; }

    public bool Running => State == ServiceState.Running;

    public bool BinaryMissing
    {
        get
        {
            if (!Installed)
            {
                return false;
            }

            if (string.IsNullOrEmpty(ImagePath))
            {
                return true;
            }

            try
            {
                return !File.Exists(ImagePath);
            }
            catch
            {
                return true;
            }
        }
    }
}

public static class ServiceControl
{
    public const string ServiceName = "MiniFanerSvc";
    public const string RegistryPath = "SYSTEM\\CurrentControlSet\\Services\\MiniFanerSvc";

    const int ScManagerConnect = 0x0001;
    const int ServiceQueryStatus = 0x0004;
    const int ServiceStop = 0x0020;
    const int ServiceDelete = 0x10000;
    const int ServiceControlStop = 0x00000001;
    const int ServiceStopped = 1;
    const int ErrorServiceDoesNotExist = 1060;
    const int ErrorServiceMarkedForDelete = 1072;
    const int StopTimeoutMs = 15000;
    const int RemovalTimeoutMs = 10000;
    const int PollIntervalMs = 250;

    public static ServiceSnapshot Query()
    {
        bool installed = false;
        string imagePath = string.Empty;
        try
        {
            using RegistryKey? key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(RegistryPath);
            if (key != null)
            {
                installed = true;
                imagePath = ServiceImagePath.Parse(key.GetValue("ImagePath") as string) ?? string.Empty;
            }
        }
        catch
        {
            installed = false;
            imagePath = string.Empty;
        }

        return new ServiceSnapshot(installed, installed ? ReadState() : ServiceState.Unknown, imagePath);
    }

    public static bool TryStopAndDelete(out string error)
    {
        error = string.Empty;
        IntPtr manager = OpenSCManagerW(null, null, ScManagerConnect);
        if (manager == IntPtr.Zero)
        {
            error = ErrorText("scm_open_failed", Marshal.GetLastWin32Error());
            return false;
        }

        try
        {
            IntPtr service = OpenServiceW(manager, ServiceName, ServiceStop | ServiceQueryStatus | ServiceDelete);
            if (service == IntPtr.Zero)
            {
                int openError = Marshal.GetLastWin32Error();
                if (openError == ErrorServiceDoesNotExist)
                {
                    return true;
                }

                error = ErrorText("service_open_failed", openError);
                return false;
            }

            try
            {
                ServiceStatusRecord status = default;
                if (QueryServiceStatus(service, ref status) && status.CurrentState != ServiceStopped)
                {
                    ServiceStatusRecord stopStatus = default;
                    ControlService(service, ServiceControlStop, ref stopStatus);
                    WaitStopped(service);
                }

                if (!DeleteService(service))
                {
                    int deleteError = Marshal.GetLastWin32Error();
                    if (deleteError != ErrorServiceMarkedForDelete)
                    {
                        error = ErrorText("service_delete_failed", deleteError);
                        return false;
                    }
                }

                WaitRemoved();
                return true;
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    static void WaitStopped(IntPtr service)
    {
        for (int elapsed = 0; elapsed < StopTimeoutMs; elapsed += PollIntervalMs)
        {
            ServiceStatusRecord status = default;
            if (!QueryServiceStatus(service, ref status) || status.CurrentState == ServiceStopped)
            {
                return;
            }

            Thread.Sleep(PollIntervalMs);
        }
    }

    static void WaitRemoved()
    {
        for (int elapsed = 0; elapsed < RemovalTimeoutMs; elapsed += PollIntervalMs)
        {
            try
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using RegistryKey? key = baseKey.OpenSubKey(RegistryPath, false);
                if (key == null)
                {
                    return;
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
            {
                return;
            }

            Thread.Sleep(PollIntervalMs);
        }
    }

    static string ErrorText(string operation, int code)
    {
        return operation + ":" + code.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    static ServiceState ReadState()
    {
        IntPtr manager = OpenSCManagerW(null, null, ScManagerConnect);
        if (manager == IntPtr.Zero)
        {
            return ServiceState.Unknown;
        }

        try
        {
            IntPtr service = OpenServiceW(manager, ServiceName, ServiceQueryStatus);
            if (service == IntPtr.Zero)
            {
                return ServiceState.Unknown;
            }

            try
            {
                ServiceStatusRecord status = default;
                if (!QueryServiceStatus(service, ref status))
                {
                    return ServiceState.Unknown;
                }

                return status.CurrentState switch
                {
                    1 => ServiceState.Stopped,
                    2 => ServiceState.StartPending,
                    3 => ServiceState.StopPending,
                    4 => ServiceState.Running,
                    5 => ServiceState.ContinuePending,
                    6 => ServiceState.PausePending,
                    7 => ServiceState.Paused,
                    _ => ServiceState.Unknown,
                };
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ServiceStatusRecord
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr OpenSCManagerW(string? machineName, string? databaseName, int desiredAccess);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr OpenServiceW(IntPtr manager, string serviceName, int desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool QueryServiceStatus(IntPtr service, ref ServiceStatusRecord status);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool ControlService(IntPtr service, int control, ref ServiceStatusRecord status);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool DeleteService(IntPtr service);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool CloseServiceHandle(IntPtr handle);
}
