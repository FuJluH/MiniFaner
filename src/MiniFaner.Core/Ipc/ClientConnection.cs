using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Logging;
using MiniFaner.Core.Native;

namespace MiniFaner.Core.Ipc;

public sealed class ClientConnection
{
    const int MaxLineBytes = 1024 * 1024;
    const int WriteTimeoutMs = 3000;
    static string InternalErrorMessage => L.T("внутренняя ошибка службы", "internal service error");
    static string AdminRequiredMessage => L.T("требуются права администратора", "administrator rights required");

    static readonly string[] AdminCommands = { "calibrate_start", "calibrate_cancel", "import_config", "shutdown" };

    readonly IpcServer _server;
    readonly FileStream _stream;
    readonly ILogSink _log;
    readonly object _writeLock = new();
    readonly StringBuilder _pending = new();
    Thread? _reader;
    Timer? _pushTimer;
    volatile bool _closed;
    int _closeGate;
    int _writeFailureLogged;
    int _pushInProgress;
    string _callerSid = string.Empty;
    bool _isAdministrator;
    bool _identityCaptured;

    internal ClientConnection(IpcServer server, FileStream stream, ILogSink log)
    {
        _server = server;
        _stream = stream;
        _log = log;
    }

    internal string CallerSid => _callerSid;

    internal bool IsAdministrator => _isAdministrator;

    internal void Start()
    {
        _reader = new Thread(ReadLoop)
        {
            IsBackground = true,
            Name = "minifaner-ipc-client",
        };
        _reader.Start();
    }

    void CaptureCallerIdentity()
    {
        try
        {
            if (!NativeMethods.ImpersonateNamedPipeClient(_stream.SafeFileHandle))
            {
                _log.Error("ipc: не удалось определить клиента, ошибка " + Marshal.GetLastWin32Error());
                return;
            }

            try
            {
                using WindowsIdentity? identity = WindowsIdentity.GetCurrent(true);
                if (identity == null)
                {
                    _isAdministrator = false;
                    return;
                }

                _callerSid = identity.User?.Value ?? string.Empty;
                WindowsPrincipal principal = new(identity);
                _isAdministrator = principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            finally
            {
                NativeMethods.RevertToSelf();
            }
        }
        catch (Exception ex)
        {
            _isAdministrator = false;
            _log.Exception("ipc: проверка прав клиента", ex);
        }
    }

    static bool IsAdminCommand(string cmd)
    {
        foreach (string admin in AdminCommands)
        {
            if (string.Equals(admin, cmd, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    void ReadLoop()
    {
        byte[] buffer = new byte[8192];
        try
        {
            while (!_closed)
            {
                int read = _stream.ReadAsync(buffer, 0, buffer.Length).GetAwaiter().GetResult();
                if (read <= 0)
                {
                    break;
                }

                if (!_identityCaptured)
                {
                    _identityCaptured = true;
                    CaptureCallerIdentity();
                }

                _pending.Append(Encoding.UTF8.GetString(buffer, 0, read));
                if (_pending.Length > MaxLineBytes)
                {
                    _log.Error("ipc: запрос слишком длинный, соединение закрыто");
                    break;
                }

                string? line;
                while ((line = TakeLine()) != null)
                {
                    if (_closed)
                    {
                        break;
                    }

                    try
                    {
                        HandleLine(line);
                    }
                    catch (Exception ex)
                    {
                        _log.Exception("ipc: обработка запроса клиента", ex);
                    }
                }
            }
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            _log.Exception("ipc: чтение от клиента", ex);
        }
        finally
        {
            Close();
        }
    }

    string? TakeLine()
    {
        for (int index = 0; index < _pending.Length; index++)
        {
            if (_pending[index] == '\n')
            {
                string line = _pending.ToString(0, index).TrimEnd('\r');
                _pending.Remove(0, index + 1);
                return line;
            }
        }

        return null;
    }

    void HandleLine(string line)
    {
        if (line.Length == 0)
        {
            return;
        }

        if (!IpcCodec.TryParseRequest(line, out IpcRequest? request, out string error) || request == null)
        {
            _log.Error("ipc: некорректный запрос клиента: " + error);
            Write(IpcCodec.Serialize(IpcResponse.Failure(0, IpcErrorCodes.BadParam, L.T("некорректный запрос", "invalid request"))));
            return;
        }

        if (!_isAdministrator && IsAdminCommand(request.Cmd))
        {
            _log.Info("ipc: команда " + request.Cmd + " отклонена, клиент " + (_callerSid.Length == 0 ? "неизвестен" : _callerSid));
            Write(IpcCodec.Serialize(IpcResponse.Failure(request.Id, IpcErrorCodes.Denied, AdminRequiredMessage)));
            return;
        }

        if (string.Equals(request.Cmd, "subscribe", StringComparison.OrdinalIgnoreCase))
        {
            HandleSubscribe(request);
            return;
        }

        Write(IpcCodec.Serialize(HandleRequest(request)));
    }

    void HandleSubscribe(IpcRequest request)
    {
        int interval = Math.Clamp(request.GetInt("intervalMs", 1000), 100, 60000);
        StartPush(interval);
        IpcResponse current = HandleRequest(new IpcRequest { Id = request.Id, Cmd = "get_state", Body = request.Body });
        Write(IpcCodec.Serialize(current));
        _log.Info("ipc: подписка на телеметрию с интервалом " + interval + " мс");
    }

    IpcResponse HandleRequest(IpcRequest request)
    {
        try
        {
            return _server.Handle(request);
        }
        catch (Exception ex)
        {
            _log.Exception("ipc: обработка команды " + request.Cmd, ex);
            return IpcResponse.Failure(request.Id, IpcErrorCodes.EcError, InternalErrorMessage);
        }
    }

    void StartPush(int intervalMs)
    {
        _pushTimer?.Dispose();
        _pushTimer = new Timer(_ => PushState(), null, intervalMs, intervalMs);
    }

    void PushState()
    {
        if (_closed)
        {
            return;
        }

        if (Interlocked.Exchange(ref _pushInProgress, 1) != 0)
        {
            return;
        }

        try
        {
            IpcResponse state = HandleRequest(new IpcRequest { Id = 0, Cmd = "get_state" });
            Write(IpcCodec.Serialize(state));
        }
        catch (Exception ex)
        {
            _log.Exception("ipc: отправка телеметрии", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _pushInProgress, 0);
        }
    }

    bool Write(string json)
    {
        byte[] payload = Encoding.UTF8.GetBytes(json + "\n");
        lock (_writeLock)
        {
            if (_closed)
            {
                return false;
            }

            try
            {
                Task write = _stream.WriteAsync(payload, 0, payload.Length);
                if (!write.Wait(WriteTimeoutMs))
                {
                    Observe(write);
                    FailWrite("запись не завершилась за " + WriteTimeoutMs + " мс");
                    return false;
                }

                Task flush = _stream.FlushAsync();
                if (!flush.Wait(WriteTimeoutMs))
                {
                    Observe(flush);
                    FailWrite("сброс не завершился за " + WriteTimeoutMs + " мс");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                FailWrite(ex.GetBaseException().Message);
                return false;
            }
        }
    }

    static void Observe(Task task)
    {
        _ = task.ContinueWith(
            static completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    void FailWrite(string reason)
    {
        if (Interlocked.Exchange(ref _writeFailureLogged, 1) == 0)
        {
            _log.Error("ipc: запись клиенту прервана, соединение закрыто: " + reason);
        }

        Close();
    }

    internal void Close()
    {
        if (Interlocked.Exchange(ref _closeGate, 1) != 0)
        {
            return;
        }

        _closed = true;
        Timer? timer = Interlocked.Exchange(ref _pushTimer, null);
        timer?.Dispose();
        try
        {
            _stream.Dispose();
        }
        catch
        {
        }

        _server.Remove(this);
    }
}
