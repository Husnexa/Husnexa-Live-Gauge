using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using HusnexaLiveGauge.Services;

namespace HusnexaLiveGauge.Controls;

/// <summary>Stacked bar chart: download (cyan) with upload (purple) on top, one bar per day / week / month.</summary>
public sealed class BarChart : FrameworkElement
{
    private List<(string label, long down, long up)> _bars = new();

    public void SetData(List<(string label, long down, long up)> bars)
    {
        _bars = bars;
        InvalidateVisual();
    }

    private FormattedText Text(string s, double size, Brush brush) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>Rounds the top of the scale up to a tidy 1 / 2 / 5 × 10ⁿ step.</summary>
    private static double NiceMax(double v)
    {
        if (v <= 0) return 1;
        double pow = Math.Pow(10, Math.Floor(Math.Log10(v)));
        double f = v / pow;
        double nice = f <= 1 ? 1 : f <= 2 ? 2 : f <= 5 ? 5 : 10;
        return nice * pow;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 80 || h < 60) return;

        const double left = 58, bottom = 24, top = 14;
        double plotW = w - left - 6, plotH = h - bottom - top;

        double max = NiceMax(_bars.Count == 0 ? 0 : _bars.Max(b => (double)(b.down + b.up)));
        var gridPen = new Pen(new SolidColorBrush(Palette.Border2) { Opacity = 0.6 }, 1);

        for (int i = 0; i <= 4; i++)
        {
            double y = top + plotH - plotH * i / 4.0;
            double yy = Math.Round(y) + 0.5;
            dc.DrawLine(gridPen, new Point(left, yy), new Point(w - 6, yy));
            var lbl = Text(Fmt.Bytes(max * i / 4.0), 10, Palette.Text3Brush);
            dc.DrawText(lbl, new Point(left - 8 - lbl.Width, y - lbl.Height / 2));
        }

        if (_bars.Count == 0) return;

        double slot = plotW / _bars.Count;
        double barW = Math.Max(4, Math.Min(46, slot * 0.62));
        int labelEvery = Math.Max(1, (int)Math.Ceiling(60 / slot));

        var downBrush = new LinearGradientBrush(Color.FromRgb(0x22, 0xD3, 0xEE), Palette.Cyan, 90);
        var upBrush = new LinearGradientBrush(Color.FromRgb(0xA7, 0x8B, 0xFA), Palette.Purple, 90);

        for (int i = 0; i < _bars.Count; i++)
        {
            var b = _bars[i];
            double x = left + slot * i + (slot - barW) / 2;
            double downH = plotH * b.down / max;
            double upH = plotH * b.up / max;
            double yBase = top + plotH;

            if (downH >= 0.5) dc.DrawRoundedRectangle(downBrush, null, new Rect(x, yBase - downH, barW, downH), 2, 2);
            if (upH >= 0.5) dc.DrawRoundedRectangle(upBrush, null, new Rect(x, yBase - downH - upH, barW, upH), 2, 2);

            if (i % labelEvery == 0 || i == _bars.Count - 1)
            {
                var l = Text(b.label, 10, Palette.Text2Brush);
                dc.DrawText(l, new Point(x + barW / 2 - l.Width / 2, h - bottom + 6));
            }

            if (_bars.Count <= 14 && b.down + b.up > 0)
            {
                var v = Text(Fmt.Bytes(b.down + b.up), 9, Palette.Text2Brush);
                dc.DrawText(v, new Point(x + barW / 2 - v.Width / 2, yBase - downH - upH - v.Height - 2));
            }
        }
    }
}
