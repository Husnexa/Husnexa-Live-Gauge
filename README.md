<div align="center">

<img src="Assets/header-logo.png" alt="Husnexa Live Gauge logo" height="110">

# Husnexa Live Gauge

**A live Windows system monitor with a taskbar widget.**
CPU, memory, every disk, every network adapter, NPU and GPU 0 / GPU 1: each device on its own, in real time, with temperatures for the sensors your PC exposes.

[![Download](https://img.shields.io/github/v/release/Husnexa/Husnexa-Live-Gauge?label=download&color=06B6D4)](https://github.com/Husnexa/Husnexa-Live-Gauge/releases/latest)
![Platform](https://img.shields.io/badge/Windows-10%20%7C%2011%20(x64)-3B82F6)
![.NET](https://img.shields.io/badge/.NET-8%20WPF-8B5CF6)
[![License: MIT](https://img.shields.io/badge/license-MIT-34D399)](LICENSE)

<img src="docs/images/live-dark.png" alt="Husnexa Live Gauge, live tab in the dark theme" width="860">

<img src="docs/images/demo.gif" alt="Live Gauge demo" width="860">

</div>

## Download

1. Get **HusnexaLiveGauge.zip** from the [latest release](https://github.com/Husnexa/Husnexa-Live-Gauge/releases/latest) and extract the whole zip. No installer and no .NET needed.
2. Run `HusnexaLiveGauge.exe` from the extracted folder. When you turn on **Start with Windows**, the app copies itself to `C:\Program Files\Husnexa Live Gauge` (where ordinary programs cannot replace it) and starts from there. To update, run the new version and switch **Start with Windows** off and on again.
3. Click **Yes** on the Windows administrator prompt (needed for CPU temperature and per-app data usage).
4. For CPU, per-core and RAM temperatures, install the open-source PawnIO driver once:

   ```powershell
   winget install --id namazso.PawnIO --exact
   ```

If SmartScreen warns, choose **More info → Run anyway** (the app is not code-signed). Without PawnIO the app still runs; CPU temperature and per-core data show "n/a".

## What it does

### One card per device
CPU, memory, each disk, each GPU, the NPU and each network adapter get their own gauge, history graph and details. Nothing is averaged away. Dark and light themes.

<img src="docs/images/live-light.png" alt="Live tab in the light theme" width="720">

### A widget that fits where you want it
Show it in the **corner above the clock**, as a **full bar above the taskbar**, or **inside the taskbar** next to the clock. Five arrangements, six graph styles (neon, line, bar, upright bar, ring, numbers only), a style per widget, your own text colours, Kbps/Mbps or KB/s/MB/s. Hover a value to see the top 3 apps using that resource.

<img src="docs/images/widget-taskbar.png" alt="Widget, taskbar tiles" width="640">

**Taskbar widget, six graph styles** (Neon, Line, Bar, Upright bar, Ring, Numbers only). Pick a default style, or give each widget its own:

<img src="docs/images/widget-taskbar-styles.png" alt="Taskbar widget in six graph styles" width="640">
<br>
<img src="docs/images/widget-corner.png" alt="Widget, corner panel" width="170">

### Sensors, in the style of Core Temp
Per-core temperature, load, clock and VID, package power, TjMax distance and min/max since start, plus **the temperature sensors your PC exposes**: CPU, GPU, RAM modules, drives, motherboard, battery and thermal zones.

<img src="docs/images/sensors-cores.png" alt="Sensors tab, per-core table" width="720">
<img src="docs/images/sensors-all.png" alt="Sensors tab, all temperatures, logging and overheat protection" width="720">

### Internet usage history
Per day, week and month, and per app (per-app needs administrator).

<img src="docs/images/data-usage.png" alt="Data usage tab" width="480">

### Make it yours
Widget place and size, arrangement, graph styles, widget order and visibility, theme, units, colours, temperature alert.

<img src="docs/images/customize.png" alt="Customize tab" width="720">

### Also
- **Temperature beeps:** a soft tone from 50 °C, then at every further 5 °C (at most two beeps).
- **CSV logging:** every temperature, one file per day, optional. Files older than 90 days are removed.
- **Overheat protection:** optional Sleep / Hibernate / Shutdown when the CPU or GPU core stays at the limit for 30 s, after a 30 s countdown window with a Cancel button. Off by default.
- **Updates from inside the app:** when a new version is out, a small card appears above the clock by itself, and one click installs it (tray menu: **Check for updates**; automatic checks can be turned off there). The only thing it contacts is this GitHub repository.
- **Start with Windows:** starts at sign-in already running as administrator, from a protected copy in Program Files.

<img src="docs/images/update.png" alt="The update card that appears above the clock" width="360">

## Build from source

```powershell
dotnet build -c Release
# single file, needs .NET 8 on the target PC:
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
# release build, runs anywhere (the exe plus a few WPF DLLs next to it):
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o dist-full
```

The app manifest asks for administrator rights because CPU sensors and per-app network tracking need them.

## Command line

| Option | Effect |
|---|---|
| `--tray` | start hidden in the tray |
| `--install-autostart` / `--remove-autostart` | create / remove the sign-in task (needs administrator) |

Debug builds also have `--selftest <file>` (headless sampler check) and `--shot <prefix>` (render the windows to PNG files).

## Third-party components

Hardware sensors come from [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0), which uses the [PawnIO](https://github.com/namazso/PawnIO.Setup) driver. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Support

Questions, problems or ideas: email **[support@husnexa.pk](mailto:support@husnexa.pk)** or [open an issue](https://github.com/Husnexa/Husnexa-Live-Gauge/issues).

Website: **[husnexa.pk/apps/live-gauge](https://husnexa.pk/apps/live-gauge/)**

## Licence

[MIT](LICENSE) © M. Husnan (Husnexa). Third-party components keep their own licences (see above).

---

<div align="center">Crafted by <b>M. Husnan</b> · Husnexa</div>
