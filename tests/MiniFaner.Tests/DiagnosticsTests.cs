using MiniFaner.Core.Diagnostics;

namespace MiniFaner.Tests;

public sealed class DiagnosticsTests
{
    [Fact]
    public void SelfCheckPassesOnAFirmwareCycleHold()
    {
        StringWriter output = new();
        int failed = SelfCheck.Run(output);
        Assert.True(failed == 0, output.ToString());
    }

    [Fact]
    public void RegisterMapCoversAllRawAddresses()
    {
        Dictionary<int, int> values = new()
        {
            [0x0470] = 45,
            [0x0070] = 44,
            [0x1801] = 200,
            [0x1805] = 60,
            [0x1807] = 0,
            [0x0298] = 8,
            [0x0299] = 185,
            [0x181E] = 1,
            [0x181F] = 2,
            [0x1820] = 3,
            [0x1821] = 4,
        };

        string map = DiagnosticsExport.BuildRegisterMap(0x5570, @"C:\modules\LpcIO.bin", string.Empty, address => values.TryGetValue(address, out int value) ? value : -1);

        Assert.Equal(11, DiagnosticsExport.RawRegisters.Count);
        Assert.Contains(0x0470, DiagnosticsExport.RawRegisters);
        Assert.Contains(0x0070, DiagnosticsExport.RawRegisters);
        Assert.Contains(0x1801, DiagnosticsExport.RawRegisters);
        Assert.Contains(0x1805, DiagnosticsExport.RawRegisters);
        Assert.Contains(0x1807, DiagnosticsExport.RawRegisters);
        Assert.Contains(0x0298, DiagnosticsExport.RawRegisters);
        Assert.Contains(0x0299, DiagnosticsExport.RawRegisters);
        Assert.Contains(0x181E, DiagnosticsExport.RawRegisters);
        Assert.Contains(0x181F, DiagnosticsExport.RawRegisters);
        Assert.Contains(0x1820, DiagnosticsExport.RawRegisters);
        Assert.Contains(0x1821, DiagnosticsExport.RawRegisters);
        Assert.Contains("чип=0x5570", map);
        Assert.Contains("сырые_регистры=11", map);
        Assert.Contains(@"модуль=C:\modules\LpcIO.bin", map);
        Assert.Contains("  0x0470=45", map);
        Assert.Contains("  0x0299=185", map);
        Assert.Contains("  0x1807=0", map);
    }

    [Fact]
    public void RegisterMapToleratesAbsentModuleAndFailingReader()
    {
        string map = DiagnosticsExport.BuildRegisterMap(-1, null, "ec_error", _ => throw new InvalidOperationException("нет EC"));

        Assert.Contains("чип=не определён", map);
        Assert.Contains("ошибка_модуля=ec_error", map);
        foreach (int register in DiagnosticsExport.RawRegisters)
        {
            Assert.Contains("  " + "0x" + register.ToString("X4") + "=-1", map);
        }
    }
}