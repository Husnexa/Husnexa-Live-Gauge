using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using HusnexaLiveGauge.Services;

namespace HusnexaLiveGauge;

public partial class App : System.Windows.Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private System.Windows.Forms.NotifyIcon? _tray;
    private System.Windows.Forms.ToolStripMenuItem? _widgetItem;
    private System.Windows.Forms.ToolStripMenuItem[] _modeItems = Array.Empty<System.Windows.Forms.ToolStripMenuItem>();
    private readonly CancellationTokenSource _cts = new();
    private int _saveTick;
    private readonly object _sampleLock = new(), _saveLock = new();
    private readonly TempAlerter _alerter = new();
    public SensorLog Sensors { get; } = new();

    private MainWindow? _main;
    private LiveWindow? _live;

    public SystemSampler Sampler { get; private set; } = null!;
    public Snapshot? Latest { get; private set; }
    public bool IsExiting { get; private set; }

    public AppSettings Settings { get; private set; } = new();
    public UsageStore Usage { get; } = new();
    public AppUsageTracker AppUsage { get; } = new();

    public event Action<Snapshot>? SnapshotReady;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

#if DEBUG
        // headless check:  HusnexaLiveGauge.exe --selftest <output.txt>
        if (e.Args.Length >= 2 && e.Args[0] == "--selftest")
        {
            _ = RunSelfTestAsync(e.Args[1]);
            return;
        }
#endif
        Safe.HardenDllSearch();
        HookErrors();

        // one-shot helpers for installers (need administrator): create / remove the start-up task
        if (e.Args.Length >= 1 && e.Args[0] is "--install-autostart" or "--remove-autostart")
        {
            int code = 0;
            if (e.Args[0] == "--remove-autostart") AutoStart.Disable();
            else if (!AutoStart.Enable(out _)) code = 1;
            Shutdown(code);
            return;
        }

#if DEBUG
        // preview render:  HusnexaLiveGauge.exe --shot <path-prefix>  (renders the app's own windows to PNG, then exits)
        string? shotPrefix = e.Args.Length >= 2 && e.Args[0] == "--shot" ? e.Args[1] : null;
#else
        string? shotPrefix = null;
#endif
        bool startHidden = e.Args.Contains("--tray");
        // a restarting instance (e.g. "run as admin") waits a few seconds for the old one to let go
        _mutex = new Mutex(false, shotPrefix == null ? "Husnexa.LiveGauge.SingleInstance" : "Husnexa.LiveGauge.Shot");
        bool first;
        try { first = _mutex.WaitOne(shotPrefix == null ? 4000 : 0); }
        catch (AbandonedMutexException) { first = true; }
        _ownsMutex = first;
        if (!first)
        {
            // already running: ask that copy to show its window
            if (!startHidden && EventWaitHandle.TryOpenExisting(ShowSignal, out var signal)) using (signal) signal.Set();
            Shutdown();
            return;
        }
        if (shotPrefix == null) ListenForShow();

        Settings = AppSettings.Load();
        ApplyTheme();
        Fmt.UseBytes = Settings.SpeedUnit == "Bytes";
        Usage.Load();
        AppUsage.Load();

        Sampler = new SystemSampler();
        bool isAdmin;
        try { isAdmin = new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); }
        catch { isAdmin = false; }
        AppUsage.Start(isAdmin);

        _main = new MainWindow();
        if (!startHidden || shotPrefix != null) _main.Show();

        if (Settings.WidgetVisible || shotPrefix != null) ApplyLive();

        if (shotPrefix == null) BuildTray();
        _ = SampleLoopAsync(_cts.Token);
        if (shotPrefix == null) { WatchTaskbar(); _ = CheckAutoStartAsync(); _ = UpdateLoopAsync(_cts.Token); }

#if DEBUG
        if (shotPrefix != null) _ = RunShotAsync(shotPrefix);
#endif
    }

#if DEBUG
    // ───────────────────────── preview rendering ─────────────────────────
    private async Task RunShotAsync(string prefix)
    {
        LiveWindow.NoEmbed = true;
        try
        {
            await Task.Delay(6000);
            RenderToPng(_main!.Content as FrameworkElement, prefix + "-main.png");

            _main.SelectTab(1);
            await Task.Delay(1200);
            RenderToPng(_main.Content as FrameworkElement, prefix + "-usage.png");

            _main.SelectTab(2);
            await Task.Delay(800);
            RenderToPng(_main.Content as FrameworkElement, prefix + "-custom.png");

            _main.SelectTab(3);
            await Task.Delay(2500);
            RenderToPng(_main.Content as FrameworkElement, prefix + "-sensors.png");
            if (_main.SensorsPage.Content is System.Windows.Controls.ScrollViewer sv)
            {
                sv.ScrollToEnd();
                await Task.Delay(800);
                RenderToPng(_main.Content as FrameworkElement, prefix + "-sensors2.png");
            }

            foreach (var mode in new[] { AppSettings.ModeCorner, AppSettings.ModeBar, AppSettings.ModeTaskbar })
            {
                Settings.Mode = mode;
                ApplyLive();
                await Task.Delay(1800);
                RenderToPng(_live?.Content as FrameworkElement, $"{prefix}-{mode.ToLowerInvariant()}.png");
            }

            // every graph look, in the corner panel and in the taskbar tiles
            foreach (var style in AppSettings.Styles)
            {
                Settings.GraphStyle = style;
                foreach (var mode in new[] { AppSettings.ModeCorner, AppSettings.ModeTaskbar })
                {
                    Settings.Mode = mode;
                    ApplyLive();
                    await Task.Delay(1500);
                    RenderToPng(_live?.Content as FrameworkElement, $"{prefix}-s-{style}-{mode}.png");
                }
            }

            // light theme
            Settings.Theme = "Light";
            Settings.GraphStyle = "Neon";
            ApplyTheme();
            foreach (var mode in new[] { AppSettings.ModeCorner, AppSettings.ModeTaskbar })
            {
                Settings.Mode = mode;
                ApplyLive();
                await Task.Delay(1500);
                RenderToPng(_live?.Content as FrameworkElement, $"{prefix}-light-{mode}.png");
            }
            _main.SelectTab(0);
            await Task.Delay(1200);
            var bb = (System.Windows.Media.SolidColorBrush)FindResource("BgBrush");
            var rootBg = (_main.Content as System.Windows.Controls.Panel)?.Background as System.Windows.Media.SolidColorBrush;
            File.WriteAllText(prefix + "-debug.txt", $"BgBrush={bb.Color} frozen={bb.IsFrozen} sameAsRoot={ReferenceEquals(bb, rootBg)} root={rootBg?.Color} Text={Resources.MergedDictionaries[0]["Text"]} TextBrush={((System.Windows.Media.SolidColorBrush)FindResource("TextBrush")).Color} Bg3={((System.Windows.Media.SolidColorBrush)FindResource("Bg3Brush")).Color} Bg2brush={((System.Windows.Media.SolidColorBrush)FindResource("Bg2Brush")).Color}");
            RenderToPng(_main.Content as FrameworkElement, prefix + "-light-main.png");
            _main.SelectTab(2);
            await Task.Delay(800);
            RenderToPng(_main.Content as FrameworkElement, prefix + "-light-custom.png");
            _main.SelectTab(1);
            await Task.Delay(800);
            RenderToPng(_main.Content as FrameworkElement, prefix + "-light-usage.png");
        }
        catch { /* preview only */ }
        finally { ExitApp(); }
    }

    private static void RenderToPng(FrameworkElement? el, string path)
    {
        if (el == null || el.ActualWidth < 1) return;
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)el.ActualWidth, (int)el.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        rtb.Render(el);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

#endif

    // ───────────────────────── sampling loop ─────────────────────────
    private async Task SampleLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            // warm-up: the first reading has nothing to compare with (always 0), so skip it
            await SampleAsync(ct);
            while (await timer.WaitForNextTickAsync(ct))
            {
                var snap = await SampleAsync(ct);
                if (snap == null) continue;
                Latest = snap;

                Try("alert", () => _alerter.Check(snap, Settings, msg => _tray?.ShowBalloonTip(4000, "Temperature alert", msg, System.Windows.Forms.ToolTipIcon.Warning)));
                Try("protection", () =>
                {
                    Sensors.Update(snap, Settings, msg => _tray?.ShowBalloonTip(6000, "Overheat protection", msg, System.Windows.Forms.ToolTipIcon.Error));
                    ShowGuard();
                });
                Try("usage", () =>
                {
                    Usage.Add(snap.DeltaDownBytes, snap.DeltaUpBytes);
                    AppUsage.Tick();
                    if (++_saveTick >= 30)
                    {
                        _saveTick = 0;
                        _ = Task.Run(SaveHistory);
                    }
                });
                Try("widget", CheckWidget);

                // each screen on its own, so one broken view cannot freeze the others
                if (SnapshotReady is { } handlers)
                    foreach (Action<Snapshot> h in handlers.GetInvocationList())
                        Try("view", () => h(snap));
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task<Snapshot?> SampleAsync(CancellationToken ct)
    {
        try { return await Task.Run(() => { lock (_sampleLock) return IsExiting ? null : Sampler.Sample(); }, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Safe.Log("sample", ex); return null; }
    }

    private static void Try(string what, Action action)
    {
        try { action(); }
        catch (Exception ex) { Safe.Log(what, ex); }
    }

    private void SaveHistory()
    {
        lock (_saveLock) { Usage.Save(); AppUsage.Save(); }
    }

    private void HookErrors()
    {
        DispatcherUnhandledException += (_, a) => { Safe.Log("window", a.Exception); a.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, a) => { Safe.Log("task", a.Exception); a.SetObserved(); };
        SessionEnding += (_, _) => Try("save", () => { SaveHistory(); AppUsage.Dispose(); });
    }

    // ───────────────────────── overheat countdown window ─────────────────────────
    private GuardWindow? _guard;

    private void ShowGuard()
    {
        if (Sensors.PendingAction.Length == 0)
        {
            _guard?.Dismiss();
            _guard = null;
            return;
        }
        if (_guard == null)
        {
            _guard = new GuardWindow(() => { Sensors.CancelByUser(); _guard = null; });
            _guard.Show();
            System.Media.SystemSounds.Exclamation.Play();
        }
        _guard.Update(Sensors.PendingAction, Sensors.SecondsLeft);
    }

    // ───────────────────────── opening the app a second time ─────────────────────────
    private const string ShowSignal = "Husnexa.LiveGauge.Show";
    private EventWaitHandle? _showSignal;

    private void ListenForShow()
    {
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignal);
        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.BeginInvoke(() => ShowMain()), null, -1, false);
    }

    // ───────────────────────── Explorer restarts ─────────────────────────
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, IntPtr info);

    private void WatchTaskbar()
    {
        if (_main == null) return;
        var handle = new System.Windows.Interop.WindowInteropHelper(_main).EnsureHandle();
        uint created = RegisterWindowMessage("TaskbarCreated");
        ChangeWindowMessageFilterEx(handle, created, 1 /* allow from the non-admin Explorer */, IntPtr.Zero);
        System.Windows.Interop.HwndSource.FromHwnd(handle)?.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if ((uint)msg == created) Dispatcher.BeginInvoke(() => ApplyLive());
            return IntPtr.Zero;
        });
    }

    /// <summary>Brings the widget back if the taskbar it lived in has gone.</summary>
    private void CheckWidget()
    {
        if (_live is { IsLost: true } && TaskbarHost.TaskbarExists()) ApplyLive();
    }
#if DEBUG
    private async Task RunSelfTestAsync(string outputPath)
    {
        try
        {
            using var sampler = new SystemSampler();
            sampler.Sample();
            await Task.Delay(1200);
            sampler.Sample();
            await Task.Delay(1200);
            var s = await Task.Run(() => sampler.Sample());

            var info = sampler.Info;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"CPU        : {s.Cpu:0.0}%  {s.CpuSpeedGhz:0.00} GHz  {s.Processes} proc / {s.Threads} threads  temp={(s.CpuTempC is null ? "n/a" : s.CpuTempC.Value.ToString("0") + "C")}  admin={s.IsAdmin}  [{info.CpuName}]");
            sb.AppendLine($"Memory     : {s.RamPct:0.0}%  {s.RamUsedGb:0.0}/{s.RamTotalGb:0.0} GB  committed {s.CommittedGb:0.0}/{s.CommitLimitGb:0.0}  cached {s.CachedGb:0.0}");
            foreach (var d in s.Disks)
                sb.AppendLine($"{d.Id,-10} : active {d.ActivePct:0.0}%  R {Fmt.ByteRate(d.ReadBps)}  W {Fmt.ByteRate(d.WriteBps)}  resp {d.ResponseMs:0.0} ms  [{d.Model}]");
            foreach (var g in s.Gpus)
                sb.AppendLine($"{g.Id,-10} : {g.Util:0.0}% ({g.TopEngine})  ded {g.DedicatedUsedGb:0.00}/{g.DedicatedTotalGb:0.00} GB  shared {g.SharedUsedGb:0.00}/{g.SharedTotalGb:0.0} GB  temp={(g.TempC is null ? "n/a" : g.TempC.Value.ToString("0") + "C")}  [{g.Name}]");
            foreach (var n in s.Nets)
                sb.AppendLine($"{n.Name,-10} : wifi={n.IsWifi}  down {Fmt.SpeedShort(n.DownBps)}  up {Fmt.SpeedShort(n.UpBps)}  link {n.LinkMbps:0} Mbps  ssid={n.Ssid} signal={n.SignalPct}  [{n.Description}]");
            sb.AppendLine($"Battery    : {s.BatteryPct}% ac={s.OnAc}   Uptime {Fmt.Uptime(s.Uptime)}");

            // top-3 apps (what the widget tooltips show)
            var kinds = new List<string> { "ram", "cpu", "disk" };
            kinds.AddRange(s.Gpus.Select(g => (g.IsNpu ? "npu:" : "gpu:") + g.Key));
            foreach (var k in kinds)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var rows = await TopApps.QueryAsync(k, this);
                sb.AppendLine($"TOP {k,-18}: {(rows.Count == 0 ? "(none)" : string.Join(" | ", rows.Select(r => r.Name + " " + r.Value)))}   [{sw.ElapsedMilliseconds} ms]");
            }
            File.WriteAllText(outputPath, sb.ToString());
        }
        catch (Exception ex)
        {
            File.WriteAllText(outputPath, "SELFTEST FAILED: " + ex);
        }
        finally
        {
            Shutdown();
        }
    }

#endif

    // ───────────────────────── windows ─────────────────────────
    public void ShowMain(int tab = -1)
    {
        if (_main == null) return;
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        if (tab >= 0) _main.SelectTab(tab);
        _main.Activate();
    }

    /// <summary>(Re)creates the widget window from the current settings. Called after any change.</summary>
    public void ApplyLive()
    {
        if (IsExiting) return;

        if (_live != null)
        {
            var old = _live;
            _live = null;
            Try("widget", old.Close);
        }

        if (!Settings.WidgetVisible && !IsShotRun)
        {
            RefreshTrayChecks();
            return;
        }

        _live = new LiveWindow(Settings);
        _live.Show();
        _live.Reposition();
        RefreshTrayChecks();
    }

    private bool IsShotRun => LiveWindow.NoEmbed;

    // ───────────────────────── theme ─────────────────────────
    /// <summary>Applies the Dark or Light look to every window (colours are swapped in place, nothing is rebuilt).</summary>
    public void ApplyTheme()
    {
        bool light = Settings.Theme == "Light";
        Controls.Palette.Apply(light);

        static System.Windows.Media.Color C(string hex) => (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        var theme = Resources.MergedDictionaries[0];   // Theme.xaml: colours and the brushes built from them
        (string key, string dark, string lite)[] map =
        {
            ("Bg", "#070A12", "#EEF2F7"), ("Bg2", "#0D1322", "#FFFFFF"), ("Bg3", "#111827", "#FFFFFF"),
            ("Bg4", "#172033", "#E6ECF3"), ("Bg5", "#1F2A40", "#DCE4EE"),
            ("Border", "#151C2C", "#E2E8F0"), ("Border2", "#232D42", "#CBD5E1"),
            ("Text", "#F1F5F9", "#0F172A"), ("Text2", "#A3AEC0", "#475569"), ("Text3", "#7C899D", "#64748B"),
            ("AccentLight", "#22D3EE", "#0E7490"), ("AccentBg", "#0A2A33", "#CFFAFE"),
            ("GreenBg", "#0B2A22", "#D1FAE5"), ("RedBg", "#2B1215", "#FEE2E2"),
        };
        foreach (var (key, dark, lite) in map)
        {
            var col = C(light ? lite : dark);
            theme[key] = col;
            // swap in a fresh brush: every DynamicResource user picks it up straight away
            if (theme.Contains(key + "Brush")) theme[key + "Brush"] = new System.Windows.Media.SolidColorBrush(col);
        }
    }

    public void SetSpeedUnit(string unit)
    {
        Settings.SpeedUnit = unit;
        Fmt.UseBytes = unit == "Bytes";
        Settings.Save();
    }

    public void SetTheme(string theme)
    {
        Settings.Theme = theme;
        Settings.Save();
        ApplyTheme();
        ApplyLive();
    }

    public void SetMode(string mode)
    {
        Settings.Mode = mode;
        Settings.WidgetVisible = true;
        Settings.Save();
        ApplyLive();
        _main?.ReloadCustomize();
        _main?.RefreshBarButton();
    }

    public void SetBarVisible(bool visible)
    {
        Settings.WidgetVisible = visible;
        Settings.Save();
        ApplyLive();
        _main?.RefreshBarButton();
        _main?.ReloadCustomize();
    }

    // ───────────────────────── start with Windows ─────────────────────────
    private async Task CheckAutoStartAsync()
    {
        try
        {
            bool on = await Task.Run(() => { AutoStart.Repair(); return AutoStart.IsEnabled(); });
            if (Settings.StartWithWindows == on) return;
            Settings.StartWithWindows = on;
            Settings.Save();
            _main?.ReloadCustomize();
        }
        catch (Exception ex) { Safe.Log("autostart", ex); }
    }

    public void SetStartWithWindows(bool on)
    {
        if (!on) AutoStart.Disable();
        else if (!AutoStart.Enable(out var error))
            System.Windows.MessageBox.Show(error, "Husnexa Live Gauge", MessageBoxButton.OK, MessageBoxImage.Warning);
        Settings.StartWithWindows = AutoStart.IsEnabled();
        Settings.Save();
    }
    // ───────────────────────── tray ─────────────────────────
    private void BuildTray()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Open Husnexa Live Gauge", null, (_, _) => Dispatcher.Invoke(() => ShowMain()));

        _widgetItem = new System.Windows.Forms.ToolStripMenuItem("Show widget") { Checked = Settings.WidgetVisible };
        _widgetItem.Click += (_, _) => Dispatcher.Invoke(() => SetBarVisible(!Settings.WidgetVisible));
        menu.Items.Add(_widgetItem);

        var modeMenu = new System.Windows.Forms.ToolStripMenuItem("Display mode");
        string[] modes = { AppSettings.ModeCorner, AppSettings.ModeBar, AppSettings.ModeTaskbar };
        string[] names = { "Corner (above the clock)", "Full bar (above the taskbar)", "Inside the taskbar" };
        _modeItems = new System.Windows.Forms.ToolStripMenuItem[3];
        for (int i = 0; i < 3; i++)
        {
            string m = modes[i];
            var it = new System.Windows.Forms.ToolStripMenuItem(names[i]);
            it.Click += (_, _) => Dispatcher.Invoke(() => SetMode(m));
            _modeItems[i] = it;
            modeMenu.DropDownItems.Add(it);
        }
        menu.Items.Add(modeMenu);

        menu.Items.Add("Data usage…", null, (_, _) => Dispatcher.Invoke(() => ShowMain(1)));
        menu.Items.Add("Customize…", null, (_, _) => Dispatcher.Invoke(() => ShowMain(2)));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Check for updates…", null, (_, _) => Dispatcher.Invoke(() => _ = CheckForUpdateAsync(askedByUser: true)));
        var autoCheck = new System.Windows.Forms.ToolStripMenuItem("Check for updates automatically") { Checked = Settings.CheckUpdates, CheckOnClick = true };
        autoCheck.Click += (_, _) => Dispatcher.Invoke(() => { Settings.CheckUpdates = autoCheck.Checked; Settings.Save(); });
        menu.Items.Add(autoCheck);
        menu.Items.Add("Exit", null, (_, _) => Dispatcher.Invoke(ExitApp));

        System.Drawing.Icon? icon = null;
        try
        {
            var res = GetResourceStream(new Uri("pack://application:,,,/Assets/icon.ico"));
            if (res != null) icon = new System.Drawing.Icon(res.Stream);
        }
        catch { /* fall back to default icon */ }

        _tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = icon ?? System.Drawing.SystemIcons.Application,
            Text = "Husnexa Live Gauge",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == System.Windows.Forms.MouseButtons.Left) Dispatcher.Invoke(() => ShowMain());
        };
        RefreshTrayChecks();
    }

    private void RefreshTrayChecks()
    {
        if (_widgetItem != null) _widgetItem.Checked = Settings.WidgetVisible;
        string[] modes = { AppSettings.ModeCorner, AppSettings.ModeBar, AppSettings.ModeTaskbar };
        for (int i = 0; i < _modeItems.Length; i++) _modeItems[i].Checked = Settings.Mode == modes[i];
    }

    private void ExitApp()
    {
        IsExiting = true;
        _cts.Cancel();
        Try("save", () => { SaveHistory(); AppUsage.Dispose(); });
        _guard?.Dismiss();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        Try("widget", () => _live?.Close());
        _main?.Close();
        lock (_sampleLock) Sampler.Dispose();          // waits for a reading that is still running
        if (_ownsMutex) _mutex?.ReleaseMutex();
        Shutdown();
    }
}
