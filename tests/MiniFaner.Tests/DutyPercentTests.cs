using MiniFaner.Core;

namespace MiniFaner.Tests;

public sealed class DutyPercentTests
{
    const int Ceiling = 180;

    [Theory]
    [InlineData(18, 10)]
    [InlineData(99, 55)]
    [InlineData(180, 100)]
    public void DutyMapsToPercentByCeiling(int duty, int expected)
    {
        Assert.Equal(expected, DutyPercent.ToPercent(duty, Ceiling));
    }

    [Theory]
    [InlineData(10, 18)]
    [InlineData(55, 99)]
    [InlineData(100, 180)]
    public void PercentMapsToDutyByCeiling(int percent, int expected)
    {
        Assert.Equal(expected, DutyPercent.ToDuty(percent, Ceiling));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(9)]
    public void PercentBelowMinimumClampsToTen(int percent)
    {
        Assert.Equal(18, DutyPercent.ToDuty(percent, Ceiling));
    }

    [Fact]
    public void ZeroPercentMeansStopped()
    {
        Assert.Equal(0, DutyPercent.ToDuty(0, Ceiling));
        Assert.Equal(0, DutyPercent.ToPercent(0, Ceiling));
    }

    [Theory]
    [InlineData(18)]
    [InlineData(36)]
    [InlineData(99)]
    [InlineData(180)]
    public void RoundTripKeepsDuty(int duty)
    {
        Assert.Equal(duty, DutyPercent.ToDuty(DutyPercent.ToPercent(duty, Ceiling), Ceiling));
    }

    [Fact]
    public void UnknownCeilingFallsBackToProductLimit()
    {
        Assert.Equal(180, DutyPercent.Ceiling(255));
        Assert.Equal(18, DutyPercent.Ceiling(10));
        Assert.Equal(100, DutyPercent.ToPercent(183, 255));
    }
}
