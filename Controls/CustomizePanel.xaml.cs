using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using HusnexaLiveGauge.Services;

namespace HusnexaLiveGauge.Controls;

/// <summary>Display mode, widget size, widget order / visibility and start-with-Windows.</summary>
public partial class CustomizePanel : UserControl
{
    private readonly App _app = (App)System.Windows.Application.Current;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private bool _loading = true;   // XAML init coerces the slider value and would otherwise overwrite the saved size
    private List<WidgetItem>? _undoItems;
    private double _undoScale = 1.0;

    public CustomizePanel()
    {
        InitializeComponent();
        _debounce.Tick += (_, _) => { _debounce.Stop(); _app.ApplyLive(); };
        Reload();
    }

    private AppSettings S => _app.Settings;

    /// <summary>Re-reads every control from the saved settings.</summary>
    public void Reload()
    {
        _loading = true;
        ModeCorner.IsChecked = S.Mode == AppSettings.ModeCorner;
        ModeBar.IsChecked = S.Mode == AppSettings.ModeBar;
        ModeTaskbar.IsChecked = S.Mode == AppSettings.ModeTaskbar;
        ShowWidget.IsChecked = S.WidgetVisible;
        AutoStart.IsChecked = S.StartWithWindows;
        ThemeDark.IsChecked = S.Theme != "Light";
        ThemeLight.IsChecked = S.Theme == "Light";
        BuildSwatches();
        AlertOn.IsChecked = S.TempAlert;
        Alert45.IsChecked = S.TempAlertStart == 45;
        Alert50.IsChecked = S.TempAlertStart == 50;
        Alert55.IsChecked = S.TempAlertStart == 55;
        Alert60.IsChecked = S.TempAlertStart == 60;
        Alert70.IsChecked = S.TempAlertStart == 70;
        UnitBits.IsChecked = S.SpeedUnit != "Bytes";
        UnitBytes.IsChecked = S.SpeedUnit == "Bytes";
        StyNeon.IsChecked = S.GraphStyle == "Neon";
        StyLine.IsChecked = S.GraphStyle == "Line";
        StyBar.IsChecked = S.GraphStyle == "Bar";
        StyVBar.IsChecked = S.GraphStyle == "VBar";
        StyRing.IsChecked = S.GraphStyle == "Ring";
        StyNone.IsChecked = S.GraphStyle == "None";
        UpdateSizeUi();
        _loading = false;
        BuildList();
    }

    private string ModeName => S.Mode switch
    {
        AppSettings.ModeBar => "full bar",
        AppSettings.ModeTaskbar => "taskbar",
        _ => "corner",
    };

    private void UpdateSizeUi()
    {
        SizeSlider.Value = Math.Round(S.ScaleFor(S.Mode) * 100);
        SizeValue.Text = $"{SizeSlider.Value:0}%";
        SizeLabel.Text = $"SIZE  ·  {ModeName.ToUpperInvariant()}";
        LayoutLabel.Text = $"ARRANGEMENT  ·  {ModeName.ToUpperInvariant()}";
        string lay = S.LayoutFor(S.Mode);
        LayTiles.IsChecked = lay == AppSettings.LayoutTiles;
        LayRow.IsChecked = lay == AppSettings.LayoutRow;
        LayGrid2.IsChecked = lay == AppSettings.LayoutGrid2;
        LayGrid3.IsChecked = lay == AppSettings.LayoutGrid3;
        LayColumn.IsChecked = lay == AppSettings.LayoutColumn;
        ModeHint.Text = S.Mode switch
        {
            AppSettings.ModeBar => "A full-width bar above the taskbar, always on top.",
            AppSettings.ModeTaskbar => "Placed inside the taskbar left of the clock. If Windows refuses, it floats right over the taskbar instead.",
            _ => "A compact panel above the clock, always on top. Drag it to move it.",
        };
    }

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string m) return;
        _app.SetMode(m);
        _loading = true;
        UpdateSizeUi();
        _loading = false;
    }

    // ───────────────────────── text colours and speed unit ─────────────────────────
    private static readonly (string name, string hex)[] Colours =
    {
        ("Auto", ""), ("White", "#F8FAFC"), ("Cyan", "#22D3EE"), ("Green", "#34D399"), ("Amber", "#FBBF24"),
        ("Pink", "#F472B6"), ("Purple", "#A78BFA"), ("Red", "#F87171"), ("Black", "#0F172A"),
    };

    /// <summary>One row per kind of text: its name, small colour swatches and a hex box.</summary>
    private void BuildSwatches()
    {
        ColourRows.Children.Clear();
        AddColourRow("All text (base)", () => S.TextColor, v => S.TextColor = v);
        foreach (var (key, label) in AppSettings.ColorRoles)
        {
            string role = key;
            AddColourRow(label, () => S.RoleColor(role), v => { if (v == "") S.RoleColors.Remove(role); else S.RoleColors[role] = v; });
        }
    }

    private void AddColourRow(string title, Func<string> get, Action<string> set)
    {
        var card = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        card.Children.Add(new TextBlock { Text = title, FontSize = 12, Margin = new Thickness(0, 0, 0, 5), Foreground = Palette.Text2Brush });

        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var swatches = new WrapPanel { Width = 330 };
        var hex = new TextBox
        {
            Width = 78, MaxLength = 6, Padding = new Thickness(5, 3, 5, 3), FontFamily = new FontFamily("Consolas"), FontSize = 12,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Custom colour, 6 hex digits, then Enter",
        };
        hex.SetResourceReference(Control.BackgroundProperty, "Bg4Brush");
        hex.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        hex.SetResourceReference(Control.BorderBrushProperty, "Border2Brush");
        hex.SetResourceReference(TextBox.CaretBrushProperty, "TextBrush");

        void Apply(string value)
        {
            set(value);
            S.Save();
            _app.ApplyLive();
            Fill();
        }

        void Fill()
        {
            swatches.Children.Clear();
            string cur = get();
            foreach (var (name, h) in Colours)
            {
                bool selected = string.Equals(cur, h, StringComparison.OrdinalIgnoreCase);
                var bg = h.Length == 0 ? (Brush)System.Windows.Application.Current.FindResource("Bg4Brush")
                                       : new SolidColorBrush((Color)ColorConverter.ConvertFromString(h));
                var borderBrush = selected ? Palette.Signature : (Brush)System.Windows.Application.Current.FindResource("Border2Brush");

                var bdFactory = new FrameworkElementFactory(typeof(Border), "Bd");
                bdFactory.SetValue(Border.WidthProperty, 24.0);
                bdFactory.SetValue(Border.HeightProperty, 24.0);
                bdFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
                bdFactory.SetValue(Border.BorderThicknessProperty, new Thickness(selected ? 3 : 1));
                bdFactory.SetValue(Border.BorderBrushProperty, borderBrush);
                bdFactory.SetValue(Border.BackgroundProperty, bg);
                var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
                cpFactory.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
                cpFactory.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
                bdFactory.AppendChild(cpFactory);

                var tpl = new ControlTemplate(typeof(Button)) { VisualTree = bdFactory };
                var focusTrigger = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
                focusTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, System.Windows.Application.Current.FindResource("AccentLightBrush"), "Bd"));
                focusTrigger.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2.5), "Bd"));
                tpl.Triggers.Add(focusTrigger);

                var btn = new Button
                {
                    Template = tpl, FocusVisualStyle = null, Margin = new Thickness(0, 0, 6, 4),
                    Cursor = System.Windows.Input.Cursors.Hand, ToolTip = name,
                    Content = h.Length == 0 ? new TextBlock { Text = "A", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Palette.TextBrush } : null,
                };
                AutomationProperties.SetName(btn, $"{title}: {name}");
                string pick = h;
                btn.Click += (_, _) => Apply(pick);
                swatches.Children.Add(btn);
            }
            hex.Text = cur.TrimStart('#');
        }

        void CommitHex()
        {
            string t = hex.Text.Trim().TrimStart('#');
            if (t.Length == 0) { if (get() != "") Apply(""); return; }
            if (t.Length != 6 || !int.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out _)) { hex.Text = get().TrimStart('#'); return; }
            if (!string.Equals(get(), "#" + t, StringComparison.OrdinalIgnoreCase)) Apply("#" + t);
        }

        hex.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) CommitHex(); };
        hex.LostFocus += (_, _) => CommitHex();

        Fill();
        line.Children.Add(swatches);
        line.Children.Add(hex);
        card.Children.Add(line);
        ColourRows.Children.Add(card);
    }

    private void AlertOn_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.TempAlert = AlertOn.IsChecked == true;
        S.Save();
    }

    private void AlertStart_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string t || !int.TryParse(t, out int v)) return;
        S.TempAlertStart = v;
        S.Save();
    }

    private async void TestBeep_Click(object sender, RoutedEventArgs e)
    {
        TempAlerter.Play(1);
        await System.Threading.Tasks.Task.Delay(900);
        TempAlerter.Play(2);
    }

    private void Unit_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string t) return;
        _app.SetSpeedUnit(t);
    }
    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string t) return;
        _app.SetTheme(t);
        BuildList();
        BuildSwatches();
    }

    private void Layout_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string l) return;
        S.SetLayout(S.Mode, l);
        Commit();
    }

    private void Style_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string t) return;
        S.GraphStyle = t;
        Commit();
        BuildList();
    }

    private void Size_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        SizeValue.Text = $"{SizeSlider.Value:0}%";
        S.SetScale(S.Mode, SizeSlider.Value / 100.0);
        S.Save();
        _debounce.Stop();
        _debounce.Start();
    }

    private void ShowWidget_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _app.SetBarVisible(ShowWidget.IsChecked == true);
    }

    private void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _app.SetStartWithWindows(AutoStart.IsChecked == true);
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _undoItems = S.Items.Select(x => new WidgetItem { Key = x.Key, Visible = x.Visible, Style = x.Style }).ToList();
        _undoScale = S.ScaleFor(S.Mode);
        S.ResetItems();
        S.SetScale(S.Mode, 1.0);
        S.Save();
        _app.ApplyLive();
        Reload();
        UndoResetButton.Visibility = Visibility.Visible;
    }

    private void UndoReset_Click(object sender, RoutedEventArgs e)
    {
        if (_undoItems == null) return;
        S.Items = _undoItems;
        S.SetScale(S.Mode, _undoScale);
        _undoItems = null;
        UndoResetButton.Visibility = Visibility.Collapsed;
        S.Save();
        _app.ApplyLive();
        Reload();
    }

    // ───────────────────────── widget list ─────────────────────────
    private void BuildList()
    {
        ItemsList.Children.Clear();
        for (int i = 0; i < S.Items.Count; i++)
        {
            var item = S.Items[i];
            int index = i;

            var row = new Border
            {
                Background = Palette.TrackBrush, CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 6, 6, 6), Margin = new Thickness(0, 0, 0, 6),
            };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            string label = AppSettings.LabelFor(item.Key);
            var cb = new CheckBox
            {
                Content = label, IsChecked = item.Visible, VerticalAlignment = VerticalAlignment.Center,
            };
            cb.Click += (_, _) => { item.Visible = cb.IsChecked == true; Commit(); };
            g.Children.Add(cb);

            // graph switch: only for readings that have a graph (not logo, clock or Wi-Fi signal)
            bool hasGraph = item.Key is not ("brand" or "clock" or "wifi");
            if (hasGraph)
            {
                bool speed = item.Key is "down" or "up";
                var cycle = speed ? new[] { "", "Neon", "Line", "None" } : new[] { "" }.Concat(AppSettings.Styles).ToArray();
                var sb = new Button
                {
                    Width = 104, Height = 26, Margin = new Thickness(0, 0, 8, 0), FontSize = 11, Padding = new Thickness(0),
                    Style = (Style)System.Windows.Application.Current.FindResource("SecondaryButton"),
                    ToolTip = "Click to change the graph look for this widget",
                };
                void Refresh()
                {
                    string styleText = string.IsNullOrEmpty(item.Style)
                        ? "Default · " + AppSettings.StyleLabel(S.GraphStyle) : AppSettings.StyleLabel(item.Style);
                    sb.Content = styleText;
                    AutomationProperties.SetName(sb, $"{label} graph style: {styleText}");
                }
                Refresh();
                sb.Click += (_, _) =>
                {
                    int i2 = Array.IndexOf(cycle, item.Style ?? "");
                    item.Style = cycle[(i2 + 1) % cycle.Length];
                    Refresh();
                    Commit();
                };
                Grid.SetColumn(sb, 1);
                g.Children.Add(sb);
            }

            var up = MoveButton("▲", index > 0, $"Move {label} up", () => Move(index, -1));
            Grid.SetColumn(up, 2);
            g.Children.Add(up);
            var down = MoveButton("▼", index < S.Items.Count - 1, $"Move {label} down", () => Move(index, +1));
            Grid.SetColumn(down, 3);
            g.Children.Add(down);

            row.Child = g;
            ItemsList.Children.Add(row);
        }
    }

    private static Button MoveButton(string glyph, bool enabled, string accessibleName, Action click)
    {
        var b = new Button
        {
            Content = glyph, Width = 30, Height = 26, Margin = new Thickness(4, 0, 0, 0), FontSize = 10,
            IsEnabled = enabled, Opacity = enabled ? 1 : 0.3, ToolTip = accessibleName,
            Style = (Style)System.Windows.Application.Current.FindResource("SecondaryButton"),
            Padding = new Thickness(0),
        };
        AutomationProperties.SetName(b, accessibleName);
        b.Click += (_, _) => click();
        return b;
    }

    private void Move(int index, int delta)
    {
        int j = index + delta;
        if (j < 0 || j >= S.Items.Count) return;
        (S.Items[index], S.Items[j]) = (S.Items[j], S.Items[index]);
        Commit();
        BuildList();
    }

    private void Commit()
    {
        S.Save();
        _app.ApplyLive();
    }
}
