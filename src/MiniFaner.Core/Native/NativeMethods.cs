using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MiniFaner.Core.Native;

internal static class NativeMethods
{
    internal const uint GenericRead = 0x80000000u;
    internal const uint GenericWrite = 0x40000000u;
    internal const uint FileShareRead = 0x00000001u;
    internal const uint FileShareWrite = 0x00000002u;
    internal const uint OpenExisting = 3u;
    internal const uint Synchronize = 0x00100000u;
    internal const uint MutexModify = 0x00010000u;

    internal const uint CreateWaitableTimerHighResolution = 0x00000002u;
    internal const uint TimerAllAccess = 0x1F0003u;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool DeviceIoControl(SafeFileHandle device, uint controlCode, byte[]? inBuffer, uint inSize, byte[]? outBuffer, uint outSize, out uint bytesReturned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern IntPtr OpenMutexW(uint desiredAccess, bool inheritHandle, string name);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern IntPtr CreateMutexW(IntPtr attributes, bool initialOwner, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, string? name, uint flags, uint desiredAccess);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool SetWaitableTimer(IntPtr timer, ref long dueTime, int period, IntPtr completionRoutine, IntPtr argument, bool resume);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool CancelWaitableTimer(IntPtr timer);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool ReleaseMutex(IntPtr mutex);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool CloseHandle(IntPtr handle);

    internal const uint WaitObject0 = 0;
    internal const uint WaitAbandoned = 128;
    internal const uint WaitTimeout = 258;

    internal const uint PipeAccessDuplex = 0x00000003u;
    internal const uint PipeTypeByte = 0x00000000u;
    internal const uint PipeReadmodeByte = 0x00000000u;
    internal const uint PipeWait = 0x00000000u;
    internal const uint PipeRejectRemoteClients = 0x00000008u;
    internal const uint PipeAcceptRemoteClients = 0x00000000u;
    internal const uint FileFlagOverlapped = 0x40000000u;
    internal const uint ErrorPipeConnected = 535u;
    internal const uint ErrorPipeBusy = 231u;
    internal const uint ErrorIoPending = 997u;
    internal const uint SddlRevision1 = 1u;

    [StructLayout(LayoutKind.Sequential)]
    internal struct SecurityAttributes
    {
        internal int Length;
        internal IntPtr SecurityDescriptor;
        internal int InheritHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeOverlapped
    {
        internal IntPtr Internal;
        internal IntPtr InternalHigh;
        internal uint Offset;
        internal uint OffsetHigh;
        internal IntPtr Event;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern SafeFileHandle CreateNamedPipeW(string name, uint openMode, uint pipeMode, uint maxInstances, uint outBufferSize, uint inBufferSize, uint defaultTimeout, IntPtr securityAttributes);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool ConnectNamedPipe(SafeFileHandle handle, ref NativeOverlapped overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool GetOverlappedResult(SafeFileHandle handle, ref NativeOverlapped overlapped, out uint transferred, bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr CreateEventW(IntPtr attributes, bool manualReset, bool initialState, IntPtr name);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool DisconnectNamedPipe(SafeFileHandle handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    internal static extern bool ImpersonateNamedPipeClient(SafeFileHandle handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    internal static extern bool RevertToSelf();

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, uint revision, out IntPtr securityDescriptor, out uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr LocalFree(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern IntPtr RegisterEventSourceW(string? serverName, string sourceName);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern bool ReportEventW(IntPtr eventLog, ushort type, ushort category, uint eventId, IntPtr userSid, ushort stringCount, uint dataSize, string[]? strings, IntPtr rawData);

    [DllImport("advapi32.dll", SetLastError = true)]
    internal static extern bool DeregisterEventSource(IntPtr eventLog);
}