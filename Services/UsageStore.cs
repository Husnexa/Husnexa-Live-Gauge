using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HusnexaLiveGauge.Services;

/// <summary>
/// Daily internet usage (download / upload bytes), counted while Live Gauge is running and kept on disk.
/// </summary>
public sealed class UsageStore
{
    private readonly object _lock = new();
    private Dictionary<string, long[]> _days = new();

    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HusnexaLiveGauge");
    private static readonly string FilePath = Path.Combine(Dir, "usage.json");

    private static string Key(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public void Load()
    {
        foreach (var path in new[] { FilePath, FilePath + ".bak" })
        {
            try
            {
                if (!File.Exists(path)) continue;
                var d = JsonSerializer.Deserialize<Dictionary<string, long[]>>(File.ReadAllText(path));
                if (d != null) { lock (_lock) _days = d; return; }
            }
            catch (Exception ex) { Safe.Log("usage load", ex); }
        }
    }

    public void Save()
    {
        try
        {
            string json;
            lock (_lock)
            {
                // keep about 13 months
                var cutoff = Key(DateTime.Today.AddDays(-400));
                foreach (var k in _days.Keys.Where(k => string.CompareOrdinal(k, cutoff) < 0).ToList()) _days.Remove(k);
                json = JsonSerializer.Serialize(_days);
            }
            Safe.WriteAtomic(FilePath, json);
        }
        catch (Exception ex) { Safe.Log("history save", ex); }
    }

    public void Add(long down, long up)
    {
        if (down <= 0 && up <= 0) return;
        lock (_lock)
        {
            var k = Key(DateTime.Today);
            if (!_days.TryGetValue(k, out var v)) _days[k] = v = new long[2];
            v[0] += Math.Max(0, down);
            v[1] += Math.Max(0, up);
        }
    }

    /// <summary>Total over the inclusive date range.</summary>
    public (long down, long up) Range(DateTime from, DateTime to)
    {
        long d = 0, u = 0;
        lock (_lock)
        {
            for (var day = from.Date; day <= to.Date; day = day.AddDays(1))
                if (_days.TryGetValue(Key(day), out var v)) { d += v[0]; u += v[1]; }
        }
        return (d, u);
    }

    public (long down, long up) Today() => Range(DateTime.Today, DateTime.Today);
    public (long down, long up) Last7Days() => Range(DateTime.Today.AddDays(-6), DateTime.Today);
    public (long down, long up) ThisMonth() => Range(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), DateTime.Today);

    public DateTime? TrackedSince()
    {
        lock (_lock)
        {
            var first = _days.Keys.OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault();
            return first != null && DateTime.TryParseExact(first, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        }
    }

    public List<(string label, long down, long up)> Daily(int days)
    {
        var list = new List<(string, long, long)>();
        for (int i = days - 1; i >= 0; i--)
        {
            var day = DateTime.Today.AddDays(-i);
            var (d, u) = Range(day, day);
            list.Add((days <= 14 ? day.ToString("ddd d", CultureInfo.CurrentCulture) : day.ToString("d", CultureInfo.CurrentCulture), d, u));
        }
        return list;
    }

    public List<(string label, long down, long up)> Weekly(int weeks)
    {
        var list = new List<(string, long, long)>();
        for (int i = weeks - 1; i >= 0; i--)
        {
            var end = DateTime.Today.AddDays(-7 * i);
            var start = end.AddDays(-6);
            var (d, u) = Range(start, end);
            list.Add((start.ToString("d MMM", CultureInfo.CurrentCulture), d, u));
        }
        return list;
    }

    public List<(string label, long down, long up)> Monthly(int months)
    {
        var list = new List<(string, long, long)>();
        var first = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        for (int i = months - 1; i >= 0; i--)
        {
            var start = first.AddMonths(-i);
            var end = start.AddMonths(1).AddDays(-1);
            var (d, u) = Range(start, end);
            list.Add((start.ToString("MMM yy", CultureInfo.CurrentCulture), d, u));
        }
        return list;
    }
}
