using MiniFaner.Core.Logging;
using MiniFaner.Core.Transport;

namespace MiniFaner.Core.Hardware;

public sealed class EcController : IFanHardware, IBusContention, IBusHoldable, IPairedRegisters, IDisposable
{
    public const int ConfigPort = 0x4E;
    public const int DataPort = 0x4F;
    public const int ChipHigh = 0x55;
    public const int ChipLow = 0x70;

    readonly object _gate = new();
    readonly PawnIoTransport _transport = new();
    bool _inConfig;
    bool _busAcquired;
    bool _busHold;
    int _consecutiveErrors;
    public bool LastReadBusTimeout { get; private set; }
    public bool LastWriteBusTimeout { get; private set; }

    public int ChipId { get; private set; } = -1;
    public int ChipHighByte => (ChipId >> 8) & 0xFF;
    public int ChipLowByte => ChipId & 0xFF;
    public int ConsecutiveErrors => _consecutiveErrors;
    public string Version => _transport.Version;
    public string MutexState => _transport.MutexState;
    public long IoctlCount => _transport.IoctlCount;
    public bool IsOpen => _transport.IsOpen && _inConfig;
    public PawnIoTransport Transport => _transport;

    public bool Open(string modulePath, out string error)
    {
        lock (_gate)
        {
            if (!_transport.Open(modulePath, out error))
            {
                return false;
            }

            return true;
        }
    }

    public bool EnterConfig(out string error)
    {
        error = string.Empty;
        lock (_gate)
        {
            if (!_transport.IsOpen)
            {
                error = "transport_not_open";
                return false;
            }

            if (!AcquireBus(500))
            {
                error = "шина занята: не удалось получить мьютекс";
                return false;
            }

            try
            {
                if (!_transport.SelectSlot(1))
                {
                    error = "select_slot_failed err=" + _transport.LastError;
                    return false;
                }

                if (!_transport.OutB(ConfigPort, 0x87) || !_transport.OutB(ConfigPort, 0x01) || !_transport.OutB(ConfigPort, 0x55) || !_transport.OutB(ConfigPort, 0xAA))
                {
                    error = "smfi_enter_failed err=" + _transport.LastError;
                    return false;
                }

                if (!_transport.OutB(ConfigPort, 0x20))
                {
                    error = "chip_id_select_failed";
                    return false;
                }

                int high = _transport.InB(DataPort);
                if (!_transport.OutB(ConfigPort, 0x21))
                {
                    error = "chip_id_select_failed";
                    return false;
                }

                int low = _transport.InB(DataPort);
                if (high < 0 || low < 0)
                {
                    error = "chip_id_read_failed";
                    return false;
                }

                ChipId = (high << 8) | low;
                _inConfig = true;
                if (high == 0x00 && low == 0x00 || high == 0xFF && low == 0xFF)
                {
                    error = "chip_id_missing " + high.ToString("X2") + low.ToString("X2");
                    return false;
                }

                return true;
            }
            finally
            {
                ReleaseBus();
            }
        }
    }

    public bool ExitConfig()
    {
        lock (_gate)
        {
            DropHold();
            if (!_inConfig)
            {
                return true;
            }

            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0)
                {
                    Thread.Sleep(20);
                }

                if (!AcquireBus(100))
                {
                    continue;
                }

                bool exited;
                try
                {
                    bool first = _transport.OutB(ConfigPort, 0x02);
                    bool second = _transport.OutB(DataPort, 0x02);
                    exited = first && second;
                }
                finally
                {
                    ReleaseBus();
                }

                if (exited)
                {
                    _inConfig = false;
                    return true;
                }
            }

            return false;
        }
    }

    void SetAddress(int address)
    {
        _transport.OutB(ConfigPort, 0x2E);
        _transport.OutB(DataPort, 0x11);
        _transport.OutB(ConfigPort, 0x2F);
        _transport.OutB(DataPort, (address >> 8) & 0xFF);
        _transport.OutB(ConfigPort, 0x2E);
        _transport.OutB(DataPort, 0x10);
        _transport.OutB(ConfigPort, 0x2F);
        _transport.OutB(DataPort, address & 0xFF);
    }

    public int ReadRegister(int address)
    {
        LastReadBusTimeout = false;
        lock (_gate)
        {
            if (!_inConfig)
            {
                _consecutiveErrors++;
                return -1;
            }

            if (!AcquireBus(250))
            {
                _consecutiveErrors++;
                LastReadBusTimeout = _transport.LastLockTimedOut;
                return -1;
            }

            try
            {
                SetAddress(address);
                if (!_transport.OutB(ConfigPort, 0x2E) || !_transport.OutB(DataPort, 0x12) || !_transport.OutB(ConfigPort, 0x2F))
                {
                    _consecutiveErrors++;
                    return -1;
                }

                int value = _transport.InB(DataPort);
                if (value < 0)
                {
                    _consecutiveErrors++;
                    return -1;
                }

                _consecutiveErrors = 0;
                return value;
            }
            finally
            {
                ReleaseBus();
            }
        }
    }

    public bool WriteRegister(int address, int value)
    {
        LastWriteBusTimeout = false;
        lock (_gate)
        {
            if (!_inConfig)
            {
                _consecutiveErrors++;
                return false;
            }

            if (!AcquireBus(250))
            {
                _consecutiveErrors++;
                LastWriteBusTimeout = _transport.LastLockTimedOut;
                return false;
            }

            try
            {
                SetAddress(address);
                bool ok = _transport.OutB(ConfigPort, 0x2E) && _transport.OutB(DataPort, 0x12) && _transport.OutB(ConfigPort, 0x2F) && _transport.OutB(DataPort, value & 0xFF);
                if (!ok)
                {
                    _consecutiveErrors++;
                    return false;
                }

                _consecutiveErrors = 0;
                return true;
            }
            finally
            {
                ReleaseBus();
            }
        }
    }

    public bool WriteRegisters(int firstAddress, int firstValue, int secondAddress, int secondValue)
    {
        LastWriteBusTimeout = false;
        lock (_gate)
        {
            if (!_inConfig)
            {
                _consecutiveErrors++;
                return false;
            }

            if (!AcquireBus(250))
            {
                _consecutiveErrors++;
                LastWriteBusTimeout = _transport.LastLockTimedOut;
                return false;
            }

            try
            {
                SetAddress(firstAddress);
                bool first = _transport.OutB(ConfigPort, 0x2E) && _transport.OutB(DataPort, 0x12) && _transport.OutB(ConfigPort, 0x2F) && _transport.OutB(DataPort, firstValue & 0xFF);
                SetAddress(secondAddress);
                bool second = _transport.OutB(ConfigPort, 0x2E) && _transport.OutB(DataPort, 0x12) && _transport.OutB(ConfigPort, 0x2F) && _transport.OutB(DataPort, secondValue & 0xFF);
                if (!first || !second)
                {
                    _consecutiveErrors++;
                    return false;
                }

                _consecutiveErrors = 0;
                return true;
            }
            finally
            {
                ReleaseBus();
            }
        }
    }

    public bool HoldBus(int timeoutMs)
    {
        lock (_gate)
        {
            if (_busHold)
            {
                return true;
            }

            _busHold = _transport.LockBus(timeoutMs);
            _busAcquired = _busHold;
            return _busHold;
        }
    }

    public bool HoldIsOurs => _busHold;
    public long BusReleaseFailures => _transport.BusReleaseFailures;
    public bool BusReleasePending => _transport.BusReleasePending;

    public ILogSink? Log
    {
        get => _transport.Log;
        set => _transport.Log = value;
    }

    public void PumpBusRelease()
    {
        lock (_gate)
        {
            _transport.PumpRelease();
        }
    }

    public void ReleaseHold()
    {
        lock (_gate)
        {
            DropHold();
        }
    }

    void DropHold()
    {
        if (!_busHold)
        {
            return;
        }

        _busHold = false;
        _busAcquired = false;
        _transport.UnlockBus();
    }

    bool AcquireBus(int timeoutMs)
    {
        if (_busHold)
        {
            return true;
        }

        if (_busAcquired)
        {
            return true;
        }

        _busAcquired = _transport.LockBus(timeoutMs);
        return _busAcquired;
    }

    void ReleaseBus()
    {
        if (_busHold)
        {
            return;
        }

        if (!_busAcquired)
        {
            return;
        }

        _busAcquired = false;
        _transport.UnlockBus();
    }

    public bool ReadChipId(out int chipId)
    {
        chipId = ChipId;
        return ChipId >= 0;
    }

    public bool ProbeChip(out int chipId, out string error)
    {
        chipId = -1;
        if (!EnterConfig(out error))
        {
            return false;
        }

        chipId = ChipId;
        return true;
    }

    public void Dispose()
    {
        try
        {
            ReleaseHold();
        }
        catch
        {
        }

        try
        {
            ExitConfig();
        }
        catch
        {
        }

        try
        {
            ReleaseHold();
        }
        catch
        {
        }

        _transport.Dispose();
    }
}