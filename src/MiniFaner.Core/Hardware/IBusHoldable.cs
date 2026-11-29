namespace MiniFaner.Core.Hardware;

public interface IBusHoldable
{
    bool HoldBus(int timeoutMs);

    void ReleaseHold();

    void PumpBusRelease();

    bool HoldIsOurs { get; }

    bool BusReleasePending { get; }
}
