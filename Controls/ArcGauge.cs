using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace HusnexaLiveGauge.Controls;

/// <summary>A 270° arc gauge with a gradient fill, tick marks and a big centre read-out.</summary>
public sealed class ArcGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(ArcGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnavailableProperty = DependencyProperty.Register(
        nameof(Unavailable), typeof(bool), typeof(ArcGauge),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public bool Unavailable
    {
        get => (bool)GetValue(UnavailableProperty);
        set => SetValue(UnavailableProperty, value);
    }

    public ArcGauge()
    {
        Effect = new DropShadowEffect
        {
            Color = Palette.Cyan,
            BlurRadius = 18,
            ShadowDepth = 0,
            Opacity = 0.28,
        };
        SnapsToDevicePixels = false;
    }

    /// <summary>Glide to a new value instead of jumping.</summary>
    public void SetTarget(double value)
    {
        value = Math.Clamp(value, 0, 100);
        var anim = new DoubleAnimation(value, TimeSpan.FromMilliseconds(650))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        BeginAnimation(ValueProperty, anim);
    }

    private const double StartAngle = 135;
    private const double SweepTotal = 270;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        double size = Math.Min(w, h);
        if (size < 20) return;

        var c = new Point(w / 2, h / 2);
        double thick = Math.Max(8, size * 0.085);
        double r = size / 2 - thick / 2 - 3;

        // tick marks just inside the track
        double tickOuter = r - thick / 2 - 5;
        double tickInner = tickOuter - 5;
        var tickPen = new Pen(Palette.TickBrush, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        for (int i = 0; i <= 10; i++)
        {
            double a = Rad(StartAngle + SweepTotal * i / 10.0);
            dc.DrawLine(tickPen,
                new Point(c.X + tickInner * Math.Cos(a), c.Y + tickInner * Math.Sin(a)),
                new Point(c.X + tickOuter * Math.Cos(a), c.Y + tickOuter * Math.Sin(a)));
        }

        var trackPen = new Pen(Palette.TrackBrush, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, trackPen, Arc(c, r, StartAngle, SweepTotal));

        double v = Unavailable ? 0 : Math.Clamp(Value, 0, 100);
        if (v > 0.4)
        {
            var pen = new Pen(Palette.ForLevel(v), thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawGeometry(null, pen, Arc(c, r, StartAngle, SweepTotal * v / 100.0));
        }

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        string main = Unavailable ? "N/A" : Math.Round(v).ToString("0", CultureInfo.InvariantCulture);
        var big = new FormattedText(main, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            size * (Unavailable ? 0.20 : 0.27), Palette.TextBrush, dpi);

        if (Unavailable)
        {
            dc.DrawText(big, new Point(c.X - big.Width / 2, c.Y - big.Height / 2));
        }
        else
        {
            var pct = new FormattedText("%", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                size * 0.11, Palette.Text2Brush, dpi);
            double total = big.Width + 3 + pct.Width;
            double x0 = c.X - total / 2;
            dc.DrawText(big, new Point(x0, c.Y - big.Height / 2 - 2));
            dc.DrawText(pct, new Point(x0 + big.Width + 3, c.Y - big.Height / 2 + big.Height * 0.18));
        }
    }

    private static double Rad(double deg) => deg * Math.PI / 180.0;

    private static Geometry Arc(Point c, double r, double startDeg, double sweepDeg)
    {
        sweepDeg = Math.Min(sweepDeg, 359.9);
        var start = new Point(c.X + r * Math.Cos(Rad(startDeg)), c.Y + r * Math.Sin(Rad(startDeg)));
        var end = new Point(c.X + r * Math.Cos(Rad(startDeg + sweepDeg)), c.Y + r * Math.Sin(Rad(startDeg + sweepDeg)));

        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(start, false, false);
            ctx.ArcTo(end, new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }
}
