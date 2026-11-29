using System.Diagnostics;
using MiniFaner.Core.Hardware;

namespace MiniFaner.Core.Transport;

public sealed class FakeEc : ITransport, IFanHardware, IPairedRegisters, IDisposable
{
    public const int TempAddress = 0x0470;
    public const int DutyAddress = 0x1805;
    public const int CapAddress = 0x1801;
    public const int ShadowAddress = 0x1807;
    public const int RpmHighAddress = 0x0298;
    public const int RpmLowAddress = 0x0299;
    public const int HoldMs = 1000;
    public const int DefaultFirmwareRewriteMs = 1017;
    public const int DefaultTemp = 50;
    public const int TachFallback = 375;

    static readonly int[][] TachTable =
    {
        new[] { 20, 887 },
        new[] { 40, 1670 },
        new[] { 60, 2276 },
        new[] { 80, 2778 },
        new[] { 100, 3223 },
        new[] { 120, 3623 },
        new[] { 140, 4007 },
        new[] { 160, 4329 },
        new[] { 180, 4617 },
        new[] { 200, 475 },
        new[] { 220, 433 },
        new[] { 255, 375 },
    };

    readonly object _sync = new();
    readonly Dictionary<int, int> _registers = new();
    readonly List<(int Address, int Value)> _writes = new();
    readonly Stopwatch _sinceWrite = Stopwatch.StartNew();
    int _writeCount;
    int _readCount;
    int _lastWrittenDuty = -1;
    int _dutyRegister = DutyAddress;
    volatile bool _failWrites;

    public FakeEc()
    {
        _registers[TempAddress] = DefaultTemp;
        _registers[DutyAddress] = FirmwareDuty;
        _registers[CapAddress] = 200;
        _registers[ShadowAddress] = 0;
    }

    public bool IsOpen { get; set; } = true;

    public int FirmwareRewriteMs { get; set; } = DefaultFirmwareRewriteMs;

    public bool FailWrites
    {
        get => _failWrites;
        set => _failWrites = value;
    }

    public bool FailReads { get; set; }

    public bool HasTachometer { get; set; } = true;

    public int RpmOverride { get; set; } = -1;

    public int DutyRegister
    {
        get
        {
            lock (_sync)
            {
                return _dutyRegister;
            }
        }
        set
        {
            lock (_sync)
            {
                _dutyRegister = value;
                _registers[value] = FirmwareDuty;
            }
        }
    }

    public int FirmwareDuty { get; set; } = FirmwareDutyValue;

    public const int FirmwareDutyValue = 73;

    public int Temp
    {
        get => Read(TempAddress);
        set => Set(TempAddress, value);
    }

    public IReadOnlyList<(int Address, int Value)> Writes
    {
        get
        {
            lock (_sync)
            {
                return new List<(int Address, int Value)>(_writes);
            }
        }
    }

    public int WriteCount
    {
        get
        {
            lock (_sync)
            {
                return _writeCount;
            }
        }
    }

    public int LastWrittenDuty
    {
        get
        {
            lock (_sync)
            {
                return _lastWrittenDuty;
            }
        }
    }

    public int ReadCount
    {
        get
        {
            lock (_sync)
            {
                return _readCount;
            }
        }
    }

    public long SinceLastWriteMs => _sinceWrite.ElapsedMilliseconds;

    public static int RpmFor(int duty)
    {
        if (duty < 0)
        {
            return 0;
        }

        if (duty < TachTable[0][0])
        {
            return TachTable[0][1];
        }

        for (int index = 1; index < TachTable.Length; index++)
        {
            int highDuty = TachTable[index][0];
            if (duty == highDuty)
            {
                return TachTable[index][1];
            }

            if (duty < highDuty)
            {
                int lowDuty = TachTable[index - 1][0];
                if (lowDuty >= 180)
                {
                    return TachFallback;
                }

                int lowRpm = TachTable[index - 1][1];
                int highRpm = TachTable[index][1];
                double rpm = lowRpm + (double)(duty - lowDuty) * (highRpm - lowRpm) / (highDuty - lowDuty);
                return (int)Math.Round(rpm, MidpointRounding.AwayFromZero);
            }
        }

        return TachFallback;
    }

    public void Set(int address, int value)
    {
        lock (_sync)
        {
            _registers[address] = value;
        }
    }

    public bool Open(string modulePath, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(modulePath))
        {
            error = "module_path_empty";
            return false;
        }

        IsOpen = true;
        return true;
    }

    public int Read(int address)
    {
        lock (_sync)
        {
            _readCount++;
            if (!IsOpen || FailReads)
            {
                return -1;
            }

            if (address == _dutyRegister)
            {
                return LiveDuty();
            }

            if (address == RpmHighAddress)
            {
                return HasTachometer ? (TachRpm() >> 8) & 0xFF : -1;
            }

            if (address == RpmLowAddress)
            {
                return HasTachometer ? TachRpm() & 0xFF : -1;
            }

            return _registers.TryGetValue(address, out int value) ? value : 0;
        }
    }

    public bool Write(int address, int value)
    {
        lock (_sync)
        {
            if (!IsOpen || FailWrites)
            {
                return false;
            }

            _registers[address] = value;
            _writes.Add((address, value));
            _writeCount++;
            if (address == _dutyRegister)
            {
                _lastWrittenDuty = value;
                _sinceWrite.Restart();
            }

            return true;
        }
    }

    public void Close()
    {
        IsOpen = false;
    }

    public int ReadRegister(int address)
    {
        return Read(address);
    }

    public bool WriteRegister(int address, int value)
    {
        return Write(address, value);
    }

    public bool WriteRegisters(int firstAddress, int firstValue, int secondAddress, int secondValue)
    {
        lock (_sync)
        {
            if (!IsOpen || FailWrites)
            {
                return false;
            }

            _registers[firstAddress] = firstValue;
            _writes.Add((firstAddress, firstValue));
            _registers[secondAddress] = secondValue;
            _writes.Add((secondAddress, secondValue));
            if (firstAddress == _dutyRegister || secondAddress == _dutyRegister)
            {
                _writeCount++;
            }

            if (secondAddress == _dutyRegister)
            {
                _lastWrittenDuty = secondValue;
                _sinceWrite.Restart();
            }

            if (firstAddress == _dutyRegister)
            {
                _lastWrittenDuty = firstValue;
                _sinceWrite.Restart();
            }

            return true;
        }
    }

    int TachRpm()
    {
        return RpmOverride >= 0 ? RpmOverride : RpmFor(LiveDuty());
    }

    int LiveDuty()
    {
        long period = FirmwareRewriteMs > 0 ? FirmwareRewriteMs : DefaultFirmwareRewriteMs;
        if (_sinceWrite.ElapsedMilliseconds >= period)
        {
            _registers[_dutyRegister] = FirmwareDuty;
        }

        return _registers.TryGetValue(_dutyRegister, out int duty) ? duty : FirmwareDuty;
    }

    public void Dispose()
    {
        IsOpen = false;
    }
}
