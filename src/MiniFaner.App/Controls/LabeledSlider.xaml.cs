using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace MiniFaner.App.Controls;

public partial class LabeledSlider : UserControl
{
    double _requestedMinimum;
    double _requestedMaximum = 100d;

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(LabeledSlider), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(LabeledSlider),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValueChanged));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(LabeledSlider),
        new PropertyMetadata(0d, OnBoundsChanged, CoerceMinimum));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(LabeledSlider),
        new PropertyMetadata(100d, OnBoundsChanged, CoerceMaximum));

    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(
        nameof(Step), typeof(double), typeof(LabeledSlider), new PropertyMetadata(1d));

    public static readonly DependencyProperty FormatProperty = DependencyProperty.Register(
        nameof(Format), typeof(string), typeof(LabeledSlider), new PropertyMetadata("0", OnValueChanged));

    public static readonly DependencyProperty SuffixProperty = DependencyProperty.Register(
        nameof(Suffix), typeof(string), typeof(LabeledSlider), new PropertyMetadata(string.Empty, OnValueChanged));

    public static readonly DependencyProperty ValueTextProperty = DependencyProperty.Register(
        nameof(ValueText), typeof(string), typeof(LabeledSlider), new PropertyMetadata(string.Empty));

    public LabeledSlider()
    {
        InitializeComponent();
        UpdateText();
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double Step
    {
        get => (double)GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    public string Format
    {
        get => (string)GetValue(FormatProperty);
        set => SetValue(FormatProperty, value);
    }

    public string Suffix
    {
        get => (string)GetValue(SuffixProperty);
        set => SetValue(SuffixProperty, value);
    }

    public string ValueText
    {
        get => (string)GetValue(ValueTextProperty);
        private set => SetValue(ValueTextProperty, value);
    }

    static void OnValueChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        LabeledSlider slider = (LabeledSlider)sender;
        slider.SnapToStep();
        slider.UpdateText();
    }

    static object CoerceMinimum(DependencyObject sender, object value)
    {
        LabeledSlider slider = (LabeledSlider)sender;
        slider._requestedMinimum = (double)value;
        return Math.Min(slider._requestedMinimum, slider.Maximum);
    }

    static object CoerceMaximum(DependencyObject sender, object value)
    {
        LabeledSlider slider = (LabeledSlider)sender;
        slider._requestedMaximum = (double)value;
        return Math.Max(slider._requestedMaximum, slider.Minimum);
    }

    static void OnBoundsChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        LabeledSlider slider = (LabeledSlider)sender;
        slider.CoerceValue(MinimumProperty);
        slider.CoerceValue(MaximumProperty);
        slider.SnapToStep();
        slider.UpdateText();
    }

    public static double SnapValue(double value, double minimum, double step)
    {
        if (step <= 0)
        {
            return value;
        }

        return Math.Round((value - minimum) / step) * step + minimum;
    }

    void SnapToStep()
    {
        if (Step <= 0)
        {
            return;
        }

        double value = Value;
        if (value < Minimum || value > Maximum)
        {
            return;
        }

        double snapped = Math.Clamp(SnapValue(value, Minimum, Step), Minimum, Maximum);
        if (Math.Abs(snapped - value) > 0.0001)
        {
            Value = snapped;
        }
    }

    void UpdateText()
    {
        ValueText = Value.ToString(Format, CultureInfo.InvariantCulture) + Suffix;
    }
}
