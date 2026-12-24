using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HusnexaLiveGauge.Services;

public sealed class WidgetItem
{
    public string Key { get; set; } = "";
    public bool Visible { get; set; } = true;
    public bool Graph { get; set; } = true;   // (older versions) kept so old settings files still load
    public string Style { get; set; } = "";   // "" = use the default style; else Bar, VBar, Line, Neon, Ring or None
}

/// <summary>Everything the user can customise; saved as JSON in %LOCALAPPDATA%\HusnexaLiveGauge.</summary>
public sealed class AppSettings
{
    public const string ModeCorner = "Corner";     // compact panel above the clock
    public const string ModeBar = "Bar";           // full-width bar above the taskbar
    public const string ModeTaskbar = "Taskbar";   // inside the taskbar, left of the clock

    public string Mode { get; set; } = ModeCorner;
    public bool WidgetVisible { get; set; } = true;
    public bool StartWithWindows { get; set; }

    public double CornerScale { get; set; } = 1.0;
    public double BarScale { get; set; } = 1.0;
    public double TaskbarScale { get; set; } = 1.0;

    public const string LayoutRow = "Row";         // one line, items side by side
    public const string LayoutGrid2 = "Grid2";     // compact: two rows
    public const string LayoutGrid3 = "Grid3";     // compact: three rows
    public const string LayoutColumn = "Column";   // one tall column

    public const string LayoutTiles = "Tiles";     // compact upright tiles: graph rising upward + two text lines (made for the taskbar)

    public int Version { get; set; }

    /// <summary>"Dark" or "Light" look of the whole app (and the widget panels).</summary>
    public string Theme { get; set; } = "Dark";

    /// <summary>Widget text colour as #RRGGBB; empty = automatic (follows the theme / the Windows taskbar).</summary>
    public string TextColor { get; set; } = "";

    /// <summary>Soft beep when CPU / GPU temperature passes TempAlertStart, then at every further 5°C.</summary>
    public bool CheckUpdates { get; set; } = true;
    public bool TempAlert { get; set; } = true;
    public int TempAlertStart { get; set; } = 50;

    /// <summary>Write every temperature to a CSV file (one file per day) every LogIntervalSec seconds.</summary>
    public bool LogTemps { get; set; }
    public int LogIntervalSec { get; set; } = 10;

    /// <summary>"Off", "Sleep", "Hibernate" or "Shutdown" when a CPU/GPU stays at OverheatTemp or more for 10 seconds.</summary>
    public string OverheatAction { get; set; } = "Off";
    public int OverheatTemp { get; set; } = 95;

    /// <summary>"Bits" = Kbps / Mbps, "Bytes" = KB/s / MB/s.</summary>
    public string SpeedUnit { get; set; } = "Bits";

    /// <summary>Individual text colours per role (key = role, value = #RRGGBB; missing/empty = automatic).</summary>
    public Dictionary<string, string> RoleColors { get; set; } = new();

    public static readonly (string key, string label)[] ColorRoles =
    {
        ("label", "Names (CPU, RAM, GPU…)"), ("value", "Numbers (15%, 4 GB…)"), ("down", "Download speed + arrow"),
        ("up", "Upload speed + arrow"), ("temp", "Temperature"), ("brand", "Name “M. Husnan”"), ("clock", "Clock"),
    };

    public string RoleColor(string role) => RoleColors.TryGetValue(role, out var c) && !string.IsNullOrWhiteSpace(c) ? c : "";
    public string CornerLayout { get; set; } = LayoutColumn;
    public string BarLayout { get; set; } = LayoutRow;
    public string TaskbarLayout { get; set; } = LayoutTiles;

    /// <summary>Master switch for the live graphs (each widget can also opt out). Off = plain bars.</summary>
    public bool GraphsOn { get; set; } = true;

    /// <summary>Default look for every widget graph: Bar, VBar, Line, Neon, Ring or None (numbers only).</summary>
    public string GraphStyle { get; set; } = "Neon";

    public static readonly string[] Styles = { "Bar", "VBar", "Line", "Neon", "Ring", "None" };

    public static string StyleLabel(string s) => s switch
    {
        "Bar" => "Bar",
        "VBar" => "Upright bar",
        "Line" => "Line graph",
        "Neon" => "Neon graph",
        "Ring" => "Ring",
        "None" => "Numbers only",
        _ => "Default",
    };

    /// <summary>The look for one widget: its own choice if it has one, else the default.</summary>
    public string StyleFor(string key)
    {
        var own = Items.FirstOrDefault(i => i.Key == key)?.Style;
        return own != null && Styles.Contains(own) ? own : GraphStyle;
    }

    public string LayoutFor(string mode) => mode switch
    {
        ModeBar => BarLayout,
        ModeTaskbar => TaskbarLayout,
        _ => CornerLayout,
    };

    public void SetLayout(string mode, string layout)
    {
        if (mode == ModeBar) BarLayout = layout;
        else if (mode == ModeTaskbar) TaskbarLayout = layout;
        else CornerLayout = layout;
    }

    public double CornerOffsetRight { get; set; } = 4;
    public double CornerOffsetBottom { get; set; } = 4;

    public List<WidgetItem> Items { get; set; } = new();

    public static readonly string[] DefaultOrder =
        { "brand", "cpu", "ram", "disk", "gpu0", "gpu1", "npu0", "down", "up", "wifi", "clock" };

    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HusnexaLiveGauge");
    private static readonly string FilePath = Path.Combine(Dir, "settings.json");

    public double ScaleFor(string mode) => mode switch
    {
        ModeBar => BarScale,
        ModeTaskbar => TaskbarScale,
        _ => CornerScale,
    };

    public void SetScale(string mode, double v)
    {
        v = Math.Clamp(v, 0.6, 2.0);
        if (mode == ModeBar) BarScale = v;
        else if (mode == ModeTaskbar) TaskbarScale = v;
        else CornerScale = v;
    }

    public static string LabelFor(string key) => key switch
    {
        "brand" => "Logo and name",
        "cpu" => "CPU",
        "ram" => "RAM",
        "disk" => "Disk",
        "down" => "Download speed",
        "up" => "Upload speed",
        "wifi" => "Wi-Fi",
        "clock" => "Clock",
        _ when key.StartsWith("gpu") => "GPU " + key[3..],
        _ when key.StartsWith("npu") => "NPU " + key[3..],
        _ => key,
    };

    /// <summary>Makes sure every known widget is present (new ones are appended) and no duplicates remain.</summary>
    public void Normalize()
    {
        Items = Items.Where(i => !string.IsNullOrWhiteSpace(i.Key)).GroupBy(i => i.Key).Select(g => g.First()).ToList();
        foreach (var k in DefaultOrder)
            if (Items.All(i => i.Key != k)) Items.Add(new WidgetItem { Key = k });
        if (Version < 2) { TaskbarLayout = LayoutTiles; GraphStyle = "Neon"; Version = 2; }   // new defaults for the taskbar
        if (Version < 3)
        {
            // the old on/off switch becomes a style: off meant plain bars
            if (!GraphsOn) GraphStyle = "Bar";
            GraphsOn = true;
            Version = 3;
        }
        if (!Styles.Contains(GraphStyle)) GraphStyle = "Neon";
        if (Theme != "Light") Theme = "Dark";
        TextColor ??= "";
        if (SpeedUnit != "Bytes") SpeedUnit = "Bits";
        if (OverheatAction is not ("Sleep" or "Hibernate" or "Shutdown")) OverheatAction = "Off";
        if (LogIntervalSec < 2) LogIntervalSec = 10;
        RoleColors ??= new();
        static double Sane(double v) => double.IsFinite(v) ? Math.Clamp(v, 0.6, 2.0) : 1.0;
        CornerScale = Sane(CornerScale); BarScale = Sane(BarScale); TaskbarScale = Sane(TaskbarScale);
        OverheatTemp = Math.Clamp(OverheatTemp, 70, 110);
        Items ??= new();
        string[] okLayouts = { LayoutRow, LayoutGrid2, LayoutGrid3, LayoutColumn, LayoutTiles };
        if (!okLayouts.Contains(CornerLayout)) CornerLayout = LayoutColumn;
        if (!okLayouts.Contains(BarLayout)) BarLayout = LayoutRow;
        if (!okLayouts.Contains(TaskbarLayout)) TaskbarLayout = LayoutTiles;
        if (Mode != ModeCorner && Mode != ModeBar && Mode != ModeTaskbar) Mode = ModeCorner;
    }

    public void ResetItems()
    {
        Items = DefaultOrder.Select(k => new WidgetItem { Key = k }).ToList();
    }

    public static AppSettings Load()
    {
        foreach (var path in new[] { FilePath, FilePath + ".bak" })
        {
            try
            {
                if (!File.Exists(path)) continue;
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
                if (s != null) { s.Normalize(); return s; }
            }
            catch (Exception ex) { Safe.Log("settings", ex); }
        }

        var d = new AppSettings { Version = 3 };
        d.ResetItems();
        return d;
    }
    public void Save()
    {
        try
        {
            Safe.WriteAtomic(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { Safe.Log("settings save", ex); }
    }
}
