# Third-party notices

Husnexa Live Gauge uses these packages (restored by NuGet, not included in this repository):

| Component | Licence | Used for |
|---|---|---|
| [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 0.9.6 | MPL-2.0 | CPU, memory, drive, motherboard and battery sensors |
| [Microsoft.Diagnostics.Tracing.TraceEvent](https://github.com/microsoft/perfview) 4.0.2 | MIT | per-app network usage (ETW) |
| System.Diagnostics.PerformanceCounter 8.0.0 | MIT | Windows performance counters |

Optional runtime dependency (installed by the user, not bundled): [PawnIO](https://github.com/namazso/PawnIO.Setup), the driver LibreHardwareMonitor uses for CPU and memory sensors. See its own repository for its licence.

The application code in this repository is by M. Husnan / Husnexa and is released under the MIT licence (see LICENSE). The Husnexa name, HX logo and artwork in `Assets/` are the author's branding.
