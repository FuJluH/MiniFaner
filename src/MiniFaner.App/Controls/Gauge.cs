using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace MiniFaner.App.Controls;

public sealed class Gauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(Gauge),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(Gauge),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(Gauge),
        new FrameworkPropertyMetadata(100d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(string), typeof(Gauge),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit), typeof(string), typeof(Gauge),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ValueFormatProperty = DependencyProperty.Register(
        nameof(ValueFormat), typeof(string), typeof(Gauge),
        new FrameworkPropertyMetadata("0", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Brush), typeof(Gauge),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SubTextProperty = DependencyProperty.Register(
        nameof(SubText), typeof(string), typeof(Gauge),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ValueTextProperty = DependencyProperty.Register(
        nameof(ValueText), typeof(string), typeof(Gauge),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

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

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public string Unit
    {
        get => (string)GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    public string ValueFormat
    {
        get => (string)GetValue(ValueFormatProperty);
        set => SetValue(ValueFormatProperty, value);
    }

    public Brush Accent
    {
        get => (Brush)GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    public string SubText
    {
        get => (string)GetValue(SubTextProperty);
        set => SetValue(SubTextProperty, value);
    }

    public string ValueText
    {
        get => (string)GetValue(ValueTextProperty);
        set => SetValue(ValueTextProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        double width = ActualWidth;
        double height = ActualHeight;
        if (width < 40 || height < 40)
        {
            return;
        }

        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double centerX = width / 2;
        double centerY = height / 2 + 6;
        double radius = Math.Min(width, height - 8) / 2 - 18;
        double startAngle = 150;
        double sweep = 240;

        SolidColorBrush trackBrush = new(Color.FromRgb(0x1C, 0x2E, 0x3B));
        Pen trackPen = new(trackBrush, 9)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        drawingContext.DrawGeometry(null, trackPen, BuildArc(centerX, centerY, radius, startAngle, sweep));

        double fraction = Maximum > Minimum ? (Value - Minimum) / (Maximum - Minimum) : 0;
        fraction = Math.Clamp(fraction, 0, 1);
        if (fraction > 0.002)
        {
            Pen glowPen = new(new SolidColorBrush(Color.FromArgb(48, 56, 189, 248)), 17)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            drawingContext.DrawGeometry(null, glowPen, BuildArc(centerX, centerY, radius, startAngle, sweep * fraction));
            Pen accentPen = new(Accent, 9)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            drawingContext.DrawGeometry(null, accentPen, BuildArc(centerX, centerY, radius, startAngle, sweep * fraction));
        }

        Typeface regular = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        Typeface semibold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        Brush muted = new SolidColorBrush(Color.FromRgb(0x8F, 0xA6, 0xB8));
        Brush text = new SolidColorBrush(Color.FromRgb(0xE6, 0xF1, 0xF8));

        FormattedText header = new(
            Header ?? string.Empty,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            regular,
            12,
            muted,
            pixelsPerDip);
        drawingContext.DrawText(header, new Point(centerX - header.Width / 2, 0));

        string valueText = string.IsNullOrWhiteSpace(ValueText) ? Value.ToString(ValueFormat, CultureInfo.InvariantCulture) : ValueText;
        FormattedText value = new(
            valueText,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            semibold,
            30,
            text,
            pixelsPerDip);
        drawingContext.DrawText(value, new Point(centerX - value.Width / 2, centerY - value.Height / 2 - 2));

        if (!string.IsNullOrWhiteSpace(Unit))
        {
            FormattedText unit = new(
                Unit,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                regular,
                11,
                muted,
                pixelsPerDip);
            drawingContext.DrawText(unit, new Point(centerX - unit.Width / 2, centerY + value.Height / 2 - 4));
        }

        if (!string.IsNullOrWhiteSpace(SubText))
        {
            FormattedText sub = new(
                SubText,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                regular,
                11,
                muted,
                pixelsPerDip);
            drawingContext.DrawText(sub, new Point(centerX - sub.Width / 2, height - sub.Height - 2));
        }
    }

    static Geometry BuildArc(double centerX, double centerY, double radius, double startAngle, double sweepAngle)
    {
        StreamGeometry geometry = new();
        using (StreamGeometryContext context = geometry.Open())
        {
            Point start = PointOnCircle(centerX, centerY, radius, startAngle);
            Point end = PointOnCircle(centerX, centerY, radius, startAngle + sweepAngle);
            context.BeginFigure(start, false, false);
            context.ArcTo(end, new Size(radius, radius), 0, sweepAngle > 180, SweepDirection.Clockwise, true, false);
        }

        geometry.Freeze();
        return geometry;
    }

    static Point PointOnCircle(double centerX, double centerY, double radius, double angle)
    {
        double radians = angle * Math.PI / 180;
        return new Point(centerX + radius * Math.Cos(radians), centerY + radius * Math.Sin(radians));
    }
}
