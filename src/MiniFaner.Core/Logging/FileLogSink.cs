using System.Collections.Concurrent;
using System.Text;

namespace MiniFaner.Core.Logging;

public sealed class FileLogSink : ILogSink, IDisposable
{
    readonly string _path;
    readonly long _maxBytes;
    readonly int _maxFiles;
    readonly ConcurrentQueue<string> _queue = new();
    readonly AutoResetEvent _signal = new(false);
    readonly Thread _thread;
    readonly object _stateLock = new();
    volatile bool _disposed;
    StreamWriter? _writer;
    long _written;

    public FileLogSink(string path, long maxBytes = 2 * 1024 * 1024, int maxFiles = 3)
    {
        _path = path;
        _maxBytes = maxBytes;
        _maxFiles = maxFiles;
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "minifaner-log",
        };
        _thread.Start();
    }

    public LogLevel Level { get; set; } = LogLevel.Info;

    public bool IsEnabled(LogLevel level)
    {
        return Level != LogLevel.Off && level <= Level;
    }

    public void Write(LogLevel level, string message)
    {
        if (_disposed || !IsEnabled(level))
        {
            return;
        }

        string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + Tag(level) + "] " + message;
        _queue.Enqueue(line);
        if (_queue.Count >= 64)
        {
            _signal.Set();
        }
    }

    public void Flush()
    {
        _signal.Set();
        for (int i = 0; i < 50 && !_queue.IsEmpty; i++)
        {
            Thread.Sleep(10);
        }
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
            _signal.WaitOne(200);
            Drain();
        }

        Drain();
    }

    void Drain()
    {
        if (_queue.IsEmpty)
        {
            return;
        }

        StringBuilder builder = new();
        while (_queue.TryDequeue(out string? line))
        {
            builder.AppendLine(line);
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
        bool stopped;
        try
        {
            stopped = _thread.Join(2000);
        }
        catch
        {
            stopped = false;
        }

        lock (_stateLock)
        {
            _writer?.Dispose();
            _writer = null;
        }

        if (stopped)
        {
            _signal.Dispose();
        }
    }
}
