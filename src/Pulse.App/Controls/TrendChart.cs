using System.Windows;
using System.Windows.Media;
using Pulse.App.ViewModels;

namespace Pulse.App.Controls;

internal sealed class TrendChart : FrameworkElement
{
    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(nameof(LineBrush), typeof(Brush),
        typeof(TrendChart), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(nameof(GridBrush), typeof(Brush),
        typeof(TrendChart), new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    private TrendHistory.Series? series;
    private double maximum;
    private bool stale;

    public Brush LineBrush { get => (Brush)GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    public TrendChart(string name, string color, bool showGrid = true)
    {
        Ui.Name(this, name);
        Ui.Color(this, LineBrushProperty, color);
        if (showGrid)
            Ui.Color(this, GridBrushProperty, "GridLine");
        ClipToBounds = true;
        Focusable = false;
    }

    public void Update(TrendHistory.Series values, double? max, bool isStale)
    {
        double scale = max is > 0 ? max.Value : 0;
        if (ReferenceEquals(series, values) && maximum == scale && stale == isStale)
            return;
        series = values;
        maximum = scale;
        stale = isStale;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        double width = Math.Max(0, ActualWidth - 3);
        double height = Math.Max(0, ActualHeight - 3);
        if (width < 2 || height < 2)
            return;

        var grid = new Pen(GridBrush, 1);
        for (int division = 0; division <= 8; division++)
        {
            double x = 1.5 + width * division / 8;
            drawing.DrawLine(grid, new Point(x, 1.5), new Point(x, height + 1.5));
        }
        for (int division = 0; division <= 4; division++)
        {
            double y = 1.5 + height * division / 4;
            drawing.DrawLine(grid, new Point(1.5, y), new Point(width + 1.5, y));
        }

        if (series is not { Points.Count: > 0 } data || maximum <= 0)
            return;

        DateTimeOffset start = data.End - data.Duration;
        var segment = new List<Point>();
        var line = new Pen(LineBrush, 1.8) { LineJoin = PenLineJoin.Round };
        Brush? fill = Fill(LineBrush);
        if (stale)
            drawing.PushOpacity(0.56);
        foreach (var reading in data.Points)
        {
            if (reading.Value is not double value)
            {
                DrawSegment();
                continue;
            }

            double x = 1.5 + width * Math.Clamp((reading.Time - start) / data.Duration, 0, 1);
            double y = 1.5 + height * (1 - Math.Clamp(value / maximum, 0, 1));
            segment.Add(new Point(x, y));
        }
        DrawSegment();
        if (stale)
            drawing.Pop();

        void DrawSegment()
        {
            if (segment.Count == 0)
                return;

            var points = Decimate(segment);
            var stroke = new StreamGeometry();
            using (var context = stroke.Open())
            {
                context.BeginFigure(points[0], false, false);
                context.PolyLineTo(points, true, false);
            }
            drawing.DrawGeometry(null, line, stroke);

            if (fill is not null && points.Count > 1)
            {
                var area = new StreamGeometry();
                using (var context = area.Open())
                {
                    context.BeginFigure(new Point(points[0].X, height + 1.5), true, true);
                    context.PolyLineTo(points, true, false);
                    context.LineTo(new Point(points[^1].X, height + 1.5), true, false);
                }
                drawing.DrawGeometry(fill, null, area);
            }
            if (points.Count == 1 || points[^1].X >= width)
                drawing.DrawEllipse(LineBrush, null, points[^1], 2.7, 2.7);
            segment.Clear();
        }
    }

    // Keep the minimum and maximum of each horizontal pixel bucket in time order.
    private static List<Point> Decimate(List<Point> source)
    {
        if (source.Count < 3)
            return source;
        var result = new List<Point>(source.Count) { source[0] };
        int first = 0;
        while (first < source.Count)
        {
            int minimum = first;
            int maximum = first;
            int end = first + 1;
            while (end < source.Count && (int)source[end].X == (int)source[first].X)
            {
                if (source[end].Y < source[minimum].Y)
                    minimum = end;
                if (source[end].Y > source[maximum].Y)
                    maximum = end;
                end++;
            }
            result.Add(source[Math.Min(minimum, maximum)]);
            if (minimum != maximum)
                result.Add(source[Math.Max(minimum, maximum)]);
            first = end;
        }
        result.Add(source[^1]);
        return result;
    }

    private static Brush? Fill(Brush stroke)
    {
        if (SystemParameters.HighContrast || stroke is not SolidColorBrush solid)
            return null;
        var color = solid.Color;
        return new LinearGradientBrush(Color.FromArgb(92, color.R, color.G, color.B),
            Color.FromArgb(25, color.R, color.G, color.B), 90);
    }
}
