using MiniFaner.Core.Hardware;
using MiniFaner.Core.Hosting;
using MiniFaner.Core.Logging;
using MiniFaner.Core.Transport;

namespace MiniFaner.Tests;

public sealed class VerifyModelTests
{
    [Fact]
    public void VerifyModelAcceptsStoppedFanAt42C()
    {
        using FakeEc ec = new() { Temp = 42, RpmOverride = 0 };
        MachineModel model = ModelCatalog.CreateAm02();

        bool ok = FanHost.VerifyModel(ec, model, NullLog.Instance, 86, 95, out string reason);

        Assert.True(ok, reason);
        Assert.Equal(string.Empty, reason);
        Assert.Equal(42, ec.Temp);
        Assert.True(ec.WriteCount > 0);
        Assert.All(ec.Writes, write => Assert.True(write.Address == FakeEc.DutyAddress || (write.Address == ModelRegisters.LevelPrimary && write.Value == 6), write.Address.ToString("X4") + "=" + write.Value));
        int rpm = (ec.Read(FakeEc.RpmHighAddress) << 8) | ec.Read(FakeEc.RpmLowAddress);
        Assert.Equal(0, rpm);
    }

    [Fact]
    public void VerifyModelWritesLevelBeforeEveryProbeDutyOnM5()
    {
        using FakeEc ec = new() { Temp = 42, RpmOverride = 0 };
        MachineModel model = ModelCatalog.CreateM5Plus();

        bool ok = FanHost.VerifyModel(ec, model, NullLog.Instance, 86, 95, out string reason);

        Assert.True(ok, reason);
        List<(int Address, int Value)> writes = ec.Writes.ToList();
        int dutyWrites = 0;
        for (int i = 0; i < writes.Count; i++)
        {
            if (writes[i].Address != FakeEc.DutyAddress)
            {
                continue;
            }

            Assert.True(i > 0, "запись скважности без уровня");
            Assert.Equal(ModelRegisters.LevelPrimary, writes[i - 1].Address);
            Assert.Equal(6, writes[i - 1].Value);
            dutyWrites++;
        }

        Assert.True(dutyWrites >= 2, "записей скважности: " + dutyWrites);
        Assert.Equal(ModelRegisters.LevelPrimary, writes[^1].Address);
        Assert.Equal(6, writes[^1].Value);
    }

    [Fact]
    public void VerifyModelRejectsUnchangedRpmAboveThreshold()
    {
        using FakeEc ec = new() { Temp = 42, RpmOverride = 1200 };
        MachineModel model = ModelCatalog.CreateAm02();

        bool ok = FanHost.VerifyModel(ec, model, NullLog.Instance, 86, 95, out string reason);

        Assert.False(ok);
        Assert.Equal("no_response", reason);
    }
}
