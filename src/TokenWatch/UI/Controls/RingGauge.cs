using System;
using System.Windows;
using System.Windows.Media;

namespace TokenWatch;

public sealed class RingGauge : FrameworkElement
{
    public double Outer { get; private set; }
    public double? Inner { get; private set; }
    public bool ShowInner => Inner.HasValue;
    public Brush Accent { get; set; } = Theme.Paint("Gpt");
    public Brush SecondaryAccent { get; set; } = Theme.Paint("GptSoft");
    Brush? innerOverride;

    public void Update(double? weekly, double? shortWindow, string description, Brush? innerWarning = null)
    {
        Outer = Math.Clamp(weekly ?? 0, 0, 1);
        Inner = shortWindow.HasValue ? Math.Clamp(shortWindow.Value, 0, 1) : null;
        innerOverride = innerWarning;
        ToolTip = description;
        System.Windows.Automation.AutomationProperties.SetName(this, description);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        double radius = Math.Min(center.X, center.Y);
        if (radius < 18) return;

        if (Inner is { } innerVal)
        {
            // Dual-window mode: refined outer weekly ring + crisp breathing gap + lighter inner short-window ring.
            Draw(radius - 4.0, 7.5, Outer, Accent);
            Draw(radius - 14.5, 5.5, innerVal, innerOverride ?? SecondaryAccent);
        }
        else
        {
            // Single-window mode (e.g. GPT ProLite): one crisp, iconic ring with generous inner space.
            Draw(radius - 4.5, 8.5, Outer, Accent);
        }

        void Draw(double r, double width, double value, Brush brush)
        {
            dc.DrawEllipse(null, new Pen(Theme.Paint("Track"), width), center, r, r);
            if (value <= 0) return;
            var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (value >= 0.9999)
            {
                dc.DrawEllipse(null, pen, center, r, r);
                return;
            }
            double angle = value * Math.Tau;
            var end = new Point(center.X + r * Math.Sin(angle), center.Y - r * Math.Cos(angle));
            var arc = new StreamGeometry();
            using (var path = arc.Open())
            {
                path.BeginFigure(new Point(center.X, center.Y - r), false, false);
                path.ArcTo(end, new Size(r, r), 0, value > .5, SweepDirection.Clockwise, true, false);
            }
            arc.Freeze();
            dc.DrawGeometry(null, pen, arc);
        }
    }
}
