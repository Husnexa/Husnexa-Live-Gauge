using System.Windows;
using System.Windows.Media;

namespace HusnexaLiveGauge.Controls;

/// <summary>Husnexa colours for custom-drawn controls (mirrors Theme.xaml).</summary>
public static class Palette
{
    // neutral colours change with the Dark / Light theme (see Apply)
    public static Color Bg = Color.FromRgb(0x07, 0x0A, 0x12);
    public static Color Bg5 = Color.FromRgb(0x1F, 0x2A, 0x40);
    public static Color Border = Color.FromRgb(0x15, 0x1C, 0x2C);
    public static Color Border2 = Color.FromRgb(0x23, 0x2D, 0x42);
    public static Color Text = Color.FromRgb(0xF1, 0xF5, 0xF9);
    public static Color Text2 = Color.FromRgb(0xA3, 0xAE, 0xC0);
    public static Color Text3 = Color.FromRgb(0x7C, 0x89, 0x9D);
    public static readonly Color Cyan = Color.FromRgb(0x06, 0xB6, 0xD4);
    public static readonly Color Blue = Color.FromRgb(0x3B, 0x82, 0xF6);
    public static readonly Color Purple = Color.FromRgb(0x8B, 0x5C, 0xF6);
    public static readonly Color Green = Color.FromRgb(0x34, 0xD3, 0x99);
    public static readonly Color Amber = Color.FromRgb(0xF3, 0x9C, 0x12);
    public static readonly Color Red = Color.FromRgb(0xF8, 0x71, 0x71);

    // not frozen on purpose: Apply() recolours them in place and everything drawn with them follows
    private static readonly SolidColorBrush _bg = new(Bg), _track = new(Bg5), _text = new(Text),
        _text2 = new(Text2), _text3 = new(Text3), _tick = new(Border2);
    public static readonly Brush BgBrush = _bg;
    public static readonly Brush TrackBrush = _track;
    public static readonly Brush TextBrush = _text;
    public static readonly Brush Text2Brush = _text2;
    public static readonly Brush Text3Brush = _text3;
    public static readonly Brush TickBrush = _tick;

    public static bool IsLight { get; private set; }

    /// <summary>Switches the neutral colours (backgrounds, borders, text) to the Light or Dark set.</summary>
    public static void Apply(bool light)
    {
        IsLight = light;
        Bg = light ? Color.FromRgb(0xEE, 0xF2, 0xF7) : Color.FromRgb(0x07, 0x0A, 0x12);
        Bg5 = light ? Color.FromRgb(0xDC, 0xE4, 0xEE) : Color.FromRgb(0x1F, 0x2A, 0x40);
        Border = light ? Color.FromRgb(0xE2, 0xE8, 0xF0) : Color.FromRgb(0x15, 0x1C, 0x2C);
        Border2 = light ? Color.FromRgb(0xCB, 0xD5, 0xE1) : Color.FromRgb(0x23, 0x2D, 0x42);
        Text = light ? Color.FromRgb(0x0F, 0x17, 0x2A) : Color.FromRgb(0xF1, 0xF5, 0xF9);
        Text2 = light ? Color.FromRgb(0x47, 0x55, 0x69) : Color.FromRgb(0xA3, 0xAE, 0xC0);
        Text3 = light ? Color.FromRgb(0x64, 0x74, 0x8B) : Color.FromRgb(0x7C, 0x89, 0x9D);
        _bg.Color = Bg; _track.Color = Bg5; _text.Color = Text; _text2.Color = Text2; _text3.Color = Text3; _tick.Color = Border2;
    }

    public static readonly Brush Signature = Freeze(new LinearGradientBrush(
        new GradientStopCollection
        {
            new GradientStop(Cyan, 0),
            new GradientStop(Blue, 0.55),
            new GradientStop(Purple, 1),
        }, 0));

    public static readonly Brush WarnBrush = Freeze(new LinearGradientBrush(
        Color.FromRgb(0xFB, 0xBF, 0x24), Amber, 0));

    public static readonly Brush HotBrush = Freeze(new LinearGradientBrush(
        Amber, Red, 0));

    /// <summary>Signature gradient normally, amber when busy, red when maxed out.</summary>
    public static Brush ForLevel(double pct) => pct >= 90 ? HotBrush : pct >= 75 ? WarnBrush : Signature;

    public static Color ColorForLevel(double pct) => pct >= 90 ? Red : pct >= 75 ? Amber : Cyan;

    private static T Freeze<T>(T b) where T : Freezable
    {
        b.Freeze();
        return b;
    }
}
