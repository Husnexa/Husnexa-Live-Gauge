using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HusnexaLiveGauge;

/// <summary>"A new version is here" card that appears by itself above the clock, without taking the keyboard.</summary>
internal sealed class UpdateWindow : Window
{
    private static Brush Rgb(byte r, byte g, byte b) => new SolidColorBrush(Color.FromRgb(r, g, b));

    public UpdateWindow(Version version, Version current, Action update)
    {
        Title = "Husnexa Live Gauge – update";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Rgb(0x0D, 0x13, 0x22);

        var title = new TextBlock { Text = $"Update {version} is here", FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Rgb(0xF1, 0xF5, 0xF9) };
        var text = new TextBlock { Text = $"Husnexa Live Gauge (you have {current}). One click: it downloads, installs and restarts.", FontSize = 12.5, Width = 320, TextWrapping = TextWrapping.Wrap, Foreground = Rgb(0xA3, 0xAE, 0xC0), Margin = new Thickness(0, 6, 0, 14) };

        var now = new Button { Content = "Update now", IsDefault = true, FontSize = 13, FontWeight = FontWeights.SemiBold, Padding = new Thickness(20, 7, 20, 7), Background = Rgb(0x06, 0xB6, 0xD4), BorderThickness = new Thickness(0) };
        now.Click += (_, _) => { Close(); update(); };
        var later = new Button { Content = "Later", FontSize = 13, Padding = new Thickness(20, 7, 20, 7), Margin = new Thickness(10, 0, 0, 0) };
        later.Click += (_, _) => Close();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(now);
        buttons.Children.Add(later);

        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(title);
        panel.Children.Add(text);
        panel.Children.Add(buttons);
        Content = new Border { BorderBrush = Rgb(0x06, 0xB6, 0xD4), BorderThickness = new Thickness(1.5), Child = panel };

        SizeChanged += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 12;
            Top = area.Bottom - ActualHeight - 12;
        };
    }
}
