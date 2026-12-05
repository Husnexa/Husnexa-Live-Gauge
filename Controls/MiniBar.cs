using System;
using System.Windows;
using System.Windows.Media;

namespace HusnexaLiveGauge.Controls;

/// <summary>A slim rounded progress bar (0-100) that changes colour as the load rises.</summary>
public sealed class MiniBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(MiniBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>When set, the bar always uses this brush instead of the load-based colour.</summary>
    public Brush? FixedBrush { get; set; }

    /// <summary>Fills upward from the bottom instead of left-to-right.</summary>
    public bool Vertical { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 2 || h < 2) return;

        if (Vertical)
        {
            double r = w / 2;
            dc.DrawRoundedRectangle(Palette.TrackBrush, null, new Rect(0, 0, w, h), r, r);
            double vv = Math.Clamp(Value, 0, 100);
            double fh = Math.Max(h * vv / 100.0, vv > 0 ? w : 0);
            if (fh < 1) return;
            dc.DrawRoundedRectangle(FixedBrush ?? Palette.ForLevel(vv), null, new Rect(0, h - Math.Min(fh, h), w, Math.Min(fh, h)), r, r);
            return;
        }

        double radius = h / 2;
        dc.DrawRoundedRectangle(Palette.TrackBrush, null, new Rect(0, 0, w, h), radius, radius);

        double v = Math.Clamp(Value, 0, 100);
        double fw = w * v / 100.0;
        if (fw < 1) return;
        fw = Math.Max(fw, h);

        var brush = FixedBrush ?? Palette.ForLevel(v);
        dc.DrawRoundedRectangle(brush, null, new Rect(0, 0, Math.Min(fw, w), h), radius, radius);
    }
}
