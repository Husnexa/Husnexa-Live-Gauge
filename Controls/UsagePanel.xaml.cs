using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using HusnexaLiveGauge.Services;

namespace HusnexaLiveGauge.Controls;

/// <summary>Internet usage: today / week / month totals, a history chart and per-app usage.</summary>
public partial class UsagePanel : UserControl
{
    private readonly App _app = (App)System.Windows.Application.Current;

    private string _range = "daily";
    private AppUsagePeriod _appPeriod = AppUsagePeriod.Today;

    public UsagePanel()
    {
        InitializeComponent();
        MonthLabel.Text = DateTime.Today.ToString("MMMM yyyy", CultureInfo.CurrentCulture).ToUpperInvariant();
    }

    private static string Total((long down, long up) t) => Fmt.Bytes(t.down + t.up);
    private static string Detail((long down, long up) t) => $"↓ {Fmt.Bytes(t.down)}    ↑ {Fmt.Bytes(t.up)}";

    public void Refresh()
    {
        var u = _app.Usage;

        var today = u.Today();
        var week = u.Last7Days();
        var month = u.ThisMonth();
        TodayTotal.Text = Total(today); TodayDetail.Text = Detail(today);
        WeekTotal.Text = Total(week); WeekDetail.Text = Detail(week);
        MonthTotal.Text = Total(month); MonthDetail.Text = Detail(month);

        Chart.SetData(_range switch
        {
            "weekly" => u.Weekly(8),
            "monthly" => u.Monthly(12),
            _ => u.Daily(14),
        });

        var since = u.TrackedSince();
        Note.Text = (since != null ? $"Counting since {since:d MMM yyyy}. " : "") +
                    "Usage is counted while Husnexa Live Gauge is running – turn on “Start with Windows” in Customize so nothing is missed. " +
                    "Only real network adapters are counted (VPN and virtual adapters are ignored).";

        RefreshApps();
    }

    private void RefreshApps()
    {
        var a = _app.AppUsage;

        if (a.Running)
        {
            AppStatus.Text = _appPeriod == AppUsagePeriod.Now
                ? "Live speed per app, this second."
                : "Totals per app (counted while the app runs as administrator).";
            AdminButton.Visibility = Visibility.Collapsed;
        }
        else if (!_app.Latest?.IsAdmin ?? true)
        {
            AppStatus.Text = "Windows only shares per-app network usage with administrator programs. " +
                             "Restart Live Gauge as administrator and this list fills in. Totals shown below are from earlier admin sessions.";
            AdminButton.Visibility = Visibility.Visible;
        }
        else
        {
            AppStatus.Text = a.Status;
            AdminButton.Visibility = Visibility.Collapsed;
        }

        var rows = a.Query(_appPeriod).Take(40).ToList();
        AppsList.Children.Clear();

        if (rows.Count == 0)
        {
            AppsList.Children.Add(new TextBlock
            {
                Text = a.Running ? "Nothing yet – use the internet and apps appear here." : "No app data yet.",
                Foreground = Palette.Text3Brush, FontSize = 12, Margin = new Thickness(0, 6, 0, 0),
            });
            return;
        }

        double max = rows.Max(r => r.Total);
        foreach (var r in rows)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 9) };
            row.RowDefinitions.Add(new RowDefinition());
            row.RowDefinitions.Add(new RowDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = r.Name, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Palette.TextBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });

            bool live = _appPeriod == AppUsagePeriod.Now;
            var size = new TextBlock
            {
                Text = live ? Fmt.SpeedShort(r.Total) : Fmt.Bytes(r.Total),
                FontSize = 12, Foreground = Palette.TextBrush, Margin = new Thickness(8, 0, 0, 0),
            };
            Grid.SetColumn(size, 1);
            row.Children.Add(size);

            var bar = new MiniBar { Height = 5, Margin = new Thickness(0, 4, 0, 3), FixedBrush = Palette.Signature, Value = max > 0 ? r.Total / max * 100 : 0 };
            Grid.SetRow(bar, 1);
            Grid.SetColumnSpan(bar, 2);
            row.Children.Add(bar);

            var detail = new TextBlock
            {
                Text = live ? $"↓ {Fmt.SpeedShort(r.Down)}   ↑ {Fmt.SpeedShort(r.Up)}" : $"↓ {Fmt.Bytes(r.Down)}   ↑ {Fmt.Bytes(r.Up)}",
                FontSize = 10, Foreground = Palette.Text3Brush,
            };
            // third line: place under the bar
            row.RowDefinitions.Add(new RowDefinition());
            Grid.SetRow(detail, 2);
            Grid.SetColumnSpan(detail, 2);
            row.Children.Add(detail);

            AppsList.Children.Add(row);
        }
    }

    private void Range_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string t) { _range = t; Refresh(); }
    }

    private void AppRange_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string t) return;
        _appPeriod = t switch { "now" => AppUsagePeriod.Now, "7" => AppUsagePeriod.Days7, "30" => AppUsagePeriod.Days30, _ => AppUsagePeriod.Today };
        RefreshApps();
    }

    private void Admin_Click(object sender, RoutedEventArgs e) => _app.RestartAsAdmin();
}
