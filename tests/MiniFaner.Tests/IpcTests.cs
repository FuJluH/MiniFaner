using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using MiniFaner.Core.Engine;
using MiniFaner.Core.Ipc;
using MiniFaner.Core.Logging;

namespace MiniFaner.Tests;

public sealed class IpcTests
{
    static FanState SampleState()
    {
        return new FanState
        {
            Ready = true,
            Supported = true,
            ModelId = "am02",
            ModelName = "FIREBAT AM02",
            Temp = 55,
            Rpm = 1234,
            Duty = 100,
            Mode = FanMode.Manual,
            Profile = "Тихий",
            Source = "program",
            Guard = false,
            UptimeSec = 12,
        };
    }

    [Fact]
    public void RequestParsingValidatesCommand()
    {
        Assert.True(IpcCodec.TryParseRequest("{\"id\":5,\"cmd\":\"set_mode\",\"mode\":\"auto\"}", out IpcRequest? request, out string error), error);
        Assert.NotNull(request);
        Assert.Equal(5, request!.Id);
        Assert.Equal("set_mode", request.Cmd);
        Assert.Equal("auto", request.GetString("mode"));

        Assert.False(IpcCodec.TryParseRequest("[]", out _, out string notObject));
        Assert.Equal("object_expected", notObject);

        Assert.False(IpcCodec.TryParseRequest("{\"id\":1}", out _, out string noCommand));
        Assert.Equal("cmd_required", noCommand);

        Assert.False(IpcCodec.TryParseRequest("", out _, out string empty));
        Assert.Equal("empty", empty);
    }

    [Fact]
    public void StateSerializesAndParsesBack()
    {
        FanState state = SampleState();
        string json = IpcCodec.Serialize(IpcResponse.Success(9, state));
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        Assert.Equal(9, root.GetProperty("id").GetInt64());
        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.Equal(55, root.GetProperty("state").GetProperty("temp").GetInt32());

        FanState parsed = IpcCodec.ParseState(root.GetProperty("state"));
        Assert.Equal("am02", parsed.ModelId);
        Assert.Equal(55, parsed.Temp);
        Assert.Equal(1234, parsed.Rpm);
        Assert.Equal(100, parsed.Duty);
        Assert.Equal(FanMode.Manual, parsed.Mode);
        Assert.Equal("Тихий", parsed.Profile);
        Assert.Equal("program", parsed.Source);
    }

    [Fact]
    public void CalibrationBlockRoundTrips()
    {
        CalibrationStatus status = new()
        {
            Running = true,
            Stage = "sweep",
            Message = "шаг 3",
            Duty = 60,
            Temp = 47,
            Step = 3,
            Total = 12,
            Percent = 30,
        };

        string json = IpcCodec.Serialize(new IpcResponse { Id = 2, Calibration = status });
        using JsonDocument document = JsonDocument.Parse(json);
        CalibrationStatus parsed = IpcCodec.ParseCalibration(document.RootElement.GetProperty("calibration"));
        Assert.True(parsed.Running);
        Assert.Equal("sweep", parsed.Stage);
        Assert.Equal(60, parsed.Duty);
        Assert.Equal(30, parsed.Percent);
    }

    [Fact]
    public void FailureCarriesErrorCode()
    {
        string json = IpcCodec.Serialize(IpcResponse.Failure(4, IpcErrorCodes.BadParam, "плохой параметр"));
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        Assert.False(root.GetProperty("ok").GetBoolean());
        Assert.Equal("bad_param", root.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("плохой параметр", root.GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public void PipeServerAnswersGetState()
    {
        string pipeName = "minifaner-test-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N");
        IpcServer server = new(pipeName, request =>
        {
            if (request.Cmd == "get_state")
            {
                return IpcResponse.Success(request.Id, SampleState());
            }

            return IpcResponse.Failure(request.Id, IpcErrorCodes.BadParam, "unknown");
        }, NullLog.Instance);

        try
        {
            Assert.True(server.Start(out string startError), startError);
            Assert.True(WaitUntil(() => server.ClientCount == 0));
            Thread.Sleep(100);

            using NamedPipeClientStream pipe = new(".", pipeName, PipeDirection.InOut, PipeOptions.None);
            pipe.Connect(3000);
            StreamWriter writer = new(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            using StreamReader reader = new(pipe, new UTF8Encoding(false));
            writer.WriteLine("{\"id\":7,\"cmd\":\"get_state\"}");

            string? line = reader.ReadLine();
            Assert.NotNull(line);
            using JsonDocument document = JsonDocument.Parse(line!);
            JsonElement root = document.RootElement;
            Assert.Equal(7, root.GetProperty("id").GetInt64());
            Assert.True(root.GetProperty("ok").GetBoolean());
            Assert.Equal(55, root.GetProperty("state").GetProperty("temp").GetInt32());
            Assert.True(WaitUntil(() => server.ClientCount == 1));

            writer.WriteLine("{\"id\":8,\"cmd\":\"nope\"}");
            string? failure = reader.ReadLine();
            Assert.NotNull(failure);
            using JsonDocument failed = JsonDocument.Parse(failure!);
            Assert.False(failed.RootElement.GetProperty("ok").GetBoolean());
        }
        finally
        {
            server.Dispose();
        }
    }


    [Fact]
    public void ClientReceivesPushesWhileConnectionIsReading()
    {
        string pipeName = "minifaner-test-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N");
        using IpcServer server = new(pipeName, request => IpcResponse.Success(request.Id, SampleState()), NullLog.Instance);
        Assert.True(server.Start(out string startError), startError);
        Assert.True(WaitUntil(() => server.ClientCount == 0));
        Thread.Sleep(100);

        using IpcClient client = new(pipeName);
        Assert.True(client.Connect(3000, out string connectError), connectError);
        int pushes = 0;
        ManualResetEventSlim received = new(false);
        client.StateReceived += state =>
        {
            Interlocked.Increment(ref pushes);
            received.Set();
        };

        IpcResponse? subscribe = client.Subscribe(100);
        Assert.NotNull(subscribe);
        Assert.True(received.Wait(3000));
        Assert.True(WaitUntil(() => Volatile.Read(ref pushes) >= 3, 4000), "телеметрия не приходит повторно");

        IpcResponse? state = client.GetState(2000);
        Assert.NotNull(state);
        Assert.True(state!.Ok);
        Assert.Equal(55, state.State!.Temp);
        client.Dispose();
        server.Dispose();
    }

    [Fact]
    public async Task ConcurrentSendsCompleteWhileReaderRuns()
    {
        string pipeName = "minifaner-test-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N");
        using IpcServer server = new(pipeName, request =>
        {
            Thread.Sleep(40);
            return IpcResponse.Success(request.Id, SampleState());
        }, NullLog.Instance);
        Assert.True(server.Start(out string startError), startError);
        Assert.True(WaitUntil(() => server.ClientCount == 0));
        Thread.Sleep(100);

        using IpcClient client = new(pipeName);
        Assert.True(client.Connect(3000, out string connectError), connectError);

        Task<IpcResponse?> first = Task.Run(() => client.GetState(3000));
        Task<IpcResponse?> second = Task.Run(() => client.ListProfiles(3000));
        IpcResponse?[] results = await Task.WhenAll(first, second);
        Assert.All(results, response => Assert.NotNull(response));
        client.Dispose();
        server.Dispose();
    }

    [Fact]
    public async Task ClientSendTimesOutWhenPeerStopsReading()
    {
        string pipeName = "minifaner-test-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N");
        using NamedPipeServerStream server = new(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096);
        Task connection = Task.Run(() => server.WaitForConnection());
        using IpcClient client = new(pipeName);
        Assert.True(client.Connect(3000, out string connectError), connectError);
        await connection.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(connection.IsCompletedSuccessfully);

        string blob = new string('x', 1024 * 1024);
        Stopwatch watch = Stopwatch.StartNew();
        IpcResponse? response = client.Send("set_profile", writer => writer.WriteString("name", blob), 2000);
        watch.Stop();

        Assert.Null(response);
        Assert.False(client.IsConnected);
        Assert.True(watch.ElapsedMilliseconds < 15000, "запись не должна блокироваться навсегда");

        Stopwatch recovery = Stopwatch.StartNew();
        Assert.Null(client.Send("get_state", null, 500));
        recovery.Stop();
        Assert.True(recovery.ElapsedMilliseconds < 2000, "блокировка записи не должна удерживаться");
    }

    [Fact]
    public async Task CurrentProcessPipeServerIsTrusted()
    {
        string pipeName = "minifaner-identity-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N");
        using NamedPipeServerStream server = new(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096);
        Task connection = Task.Run(() => server.WaitForConnection());
        using NamedPipeClientStream client = new(".", pipeName, PipeDirection.InOut, PipeOptions.None);
        client.Connect(3000);
        await connection.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.True(PipeServerIdentity.IsTrusted(client.SafePipeHandle, out string error), error);
        Assert.Equal(string.Empty, error);
    }

    [Fact]
    public void UntrustedServerImagePathIsRejected()
    {
        string appPath = @"C:\Apps\MiniFaner\MiniFaner.exe";
        string servicePath = @"C:\Program Files\MiniFaner\MiniFanerSvc.exe";
        string squatterPath = @"C:\Users\Public\MiniFanerSvc.exe";

        Assert.False(PipeServerIdentity.IsTrustedImagePath(squatterPath, appPath, servicePath));
        Assert.False(PipeServerIdentity.IsTrustedImagePath(@"C:\Apps\MiniFaner\MiniFanerSvc.exe", appPath, servicePath));
        Assert.False(PipeServerIdentity.IsTrustedImagePath(null, appPath, servicePath));
        Assert.False(PipeServerIdentity.IsTrustedImagePath("   ", appPath, servicePath));
    }

    [Fact]
    public void InstalledServiceImagePathMismatchIsRejected()
    {
        string appPath = @"C:\Apps\MiniFaner\MiniFaner.exe";
        string installed = @"C:\Program Files\MiniFaner\MiniFanerSvc.exe";
        string squatter = @"C:\Users\Public\MiniFanerSvc.exe";

        Assert.True(PipeServerIdentity.IsTrustedImagePath(installed, appPath, installed));
        Assert.True(PipeServerIdentity.IsTrustedImagePath(installed.ToUpperInvariant(), appPath, installed));
        Assert.False(PipeServerIdentity.IsTrustedImagePath(squatter, appPath, installed));
        Assert.False(PipeServerIdentity.IsTrustedImagePath(installed, appPath, null));
        Assert.False(PipeServerIdentity.IsTrustedImagePath(installed, appPath, squatter));
    }

    [Fact]
    public void TrustedServerImagePathMatchesKnownExecutables()
    {
        string appPath = @"C:\Apps\MiniFaner\MiniFaner.exe";
        string servicePath = @"C:\Program Files\MiniFaner\MiniFanerSvc.exe";

        Assert.True(PipeServerIdentity.IsTrustedImagePath(servicePath, appPath, servicePath));
        Assert.True(PipeServerIdentity.IsTrustedImagePath(appPath, appPath, servicePath));
        Assert.False(PipeServerIdentity.IsTrustedImagePath(servicePath, appPath, null));
        Assert.False(PipeServerIdentity.IsTrustedImagePath(appPath, null, servicePath));
    }

    [Fact]
    public void ServiceImagePathNormalizesQuotesAndArguments()
    {
        Assert.Equal(@"C:\Program Files\MiniFaner\MiniFanerSvc.exe", PipeServerIdentity.NormalizeServiceImagePath("\"C:\\Program Files\\MiniFaner\\MiniFanerSvc.exe\" -k"));
        Assert.Equal(@"C:\Program Files\MiniFaner\MiniFanerSvc.exe", PipeServerIdentity.NormalizeServiceImagePath("C:\\Program Files\\MiniFaner\\MiniFanerSvc.exe --service"));
        Assert.Equal(@"C:\MiniFaner\MiniFanerSvc.exe", PipeServerIdentity.NormalizeServiceImagePath("C:\\MiniFaner\\MiniFanerSvc.exe"));
        Assert.Equal(@"C:\MiniFaner\MiniFanerSvc.exe", PipeServerIdentity.NormalizeServiceImagePath(@"\??\C:\MiniFaner\MiniFanerSvc.exe"));
        Assert.Equal(@"C:\MiniFaner\MiniFanerSvc.exe", PipeServerIdentity.NormalizeServiceImagePath("\"C:\\MiniFaner\\..\\MiniFaner\\MiniFanerSvc.exe\""));
        Assert.Null(PipeServerIdentity.NormalizeServiceImagePath(null));
        Assert.Null(PipeServerIdentity.NormalizeServiceImagePath(""));
        Assert.Null(PipeServerIdentity.NormalizeServiceImagePath("\"C:\\MiniFaner\\MiniFanerSvc.exe"));
        Assert.Null(PipeServerIdentity.NormalizeServiceImagePath("MiniFanerSvc.exe"));
        Assert.Null(PipeServerIdentity.NormalizeServiceImagePath(@"C:\Program Files\MiniFanerSvc"));
    }

    [Fact]
    public void PathMatchesRequiresSameFullPath()
    {
        string installed = @"C:\Program Files\MiniFaner\MiniFanerSvc.exe";

        Assert.True(PipeServerIdentity.PathMatches(@"c:\program files\minifaner\minifanersvc.EXE", installed));
        Assert.True(PipeServerIdentity.PathMatches(@"C:\Program Files\MiniFaner\..\MiniFaner\MiniFanerSvc.exe", installed));
        Assert.True(PipeServerIdentity.PathMatches("\"" + installed + "\"", installed));
        Assert.False(PipeServerIdentity.PathMatches(@"C:\Users\Public\MiniFanerSvc.exe", installed));
        Assert.False(PipeServerIdentity.PathMatches(installed, null));
        Assert.False(PipeServerIdentity.PathMatches(null, installed));
        Assert.False(PipeServerIdentity.PathMatches("MiniFanerSvc.exe", installed));
    }

    static bool WaitUntil(Func<bool> predicate, int timeoutMs = 3000)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            if (predicate())
            {
                return true;
            }

            Thread.Sleep(20);
        }

        return predicate();
    }
}
