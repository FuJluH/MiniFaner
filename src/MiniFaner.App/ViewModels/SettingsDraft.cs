using MiniFaner.App.Services;
using MiniFaner.Core.Config;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Logging;

namespace MiniFaner.App.ViewModels;

public sealed class SettingsDraft : ObservableObject
{
    bool _startMinimized = true;
    string _hotkey = "Ctrl+Alt+F";
    int _logLevelIndex;
    bool _startOnBoot = true;
    bool _delayedStart = true;
    int _languageIndex;

    public bool StartMinimized
    {
        get => _startMinimized;
        set => SetProperty(ref _startMinimized, value);
    }

    public string Hotkey
    {
        get => _hotkey;
        set => SetProperty(ref _hotkey, value);
    }

    public int LogLevelIndex
    {
        get => _logLevelIndex;
        set => SetProperty(ref _logLevelIndex, Math.Clamp(value, 0, 3));
    }

    public bool StartOnBoot
    {
        get => _startOnBoot;
        set
        {
            if (SetProperty(ref _startOnBoot, value))
            {
                RaisePropertyChanged(nameof(AutostartText));
            }
        }
    }

    public bool DelayedStart
    {
        get => _delayedStart;
        set
        {
            if (SetProperty(ref _delayedStart, value))
            {
                RaisePropertyChanged(nameof(AutostartText));
            }
        }
    }

    public int LanguageIndex
    {
        get => _languageIndex;
        set => SetProperty(ref _languageIndex, Math.Clamp(value, 0, 1));
    }

    public string AutostartText => L.F("Автозапуск при входе {0}, отложенный старт службы {1}", "Start at sign-in {0}, delayed service start {1}", _startOnBoot ? L.T("включён", "enabled") : L.T("выключен", "disabled"), _delayedStart ? L.T("включён", "enabled") : L.T("выключен", "disabled"));

    public static string LogLevelJson(int index)
    {
        return index switch
        {
            0 => "off",
            1 => "error",
            3 => "debug",
            _ => "info",
        };
    }

    public void Load(AppConfig config)
    {
        StartMinimized = config.Ui.StartMinimized;
        Hotkey = config.Ui.Hotkey;
        LanguageIndex = string.Equals(config.Ui.Language, "en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        LogLevel level = LogLevels.Parse(config.Service.LogLevel, LogLevel.Off);
        LogLevelIndex = level switch
        {
            LogLevel.Off => 0,
            LogLevel.Error => 1,
            LogLevel.Debug => 3,
            _ => 2,
        };
        StartOnBoot = Autostart.IsEnabled();
        DelayedStart = config.Service.DelayedStart;
    }

    public void Apply(AppConfig config)
    {
        config.Ui.StartMinimized = StartMinimized;
        config.Ui.Hotkey = string.IsNullOrWhiteSpace(Hotkey) ? "Ctrl+Alt+F" : Hotkey.Trim();
        config.Ui.Language = LanguageIndex == 1 ? "en" : "ru";
        config.Service.LogLevel = LogLevelJson(LogLevelIndex);
    }
}
