# Husnexa Live Gauge

A live Windows system monitor by **M. Husnan** (Husnexa). It shows CPU, memory, every disk, every network adapter, NPU and GPU 0 / GPU 1 separately and in real time, with temperatures for everything that has a sensor. A small always-on-top widget can sit above the clock, as a bar above the taskbar, or inside the taskbar.

Built with WPF on .NET 8 (Windows 10/11, x64).

## Features

- **Live tab:** one card per device with gauge, history graph, and details.
- **Widget:** three display modes (Corner, Full bar, In taskbar), five arrangements, six graph styles (neon, line, bar, upright bar, ring, numbers only), per-widget style, light/dark theme, custom text colours, Kbps/Mbps or KB/s/MB/s. Hover a bar to see the top 3 apps using that resource.
- **Data usage tab:** internet use per day / week / month and per app (per-app needs administrator).
- **Sensors tab:** Core-Temp-style per-core temperature, load, clock, VID, package power, min/max, plus every temperature on the PC (CPU, GPU, RAM modules, drives, motherboard, battery, thermal zones).
- **Temperature beeps:** soft alert from 50 °C, then every further 5 °C.
- **Logging and overheat protection:** optional daily CSV log; optional Sleep / Hibernate / Shutdown after a 30 s warning (off by default).
- **Start with Windows:** one-time permission, then it starts at sign-in already running as administrator.

## Build

```powershell
dotnet build -c Release
# single-file, needs .NET 8 on the target PC:
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
# single-file, runs anywhere:
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist-full
```

The app manifest asks for administrator rights (CPU sensors and per-app network tracking need them).

## CPU / RAM / drive temperatures

Hardware sensors are read through [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), which needs the open-source [PawnIO](https://github.com/namazso/PawnIO.Setup) driver for CPU and memory sensors. Install it once:

```powershell
winget install --id namazso.PawnIO --exact
```

Without it the app still runs; CPU temperature, per-core data and RAM-module temperatures show "n/a". GPU temperature (NVIDIA) works without it.

## Command line

| Option | Effect |
|---|---|
| `--tray` | start hidden in the tray |
| `--install-autostart` / `--remove-autostart` | create / remove the sign-in task (needs administrator) |
| `--selftest <file>` | headless sampler check |
| `--shot <prefix>` | render the app's windows to PNG files |

## Third-party components

See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Licence

No licence has been chosen yet. Until one is added, all rights are reserved by the author.
