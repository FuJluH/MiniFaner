using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using MiniFaner.Core.Logging;
using MiniFaner.Core.Native;

namespace MiniFaner.Core.Ipc;

public sealed class IpcServer : IDisposable
{
    public const int MaxClients = 8;
    const int BusyRetryMs = 1000;

    readonly string _pipeName;
    readonly Func<IpcRequest, IpcResponse> _handler;
    readonly ILogSink _log;
    readonly List<ClientConnection> _clients = new();
    readonly object _clientsLock = new();
    SafeFileHandle? _firstInstance;
    Thread? _acceptThread;
    volatile bool _stopping;
    bool _disposed;
    long _capacityLogTicks;

    public IpcServer(string pipeName, Func<IpcRequest, IpcResponse> handler, ILogSink log)
    {
        _pipeName = pipeName;
        _handler = handler;
        _log = log;
    }

    public event Action? ClientsChanged;

    public int ClientCount
    {
        get
        {
            lock (_clientsLock)
            {
                return _clients.Count;
            }
        }
    }

    internal IpcResponse Handle(IpcRequest request)
    {
        return _handler(request);
    }

    public bool Start(out string error)
    {
        error = string.Empty;
        if (_acceptThread != null)
        {
            error = "already_started";
            return false;
        }

        _stopping = false;
        SafeFileHandle first = PipeFactory.Create(_pipeName, PipeFactory.DefaultSddl, MaxClients, out string pipeError, out _, true);
        if (first.IsInvalid)
        {
            error = string.IsNullOrEmpty(pipeError) ? "create_pipe_failed" : pipeError;
            first.Dispose();
            _log.Error("ipc: первый экземпляр канала не создан: " + error);
            return false;
        }

        Interlocked.Exchange(ref _firstInstance, first);
        Thread acceptThread = new Thread(AcceptLoop)
        {
            IsBackground = true,
            Name = "minifaner-ipc-accept",
        };
        _acceptThread = acceptThread;
        try
        {
            acceptThread.Start();
        }
        catch (Exception ex)
        {
            _acceptThread = null;
            Interlocked.Exchange(ref _firstInstance, null);
            first.Dispose();
            error = "accept_thread_failed";
            _log.Exception("ipc: поток приёма не запущен", ex);
            return false;
        }

        _log.Info(@"ipc: сервер запущен на \\.\pipe\" + _pipeName);
        return true;
    }

    void AcceptLoop()
    {
        SafeFileHandle? handle = Interlocked.Exchange(ref _firstInstance, null);
        try
        {
            while (!_stopping)
            {
                if (handle == null)
                {
                    string pipeError;
                    handle = PipeFactory.Create(_pipeName, PipeFactory.DefaultSddl, MaxClients, out pipeError, out int createError);
                    if (handle.IsInvalid)
                    {
                        handle.Dispose();
                        handle = null;
                        if ((uint)createError == NativeMethods.ErrorPipeBusy)
                        {
                            LogCapacityReached();
                            Thread.Sleep(BusyRetryMs);
                            continue;
                        }

                        _log.Error("ipc: " + pipeError);
                        Thread.Sleep(500);
                        continue;
                    }
                }

                int connectError;
                bool connected = Accept(handle, out connectError);
                if (!connected)
                {
                    handle.Dispose();
                    handle = null;
                    if (_stopping)
                    {
                        break;
                    }

                    _log.Error("ipc: подключение не удалось, ошибка " + connectError);
                    Thread.Sleep(200);
                    continue;
                }

                if (_stopping)
                {
                    handle.Dispose();
                    handle = null;
                    break;
                }

                FileStream stream;
                try
                {
                    stream = new FileStream(handle, FileAccess.ReadWrite, 0, true);
                    handle = null;
                }
                catch (Exception ex)
                {
                    handle?.Dispose();
                    handle = null;
                    _log.Error("ipc: поток клиента не создан: " + ex.Message);
                    continue;
                }

                ClientConnection connection = new(this, stream, _log);
                lock (_clientsLock)
                {
                    _clients.Add(connection);
                }

                try
                {
                    connection.Start();
                    _log.Info("ipc: клиент подключён, всего " + ClientCount);
                    RaiseClientsChanged();
                }
                catch (Exception ex)
                {
                    _log.Exception("ipc: клиент не запущен", ex);
                    connection.Close();
                }
            }
        }
        catch (Exception ex)
        {
            if (!_stopping)
            {
                _log.Exception("ipc: цикл приёма остановлен", ex);
            }
        }
        finally
        {
            handle?.Dispose();
        }
    }

    bool Accept(SafeFileHandle handle, out int error)
    {
        error = 0;
        IntPtr eventHandle = NativeMethods.CreateEventW(IntPtr.Zero, true, false, IntPtr.Zero);
        if (eventHandle == IntPtr.Zero)
        {
            error = Marshal.GetLastWin32Error();
            return false;
        }

        NativeMethods.NativeOverlapped overlapped = new() { Event = eventHandle };
        try
        {
            if (NativeMethods.ConnectNamedPipe(handle, ref overlapped))
            {
                return true;
            }

            error = Marshal.GetLastWin32Error();
            if ((uint)error == NativeMethods.ErrorPipeConnected)
            {
                error = 0;
                return true;
            }

            if ((uint)error != NativeMethods.ErrorIoPending)
            {
                return false;
            }

            while (true)
            {
                uint wait = NativeMethods.WaitForSingleObject(eventHandle, 250);
                if (wait == NativeMethods.WaitObject0)
                {
                    break;
                }

                if (wait != NativeMethods.WaitTimeout)
                {
                    error = (int)wait;
                    return false;
                }

                if (_stopping)
                {
                    error = 995;
                    return false;
                }
            }

            if (!NativeMethods.GetOverlappedResult(handle, ref overlapped, out _, false))
            {
                error = Marshal.GetLastWin32Error();
                return false;
            }

            error = 0;
            return true;
        }
        finally
        {
            NativeMethods.CloseHandle(eventHandle);
        }
    }

    void LogCapacityReached()
    {
        long now = Environment.TickCount64;
        long previous = Interlocked.Read(ref _capacityLogTicks);
        if (now - previous < 1000)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _capacityLogTicks, now, previous) != previous)
        {
            return;
        }

        _log.Info("ipc: все " + MaxClients + " экземпляров канала заняты, ожидание свободного");
    }

    void RaiseClientsChanged()
    {
        Action? handler = ClientsChanged;
        if (handler == null)
        {
            return;
        }

        foreach (Action callback in handler.GetInvocationList())
        {
            try
            {
                callback();
            }
            catch (Exception ex)
            {
                _log.Exception("ipc: обработчик изменения клиентов", ex);
            }
        }
    }

    internal void Remove(ClientConnection connection)
    {
        lock (_clientsLock)
        {
            _clients.Remove(connection);
        }

        _log.Info("ipc: клиент отключён, осталось " + ClientCount);
        RaiseClientsChanged();
    }

    public void Stop()
    {
        if (_stopping)
        {
            return;
        }

        _stopping = true;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using NamedPipeClientStream dummy = new(".", _pipeName, PipeDirection.InOut);
                dummy.Connect(150);
            }
            catch
            {
            }

            Thread.Sleep(50);
        }

        Thread? acceptThread = _acceptThread;
        if (acceptThread != null && acceptThread != Thread.CurrentThread)
        {
            try
            {
                acceptThread.Join(1500);
            }
            catch (ThreadStateException)
            {
            }
        }

        _acceptThread = null;
        SafeFileHandle? orphan = Interlocked.Exchange(ref _firstInstance, null);
        orphan?.Dispose();
        List<ClientConnection> snapshot;
        lock (_clientsLock)
        {
            snapshot = new List<ClientConnection>(_clients);
            _clients.Clear();
        }

        foreach (ClientConnection connection in snapshot)
        {
            connection.Close();
        }

        _log.Info("ipc: сервер остановлен");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }
}
