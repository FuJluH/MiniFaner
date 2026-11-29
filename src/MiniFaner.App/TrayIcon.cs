using System.IO;
using System.Windows;
using System.Windows.Threading;
using MiniFaner.App.Localization;
using MiniFaner.App.Services;
using MiniFaner.App.ViewModels;
using MiniFaner.Core.Diagnostics;
using MiniFaner.Core.Localization;
using MiniFaner.Core.Logging;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using NotifyIcon = System.Windows.Forms.NotifyIcon;
using ToolTipIcon = System.Windows.Forms.ToolTipIcon;

namespace MiniFaner.App;

public sealed class TrayIcon : IDisposable
{
    readonly NotifyIcon _icon;
    readonly TrayMenu _menu;
    readonly MainViewModel _viewModel;
    readonly Action _open;
    readonly Action _exit;
    readonly Drawing.Icon _appIcon;
    readonly bool _ownsIcon;
    readonly ConnectionLossGate _connectionGate = new();
    readonly DispatcherTimer _connectionTimer;
    readonly ILogSink? _log;
    bool _lastGuard;
    bool _everConnected;
    bool _disposed;

    public TrayIcon(MainViewModel viewModel, Action open, Action exit, ILogSink? log)
    {
        _viewModel = viewModel;
        _open = open;
        _exit = exit;
        _log = log;
        _connectionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _connectionTimer.Tick += (sender, args) => CheckConnection();
        Drawing.Icon icon;
        bool ownsIcon = false;
        try
        {
            Stream? stream = Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"))?.Stream;
            if (stream != null)
            {
                icon = new Drawing.Icon(stream);
                ownsIcon = true;
            }
            else
            {
                icon = Drawing.SystemIcons.Application;
            }

            stream?.Dispose();
        }
        catch
        {
            icon = Drawing.SystemIcons.Application;
            ownsIcon = false;
        }

        _appIcon = icon;
        _ownsIcon = ownsIcon;
        _menu = new TrayMenu();
        _icon = new NotifyIcon
        {
            Icon = icon,
            Text = "MiniFaner",
            Visible = true,
        };
        _icon.DoubleClick += (sender, args) => _open();
        _icon.MouseUp += OnMouseUp;
        _viewModel.PropertyChanged += OnPropertyChanged;
        UpdateText();
    }

    public void ShowBalloon(string title, string text)
    {
        try
        {
            _icon.ShowBalloonTip(4000, title, text, ToolTipIcon.Info);
        }
        catch
        {
        }
    }

    void OnMouseUp(object? sender, Forms.MouseEventArgs args)
    {
        if (args.Button != Forms.MouseButtons.Right)
        {
            return;
        }

        _menu.ShowAtCursor(BuildNodes());
    }

    List<TrayMenu.Node> BuildNodes()
    {
        List<TrayMenu.Node> nodes = new();
        if (_viewModel.IsConnected)
        {
            nodes.Add(TrayMenu.Node.Disabled(UiStrings.TrayModeProfile(_viewModel.ModeText, _viewModel.ActiveProfileName)));
        }

        nodes.Add(TrayMenu.Node.Disabled(_viewModel.IsConnected
            ? _viewModel.TempText + " °C · " + _viewModel.RpmText + " " + L.T("об/мин", "rpm")
            : L.T("Служба не запущена", "Service is not running")));
        nodes.Add(TrayMenu.Node.Separator());
        nodes.Add(TrayMenu.Node.Item(L.T("Показывать окно", "Show window"), _open));
        nodes.Add(TrayMenu.Node.Separator());

        List<TrayMenu.Node> profiles = new();
        foreach (var profile in _viewModel.Profiles)
        {
            string name = profile.Name;
            profiles.Add(TrayMenu.Node.Choice(
                name,
                string.Equals(name, _viewModel.ActiveProfileName, StringComparison.OrdinalIgnoreCase),
                () => _viewModel.ApplyProfileCommand.Execute(name)));
        }

        if (profiles.Count == 0)
        {
            profiles.Add(TrayMenu.Node.Disabled(L.T("нет профилей", "no profiles")));
        }

        nodes.Add(TrayMenu.Node.Submenu(L.T("Профиль", "Profile"), profiles));
        nodes.Add(TrayMenu.Node.Submenu(L.T("Режим", "Mode"), new List<TrayMenu.Node>
        {
            TrayMenu.Node.Choice(L.T("Авто", "Auto"), _viewModel.IsAutoMode, () => _viewModel.SetModeCommand.Execute("auto")),
            TrayMenu.Node.Choice(L.T("Кривая", "Curve"), _viewModel.IsCurveMode, () => _viewModel.SetModeCommand.Execute("curve")),
            TrayMenu.Node.Choice(L.T("Ручной", "Manual"), _viewModel.IsManualMode, () => _viewModel.SetModeCommand.Execute("manual")),
        }));
        nodes.Add(TrayMenu.Node.Separator());
        nodes.Add(TrayMenu.Node.Choice(UiStrings.TrayFanControlOwned, _viewModel.IsFanControlOwned, _viewModel.CanToggleFanControl, ToggleFanControl));
        nodes.Add(TrayMenu.Node.Choice(L.T("Запускать при входе", "Start at sign-in"), Autostart.IsEnabled(), ToggleAutostart));
        nodes.Add(TrayMenu.Node.Separator());
        nodes.Add(TrayMenu.Node.Item(L.T("Выход", "Exit"), _exit));
        return nodes;
    }

    void ToggleFanControl()
    {
        _ = ToggleFanControlAsync();
    }

    async Task ToggleFanControlAsync()
    {
        if (!_viewModel.CanToggleFanControl)
        {
            ShowBalloon(UiStrings.TrayFanControlTitle, UiStrings.TrayFanControlUnavailable);
            return;
        }

        if (_viewModel.IsFanControlOwned)
        {
            bool handed = await _viewModel.HandOverFanControlAsync();
            ShowBalloon(UiStrings.TrayFanControlTitle, handed ? UiStrings.TrayFanControlHandedOver : UiStrings.TrayFanControlFailed);
            return;
        }

        bool taken = await _viewModel.TakeFanControlAsync();
        ShowBalloon(UiStrings.TrayFanControlTitle, taken
            ? UiStrings.TrayFanControlTaken(_viewModel.ModeText, _viewModel.ActiveProfileName)
            : UiStrings.TrayFanControlFailed);
    }

    void ToggleAutostart()
    {
        bool enabled = !Autostart.IsEnabled();
        if (!Autostart.SetEnabled(enabled, out string error))
        {
            ShowBalloon(L.T("Автозапуск", "Autostart"), L.F("Не удалось изменить автозапуск: {0}", "Could not change autostart: {0}", error));
            return;
        }

        _viewModel.Settings.StartOnBoot = enabled;
        ShowBalloon(L.T("Автозапуск", "Autostart"), enabled
            ? L.T("MiniFaner будет запускаться при входе в систему свёрнутым в трей.", "MiniFaner will start at sign-in minimized to the tray.")
            : L.T("Автозапуск MiniFaner при входе отключён.", "MiniFaner autostart at sign-in is disabled."));
    }

    void OnPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainViewModel.Guard) || args.PropertyName == nameof(MainViewModel.TempText) || args.PropertyName == nameof(MainViewModel.RpmText) || args.PropertyName == nameof(MainViewModel.ModeAndProfileText) || args.PropertyName == nameof(MainViewModel.IsConnected))
        {
            UpdateText();
        }
    }

    void UpdateText()
    {
        string text = _viewModel.IsConnected
            ? "MiniFaner · " + _viewModel.TempText + " °C · " + _viewModel.RpmText + " " + L.T("об/мин", "rpm") + " · " + _viewModel.ModeAndProfileText
            : "MiniFaner · " + L.T("служба не запущена", "service not running");

        _icon.Text = text.Length > 63 ? text[..63] : text;

        if (_viewModel.Guard && !_lastGuard)
        {
            try
            {
                string guardText = _viewModel.TempText == "--"
                    ? L.T("Сработала защита по температуре. Управление передано безопасному режиму.", "Temperature protection triggered. Control has been handed to the safe mode.")
                    : L.F("Сработала защита по температуре: {0} °C. Управление передано безопасному режиму.", "Temperature protection triggered: {0} °C. Control has been handed to the safe mode.", _viewModel.TempText);
                _icon.ShowBalloonTip(5000, L.T("Защита вентилятора", "Fan protection"), guardText, ToolTipIcon.Warning);
            }
            catch
            {
            }
        }

        CheckConnection();

        _lastGuard = _viewModel.Guard;
    }

    void CheckConnection()
    {
        if (_viewModel.IsConnected)
        {
            _everConnected = true;
            _connectionGate.Reset();
            _connectionTimer.Stop();
            return;
        }

        if (!_everConnected || _viewModel.IsConnectingToService)
        {
            _connectionGate.Reset();
            _connectionTimer.Stop();
            return;
        }

        if (!_connectionTimer.IsEnabled)
        {
            _connectionTimer.Start();
        }

        if (!_connectionGate.Observe(_viewModel.IsConnected, _viewModel.IsConnectingToService, Environment.TickCount64))
        {
            return;
        }

        _connectionTimer.Stop();
        try
        {
            _icon.ShowBalloonTip(5000, L.T("Связь со службой потеряна", "Service connection lost"), L.T("MiniFaner не получает телеметрию. Проверьте службу MiniFanerSvc.", "MiniFaner is not receiving telemetry. Check the MiniFanerSvc service."), ToolTipIcon.Error);
        }
        catch
        {
        }

        _log?.Info(L.T("Связь со службой потеряна: уведомление показано.", "Service connection lost: balloon shown."));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _connectionTimer.Stop();
        _viewModel.PropertyChanged -= OnPropertyChanged;
        _icon.MouseUp -= OnMouseUp;
        _icon.Visible = false;
        _icon.Dispose();
        try
        {
            _menu.Close();
        }
        catch
        {
        }

        if (_ownsIcon)
        {
            _appIcon.Dispose();
        }
    }
}
