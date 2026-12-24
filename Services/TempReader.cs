using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Security.Principal;
using LibreHardwareMonitor.Hardware;

namespace HusnexaLiveGauge.Services;

/// <summary>
/// CPU and GPU temperatures.
///  • GPU: NVIDIA's NVML (ships with the driver, no admin needed); falls back to LibreHardwareMonitor for AMD/Intel.
///  • CPU: LibreHardwareMonitor – Windows only allows this for an elevated process.
/// Every read is best-effort: when a sensor is unavailable the value is simply null.
/// </summary>
public sealed class TempReader : IDisposable
{
    // ───────────────────────── NVML ─────────────────────────
    private const string Nvml = "nvml.dll";

    [DllImport(Nvml, EntryPoint = "nvmlInit_v2")]
    private static extern int NvmlInit();

    [DllImport(Nvml, EntryPoint = "nvmlShutdown")]
    private static extern int NvmlShutdown();

    [DllImport(Nvml, EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
    private static extern int NvmlGetHandle(uint index, out IntPtr device);

    [DllImport(Nvml, EntryPoint = "nvmlDeviceGetTemperature")]
    private static extern int NvmlGetTemperature(IntPtr device, int sensorType, out uint temp);

    private bool _nvmlOk;
    private IntPtr _nvmlDevice;

    // ───────────────────────── LibreHardwareMonitor ─────────────────────────
    private Computer? _pc;
    private bool _lhmTried;

    public bool IsAdmin { get; }
    public bool CpuTempAvailable { get; private set; }

    public TempReader()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            IsAdmin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { IsAdmin = false; }

        try
        {
            if (NvmlInit() == 0 && NvmlGetHandle(0, out _nvmlDevice) == 0) _nvmlOk = true;
        }
        catch { _nvmlOk = false; }
    }

    private void EnsureLhm()
    {
        if (_lhmTried) return;
        _lhmTried = true;
        try
        {
            _pc = new Computer
            {
                IsCpuEnabled = true, IsGpuEnabled = !_nvmlOk,
                IsMemoryEnabled = true, IsStorageEnabled = true, IsMotherboardEnabled = true, IsBatteryEnabled = true,
            };
            _pc.Open();
        }
        catch
        {
            _pc = null;
        }
    }

    // ───────────────────────── details for the Sensors tab ─────────────────────────
    public List<SensorReading> Sensors { get; private set; } = new();
    public List<CoreReading> Cores { get; private set; } = new();
    public double? PackagePowerW { get; private set; }
    public double? TjMaxC { get; private set; }

    private int _tick;
    private readonly HashSet<string> _failed = new();
    public bool UsesNvml => _nvmlOk;
    private List<(string name, PerformanceCounter c)>? _zones;

    private static readonly Regex CoreRx = new(@"((?:P-|E-|L-)?Core\s*#\s*\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string Group(HardwareType t) => t switch
    {
        HardwareType.Cpu => "CPU",
        HardwareType.Memory => "Memory",
        HardwareType.Storage => "Storage",
        HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController => "Motherboard",
        HardwareType.Battery => "Battery",
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => "GPU",
        _ => "Other",
    };

    private void CollectDetails()
    {
        var sensors = new List<SensorReading>();
        var cores = new SortedDictionary<int, CoreReading>();
        double? power = null;
        var dists = new List<(double temp, double dist)>();

        if (_pc != null)
        {
            // CPU is refreshed every second; the slower hardware (storage, board, memory, battery) every 4th second
            bool slow = _tick % 4 == 0;
            foreach (var hw in _pc.Hardware)
                if (hw.HardwareType == HardwareType.Cpu || slow)
                {
                    // one broken device must not leave every other reading frozen
                    try { UpdateRecursive(hw); _failed.Remove(hw.Identifier.ToString()); }
                    catch (Exception ex) { _failed.Add(hw.Identifier.ToString()); Safe.Log("sensor " + hw.Name, ex); }
                }

            foreach (var hw in _pc.Hardware.Where(h => !_failed.Contains(h.Identifier.ToString())).SelectMany(Flatten))
            {
                string grp = Group(hw.HardwareType);
                foreach (var s in hw.Sensors)
                {
                    if (s.Value is not float fv || float.IsNaN(fv)) continue;
                    double v = fv;

                    if (s.SensorType == SensorType.Temperature && v > -20 && v < 150)
                    {
                        if (s.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase)) continue;   // handled with the cores
                        // drives and memory also report their own alarm thresholds ("Warning", "Critical", "High limit"…): not live temperatures
                        if (hw.HardwareType != HardwareType.Cpu && (v <= 0 || System.Text.RegularExpressions.Regex.IsMatch(s.Name,
                                @"Limit|Resolution|Warning|Critical|Threshold|Throttl", System.Text.RegularExpressions.RegexOptions.IgnoreCase))) continue;
                        sensors.Add(new SensorReading { Group = grp, Device = hw.Name, Name = s.Name, Value = v, Uid = s.Identifier.ToString() });
                    }

                    if (hw.HardwareType != HardwareType.Cpu) continue;

                    if (s.SensorType == SensorType.Power && s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase)) power = v;

                    var m = CoreRx.Match(s.Name);
                    if (!m.Success) continue;
                    int idx = int.Parse(Regex.Match(m.Value, @"\d+").Value);
                    string label = Regex.Replace(m.Value, @"\s+", " ");
                    if (!cores.TryGetValue(idx, out var core)) cores[idx] = core = new CoreReading { Name = label };

                    bool thread = s.Name.Contains("Thread", StringComparison.OrdinalIgnoreCase);
                    switch (s.SensorType)
                    {
                        case SensorType.Temperature when s.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase): core.DistToTjMax = v; break;
                        case SensorType.Temperature when v > 0 && v < 150: core.TempC = v; break;
                        case SensorType.Load when !thread: core.LoadPct = v; break;
                        case SensorType.Clock when !thread: core.ClockMHz = v; break;
                        case SensorType.Voltage: core.VidV = v; break;
                    }
                }
            }
        }

        foreach (var c in cores.Values)
            if (c.TempC is { } t && c.DistToTjMax is { } d) dists.Add((t, d));
        TjMaxC = dists.Count > 0 ? Math.Round(dists.Average(x => x.temp + x.dist)) : null;
        PackagePowerW = power;
        Cores = cores.Values.ToList();

        // Windows' own thermal zones (laptops: no admin needed)
        try
        {
            if (_zones == null)
            {
                _zones = new();
                if (PerformanceCounterCategory.Exists("Thermal Zone Information"))
                    foreach (var inst in new PerformanceCounterCategory("Thermal Zone Information").GetInstanceNames())
                        _zones.Add((inst.TrimStart('\\').Replace("_TZ.", ""), new PerformanceCounter("Thermal Zone Information", "Temperature", inst, true)));
            }
            foreach (var (name, c) in _zones)
            {
                double kelvin = c.NextValue();
                double cel = kelvin - 273.15;
                if (cel > 0 && cel < 150) sensors.Add(new SensorReading { Group = "Thermal zone", Device = "Windows", Name = name, Value = cel });
            }
        }
        catch { /* not available on this PC */ }

        Sensors = sensors;
    }

    public (double? cpu, double? gpu) Read()
    {
        double? gpu = null;
        if (_nvmlOk)
        {
            try
            {
                if (NvmlGetTemperature(_nvmlDevice, 0, out uint t) == 0) gpu = t;
            }
            catch { /* ignore */ }
        }

        double? cpu = null;
        try
        {
            EnsureLhm();
            if (_pc != null)
            {
                _tick++;
                CollectDetails();

                var temps = _pc.Hardware
                    .Where(h => !_failed.Contains(h.Identifier.ToString()))
                    .SelectMany(Flatten)
                    .SelectMany(h => h.Sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue)
                        .Select(s => (hw: h, s)))
                    .ToList();

                var cpuTemps = temps.Where(x => x.hw.HardwareType == HardwareType.Cpu && !x.s.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase)).ToList();
                if (cpuTemps.Count > 0)
                {
                    var pkg = cpuTemps.FirstOrDefault(x =>
                        x.s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                        x.s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
                        x.s.Name.Contains("Tdie", StringComparison.OrdinalIgnoreCase));
                    cpu = pkg.s != null ? pkg.s.Value : cpuTemps.Max(x => x.s.Value!.Value);
                }

                if (gpu == null)
                {
                    var g = temps.Where(x => x.hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel).ToList();
                    // the core temperature; hot-spot sensors run far hotter and are only a last resort
                    var core = g.Where(x => x.s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase)).ToList();
                    var use = core.Count > 0 ? core : g;
                    if (use.Count > 0) gpu = use.Max(x => x.s.Value!.Value);
                }
            }
        }
        catch (Exception ex)
        {
            // never keep showing (or acting on) old values
            Safe.Log("sensors", ex);
            Sensors = new(); Cores = new(); PackagePowerW = null; TjMaxC = null; cpu = null;
        }

        // sanity: ignore nonsense readings
        if (cpu is <= 0 or > 125) cpu = null;
        if (gpu is <= 0 or > 125) gpu = null;

        CpuTempAvailable = cpu != null;
        return (cpu, gpu);
    }
    private static void UpdateRecursive(IHardware hw)
    {
        hw.Update();
        foreach (var sub in hw.SubHardware) UpdateRecursive(sub);
    }

    private static System.Collections.Generic.IEnumerable<IHardware> Flatten(IHardware hw)
    {
        yield return hw;
        foreach (var sub in hw.SubHardware)
            foreach (var x in Flatten(sub)) yield return x;
    }

    public void Dispose()
    {
        try { _pc?.Close(); } catch { }
        if (_nvmlOk)
        {
            try { NvmlShutdown(); } catch { }
        }
    }
}
