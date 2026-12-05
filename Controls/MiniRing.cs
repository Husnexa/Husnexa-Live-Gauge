using System;
using System.Windows;
using System.Windows.Media;

namespace HusnexaLiveGauge.Controls;

/// <summary>A tiny 270° ring (0-100) for the widget; colour follows the load.</summary>
public sealed class MiniRing : FrameworkElement
{
    public double Value { get; set; }

    public void Set(double v)
    {
        Value = v;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size < 8) return;

        double thick = Math.Max(2.5, size * 0.14);
        double r = size / 2 - thick / 2 - 0.5;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);

        dc.DrawGeometry(null, new Pen(Palette.TrackBrush, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, r, 270));

        double v = Math.Clamp(Value, 0, 100);
        if (v > 0.5)
            dc.DrawGeometry(null, new Pen(Palette.ForLevel(v), thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, r, 270 * v / 100));
    }

    private static Geometry Arc(Point c, double r, double sweep)
    {
        const double start = 135;
        sweep = Math.Min(sweep, 359.9);
        Point At(double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(At(start), false, false);
            ctx.ArcTo(At(start + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }
}
