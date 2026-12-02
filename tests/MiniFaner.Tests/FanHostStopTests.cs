using MiniFaner.Core.Hosting;
using MiniFaner.Core.Logging;

namespace MiniFaner.Tests;

public sealed class FanHostStopTests
{
    [Fact]
    public void StopAndDisposeOnAnUnstartedHostCanBeRepeated()
    {
        FanHost host = new(new SilentLog());
        host.Stop();
        host.Stop();
        host.Dispose();
        Assert.False(host.IsStarted);
    }

    sealed class SilentLog : ILogSink
    {
        public LogLevel Level { get; set; } = LogLevel.Off;

        public bool IsEnabled(LogLevel level)
        {
            return false;
        }

        public void Write(LogLevel level, string message)
        {
        }

        public void Flush()
        {
        }
    }
}
