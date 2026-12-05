using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace HusnexaLiveGauge.Services;

/// <summary>"Which apps use the most right now" for RAM, CPU, disk, GPU/NPU and network – asked only when the mouse rests on a widget.</summary>
public static class TopApps
{
    public sealed record Row(string Name, string Value);

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessIoCounters(IntPtr h, out IO_COUNTERS c);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase) { "Idle", "System Idle Process", "_Total" };

    private static string Pretty(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];

    private static List<Row> Top3(Dictionary<string, double> byName, Func<double, string> fmt, double min = 0) =>
        byName.Where(kv => kv.Value > min && !Skip.Contains(kv.Key))
              .OrderByDescending(kv => kv.Value).Take(3)
              .Select(kv => new Row(Pretty(kv.Key), fmt(kv.Value))).ToList();

    /// <param name="kind">ram, cpu, disk, net, or gpu:&lt;LUID key&gt; / npu:&lt;LUID key&gt;</param>
    public static Task<List<Row>> QueryAsync(string kind, App app) => Task.Run(async () =>
    {
        try
        {
            if (kind == "ram") return Ram();
            if (kind == "cpu") return await Delta(p => p.TotalProcessorTime.TotalSeconds, (d, secs) => d / secs / Environment.ProcessorCount * 100, v => $"{v:0.#}%");
            if (kind == "disk") return await DiskIo();
            if (kind.StartsWith("gpu:") || kind.StartsWith("npu:")) return await Gpu(kind[4..], kind.StartsWith("npu:"));
            if (kind == "net") return Net(app);
        }
        catch { /* fall through: nothing to show */ }
        return new List<Row>();
    });

    private static List<Row> Ram()
    {
        var sum = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try { sum[p.ProcessName] = sum.GetValueOrDefault(p.ProcessName) + p.WorkingSet64; }
            catch { /* protected process */ }
            finally { p.Dispose(); }
        }
        return Top3(sum, v => Fmt.Bytes(v));
    }

    /// <summary>Two readings 0.6 s apart; the change per second is each app's current load.</summary>
    private static async Task<List<Row>> Delta(Func<Process, double> read, Func<double, double, double> rate, Func<double, string> fmt)
    {
        Dictionary<int, (string name, double v)> Take()
        {
            var d = new Dictionary<int, (string, double)>();
            foreach (var p in Process.GetProcesses())
            {
                try { d[p.Id] = (p.ProcessName, read(p)); }
                catch { /* protected process */ }
                finally { p.Dispose(); }
            }
            return d;
        }

        var sw = Stopwatch.StartNew();
        var a = Take();
        await Task.Delay(600);
        var b = Take();
        double secs = sw.Elapsed.TotalSeconds;

        var byName = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (pid, nv) in b)
            if (a.TryGetValue(pid, out var old))
                byName[nv.name] = byName.GetValueOrDefault(nv.name) + rate(Math.Max(0, nv.v - old.v), secs);
        return Top3(byName, fmt, 0.04);
    }

    private static async Task<List<Row>> DiskIo()
    {
        Dictionary<int, (string name, ulong bytes)> Take()
        {
            var d = new Dictionary<int, (string, ulong)>();
            foreach (var p in Process.GetProcesses())
            {
                IntPtr h = IntPtr.Zero;
                try
                {
                    h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                    if (h != IntPtr.Zero && GetProcessIoCounters(h, out var c)) d[p.Id] = (p.ProcessName, c.ReadBytes + c.WriteBytes);
                }
                catch { /* ignore */ }
                finally { if (h != IntPtr.Zero) CloseHandle(h); p.Dispose(); }
            }
            return d;
        }

        var sw = Stopwatch.StartNew();
        var a = Take();
        await Task.Delay(600);
        var b = Take();
        double secs = sw.Elapsed.TotalSeconds;

        var byName = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (pid, nv) in b)
            if (a.TryGetValue(pid, out var old) && nv.bytes >= old.bytes)
                byName[nv.name] = byName.GetValueOrDefault(nv.name) + (nv.bytes - old.bytes) / secs;
        return Top3(byName, v => Fmt.ByteRate(v), 1024);
    }

    private static readonly Regex Pid = new(@"pid_(\d+)", RegexOptions.Compiled);
    private static readonly Regex LuidRx = new(@"luid_0x([0-9a-fA-F]+)_0x([0-9a-fA-F]+)", RegexOptions.Compiled);

    private static async Task<List<Row>> Gpu(string luidKey, bool npu)
    {
        var cat = new PerformanceCounterCategory("GPU Engine");
        var counters = new List<(int pid, PerformanceCounter c)>();
        foreach (var inst in cat.GetInstanceNames())
        {
            var lm = LuidRx.Match(inst);
            var pm = Pid.Match(inst);
            if (!lm.Success || !pm.Success) continue;
            ulong luid = (Convert.ToUInt64(lm.Groups[1].Value, 16) << 32) | Convert.ToUInt64(lm.Groups[2].Value, 16);
            if (luid.ToString("X") != luidKey) continue;
            bool neural = inst.Contains("engtype_Neural", StringComparison.OrdinalIgnoreCase);
            if (neural != npu) continue;
            try { counters.Add((int.Parse(pm.Groups[1].Value), new PerformanceCounter("GPU Engine", "Utilization Percentage", inst, true))); }
            catch { /* instance vanished */ }
        }

        try
        {
            foreach (var (_, c) in counters) c.NextValue();      // first reading is always 0
            await Task.Delay(600);

            var byPid = new Dictionary<int, double>();
            foreach (var (pid, c) in counters)
            {
                try { byPid[pid] = byPid.GetValueOrDefault(pid) + c.NextValue(); }
                catch { /* instance vanished */ }
            }

            var byName = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var (pid, v) in byPid)
            {
                if (v < 0.1) continue;
                try
                {
                    using var p = Process.GetProcessById(pid);
                    byName[p.ProcessName] = byName.GetValueOrDefault(p.ProcessName) + Math.Min(100, v);
                }
                catch { /* process ended */ }
            }
            return Top3(byName, v => $"{Math.Min(100, v):0.#}%", 0.1);
        }
        finally
        {
            foreach (var (_, c) in counters) c.Dispose();
        }
    }

    private static List<Row> Net(App app)
    {
        if (!app.AppUsage.Running) return new List<Row> { new("Needs administrator mode", "") };
        return app.AppUsage.Query(AppUsagePeriod.Now).Take(3).Select(r => new Row(r.Name, Fmt.SpeedShort(r.Total))).ToList();
    }
}
