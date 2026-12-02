using System.Diagnostics;
using System.Text;
using MiniFaner.Core.Logging;

namespace MiniFaner.Tests;

public sealed class LogSinkTests
{
    [Fact]
    public void WrittenLineReachesTheFileWithoutAPollTick()
    {
        string directory = Path.Combine(Path.GetTempPath(), "minifaner-tests", Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "service.log");
        try
        {
            using FileLogSink sink = new(path);
            sink.Write(LogLevel.Info, "signal-wait-probe");
            Stopwatch watch = Stopwatch.StartNew();
            string text = string.Empty;
            while (watch.ElapsedMilliseconds < 150)
            {
                if (File.Exists(path))
                {
                    text = ReadText(path);
                    if (text.Contains("signal-wait-probe", StringComparison.Ordinal))
                    {
                        break;
                    }
                }

                Thread.Sleep(5);
            }

            Assert.Contains("signal-wait-probe", text, StringComparison.Ordinal);
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [Fact]
    public void ManyLinesAreWrittenWithoutWaitingForAPollTick()
    {
        string directory = Path.Combine(Path.GetTempPath(), "minifaner-tests", Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "service.log");
        try
        {
            using (FileLogSink sink = new(path))
            {
                for (int index = 0; index < 5; index++)
                {
                    sink.Write(LogLevel.Info, "line-" + index);
                    Thread.Sleep(10);
                }
            }

            string text = ReadText(path);
            for (int index = 0; index < 5; index++)
            {
                Assert.Contains("line-" + index, text, StringComparison.Ordinal);
            }
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [Fact]
    public void QueueStopsAtTheCapAndCountsDroppedLines()
    {
        string directory = Path.Combine(Path.GetTempPath(), "minifaner-tests", Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "service.log");
        try
        {
            using FileLogSink sink = new(path, 2 * 1024 * 1024, 3, false);
            for (int index = 0; index < 20250; index++)
            {
                sink.Write(LogLevel.Info, "burst-" + index);
            }

            Assert.Equal(20000, sink.QueuedLines);
            Assert.Equal(250L, sink.DroppedLines);
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [Fact]
    public void LinesBelowTheCapReachTheFileWithoutBeingReportedAsDropped()
    {
        string directory = Path.Combine(Path.GetTempPath(), "minifaner-tests", Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "service.log");
        try
        {
            using (FileLogSink sink = new(path))
            {
                for (int index = 0; index < 100; index++)
                {
                    sink.Write(LogLevel.Info, "below-cap-" + index);
                }

                sink.Flush();
                Assert.Equal(0L, sink.DroppedLines);
            }

            string text = ReadText(path);
            Assert.Contains("below-cap-0", text, StringComparison.Ordinal);
            Assert.Contains("below-cap-99", text, StringComparison.Ordinal);
            Assert.DoesNotContain("очередь журнала переполнена", text, StringComparison.Ordinal);
        }
        finally
        {
            Cleanup(directory);
        }
    }

    static string ReadText(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    static void Cleanup(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
        catch
        {
        }
    }
}
