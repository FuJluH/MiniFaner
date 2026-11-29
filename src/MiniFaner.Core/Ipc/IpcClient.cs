using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using MiniFaner.Core.Config;
using MiniFaner.Core.Engine;

namespace MiniFaner.Core.Ipc;

public sealed class IpcClient : IDisposable
{
    const int WriteTimeoutMs = 3000;

    readonly ConcurrentDictionary<long, TaskCompletionSource<IpcResponse>> _pending = new();
    readonly object _writeLock = new();
    readonly object _connectLock = new();
    readonly string _pipeName;
    NamedPipeClientStream? _pipe;
    Thread? _reader;
    long _nextId;
    long _epoch;
    volatile bool _closed;
    volatile FanState _state = FanState.Empty;

    public IpcClient(string? pipeName = null)
    {
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? AppPaths.PipeName : pipeName;
    }

    public event Action<FanState>? StateReceived;
    public event Action? Disconnected;

    public FanState LastState => _state;

    public bool IsConnected
    {
        get
        {
            NamedPipeClientStream? pipe = _pipe;
            return pipe != null && pipe.IsConnected && !_closed;
        }
    }

    public bool Connect(int timeoutMs, out string error)
    {
        error = string.Empty;
        Close();
        NamedPipeClientStream? candidate = null;
        try
        {
            candidate = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            candidate.Connect(timeoutMs);
            if (!PipeServerIdentity.IsTrusted(candidate.SafePipeHandle, out string ownerError))
            {
                error = ownerError;
                return false;
            }

            NamedPipeClientStream pipe = candidate;
            candidate = null;
            long epoch = Interlocked.Increment(ref _epoch);
            Thread reader = new Thread(() => ReadLoop(pipe, epoch))
            {
                IsBackground = true,
                Name = "minifaner-ipc-reader",
            };
            lock (_connectLock)
            {
                _closed = false;
                _pipe = pipe;
                _reader = reader;
            }

            reader.Start();
            return true;
        }
        catch (Exception ex)
        {
            error = ex is TimeoutException ? "служба не отвечает" : ex.Message;
            Close();
            return false;
        }
        finally
        {
            candidate?.Dispose();
        }
    }

    void ReadLoop(NamedPipeClientStream pipe, long epoch)
    {
        byte[] buffer = new byte[8192];
        StringBuilder pending = new();
        try
        {
            while (!_closed && IsCurrent(epoch))
            {
                int read = pipe.ReadAsync(buffer, 0, buffer.Length).GetAwaiter().GetResult();
                if (read <= 0)
                {
                    break;
                }

                pending.Append(Encoding.UTF8.GetString(buffer, 0, read));
                string? line;
                while ((line = TakeLine(pending)) != null)
                {
                    if (_closed || !IsCurrent(epoch))
                    {
                        break;
                    }

                    if (line.Length > 0)
                    {
                        Dispatch(line);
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
        catch (Exception)
        {
        }
        finally
        {
            OnReaderExit(pipe, epoch);
        }
    }

    bool IsCurrent(long epoch)
    {
        return Interlocked.Read(ref _epoch) == epoch;
    }

    void OnReaderExit(NamedPipeClientStream pipe, long epoch)
    {
        long claim = 0;
        lock (_connectLock)
        {
            if (IsCurrent(epoch))
            {
                _closed = true;
                if (ReferenceEquals(_pipe, pipe))
                {
                    _pipe = null;
                }

                if (ReferenceEquals(_reader, Thread.CurrentThread))
                {
                    _reader = null;
                }

                claim = Interlocked.Increment(ref _epoch);
            }
        }

        if (claim == 0)
        {
            return;
        }

        CancelPending();
        try
        {
            pipe.Dispose();
        }
        catch
        {
        }

        if (Interlocked.Read(ref _epoch) != claim)
        {
            return;
        }

        try
        {
            Disconnected?.Invoke();
        }
        catch
        {
        }
    }

    void CancelPending()
    {
        foreach (KeyValuePair<long, TaskCompletionSource<IpcResponse>> entry in _pending)
        {
            entry.Value.TrySetCanceled();
        }

        _pending.Clear();
    }

    static string? TakeLine(StringBuilder builder)
    {
        for (int index = 0; index < builder.Length; index++)
        {
            if (builder[index] == '\n')
            {
                string line = builder.ToString(0, index).TrimEnd('\r');
                builder.Remove(0, index + 1);
                return line;
            }
        }

        return null;
    }

    void Dispatch(string line)
    {
        IpcResponse? response;
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            response = ParseResponse(document.RootElement);
        }
        catch (JsonException)
        {
            return;
        }

        if (response == null)
        {
            return;
        }

        if (response.State != null)
        {
            _state = response.State;
            try
            {
                StateReceived?.Invoke(response.State);
            }
            catch
            {
            }
        }

        if (response.Id != 0 && _pending.TryRemove(response.Id, out TaskCompletionSource<IpcResponse>? tcs))
        {
            tcs.TrySetResult(response);
        }
    }

    static IpcResponse? ParseResponse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        long id = 0;
        if (root.TryGetProperty("id", out JsonElement idValue) && idValue.ValueKind == JsonValueKind.Number)
        {
            idValue.TryGetInt64(out id);
        }

        bool ok = root.TryGetProperty("ok", out JsonElement okValue) && okValue.ValueKind == JsonValueKind.True;
        string? code = null;
        string? message = null;
        if (root.TryGetProperty("error", out JsonElement errorValue) && errorValue.ValueKind == JsonValueKind.Object)
        {
            code = ReadText(errorValue, "code");
            message = ReadText(errorValue, "message");
        }

        FanState? state = null;
        if (root.TryGetProperty("state", out JsonElement stateValue))
        {
            state = IpcCodec.ParseState(stateValue);
        }

        List<EngineProfile>? profiles = null;
        if (root.TryGetProperty("profiles", out JsonElement profilesValue) && profilesValue.ValueKind == JsonValueKind.Array)
        {
            profiles = JsonSerializer.Deserialize<List<EngineProfile>>(profilesValue.GetRawText(), ConfigStore.JsonOptions);
        }

        AppConfig? config = null;
        if (root.TryGetProperty("config", out JsonElement configValue) && configValue.ValueKind == JsonValueKind.Object)
        {
            config = JsonSerializer.Deserialize<AppConfig>(configValue.GetRawText(), ConfigStore.JsonOptions);
        }

        CalibrationStatus? calibration = null;
        if (root.TryGetProperty("calibration", out JsonElement calibrationValue) && calibrationValue.ValueKind == JsonValueKind.Object)
        {
            calibration = IpcCodec.ParseCalibration(calibrationValue);
        }

        return new IpcResponse
        {
            Id = id,
            Ok = ok,
            ErrorCode = code,
            ErrorMessage = message,
            State = state,
            Profiles = profiles,
            Config = config,
            Calibration = calibration,
            Message = ReadText(root, "message"),
        };
    }

    static string? ReadText(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    public IpcResponse? Send(string cmd, Action<Utf8JsonWriter>? body = null, int timeoutMs = 5000)
    {
        NamedPipeClientStream? pipe = _pipe;
        if (pipe == null || _closed)
        {
            return null;
        }

        long id = Interlocked.Increment(ref _nextId);
        TaskCompletionSource<IpcResponse> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        byte[] payload;
        try
        {
            using MemoryStream stream = new();
            using (Utf8JsonWriter writer = new(stream))
            {
                writer.WriteStartObject();
                writer.WriteNumber("id", id);
                writer.WriteString("cmd", cmd);
                body?.Invoke(writer);
                writer.WriteEndObject();
            }

            payload = stream.ToArray();
            payload = payload.Concat(new byte[] { 10 }).ToArray();
        }
        catch (Exception)
        {
            _pending.TryRemove(id, out _);
            return null;
        }

        if (!WritePayload(pipe, payload))
        {
            _pending.TryRemove(id, out _);
            Close();
            return null;
        }

        try
        {
            if (!tcs.Task.Wait(timeoutMs))
            {
                _pending.TryRemove(id, out _);
                tcs.TrySetCanceled();
                return null;
            }

            return tcs.Task.Result;
        }
        catch (AggregateException)
        {
            _pending.TryRemove(id, out _);
            return null;
        }
    }

    bool WritePayload(NamedPipeClientStream pipe, byte[] payload)
    {
        bool timedOut = false;
        try
        {
            lock (_writeLock)
            {
                if (_closed || !ReferenceEquals(_pipe, pipe))
                {
                    return false;
                }

                Task write = pipe.WriteAsync(payload, 0, payload.Length);
                if (!write.Wait(WriteTimeoutMs))
                {
                    Observe(write);
                    timedOut = true;
                }
                else
                {
                    Task flush = pipe.FlushAsync();
                    if (!flush.Wait(WriteTimeoutMs))
                    {
                        Observe(flush);
                        timedOut = true;
                    }
                }
            }
        }
        catch (Exception)
        {
            return false;
        }

        return !timedOut;
    }

    static void Observe(Task task)
    {
        _ = task.ContinueWith(
            static completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    public IpcResponse? GetState(int timeoutMs = 3000)
    {
        return Send("get_state", null, timeoutMs);
    }

    public IpcResponse? ListProfiles(int timeoutMs = 5000)
    {
        return Send("list_profiles", null, timeoutMs);
    }

    public IpcResponse? SetProfile(string name, int timeoutMs = 5000)
    {
        return Send("set_profile", writer => writer.WriteString("name", name), timeoutMs);
    }

    public IpcResponse? SetMode(FanMode mode, int duty = -1, int timeoutMs = 5000)
    {
        return Send("set_mode", writer =>
        {
            writer.WriteString("mode", FanModes.ToJson(mode));
            if (duty > 0)
            {
                writer.WriteNumber("duty", duty);
            }
        }, timeoutMs);
    }

    public IpcResponse? SetManualDuty(int duty, int timeoutMs = 5000)
    {
        return Send("set_manual_duty", writer => writer.WriteNumber("duty", duty), timeoutMs);
    }

    public IpcResponse? SaveProfile(EngineProfile profile, int timeoutMs = 5000)
    {
        return Send("save_profile", writer =>
        {
            writer.WritePropertyName("profile");
            JsonSerializer.Serialize(writer, profile, ConfigStore.JsonOptions);
        }, timeoutMs);
    }

    public IpcResponse? DeleteProfile(string name, int timeoutMs = 5000)
    {
        return Send("delete_profile", writer => writer.WriteString("name", name), timeoutMs);
    }

    public IpcResponse? ExportConfig(int timeoutMs = 5000)
    {
        return Send("export_config", null, timeoutMs);
    }

    public IpcResponse? ImportConfig(AppConfig config, int timeoutMs = 5000)
    {
        return Send("import_config", writer =>
        {
            writer.WritePropertyName("config");
            JsonSerializer.Serialize(writer, config, ConfigStore.JsonOptions);
        }, timeoutMs);
    }

    public IpcResponse? SaveSettings(AppConfig config, int timeoutMs = 5000)
    {
        return Send("save_settings", writer =>
        {
            writer.WritePropertyName("config");
            JsonSerializer.Serialize(writer, config, ConfigStore.JsonOptions);
        }, timeoutMs);
    }

    public IpcResponse? ExportDiagnostics(int timeoutMs = 10000)
    {
        return Send("export_diagnostics", null, timeoutMs);
    }

    public IpcResponse? Subscribe(int intervalMs, int timeoutMs = 5000)
    {
        return Send("subscribe", writer => writer.WriteNumber("intervalMs", intervalMs), timeoutMs);
    }

    public IpcResponse? Shutdown(int timeoutMs = 5000)
    {
        return Send("shutdown", null, timeoutMs);
    }

    public void Close()
    {
        NamedPipeClientStream? pipe;
        Thread? reader;
        lock (_connectLock)
        {
            _closed = true;
            Interlocked.Increment(ref _epoch);
            pipe = _pipe;
            _pipe = null;
            reader = _reader;
            _reader = null;
        }

        CancelPending();
        try
        {
            pipe?.Dispose();
        }
        catch
        {
        }

        if (reader != null && !ReferenceEquals(reader, Thread.CurrentThread) && reader.IsAlive)
        {
            reader.Join(250);
        }
    }

    public void Dispose()
    {
        Close();
    }
}

public static class PipeServerIdentity
{
    const string ServiceKeyPath = @"SYSTEM\CurrentControlSet\Services\MiniFanerSvc";
    const string ImagePathValueName = "ImagePath";
    const uint ProcessQueryLimitedInformation = 0x1000;
    const int ErrorInsufficientBuffer = 122;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "QueryFullProcessImageNameW")]
    static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref uint size);

    public static bool IsTrusted(SafePipeHandle? pipe, out string error)
    {
        error = string.Empty;
        if (pipe == null || pipe.IsInvalid)
        {
            error = "named pipe handle is not available";
            return false;
        }

        if (!GetNamedPipeServerProcessId(pipe, out uint processId))
        {
            error = "named pipe server process id is unavailable, error " + Marshal.GetLastWin32Error();
            return false;
        }

        if (processId == (uint)Environment.ProcessId)
        {
            return true;
        }

        string? imagePath = TryGetImagePath(processId, out int imageError);
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            error = "named pipe server image path is unavailable, error " + imageError;
            return false;
        }

        if (IsTrustedImagePath(imagePath, Environment.ProcessPath, TryGetServiceImagePath()))
        {
            return true;
        }

        error = "named pipe is owned by an untrusted process: " + imagePath + " (PID " + processId + ")";
        return false;
    }

    internal static bool IsTrustedImagePath(string? imagePath, string? appImagePath, string? serviceImagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return false;
        }

        return PathMatches(imagePath, appImagePath) || PathMatches(imagePath, serviceImagePath);
    }

    internal static string? NormalizeServiceImagePath(string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return null;
        }

        string value = imagePath.Trim();
        string candidate;
        if (value[0] == '"')
        {
            int close = value.IndexOf('"', 1);
            if (close <= 1)
            {
                return null;
            }

            candidate = value.Substring(1, close - 1);
        }
        else
        {
            int extension = value.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (extension >= 0)
            {
                candidate = value.Substring(0, extension + 4);
            }
            else if (value.IndexOf(' ') >= 0 || value.IndexOf('\t') >= 0)
            {
                return null;
            }
            else
            {
                candidate = value;
            }
        }

        return NormalizeFullPath(candidate);
    }

    internal static bool PathMatches(string? actual, string? expected)
    {
        string? left = NormalizeFullPath(actual);
        string? right = NormalizeFullPath(expected);
        return left != null && right != null && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    static string? TryGetServiceImagePath()
    {
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using RegistryKey? key = baseKey.OpenSubKey(ServiceKeyPath, false);
            if (key == null)
            {
                return null;
            }

            return NormalizeServiceImagePath(key.GetValue(ImagePathValueName) as string);
        }
        catch (Exception)
        {
            return null;
        }
    }

    static string? TryGetImagePath(uint processId, out int error)
    {
        error = 0;
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
        {
            error = Marshal.GetLastWin32Error();
            return null;
        }

        try
        {
            int capacity = 1024;
            while (capacity <= 65536)
            {
                StringBuilder name = new(capacity);
                uint size = (uint)capacity;
                if (QueryFullProcessImageNameW(handle, 0, name, ref size))
                {
                    error = 0;
                    return name.ToString(0, (int)size);
                }

                error = Marshal.GetLastWin32Error();
                if (error != ErrorInsufficientBuffer)
                {
                    return null;
                }

                capacity *= 4;
            }

            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    static string? NormalizeFullPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string value = path.Trim();
        if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
        {
            value = value.Substring(1, value.Length - 2).Trim();
        }

        value = Environment.ExpandEnvironmentVariables(value);
        if (value.StartsWith(@"\\?\", StringComparison.Ordinal) || value.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            value = value.Substring(4);
        }

        if (!Path.IsPathFullyQualified(value))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(value);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
