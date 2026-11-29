namespace MiniFaner.Core.Hardware;

public interface IPairedRegisters
{
    bool WriteRegisters(int firstAddress, int firstValue, int secondAddress, int secondValue);
}
