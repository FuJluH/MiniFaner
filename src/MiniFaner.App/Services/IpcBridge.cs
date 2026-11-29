using System.Windows.Threading;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Ipc;

namespace MiniFaner.App.Services;

public sealed class IpcBridge : IDisposable
{
    public const int StartupGraceMs = 10000;
    const int FirstAttemptMs = 100;
    const int GraceRetryMs = 400;
    const int RetryMs = 2500;
    readonly IpcClient _client = new();
    readonly Timer _pump;
    readonly long _startedAt = Environment.TickCount64;
    int _connecting;
    int _disposed;
    bool _wasConnected;
    bool _everConnected;

    public event Action? Connected;
    public event Action? Disconnected;
    public event Action<FanState>? StateChanged;

    public IpcBridge()
    {
        _client.StateReceived += state => StateChanged?.Invoke(state);
        _client.Disconnected += HandleDisconnected;
        _pump = new Timer(_ => Pump(), null, FirstAttemptMs, Timeout.Infinite);
    }

    public bool IsConnected => _client.IsConnected;

    void Pump()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (!IsConnected && Interlocked.CompareExchange(ref _connecting, 1, 0) == 0)
        {
            try
            {
                if (_client.Connect(350, out _))
                {
                    _wasConnected = true;
                    _everConnected = true;
                    Connected?.Invoke();
                }
                else if (_wasConnected)
                {
                    _wasConnected = false;
                    Disconnected?.Invoke();
                }
            }
            catch
            {
            }
            finally
            {
                Interlocked.Exchange(ref _connecting, 0);
            }
        }

        ScheduleNext();
    }

    void ScheduleNext()
    {
        try
        {
            _pump.Change(IsConnected ? RetryMs : StartupRetryDelay(), Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    int StartupRetryDelay()
    {
        bool grace = !_everConnected && Environment.TickCount64 - _startedAt < StartupGraceMs;
        return grace ? GraceRetryMs : RetryMs;
    }

    void HandleDisconnected()
    {
        _wasConnected = false;
        _client.Close();
        Disconnected?.Invoke();
    }

    public Task<IpcResponse?> CallAsync(Func<IpcClient, IpcResponse?> action)
    {
        return Task.Run(() =>
        {
            try
            {
                return IsConnected ? action(_client) : null;
            }
            catch
            {
                return null;
            }
        });
    }

    public Task<IpcResponse?> GetStateAsync()
    {
        return CallAsync(client => client.GetState(2000));
    }

    public Task<IpcResponse?> ListProfilesAsync()
    {
        return CallAsync(client => client.ListProfiles());
    }

    public Task<IpcResponse?> GetModelAsync()
    {
        return CallAsync(client => client.Send("get_model"));
    }

    public Task<IpcResponse?> ExportDiagnosticsAsync()
    {
        return CallAsync(client => client.ExportDiagnostics());
    }

    public Task<IpcResponse?> SubscribeAsync(int intervalMs)
    {
        return CallAsync(client => client.Subscribe(intervalMs));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _pump.Dispose();
        _client.Dispose();
    }
}
