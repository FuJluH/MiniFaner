using MiniFaner.Core.Engine;
using MiniFaner.Core.Logging;

namespace MiniFaner.Core.Config;

public sealed class ServiceOptions
{
    public bool DelayedStart { get; set; } = true;
    public string LogLevel { get; set; } = "off";
}

public sealed class UiOptions
{
    public bool StartMinimized { get; set; } = true;
    public string Hotkey { get; set; } = "Ctrl+Alt+F";
    public string Language { get; set; } = "ru";
}

public sealed class MachineOptions
{
    public bool AutoDetect { get; set; } = true;
    public string? OverrideModel { get; set; }
}

public sealed class AppConfig
{
    public string ActiveProfile { get; set; } = "quiet";
    public ServiceOptions Service { get; set; } = new();
    public UiOptions Ui { get; set; } = new();
    public MachineOptions Machine { get; set; } = new();
    public SyncOptions Sync { get; set; } = new();

    public static AppConfig CreateDefault()
    {
        return new AppConfig();
    }

    public LogLevel LogLevel => LogLevels.Parse(Service.LogLevel, LogLevel.Off);

    public List<string> Normalize()
    {
        List<string> warnings = new();
        Service ??= new ServiceOptions();
        Ui ??= new UiOptions();
        Machine ??= new MachineOptions();
        Sync ??= new SyncOptions();

        if (string.IsNullOrWhiteSpace(ActiveProfile))
        {
            ActiveProfile = "quiet";
            warnings.Add("activeProfile пустой, подставлен quiet");
        }

        LogLevel level = LogLevels.Parse(Service.LogLevel, LogLevel.Off);
        if (!string.Equals(LogLevels.ToJson(level), (Service.LogLevel ?? string.Empty).Trim().ToLowerInvariant()))
        {
            warnings.Add("service.logLevel=" + Service.LogLevel + " неизвестен, подставлен off");
        }

        Service.LogLevel = LogLevels.ToJson(level);

        if (string.IsNullOrWhiteSpace(Ui.Hotkey))
        {
            Ui.Hotkey = "Ctrl+Alt+F";
            warnings.Add("ui.hotkey пустой, подставлен Ctrl+Alt+F");
        }

        string language = (Ui.Language ?? string.Empty).Trim().ToLowerInvariant();
        if (language != "ru" && language != "en")
        {
            warnings.Add("ui.language=" + Ui.Language + " неизвестен, подставлен ru");
            Ui.Language = "ru";
        }
        else
        {
            Ui.Language = language;
        }

        warnings.AddRange(Sync.Normalize());

        if (string.IsNullOrWhiteSpace(Machine.OverrideModel))
        {
            Machine.OverrideModel = null;
        }

        return warnings;
    }
}
