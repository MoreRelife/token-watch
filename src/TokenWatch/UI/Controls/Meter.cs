using System;
using System.Windows;
using System.Windows.Media;

namespace TokenWatch;

public sealed class Meter : FrameworkElement
{
    double ratio;
    public double Value { get => ratio; set { ratio = Math.Clamp(value, 0, 1); InvalidateVisual(); } }
    public Brush Fill { get; set; } = Theme.Paint("Gpt");
    public Brush Track { get; set; } = Theme.Paint("Track");
    public double? Target { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        var r = ActualHeight / 2;
        dc.DrawRoundedRectangle(Track, null, new Rect(RenderSize), r, r);
        if (ratio > 0 && ActualWidth > 0)
        {
            double fillW = Math.Max(ActualHeight, ActualWidth * ratio);
            fillW = Math.Min(fillW, ActualWidth);
            dc.DrawRoundedRectangle(Fill, null, new Rect(0, 0, fillW, ActualHeight), r, r);
        }
        if (Target is double marker && ActualWidth > 4)
        {
            var x = Math.Clamp(marker * ActualWidth, 1.5, ActualWidth - 1.5);
            var markerBrush = new SolidColorBrush(Color.FromArgb(145, 29, 29, 31));
            markerBrush.Freeze();
            dc.DrawRoundedRectangle(markerBrush, null, new Rect(x - 0.75, -1.5, 1.5, ActualHeight + 3), 0.75, 0.75);
        }
    }
}
