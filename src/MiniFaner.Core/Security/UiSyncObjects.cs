using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MiniFaner.Core.Security;

public static class UiSyncObjects
{
    public const string MutexName = @"Local\MiniFaner.UI";
    public const string ShowEventName = @"Local\MiniFaner.Show";
    public const string DebugEventName = @"Local\MiniFaner.Debug";
    public const string DaclDescriptor = "D:(A;;GA;;;AU)";
    public const string MutexDescriptor = DaclDescriptor;
    public const string EventDescriptor = DaclDescriptor;
    public const string SaclDescriptor = "S:(ML;;NW;;;ME)";
    const uint DaclSecurityInformation = 0x00000004;
    const uint SaclSecurityInformation = 0x00000010;
    const uint DescriptorRevision = 1;
    const uint AccessSystemSecurity = 0x01000000;
    const uint WriteDac = 0x00040000;
    const uint ReadControl = 0x00020000;
    const uint TokenAdjustPrivileges = 0x0020;
    const uint TokenQuery = 0x0008;
    const uint PrivilegeEnabled = 0x00000002;
    const uint PrivilegeDisabled = 0;
    const string SecurityPrivilege = "SeSecurityPrivilege";
    const byte MandatoryLabelAceType = 0x11;
    const int ErrorNotAllAssigned = 1300;

    public static Mutex CreateMutex(out bool createdNew)
    {
        return CreateMutex(MutexName, out createdNew);
    }

    public static Mutex CreateMutex(string name, out bool createdNew)
    {
        Mutex mutex = new(true, name, out createdNew);
        ApplyDescriptor(mutex.SafeWaitHandle, MutexDescriptor);
        ApplyMandatoryLabel(name, false);
        return mutex;
    }

    public static EventWaitHandle CreateShowEvent(out bool createdNew)
    {
        return CreateShowEvent(ShowEventName, out createdNew);
    }

    public static EventWaitHandle CreateShowEvent(string name, out bool createdNew)
    {
        EventWaitHandle handle = new(false, EventResetMode.AutoReset, name, out createdNew);
        ApplyDescriptor(handle.SafeWaitHandle, EventDescriptor);
        ApplyMandatoryLabel(name, true);
        return handle;
    }

    public static EventWaitHandle CreateDebugEvent(out bool createdNew)
    {
        return CreateDebugEvent(DebugEventName, out createdNew);
    }

    public static EventWaitHandle CreateDebugEvent(string name, out bool createdNew)
    {
        EventWaitHandle handle = new(false, EventResetMode.AutoReset, name, out createdNew);
        ApplyDescriptor(handle.SafeWaitHandle, EventDescriptor);
        ApplyMandatoryLabel(name, true);
        return handle;
    }

    public static bool TrySignalDebugHint(string eventName)
    {
        try
        {
            using EventWaitHandle handle = EventWaitHandle.OpenExisting(eventName);
            handle.Set();
            return true;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static InstanceSignal TrySignalRunningInstance()
    {
        return TrySignalRunningInstance(MutexName, ShowEventName);
    }

    public static InstanceSignal TrySignalRunningInstance(string mutexName, string eventName)
    {
        Mutex mutex;
        try
        {
            mutex = Mutex.OpenExisting(mutexName);
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return InstanceSignal.NoInstance;
        }
        catch (UnauthorizedAccessException)
        {
            return InstanceSignal.Unreachable;
        }

        using (mutex)
        {
            try
            {
                using EventWaitHandle show = EventWaitHandle.OpenExisting(eventName);
                show.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                return InstanceSignal.Signaled;
            }
            catch (UnauthorizedAccessException)
            {
                return InstanceSignal.Unreachable;
            }
            catch (IOException)
            {
                return InstanceSignal.Signaled;
            }
        }

        return InstanceSignal.Signaled;
    }

    public static bool TryValidateSecurity(out string error)
    {
        if (!TryParseDescriptor(DaclDescriptor, out IntPtr daclDescriptor))
        {
            error = "dacl_parse_failed";
            return false;
        }

        try
        {
            if (!GetSecurityDescriptorDacl(daclDescriptor, out bool daclPresent, out _, out _) || !daclPresent)
            {
                error = "dacl_missing";
                return false;
            }
        }
        finally
        {
            LocalFree(daclDescriptor);
        }

        if (!TryParseDescriptor(SaclDescriptor, out IntPtr saclDescriptor))
        {
            error = "sacl_parse_failed";
            return false;
        }

        try
        {
            if (!GetSecurityDescriptorSacl(saclDescriptor, out bool saclPresent, out IntPtr sacl, out _) || !saclPresent || sacl == IntPtr.Zero)
            {
                error = "sacl_missing";
                return false;
            }

            if (!GetAce(sacl, 0, out IntPtr ace) || Marshal.ReadByte(ace) != MandatoryLabelAceType)
            {
                error = "mandatory_label_missing";
                return false;
            }
        }
        finally
        {
            LocalFree(saclDescriptor);
        }

        error = string.Empty;
        return true;
    }

    static void ApplyDescriptor(SafeWaitHandle handle, string descriptor)
    {
        if (!TryParseDescriptor(descriptor, out IntPtr securityDescriptor))
        {
            return;
        }

        try
        {
            SetKernelObjectSecurity(handle, DaclSecurityInformation, securityDescriptor);
        }
        finally
        {
            LocalFree(securityDescriptor);
        }
    }

    static void ApplyMandatoryLabel(string name, bool isEvent)
    {
        if (!TryParseDescriptor(SaclDescriptor, out IntPtr securityDescriptor))
        {
            return;
        }

        bool elevatedPrivilege = TrySetSecurityPrivilege(true);
        IntPtr handle = IntPtr.Zero;
        try
        {
            if (!elevatedPrivilege)
            {
                return;
            }

            handle = isEvent
                ? OpenEventW(AccessSystemSecurity | WriteDac | ReadControl, false, name)
                : OpenMutexW(AccessSystemSecurity | WriteDac | ReadControl, false, name);
            if (handle == IntPtr.Zero)
            {
                return;
            }

            SetKernelObjectSecurityRaw(handle, SaclSecurityInformation, securityDescriptor);
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                CloseHandle(handle);
            }

            if (elevatedPrivilege)
            {
                TrySetSecurityPrivilege(false);
            }

            LocalFree(securityDescriptor);
        }
    }

    static bool TrySetSecurityPrivilege(bool enable)
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out IntPtr token))
        {
            return false;
        }

        try
        {
            if (!LookupPrivilegeValueW(null, SecurityPrivilege, out Luid luid))
            {
                return false;
            }

            TokenPrivileges privileges = new()
            {
                PrivilegeCount = 1,
                LuidLowPart = luid.LowPart,
                LuidHighPart = luid.HighPart,
                Attributes = enable ? PrivilegeEnabled : PrivilegeDisabled,
            };

            if (!AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero))
            {
                return false;
            }

            int lastError = Marshal.GetLastWin32Error();
            return lastError != ErrorNotAllAssigned;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    static bool TryParseDescriptor(string descriptor, out IntPtr securityDescriptor)
    {
        return ConvertStringSecurityDescriptorToSecurityDescriptorW(descriptor, DescriptorRevision, out securityDescriptor, out _);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TokenPrivileges
    {
        public uint PrivilegeCount;
        public uint LuidLowPart;
        public int LuidHighPart;
        public uint Attributes;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string stringSecurityDescriptor, uint stringSdRevision, out IntPtr securityDescriptor, out uint securityDescriptorSize);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool SetKernelObjectSecurity(SafeWaitHandle handle, uint securityInformation, IntPtr securityDescriptor);

    [DllImport("advapi32.dll", SetLastError = true, EntryPoint = "SetKernelObjectSecurity")]
    static extern bool SetKernelObjectSecurityRaw(IntPtr handle, uint securityInformation, IntPtr securityDescriptor);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetSecurityDescriptorDacl(IntPtr securityDescriptor, out bool daclPresent, out IntPtr dacl, out bool daclDefaulted);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetSecurityDescriptorSacl(IntPtr securityDescriptor, out bool saclPresent, out IntPtr sacl, out bool saclDefaulted);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetAce(IntPtr acl, uint aceIndex, out IntPtr ace);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool LookupPrivilegeValueW(string? systemName, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, bool disableAllPrivileges, ref TokenPrivileges newState, uint bufferLength, IntPtr previousState, IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr OpenMutexW(uint desiredAccess, bool inheritHandle, string name);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr OpenEventW(uint desiredAccess, bool inheritHandle, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr LocalFree(IntPtr memory);
}
