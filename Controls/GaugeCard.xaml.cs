using System.Windows.Controls;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace HusnexaLiveGauge.Controls;

public partial class GaugeCard : UserControl
{
    public GaugeCard()
    {
        InitializeComponent();
    }

    /// <summary>Temperature colour: green when cool, amber when warm, red when hot.</summary>
    public static Color TempColor(double c) => c >= 85 ? Palette.Red : c >= 70 ? Palette.Amber : Palette.Green;

    public string Title
    {
        get => TitleText.Text;
        set => TitleText.Text = value;
    }

    /// <summary>
    /// Pushes a new reading. A null percentage shows "N/A". The badge (top right) shows the temperature when one
    /// is available, otherwise <paramref name="badge"/> (or <paramref name="tempHint"/> when given and there is no temperature).
    /// </summary>
    public void Update(double? pct, string badge, string line1, string line2, string line3 = "",
        double? tempC = null, string? tempHint = null)
    {
        if (tempC is not null)
        {
            BadgeText.Text = $"TEMP  {tempC.Value:0}°C";
            BadgeText.Foreground = new SolidColorBrush(TempColor(tempC.Value));
        }
        else if (tempHint is not null)
        {
            BadgeText.Text = tempHint;
            BadgeText.Foreground = Palette.Text3Brush;
        }
        else
        {
            BadgeText.Text = badge;
            BadgeText.Foreground = new SolidColorBrush(Palette.Cyan);
        }

        // what a screen reader announces for this card (the gauge itself is only drawn, it has no text)
        System.Windows.Automation.AutomationProperties.SetName(this,
            $"{Title}: {(pct is null ? "not available" : $"{pct.Value:0} percent")}. {line1}. {line2}. {BadgeText.Text}".Replace("..", "."));

        Line1.Text = line1;
        Line2.Text = line2;
        Line3.Text = line3;
        Line1.ToolTip = string.IsNullOrEmpty(line1) ? null : line1;
        Line2.ToolTip = string.IsNullOrEmpty(line2) ? null : line2;
        Line3.ToolTip = string.IsNullOrEmpty(line3) ? null : line3;

        if (pct is null)
        {
            Gauge.Unavailable = true;
            Spark.Push(0);
            return;
        }

        Gauge.Unavailable = false;
        Gauge.SetTarget(pct.Value);
        Spark.LineColor = Palette.ColorForLevel(pct.Value);
        Spark.Push(pct.Value);
    }
}
