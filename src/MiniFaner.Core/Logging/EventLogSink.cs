using System.Runtime.InteropServices;
using MiniFaner.Core.Native;

namespace MiniFaner.Core.Logging;

public sealed class EventLogSink : ILogSink, IDisposable
{
    public const string SourceName = "MiniFaner";

    const ushort EventError = 1;
    const ushort EventWarning = 2;
    const ushort EventInformation = 4;

    readonly object _sync = new();
    readonly IntPtr _handle;
    readonly bool _available;
    bool _disposed;

    public EventLogSink()
    {
        try
        {
            _handle = NativeMethods.RegisterEventSourceW(null, SourceName);
            _available = _handle != IntPtr.Zero;
        }
        catch
        {
            _available = false;
        }
    }

    public LogLevel Level { get; set; } = LogLevel.Info;

    public bool IsAvailable => _available;

    public bool IsEnabled(LogLevel level)
    {
        return _available && Level != LogLevel.Off && level <= Level;
    }

    public void Write(LogLevel level, string message)
    {
        if (!IsEnabled(level))
        {
            return;
        }

        ushort type = level == LogLevel.Error ? EventError : EventInformation;
        Report(level == LogLevel.Error ? 3 : level == LogLevel.Debug ? 1 : 2, type, message);
    }

    void Report(int eventId, ushort type, string message)
    {
        lock (_sync)
        {
            if (_disposed || _handle == IntPtr.Zero)
            {
                return;
            }

            try
            {
                string[] strings = { message };
                NativeMethods.ReportEventW(_handle, type, 0, (uint)eventId, IntPtr.Zero, 1, 0, strings, IntPtr.Zero);
            }
            catch
            {
            }
        }
    }

    public void Flush()
    {
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_handle != IntPtr.Zero)
            {
                try
                {
                    NativeMethods.DeregisterEventSource(_handle);
                }
                catch
                {
                }
            }
        }
    }
}
