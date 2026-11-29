using System.Diagnostics;

namespace MiniFaner.Core.Native;

public sealed class SmfTimer : IDisposable
{
    readonly IntPtr _handle;
    readonly bool _available;
    long _next;
    long _intervalTicks;
    long _missedDeadlines;

    public SmfTimer()
    {
        _handle = NativeMethods.CreateWaitableTimerExW(IntPtr.Zero, null, NativeMethods.CreateWaitableTimerHighResolution, NativeMethods.TimerAllAccess);
        _available = _handle != IntPtr.Zero;
        _next = Stopwatch.GetTimestamp();
    }

    public bool HighResolution => _available;

    public long MissedDeadlines => Interlocked.Read(ref _missedDeadlines);

    public void Reset(int intervalMs)
    {
        _intervalTicks = Math.Max(1L, (long)intervalMs * Stopwatch.Frequency / 1000L);
        _next = Stopwatch.GetTimestamp();
    }

    public void Wait(int intervalMs, CancellationToken token)
    {
        long interval = Math.Max(1L, (long)intervalMs * Stopwatch.Frequency / 1000L);
        if (interval != _intervalTicks)
        {
            _intervalTicks = interval;
            _next = Stopwatch.GetTimestamp();
        }

        _next += interval;
        long now = Stopwatch.GetTimestamp();
        if (_next < now - interval)
        {
            Interlocked.Increment(ref _missedDeadlines);
            _next = now;
        }

        long remainingTicks = _next - now;
        if (remainingTicks <= 0)
        {
            return;
        }

        long due100ns = remainingTicks * 10_000_000L / Stopwatch.Frequency;
        if (due100ns < 1)
        {
            due100ns = 1;
        }

        if (_available)
        {
            long due = -due100ns;
            if (NativeMethods.SetWaitableTimer(_handle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
            {
                NativeMethods.WaitForSingleObject(_handle, (uint)(due100ns / 10_000L + 20L));
                return;
            }
        }

        int sleepMs = (int)(due100ns / 10_000L);
        if (sleepMs > 0)
        {
            token.WaitHandle.WaitOne(sleepMs);
        }
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            NativeMethods.CancelWaitableTimer(_handle);
            NativeMethods.CloseHandle(_handle);
        }
    }
}
