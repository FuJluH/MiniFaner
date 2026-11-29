using Microsoft.Win32;

namespace MiniFaner.Core.Hardware;

public sealed class MachineIdentity
{
    const string BiosKey = @"HARDWARE\DESCRIPTION\System\BIOS";

    public string SystemProductName { get; init; } = string.Empty;
    public string SystemManufacturer { get; init; } = string.Empty;
    public string SystemFamily { get; init; } = string.Empty;
    public string BaseBoardProduct { get; init; } = string.Empty;
    public string BaseBoardVersion { get; init; } = string.Empty;
    public string BiosVersion { get; init; } = string.Empty;
    public string BiosReleaseDate { get; init; } = string.Empty;
    public string CpuName { get; init; } = string.Empty;
    public string ComputerName { get; init; } = string.Empty;

    public static MachineIdentity Read()
    {
        string system = ReadValue("SystemProductName");
        string manufacturer = ReadValue("SystemManufacturer");
        string family = ReadValue("SystemFamily");
        string board = ReadValue("BaseBoardProduct");
        string boardVersion = ReadValue("BaseBoardVersion");
        string bios = ReadValue("BIOSVersion");
        string biosDate = ReadValue("BIOSReleaseDate");
        return new MachineIdentity
        {
            SystemProductName = system,
            SystemManufacturer = manufacturer,
            SystemFamily = family,
            BaseBoardProduct = board,
            BaseBoardVersion = boardVersion,
            BiosVersion = bios,
            BiosReleaseDate = biosDate,
            CpuName = ReadProcessorName(),
            ComputerName = Environment.MachineName,
        };
    }

    static string ReadValue(string name)
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(BiosKey);
            object? value = key?.GetValue(name);
            return value as string ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    static string ReadProcessorName()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            object? value = key?.GetValue("ProcessorNameString");
            return (value as string ?? string.Empty).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    public string Describe()
    {
        return "system=" + SystemProductName + " mfr=" + SystemManufacturer + " board=" + BaseBoardProduct + " rev=" + BaseBoardVersion + " bios=" + BiosVersion;
    }
}
