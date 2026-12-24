using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using HusnexaLiveGauge.Controls;
using HusnexaLiveGauge.Services;

namespace HusnexaLiveGauge;

public partial class MainWindow : Window
{
    private readonly App _app = (App)System.Windows.Application.Current;

    private readonly Dictionary<string, UserControl> _cards = new();
    private string _signature = "";

    private const double CardHeight = 316;
    private const double CardGap = 12;
    private const double MinCardWidth = 240;

    public MainWindow()
    {
        InitializeComponent();

        var info = _app.Sampler.Info;
        SysCpu.Text = $"{info.CpuName}  ({info.LogicalCores} threads)";

        UpdateBarButton();
        if (_app.PendingUpdate is { } update) ShowUpdate(update, _app.Updating);
        StateChanged += (_, _) => Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);

        // gentle pulse on the LIVE dot, only while the window is on screen (honour Windows animation preference)
        if (SystemParameters.ClientAreaAnimation)
        {
            void Pulse() => LiveDot.BeginAnimation(OpacityProperty, IsVisible && WindowState != WindowState.Minimized
                ? new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(900)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }
                : null);
            IsVisibleChanged += (_, _) => Pulse();
            StateChanged += (_, _) => Pulse();
        }
        _app.SnapshotReady += OnSnapshot;
        if (_app.Latest != null) OnSnapshot(_app.Latest);
    }

    // ───────────────────────── cards ─────────────────────────
    private static List<string> KeysOf(Snapshot s)
    {
        var keys = new List<string> { "cpu", "mem" };
        keys.AddRange(s.Disks.Select(d => "disk:" + d.Key));
        keys.AddRange(s.Gpus.Where(g => !g.IsNpu).Select(g => "gpu:" + g.Key));
        keys.AddRange(s.Gpus.Where(g => g.IsNpu).Select(g => "npu:" + g.Key));
        keys.AddRange(s.Nets.Select(n => "net:" + n.Key));
        return keys;
    }

    private void EnsureCards(Snapshot s)
    {
        var keys = KeysOf(s);
        string sig = string.Join("|", keys);
        if (sig == _signature) return;
        _signature = sig;

        CardsPanel.Children.Clear();
        _cards.Clear();

        foreach (var key in keys)
        {
            UserControl card;
            if (key.StartsWith("net:"))
            {
                var n = s.Nets.First(x => "net:" + x.Key == key);
                card = new NetCard { Title = n.IsWifi ? "WI-FI" : n.Name.ToUpperInvariant() };
            }
            else
            {
                string title = key switch
                {
                    "cpu" => "CPU",
                    "mem" => "MEMORY",
                    _ when key.StartsWith("disk:") => s.Disks.First(x => "disk:" + x.Key == key).Id.ToUpperInvariant(),
                    _ => s.Gpus.First(x => key.EndsWith(":" + x.Key)).Id,
                };
                card = new GaugeCard { Title = title };
            }

            card.Height = CardHeight;
            card.Margin = new Thickness(CardGap / 2);
            _cards[key] = card;
            CardsPanel.Children.Add(card);
        }
        ResizeCards();
    }

    private void CardsScroll_SizeChanged(object sender, SizeChangedEventArgs e) => ResizeCards();

    /// <summary>Fills each row exactly: as many equal columns as fit; network cards span two columns.</summary>
    private void ResizeCards()
    {
        double avail = CardsScroll.ActualWidth - SystemParameters.VerticalScrollBarWidth - 4;       // room for the scroll bar
        if (avail < 100) return;

        int cols = Math.Max(1, (int)Math.Floor(avail / (MinCardWidth + CardGap)));
        double w = avail / cols - CardGap;

        foreach (var kv in _cards)
        {
            bool wide = kv.Value is NetCard && cols >= 2;
            kv.Value.Width = wide ? w * 2 + CardGap : w;
        }
    }

    // ───────────────────────── updates ─────────────────────────
    private void OnSnapshot(Snapshot s)
    {
        if (!IsVisible || WindowState == WindowState.Minimized) return;
        var info = _app.Sampler.Info;

        if (_tab == 1)
        {
            // totals change slowly; per-app "Now" is live, so refresh every 2 s
            if (++_usageTick % 2 == 0) UsagePage.Refresh();
            return;
        }
        if (_tab == 3)
        {
            if (++_sensorTick % 2 == 0) SensorsPage.Refresh(s);
            return;
        }
        if (_tab != 0) return;

        EnsureCards(s);

        if (_cards.GetValueOrDefault("cpu") is GaugeCard cpu)
            cpu.Update(s.Cpu, $"{info.LogicalCores} threads",
                $"{s.Cpu:0}% utilisation",
                s.CpuSpeedGhz > 0 ? $"{s.CpuSpeedGhz:0.00} GHz" : ShortName(info.CpuName),
                $"{s.Processes} processes · {s.Threads} threads",
                s.CpuTempC, s.IsAdmin ? "TEMP  n/a" : "TEMP  needs admin");

        if (_cards.GetValueOrDefault("mem") is GaugeCard mem)
            mem.Update(s.RamPct, $"{s.RamTotalGb:0.#} GB",
                $"{s.RamUsedGb:0.0} / {s.RamTotalGb:0.0} GB",
                $"{s.RamTotalGb - s.RamUsedGb:0.0} GB available",
                $"Committed {s.CommittedGb:0.0}/{s.CommitLimitGb:0.0} · Cached {s.CachedGb:0.0} GB");

        foreach (var d in s.Disks)
            if (_cards.GetValueOrDefault("disk:" + d.Key) is GaugeCard dc)
                dc.Update(d.ActivePct, ShortName(d.Model, 26),
                    $"{d.ActivePct:0}% active time",
                    $"Read {Fmt.ByteRate(d.ReadBps)}",
                    $"Write {Fmt.ByteRate(d.WriteBps)} · {d.ResponseMs:0.0} ms");

        foreach (var g in s.Gpus)
        {
            string prefix = g.IsNpu ? "npu:" : "gpu:";
            if (_cards.GetValueOrDefault(prefix + g.Key) is not GaugeCard gc) continue;

            string engine = g.TopEngine.Length > 0 && g.Util > 0.5 ? $" · {g.TopEngine}" : "";
            string mem2 = g.IsNpu
                ? $"Shared memory {g.SharedUsedGb:0.0} GB"
                : $"Dedicated {Pair(g.DedicatedUsedGb, g.DedicatedTotalGb)} · Shared {Pair(g.SharedUsedGb, g.SharedTotalGb)} GB";
            gc.Update(g.Util, g.IsNpu ? "AI engine" : "", $"{g.Util:0}%{engine}", g.Name, mem2, g.TempC);
        }

        foreach (var n in s.Nets)
            if (_cards.GetValueOrDefault("net:" + n.Key) is NetCard nc) nc.Update(n);

        SysGpu.Text = info.GraphicsSummary.Length > 0 ? info.GraphicsSummary : "—";
        SysUptime.Text = Fmt.Uptime(s.Uptime);
        SysPower.Text = s.BatteryPct >= 0
            ? $"{s.BatteryPct}%  ·  {(s.OnAc ? "plugged in" : "on battery")}"
            : "Mains power";
    }

    private static string Pair(double used, double total) => total >= 0.05 ? $"{used:0.0}/{total:0.0}" : $"{used:0.0}";

    private static string ShortName(string s, int max = 34) => s.Length > max ? s[..max] + "…" : s;

    private void UpdateBarButton()
    {
        bool on = _app.Settings.WidgetVisible;
        BarButton.Content = on ? "▣  Widget: ON" : "▢  Widget: OFF";
        AutomationProperties.SetName(BarButton, on ? "Widget: ON" : "Widget: OFF");
    }

    private void BarButton_Click(object sender, RoutedEventArgs e)
    {
        _app.SetBarVisible(!_app.Settings.WidgetVisible);
        UpdateBarButton();
    }

    // ───────────────────────── tabs ─────────────────────────
    private int _tab;
    private int _usageTick;
    private int _sensorTick;

    private void Tab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string t && int.TryParse(t, out int n)) SelectTab(n);
    }

    public void SelectTab(int n)
    {
        _tab = n;
        LivePage.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        UsagePage.Visibility = n == 1 ? Visibility.Visible : Visibility.Collapsed;
        CustomPage.Visibility = n == 2 ? Visibility.Visible : Visibility.Collapsed;
        SensorsPage.Visibility = n == 3 ? Visibility.Visible : Visibility.Collapsed;
        TabLive.IsChecked = n == 0;
        TabUsage.IsChecked = n == 1;
        TabCustom.IsChecked = n == 2;
        TabSensors.IsChecked = n == 3;
        if (n == 3) { SensorsPage.ReloadOptions(); if (_app.Latest != null) SensorsPage.Refresh(_app.Latest); }
        if (n == 1) { UsagePage.Refresh(); _usageTick = 0; }
        if (n == 2) CustomPage.Reload();
    }

    /// <summary>Lets other code (tray, widget menu) refresh the Customize tab after a change.</summary>
    public void ReloadCustomize() => CustomPage.Reload();


    /// <summary>Shows the banner once a newer version is known.</summary>
    public void ShowUpdate(Version version, bool downloading)
    {
        UpdateText.Text = downloading
            ? $"Downloading version {version}… the app will restart by itself."
            : $"A new version ({version}) is here.";
        UpdateButton.Content = "Update now";
        UpdateButton.Visibility = downloading ? Visibility.Collapsed : Visibility.Visible;
        UpdateBanner.Visibility = Visibility.Visible;
    }

    private void UpdateButton_Click(object sender, RoutedEventArgs e) => _ = _app.InstallUpdateAsync(confirmed: true);

    private void Minimise_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    public void RefreshBarButton() => UpdateBarButton();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_app.IsExiting)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        _app.SnapshotReady -= OnSnapshot;
        base.OnClosing(e);
    }
}
