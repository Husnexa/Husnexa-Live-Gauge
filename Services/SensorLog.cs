using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HusnexaLiveGauge.Services;

/// <summary>Session min / max per temperature sensor, optional CSV logging, and optional overheat protection (the "Core Temp" style functions).</summary>
public sealed class SensorLog
{
    private static readonly string LogDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HusnexaLiveGauge", "logs");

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
        Guard(temps, st, notify);
    }

    // ───────────────────────── CSV log ─────────────────────────
    private DateTime _lastLog = DateTime.MinValue;
    private string? _logPath;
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
            Directory.CreateDirectory(LogDir);
            string path = Path.Combine(LogDir, $"temps-{now:yyyy-MM-dd}.csv");

            var values = new Dictionary<string, double>();
            foreach (var c in s.Cores)
                if (c.TempC is { } ct) values[$"{c.Name} temp C"] = ct;
            foreach (var t in temps) values[$"{t.Group} {t.Name} C"] = t.Value;
            values["CPU load %"] = s.Cpu;
            values["RAM %"] = s.RamPct;
            if (s.CpuPackageW is { } w) values["CPU power W"] = w;

            if (_logPath != path || _columns == null)
            {
                _logPath = path;
                _columns = values.Keys.ToArray();
                if (!File.Exists(path))
                    File.WriteAllText(path, "time," + string.Join(",", _columns.Select(Csv)) + Environment.NewLine, Encoding.UTF8);
            }

            var row = new StringBuilder(now.ToString("yyyy-MM-dd HH:mm:ss"));
            foreach (var col in _columns)
                row.Append(',').Append(values.TryGetValue(col, out var v) ? v.ToString("0.#", CultureInfo.InvariantCulture) : "");
            File.AppendAllText(path, row + Environment.NewLine, Encoding.UTF8);
            LogError = "";
        }
        catch (Exception ex) { LogError = ex.Message; }          // keep running, but tell the Sensors tab
    }

    private static string Csv(string s) => s.Contains(',') ? "\"" + s + "\"" : s;

    // ───────────────────────── overheat protection ─────────────────────────
    private int _hotSeconds;
    private bool _fired;
    private int _countdown;            // seconds left before Sleep / Hibernate happens (Shutdown has Windows' own 30 s timer)
    private string _pending = "";

    /// <summary>What the Sensors tab shows about the protection: "" when off.</summary>
    public string GuardStatus { get; private set; } = "";

    private void Guard(List<SensorReading> temps, AppSettings st, Action<string> notify)
    {
        if (st.OverheatAction == "Off")
        {
            CancelPending(notify, quiet: true);
            _hotSeconds = 0; _fired = false; GuardStatus = "";
            return;
        }

        double limit = Math.Clamp(st.OverheatTemp, 70, 110);
        var hot = temps.Where(t => t.Group is "CPU" or "GPU").OrderByDescending(t => t.Value).FirstOrDefault();
        double peak = hot?.Value ?? 0;

        // a pending action is cancelled as soon as the PC cools below the limit
        if (_pending.Length > 0)
        {
            if (peak < limit)
            {
                CancelPending(notify, quiet: false);
            }
            else if (_pending != "Shutdown" && --_countdown <= 0)
            {
                string a = _pending; _pending = "";
                Run(a);
            }
            else GuardStatus = $"{_pending} in {_countdown} s unless it cools below {limit:0}°C";
            if (_pending.Length > 0) return;
        }

        if (peak >= limit) _hotSeconds++;
        else
        {
            _hotSeconds = 0;
            if (_fired && peak < limit - 10) _fired = false;     // re-arm once it has cooled right down
        }

        GuardStatus = hot == null
            ? $"Armed ({st.OverheatAction} at {limit:0}°C) – but no CPU/GPU temperature is readable (CPU needs administrator mode)"
            : $"Armed: {st.OverheatAction} if {hot.Name} stays at {limit:0}°C or more for 10 s (now {peak:0}°C)";

        if (_hotSeconds >= 10 && !_fired)                          // must stay over the limit for 10 s: ignore one-second spikes
        {
            _fired = true;
            _pending = st.OverheatAction;
            _countdown = 30;
            notify($"{hot!.Name} reached {peak:0}°C – {st.OverheatAction.ToLowerInvariant()} in 30 s. It cancels itself if the PC cools down.");
            if (_pending == "Shutdown") Run("Shutdown");           // Windows counts the 30 s itself
            GuardStatus = $"{_pending} in 30 s unless it cools below {limit:0}°C";
        }
    }

    private void CancelPending(Action<string> notify, bool quiet)
    {
        if (_pending.Length == 0) return;
        if (_pending == "Shutdown")
        {
            try { Process.Start(new ProcessStartInfo("shutdown", "/a") { CreateNoWindow = true, UseShellExecute = false }); } catch { }
        }
        _pending = "";
        if (!quiet) notify("Temperature is back below the limit – the planned " + "action was cancelled.");
    }

    private static void Run(string action)
    {
        try
        {
            switch (action)
            {
                case "Shutdown":
                    Process.Start(new ProcessStartInfo("shutdown", "/s /t 30 /c \"Husnexa Live Gauge: overheating – shutting down. Cancel: run  shutdown /a\"") { CreateNoWindow = true, UseShellExecute = false });
                    break;
                case "Hibernate":
                    Process.Start(new ProcessStartInfo("shutdown", "/h") { CreateNoWindow = true, UseShellExecute = false });
                    break;
                case "Sleep":
                    Process.Start(new ProcessStartInfo("rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0") { CreateNoWindow = true, UseShellExecute = false });
                    break;
            }
        }
        catch { /* could not run the action */ }
    }
}
