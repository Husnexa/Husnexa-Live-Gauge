using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;

namespace HusnexaLiveGauge.Services;

public enum AppUsagePeriod { Now, Today, Days7, Days30 }

public sealed record AppRow(string Name, double Down, double Up)
{
    public double Total => Down + Up;
}

/// <summary>
/// Per-application network usage. Windows only hands this out through event tracing (ETW), which needs
/// an elevated process, so the tracker runs only when the app was started as administrator.
/// Source: the "Microsoft-Windows-Kernel-Network" provider (TCP/UDP send and receive, per process).
/// </summary>
public sealed class AppUsageTracker : IDisposable
{
    private readonly object _lock = new();

    // bytes seen since the last Tick()
    private readonly Dictionary<string, long[]> _pending = new();
    // speeds during the last second
    private Dictionary<string, double[]> _rates = new();
    // date -> app -> [down, up]
    private Dictionary<string, Dictionary<string, long[]>> _days = new();

    private readonly Dictionary<int, (string name, long stamp)> _names = new();
    private TraceEventSession? _session;
    private long _events;
    private DateTime _lastTick = DateTime.UtcNow;

    public string Status { get; private set; } = "Not started";
    public bool Running { get; private set; }
    public long EventCount => System.Threading.Interlocked.Read(ref _events);

    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HusnexaLiveGauge");
    private static readonly string FilePath = Path.Combine(Dir, "appusage.json");

    private static string Key(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // ───────────────────────── lifecycle ─────────────────────────
    public void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var d = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, long[]>>>(File.ReadAllText(FilePath));
            if (d != null) lock (_lock) _days = d;
        }
        catch { /* start fresh */ }
    }

    public void Save()
    {
        try
        {
            string json;
            lock (_lock)
            {
                var cutoff = Key(DateTime.Today.AddDays(-40));
                foreach (var k in _days.Keys.Where(k => string.CompareOrdinal(k, cutoff) < 0).ToList()) _days.Remove(k);
                json = JsonSerializer.Serialize(_days);
            }
            Safe.WriteAtomic(FilePath, json);
        }
        catch (Exception ex) { Safe.Log("history save", ex); }
    }

    public void Start(bool isAdmin)
    {
        if (Running) return;
        if (!isAdmin)
        {
            Status = "Needs administrator";
            return;
        }

        try
        {
            _session = new TraceEventSession("HusnexaLiveGauge-Network-" + Process.GetCurrentProcess().SessionId) { StopOnDispose = true };

            var parser = new RegisteredTraceEventParser(_session.Source);
            parser.All += OnEvent;
            _session.EnableProvider("Microsoft-Windows-Kernel-Network");

            var session = _session;
            _ = Task.Run(() =>
            {
                try { session.Source.Process(); }
                catch (Exception ex) { Status = "Stopped: " + ex.Message; Running = false; }
            });

            Running = true;
            Status = "Capturing";
        }
        catch (Exception ex)
        {
            Status = "Could not start: " + ex.Message;
            Running = false;
            try { _session?.Dispose(); } catch { }
            _session = null;
        }
    }

    // ───────────────────────── events (ETW thread) ─────────────────────────
    private void OnEvent(TraceEvent e)
    {
        try
        {
            if (e.ProviderName != "Microsoft-Windows-Kernel-Network") return;

            int id = (int)e.ID;
            // 10/26 TCP send (v4/v6), 11/27 TCP receive, 42/58 UDP send, 43/59 UDP receive
            bool send = id is 10 or 26 or 42 or 58;
            bool recv = id is 11 or 27 or 43 or 59;
            if (!send && !recv) return;

            var dest = Convert.ToString(e.PayloadByName("daddr"), CultureInfo.InvariantCulture) ?? "";
            if (dest.StartsWith("127.") || dest == "::1") return;      // ignore loopback

            int pid = Convert.ToInt32(e.PayloadByName("PID"), CultureInfo.InvariantCulture);
            long size = Convert.ToInt64(e.PayloadByName("size"), CultureInfo.InvariantCulture);
            if (size <= 0) return;

            System.Threading.Interlocked.Increment(ref _events);
            string name = NameOf(pid);

            lock (_lock)
            {
                if (!_pending.TryGetValue(name, out var v)) _pending[name] = v = new long[2];
                if (recv) v[0] += size; else v[1] += size;
            }
        }
        catch { /* ignore a malformed event */ }
    }

    private string NameOf(int pid)
    {
        long now = Environment.TickCount64;
        (string name, long stamp) known;
        lock (_lock)
        {
            // Windows reuses process ids, so a remembered name is only trusted for a few seconds
            if (_names.TryGetValue(pid, out known) && now - known.stamp < 5000) return known.name;
        }

        string name;
        if (pid == 4 || pid == 0) name = "System";
        else
        {
            try { using var p = Process.GetProcessById(pid); name = p.ProcessName; }
            catch { name = known.name ?? "Short-lived apps"; }   // already ended
        }

        lock (_lock)
        {
            if (_names.Count > 3000) _names.Clear();
            _names[pid] = (name, now);
        }
        return name;
    }

    // ───────────────────────── once a second ─────────────────────────
    public void Tick()
    {
        var now = DateTime.UtcNow;
        double dt = Math.Max(0.2, (now - _lastTick).TotalSeconds);
        _lastTick = now;

        lock (_lock)
        {
            var rates = new Dictionary<string, double[]>();
            var day = Key(DateTime.Today);
            if (!_days.TryGetValue(day, out var today)) _days[day] = today = new Dictionary<string, long[]>();

            foreach (var kv in _pending)
            {
                rates[kv.Key] = new[] { kv.Value[0] / dt, kv.Value[1] / dt };
                if (!today.TryGetValue(kv.Key, out var t)) today[kv.Key] = t = new long[2];
                t[0] += kv.Value[0];
                t[1] += kv.Value[1];
            }
            _pending.Clear();
            _rates = rates;
        }
    }

    // ───────────────────────── queries ─────────────────────────
    public List<AppRow> Query(AppUsagePeriod period)
    {
        lock (_lock)
        {
            if (period == AppUsagePeriod.Now)
                return _rates.Select(kv => new AppRow(kv.Key, kv.Value[0], kv.Value[1]))
                             .Where(r => r.Total >= 1).OrderByDescending(r => r.Total).ToList();

            int days = period switch { AppUsagePeriod.Today => 1, AppUsagePeriod.Days7 => 7, _ => 30 };
            var sum = new Dictionary<string, long[]>();
            for (int i = 0; i < days; i++)
            {
                if (!_days.TryGetValue(Key(DateTime.Today.AddDays(-i)), out var day)) continue;
                foreach (var kv in day)
                {
                    if (!sum.TryGetValue(kv.Key, out var s)) sum[kv.Key] = s = new long[2];
                    s[0] += kv.Value[0];
                    s[1] += kv.Value[1];
                }
            }
            return sum.Select(kv => new AppRow(kv.Key, kv.Value[0], kv.Value[1])).OrderByDescending(r => r.Total).ToList();
        }
    }

    public void Dispose()
    {
        try { _session?.Dispose(); } catch { }
        _session = null;
        Running = false;
    }
}
