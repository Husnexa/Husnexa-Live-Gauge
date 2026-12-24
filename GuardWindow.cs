using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HusnexaLiveGauge;

/// <summary>Always-on-top countdown shown before the overheat protection acts, with a Cancel button.</summary>
internal sealed class GuardWindow : Window
{
    private readonly TextBlock _text;
    private bool _closing;

    public GuardWindow(Action cancel)
    {
        Title = "Husnexa Live Gauge – overheating";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(0x0D, 0x13, 0x22));

        _text = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9)),
            FontSize = 18, TextAlignment = TextAlignment.Center, MaxWidth = 420, TextWrapping = TextWrapping.Wrap,
        };
        var button = new Button { Content = "Cancel", IsCancel = true, FontSize = 15, Padding = new Thickness(28, 8, 28, 8), Margin = new Thickness(0, 18, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        button.Click += (_, _) => Close();

        var panel = new StackPanel { Margin = new Thickness(28) };
        panel.Children.Add(_text);
        panel.Children.Add(button);
        Content = panel;

        Closed += (_, _) => { if (!_closing) cancel(); };       // closing the window also means "cancel"
    }

    public void Update(string action, int seconds) =>
        _text.Text = $"Your PC is overheating.\n{action} in {seconds} s. Save your work now.";

    /// <summary>Closes without counting as a cancel by the user.</summary>
    public void Dismiss()
    {
        _closing = true;
        Close();
    }
}
