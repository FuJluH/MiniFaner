using MiniFaner.Core.Diagnostics;

namespace MiniFaner.Tests;

public sealed class ConnectionLossGateTests
{
    [Fact]
    public void FirstObservationOnlyStartsTheCountdown()
    {
        ConnectionLossGate gate = new(4000);

        Assert.False(gate.Observe(false, false, 1000));
        Assert.True(gate.IsPending);
        Assert.False(gate.Observe(false, false, 4999));
        Assert.True(gate.Observe(false, false, 5000));
    }

    [Fact]
    public void OneBalloonPerLoss()
    {
        ConnectionLossGate gate = new(4000);

        Assert.False(gate.Observe(false, false, 0));
        Assert.True(gate.Observe(false, false, 4000));
        Assert.False(gate.Observe(false, false, 4400));
        Assert.False(gate.Observe(false, false, 90000));

        Assert.False(gate.Observe(true, false, 90500));
        Assert.False(gate.Observe(false, false, 91000));
        Assert.True(gate.Observe(false, false, 95000));
    }

    [Fact]
    public void ReconnectBeforeTheDelayCancelsTheBalloon()
    {
        ConnectionLossGate gate = new(4000);

        Assert.False(gate.Observe(false, false, 0));
        Assert.False(gate.Observe(false, false, 2000));
        Assert.False(gate.Observe(true, false, 2500));
        Assert.False(gate.IsPending);
        Assert.False(gate.Observe(false, false, 3000));
        Assert.False(gate.Observe(false, false, 6500));
        Assert.True(gate.Observe(false, false, 7000));
    }

    [Fact]
    public void StartupGraceSuppressesTheBalloon()
    {
        ConnectionLossGate gate = new(4000);

        Assert.False(gate.Observe(false, true, 0));
        Assert.False(gate.Observe(false, true, 5000));
        Assert.False(gate.Observe(false, true, 10000));
        Assert.False(gate.IsPending);

        Assert.False(gate.Observe(false, false, 10500));
        Assert.False(gate.Observe(false, false, 14000));
        Assert.True(gate.Observe(false, false, 14500));
    }

    [Fact]
    public void ResetClearsPendingAndRepeatAllowance()
    {
        ConnectionLossGate gate = new(1000);

        Assert.False(gate.Observe(false, false, 0));
        Assert.True(gate.Observe(false, false, 1000));
        Assert.True(gate.IsPending);

        gate.Reset();

        Assert.False(gate.IsPending);
        Assert.False(gate.Observe(false, false, 2000));
        Assert.True(gate.Observe(false, false, 3000));
    }

    [Fact]
    public void ZeroDelayReportsOnTheSecondObservation()
    {
        ConnectionLossGate gate = new(0);

        Assert.False(gate.Observe(false, false, 10));
        Assert.True(gate.Observe(false, false, 10));
        Assert.False(gate.Observe(false, false, 11));
    }
}
