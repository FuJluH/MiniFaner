using MiniFaner.Core.Hardware;

namespace MiniFaner.Core.Transport;

public sealed class PawnTransport : ITransport, IDisposable
{
    readonly EcController _controller = new();
    bool _open;

    public EcController Controller => _controller;

    public int ChipId => _controller.ChipId;

    public string Version => _controller.Version;

    public bool IsOpen => _open && _controller.IsOpen;

    public bool Open(string modulePath, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(modulePath))
        {
            error = "module_path_empty";
            return false;
        }

        if (!File.Exists(modulePath))
        {
            error = "module_missing " + modulePath;
            return false;
        }

        if (!_controller.Open(modulePath, out error))
        {
            return false;
        }

        if (!_controller.EnterConfig(out error))
        {
            _controller.Dispose();
            return false;
        }

        _open = true;
        return true;
    }

    public int Read(int address)
    {
        return _controller.ReadRegister(address);
    }

    public bool Write(int address, int value)
    {
        return _controller.WriteRegister(address, value);
    }

    public void Close()
    {
        if (!_open)
        {
            return;
        }

        _open = false;
        _controller.ExitConfig();
    }

    public void Dispose()
    {
        Close();
        _controller.Dispose();
    }
}
