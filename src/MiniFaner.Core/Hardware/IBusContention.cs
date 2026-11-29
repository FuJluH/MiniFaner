namespace MiniFaner.Core.Hardware;

public interface IBusContention
{
    bool LastReadBusTimeout { get; }
    bool LastWriteBusTimeout { get; }
}
