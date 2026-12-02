using System.Collections.Concurrent;
using System.Text;
using MiniFaner.Core.Localization;

namespace MiniFaner.Core.Logging;

public sealed class FileLogSink : ILogSink, IDisposable
{
    const int MaxQueuedLines = 20000;
    readonly string _path;
    readonly long _maxBytes;
    readonly int _maxFiles;
    readonly ConcurrentQueue<string> _queue = new();
    readonly AutoResetEvent _signal = new(false);
    readonly Thread _thread;
    readonly object _stateLock = new();
    readonly bool _writerStarted;
    volatile bool _disposed;
    StreamWriter? _writer;
    long _written;
    long _dropped;

    public FileLogSink(string path, long maxBytes = 2 * 1024 * 1024, int maxFiles = 3)
        : this(path, maxBytes, maxFiles, true)
    {
    }

    internal FileLogSink(string path, long maxBytes, int maxFiles, bool startWriter)
    {
        _path = path;
        _maxBytes = maxBytes;
        _maxFiles = maxFiles;
        _writerStarted = startWriter;
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "minifaner-log",
        };
        if (startWriter)
        {
            _thread.Start();
        }
    }

    public LogLevel Level { get; set; } = LogLevel.Info;

    public bool IsEnabled(LogLevel level)
    {
        return Level != LogLevel.Off && level <= Level;
    }

    internal int QueuedLines => _queue.Count;

    internal long DroppedLines => Interlocked.Read(ref _dropped);

    public void Write(LogLevel level, string message)
    {
        if (_disposed || !IsEnabled(level))
        {
            return;
        }

        if (_queue.Count >= MaxQueuedLines)
        {
            Interlocked.Increment(ref _dropped);
            return;
        }

        _queue.Enqueue(Format(level, message));
        _signal.Set();
    }

    public void Flush()
    {
        _signal.Set();
        for (int i = 0; i < 50 && !_queue.IsEmpty; i++)
        {
            Thread.Sleep(10);
        }
    }

    static string Format(LogLevel level, string message)
    {
        return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + Tag(level) + "] " + message;
    }

    static string Tag(LogLevel level)
    {
        switch (level)
        {
            case LogLevel.Error:
                return "ERR";
            case LogLevel.Debug:
                return "DBG";
            default:
                return "INF";
        }
    }

    void Loop()
    {
        while (!_disposed)
        {
            _signal.WaitOne();
            Drain();
        }

        Drain();
    }

    void Drain()
    {
        if (_queue.IsEmpty && Interlocked.Read(ref _dropped) == 0)
        {
            return;
        }

        StringBuilder builder = new();
        while (_queue.TryDequeue(out string? line))
        {
            builder.AppendLine(line);
        }

        long dropped = Interlocked.Exchange(ref _dropped, 0);
        if (dropped > 0)
        {
            builder.AppendLine(Format(LogLevel.Error, L.F("очередь журнала переполнена: пропущено строк {0}", "log queue overflow: {0} lines dropped", dropped)));
        }

        lock (_stateLock)
        {
            try
            {
                EnsureWriter();
                if (_writer == null)
                {
                    return;
                }

                string text = builder.ToString();
                _writer.Write(text);
                _writer.Flush();
                _written += text.Length;
                if (_written >= _maxBytes)
                {
                    Rotate();
                }
            }
            catch
            {
                _writer = null;
            }
        }
    }

    void EnsureWriter()
    {
        if (_writer != null)
        {
            return;
        }

        string? directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        FileStream stream = new(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _written = stream.Length;
        _writer = new StreamWriter(stream, new UTF8Encoding(false));
    }

    void Rotate()
    {
        try
        {
            _writer?.Dispose();
            _writer = null;
            for (int index = _maxFiles - 1; index >= 1; index--)
            {
                string source = _path + "." + index;
                string target = _path + "." + (index + 1);
                if (index == _maxFiles - 1)
                {
                    if (File.Exists(source))
                    {
                        File.Delete(source);
                    }
                }
                else if (File.Exists(source))
                {
                    File.Move(source, target, true);
                }
            }

            if (File.Exists(_path))
            {
                File.Move(_path, _path + ".1", true);
            }

            EnsureWriter();
        }
        catch
        {
            _writer = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _signal.Set();
        bool stopped = true;
        if (_writerStarted)
        {
            try
            {
                stopped = _thread.Join(2000);
            }
            catch
            {
                stopped = false;
            }
        }

        lock (_stateLock)
        {
            try
            {
                long dropped = Interlocked.Exchange(ref _dropped, 0);
                if (dropped > 0)
                {
                    EnsureWriter();
                    if (_writer != null)
                    {
                        _writer.WriteLine(Format(LogLevel.Error, L.F("очередь журнала переполнена: пропущено строк {0}", "log queue overflow: {0} lines dropped", dropped)));
                        _writer.Flush();
                    }
                }
            }
            catch
            {
                _writer = null;
            }

            _writer?.Dispose();
            _writer = null;
        }

        if (stopped)
        {
            _signal.Dispose();
        }
    }
}
