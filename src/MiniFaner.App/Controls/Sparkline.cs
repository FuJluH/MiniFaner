using System.Globalization;
using System.Windows;
using System.Windows.Media;
using MiniFaner.Core;
using MiniFaner.Core.Localization;

namespace MiniFaner.App.Controls;

public sealed class Sparkline : FrameworkElement
{
    static readonly Color TemperatureColor = Color.FromRgb(0xFB, 0xBF, 0x24);
    static readonly Color RpmColor = Color.FromRgb(0x38, 0xBD, 0xF8);
    static readonly Color DutyColor = Color.FromRgb(0x4A, 0xDE, 0x80);
    static readonly Color GridColor = Color.FromRgb(0x1C, 0x2E, 0x3B);
    static readonly Color MutedColor = Color.FromRgb(0x8F, 0xA6, 0xB8);

    HistoryBuffer? _history;

    public static readonly DependencyProperty HistoryProperty = DependencyProperty.Register(
        nameof(History), typeof(HistoryBuffer), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnHistoryChanged));

    public HistoryBuffer? History
    {
        get => (HistoryBuffer?)GetValue(HistoryProperty);
        set => SetValue(HistoryProperty, value);
    }

    static void OnHistoryChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        Sparkline sparkline = (Sparkline)sender;
        if (sparkline._history != null)
        {
            sparkline._history.Changed -= sparkline.OnBufferChanged;
        }

        sparkline._history = args.NewValue as HistoryBuffer;
        if (sparkline._history != null)
        {
            sparkline._history.Changed += sparkline.OnBufferChanged;
        }

        sparkline.InvalidateVisual();
    }

    void OnBufferChanged()
    {
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        double width = ActualWidth;
        double height = ActualHeight;
        if (width < 60 || height < 60)
        {
            return;
        }

        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Typeface regular = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        Brush muted = new SolidColorBrush(MutedColor);
        Pen gridPen = new(new SolidColorBrush(GridColor), 1);

        (double[] values, string name, string suffix, double scale, Color color)[] lanes;
        double[] temperature = Array.Empty<double>();
        double[] rpm = Array.Empty<double>();
        double[] duty = Array.Empty<double>();
        if (_history != null)
        {
            (temperature, rpm, duty) = _history.Snapshot();
        }

        double[] dutyPercent = new double[duty.Length];
        for (int index = 0; index < duty.Length; index++)
        {
            dutyPercent[index] = DutyPercent.ToPercent((int)Math.Round(duty[index]), DutyPercent.CeilingDuty);
        }

        lanes = new (double[] values, string name, string suffix, double scale, Color color)[]
        {
            (temperature, L.T("Температура", "Temperature"), " °C", 100, TemperatureColor),
            (rpm, L.T("Обороты", "RPM"), L.T(" об/мин", " rpm"), 5000, RpmColor),
            (dutyPercent, L.T("Скорость", "Speed"), " %", 100, DutyColor),
        };

        double laneHeight = (height - 4) / lanes.Length;
        for (int lane = 0; lane < lanes.Length; lane++)
        {
            double top = lane * laneHeight + 4;
            double bottom = top + laneHeight - 8;
            double chartTop = top + 17;
            double chartHeight = Math.Max(8, bottom - chartTop);
            FormattedText label = new(
                lanes[lane].name,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                regular,
                10.5,
                muted,
                pixelsPerDip);
            drawingContext.DrawText(label, new Point(0, top));

            double[] values = lanes[lane].values;
            if (values.Length > 0)
            {
                double last = values[^1];
                string text = last < 0 ? "--" : Math.Round(last).ToString(CultureInfo.InvariantCulture) + lanes[lane].suffix;
                FormattedText valueText = new(
                    text,
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    regular,
                    10.5,
                    new SolidColorBrush(lanes[lane].color),
                    pixelsPerDip);
                drawingContext.DrawText(valueText, new Point(width - valueText.Width, top));
            }

            drawingContext.DrawLine(gridPen, new Point(0, chartTop + chartHeight), new Point(width, chartTop + chartHeight));
            drawingContext.DrawLine(gridPen, new Point(0, chartTop + chartHeight / 2), new Point(width, chartTop + chartHeight / 2));

            if (values.Length < 2)
            {
                continue;
            }

            Pen linePen = new(new SolidColorBrush(lanes[lane].color), 1.7)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round,
            };

            double step = values.Length > 1 ? width / (values.Length - 1) : width;
            Point? previous = null;
            for (int index = 0; index < values.Length; index++)
            {
                double value = values[index];
                if (value < 0)
                {
                    previous = null;
                    continue;
                }

                double normalized = Math.Clamp(value / lanes[lane].scale, 0, 1);
                Point point = new(index * step, chartTop + chartHeight * (1 - normalized));
                if (previous.HasValue)
                {
                    drawingContext.DrawLine(linePen, previous.Value, point);
                }

                previous = point;
            }

            if (previous.HasValue)
            {
                drawingContext.DrawEllipse(new SolidColorBrush(lanes[lane].color), null, previous.Value, 2.2, 2.2);
            }
        }
    }
}
