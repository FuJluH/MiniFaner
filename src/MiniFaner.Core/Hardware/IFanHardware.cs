namespace MiniFaner.Core.Hardware;

public interface IFanHardware
{
    bool IsOpen { get; }
    int ReadRegister(int address);
    bool WriteRegister(int address, int value);
}
