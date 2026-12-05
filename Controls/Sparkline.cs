using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace HusnexaLiveGauge.Controls;

/// <summary>A scrolling live line chart holding the last 60 samples (about one minute).</summary>
public sealed class Sparkline : FrameworkElement
{
    private readonly double[] _v = new double[60];
    private bool _started;

    /// <summary>Line / fill colour.</summary>
    public Color LineColor { get; set; } = Palette.Cyan;

    /// <summary>Fixed top of the scale (e.g. 100 for percentages). 0 = auto-scale.</summary>
    public double FixedMax { get; set; }

    /// <summary>Smallest top of the scale when auto-scaling, so tiny noise doesn't fill the chart.</summary>
    public double AutoFloor { get; set; } = 1;

    /// <summary>Glowing area graph: bright line, deep gradient fill, drop lines, round markers, glowing baseline.</summary>
    public bool Neon { get; set; }

    private void RenderNeon(DrawingContext dc, double w, double h, double max)
    {
        var c = LineColor;
        Color A(byte a) => Color.FromArgb(a, c.R, c.G, c.B);
        var bright = Color.FromRgb((byte)Math.Min(255, c.R + 70), (byte)Math.Min(255, c.G + 70), (byte)Math.Min(255, c.B + 70));

        double baseY = h - 1.5;
        double step = w / (_v.Length - 1);
        Point P(int i) => new(i * step, baseY - Math.Clamp(_v[i] / max, 0, 1) * (baseY - 3));

        var area = new StreamGeometry();
        using (var ctx = area.Open())
        {
            ctx.BeginFigure(new Point(0, baseY), true, true);
            for (int i = 0; i < _v.Length; i++) ctx.LineTo(P(i), true, false);
            ctx.LineTo(new Point(w, baseY), true, false);
        }
        area.Freeze();

        var fill = new LinearGradientBrush(A(190), A(25), 90);
        dc.DrawGeometry(fill, null, area);

        // thin drop lines under every few samples (the "grid" look of the artwork)
        var dropPen = new Pen(new SolidColorBrush(A(70)), 0.8);
        for (int i = 4; i < _v.Length; i += 6)
            dc.DrawLine(dropPen, P(i), new Point(P(i).X, baseY));

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(P(0), false, false);
            for (int i = 1; i < _v.Length; i++) ctx.LineTo(P(i), true, true);
        }
        line.Freeze();
        double thick = Compact ? 1.5 : 2.2;
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(A(70)), thick * 3) { LineJoin = PenLineJoin.Round }, line);       // glow
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(bright), thick) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);

        // glowing baseline, fading out at both ends
        var baseBrush = new LinearGradientBrush(new GradientStopCollection
        {
            new GradientStop(A(0), 0), new GradientStop(bright, 0.5), new GradientStop(A(0), 1),
        }, 0);
        dc.DrawRectangle(baseBrush, null, new Rect(0, baseY - 0.5, w, 1.6));

        // markers on local peaks, and a bigger one on the newest sample
        double r = Compact ? 1.8 : 3;
        for (int i = 2; i < _v.Length - 2; i++)
        {
            if (_v[i] > _v[i - 1] && _v[i] >= _v[i + 1] && _v[i] > _v[i - 2] && _v[i] >= _v[i + 2] && i % 3 == 0)
            {
                dc.DrawEllipse(new SolidColorBrush(A(80)), null, P(i), r * 1.9, r * 1.9);
                dc.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(bright), 0.8), P(i), r, r);
            }
        }
        var head = P(_v.Length - 1);
        dc.DrawEllipse(new SolidColorBrush(A(90)), null, head, r * 2.4, r * 2.4);
        dc.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(bright), 1), head, r * 1.15, r * 1.15);
    }

    /// <summary>Slim version for the widget: no grid lines, thinner line, small head dot.</summary>
    public bool Compact { get; set; }

    public void Push(double value)
    {
        value = double.IsNaN(value) ? 0 : Math.Max(0, value);
        if (!_started)
        {
            // first reading: start the line at the real level instead of zero
            Array.Fill(_v, value);
            _started = true;
        }
        Array.Copy(_v, 1, _v, 0, _v.Length - 1);
        _v[^1] = value;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 10) return;

        double max = FixedMax > 0 ? FixedMax : Math.Max(AutoFloor, _v.Max() * 1.15);

        if (Neon) { RenderNeon(dc, w, h, max); return; }

        var gridPen = new Pen(new SolidColorBrush(Palette.Border2) { Opacity = 0.5 }, 1);
        if (Compact)
            dc.DrawRoundedRectangle(new SolidColorBrush(Palette.Bg5) { Opacity = 0.55 }, null, new Rect(0, 0, w, h), 3, 3);
        for (int i = 1; i <= 3 && !Compact; i++)
        {
            double y = Math.Round(h * i / 4.0) + 0.5;
            dc.DrawLine(gridPen, new Point(0, y), new Point(w, y));
        }

        double step = w / (_v.Length - 1);
        Point P(int i) => new(i * step, h - 1 - Math.Clamp(_v[i] / max, 0, 1) * (h - 3));

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(P(0), false, false);
            for (int i = 1; i < _v.Length; i++) ctx.LineTo(P(i), true, true);
        }
        line.Freeze();

        var fill = new StreamGeometry();
        using (var ctx = fill.Open())
        {
            ctx.BeginFigure(new Point(0, h), true, true);
            for (int i = 0; i < _v.Length; i++) ctx.LineTo(P(i), true, false);
            ctx.LineTo(new Point(w, h), true, false);
        }
        fill.Freeze();

        var fillBrush = new LinearGradientBrush(
            Color.FromArgb(90, LineColor.R, LineColor.G, LineColor.B),
            Color.FromArgb(0, LineColor.R, LineColor.G, LineColor.B), 90);
        dc.DrawGeometry(fillBrush, null, fill);

        dc.DrawGeometry(null,
            new Pen(new SolidColorBrush(LineColor), Compact ? 1.4 : 1.8) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
            line);

        // glowing head dot on the newest sample
        var head = P(_v.Length - 1);
        if (Compact)
        {
            dc.DrawEllipse(new SolidColorBrush(LineColor), null, head, 1.8, 1.8);
            return;
        }
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(70, LineColor.R, LineColor.G, LineColor.B)), null, head, 5, 5);
        dc.DrawEllipse(new SolidColorBrush(LineColor), null, head, 2.5, 2.5);
    }
}
