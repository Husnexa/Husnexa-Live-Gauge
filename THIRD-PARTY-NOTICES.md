# Third-party notices

Husnexa Live Gauge uses these components. The release download includes them.

| Component | Licence | Used for |
|---|---|---|
| [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 0.9.6 | MPL-2.0 | CPU, memory, drive, motherboard and battery sensors |
| [Microsoft.Diagnostics.Tracing.TraceEvent](https://github.com/microsoft/perfview) 4.0.2 | MIT | per-app network usage (ETW) |
| System.Diagnostics.PerformanceCounter 8.0.0 | MIT | Windows performance counters |
| [DiskInfoToolkit](https://www.nuget.org/packages/DiskInfoToolkit) 1.1.2 | MPL-2.0 | drive information (used by LibreHardwareMonitor) |
| [RAMSPDToolkit-NDD](https://www.nuget.org/packages/RAMSPDToolkit-NDD) 1.4.2 | MPL-2.0 | RAM module sensors (used by LibreHardwareMonitor) |
| [BlackSharp.Core](https://www.nuget.org/packages/BlackSharp.Core) 1.0.7 | MPL-2.0 | helper library (used by the two above) |
| [HidSharp](https://www.nuget.org/packages/HidSharp) 2.6.4 | Apache-2.0 | USB device access (used by LibreHardwareMonitor) |
| [Mono.Posix.NETStandard](https://www.nuget.org/packages/Mono.Posix.NETStandard) 1.0.0 | MIT | platform helper (used by LibreHardwareMonitor) |
| [.NET 8 runtime, WPF and Windows Forms](https://github.com/dotnet) and Microsoft `System.*` / `Microsoft.*` packages | MIT | runtime |

Licence texts: MIT https://opensource.org/license/mit · MPL-2.0 https://www.mozilla.org/MPL/2.0/ · Apache-2.0 https://www.apache.org/licenses/LICENSE-2.0

Optional runtime dependency (installed by the user, not bundled): [PawnIO](https://github.com/namazso/PawnIO.Setup), the driver LibreHardwareMonitor uses for CPU and memory sensors. See its own repository for its licence.

The application code in this repository is by M. Husnan / Husnexa and is released under the MIT licence (see LICENSE). The Husnexa name, logos and artwork in `Assets/` are the author's branding.
