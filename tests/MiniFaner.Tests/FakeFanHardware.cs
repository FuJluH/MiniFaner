using MiniFaner.Core.Hardware;

namespace MiniFaner.Tests;

public sealed class FakeFanHardware : IFanHardware, IPairedRegisters
{
    readonly object _sync = new();
    readonly Dictionary<int, int> _registers = new();
    readonly List<(int Address, int Value)> _writes = new();

    public FakeFanHardware()
    {
        _registers[0x0470] = 50;
        _registers[0x0070] = 49;
        _registers[0x1801] = 200;
        _registers[0x1805] = 73;
        _registers[0x1807] = 0;
    }

    public bool IsOpen { get; set; } = true;

    public Func<int, int>? DutyMetric { get; set; }

    public Func<int, bool>? WriteFailure { get; set; }

    public int Temp
    {
        get => ReadRegister(0x0470);
        set => Set(0x0470, value);
    }

    public int LastDuty
    {
        get
        {
            lock (_sync)
            {
                return _registers.TryGetValue(0x1805, out int value) ? value : -1;
            }
        }
    }

    public List<(int Address, int Value)> Writes
    {
        get
        {
            lock (_sync)
            {
                return new List<(int Address, int Value)>(_writes);
            }
        }
    }

    public void Set(int address, int value)
    {
        lock (_sync)
        {
            _registers[address] = value;
        }
    }

    public int ReadRegister(int address)
    {
        lock (_sync)
        {
            if (!IsOpen)
            {
                return -1;
            }

            if (address == 0x0298 || address == 0x0299)
            {
                int duty = _registers.TryGetValue(0x1805, out int current) ? current : 73;
                int metric = DutyMetric != null ? DutyMetric(duty) : 2000;
                return address == 0x0298 ? (metric >> 8) & 0xFF : metric & 0xFF;
            }

            return _registers.TryGetValue(address, out int value) ? value : 0;
        }
    }

    public bool WriteRegister(int address, int value)
    {
        lock (_sync)
        {
            if (!IsOpen)
            {
                return false;
            }

            if (WriteFailure != null && WriteFailure(address))
            {
                return false;
            }

            _writes.Add((address, value));
            if (address == 0x1807)
            {
                return true;
            }

            _registers[address] = value;
            return true;
        }
    }

    public bool WriteRegisters(int firstAddress, int firstValue, int secondAddress, int secondValue)
    {
        lock (_sync)
        {
            if (!IsOpen)
            {
                return false;
            }

            if (WriteFailure != null && (WriteFailure(firstAddress) || WriteFailure(secondAddress)))
            {
                return false;
            }

            _writes.Add((firstAddress, firstValue));
            _registers[firstAddress] = firstValue;
            _writes.Add((secondAddress, secondValue));
            _registers[secondAddress] = secondValue;
            return true;
        }
    }
}
