using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MiniFaner.App.ViewModels;
using MiniFaner.Core.Localization;

namespace MiniFaner.App.Controls;

public sealed class CurveEditor : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(System.Collections.ObjectModel.ObservableCollection<ViewModels.EditablePoint>), typeof(CurveEditor),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnPointsChanged));

    public static readonly DependencyProperty MaxDutyProperty = DependencyProperty.Register(
        nameof(MaxDuty), typeof(int), typeof(CurveEditor),
        new FrameworkPropertyMetadata(180, FrameworkPropertyMetadataOptions.AffectsRender));

    EditablePoint? _dragging;
    EditablePoint? _hover;

    public System.Collections.ObjectModel.ObservableCollection<ViewModels.EditablePoint>? Points
    {
        get => (System.Collections.ObjectModel.ObservableCollection<ViewModels.EditablePoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public int MaxDuty
    {
        get => (int)GetValue(MaxDutyProperty);
        set => SetValue(MaxDutyProperty, value);
    }

    static void OnPointsChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        CurveEditor editor = (CurveEditor)sender;
        editor.Detach(args.OldValue as System.Collections.ObjectModel.ObservableCollection<ViewModels.EditablePoint>);
        editor.Attach(args.NewValue as System.Collections.ObjectModel.ObservableCollection<ViewModels.EditablePoint>);
        editor.InvalidateVisual();
    }

    void Attach(System.Collections.ObjectModel.ObservableCollection<ViewModels.EditablePoint>? points)
    {
        if (points == null)
        {
            return;
        }

        points.CollectionChanged += OnCollectionChanged;
        foreach (ViewModels.EditablePoint point in points)
        {
            point.PropertyChanged += OnPointChanged;
        }
    }

    void Detach(System.Collections.ObjectModel.ObservableCollection<ViewModels.EditablePoint>? points)
    {
        if (points == null)
        {
            return;
        }

        points.CollectionChanged -= OnCollectionChanged;
        foreach (ViewModels.EditablePoint point in points)
        {
            point.PropertyChanged -= OnPointChanged;
        }
    }

    void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (args.OldItems != null)
        {
            foreach (ViewModels.EditablePoint point in args.OldItems)
            {
                point.PropertyChanged -= OnPointChanged;
            }
        }

        if (args.NewItems != null)
        {
            foreach (ViewModels.EditablePoint point in args.NewItems)
            {
                point.PropertyChanged += OnPointChanged;
            }
        }

        InvalidateVisual();
    }

    void OnPointChanged(object? sender, PropertyChangedEventArgs args)
    {
        InvalidateVisual();
    }

    Rect PlotArea()
    {
        double left = 42;
        double right = 16;
        double top = 22;
        double bottom = 24;
        return new Rect(left, top, Math.Max(10, ActualWidth - left - right), Math.Max(10, ActualHeight - top - bottom));
    }

    Point ToScreen(Rect area, double temperature, double fraction)
    {
        return new Point(area.Left + area.Width * Math.Clamp(temperature / 100, 0, 1), area.Top + area.Height * (1 - Math.Clamp(fraction, 0, 1)));
    }

    double TemperatureFromX(Rect area, double x)
    {
        return Math.Clamp((x - area.Left) / area.Width * 100, 0, 100);
    }

    double FractionFromY(Rect area, double y)
    {
        return Math.Clamp(1 - (y - area.Top) / area.Height, 0, 1);
    }

    EditablePoint? FindPoint(Point position)
    {
        if (Points == null)
        {
            return null;
        }

        Rect area = PlotArea();
        foreach (ViewModels.EditablePoint point in Points)
        {
            Point screen = ToScreen(area, point.Temperature, point.Fraction);
            if ((screen - position).Length <= 9)
            {
                return point;
            }
        }

        return null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Points == null)
        {
            return;
        }

        Rect area = PlotArea();
        Point position = e.GetPosition(this);
        EditablePoint? hit = FindPoint(position);
        if (hit != null)
        {
            _dragging = hit;
            CaptureMouse();
            e.Handled = true;
            InvalidateVisual();
            return;
        }

        if (e.ClickCount == 2 && Points.Count < 16 && area.Contains(position))
        {
            int temperature = (int)Math.Round(TemperatureFromX(area, position.X));
            EditablePoint point = new(temperature, FractionFromY(area, position.Y));
            Points.Add(point);
            SortPoints();
            e.Handled = true;
            InvalidateVisual();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point position = e.GetPosition(this);
        if (_dragging != null)
        {
            Rect area = PlotArea();
            List<ViewModels.EditablePoint> ordered = Points!.OrderBy(point => point.Temperature).ToList();
            int index = ordered.IndexOf(_dragging);
            int low = index > 0 ? ordered[index - 1].Temperature + 1 : 0;
            int high = index < ordered.Count - 1 ? ordered[index + 1].Temperature - 1 : 100;
            int temperature = (int)Math.Round(TemperatureFromX(area, position.X));
            temperature = Math.Clamp(temperature, Math.Min(low, high), Math.Max(low, high));
            _dragging.Temperature = temperature;
            _dragging.Fraction = FractionFromY(area, position.Y);
            return;
        }

        EditablePoint? hover = FindPoint(position);
        if (!ReferenceEquals(hover, _hover))
        {
            _hover = hover;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragging != null)
        {
            _dragging = null;
            ReleaseMouseCapture();
            SortPoints();
            InvalidateVisual();
        }
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        EditablePoint? hit = FindPoint(e.GetPosition(this));
        if (hit != null && Points != null && Points.Count > 2)
        {
            Points.Remove(hit);
            e.Handled = true;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != null)
        {
            _hover = null;
            InvalidateVisual();
        }
    }

    void SortPoints()
    {
        if (Points == null)
        {
            return;
        }

        List<ViewModels.EditablePoint> ordered = Points.OrderBy(point => point.Temperature).ToList();
        for (int index = 0; index < ordered.Count; index++)
        {
            int current = Points.IndexOf(ordered[index]);
            if (current != index)
            {
                Points.Move(current, index);
            }
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        double width = ActualWidth;
        double height = ActualHeight;
        if (width < 80 || height < 80)
        {
            return;
        }

        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Typeface regular = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        Brush muted = new SolidColorBrush(Color.FromRgb(0x8F, 0xA6, 0xB8));
        Brush accent = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
        Pen gridPen = new(new SolidColorBrush(Color.FromRgb(0x1C, 0x2E, 0x3B)), 1);
        Pen borderPen = new(new SolidColorBrush(Color.FromRgb(0x22, 0x34, 0x44)), 1);
        Rect full = new(0, 0, width, height);
        drawingContext.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x0C, 0x17, 0x1F)), borderPen, full, 10, 10);
        Rect area = PlotArea();

        for (int step = 0; step <= 5; step++)
        {
            double fraction = step / 5.0;
            double y = area.Top + area.Height * (1 - fraction);
            drawingContext.DrawLine(gridPen, new Point(area.Left, y), new Point(area.Right, y));
            FormattedText label = new(
                Math.Round(fraction * 100) + "%",
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                regular,
                10,
                muted,
                pixelsPerDip);
            drawingContext.DrawText(label, new Point(2, y - label.Height / 2));
        }

        for (int step = 0; step <= 5; step++)
        {
            int temperature = step * 20;
            double x = area.Left + area.Width * step / 5.0;
            drawingContext.DrawLine(gridPen, new Point(x, area.Top), new Point(x, area.Bottom));
            FormattedText label = new(
                temperature.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                regular,
                10,
                muted,
                pixelsPerDip);
            drawingContext.DrawText(label, new Point(x - label.Width / 2, area.Bottom + 4));
        }

        FormattedText axis = new(
            L.T("температура, °C", "temperature, °C"),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            regular,
            10,
            muted,
            pixelsPerDip);
        drawingContext.DrawText(axis, new Point(width - axis.Width - 6, area.Bottom + 4));

        FormattedText maxLabel = new(
            L.T("макс. скорость 100 %", "max speed 100 %"),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            regular,
            10.5,
            muted,
            pixelsPerDip);
        drawingContext.DrawText(maxLabel, new Point(width - maxLabel.Width - 6, 2));

        if (Points == null || Points.Count == 0)
        {
            FormattedText empty = new(
                L.T("Нажмите дважды, чтобы добавить точку", "Double-click to add a point"),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                regular,
                11,
                muted,
                pixelsPerDip);
            drawingContext.DrawText(empty, new Point(area.Left + (area.Width - empty.Width) / 2, area.Top + area.Height / 2 - empty.Height / 2));
            return;
        }

        List<ViewModels.EditablePoint> orderedPoints = Points.OrderBy(point => point.Temperature).ToList();
        StreamGeometry areaGeometry = new();
        using (StreamGeometryContext context = areaGeometry.Open())
        {
            context.BeginFigure(new Point(ToScreen(area, orderedPoints[0].Temperature, orderedPoints[0].Fraction).X, area.Bottom), true, true);
            foreach (ViewModels.EditablePoint point in orderedPoints)
            {
                context.LineTo(ToScreen(area, point.Temperature, point.Fraction), true, false);
            }

            context.LineTo(new Point(ToScreen(area, orderedPoints[^1].Temperature, orderedPoints[^1].Fraction).X, area.Bottom), true, false);
        }

        areaGeometry.Freeze();
        drawingContext.DrawGeometry(new SolidColorBrush(Color.FromArgb(38, 56, 189, 248)), null, areaGeometry);

        StreamGeometry lineGeometry = new();
        using (StreamGeometryContext context = lineGeometry.Open())
        {
            context.BeginFigure(ToScreen(area, orderedPoints[0].Temperature, orderedPoints[0].Fraction), false, false);
            for (int index = 1; index < orderedPoints.Count; index++)
            {
                context.LineTo(ToScreen(area, orderedPoints[index].Temperature, orderedPoints[index].Fraction), true, false);
            }
        }

        lineGeometry.Freeze();
        drawingContext.DrawGeometry(null, new Pen(accent, 2), lineGeometry);

        foreach (ViewModels.EditablePoint point in orderedPoints)
        {
            Point screen = ToScreen(area, point.Temperature, point.Fraction);
            bool active = ReferenceEquals(point, _dragging) || ReferenceEquals(point, _hover);
            Brush fill = active ? Brushes.White : accent;
            drawingContext.DrawEllipse(fill, new Pen(new SolidColorBrush(Color.FromRgb(0x0B, 0x11, 0x17)), 1.5), screen, active ? 6.5 : 5, active ? 6.5 : 5);
        }
    }
}
