using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CaptMate.Core.S57;

namespace CaptMate.App.Controls;

public sealed class ChartCanvas : FrameworkElement
{
    private Point _pan;
    private Point _dragStart;
    private bool _dragging;
    private double _zoom = 1;
    private GeoBounds _bounds = new(-180, -85, 180, 85);

    public static readonly DependencyProperty ChartProperty =
        DependencyProperty.Register(nameof(Chart), typeof(ChartDataset), typeof(ChartCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnChartChanged));

    public ChartDataset? Chart
    {
        get => (ChartDataset?)GetValue(ChartProperty);
        set => SetValue(ChartProperty, value);
    }

    public event EventHandler<FeatureObject>? FeatureSelected;

    public ChartCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    private static void OnChartChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (ChartCanvas)d;
        control._zoom = 1;
        control._pan = new Point();
        if (control.Chart is not null)
            control._bounds = GeoBounds.FromPoints(control.Chart.SpatialObjects.Values.SelectMany(s => s.Coordinates));
        control.InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(218, 232, 231)), null, new Rect(RenderSize));
        if (Chart is null || Chart.SpatialObjects.Count == 0)
        {
            DrawLabel(dc, "Open an S-57 ENC cell to display chart data", new Point(20, 24));
            return;
        }

        var water = new SolidColorBrush(Color.FromRgb(218, 232, 231));
        var coast = new Pen(new SolidColorBrush(Color.FromRgb(54, 91, 88)), 1.2);
        foreach (var feature in Chart.Features.Values)
        {
            var points = Chart.BuildGeometry(feature);
            if (points.Count == 0) continue;
            var screen = points.Select(ToScreen).ToArray();
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(screen[0], feature.Frid.Primitive == 3, false);
                if (screen.Length > 1) ctx.PolyLineTo(screen.Skip(1).ToArray(), true, true);
            }
            geometry.Freeze();
            var brush = feature.Frid.Primitive == 3 ? new SolidColorBrush(Color.FromArgb(65, 235, 190, 90)) : null;
            dc.DrawGeometry(brush, coast, geometry);
            if (feature.Frid.Primitive == 1)
                dc.DrawEllipse(Brushes.DarkSlateBlue, null, screen[0], 2.5, 2.5);
        }
        DrawLabel(dc, "Wheel: zoom   ·   Drag: pan   ·   Click: inspect", new Point(12, 12));
    }

    public void FocusFeature(FeatureObject feature)
    {
        var points = Chart?.BuildGeometry(feature);
        if (points is null || points.Count == 0) return;
        var center = points[points.Count / 2];
        var screen = ToScreen(center);
        _pan = new Point(_pan.X + ActualWidth / 2 - screen.X, _pan.Y + ActualHeight / 2 - screen.Y);
        InvalidateVisual();
    }

    private Point ToScreen(GeoCoordinate coordinate)
    {
        var width = Math.Max(ActualWidth, 1);
        var height = Math.Max(ActualHeight, 1);
        var spanX = Math.Max(_bounds.MaxLongitude - _bounds.MinLongitude, 0.01);
        var spanY = Math.Max(_bounds.MaxLatitude - _bounds.MinLatitude, 0.01);
        var scale = Math.Min(width / spanX, height / spanY) * 0.9 * _zoom;
        var x = (coordinate.Longitude - (_bounds.MinLongitude + _bounds.MaxLongitude) / 2) * scale + width / 2 + _pan.X;
        var y = -((coordinate.Latitude - (_bounds.MinLatitude + _bounds.MaxLatitude) / 2) * scale) + height / 2 + _pan.Y;
        return new Point(x, y);
    }

    private static void DrawLabel(DrawingContext dc, string text, Point origin)
    {
        var formatted = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.DarkSlateGray,
            VisualTreeHelper.GetDpi(Application.Current.MainWindow).PixelsPerDip);
        dc.DrawText(formatted, origin);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var cursor = e.GetPosition(this);
        var oldZoom = _zoom;
        _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.2 : 1 / 1.2), 0.2, 80);
        var factor = _zoom / oldZoom;
        _pan = new Point(cursor.X - (cursor.X - _pan.X) * factor, cursor.Y - (cursor.Y - _pan.Y) * factor);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _dragging = true;
        _dragStart = e.GetPosition(this);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_dragging || e.LeftButton != MouseButtonState.Pressed) return;
        var point = e.GetPosition(this);
        _pan = new Point(_pan.X + point.X - _dragStart.X, _pan.Y + point.Y - _dragStart.Y);
        _dragStart = point;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        var click = e.GetPosition(this);
        if (Chart is null) return;
        FeatureObject? closest = null;
        var best = 18.0;
        foreach (var feature in Chart.Features.Values)
        {
            foreach (var coordinate in Chart.BuildGeometry(feature))
            {
                var point = ToScreen(coordinate);
                var distance = (point - click).Length;
                if (distance < best) { best = distance; closest = feature; }
            }
        }
        if (closest is not null) FeatureSelected?.Invoke(this, closest);
    }
}
