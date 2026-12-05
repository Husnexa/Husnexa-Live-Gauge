using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HusnexaLiveGauge.Services;

namespace HusnexaLiveGauge.Controls;

/// <summary>"Sensors" tab: Core-Temp style CPU details + every temperature on the PC, with min/max, logging and overheat protection.</summary>
public sealed class SensorsPanel : UserControl
{
    private readonly App _app = (App)Application.Current;
    private readonly StackPanel _header = new(), _cores = new(), _all = new();
    private bool _loading;

    private bool _headerBuilt, _headerAdmin;
    private TextBlock _pkgTempTxt = null!, _factsTxt = null!, _minMaxTxt = null!;
    private string _coreSig = "", _allSig = "";
    private readonly List<TextBlock[]> _coreRows = new();
    private readonly List<(string key, TextBlock[] cells)> _allRows = new();
    private TextBlock _logErr = null!, _guardTxt = null!;

    private CheckBox _logBox = null!;
    private readonly List<RadioButton> _actionRadios = new();
    private readonly List<RadioButton> _limitRadios = new();

    public SensorsPanel()
    {
        var root = new StackPanel { Margin = new Thickness(6, 0, 6, 0) };
        root.Children.Add(Card(_header));
        root.Children.Add(Card(_cores));
        root.Children.Add(Card(_all));
        root.Children.Add(Card(BuildOptions()));
        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = root,
        };
        ReloadOptions();
    }

    // ───────────────────────── helpers ─────────────────────────
    private Brush B(string key) => (Brush)(TryFindResource(key) ?? Brushes.Gray);

    private Border Card(UIElement inner) => new()
    {
        Style = (Style)TryFindResource("Card"),
        Padding = new Thickness(22, 16, 22, 16),
        Margin = new Thickness(0, 6, 0, 6),
        Child = inner,
    };

    private TextBlock Label(string text) => new()
    {
        Text = text,
        Style = (Style)TryFindResource("SectionLabel"),
        Margin = new Thickness(0, 0, 0, 8),
    };

    private TextBlock Txt(string text, double size = 12, string brush = "TextBrush", bool bold = false, bool mono = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = B(brush),
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        FontFamily = mono ? (FontFamily)TryFindResource("MonoFont") : FontFamily,
        TextWrapping = TextWrapping.Wrap,
    };

    private string TempBrush(double t) => t >= 85 ? "RedBrush" : t >= 70 ? "AmberBrush" : "GreenBrush";

    private static string T(double? v) => v is { } x ? $"{x:0}°C" : "—";

    private Grid Table(int cols)
    {
        var g = new Grid();
        for (int i = 0; i < cols; i++)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 0 ? new GridLength(2, GridUnitType.Star) : new GridLength(1, GridUnitType.Star) });
        return g;
    }

    private TextBlock[] Row(Grid g, int row, params (string text, string brush, bool bold)[] cells)
    {
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var created = new TextBlock[cells.Length];
        for (int i = 0; i < cells.Length; i++)
        {
            var tb = Txt(cells[i].text, 12, cells[i].brush, cells[i].bold, i > 0);
            tb.Margin = new Thickness(0, 3, 6, 3);
            tb.TextWrapping = TextWrapping.NoWrap;
            tb.TextTrimming = TextTrimming.CharacterEllipsis;
            if (i == 0 && cells[i].text.Length > 0) tb.ToolTip = cells[i].text;
            Grid.SetRow(tb, row);
            Grid.SetColumn(tb, i);
            g.Children.Add(tb);
            created[i] = tb;
        }
        return created;
    }

    // ───────────────────────── live refresh ─────────────────────────
    public void Refresh(Snapshot s)
    {
        var info = _app.Sampler.Info;
        var log = _app.Sensors;

        // ── header ──
        if (!_headerBuilt || _headerAdmin != s.IsAdmin)
        {
            _headerBuilt = true;
            _headerAdmin = s.IsAdmin;
            _header.Children.Clear();
            _header.Children.Add(Label("PROCESSOR  ·  CORE TEMP STYLE"));
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _pkgTempTxt = Txt("—", 40, "Text3Brush", true);
            _pkgTempTxt.Margin = new Thickness(0, 0, 28, 0);
            top.Children.Add(_pkgTempTxt);
            var facts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            facts.Children.Add(Txt(info.CpuName, 14, "TextBrush", true));
            _factsTxt = Txt("", 12, "Text2Brush");
            _minMaxTxt = Txt("", 12, "Text3Brush");
            _minMaxTxt.Visibility = Visibility.Collapsed;
            facts.Children.Add(_factsTxt);
            facts.Children.Add(_minMaxTxt);
            _guardTxt = Txt("", 12, "AmberBrush");
            _guardTxt.Visibility = Visibility.Collapsed;
            _guardTxt.Margin = new Thickness(0, 4, 0, 0);
            facts.Children.Add(_guardTxt);
            Grid.SetColumn(facts, 1);
            top.Children.Add(facts);
            _header.Children.Add(top);

            if (!s.IsAdmin)
            {
                var b = new Button { Content = "Run as administrator for CPU temperature, clock, VID and power", Style = (Style)TryFindResource("SecondaryButton"), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
                b.Click += (_, _) => _app.RestartAsAdmin();
                _header.Children.Add(b);
            }
        }

        _pkgTempTxt.Text = s.CpuTempC is { } pk ? $"{pk:0}°C" : "—";
        _pkgTempTxt.Foreground = B(s.CpuTempC is { } p2 ? TempBrush(p2) : "Text3Brush");
        var parts = new List<string> { $"{info.LogicalCores} threads" };
        if (s.TjMaxC is { } tj) parts.Add($"TjMax {tj:0}°C");
        if (s.CpuTempC is { } pk2 && s.TjMaxC is { } tj2) parts.Add($"{tj2 - pk2:0}°C below TjMax");
        if (s.CpuPackageW is { } w && w > 0.05) parts.Add($"Package power {w:0.0} W");
        _factsTxt.Text = string.Join("   ·   ", parts);
        if (s.CpuTempC is { } pkv)
        {
            var (mn, mx) = log.StatsFor(s.Sensors.FirstOrDefault(x => x.Group == "CPU" && x.Name.Contains("Package", StringComparison.OrdinalIgnoreCase))?.Key ?? "CPU|CPU|CPU package");
            if (!double.IsNaN(mn))
            {
                _minMaxTxt.Text = $"Since start:  min {mn:0}°C   max {mx:0}°C";
                _minMaxTxt.Visibility = Visibility.Visible;
            }
            else _minMaxTxt.Visibility = Visibility.Collapsed;
        }
        else _minMaxTxt.Visibility = Visibility.Collapsed;

        // protection state + logging problems, straight from the sensor service
        _guardTxt.Text = log.GuardStatus;
        _guardTxt.Visibility = log.GuardStatus.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (log.LogError.Length > 0 && _app.Settings.LogTemps)
        {
            _logErr.Text = "Logging failed – nothing is being saved: " + log.LogError;
            _logErr.Visibility = Visibility.Visible;
        }
        else if (_logErr.Text.StartsWith("Logging failed")) _logErr.Visibility = Visibility.Collapsed;

        // ── per-core table ──
        bool coreTemps = s.Cores.Any(c => c.TempC is not null);
        string coreSig = $"{s.IsAdmin}|{coreTemps}|{string.Join(",", s.Cores.Select(c => c.Name))}";
        if (coreSig != _coreSig)
        {
            _coreSig = coreSig;
            _coreRows.Clear();
            _cores.Children.Clear();
            _cores.Children.Add(Label("PER CORE"));
            if (s.Cores.Count > 0 && !s.IsAdmin && s.Cores.All(c => c.TempC is null))
                _cores.Children.Add(new TextBlock { Text = "Temperature, clock and VID per core appear in administrator mode.", FontSize = 11, Foreground = B("Text3Brush"), Margin = new Thickness(0, 0, 0, 6) });
            if (s.Cores.Count == 0)
            {
                _cores.Children.Add(Txt(s.IsAdmin
                    ? "No per-core sensors reported by this CPU/driver."
                    : "Windows only allows administrators to read per-core temperature, load details and VID. Use the button above.", 12, "Text2Brush"));
            }
            else if (!coreTemps)
            {
                // no per-core temperature/clock/VID (needs admin): show only what exists instead of rows of dashes
                var g = Table(2);
                int r = 0;
                Row(g, r++, ("Core", "Text3Brush", true), ("Load", "Text3Brush", true));
                foreach (var c in s.Cores)
                    _coreRows.Add(Row(g, r++, (c.Name, "TextBrush", false), ("—", "TextBrush", false)));
                _cores.Children.Add(g);
            }
            else
            {
                var g = Table(8);
                int r = 0;
                Row(g, r++, ("Core", "Text3Brush", true), ("Temp", "Text3Brush", true), ("Min", "Text3Brush", true), ("Max", "Text3Brush", true),
                    ("To TjMax", "Text3Brush", true), ("Load", "Text3Brush", true), ("Clock", "Text3Brush", true), ("VID", "Text3Brush", true));
                foreach (var c in s.Cores)
                    _coreRows.Add(Row(g, r++, (c.Name, "TextBrush", false), ("—", "Text3Brush", true), ("—", "Text2Brush", false), ("—", "Text2Brush", false),
                        ("—", "Text2Brush", false), ("—", "TextBrush", false), ("—", "TextBrush", false), ("—", "Text2Brush", false)));
                _cores.Children.Add(g);
            }
        }
        for (int i = 0; i < Math.Min(s.Cores.Count, _coreRows.Count); i++)
        {
            var c = s.Cores[i];
            var cells = _coreRows[i];
            if (cells.Length == 2) { cells[1].Text = c.LoadPct is { } l2 ? $"{l2:0}%" : "—"; continue; }
            var (mn, mx) = log.StatsFor("Core|" + c.Name);
            double? dist = c.DistToTjMax ?? (c.TempC is { } t && s.TjMaxC is { } tj3 ? tj3 - t : null);
            cells[1].Text = T(c.TempC);
            cells[1].Foreground = B(c.TempC is { } tt ? TempBrush(tt) : "Text3Brush");
            cells[2].Text = double.IsNaN(mn) ? "—" : $"{mn:0}°C";
            cells[3].Text = double.IsNaN(mx) ? "—" : $"{mx:0}°C";
            cells[4].Text = dist is { } d ? $"{d:0}°C" : "—";
            cells[5].Text = c.LoadPct is { } l ? $"{l:0}%" : "—";
            cells[6].Text = c.ClockMHz is { } m ? $"{m:0} MHz" : "—";
            cells[7].Text = c.VidV is { } v ? $"{v:0.000} V" : "—";
        }

        // ── every temperature ──
        var temps = SensorLog.AllTemps(s);
        string allSig = $"{s.IsAdmin}|{string.Join("|", temps.Select(t => t.Key))}";
        if (allSig != _allSig)
        {
            _allSig = allSig;
            _allRows.Clear();
            _all.Children.Clear();
            _all.Children.Add(Label("ALL TEMPERATURES"));
            string[] order = { "CPU", "GPU", "Memory", "Storage", "Motherboard", "Battery", "Thermal zone" };
            var groups = temps.GroupBy(t => t.Group).OrderBy(gp => { int idx = Array.IndexOf(order, gp.Key); return idx < 0 ? 99 : idx; });
            var table = Table(4);
            int row = 0;
            Row(table, row++, ("Sensor", "Text3Brush", true), ("Now", "Text3Brush", true), ("Min", "Text3Brush", true), ("Max", "Text3Brush", true));
            foreach (var gp in groups)
            {
                Row(table, row++, (gp.Key.ToUpperInvariant(), "AccentLightBrush", true));
                foreach (var t in gp)
                {
                    string name = t.Device.Length > 0 && t.Device != t.Name && !t.Name.StartsWith(t.Device) ? $"{t.Device} · {t.Name}" : t.Name;
                    _allRows.Add((t.Key, Row(table, row++, ("   " + name, "TextBrush", false), ("—", "Text3Brush", true), ("—", "Text2Brush", false), ("—", "Text2Brush", false))));
                }
            }
            if (temps.Count == 0) _all.Children.Add(Txt("No temperature sensors found.", 12, "Text2Brush"));
            else _all.Children.Add(table);

            var missing = new List<string>();
            if (!temps.Any(t => t.Group == "Memory")) missing.Add("RAM modules (most PCs and laptops have no temperature sensor on the memory sticks; only some DDR5 kits expose one)");
            if (!s.IsAdmin) missing.Add("CPU cores, motherboard and some storage sensors (need administrator mode)");
            if (missing.Count > 0)
                _all.Children.Add(new TextBlock
                {
                    Text = "Not available here: " + string.Join("; ", missing) + ".",
                    FontSize = 11, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = B("Text3Brush"),
                });
        }
        var tempByKey = temps.ToDictionary(t => t.Key);
        foreach (var (key, cells) in _allRows)
        {
            if (!tempByKey.TryGetValue(key, out var t)) continue;
            var (mn, mx) = log.StatsFor(t.Key);
            cells[1].Text = T(t.Value);
            cells[1].Foreground = B(TempBrush(t.Value));
            cells[2].Text = double.IsNaN(mn) ? "—" : $"{mn:0}°C";
            cells[3].Text = double.IsNaN(mx) ? "—" : $"{mx:0}°C";
        }
    }

    // ───────────────────────── options card ─────────────────────────
    private UIElement BuildOptions()
    {
        var p = new StackPanel();
        p.Children.Add(Label("LOGGING  AND  OVERHEAT PROTECTION"));

        _logBox = new CheckBox { Content = "Save all temperatures to a CSV file (one file per day, every 10 seconds)", Foreground = B("TextBrush") };
        _logBox.Click += (_, _) => { if (_loading) return; _app.Settings.LogTemps = _logBox.IsChecked == true; _app.Settings.Save(); };
        p.Children.Add(_logBox);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 6) };
        var open = new Button { Content = "Open log folder", Style = (Style)TryFindResource("SecondaryButton"), Margin = new Thickness(0, 0, 10, 0) };
        open.Click += (_, _) =>
        {
            try
            {
                _logErr.Visibility = Visibility.Collapsed;
                System.IO.Directory.CreateDirectory(SensorLog.LogFolder);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + SensorLog.LogFolder + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _logErr.Text = "Could not open log folder: " + ex.Message;
                _logErr.Visibility = Visibility.Visible;
            }
        };
        var reset = new Button { Content = "Reset min / max", Style = (Style)TryFindResource("SecondaryButton") };
        reset.Click += (_, _) => _app.Sensors.ResetStats();
        btns.Children.Add(open);
        btns.Children.Add(reset);
        p.Children.Add(btns);
        _logErr = new TextBlock { FontSize = 11, Foreground = B("RedBrush"), Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
        p.Children.Add(_logErr);

        p.Children.Add(Txt("Overheat protection: if a CPU or GPU stays at or above the limit for 10 seconds, do this:", 12, "TextBrush"));
        var act = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
        foreach (var a in new[] { "Off", "Sleep", "Hibernate", "Shutdown" })
        {
            var rb = new RadioButton { Content = a == "Off" ? "Off (default)" : a, Tag = a, GroupName = "oh-act", Style = (Style)TryFindResource("ModeRadio"), Margin = new Thickness(0, 0, 8, 0) };
            rb.Click += (_, _) => { if (_loading) return; _app.Settings.OverheatAction = a; _app.Settings.Save(); };
            _actionRadios.Add(rb);
            act.Children.Add(rb);
        }
        p.Children.Add(act);

        p.Children.Add(Txt("Limit:", 12, "TextBrush"));
        var lim = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
        foreach (int v in new[] { 85, 90, 95, 100, 105 })
        {
            var rb = new RadioButton { Content = v + "°C", Tag = v, GroupName = "oh-lim", Style = (Style)TryFindResource("ModeRadio"), Margin = new Thickness(0, 0, 8, 0) };
            rb.Click += (_, _) => { if (_loading) return; _app.Settings.OverheatTemp = v; _app.Settings.Save(); };
            _limitRadios.Add(rb);
            lim.Children.Add(rb);
        }
        p.Children.Add(lim);
        p.Children.Add(new TextBlock
        {
            Text = "Careful: Sleep / Hibernate / Shutdown start after a 30 s warning and cancel themselves if the PC cools below the limit, but unsaved work can still be lost. Manual cancel for Shutdown: run  shutdown /a. CPU temperature needs administrator mode.",
            FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = B("Text3Brush"),
        });
        return p;
    }

    public void ReloadOptions()
    {
        _loading = true;
        _logBox.IsChecked = _app.Settings.LogTemps;
        foreach (var rb in _actionRadios) rb.IsChecked = (string)rb.Tag == _app.Settings.OverheatAction;
        foreach (var rb in _limitRadios) rb.IsChecked = (int)rb.Tag == _app.Settings.OverheatTemp;
        _loading = false;
    }
}
