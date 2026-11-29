using System.Text;
using Microsoft.Win32.SafeHandles;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Logging;
using MiniFaner.Core.Native;

namespace MiniFaner.Core.Transport;

public sealed class PawnIoTransport : IDisposable
{
    public const uint IoctlLoadBinary = 0xA1B22084u;
    public const uint IoctlExecuteFn = 0xA1B22104u;
    public const uint IoctlVersion = 0xA1B22184u;

    const string DevicePath = @"\\.\PawnIO";
    const string BusMutexName = @"Global\Access_ISABUS.HTP.Method";

    readonly byte[] _in = new byte[64];
    readonly byte[] _out = new byte[24];
    SafeFileHandle? _device;
    IntPtr _mutex;
    bool _busOwned;
    bool _busReleasePending;
    int _busOwnerThread;
    ulong _result0;

    public int LastError { get; private set; }
    public bool IsOpen => _device is { IsInvalid: false };
    public string Version { get; private set; } = "";
    public string LastErrorText { get; private set; } = "";
    public string MutexState { get; private set; } = "none";
    public bool LastLockTimedOut { get; private set; }
    public ILogSink? Log { get; set; }
    public bool BusReleasePending => _busReleasePending;
    public long BusReleaseFailures { get; private set; }
    public long BusReleaseDeferred { get; private set; }
    public long IoctlCount { get; private set; }
    public long ExecuteCount { get; private set; }

    public bool Open(string modulePath, out string error)
    {
        error = string.Empty;
        for (int attempt = 0; attempt < 40; attempt++)
        {
            SafeFileHandle handle = NativeMethods.CreateFileW(DevicePath, NativeMethods.GenericRead | NativeMethods.GenericWrite, NativeMethods.FileShareRead | NativeMethods.FileShareWrite, IntPtr.Zero, NativeMethods.OpenExisting, 0, IntPtr.Zero);
            if (handle is { IsInvalid: false })
            {
                _device = handle;
                break;
            }

            LastError = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            handle.Dispose();
            Thread.Sleep(250);
        }

        if (!IsOpen)
        {
            error = "pawnio_open_failed err=" + LastError;
            return false;
        }

        ReadVersion();

        byte[] module;
        try
        {
            module = File.ReadAllBytes(modulePath);
        }
        catch (Exception ex)
        {
            error = "module_read_failed " + modulePath + ": " + ex.Message;
            CloseDevice();
            return false;
        }

        if (module.Length == 0)
        {
            error = "module_empty " + modulePath;
            CloseDevice();
            return false;
        }

        uint returned;
        LastError = 0;
        bool loaded = NativeMethods.DeviceIoControl(_device!, IoctlLoadBinary, module, (uint)module.Length, null, 0, out returned, IntPtr.Zero);
        IoctlCount++;
        if (!loaded)
        {
            LastError = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            error = "module_load_failed err=" + LastError;
            CloseDevice();
            return false;
        }

        AcquireBusMutex();
        return true;
    }

    public bool TryGetVersion(out uint major, out uint minor, out uint patch)
    {
        major = 0;
        minor = 0;
        patch = 0;
        if (!IsOpen)
        {
            return false;
        }

        uint returned;
        bool ok = NativeMethods.DeviceIoControl(_device!, IoctlVersion, null, 0, _out, 24, out returned, IntPtr.Zero);
        IoctlCount++;
        if (!ok || returned < 12)
        {
            LastError = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            return false;
        }

        major = BitConverter.ToUInt32(_out, 0);
        minor = BitConverter.ToUInt32(_out, 4);
        patch = BitConverter.ToUInt32(_out, 8);
        return true;
    }

    void ReadVersion()
    {
        if (TryGetVersion(out uint major, out uint minor, out uint patch))
        {
            Version = major + "." + minor + "." + patch;
        }
    }

    void AcquireBusMutex()
    {
        uint access = NativeMethods.Synchronize | NativeMethods.MutexModify;
        _mutex = NativeMethods.OpenMutexW(access, false, BusMutexName);
        if (_mutex == IntPtr.Zero)
        {
            _mutex = NativeMethods.OpenMutexW(access, false, BusMutexName.Replace(@"Global\", string.Empty));
        }

        if (_mutex == IntPtr.Zero)
        {
            _mutex = NativeMethods.CreateMutexW(IntPtr.Zero, false, BusMutexName);
            MutexState = _mutex == IntPtr.Zero ? "create_failed" : "created";
            return;
        }

        MutexState = "opened";
    }

    static bool IsValidBufferSize(int bytes)
    {
        return bytes > 0 && bytes <= 4096 && bytes % 8 == 0;
    }

    public bool LockBus(int timeoutMs)
    {
        LastLockTimedOut = false;
        if (_mutex == IntPtr.Zero)
        {
            return false;
        }

        if (_busOwned)
        {
            return true;
        }

        uint wait = NativeMethods.WaitForSingleObject(_mutex, (uint)timeoutMs);
        if (wait != NativeMethods.WaitObject0 && wait != NativeMethods.WaitAbandoned)
        {
            LastLockTimedOut = wait == NativeMethods.WaitTimeout;
            return false;
        }

        _busOwnerThread = Environment.CurrentManagedThreadId;
        _busOwned = true;
        _busReleasePending = false;
        return true;
    }

    public void UnlockBus()
    {
        if (_mutex == IntPtr.Zero || !_busOwned)
        {
            return;
        }

        if (_busOwnerThread != Environment.CurrentManagedThreadId)
        {
            _busReleasePending = true;
            BusReleaseDeferred++;
            return;
        }

        ReleaseOwnedMutex();
    }

    public void PumpRelease()
    {
        if (!_busReleasePending || !_busOwned || _busOwnerThread != Environment.CurrentManagedThreadId)
        {
            return;
        }

        ReleaseOwnedMutex();
    }

    void ReleaseOwnedMutex()
    {
        _busReleasePending = false;
        _busOwned = false;
        if (NativeMethods.ReleaseMutex(_mutex))
        {
            return;
        }

        int code = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
        LastError = code;
        LastErrorText = "ReleaseMutex " + code;
        BusReleaseFailures++;
        ReportError(L.F("шина EC: ReleaseMutex не удался, код {0}", "EC bus: ReleaseMutex failed, code {0}", code));
    }

    void ReportError(string message)
    {
        if (Log != null)
        {
            Log.Error(message);
            return;
        }

        Console.Error.WriteLine(message);
    }

    bool Execute(string function, int argCount, ulong arg0, ulong arg1, int outCells)
    {
        if (!IsOpen)
        {
            LastError = 6;
            LastErrorText = "драйвер PawnIO не открыт";
            return false;
        }

        int inputBytes = 32 + argCount * 8;
        int outputBytes = outCells * 8;
        if (argCount < 0 || argCount > 2 || outCells < 0 || inputBytes > _in.Length || outputBytes > _out.Length || !IsValidBufferSize(inputBytes) || outputBytes != 0 && !IsValidBufferSize(outputBytes))
        {
            LastError = 87;
            LastErrorText = "некорректные размеры буфера обмена с драйвером: вход " + inputBytes + " байт, выход " + outputBytes + " байт";
            Console.Error.WriteLine(LastErrorText);
            return false;
        }

        LastErrorText = string.Empty;
        Array.Clear(_in, 0, 32);
        int nameLength = Math.Min(function.Length, 31);
        for (int i = 0; i < nameLength; i++)
        {
            _in[i] = (byte)function[i];
        }

        if (argCount > 0)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(_in.AsSpan(32, 8), arg0);
        }

        if (argCount > 1)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(_in.AsSpan(40, 8), arg1);
        }

        uint inputSize = (uint)inputBytes;
        uint outputSize = (uint)outputBytes;
        uint returned;
        bool ok = NativeMethods.DeviceIoControl(_device!, IoctlExecuteFn, _in, inputSize, outCells == 0 ? null : _out, outputSize, out returned, IntPtr.Zero);
        IoctlCount++;
        ExecuteCount++;
        if (!ok)
        {
            LastError = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            _result0 = 0;
            return false;
        }

        LastError = 0;
        _result0 = returned >= 8 ? BitConverter.ToUInt64(_out, 0) : 0UL;
        return true;
    }

    public bool SelectSlot(int slot) => Execute("ioctl_select_slot", 1, (ulong)slot, 0, 0);

    public int InB(int port)
    {
        if (!Execute("ioctl_pio_inb", 1, (ulong)port, 0, 1))
        {
            return -1;
        }

        return (int)(_result0 & 0xFFu);
    }

    public bool OutB(int port, int value)
    {
        return Execute("ioctl_pio_outb", 2, (ulong)port, (ulong)(byte)value, 0);
    }

    void CloseDevice()
    {
        if (_device != null)
        {
            _device.Dispose();
            _device = null;
        }
    }

    public void Dispose()
    {
        PumpRelease();
        if (_mutex != IntPtr.Zero)
        {
            NativeMethods.CloseHandle(_mutex);
            _mutex = IntPtr.Zero;
        }

        CloseDevice();
    }
}
