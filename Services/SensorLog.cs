using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HusnexaLiveGauge.Services;

/// <summary>Session min / max per temperature sensor, optional CSV logging, and optional overheat protection (the "Core Temp" style functions).</summary>
public sealed class SensorLog
{
    private static readonly string LogDir = Path.Combine(Safe.DataDir, "logs");

    public static string LogFolder => LogDir;

    /// <summary>All temperatures in one list: the sensors plus the GPUs (and the CPU package if only that is known).</summary>
    public static List<SensorReading> AllTemps(Snapshot s)
    {
        var list = new List<SensorReading>(s.Sensors);
        foreach (var g in s.Gpus)
            if (g.TempC is { } t) list.Add(new SensorReading { Group = "GPU", Device = g.Name, Name = g.Id + " core", Value = t });
        if (s.CpuTempC is { } c && !list.Any(x => x.Group == "CPU"))
            list.Add(new SensorReading { Group = "CPU", Device = "CPU", Name = "CPU package", Value = c });
        return list;
    }

    // ───────────────────────── min / max ─────────────────────────
    private readonly Dictionary<string, (double min, double max)> _stats = new();
    public (double min, double max) StatsFor(string key) => _stats.TryGetValue(key, out var v) ? v : (double.NaN, double.NaN);
    public void ResetStats() => _stats.Clear();

    public void Update(Snapshot s, AppSettings st, Action<string> notify)
    {
        var temps = AllTemps(s);
        foreach (var t in temps)
        {
            _stats[t.Key] = _stats.TryGetValue(t.Key, out var v) ? (Math.Min(v.min, t.Value), Math.Max(v.max, t.Value)) : (t.Value, t.Value);
        }
        foreach (var c in s.Cores)
            if (c.TempC is { } ct)
            {
                string k = "Core|" + c.Name;
                _stats[k] = _stats.TryGetValue(k, out var v) ? (Math.Min(v.min, ct), Math.Max(v.max, ct)) : (ct, ct);
            }

        Log(s, st, temps);
        Guard(s, st, notify);
    }

    // ───────────────────────── CSV log ─────────────────────────
    private const int KeepLogDays = 90;
    private DateTime _lastLog = DateTime.MinValue;
    private DateTime _lastCleanup = DateTime.MinValue;
    private string? _logPath;
    private string? _logDay;
    private string[]? _columns;

    /// <summary>Empty when logging works (or is off); otherwise why the last write failed.</summary>
    public string LogError { get; private set; } = "";

    private void Log(Snapshot s, AppSettings st, List<SensorReading> temps)
    {
        if (!st.LogTemps) { _columns = null; _logPath = null; LogError = ""; return; }
        var now = DateTime.Now;
        if ((now - _lastLog).TotalSeconds < Math.Max(2, st.LogIntervalSec)) return;
        _lastLog = now;

        try
        {
            var values = new Dictionary<string, double>();
            foreach (var c in s.Cores)
                if (c.TempC is { } ct) values[$"{c.Name} temp C"] = ct;
            foreach (var t in temps)
            {
                string name = $"{t.Group} {t.Device} {t.Name} C";
                string key = name;
                for (int n = 2; values.ContainsKey(key); n++) key = $"{name} ({n})";
                values[key] = t.Value;
            }
            values["CPU load %"] = s.Cpu;
            values["RAM %"] = s.RamPct;
            if (s.CpuPackageW is { } w) values["CPU power W"] = w;

            string day = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (_logDay != day || _columns == null || _logPath == null)
            {
                _logDay = day;
                _columns = values.Keys.ToArray();
                _logPath = PickFile(day, Header(_columns));
                CleanUp(now);
            }

            var row = new StringBuilder(now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            foreach (var col in _columns)
                row.Append(',').Append(values.TryGetValue(col, out var v) ? v.ToString("0.#", CultureInfo.InvariantCulture) : "");
            Safe.Append(_logPath, row + Environment.NewLine);
            LogError = "";
        }
        catch (Exception ex) { LogError = ex.Message; }          // keep running, but tell the Sensors tab
    }

    private static string Header(string[] columns) => "time," + string.Join(",", columns.Select(Csv));

    /// <summary>Today's file; if the sensors changed since it was started, a new numbered file so columns stay right.</summary>
    private static string PickFile(string day, string header)
    {
        for (int n = 1; ; n++)
        {
            string path = Path.Combine(LogDir, n == 1 ? $"temps-{day}.csv" : $"temps-{day}-{n}.csv");
            if (!File.Exists(path)) { Safe.Append(path, header + Environment.NewLine); return path; }
            using var r = new StreamReader(path);
            if (r.ReadLine() == header || n >= 50) return path;
        }
    }

    private void CleanUp(DateTime now)
    {
        if ((now - _lastCleanup).TotalHours < 12) return;
        _lastCleanup = now;
        try
        {
            foreach (var f in Directory.GetFiles(LogDir, "temps-*.csv"))
                if (File.GetLastWriteTime(f) < now.AddDays(-KeepLogDays)) File.Delete(f);
        }
        catch { }
    }

    private static string Csv(string s) => s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    // ───────────────────────── overheat protection ─────────────────────────
    private const int HoldSeconds = 30;        // this long at or above the limit before anything happens
    private const int CountdownSeconds = 30;   // then this long to cancel
    private const int CoolSeconds = 5;         // this long clearly below the limit cancels
    private const int SnoozeMinutes = 10;      // after the user presses Cancel

    private int _hotSeconds, _coolSeconds;
    private DateTime _snoozeUntil = DateTime.MinValue;

    /// <summary>"Sleep", "Hibernate" or "Shutdown" while a countdown is running, else "".</summary>
    public string PendingAction { get; private set; } = "";
    public int SecondsLeft { get; private set; }

    /// <summary>What the Sensors tab shows about the protection: "" when off.</summary>
    public string GuardStatus { get; private set; } = "";

    /// <summary>The Cancel button of the countdown window.</summary>
    public void CancelByUser()
    {
        Reset();
        _snoozeUntil = DateTime.Now.AddMinutes(SnoozeMinutes);
    }

    private void Reset()
    {
        PendingAction = "";
        SecondsLeft = _hotSeconds = _coolSeconds = 0;
    }

    private void Guard(Snapshot s, AppSettings st, Action<string> notify)
    {
        if (st.OverheatAction == "Off")
        {
            Reset();
            _snoozeUntil = DateTime.MinValue;
            GuardStatus = "";
            return;
        }

        double limit = Math.Clamp(st.OverheatTemp, 70, 110);

        // only the CPU package and the GPU core: hot-spot and memory sensors run much hotter by design
        double peak = 0;
        string hot = "";
        if (s.CpuTempC is { } c) { peak = c; hot = "CPU"; }
        foreach (var g in s.Gpus)
            if (g.TempC is { } t && t > peak) { peak = t; hot = g.Id; }

        if (PendingAction.Length > 0)
        {
            _coolSeconds = peak < limit - 3 ? _coolSeconds + 1 : 0;
            if (_coolSeconds >= CoolSeconds)
            {
                Reset();                                            // ready to fire again if it heats up
                notify("Temperature is back below the limit – the planned action was cancelled.");
            }
            else if (--SecondsLeft <= 0)
            {
                string a = PendingAction;
                Reset();
                _snoozeUntil = DateTime.Now.AddMinutes(1);
                if (!Run(a)) notify($"Windows could not {a.ToLowerInvariant()} this PC. Please choose another action.");
                return;
            }
            else
            {
                GuardStatus = $"{PendingAction} in {SecondsLeft} s unless it cools down";
                return;
            }
        }

        if (hot.Length == 0)
        {
            _hotSeconds = 0;
            GuardStatus = "Not protecting: no CPU or GPU temperature can be read right now";
            return;
        }

        string cover = s.CpuTempC is null ? " (CPU temperature is not readable, GPU only)" : "";
        if (DateTime.Now < _snoozeUntil)
        {
            _hotSeconds = 0;
            GuardStatus = $"Paused until {_snoozeUntil:HH:mm}{cover}";
            return;
        }

        if (st.OverheatAction == "Hibernate" && !IsPwrHibernateAllowed())
        {
            _hotSeconds = 0;
            GuardStatus = "Not protecting: Hibernate is turned off in Windows. Choose Sleep or Shutdown.";
            return;
        }

        _hotSeconds = peak >= limit ? _hotSeconds + 1 : 0;
        GuardStatus = $"Armed: {st.OverheatAction} if the CPU or GPU stays at {limit:0}°C or more for {HoldSeconds} s (now {hot} {peak:0}°C){cover}";

        if (_hotSeconds >= HoldSeconds)
        {
            PendingAction = st.OverheatAction;
            SecondsLeft = CountdownSeconds;
            _coolSeconds = _hotSeconds = 0;
            notify($"{hot} reached {peak:0}°C – {PendingAction.ToLowerInvariant()} in {CountdownSeconds} s.");
            GuardStatus = $"{PendingAction} in {SecondsLeft} s unless it cools down";
        }
    }

    [System.Runtime.InteropServices.DllImport("powrprof.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.U1)]
    private static extern bool IsPwrHibernateAllowed();

    private static bool Run(string action)
    {
        try
        {
            switch (action)
            {
                case "Shutdown":
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Safe.SystemTool("shutdown.exe"),
                        "/s /f /t 0") { CreateNoWindow = true, UseShellExecute = false });
                    return true;
                case "Hibernate":
                    return System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Hibernate, false, false);
                case "Sleep":
                    return System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false);
                default:
                    return false;
            }
        }
        catch (Exception ex) { Safe.Log("overheat action", ex); return false; }
    }
}
