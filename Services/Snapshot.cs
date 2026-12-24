using System;
using System.Collections.Generic;
using System.Linq;

namespace HusnexaLiveGauge.Services;

/// <summary>One graphics adapter (GPU 0, GPU 1 …) or neural processor (NPU 0) – each measured on its own.</summary>
public sealed class GpuReading
{
    public string Key { get; set; } = "";
    public string Id { get; set; } = "GPU 0";
    public string Name { get; set; } = "";
    public bool IsNpu { get; set; }

    /// <summary>Busiest engine of this adapter, 0-100 (what Task Manager shows as the headline %).</summary>
    public double Util { get; set; }
    public string TopEngine { get; set; } = "";

    public double DedicatedUsedGb { get; set; }
    public double DedicatedTotalGb { get; set; }
    public double SharedUsedGb { get; set; }
    public double SharedTotalGb { get; set; }

    public double? TempC { get; set; }
}

public sealed class DiskReading
{
    public string Key { get; set; } = "";
    public string Id { get; set; } = "Disk 0";
    public string Model { get; set; } = "";
    public double ActivePct { get; set; }
    public double ReadBps { get; set; }
    public double WriteBps { get; set; }
    public double ResponseMs { get; set; }
}

public sealed class NetReading
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsWifi { get; set; }
    public double DownBps { get; set; }
    public double UpBps { get; set; }
    public double LinkMbps { get; set; }
    public string Ssid { get; set; } = "";
    public int SignalPct { get; set; } = -1;
    public string Radio { get; set; } = "";
    public long SessionDownBytes { get; set; }
    public long SessionUpBytes { get; set; }
}

/// <summary>One point-in-time reading of every sensor shown by Live Gauge.</summary>
/// <summary>One temperature sensor. Group = CPU, Memory, Storage, Motherboard, Battery, Thermal zone…</summary>
public sealed class SensorReading
{
    public string Group { get; set; } = "";
    public string Device { get; set; } = "";
    public string Name { get; set; } = "";
    public double Value { get; set; }
    public string Uid { get; set; } = "";      // tells apart two identical devices
    public string Key => Group + "|" + Device + "|" + Name + "|" + Uid;
}

public sealed class CoreReading
{
    public string Name { get; set; } = "";
    public double? TempC { get; set; }
    public double? DistToTjMax { get; set; }
    public double? LoadPct { get; set; }
    public double? ClockMHz { get; set; }
    public double? VidV { get; set; }
}

public sealed class Snapshot
{
    public double Cpu { get; set; }
    public double CpuSpeedGhz { get; set; }
    public int Processes { get; set; }
    public int Threads { get; set; }

    public double RamPct { get; set; }
    public double RamUsedGb { get; set; }
    public double RamTotalGb { get; set; }
    public double CommittedGb { get; set; }
    public double CommitLimitGb { get; set; }
    public double CachedGb { get; set; }

    public List<GpuReading> Gpus { get; set; } = new();
    public List<DiskReading> Disks { get; set; } = new();
    public List<NetReading> Nets { get; set; } = new();

    /// <summary>Bytes moved by all real adapters during this sampling interval (feeds the usage history).</summary>
    public long DeltaDownBytes { get; set; }
    public long DeltaUpBytes { get; set; }

    /// <summary>Every temperature sensor found (CPU package/cores, memory, storage, board, battery, thermal zones…). GPUs are in <see cref="Gpus"/>.</summary>
    public List<SensorReading> Sensors { get; set; } = new();

    /// <summary>Per-core details (temperature, load, clock, VID) as Core Temp shows them – needs administrator mode.</summary>
    public List<CoreReading> Cores { get; set; } = new();
    public double? CpuPackageW { get; set; }
    public double? TjMaxC { get; set; }

    /// <summary>Temperatures in °C, or null when the sensor can't be read.</summary>
    public double? CpuTempC { get; set; }
    public bool IsAdmin { get; set; }

    public int BatteryPct { get; set; } = -1;
    public bool OnAc { get; set; } = true;
    public TimeSpan Uptime { get; set; }

    // convenience totals for the slim bottom bar
    public double TotalDownBps => Nets.Sum(n => n.DownBps);
    public double TotalUpBps => Nets.Sum(n => n.UpBps);
    public double MaxDiskPct => Disks.Count == 0 ? 0 : Disks.Max(d => d.ActivePct);
}

/// <summary>Static facts about the machine, read once.</summary>
public sealed class HardwareInfo
{
    public string CpuName { get; set; } = "CPU";
    public int LogicalCores { get; set; }
    public double RamTotalGb { get; set; }
    public string GraphicsSummary { get; set; } = "";
}
