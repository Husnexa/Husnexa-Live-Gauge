using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using HusnexaLiveGauge.Controls;
using HusnexaLiveGauge.Services;
using Microsoft.Win32;

namespace HusnexaLiveGauge;

/// <summary>
/// The live read-out, shown in one of three ways (chosen in settings):
///  • Corner  – compact panel in the bottom-right corner, above the clock
///  • Bar     – full-width bar along the bottom, above the taskbar
///  • Taskbar – a strip inside the taskbar, left of the clock
/// Widgets, their order, visibility and the overall size all come from <see cref="AppSettings"/>.
/// </summary>
public partial class LiveWindow : Window
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int index, int value);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040;

    /// <summary>Preview renders must not touch the real taskbar.</summary>
    public static bool NoEmbed { get; set; }

    private readonly App _app = (App)System.Windows.Application.Current;
    private readonly AppSettings _settings;
    private readonly string _mode;
    private readonly bool _horizontal;
    private readonly string _layout;
    private readonly bool _grid;
    private readonly bool _graphs;
    private readonly bool _tiles;
    private readonly bool _neon;
    private readonly Brush _valueBrush, _labelBrush, _dimBrush, _downBrush, _upBrush;
    private readonly Brush? _tempBrush;

    /// <summary>The user's colour for a text role, or the fallback when none is set.</summary>
    private Brush RoleBrush(string role, Brush fallback)
    {
        string c = _settings.RoleColor(role);
        if (c != "")
        {
            try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); } catch { /* bad value: use automatic */ }
        }
        return fallback;
    }

    private Color RoleColorOr(string role, Color fallback) =>
        RoleBrush(role, new SolidColorBrush(fallback)) is SolidColorBrush b ? b.Color : fallback;
    private bool _embedded;
    private IntPtr _handle;

    /// <summary>True when the window was inside a taskbar that no longer exists.</summary>
    public bool IsLost => _embedded && !TaskbarHost.IsWindow(_handle);

    private static bool WindowsUsesLightTaskbar()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("SystemUsesLightTheme") is int v && v == 1;
        }
        catch { return false; }
    }

    private Color ResolveTextColor()
    {
        if (!string.IsNullOrWhiteSpace(_settings.TextColor))
        {
            try { return (Color)ColorConverter.ConvertFromString(_settings.TextColor); } catch { /* fall through to automatic */ }
        }
        if (_mode == AppSettings.ModeTaskbar)
            return WindowsUsesLightTaskbar() && !NoEmbed ? Color.FromRgb(0x1B, 0x1F, 0x2A) : Color.FromRgb(0xF1, 0xF5, 0xF9);
        return Palette.Text;
    }

    private sealed class View
    {
        public required FrameworkElement Root { get; init; }
        public required Func<Snapshot, bool> Update { get; init; }   // returns false when the device isn't present
    }

    private readonly Dictionary<string, View> _views = new();

    public LiveWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        _mode = settings.Mode;
        _layout = settings.LayoutFor(_mode);
        _horizontal = _layout != AppSettings.LayoutColumn;   // "inline" items (label, graph, value on one line)
        _grid = _layout == AppSettings.LayoutGrid2 || _layout == AppSettings.LayoutGrid3;
        _graphs = settings.GraphsOn;
        _tiles = _layout == AppSettings.LayoutTiles;
        _neon = settings.GraphStyle == "Neon";

        // text colours: the user's choice, else the theme (in the taskbar: whatever suits the Windows taskbar)
        var tc = ResolveTextColor();
        // every kind of text can have its own colour (Customize → text colours); empty = automatic
        _valueBrush = RoleBrush("value", new SolidColorBrush(tc));
        _labelBrush = RoleBrush("label", new SolidColorBrush(tc) { Opacity = 0.6 });
        _dimBrush = RoleBrush("clock", new SolidColorBrush(tc) { Opacity = 0.75 });
        _downBrush = RoleBrush("down", new SolidColorBrush(Palette.Cyan));
        _upBrush = RoleBrush("up", new SolidColorBrush(Palette.Purple));
        _tempBrush = _settings.RoleColor("temp") != "" ? RoleBrush("temp", Brushes.White) : null;

        ConfigureShell();
        BuildItems();

        SizeChanged += (_, _) => Reposition();
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        _app.SnapshotReady += OnSnapshot;
        Closed += (_, _) =>
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            _app.SnapshotReady -= OnSnapshot;
        };
        Loaded += (_, _) => AfterLoaded();

        if (_app.Latest != null) OnSnapshot(_app.Latest);
    }

    public string Mode => _mode;

    // ───────────────────────── look per mode ─────────────────────────
    private void ConfigureShell()
    {
        double scale = _settings.ScaleFor(_mode);
        ItemsHost.LayoutTransform = new ScaleTransform(scale, scale);

        switch (_mode)
        {
            case AppSettings.ModeBar:
                SizeToContent = SizeToContent.Height;
                Width = SystemParameters.WorkArea.Width;
                Panel.CornerRadius = new CornerRadius(0);
                Panel.BorderThickness = new Thickness(0, 2, 0, 0);
                Panel.BorderBrush = Palette.Signature;
                Panel.Padding = new Thickness(14, 5, 14, 5);
                ItemsHost.HorizontalAlignment = HorizontalAlignment.Center;
                ResetItem.Visibility = Visibility.Collapsed;
                break;

            case AppSettings.ModeTaskbar:
                // no frame, no fill: the taskbar itself shows through so the widget looks like part of it.
                // (alpha 1 keeps the empty gaps clickable for the right-click menu)
                Panel.CornerRadius = new CornerRadius(0);
                Panel.BorderThickness = new Thickness(0);
                Panel.Background = NoEmbed
                    ? new SolidColorBrush(Color.FromRgb(0x1B, 0x1F, 0x2A))      // preview only: fake taskbar colour
                    : new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
                Panel.Padding = new Thickness(4, 2, 4, 2);
                ResetItem.Visibility = Visibility.Collapsed;
                break;

            default: // corner
                Panel.Margin = new Thickness(6);
                Panel.CornerRadius = new CornerRadius(13);
                Panel.Padding = new Thickness(12, 10, 12, 12);
                Panel.Cursor = Cursors.SizeAll;
                Panel.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 16, ShadowDepth = 0, Opacity = 0.55, Color = Colors.Black,
                };
                break;
        }

        // item arrangement: one row / compact grid (items fill top-to-bottom, then the next column) / one tall column
        double cellH = Math.Max(22, Math.Ceiling(SystemFonts.MessageFontSize * 1.85));
        if (_layout == AppSettings.LayoutColumn)
        {
            ItemsHost.Orientation = Orientation.Vertical;
            ItemsHost.Width = 232;
            ItemsHost.ItemWidth = 232;   // WrapPanel doesn't stretch children like a StackPanel did
        }
        else if (_grid)
        {
            int rows = _layout == AppSettings.LayoutGrid3 ? 3 : 2;
            ItemsHost.Orientation = Orientation.Vertical;
            ItemsHost.ItemHeight = cellH;
            ItemsHost.Height = rows * cellH;
        }
        else
        {
            ItemsHost.Orientation = Orientation.Horizontal;
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    private void AfterLoaded()
    {
        if (_mode == AppSettings.ModeTaskbar && !NoEmbed)
        {
            // never taller than the taskbar: shrink the content if the chosen size would not fit
            int tb = TaskbarHost.Height();
            double natural = ItemsHost.ActualHeight + Panel.Padding.Top + Panel.Padding.Bottom;
            if (tb > 0 && natural > 0)
            {
                double avail = tb / DeviceScale() - 2;
                double fit = Math.Min(_settings.ScaleFor(_mode), avail / natural);
                ItemsHost.LayoutTransform = new ScaleTransform(fit, fit);
                UpdateLayout();
            }

            var h = new WindowInteropHelper(this).Handle;
            _handle = h;
            _embedded = TaskbarHost.Embed(h);
            if (_embedded) Topmost = false;
        }
        Reposition();
    }

    // ───────────────────────── placement ─────────────────────────
    private void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (_mode == AppSettings.ModeBar) Width = SystemParameters.WorkArea.Width;
        Reposition();
    });

    private double DeviceScale()
    {
        var src = PresentationSource.FromVisual(this);
        return src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
    }

    public void Reposition()
    {
        if (ActualWidth < 1 || ActualHeight < 1) return;
        var wa = SystemParameters.WorkArea;

        switch (_mode)
        {
            case AppSettings.ModeBar:
                Left = wa.Left;
                Top = wa.Bottom - ActualHeight;
                break;

            case AppSettings.ModeTaskbar:
                if (NoEmbed) { Left = wa.Right - ActualWidth - 20; Top = wa.Bottom + 4; break; }
                double d = DeviceScale();
                TaskbarHost.Place(new WindowInteropHelper(this).Handle,
                    (int)Math.Ceiling(ActualWidth * d), (int)Math.Ceiling(ActualHeight * d), _embedded);
                break;

            default:
                Left = wa.Right - ActualWidth - _settings.CornerOffsetRight;
                Top = wa.Bottom - ActualHeight - _settings.CornerOffsetBottom;
                break;
        }
    }

    private void KeepOnTop()
    {
        if (_embedded) return;
        var h = new WindowInteropHelper(this).Handle;
        if (h != IntPtr.Zero)
            SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    private void Panel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_mode != AppSettings.ModeCorner || e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch { return; }

        var wa = SystemParameters.WorkArea;
        _settings.CornerOffsetRight = wa.Right - (Left + ActualWidth);
        _settings.CornerOffsetBottom = wa.Bottom - (Top + ActualHeight);
        _settings.Save();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _settings.CornerOffsetRight = _settings.CornerOffsetBottom = 4;
        _settings.Save();
        Reposition();
    }

    private void Open_Click(object sender, RoutedEventArgs e) => _app.ShowMain();
    private void Customize_Click(object sender, RoutedEventArgs e) => _app.ShowMain(2);
    private void Hide_Click(object sender, RoutedEventArgs e) => _app.SetBarVisible(false);

    // ───────────────────────── building the widgets ─────────────────────────
    private void BuildItems()
    {
        foreach (var item in _settings.Items.Where(i => i.Visible))
        {
            if (item.Key == "clock" && _mode == AppSettings.ModeTaskbar) continue;   // the taskbar already has its own clock
            var view = Build(item.Key);
            if (view == null) continue;
            _views[item.Key] = view;
            ItemsHost.Children.Add(view.Root);
            AttachHover(item.Key, view.Root);
        }
    }

    // ───────────────────────── hover: top 3 apps ─────────────────────────
    private void AttachHover(string key, FrameworkElement root)
    {
        string? title = key switch
        {
            "cpu" => "CPU", "ram" => "Memory", "disk" => "Disk activity",
            "down" or "up" or "wifi" => "Network speed",
            _ when key.StartsWith("gpu") => "GPU " + key[3..],
            _ when key.StartsWith("npu") => "NPU " + key[3..],
            _ => null,
        };
        if (title == null) return;

        if (root is Panel p && p.Background == null) p.Background = Brushes.Transparent;   // whole item reacts, not just the glyphs

        var body = new StackPanel { MinWidth = 190 };
        var tip = new ToolTip
        {
            Content = body, Padding = new Thickness(12, 9, 12, 10),
            HasDropShadow = false, Placement = System.Windows.Controls.Primitives.PlacementMode.Top, VerticalOffset = -6,
        };
        tip.SetResourceReference(Control.BackgroundProperty, "Bg3Brush");
        tip.SetResourceReference(Control.BorderBrushProperty, "Border2Brush");
        tip.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        root.ToolTip = tip;
        ToolTipService.SetInitialShowDelay(root, 300);
        ToolTipService.SetShowDuration(root, 60000);

        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        bool busy = false;

        string KindNow()
        {
            if (key == "cpu" || key == "ram" || key == "disk") return key;
            if (key is "down" or "up" or "wifi") return "net";
            string id = (key.StartsWith("gpu") ? "GPU " : "NPU ") + key[3..];
            var g = _app.Latest?.Gpus.FirstOrDefault(x => x.Id == id);
            return g == null ? "" : (key.StartsWith("gpu") ? "gpu:" : "npu:") + g.Key;
        }

        void Show(string head, List<TopApps.Row>? rows)
        {
            body.Children.Clear();
            body.Children.Add(new TextBlock
            {
                Text = head, FontFamily = new FontFamily("Consolas"), FontSize = 10, FontWeight = FontWeights.SemiBold,
                Foreground = Palette.Text2Brush, Margin = new Thickness(0, 0, 0, 6),
            });
            if (rows == null || rows.Count == 0)
            {
                body.Children.Add(new TextBlock { Text = rows == null ? "Checking…" : "Nothing busy right now", FontSize = 12, Foreground = Palette.Text3Brush });
                return;
            }
            foreach (var r in rows)
            {
                var g = new Grid { Margin = new Thickness(0, 0, 0, 3) };
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(new TextBlock { Text = r.Name, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Palette.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150 });
                var v = new TextBlock { Text = r.Value, FontSize = 12, Foreground = Palette.Text2Brush, Margin = new Thickness(16, 0, 0, 0) };
                Grid.SetColumn(v, 1);
                g.Children.Add(v);
                body.Children.Add(g);
            }
        }

        async void Refresh()
        {
            if (busy) return;
            busy = true;
            try
            {
                string kind = KindNow();
                if (kind == "") { Show($"TOP 3 APPS · {title.ToUpperInvariant()}", new List<TopApps.Row>()); return; }
                var rows = await TopApps.QueryAsync(kind, _app);
                if (tip.IsOpen) Show($"TOP 3 APPS · {title.ToUpperInvariant()}", rows);
            }
            finally { busy = false; }
        }

        tip.Opened += (_, _) => { Show($"TOP 3 APPS · {title.ToUpperInvariant()}", null); Refresh(); timer.Start(); };
        tip.Closed += (_, _) => timer.Stop();
        timer.Tick += (_, _) => Refresh();
    }

    private TextBlock Label(string text, double width = 0) => new()
    {
        Text = text,
        FontFamily = new FontFamily("Consolas"),
        FontSize = 10,
        FontWeight = FontWeights.SemiBold,
        Foreground = _labelBrush,
        VerticalAlignment = VerticalAlignment.Center,
        Width = width > 0 ? width : double.NaN,
    };

    private TextBlock Value(double minWidth, bool right) => new()
    {
        FontSize = 12,
        FontWeight = FontWeights.SemiBold,
        Foreground = _valueBrush,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        MinWidth = minWidth,
        Text = "—",
    };

    private void SetText(TextBlock tb, string main, double? tempC)
    {
        tb.Inlines.Clear();
        tb.Inlines.Add(new System.Windows.Documents.Run(main));
        if (tempC is not null)
            tb.Inlines.Add(new System.Windows.Documents.Run($"  {tempC.Value:0}°C")
            {
                Foreground = _tempBrush ?? new SolidColorBrush(GaugeCard.TempColor(tempC.Value)),
                FontSize = 11,
            });
    }

    /// <summary>Speed read-out with a coloured arrow in front (↓ download, ↑ upload).</summary>
    private void SetSpeed(TextBlock tb, bool down, double bytesPerSec, bool withArrow)
    {
        tb.Inlines.Clear();
        if (withArrow)
            tb.Inlines.Add(new System.Windows.Documents.Run(down ? "↓ " : "↑ ")
            {
                Foreground = down ? _downBrush : _upBrush, FontWeight = FontWeights.Bold,
            });
        tb.Inlines.Add(new System.Windows.Documents.Run(Fmt.SpeedShort(bytesPerSec)));
    }

    /// <summary>One labelled reading: a row in the corner panel, an inline segment in the bars.</summary>
    /// <param name="key">widget key, used to look up whether this widget shows a graph</param>
    /// <param name="withBar">percentage reading (bar, or graph scaled 0–100)</param>
    /// <param name="speedGraph">speed reading: no bar, but may show an auto-scaled graph</param>
    private (FrameworkElement root, TextBlock value, Action<double> level, MiniBar? bar) Metric(
        string key, string label, bool withBar, bool tempRoom, bool speedGraph = false, Color? lineColor = null)
    {
        // the look of this widget's graph: Bar, VBar, Line, Neon, Ring or None (per widget, or the global default)
        string style = _settings.StyleFor(key);
        if (key == "wifi") style = style == "VBar" ? "VBar" : style == "None" ? "None" : "Bar";   // signal strength: bar only
        if (!withBar && !speedGraph) style = "None";
        if (!withBar && style is "Bar" or "VBar" or "Ring") style = "None";                       // speeds have no 0-100 scale

        MiniBar? bar = null;
        Sparkline? spark = null;
        MiniRing? ring = null;
        FrameworkElement? gauge = null;
        bool graph = style != "None";
        if (style is "Line" or "Neon")
        {
            spark = new Sparkline
            {
                Compact = true, Neon = style == "Neon", FixedMax = withBar ? 100 : 0, AutoFloor = 100_000,
                LineColor = lineColor ?? Palette.Cyan, VerticalAlignment = VerticalAlignment.Center,
            };
            gauge = spark;
        }
        else if (style is "Bar" or "VBar")
        {
            bar = new MiniBar { Height = 6, VerticalAlignment = VerticalAlignment.Center, Vertical = style == "VBar" || _tiles };
            gauge = bar;
        }
        else if (style == "Ring")
        {
            ring = new MiniRing { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            gauge = ring;
        }

        Action<double> level = v =>
        {
            if (spark != null)
            {
                if (withBar) spark.LineColor = Palette.ColorForLevel(v);
                spark.Push(v);
            }
            else if (bar != null) bar.Value = v;
            else ring?.Set(v);
        };

        var lbl = Label(label, _horizontal && !_tiles ? (label.Length <= 1 ? 16 : label.Length * 6.6 + 6) : 0);
        if (lineColor is { } lc) lbl.Foreground = new SolidColorBrush(lc);
        if (label is "↓" or "↑") { lbl.FontSize = 15; lbl.FontFamily = new FontFamily("Segoe UI"); }   // big arrow in the one-line layouts

        if (_tiles)
        {
            // upright tile: the graph / bar rises upward on the left, label over value on the right
            var tile = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center };
            if (gauge != null)
            {
                if (spark != null) { spark.Width = 24; spark.Height = 30; }
                else if (bar != null) { bar.Width = 7; bar.Height = 30; }
                else if (ring != null) { ring.Width = 26; ring.Height = 26; }
                gauge.Margin = new Thickness(0, 0, 4, 0);
                tile.Children.Add(gauge);
            }
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            lbl.FontSize = 8;
            texts.Children.Add(lbl);
            var val = Value(tempRoom ? 46 : 34, false);
            val.FontSize = 11;
            texts.Children.Add(val);
            tile.Children.Add(texts);
            return (tile, val, level, bar);
        }

        if (!_horizontal)
        {
            var row = new Grid { Height = style is "Line" or "Neon" or "Ring" or "VBar" ? 28 : 25 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            row.Children.Add(lbl);

            if (gauge != null)
            {
                if (spark != null) spark.Height = 20;
                else if (bar is { Vertical: true }) { bar.Width = 8; bar.Height = 22; bar.HorizontalAlignment = HorizontalAlignment.Left; }
                else if (ring != null) { ring.Width = 24; ring.Height = 24; }
                gauge.Margin = new Thickness(0, 0, 10, 0);
                Grid.SetColumn(gauge, 1);
                row.Children.Add(gauge);
            }

            var value = Value(0, true);
            Grid.SetColumn(value, 2);
            row.Children.Add(value);
            return (row, value, level, bar);
        }
        else
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(_grid ? 6 : 8, 0, _grid ? 6 : 8, 0), VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(lbl);

            if (gauge != null)
            {
                if (spark != null) { spark.Width = 52; spark.Height = 17; }
                else if (bar is { Vertical: true }) { bar.Width = 7; bar.Height = 17; }
                else if (ring != null) { ring.Width = 18; ring.Height = 18; }
                else gauge.Width = 44;
                gauge.Margin = new Thickness(0, 0, 8, 0);
                panel.Children.Add(gauge);
            }

            var value = Value(withBar ? (tempRoom ? 92 : 40) : 70, false);
            panel.Children.Add(value);
            return (panel, value, level, bar);
        }
    }

    private View? Build(string key)
    {
        switch (key)
        {
            case "brand": return BuildBrand();
            case "clock": return BuildClock();

            case "cpu":
            {
                var (root, value, level, _) = Metric("cpu", "CPU", true, true);
                return new View { Root = root, Update = s => { SetText(value, $"{s.Cpu:0}%", s.CpuTempC); level(s.Cpu); return true; } };
            }
            case "ram":
            {
                var (root, value, level, _) = Metric("ram", "RAM", true, false);
                return new View { Root = root, Update = s => { SetText(value, $"{s.RamPct:0}%", null); level(s.RamPct); return true; } };
            }
            case "disk":
            {
                var (root, value, level, _) = Metric("disk", "DISK", true, false);
                return new View { Root = root, Update = s => { SetText(value, $"{s.MaxDiskPct:0}%", null); level(s.MaxDiskPct); return s.Disks.Count > 0; } };
            }
            case "down":
            {
                bool arrowLabel = _horizontal && !_tiles;   // one-line layouts already show a big arrow as the label
                var (root, value, level, _) = Metric("down", arrowLabel ? "↓" : "DOWN", false, false, true, RoleColorOr("down", Palette.Cyan));
                return new View { Root = root, Update = s => { SetSpeed(value, true, s.TotalDownBps, !arrowLabel); level(s.TotalDownBps); return true; } };
            }
            case "up":
            {
                bool arrowLabel = _horizontal && !_tiles;
                var (root, value, level, _) = Metric("up", arrowLabel ? "↑" : "UP", false, false, true, RoleColorOr("up", Palette.Purple));
                return new View { Root = root, Update = s => { SetSpeed(value, false, s.TotalUpBps, !arrowLabel); level(s.TotalUpBps); return true; } };
            }
            case "wifi":
            {
                var (root, value, _, bar) = Metric("wifi", "WI-FI", true, true);
                return new View
                {
                    Root = root,
                    Update = s =>
                    {
                        var w = s.Nets.FirstOrDefault(n => n.IsWifi);
                        if (w == null) return false;
                        value.Text = w.SignalPct >= 0
                            ? (string.IsNullOrEmpty(w.Ssid) ? $"{w.SignalPct}%" : $"{Trim(w.Ssid, 9)}  {w.SignalPct}%")
                            : "Wi-Fi";
                        if (bar != null)   // some graph styles have no bar
                        {
                            bar.FixedBrush = Palette.Signature;
                            bar.Value = Math.Max(0, w.SignalPct);
                        }
                        return true;
                    },
                };
            }
        }

        if (key.StartsWith("gpu") || key.StartsWith("npu"))
        {
            string id = (key.StartsWith("gpu") ? "GPU " : "NPU ") + key[3..];
            var (root, value, level, _) = Metric(key, id, true, key.StartsWith("gpu"));
            return new View
            {
                Root = root,
                Update = s =>
                {
                    var g = s.Gpus.FirstOrDefault(x => x.Id == id);
                    if (g == null) return false;
                    SetText(value, $"{g.Util:0}%", g.TempC);
                    level(g.Util);
                    return true;
                },
            };
        }
        return null;
    }

    private View BuildBrand()
    {
        var logo = new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/bar-logo.png")),
            Height = _horizontal ? 22 : 26,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);

        var texts = new StackPanel { Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock
        {
            Text = "LIVE GAUGE", FontFamily = new FontFamily("Consolas"), FontSize = 10,
            FontWeight = FontWeights.SemiBold, Foreground = _dimBrush,
        });
        texts.Children.Add(new TextBlock
        {
            Text = "M. Husnan", FontSize = _tiles ? 10 : 11, FontWeight = FontWeights.SemiBold,
            Foreground = RoleBrush("brand", new SolidColorBrush(Palette.IsLight && string.IsNullOrWhiteSpace(_settings.TextColor) && _mode != AppSettings.ModeTaskbar
                ? Color.FromRgb(0x0E, 0x74, 0x90) : Color.FromRgb(0x22, 0xD3, 0xEE))),
        });

        var line = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (_grid || _tiles)
        {
            // compact grid rows / tiles are small: logo and name on one line
            logo.Height = 18;
            texts.Children.RemoveAt(0);
            texts.Margin = new Thickness(5, 0, 0, 0);
        }
        line.Children.Add(logo);
        line.Children.Add(texts);

        if (_horizontal)
        {
            line.Margin = new Thickness(8, 0, 10, 0);
            return new View { Root = line, Update = _ => true };
        }

        var box = new StackPanel();
        box.Children.Add(line);
        box.Children.Add(new System.Windows.Shapes.Rectangle
        {
            Height = 2, Margin = new Thickness(0, 9, 0, 6), RadiusX = 1, RadiusY = 1,
            Fill = Palette.Signature, Opacity = 0.9,
        });
        return new View { Root = box, Update = _ => true };
    }

    private View BuildClock()
    {
        var tb = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"), FontSize = 11, Foreground = _dimBrush,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = _horizontal ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            Margin = _horizontal ? new Thickness(8, 0, 8, 0) : new Thickness(0, 6, 0, 0),
        };
        return new View { Root = tb, Update = _ => { tb.Text = DateTime.Now.ToString("hh:mm:ss tt"); return true; } };
    }

    // ───────────────────────── updates ─────────────────────────
    private void OnSnapshot(Snapshot s)
    {
        if (!IsVisible) return;

        foreach (var kv in _views)
        {
            bool present = kv.Value.Update(s);
            kv.Value.Root.Visibility = present ? Visibility.Visible : Visibility.Collapsed;
        }

        KeepOnTop();
        if (_mode == AppSettings.ModeTaskbar) Reposition();   // follow the tray area if it moves
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
