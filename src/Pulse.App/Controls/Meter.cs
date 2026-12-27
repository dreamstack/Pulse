using System.Windows;
using System.Windows.Media;

namespace Pulse.App.Controls;

internal sealed class Meter : FrameworkElement
{
    private static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register("TrackBrush", typeof(Brush),
        typeof(Meter), new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));
    private IReadOnlyList<(double Value, string Brush)> segments = [];
    private double maximum;

    public Meter(double height)
    {
        Height = height;
        Ui.Color(this, TrackBrushProperty, "Border");
        IsHitTestVisible = false;
        Focusable = false;
    }

    public void Set(double? value, double? total, string brush = "Mint") =>
        Set(value is >= 0 ? [(value.Value, brush)] : [], total ?? 0);

    public void Set(IReadOnlyList<(double Value, string Brush)> items, double total)
    {
        if (maximum == total && segments.SequenceEqual(items))
            return;
        maximum = total;
        segments = items;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        double radius = Math.Min(5, ActualHeight / 3);
        var track = new Rect(0, 0, ActualWidth, ActualHeight);
        var shape = new RectangleGeometry(track, radius, radius);
        drawing.DrawGeometry((Brush)GetValue(TrackBrushProperty), null, shape);
        if (maximum <= 0)
            return;

        drawing.PushClip(shape);
        double left = 0;
        foreach (var item in segments)
        {
            double size = Math.Clamp(ActualWidth * item.Value / maximum, 0, ActualWidth - left);
            drawing.DrawRectangle(Ui.Brush(this, item.Brush), null, new Rect(left, 0, size, ActualHeight));
            left += size;
        }
        drawing.Pop();
    }
}
