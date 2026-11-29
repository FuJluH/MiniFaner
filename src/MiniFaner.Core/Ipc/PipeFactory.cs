using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using MiniFaner.Core.Native;

namespace MiniFaner.Core.Ipc;

public static class PipeFactory
{
    public const string DefaultSddl = "D:(A;;FA;;;SY)(A;;FA;;;BA)(A;;GR;;;AU)(A;;GW;;;AU)";

    const uint FileFlagFirstPipeInstance = 0x00080000u;

    public static SafeFileHandle Create(string pipeName, string sddl, uint maxInstances, out string error, out int errorCode, bool firstInstance = false)
    {
        error = string.Empty;
        errorCode = 0;
        IntPtr descriptor = IntPtr.Zero;
        IntPtr attributes = IntPtr.Zero;
        try
        {
            if (!NativeMethods.ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, NativeMethods.SddlRevision1, out descriptor, out _))
            {
                errorCode = Marshal.GetLastWin32Error();
                error = "sddl_failed err=" + errorCode;
                return new SafeFileHandle(IntPtr.Zero, true);
            }

            NativeMethods.SecurityAttributes security = new()
            {
                Length = Marshal.SizeOf<NativeMethods.SecurityAttributes>(),
                SecurityDescriptor = descriptor,
                InheritHandle = 0,
            };
            attributes = Marshal.AllocHGlobal(security.Length);
            Marshal.StructureToPtr(security, attributes, false);
            uint openMode = NativeMethods.PipeAccessDuplex | NativeMethods.FileFlagOverlapped;
            if (firstInstance)
            {
                openMode |= FileFlagFirstPipeInstance;
            }

            SafeFileHandle handle = NativeMethods.CreateNamedPipeW(
                @"\\.\pipe\" + pipeName,
                openMode,
                NativeMethods.PipeTypeByte | NativeMethods.PipeReadmodeByte | NativeMethods.PipeWait | NativeMethods.PipeRejectRemoteClients,
                maxInstances,
                65536,
                65536,
                0,
                attributes);
            if (handle.IsInvalid)
            {
                errorCode = Marshal.GetLastWin32Error();
                error = "create_pipe_failed err=" + errorCode;
            }

            return handle;
        }
        finally
        {
            if (attributes != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(attributes);
            }

            if (descriptor != IntPtr.Zero)
            {
                NativeMethods.LocalFree(descriptor);
            }
        }
    }
}
