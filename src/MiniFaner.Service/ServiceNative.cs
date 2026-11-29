using System.Runtime.InteropServices;

namespace MiniFaner.Service;

internal static class ServiceNative
{
    internal const uint ScManagerAllAccess = 0xF003Fu;
    internal const uint ScManagerConnect = 0x0001u;
    internal const uint ScManagerCreateService = 0x0002u;
    internal const uint ServiceAllAccess = 0xF01FFu;
    internal const uint ServiceQueryStatus = 0x0004u;
    internal const uint ServiceStart = 0x0010u;
    internal const uint ServiceStop = 0x0020u;
    internal const uint ServiceWin32OwnProcess = 0x00000010u;
    internal const uint ServiceAutoStart = 0x00000002u;
    internal const uint ServiceErrorNormal = 0x00000001u;
    internal const uint ServiceNoChange = 0xFFFFFFFFu;
    internal const uint ServiceControlStop = 0x00000001u;
    internal const uint ServiceControlInterrogate = 0x00000004u;
    internal const uint ServiceControlShutdown = 0x00000005u;
    internal const uint ServiceControlSessionChange = 0x0000000Eu;
    internal const uint ServiceControlPreshutdown = 0x0000000Fu;
    internal const uint ServiceAcceptStop = 0x00000001u;
    internal const uint ServiceAcceptShutdown = 0x00000004u;
    internal const uint ServiceAcceptSessionChange = 0x00000080u;
    internal const uint ServiceAcceptPreshutdown = 0x00000100u;
    internal const uint ServiceStopped = 0x00000001u;
    internal const uint ServiceStartPending = 0x00000002u;
    internal const uint ServiceStopPending = 0x00000003u;
    internal const uint ServiceRunning = 0x00000004u;
    internal const uint ServiceConfigDescription = 1u;
    internal const uint ServiceConfigFailureActions = 2u;
    internal const uint ServiceConfigDelayedAutoStart = 3u;
    internal const uint ServiceConfigFailureActionsFlag = 4u;
    internal const uint ServiceConfigPreshutdown = 12u;
    internal const uint ScActionRestart = 1u;
    internal const uint ErrorServiceSpecificError = 1066u;
    internal const uint ErrorFailedServiceControllerConnect = 1063u;
    internal const uint NoError = 0u;
    internal const int WtsSessionLogoff = 5;

    [StructLayout(LayoutKind.Sequential)]
    internal struct ServiceStatus
    {
        internal uint ServiceType;
        internal uint CurrentState;
        internal uint ControlsAccepted;
        internal uint Win32ExitCode;
        internal uint ServiceSpecificExitCode;
        internal uint CheckPoint;
        internal uint WaitHint;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct ServiceTableEntry
    {
        [MarshalAs(UnmanagedType.LPWStr)]
        internal string? ServiceName;

        [MarshalAs(UnmanagedType.FunctionPtr)]
        internal ServiceMainFunction? ServiceProc;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ScAction
    {
        internal uint Type;
        internal uint Delay;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ServiceFailureActions
    {
        internal uint ResetPeriod;
        internal IntPtr RebootMessage;
        internal IntPtr Command;
        internal uint ActionsCount;
        internal IntPtr Actions;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ServiceFailureActionsFlag
    {
        [MarshalAs(UnmanagedType.Bool)]
        internal bool FailureActionsOnNonCrashFailures;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ServiceDescription
    {
        internal IntPtr Description;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ServiceDelayedAutoStartInfo
    {
        [MarshalAs(UnmanagedType.Bool)]
        internal bool DelayedAutoStart;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ServicePreshutdownInfo
    {
        internal uint PreshutdownTimeout;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate void ServiceMainFunction(int argc, IntPtr argv);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate uint HandlerExFunction(uint control, uint eventType, IntPtr eventData, IntPtr context);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern bool StartServiceCtrlDispatcherW(ServiceTableEntry[] table);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern IntPtr RegisterServiceCtrlHandlerExW(string serviceName, HandlerExFunction handler, IntPtr context);

    [DllImport("advapi32.dll", SetLastError = true)]
    internal static extern bool SetServiceStatus(IntPtr statusHandle, ref ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern IntPtr OpenSCManagerW(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern IntPtr OpenServiceW(IntPtr manager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern IntPtr CreateServiceW(IntPtr manager, string serviceName, string displayName, uint desiredAccess, uint serviceType, uint startType, uint errorControl, string binaryPath, string? loadOrderGroup, IntPtr tagId, IntPtr dependencies, IntPtr serviceStartName, IntPtr password);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern bool ChangeServiceConfigW(IntPtr service, uint serviceType, uint startType, uint errorControl, string? binaryPath, string? loadOrderGroup, IntPtr tagId, IntPtr dependencies, IntPtr serviceStartName, IntPtr password, string? displayName);

    [DllImport("advapi32.dll", SetLastError = true)]
    internal static extern bool ChangeServiceConfig2W(IntPtr service, uint infoLevel, IntPtr info);

    [DllImport("advapi32.dll", SetLastError = true)]
    internal static extern bool DeleteService(IntPtr service);

    [DllImport("advapi32.dll", SetLastError = true)]
    internal static extern bool StartServiceW(IntPtr service, uint argumentCount, IntPtr arguments);

    [DllImport("advapi32.dll", SetLastError = true)]
    internal static extern bool ControlService(IntPtr service, uint control, ref ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true)]
    internal static extern bool QueryServiceStatus(IntPtr service, ref ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true)]
    internal static extern bool CloseServiceHandle(IntPtr handle);
}
