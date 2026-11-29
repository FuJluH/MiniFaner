using MiniFaner.Core.Diagnostics;
using MiniFaner.Core.Transport;

namespace MiniFaner.Tests;

public sealed class TransportTests
{
    [Fact]
    public void FakeEcReturnsFirmwareDutyAfterOneSecondWithoutWrites()
    {
        using FakeEc ec = new();
        Assert.True(ec.Open("fake", out string error), error);
        Assert.Equal(73, ec.Read(FakeEc.DutyAddress));
        Assert.True(ec.Write(FakeEc.DutyAddress, 120));
        Assert.Equal(120, ec.Read(FakeEc.DutyAddress));
        Assert.Equal(120, ec.LastWrittenDuty);
        Assert.Equal(1, ec.WriteCount);
        Thread.Sleep(1150);
        Assert.Equal(ec.FirmwareDuty, ec.Read(FakeEc.DutyAddress));
        Assert.Equal(73, ec.Read(FakeEc.DutyAddress));
    }

    [Fact]
    public void FakeEcDerivesRpmFromDuty()
    {
        using FakeEc ec = new();
        Assert.True(ec.Write(FakeEc.DutyAddress, 30));
        int high = ec.Read(FakeEc.RpmHighAddress);
        int low = ec.Read(FakeEc.RpmLowAddress);
        Assert.Equal(1279, (high << 8) | low);
        Assert.Equal(4617, FakeEc.RpmFor(180));
        Assert.Equal(375, FakeEc.RpmFor(181));
        Assert.Equal(475, FakeEc.RpmFor(200));
        Assert.Equal(433, FakeEc.RpmFor(220));
        Assert.Equal(375, FakeEc.RpmFor(255));
    }

    [Fact]
    public void PawnTransportOpenWithMissingModuleFailsWithoutThrowing()
    {
        string missing = Path.Combine(Path.GetTempPath(), "minifaner-missing-" + Guid.NewGuid().ToString("N") + ".bin");
        using PawnTransport transport = new();
        bool opened = transport.Open(missing, out string error);
        Assert.False(opened);
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.False(transport.IsOpen);
    }

    [Fact]
    public void SelfCheckPassesOnFakeHardware()
    {
        StringWriter writer = new();
        int code = SelfCheck.Run(writer);
        string report = writer.ToString();
        Assert.True(code == 0, report);
        Assert.Contains("PASS", report);
        Assert.Contains("Итог", report);
    }
}
