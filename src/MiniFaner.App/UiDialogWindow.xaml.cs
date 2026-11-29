using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MiniFaner.App;

public enum UiDialogIcon
{
    Info,
    Question,
    Warning,
    Error,
}

public partial class UiDialogWindow : Window
{
    Button? _default;
    bool? _cancelResponse;
    bool _hasCancel;
    bool _completing;

    public UiDialogWindow()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += OnLoaded;
    }

    public bool? Response { get; private set; }

    public void Configure(string title, string message, UiDialogIcon icon)
    {
        TitleText.Text = title;
        MessageText.Text = message;
        MessageHost.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        IconPath.Data = Geometry.Parse(GeometryFor(icon));
        IconPath.Stroke = StrokeFor(icon);
        IconHost.Background = TintFor(icon);
    }

    public Button AddButton(string text, bool primary, bool isDefault, bool? response, bool isCancel)
    {
        Button button = new()
        {
            Content = text,
            MinWidth = 92,
            Margin = new Thickness(8, 0, 0, 0),
            Padding = new Thickness(16, 7, 16, 7),
            IsDefault = isDefault,
            FontSize = 13,
        };

        if (primary)
        {
            button.Style = (Style)FindResource("PrimaryButtonStyle");
        }

        button.Click += (sender, args) => Complete(response);
        ButtonBar.Children.Add(button);

        if (isDefault)
        {
            _default = button;
        }

        if (isCancel)
        {
            _hasCancel = true;
            _cancelResponse = response;
        }

        return button;
    }

    void Complete(bool? response)
    {
        if (_completing)
        {
            return;
        }

        _completing = true;
        Response = response;
        Close();
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_default == null)
        {
            return;
        }

        _default.Focus();
        Keyboard.Focus(_default);
    }

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        e.Handled = true;
        Complete(_hasCancel ? _cancelResponse : null);
    }

    Brush StrokeFor(UiDialogIcon icon)
    {
        string key = icon switch
        {
            UiDialogIcon.Warning => "WarnBrush",
            UiDialogIcon.Error => "BadBrush",
            _ => "AccentBrush",
        };

        return (Brush)FindResource(key);
    }

    static string GeometryFor(UiDialogIcon icon) => icon switch
    {
        UiDialogIcon.Warning => "M 10,2.6 L 18,17 L 2,17 Z M 10,7.6 L 10,12 M 10,14.3 L 10,14.7",
        UiDialogIcon.Question => "M 10,2 A 8,8 0 1 1 9.99,2 Z M 7.6,8 C 7.6,6.2 8.6,5.2 10,5.2 C 11.4,5.2 12.4,6.2 12.4,7.5 C 12.4,9 11.2,9.5 10.3,10.3 C 10,10.6 10,11.1 10,11.6 M 10,14.3 L 10,14.7",
        UiDialogIcon.Error => "M 10,2 A 8,8 0 1 1 9.99,2 Z M 7.2,7.2 L 12.8,12.8 M 12.8,7.2 L 7.2,12.8",
        _ => "M 10,2 A 8,8 0 1 1 9.99,2 Z M 10,8.8 L 10,14.6 M 10,6 L 10,6.4",
    };

    static Brush TintFor(UiDialogIcon icon) => icon switch
    {
        UiDialogIcon.Warning => Tint(0x2A, 0x22, 0x14),
        UiDialogIcon.Error => Tint(0x2E, 0x18, 0x1C),
        _ => Tint(0x0F, 0x2A, 0x3B),
    };

    static Brush Tint(byte red, byte green, byte blue)
    {
        SolidColorBrush brush = new(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
