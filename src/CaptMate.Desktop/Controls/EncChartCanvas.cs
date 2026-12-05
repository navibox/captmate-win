using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CaptMate.Core.S57;

namespace CaptMate.Desktop.Controls;

public sealed class ChartCanvas : FrameworkElement
{
    private Point _pan;
    private Point _dragStart;
    private bool _dragging;
    private bool _dragMoved;
    private double _zoom = 1;
    private readonly HashSet<ushort> _hiddenLayers = [];
    private double _minX = -20037508.34, _maxX = 20037508.34;
    private double _minY = -20037508.34, _maxY = 20037508.34;

    public static readonly DependencyProperty ChartProperty =
        DependencyProperty.Register(nameof(Chart), typeof(ChartDataset), typeof(ChartCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnChartChanged));

    public ChartDataset? Chart
    {
        get => (ChartDataset?)GetValue(ChartProperty);
        set => SetValue(ChartProperty, value);
    }

    public static readonly DependencyProperty ColorSchemeProperty =
        DependencyProperty.Register(nameof(ColorScheme), typeof(S52ColorScheme), typeof(ChartCanvas),
            new FrameworkPropertyMetadata(S52ColorScheme.Day, FrameworkPropertyMetadataOptions.AffectsRender));

    public S52ColorScheme ColorScheme
    {
        get => (S52ColorScheme)GetValue(ColorSchemeProperty);
        set => SetValue(ColorSchemeProperty, value);
    }

    public static readonly DependencyProperty DisplaySettingsProperty =
        DependencyProperty.Register(nameof(DisplaySettings), typeof(S52DisplaySettings), typeof(ChartCanvas),
            new FrameworkPropertyMetadata(S52DisplaySettings.Default, FrameworkPropertyMetadataOptions.AffectsRender));

    public S52DisplaySettings DisplaySettings
    {
        get => (S52DisplaySettings)GetValue(DisplaySettingsProperty);
        set => SetValue(DisplaySettingsProperty, value);
    }

    /// <summary>
    /// Optional explicit chart-scale denominator (for example 50,000 for 1:50,000).
    /// Zero automatically derives the physical scale from the current viewport and
    /// Web-Mercator latitude so SCAMIN remains active without host-supplied scale.
    /// </summary>
    public static readonly DependencyProperty DisplayScaleDenominatorProperty =
        DependencyProperty.Register(nameof(DisplayScaleDenominator), typeof(long), typeof(ChartCanvas),
            new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsRender));

    public long DisplayScaleDenominator
    {
        get => (long)GetValue(DisplayScaleDenominatorProperty);
        set
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException(nameof(value));
            SetValue(DisplayScaleDenominatorProperty, value);
        }
    }

    private bool IsFeatureVisible(FeatureObject feature)
    {
        var scale = DisplayScaleDenominator > 0
            ? DisplayScaleDenominator
            : CalculateAutomaticDisplayScaleDenominator();
        return scale <= 0 || S52Portrayal.IsVisibleAtScale(feature, scale);
    }

    private long CalculateAutomaticDisplayScaleDenominator()
    {
        var viewScale = GetViewScale();
        if (!double.IsFinite(viewScale) || viewScale <= 0) return 0;

        const double earthRadiusMetres = 6378137.0;
        var centreNorthing = (_minY + _maxY) / 2;
        var centreLatitude = (2 * Math.Atan(Math.Exp(centreNorthing / earthRadiusMetres)) -
            Math.PI / 2) * 180 / Math.PI;
        return S52DisplayScaleCalculator.CalculateDisplayScaleDenominator(
            1 / viewScale, centreLatitude);
    }

    private double GetViewScale()
    {
        var width = Math.Max(ActualWidth, 1);
        var height = Math.Max(ActualHeight, 1);
        var spanX = Math.Max(_maxX - _minX, 1);
        var spanY = Math.Max(_maxY - _minY, 1);
        return Math.Min(width / spanX, height / spanY) * 0.9 * _zoom;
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
        control._hiddenLayers.Clear();
        if (control.Chart is not null)
        {
            var projected = control.Chart.SpatialObjects.Values.SelectMany(s => s.Coordinates)
                .Select(CoordinateTransform.ToWebMercator).ToArray();
            if (projected.Length > 0)
            {
                control._minX = projected.Min(p => p.X); control._maxX = projected.Max(p => p.X);
                control._minY = projected.Min(p => p.Y); control._maxY = projected.Max(p => p.Y);
                if (Math.Abs(control._maxX - control._minX) < 1) { control._minX -= 500; control._maxX += 500; }
                if (Math.Abs(control._maxY - control._minY) < 1) { control._minY -= 500; control._maxY += 500; }
            }
        }
        control.InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var backgroundArgb = S52Portrayal.GetBackgroundArgb(ColorScheme);
        var background = Color.FromArgb((byte)(backgroundArgb >> 24), (byte)(backgroundArgb >> 16),
            (byte)(backgroundArgb >> 8), (byte)backgroundArgb);
        dc.DrawRectangle(new SolidColorBrush(background), null, new Rect(RenderSize));
        if (Chart is null || Chart.SpatialObjects.Count == 0)
        {
            DrawLabel(dc, "Open an S-57 ENC cell to display chart data", new Point(20, 24));
            return;
        }

        foreach (var feature in Chart.Features.Values
                     .Where(feature => !_hiddenLayers.Contains(feature.Frid.ObjectClass) && IsFeatureVisible(feature))
                     .OrderBy(feature => S52Portrayal.Resolve(feature, ColorScheme, DisplaySettings).DisplayPriority))
        {
            var parts = Chart.BuildGeometryParts(feature)
                .Select(part => part.Select(ToScreen).ToArray()).Where(part => part.Length > 0).ToArray();
            if (parts.Length == 0) continue;
            var style = S52Portrayal.Resolve(feature, ColorScheme, DisplaySettings);
            var lineColor = Color.FromArgb((byte)(style.LineArgb >> 24), (byte)(style.LineArgb >> 16),
                (byte)(style.LineArgb >> 8), (byte)style.LineArgb);
            var fillColor = Color.FromArgb((byte)(style.FillArgb >> 24), (byte)(style.FillArgb >> 16),
                (byte)(style.FillArgb >> 8), (byte)style.FillArgb);
            var symbolColor = Color.FromArgb((byte)(style.SymbolArgb >> 24), (byte)(style.SymbolArgb >> 16),
                (byte)(style.SymbolArgb >> 8), (byte)style.SymbolArgb);
            var geometry = new StreamGeometry { FillRule = FillRule.EvenOdd };
            using (var ctx = geometry.Open())
            {
                foreach (var screen in parts)
                {
                    ctx.BeginFigure(screen[0], feature.Frid.Primitive == 3, feature.Frid.Primitive == 3);
                    if (screen.Length > 1) ctx.PolyLineTo(screen.Skip(1).ToArray(), true, true);
                }
            }
            geometry.Freeze();
            var fill = style.FillArgb >> 24 == 0 ? null : new SolidColorBrush(fillColor);
            var pen = style.LineArgb >> 24 == 0 ? null : new Pen(new SolidColorBrush(lineColor), style.LineWidth);
            dc.DrawGeometry(fill, pen, geometry);
            if (style.SymbolRadius > 0 && style.SymbolShape != S52SymbolShape.None)
                foreach (var screen in parts)
                    DrawFeatureSymbol(dc, screen[0], style.SymbolShape, style.SymbolRadius,
                        new SolidColorBrush(symbolColor));
        }
        DrawLabel(dc, "Wheel: zoom   ·   Drag: pan   ·   Click: inspect", new Point(12, 12));
    }

    public void SetLayerVisibility(ushort objectClass, bool visible)
    {
        if (visible) _hiddenLayers.Remove(objectClass);
        else _hiddenLayers.Add(objectClass);
        InvalidateVisual();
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
        var projected = CoordinateTransform.ToWebMercator(coordinate);
        var scale = GetViewScale();
        var x = (projected.X - (_minX + _maxX) / 2) * scale + width / 2 + _pan.X;
        var y = -((projected.Y - (_minY + _maxY) / 2) * scale) + height / 2 + _pan.Y;
        return new Point(x, y);
    }

    private static void DrawFeatureSymbol(
        DrawingContext dc, Point center, S52SymbolShape shape, double radius, Brush brush)
    {
        if (shape == S52SymbolShape.Circle)
        {
            dc.DrawEllipse(brush, null, center, radius, radius);
            return;
        }

        Point[] points = shape switch
        {
            S52SymbolShape.Star => Enumerable.Range(0, 10)
                .Select(index =>
                {
                    var angle = -Math.PI / 2 + index * Math.PI / 5;
                    var distance = index % 2 == 0 ? radius : radius * 0.42;
                    return new Point(center.X + Math.Cos(angle) * distance,
                        center.Y + Math.Sin(angle) * distance);
                }).ToArray(),
            S52SymbolShape.Cross =>
            [
                new(center.X - radius * 0.32, center.Y - radius),
                new(center.X + radius * 0.32, center.Y - radius),
                new(center.X + radius * 0.32, center.Y - radius * 0.32),
                new(center.X + radius, center.Y - radius * 0.32),
                new(center.X + radius, center.Y + radius * 0.32),
                new(center.X + radius * 0.32, center.Y + radius * 0.32),
                new(center.X + radius * 0.32, center.Y + radius),
                new(center.X - radius * 0.32, center.Y + radius),
                new(center.X - radius * 0.32, center.Y + radius * 0.32),
                new(center.X - radius, center.Y + radius * 0.32),
                new(center.X - radius, center.Y - radius * 0.32),
                new(center.X - radius * 0.32, center.Y - radius * 0.32)
            ],
            S52SymbolShape.Diamond =>
            [
                new(center.X, center.Y - radius),
                new(center.X + radius, center.Y),
                new(center.X, center.Y + radius),
                new(center.X - radius, center.Y)
            ],
            _ => []
        };
        if (points.Length == 0) return;

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(points[0], isFilled: true, isClosed: true);
            if (points.Length > 1) context.PolyLineTo(points.Skip(1).ToArray(), isStroked: true, isSmoothJoin: true);
        }
        geometry.Freeze();
        dc.DrawGeometry(brush, new Pen(brush, 0.7), geometry);
    }

    private void DrawLabel(DrawingContext dc, string text, Point origin)
    {
        var formatted = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.DarkSlateGray,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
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
        _dragMoved = false;
        _dragStart = e.GetPosition(this);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_dragging || e.LeftButton != MouseButtonState.Pressed) return;
        var point = e.GetPosition(this);
        if ((point - _dragStart).Length > 3) _dragMoved = true;
        _pan = new Point(_pan.X + point.X - _dragStart.X, _pan.Y + point.Y - _dragStart.Y);
        _dragStart = point;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        if (_dragMoved) return;
        var click = e.GetPosition(this);
        if (Chart is null) return;
        FeatureObject? closest = null;
        var best = 18.0;
        foreach (var feature in Chart.Features.Values)
        {
            if (_hiddenLayers.Contains(feature.Frid.ObjectClass) || !IsFeatureVisible(feature)) continue;
            var distance = DistanceToFeature(feature, click);
            if (distance < best) { best = distance; closest = feature; }
        }
        if (closest is not null) FeatureSelected?.Invoke(this, closest);
    }

    private double DistanceToFeature(FeatureObject feature, Point click)
    {
        var parts = Chart!.BuildGeometryParts(feature)
            .Select(part => part.Select(ToScreen).ToArray())
            .Where(part => part.Length > 0).ToArray();
        if (parts.Length == 0) return double.PositiveInfinity;

        // Apply the even-odd rule across all rings, matching the renderer. Keep
        // each ring independent when measuring its boundary so disconnected
        // edges are never treated as an artificial connecting segment.
        if (feature.Frid.Primitive == 3 &&
            parts.Count(part => part.Length >= 3 && IsInsidePolygon(click, part)) % 2 == 1)
            return 0;

        var best = double.PositiveInfinity;
        foreach (var points in parts)
        {
            best = Math.Min(best, points.Min(point => (point - click).Length));
            for (var i = 1; i < points.Length; i++)
                best = Math.Min(best, DistanceToSegment(click, points[i - 1], points[i]));
            if (feature.Frid.Primitive == 3 && points.Length > 2)
                best = Math.Min(best, DistanceToSegment(click, points[^1], points[0]));
        }
        return best;
    }

    private static double DistanceToSegment(Point point, Point start, Point end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared <= double.Epsilon) return (point - start).Length;
        var projection = Math.Clamp(((point.X - start.X) * dx + (point.Y - start.Y) * dy) /
                                    lengthSquared, 0, 1);
        var nearest = new Point(start.X + projection * dx, start.Y + projection * dy);
        return (point - nearest).Length;
    }

    private static bool IsInsidePolygon(Point point, IReadOnlyList<Point> polygon)
    {
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var a = polygon[i];
            var b = polygon[j];
            if ((a.Y > point.Y) != (b.Y > point.Y) &&
                point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }
}
