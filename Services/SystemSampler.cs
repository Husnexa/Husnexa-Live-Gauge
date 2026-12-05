using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace HusnexaLiveGauge.Services;

/// <summary>
/// Reads live figures from Windows, the same sources Task Manager uses:
/// CPU "% Processor Utility", per-adapter "GPU Engine" counters (each GPU and the NPU separately),
/// per-disk "PhysicalDisk" counters and per-adapter network byte counters.
/// Sample() is meant to be called about once per second from a background thread.
/// </summary>
public sealed class SystemSampler : IDisposable
{
    // ───────────────────────── native ─────────────────────────
    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint Lo;
        public uint Hi;
        public readonly ulong Value => ((ulong)Hi << 32) | Lo;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private sealed class MEMORYSTATUSEX
    {
        public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX status);

    [StructLayout(LayoutKind.Sequential)]
    private struct PERFORMANCE_INFORMATION
    {
        public uint cb;
        public UIntPtr CommitTotal, CommitLimit, CommitPeak;
        public UIntPtr PhysicalTotal, PhysicalAvailable, SystemCache;
        public UIntPtr KernelTotal, KernelPaged, KernelNonpaged;
        public UIntPtr PageSize;
        public uint HandleCount, ProcessCount, ThreadCount;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetPerformanceInfo(ref PERFORMANCE_INFORMATION info, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    private const double GB = 1073741824.0;

    // ───────────────────────── state ─────────────────────────
    public HardwareInfo Info { get; } = new();

    private readonly TempReader _temps = new();

    // CPU
    private PerformanceCounter? _cpuUtil, _cpuPerf, _cpuFreq;
    private ulong _prevIdle, _prevKernel, _prevUser;
    private bool _haveCpuPrev;

    // GPU / NPU
    private sealed class GpuDev
    {
        public ulong Luid;
        public string Name = "";
        public double DedicatedTotalGb;
        public double SharedTotalGb;
        public int Vendor;
    }

    private readonly List<GpuDev> _regAdapters = new();
    private readonly Dictionary<string, CounterSample> _gpuPrev = new();
    private string _npuName = "Neural Processing Unit";
    private static readonly Regex LuidRx = new(@"luid_0x([0-9a-fA-F]+)_0x([0-9a-fA-F]+)", RegexOptions.Compiled);

    // disks
    private sealed class DiskCounters
    {
        public string Instance = "";
        public string Id = "";
        public string Model = "";
        public PerformanceCounter? Idle, Read, Write, Resp;
    }

    private List<DiskCounters> _disks = new();
    private readonly Dictionary<string, string> _diskModels = new();
    private int _diskTick;

    // network
    private readonly Dictionary<string, (long rx, long tx)> _netPrev = new();
    private readonly Dictionary<string, (long down, long up)> _netSession = new();
    private readonly Stopwatch _netClock = Stopwatch.StartNew();
    private double _netPrevSeconds;

    private WlanInfo? _wlan;
    private DateTime _wlanStamp = DateTime.MinValue;
    private int _wlanBusy;

    public SystemSampler()
    {
        ReadStaticInfo();
        ReadRegistryAdapters();
        ReadWmiNames();
        TryInitCpuCounters();
        RefreshDisks();
    }

    // ───────────────────────── static info ─────────────────────────
    private void ReadStaticInfo()
    {
        Info.LogicalCores = Environment.ProcessorCount;

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var name = key?.GetValue("ProcessorNameString") as string;
            if (!string.IsNullOrWhiteSpace(name)) Info.CpuName = Collapse(name);
        }
        catch { /* keep default */ }

        var mem = new MEMORYSTATUSEX();
        if (GlobalMemoryStatusEx(mem)) Info.RamTotalGb = mem.ullTotalPhys / GB;
    }

    private static string Collapse(string s) =>
        string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static long ToLong(object? v) => v switch
    {
        long l => l,
        int i => (uint)i,
        byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
        byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0),
        _ => 0,
    };

    /// <summary>Adapter list with LUIDs, as the Windows graphics stack (and Task Manager) knows it.</summary>
    private void ReadRegistryAdapters()
    {
        try
        {
            using var dx = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\DirectX");
            if (dx == null) return;
            foreach (var name in dx.GetSubKeyNames())
            {
                using var k = dx.OpenSubKey(name);
                var desc = k?.GetValue("Description") as string;
                var luidRaw = k?.GetValue("AdapterLuid");
                if (k == null || string.IsNullOrWhiteSpace(desc) || luidRaw == null) continue;

                int vendor = (int)ToLong(k.GetValue("VendorId"));
                if (vendor == 0x1414 || desc.Contains("Basic Render", StringComparison.OrdinalIgnoreCase)) continue;

                _regAdapters.Add(new GpuDev
                {
                    Luid = (ulong)ToLong(luidRaw),
                    Name = Collapse(desc),
                    Vendor = vendor,
                    DedicatedTotalGb = ToLong(k.GetValue("DedicatedVideoMemory")) / GB,
                    SharedTotalGb = ToLong(k.GetValue("SharedSystemMemory")) / GB,
                });
            }
        }
        catch { /* registry layout differs; fall back to counters only */ }
    }

    private void ReadWmiNames()
    {
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name FROM Win32_PnPEntity WHERE PNPClass='ComputeAccelerator'");
            foreach (ManagementObject o in s.Get())
            {
                var n = o["Name"] as string;
                if (!string.IsNullOrWhiteSpace(n)) { _npuName = Collapse(n); break; }
            }
        }
        catch { /* keep default */ }

        try
        {
            using var s = new ManagementObjectSearcher("SELECT Index, Model FROM Win32_DiskDrive");
            foreach (ManagementObject o in s.Get())
            {
                var idx = Convert.ToString(o["Index"], CultureInfo.InvariantCulture) ?? "";
                var model = o["Model"] as string;
                if (idx.Length > 0 && !string.IsNullOrWhiteSpace(model)) _diskModels[idx] = Collapse(model);
            }
        }
        catch { /* models are cosmetic */ }
    }

    // ───────────────────────── main entry ─────────────────────────
    public Snapshot Sample()
    {
        var s = new Snapshot();

        SampleCpu(s);
        SampleMemory(s);

        (s.CpuTempC, var nvidiaTemp) = _temps.Read();
        s.IsAdmin = _temps.IsAdmin;
        s.Sensors = _temps.Sensors;
        s.Cores = _temps.Cores;
        s.CpuPackageW = _temps.PackagePowerW;
        s.TjMaxC = _temps.TjMaxC;

        s.Gpus = SampleGpus(nvidiaTemp);
        Info.GraphicsSummary = string.Join("  ·  ", s.Gpus.Where(g => !g.IsNpu).Select(g => g.Name));

        s.Disks = SampleDisks();
        s.Nets = SampleNetwork(out long dDown, out long dUp);
        s.DeltaDownBytes = dDown;
        s.DeltaUpBytes = dUp;

        if (GetSystemPowerStatus(out var ps))
        {
            s.OnAc = ps.ACLineStatus == 1;
            s.BatteryPct = (ps.BatteryFlag == 128 || ps.BatteryLifePercent == 255) ? -1 : ps.BatteryLifePercent;
        }

        s.Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        return s;
    }

    // ───────────────────────── CPU ─────────────────────────
    private void TryInitCpuCounters()
    {
        try
        {
            _cpuUtil = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total", true);
            _cpuPerf = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total", true);
            _cpuFreq = new PerformanceCounter("Processor Information", "Processor Frequency", "_Total", true);
            _cpuUtil.NextValue(); _cpuPerf.NextValue(); _cpuFreq.NextValue();
        }
        catch
        {
            _cpuUtil = _cpuPerf = _cpuFreq = null;
        }
    }

    private void SampleCpu(Snapshot s)
    {
        double? util = null;
        try
        {
            if (_cpuUtil != null)
            {
                util = _cpuUtil.NextValue();
                if (_cpuFreq != null && _cpuPerf != null)
                    s.CpuSpeedGhz = _cpuFreq.NextValue() * _cpuPerf.NextValue() / 100.0 / 1000.0;
            }
        }
        catch { util = null; }

        // fallback if the counters are missing: plain kernel/user/idle time
        if (util is null)
        {
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                ulong i = idle.Value, k = kernel.Value, u = user.Value;
                if (_haveCpuPrev)
                {
                    ulong dTotal = (k - _prevKernel) + (u - _prevUser);
                    if (dTotal > 0) util = (1.0 - (double)(i - _prevIdle) / dTotal) * 100.0;
                }
                _prevIdle = i; _prevKernel = k; _prevUser = u;
                _haveCpuPrev = true;
            }
        }

        s.Cpu = Math.Clamp(util ?? 0, 0, 100);
    }

    // ───────────────────────── memory ─────────────────────────
    private void SampleMemory(Snapshot s)
    {
        var mem = new MEMORYSTATUSEX();
        if (GlobalMemoryStatusEx(mem))
        {
            double total = mem.ullTotalPhys / GB;
            double free = mem.ullAvailPhys / GB;
            s.RamTotalGb = total;
            s.RamUsedGb = total - free;
            s.RamPct = total > 0 ? (total - free) / total * 100.0 : 0;
        }

        var pi = new PERFORMANCE_INFORMATION();
        pi.cb = (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>();
        if (GetPerformanceInfo(ref pi, pi.cb))
        {
            double page = (double)(ulong)pi.PageSize;
            s.CommittedGb = (ulong)pi.CommitTotal * page / GB;
            s.CommitLimitGb = (ulong)pi.CommitLimit * page / GB;
            s.CachedGb = (ulong)pi.SystemCache * page / GB;
            s.Processes = (int)pi.ProcessCount;
            s.Threads = (int)pi.ThreadCount;
        }
    }

    // ───────────────────────── GPUs and NPU, each on its own ─────────────────────────
    private static bool TryLuid(string instance, out ulong luid)
    {
        luid = 0;
        var m = LuidRx.Match(instance);
        if (!m.Success) return false;
        try
        {
            luid = (Convert.ToUInt64(m.Groups[1].Value, 16) << 32) | Convert.ToUInt64(m.Groups[2].Value, 16);
            return true;
        }
        catch { return false; }
    }

    private List<GpuReading> SampleGpus(double? nvidiaTemp)
    {
        var util = new Dictionary<ulong, Dictionary<string, double>>();
        var seen = new HashSet<ulong>();
        var neural = new HashSet<ulong>();
        var dedicated = new Dictionary<ulong, double>();
        var shared = new Dictionary<ulong, double>();

        try
        {
            var data = new PerformanceCounterCategory("GPU Engine").ReadCategory();
            if (data.Contains("Utilization Percentage"))
            {
                var current = new Dictionary<string, CounterSample>();
                foreach (InstanceData inst in data["Utilization Percentage"].Values)
                {
                    if (!TryLuid(inst.InstanceName, out var luid)) continue;
                    seen.Add(luid);

                    int p = inst.InstanceName.IndexOf("engtype_", StringComparison.OrdinalIgnoreCase);
                    string type = p >= 0 ? inst.InstanceName[(p + 8)..] : "other";
                    if (type.StartsWith("Neural", StringComparison.OrdinalIgnoreCase)) neural.Add(luid);

                    current[inst.InstanceName] = inst.Sample;
                    if (!_gpuPrev.TryGetValue(inst.InstanceName, out var prev)) continue;

                    double v = CounterSample.Calculate(prev, inst.Sample);
                    if (!util.TryGetValue(luid, out var perType)) util[luid] = perType = new Dictionary<string, double>();
                    perType[type] = perType.GetValueOrDefault(type) + v;
                }
                _gpuPrev.Clear();
                foreach (var kv in current) _gpuPrev[kv.Key] = kv.Value;
            }
        }
        catch { /* GPU counters unavailable */ }

        try
        {
            var data = new PerformanceCounterCategory("GPU Adapter Memory").ReadCategory();
            if (data.Contains("Dedicated Usage"))
                foreach (InstanceData inst in data["Dedicated Usage"].Values)
                    if (TryLuid(inst.InstanceName, out var l)) { seen.Add(l); dedicated[l] = inst.RawValue; }
            if (data.Contains("Shared Usage"))
                foreach (InstanceData inst in data["Shared Usage"].Values)
                    if (TryLuid(inst.InstanceName, out var l)) { seen.Add(l); shared[l] = inst.RawValue; }
        }
        catch { /* ignore */ }

        var result = new List<GpuReading>();

        // graphics adapters: integrated (small dedicated memory) first, like Task Manager's GPU 0
        var gpus = _regAdapters
            .Where(a => seen.Contains(a.Luid) && !neural.Contains(a.Luid))
            .OrderBy(a => a.DedicatedTotalGb).ThenBy(a => a.Luid)
            .ToList();

        // adapters that the counters know but the registry list doesn't (unusual)
        var known = _regAdapters.Select(a => a.Luid).ToHashSet();
        // (only when the registry list is empty: otherwise the extras are Windows' software "Basic Render" adapter)
        var unknownGpus = _regAdapters.Count > 0
            ? new List<ulong>()
            : seen.Where(l => !known.Contains(l) && !neural.Contains(l) && util.ContainsKey(l)).OrderBy(l => l).ToList();

        int gi = 0;
        foreach (var a in gpus)
        {
            result.Add(Build(a.Luid, $"GPU {gi++}", a.Name, false, a, util, dedicated, shared,
                a.Vendor == 0x10DE ? nvidiaTemp : null));
        }
        foreach (var l in unknownGpus)
            result.Add(Build(l, $"GPU {gi++}", "Graphics adapter", false, null, util, dedicated, shared, null));

        int ni = 0;
        foreach (var l in neural.OrderBy(l => l))
        {
            var reg = _regAdapters.FirstOrDefault(a => a.Luid == l);
            result.Add(Build(l, $"NPU {ni++}", reg?.Name ?? _npuName, true, reg, util, dedicated, shared, null));
        }

        return result;
    }

    private static GpuReading Build(ulong luid, string id, string name, bool npu, GpuDev? reg,
        Dictionary<ulong, Dictionary<string, double>> util,
        Dictionary<ulong, double> dedicated, Dictionary<ulong, double> shared, double? temp)
    {
        double u = 0;
        string top = "";
        if (util.TryGetValue(luid, out var perType) && perType.Count > 0)
        {
            var best = perType.OrderByDescending(kv => kv.Value).First();
            u = Math.Clamp(best.Value, 0, 100);
            top = best.Key;
        }

        return new GpuReading
        {
            Key = luid.ToString("X"),
            Id = id,
            Name = name,
            IsNpu = npu,
            Util = u,
            TopEngine = top,
            DedicatedUsedGb = dedicated.GetValueOrDefault(luid) / GB,
            SharedUsedGb = shared.GetValueOrDefault(luid) / GB,
            DedicatedTotalGb = reg?.DedicatedTotalGb ?? 0,
            SharedTotalGb = reg?.SharedTotalGb ?? 0,
            TempC = temp,
        };
    }

    // ───────────────────────── disks (each physical disk) ─────────────────────────
    private void RefreshDisks()
    {
        try
        {
            var names = new PerformanceCounterCategory("PhysicalDisk").GetInstanceNames()
                .Where(n => !n.Equals("_Total", StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

            if (names.SequenceEqual(_disks.Select(d => d.Instance))) return;

            foreach (var d in _disks) { d.Idle?.Dispose(); d.Read?.Dispose(); d.Write?.Dispose(); d.Resp?.Dispose(); }

            var list = new List<DiskCounters>();
            foreach (var n in names)
            {
                try
                {
                    int sp = n.IndexOf(' ');
                    string idx = sp > 0 ? n[..sp] : n;
                    string letters = sp > 0 ? n[(sp + 1)..].Trim() : "";

                    var dc = new DiskCounters
                    {
                        Instance = n,
                        Id = letters.Length > 0 ? $"Disk {idx} ({letters})" : $"Disk {idx}",
                        Model = _diskModels.GetValueOrDefault(idx, ""),
                        Idle = new PerformanceCounter("PhysicalDisk", "% Idle Time", n, true),
                        Read = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", n, true),
                        Write = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", n, true),
                        Resp = new PerformanceCounter("PhysicalDisk", "Avg. Disk sec/Transfer", n, true),
                    };
                    dc.Idle.NextValue(); dc.Read.NextValue(); dc.Write.NextValue(); dc.Resp.NextValue();
                    list.Add(dc);
                }
                catch { /* skip a disk whose counters fail */ }
            }
            _disks = list;
        }
        catch { /* keep what we had */ }
    }

    private List<DiskReading> SampleDisks()
    {
        if (++_diskTick % 15 == 0) RefreshDisks();

        var list = new List<DiskReading>();
        foreach (var d in _disks)
        {
            try
            {
                double idle = d.Idle!.NextValue();
                list.Add(new DiskReading
                {
                    Key = d.Instance,
                    Id = d.Id,
                    Model = d.Model,
                    ActivePct = Math.Clamp(100.0 - idle, 0, 100),   // Task Manager's "Active time"
                    ReadBps = d.Read!.NextValue(),
                    WriteBps = d.Write!.NextValue(),
                    ResponseMs = d.Resp!.NextValue() * 1000.0,
                });
            }
            catch { /* disk went away; refreshed on the next cycle */ }
        }
        return list;
    }

    // ───────────────────────── network (each adapter) ─────────────────────────
    private static bool IsRealAdapter(NetworkInterface n)
    {
        if (n.OperationalStatus != OperationalStatus.Up) return false;
        if (n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) return false;
        string d = n.Description;
        string[] skip = { "Virtual", "VMware", "Hyper-V", "vEthernet", "Bluetooth", "TAP-", "Loopback", "Pseudo" };
        return !skip.Any(x => d.Contains(x, StringComparison.OrdinalIgnoreCase));
    }

    private List<NetReading> SampleNetwork(out long totalDown, out long totalUp)
    {
        double now = _netClock.Elapsed.TotalSeconds;
        double dt = now - _netPrevSeconds;
        _netPrevSeconds = now;
        totalDown = 0;
        totalUp = 0;

        var list = new List<NetReading>();
        var seen = new HashSet<string>();

        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (!IsRealAdapter(n)) continue;
                var st = n.GetIPStatistics();
                long rx = st.BytesReceived, tx = st.BytesSent;
                seen.Add(n.Id);

                long dRx = 0, dTx = 0;
                if (_netPrev.TryGetValue(n.Id, out var prev))
                {
                    dRx = Math.Max(0, rx - prev.rx);
                    dTx = Math.Max(0, tx - prev.tx);
                }
                _netPrev[n.Id] = (rx, tx);
                totalDown += dRx;
                totalUp += dTx;

                var sess = _netSession.GetValueOrDefault(n.Id);
                sess = (sess.down + dRx, sess.up + dTx);
                _netSession[n.Id] = sess;

                bool wifi = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                var r = new NetReading
                {
                    Key = n.Id,
                    Name = n.Name,
                    Description = n.Description,
                    IsWifi = wifi,
                    DownBps = dt > 0.05 ? dRx / dt : 0,
                    UpBps = dt > 0.05 ? dTx / dt : 0,
                    LinkMbps = n.Speed > 0 ? n.Speed / 1_000_000.0 : 0,
                    SessionDownBytes = sess.down,
                    SessionUpBytes = sess.up,
                };

                if (wifi)
                {
                    RefreshWlanAsync();
                    var w = _wlan;
                    if (w != null)
                    {
                        r.Ssid = w.Ssid;
                        r.SignalPct = w.Signal;
                        if (w.RateMbps > 0) r.LinkMbps = w.RateMbps;
                        r.Radio = w.Radio;
                    }
                }
                list.Add(r);
            }
        }
        catch { /* adapters changing; try next tick */ }

        foreach (var stale in _netPrev.Keys.Where(k => !seen.Contains(k)).ToList()) _netPrev.Remove(stale);

        // Ethernet first, Wi-Fi second, then anything else
        return list.OrderBy(r => r.IsWifi ? 1 : 0).ThenBy(r => r.Name).ToList();
    }

    // ───────────────────────── Wi-Fi details (netsh wlan) ─────────────────────────
    private sealed record WlanInfo(string Ssid, int Signal, double RateMbps, string Radio);

    private void RefreshWlanAsync()
    {
        if ((DateTime.UtcNow - _wlanStamp).TotalSeconds < 4) return;
        if (System.Threading.Interlocked.Exchange(ref _wlanBusy, 1) == 1) return;

        _ = Task.Run(() =>
        {
            try { _wlan = ReadWlan(); }
            catch { _wlan = null; }
            finally
            {
                _wlanStamp = DateTime.UtcNow;
                System.Threading.Volatile.Write(ref _wlanBusy, 0);
            }
        });
    }

    private static WlanInfo? ReadWlan()
    {
        var psi = new ProcessStartInfo("netsh", "wlan show interfaces")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var p = Process.Start(psi);
        if (p == null) return null;
        string text = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(3000)) { try { p.Kill(); } catch { } return null; }

        string ssid = "", radio = "", band = "";
        int signal = -1;
        double rate = 0;

        foreach (var raw in text.Split('\n'))
        {
            int c = raw.IndexOf(':');
            if (c <= 0) continue;
            string key = raw[..c].Trim();
            string val = raw[(c + 1)..].Trim();

            switch (key)
            {
                case "SSID": ssid = val; break;
                case "Signal": int.TryParse(val.TrimEnd('%', ' '), out signal); break;
                case "Receive rate (Mbps)":
                    double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out rate); break;
                case "Radio type": radio = val; break;
                case "Band": band = val; break;
            }
        }

        if (string.IsNullOrEmpty(ssid) && signal < 0) return null;
        string info = string.Join(" · ", new[] { radio, band }.Where(x => !string.IsNullOrEmpty(x)));
        return new WlanInfo(ssid, signal, rate, info);
    }

    public void Dispose()
    {
        _cpuUtil?.Dispose(); _cpuPerf?.Dispose(); _cpuFreq?.Dispose();
        foreach (var d in _disks) { d.Idle?.Dispose(); d.Read?.Dispose(); d.Write?.Dispose(); d.Resp?.Dispose(); }
        _temps.Dispose();
    }
}
