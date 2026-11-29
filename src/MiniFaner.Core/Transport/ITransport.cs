namespace MiniFaner.Core.Transport;

public interface ITransport
{
    bool Open(string modulePath, out string error);
    int Read(int address);
    bool Write(int address, int value);
    void Close();
}
