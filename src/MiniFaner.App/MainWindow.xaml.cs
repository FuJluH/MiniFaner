using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using MiniFaner.App.ViewModels;
using MiniFaner.Core.Localization;

namespace MiniFaner.App;

public partial class MainWindow : Window
{
    readonly MainViewModel _viewModel;
    IntPtr _handle;
    HwndSource? _source;
    bool _allowClose;
    bool _trayHintShown;

    public MainWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
        SourceInitialized += OnSourceInitialized;
        Closing += OnClosing;
        Closed += OnClosed;
    }

    public void AllowClose()
    {
        _allowClose = true;
    }

    public void ReRegisterHotkey()
    {
        if (_handle == IntPtr.Zero)
        {
            return;
        }

        NativeUi.Unregister(_handle);
        NativeUi.Register(_viewModel.Settings.Hotkey, _handle);
    }

    void OnSourceInitialized(object? sender, EventArgs e)
    {
        _handle = new WindowInteropHelper(this).Handle;
        NativeUi.EnableDarkTitleBar(_handle);
        _source = HwndSource.FromHwnd(_handle);
        _source?.AddHook(WndProc);
        ReRegisterHotkey();
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeUi.WmHotkeyMessage && wParam.ToInt32() == NativeUi.HotkeyId)
        {
            _viewModel.ToggleHotkeyProfile();
            handled = true;
        }

        return IntPtr.Zero;
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose || App.Current.IsExiting)
        {
            return;
        }

        e.Cancel = true;
        Hide();
        if (!_trayHintShown)
        {
            _trayHintShown = true;
            App.Current.Tray?.ShowBalloon("MiniFaner", L.T("Окно свёрнуто в трей. Значок MiniFaner остаётся в области уведомлений.", "The window is minimized to the tray. The MiniFaner icon remains in the notification area."));
        }
    }

    void OnClosed(object? sender, EventArgs e)
    {
        if (_handle != IntPtr.Zero)
        {
            NativeUi.Unregister(_handle);
        }

        _source?.RemoveHook(WndProc);
        _source = null;
        _handle = IntPtr.Zero;
    }

    void OpenCalibrationClick(object sender, RoutedEventArgs e)
    {
        if (!Program.DebugMode)
        {
            return;
        }

        Nav.SelectedIndex = 3;
    }
}
