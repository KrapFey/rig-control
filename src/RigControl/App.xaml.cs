using H.NotifyIcon;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RigControl.Core;

namespace RigControl;

public partial class App : Application
{
    public static App? Instance { get; private set; }

    public HardwareHub Hub { get; private set; } = new();
    public FanEngine Engine { get; private set; } = null!;
    /// <summary>The live config the UI edits. Call <see cref="ConfigChanged"/> after changing it.</summary>
    public AppConfig Config { get; private set; } = null!;
    public DispatcherQueue Ui { get; private set; } = null!;
    public List<string> StartupNotes { get; } = [];
    /// <summary>A start-up note was closed or went away by itself.</summary>
    public event Action? NotesChanged;
    string? _exitNote; // "didn't exit properly": gone once this run has gone well for a while
    readonly DateTime _startedAt = DateTime.Now;

    public void DismissNote(string note)
    {
        if (StartupNotes.Remove(note)) NotesChanged?.Invoke();
    }

    /// <summary>The note about the last run fades once this one has run cleanly for 5 minutes: it's old news by then.</summary>
    void ExpireExitNote()
    {
        if (_exitNote is null || DateTime.Now - _startedAt < TimeSpan.FromMinutes(5)) return;
        DismissNote(_exitNote);
        _exitNote = null;
    }
    public LightingEngine Lighting { get; private set; } = null!;
    public PeripheralHub Peripherals { get; private set; } = null!;
    public RgbEngine? Rgb { get; private set; }
    /// <summary>Why lighting isn't running, when it isn't.</summary>
    public string? LightingNotice { get; private set; }
    public event Action? LightingStateChanged;
    SeirenV3? _seiren;

    MainWindow? _window;
    TaskbarIcon? _tray;
    System.Drawing.Icon? _logo;
    DispatcherQueueTimer? _trayTimer, _historyTimer; // fields: a timer only a local holds gets collected and stops
    DispatcherQueueTimer? _saveTimer, _applyTimer, _watch; // _watch: FanControl check and app rules (games), every 2 s
    bool _applyPending, _peripheralsChanged;

    public App()
    {
        Instance = this;
        AppConfig.Log = Log;
        UseBuildFolder();
        Log($"start pid {Environment.ProcessId} args [{string.Join(" ", Environment.GetCommandLineArgs().Skip(1))}]");
        InitializeComponent();
        // The tray keeps the app (and fan control) alive with no window open.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        UnhandledException += (_, e) => Crash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Crash(e.ExceptionObject as Exception);
    }

    /// <summary>
    /// The settings folder for this build: the UI-test build never touches real settings, and RIGCONTROL_DEMO=1 gives it
    /// made-up hardware for screenshots (RigControl.Core.Demo) in a folder of its own. Also used by the watchdog.
    /// </summary>
    public static void UseBuildFolder()
    {
#if UITEST
        Demo.Variant = Environment.GetEnvironmentVariable("RIGCONTROL_DEMO") ?? "";
        Demo.On = Demo.Variant is "1" or "air" or "many" or "full" or "wait" or "live";
        AppConfig.Folder = Environment.GetEnvironmentVariable("RIGCONTROL_FOLDER") is { Length: > 0 } folder ? folder
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Demo.On ? "RigControl-demo" : "RigControl-uitest");
#endif
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
#if UITEST
        if (Environment.GetEnvironmentVariable("RIGCONTROL_CONTRAST") == "1") // Windows' "Aquatic" theme for this app's own colours, without changing Windows
            foreach (var (names, rgb) in new[] { ("Back OnInk Band Hover TileBrush CardBrush", 0x202020), ("Ink Muted CardStroke CpuBrush CapBrush", 0xffffff), ("Rule Strong AirBrush", 0xa6a6a6), ("AccentBrush LiquidBrush", 0x8ee3f0), ("GpuBrush", 0x75e9fc) })
                foreach (var name in names.Split(' ')) ((ResourceDictionary)Resources.ThemeDictionaries["Default"])[name] = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
#endif
        Ui = DispatcherQueue.GetForCurrentThread();
        if (Demo.On && !File.Exists(AppConfig.FilePath)) Demo.Config().Save();
        try { Config = AppConfig.Load(); }
        catch (Exception e)
        {
            var bad = AppConfig.FilePath + $".broken-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Move(AppConfig.FilePath, bad);
            StartupNotes.Add($"config.json couldn't be read ({e.Message}); it was moved to {Path.GetFileName(bad)} and a fresh one started.");
            Config = new AppConfig();
        }

#if UITEST
        if (Environment.GetCommandLineArgs().Contains("--gallery"))
        {
            Engine = new FanEngine(Hub, Config); Lighting = new LightingEngine(_ => null); var gallery = new Scene.Gallery();
            gallery.Closed += (_, _) => { Lighting.Dispose(); Exit(); }; gallery.Activate(); return;
        }
#endif
        // A run that ended without exiting (see CrashGuard) is said so on the overview; the watchdog started this one
        // again if it was a crash ("--crashed").
        var boot = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
        bool restarted = Environment.GetCommandLineArgs().Contains("--crashed");
        if (CrashGuard.Begin(Environment.ProcessId, boot) is { } lastStart)
        {
            Log($"previous run (started {lastStart:HH:mm:ss}) ended without exiting{(restarted ? "; started again by the watchdog" : "")}");
            _exitNote = restarted
                ? $"RigControl stopped unexpectedly and was started again, so your fans are back on their curves. What it was doing is in rigcontrol.log, in the settings folder (Settings → Backups and files)."
                : $"RigControl didn't exit properly last time (it was started at {lastStart:t}). Its log, rigcontrol.log, is in the settings folder (Settings → Backups and files).";
            StartupNotes.Add(_exitNote);
        }
#if !UITEST
        Watchdog.Start();
#endif
        // Windows ending the session (logoff, shutdown, a fast-startup "shutdown") isn't a crash.
        Microsoft.Win32.SystemEvents.SessionEnded += (_, _) => { CrashGuard.End(Environment.ProcessId); Log("Windows is ending the session"); };

        // Opening the hardware takes seconds: do it in the background so the tray and window appear at once.
        // Until it's done, an engine over the empty hub stands in (it drives nothing).
        Engine = new FanEngine(Hub, Config);

        // A fan controller plugged in (or one that only showed up after logon): look for fans again.
        _fanWatch = Ui.CreateTimer();
        _fanWatch.Interval = TimeSpan.FromSeconds(2); // devices arrive as several interfaces; let them settle
        _fanWatch.IsRepeating = false;
        _fanWatch.Tick += async (_, _) =>
        {
            try
            {
                if (_openingFans || await Task.Run(HardwareHub.FanControllersPresent) == _fanControllers) return;
                await OpenFansAsync("a fan controller was plugged in or out");
            }
            catch (Exception e) { Log($"fan controller check failed: {e.Message}"); }
        };
        HidSharp.DeviceList.Local.Changed += (_, _) => Ui.TryEnqueue(() => { _fanWatch.Stop(); _fanWatch.Start(); });

        // Two programs writing the same fans fight each other: stay hands-off while FanControl runs.
        _watch = Ui.CreateTimer();
        _watch.Interval = TimeSpan.FromSeconds(2);
        _watch.Tick += (_, _) => { Engine.Paused = OtherFanAppRunning(); _ = CheckAppRulesAsync(); };
        _watch.Start();
        Scene.Motion.Low = Config.DrawsLow(false);

        _saveTimer = Ui.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(600);
        _saveTimer.IsRepeating = false;
        _saveTimer.Tick += (_, _) =>
        {
            Settle();
            try { Config.Save(); } catch (Exception e) { Log($"config save failed: {e.Message}"); }
        };
        _settled = Config.Snapshot();

        // Changes come in bursts (a slider drag, "Fill all" over a hundred LEDs) and applying one copies the config:
        // at most one apply every 30 ms, with the latest state.
        _applyTimer = Ui.CreateTimer();
        _applyTimer.Interval = TimeSpan.FromMilliseconds(30);
        _applyTimer.IsRepeating = false;
        _applyTimer.Tick += (_, _) => { _applyPending = false; ApplyConfig(); };

        // The peripherals thread reads the fan engine's copy of the config (made on the UI thread at each apply and
        // never changed afterwards), not the live one: that is being edited on the UI thread.
#if UITEST
        // the UI-test build reads devices but never writes settings (demo devices are made up, so they may)
        Peripherals = new PeripheralHub(() => Demo.On ? Engine.Config.Peripherals : []);
#else
        Peripherals = new PeripheralHub(() => Engine.Config.Peripherals);
#endif
        Peripherals.Changed += () => Ui.TryEnqueue(UpdateTrayTooltip);
#if !UITEST
        // A laptop's modes are for mains or battery only: set what's chosen again when that changes.
        // Before sleep a graphics card gets its fans back.
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == Microsoft.Win32.PowerModes.StatusChange) Peripherals.SettingsChanged();
            else if (e.Mode == Microsoft.Win32.PowerModes.Suspend) Engine.Sleep();
            else Engine.Woke();
        };
#endif
        Peripherals.ChangedOnDevice += (key, state) => Ui.TryEnqueue(() =>
        {
            // Pressed the DPI button: remember where the mouse is now (saved only if this device has saved settings).
            if (!Config.Peripherals.TryGetValue(key, out var s)) return;
            if (state.Dpi is int dpi) s.Dpi = dpi;
            if (state.ActiveStage is int a) s.ActiveStage = a;
            if (state.Stages is { Count: > 0 } st) s.Stages = [.. st];
            if (state.GameMode is bool g && s.GameMode is not null) s.GameMode = g; // Fn+F10 on the keyboard
            Log($"peripheral {key}: changed on the device (dpi {state.Dpi}, stage {state.ActiveStage}, game mode {state.GameMode}), saved");
            ConfigChanged(bySelf: true);
        });

        Peripherals.ConfigSwitched += key => Ui.TryEnqueue(() =>
        {
            if (!Config.Peripherals.ContainsKey(key)) return;
            var host = Peripherals.Devices.FirstOrDefault(d => d.Key == key)?.Caps.Extras.Where(e => e.Host).Select(e => e.Id).ToHashSet() ?? [];
            Config.BackUp(); // Settings → Settings backups brings it back
            foreach (var saved in Config.Modes.Select(m => m.Devices).Append(Config.Peripherals))
                if (saved.TryGetValue(key, out var old)) saved[key] = new() { Extras = old.Extras?.Where(e => host.Contains(e.Key)).ToDictionary() };
            Log($"peripheral {key}: another of its own configs is in use, settings saved for the last one forgotten");
            PeripheralSettingsChanged(bySelf: true);
        });
        SteelSeriesKeyboard.DrawScreen = what => what == 4 ? KeyboardScreen.Picture()
            : what == 3 && NowPlaying.Now is { } track ? KeyboardScreen.Media(track)
            : what is 2 or 3 ? KeyboardScreen.Text(DateTime.Now.ToShortTimeString(), DateTime.Now.ToString("ddd d MMM"))
            : KeyboardScreen.Text($"CPU {Live.CpuSensor(Hub.Temps)?.Value ?? double.NaN:0}°", $"GPU {Live.GpuSensor(Hub.Temps)?.Value ?? double.NaN:0}°");

        Lighting = new LightingEngine(id => Hub.Temps.FirstOrDefault(t => t.Id == id)?.Value);
        Lighting.Apply(Config.Lighting);
        SteelSeriesKeyboard.LightingReleased += Lighting.Resend;
        // Locked: the lights go dark, when that's switched on in Settings.
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, e) =>
        {
            if (e.Reason is not (Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.SessionUnlock)) return;
            Ui.TryEnqueue(() =>
            {
                _locked = e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock;
                Log($"Windows {(_locked ? "locked" : "unlocked")}");
                ApplyConfig();
            });
        };
        _ = StartHardwareAsync();

        CreateTray();
        if (restarted)
            _tray?.ShowNotification("RigControl was restarted", "It stopped unexpectedly. Your fans are back on their curves.", H.NotifyIcon.Core.NotificationIcon.Warning);
        if (!Environment.GetCommandLineArgs().Contains("--tray")) ShowWindow();
        _ = UpdateLoopAsync();
    }

    /// <summary>What a sensor is called in the app: the name you gave it, or the hardware's own.</summary>
    public string SensorLabel(TempSensor t) => Config.SensorNames.TryGetValue(t.Id, out var n) && !string.IsNullOrWhiteSpace(n) ? n : t.Name;

    /// <summary>A newer release, once a check found one (shown on the dashboard and in Settings).</summary>
    public UpdateInfo? Update { get; private set; }
    public event Action? UpdateFound;

    async Task UpdateLoopAsync()
    {
#if UITEST
        return;
#endif
        await Task.Delay(TimeSpan.FromSeconds(30)); // let start-up (sensors, fans, lighting) settle first
        while (true)
        {
            if (Config.CheckForUpdates) await CheckForUpdateAsync();
            await Task.Delay(TimeSpan.FromHours(24));
        }
    }

    /// <summary>Returns a line for the user: what was found, or why the check failed.</summary>
    public async Task<string> CheckForUpdateAsync()
    {
        try
        {
            var found = await Updates.CheckAsync();
            Log(found is null ? $"update check: {Updates.Current} is the latest" : $"update check: {found.Version} available");
            if (found is null) return $"RigControl {Updates.Current} is the latest version.";
            Update = found;
            Ui.TryEnqueue(() => UpdateFound?.Invoke());
            return $"RigControl {found.Version} is available.";
        }
        catch (Exception e)
        {
            Log($"update check failed: {e.Message}");
            return $"Couldn't check for updates: {e.Message}";
        }
    }

    /// <summary>Fans first, then OpenRGB, as before: both talk to the NZXT controllers, and fans must not lose that race.</summary>
    async Task StartHardwareAsync()
    {
#if !UITEST
        _ = Task.Run(() =>
        {
            try { if (Startup.FollowThisCopy()) Log($"start with Windows: task now starts {Environment.ProcessPath}"); }
            catch (Exception e) { Log($"start with Windows: couldn't update the task: {e.Message}"); }
        });
#endif
#if !UITEST
        // The microphone's light needs neither the fans nor OpenRGB, so it needn't wait for them.
        if (!OtherOpenRgbRunning())
            await Task.Run(() =>
            {
                try { if ((_seiren ??= SeirenV3.Open()) is not null) RebuildTargets(); }
                catch (Exception e) { Log($"seiren: {e.Message}"); } // tried again with the other lights
            });
#endif
        await OpenFansAsync("start");
        await StartLightingAsync();
    }

    async Task StartLightingAsync()
    {
#if UITEST
        if (Demo.On) { Lighting.SetTargets(Demo.RgbDevices(ZoneSize)); Ui.TryEnqueue(() => LightingStateChanged?.Invoke()); return; }
        LightingNotice = "The UI-test build doesn't start the lighting engine.";
        return;
#endif
        if (OtherOpenRgbRunning())
        {
            LightingNotice = "OpenRGB is already running, so RigControl leaves your lighting to it. Exit OpenRGB (and stop its service) and restart RigControl to take over.";
            Log("rgb: another OpenRGB is running, lighting not started");
            Ui.TryEnqueue(() => LightingStateChanged?.Invoke());
            return;
        }
        await StartRgbAsync();
    }

    public static string OpenRgbFolder => Path.Combine(AppConfig.Folder, "openrgb");

    async Task StartRgbAsync()
    {
        try
        {
            _seiren ??= SeirenV3.Open();
            var rgb = new RgbEngine(OpenRgbFolder) { WantedZoneSize = ZoneSize };
            Rgb = rgb;
            rgb.DevicesChanged += RebuildTargets;
            rgb.ConnectionLost += () => Ui.TryEnqueue(() => _ = LightingLostAsync(rgb));
            await Task.Run(() => rgb.StartAsync());
            LightingNotice = rgb.Problem;
            RebuildTargets();
        }
        catch (Exception e)
        {
            LightingNotice = $"Lighting couldn't start: {e.Message}";
            Log($"rgb: start failed: {e}");
        }
        Ui.TryEnqueue(() => LightingStateChanged?.Invoke());
    }

    /// <summary>
    /// Looks for lighting devices again by starting the lighting engine afresh: the detection that runs at start.
    /// <paramref name="whileStopped"/> can change the engine's settings in between.
    /// (OpenRGB 1.1's own rescan request leaves it unable to send device details, so it isn't used.)
    /// </summary>
    public async Task RescanLightingAsync(Action? whileStopped = null)
    {
        Log("rgb: rescan");
        if (Demo.On) { Lighting.SetTargets(Demo.RgbDevices(ZoneSize)); Ui.TryEnqueue(() => LightingStateChanged?.Invoke()); return; }
        if (Rgb is not { } old) { whileStopped?.Invoke(); return; } // not running (another OpenRGB, or the UI-test build): nothing to rescan
        Rgb = null;
        Lighting.SetTargets([]);
        await Task.Run(old.Dispose); // ends our OpenRGB; the devices keep their last colours meanwhile
        try { whileStopped?.Invoke(); }
        catch (Exception e) { Log($"rgb: settings not saved: {e.Message}"); }
        await StartRgbAsync();
        if (Rgb is { } rgb) await rgb.SettledAsync(TimeSpan.FromSeconds(20)); // so the button stays busy until devices are back
        Log($"rgb: rescan done, {Rgb?.Devices.Count ?? 0} device(s)");
    }

    long _lightingRestartedAt = -60_000;

    /// <summary>OpenRGB went away by itself: start it again, so lighting doesn't stay dead until RigControl restarts.</summary>
    async Task LightingLostAsync(RgbEngine lost)
    {
        if (_quitting || !ReferenceEquals(Rgb, lost)) return; // already replaced (a rescan) or on the way out
        // ponytail: one restart a minute; an OpenRGB that keeps dying stays off, with a notice
        if (Environment.TickCount64 - _lightingRestartedAt < 60_000)
        {
            LightingNotice = "The lighting engine (OpenRGB) stopped twice in a minute, so it's off for now. Use Rescan on the Lighting page to try again.";
            Log("rgb: OpenRGB connection lost again within a minute, not restarting");
            Lighting.SetTargets([]); // Rgb stays the dead engine, so Rescan can replace it
            LightingStateChanged?.Invoke();
            return;
        }
        _lightingRestartedAt = Environment.TickCount64;
        Log("rgb: OpenRGB connection lost, starting it again");
        await RescanLightingAsync();
    }

    bool _openingFans, _quitting;
    DispatcherQueueTimer? _fanWatch;
    string _fanControllers = ""; // what FanControllersPresent said when the hardware was last opened

    /// <summary>Looks for fans and sensors again (the Rescan button).</summary>
    public Task RescanFansAsync() => OpenFansAsync("rescan");

    /// <summary>
    /// Opens the fan and sensor drivers afresh: stops the fan loop (fans go back to their own control for the moment),
    /// closes the drivers, opens them again, and starts a new fan loop on what they find. The open page reloads.
    /// </summary>
    async Task OpenFansAsync(string why)
    {
        if (_openingFans) return;
        _openingFans = true;
        try
        {
            Log($"fans and sensors: opening ({why})");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var (oldEngine, oldHub) = (Engine, Hub);
            var drivers = new Dictionary<string, string>(Config.Drivers);
            var hub = new HardwareHub();
            await Task.Run(() =>
            {
                // Close before opening: some controllers (NZXT) can only be open once.
                oldEngine.Dispose();
                oldHub.Dispose();
                // Taken before opening: a controller that turns up while the drivers open still counts as new.
                _fanControllers = HardwareHub.FanControllersPresent();
                hub.Open(drivers);
            });
            if (_quitting) { hub.Dispose(); return; } // Exit was chosen meanwhile: drive nothing
            Hub = hub;
            Engine = new FanEngine(hub, Config) { Paused = OtherFanAppRunning() };
            Engine.Start();
            Live.Instance.Reload();
            _window?.ReloadPage();
            Log($"fans and sensors: {oldHub.Fans.Count} -> {hub.Fans.Count} fans, {oldHub.Temps.Count} -> {hub.Temps.Count} sensors ({sw.ElapsedMilliseconds} ms)");
            foreach (var p in hub.Problems) Log($"fans and sensors: {p}");
        }
        catch (Exception e) { Log($"fans and sensors: opening failed: {e}"); }
        finally { _openingFans = false; }
    }

    int? ZoneSize(string device, string zone) => Config.Lighting.ZoneSizes.TryGetValue(device, out var z) && z.TryGetValue(zone, out var n) ? n : null;

    /// <summary>Saves how many LEDs an addressable header has and resizes it now.</summary>
    public void SetZoneSize(string device, string zone, int leds)
    {
        if (!Config.Lighting.ZoneSizes.TryGetValue(device, out var sizes)) Config.Lighting.ZoneSizes[device] = sizes = [];
        if (sizes.GetValueOrDefault(zone, -1) == leds) return;
        sizes[zone] = leds;
        Log($"lighting: {device} zone \"{zone}\" -> {leds} LEDs");
        ConfigChanged();
        if (Demo.On) { Lighting.SetTargets(Demo.RgbDevices(ZoneSize)); Ui.TryEnqueue(() => LightingStateChanged?.Invoke()); return; }
        if (Rgb is { } rgb) _ = Task.Run(rgb.ReloadAsync); // resizes, reloads, and rebuilds the targets
    }

    void RebuildTargets()
    {
        Lighting.SetTargets(LightingEngine.TargetsFrom(Rgb, _seiren));
        Ui.TryEnqueue(() => LightingStateChanged?.Invoke());
    }

    /// <summary>A separate OpenRGB (its service or window), not our own engine.</summary>
    static bool OtherOpenRgbRunning()
    {
        var ours = Path.GetFullPath(Path.Combine(RgbEngine.EngineDir, "OpenRGB.exe"));
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("OpenRGB"))
        {
            using (p)
            {
                try { if (!string.Equals(p.MainModule?.FileName, ours, StringComparison.OrdinalIgnoreCase)) return true; }
                catch { return true; } // can't tell: assume it's someone else's
            }
        }
        return false;
    }

    static bool OtherFanAppRunning()
    {
#if UITEST
        return !Demo.On; // the UI-test build never touches real fans (demo fans are made up)
#endif
        var p = System.Diagnostics.Process.GetProcessesByName("FanControl");
        foreach (var x in p) x.Dispose();
        return p.Length > 0;
    }

    /// <summary>A device setting (DPI, polling…) changed: save it and send it to the device.</summary>
    public void PeripheralSettingsChanged(bool bySelf = false)
    {
        _peripheralsChanged = true; // sent once the change is applied (ApplyConfig), so the device gets the new settings
        ConfigChanged(bySelf);
    }

    /// <summary>Redraws the tray icon now (after its setting changed).</summary>
    public void RefreshTray() { _trayKey = "redraw"; UpdateTrayTooltip(); }

    string? _trayKey = "first"; // what the tray icon shows now: number|colour, or null for the logo

    /// <summary>The live tray icon (a number on a tile, or the logo) and its tooltip.</summary>
    void UpdateTrayTooltip()
    {
        if (_tray is null) return;
        double? cpu = Live.CpuSensor(Hub.Temps)?.Value, gpu = Live.GpuSensor(Hub.Temps)?.Value, air = Live.Airflow(Hub.Fans);
        var (value, isTemp) = Config.TrayShows switch
        {
            TrayShow.CpuTemp => (cpu, true),
            TrayShow.GpuTemp => (gpu, true),
            TrayShow.Airflow => (air, false),
            _ => ((double?)null, false),
        };
        // Drawn again only when the number or its colour changes (a temperature sits still most of the time).
        var key = value is double v ? $"{Math.Round(v):0}|{TrayArt.ColorFor(v, isTemp).ToArgb()}" : null;
        if (key != _trayKey)
        {
            var icon = value is double w ? TrayArt.Render($"{Math.Round(w):0}", TrayArt.ColorFor(w, isTemp)) : _logo;
            if (icon is not null) _tray.Icon = icon;
            _trayKey = key;
        }

        var summary = string.Join(" · ", new[]
        {
            cpu is double c ? $"CPU {c:0} °C" : null,
            gpu is double g ? $"GPU {g:0} °C" : null,
            air is double a ? $"Airflow {a:0}%" : null,
        }.Where(s => s is not null));
        _trayReadings.Text = summary.Length > 0 ? summary : "Reading the sensors";
        var states = Peripherals.States;
        var batteries = Peripherals.Devices
            .Where(d => states.TryGetValue(d.Key, out var s) && s.BatteryPercent is not null)
            .Select(d => $"{d.Name}: {states[d.Key].BatteryPercent}%{(states[d.Key].Charging == true ? " (charging)" : "")}");
        _tray.ToolTipText = string.Join("\n", new[] { "RigControl", summary }.Where(s => s.Length > 0).Concat(batteries));
    }

    /// <summary>
    /// The cooling profile changed (switched, added, renamed or deleted, from the Cooling page or the tray): the fans
    /// follow it at once, it's saved, and the open page shows the new one.
    /// </summary>
    public void CoolingProfileChanged(bool bySelf = false)
    {
        Log($"cooling profile: {Config.ActiveCooling}");
        ConfigChanged(bySelf);
        Live.Instance.Refresh();
        _window?.ReloadPage();
    }

    /// <summary>
    /// Goes to another mode: its cooling and lighting profiles and device settings come in together.
    /// <paramref name="bySelf"/>: a running app asked for it, not you.
    /// </summary>
    public void SwitchMode(string name, bool bySelf = false)
    {
        // What a running app changed for now isn't the mode's own; and when it ends, the new mode's profiles stay.
        bool lent = _rule is { Mode: null };
        if (!(lent ? Config.SwitchMode(name, _beforeRule.Cooling, _beforeRule.Lighting) : Config.SwitchMode(name))) return;
        if (lent && !bySelf) _beforeRule = (Config.ActiveCooling, Config.Lighting.Active, name);
        ModesChanged(bySelf);
    }

    /// <summary>A mode was switched, added, renamed or deleted: everything follows, and the open page shows it.</summary>
    public void ModesChanged(bool bySelf = false)
    {
        Log($"mode: {Config.ActiveMode} (cooling {Config.ActiveCooling}, lighting {Config.Lighting.Active})");
        PeripheralSettingsChanged(bySelf);
        Live.Instance.Refresh();
        LightingStateChanged?.Invoke();
        _window?.ReloadPage();
    }

    // ---- undo: the settings before each change, on any page

    readonly List<(string settings, IReadOnlyDictionary<string, PeripheralState> devices)> _undo = [];
    string _settled = "";
    IReadOnlyDictionary<string, PeripheralState>? _devicesBefore; // what the devices had when the change under way began
    /// <summary>A change to where the fans are and how they blow: saved, undoable, and shown at once.</summary>
    /// <param name="edit">The settings to change, and the layout as shown with its suggestions.</param>
    public void EditPc(Action<PcLayout, PcLayout> edit)
    {
        if (Stage is null) return;
        var shown = Stage.Resolve(Config.Pc, out _); edit(Config.Pc ??= new() { Skipped = true }, shown);
        ConfigChanged(); Live.Instance.Refresh();
    }

    public bool CanUndo => _undo.Count > 0;
    public event Action? UndoChanged;

    /// <summary>A change is over (nothing more for 0.6 s): the settings before it become a step to go back to.</summary>
    void Settle()
    {
        var before = _devicesBefore ?? Peripherals.States;
        _devicesBefore = null;
        var now = Config.Snapshot();
        if (now == _settled) return;
        _undo.Add((_settled, before));
        if (_undo.Count > 50) _undo.RemoveAt(0);
        _settled = now;
        UndoChanged?.Invoke();
    }

    public void Undo()
    {
        Settle();
        if (_undo.Count == 0) return;
        var (settings, devices) = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Log("undo");
        Replace(AppConfig.FromSnapshot(settings), devices);
    }

    /// <summary>A settings backup takes the place of the settings in use, which are kept as one (and Undo goes back to them).</summary>
    public void RestoreConfig(AppConfig config)
    {
        Settle();
        Config.BackUp();
        _undo.Add((_settled, Peripherals.States));
        Log("config: restored from a backup");
        Replace(config, Peripherals.States);
    }

    void Replace(AppConfig config, IReadOnlyDictionary<string, PeripheralState> devices)
    {
        PeripheralSettings.FillMissing(config.Peripherals, Config.Peripherals, devices); // a device keeps what it was last told
        bool resized = System.Text.Json.JsonSerializer.Serialize(config.Lighting.ZoneSizes) != System.Text.Json.JsonSerializer.Serialize(Config.Lighting.ZoneSizes);
        config.Window = Config.Window;
        config.KeepCards(Config);
        Config = config;
        _settled = Config.Snapshot();
        PeripheralSettingsChanged();
        UndoChanged?.Invoke();
        if (resized && Rgb is { } rgb) _ = Task.Run(rgb.ReloadAsync);
        RefreshTray();
        Live.Instance.Refresh();
        LightingStateChanged?.Invoke();
        _window?.ReloadPage();
    }

    /// <summary>
    /// The config was edited: the fans, lights and tray menu follow within 30 ms (see _applyTimer), and it's saved.
    /// <paramref name="bySelf"/>: not by you (a game started, the DPI button was pressed).
    /// </summary>
    public void ConfigChanged(bool bySelf = false)
    {
        _devicesBefore ??= Peripherals.States;
        if (Config.Modes.Count > 1) Config.KeepInOtherModes(_devicesBefore);
        if (bySelf)
        {
            // ponytail: Undo starts over here, or it would bring back a profile or DPI from before; per-setting steps would keep it going
            _undo.Clear();
            _settled = Config.Snapshot();
            _devicesBefore = null;
            UndoChanged?.Invoke();
        }
        if (!_applyPending && _applyTimer is not null) { _applyPending = true; _applyTimer.Start(); }
        _saveTimer?.Stop();
        _saveTimer?.Start();
    }

    bool _locked; // Windows is locked

    void ApplyConfig()
    {
        if (_quitting) return;
        Engine.Apply(Config);
        Lighting?.Apply(Config.Lighting);
        if (Lighting is not null) Lighting.Dark = _locked && Config.Lighting.OffWhenLocked;
        ModeKeys.Set(Config.ModeKeys ? Math.Min(9, Config.Modes.Count) : 0, n => Ui.TryEnqueue(() =>
        {
            if (n < Config.Modes.Count) { Log($"keys: mode {n + 1}"); SwitchMode(Config.Modes[n].Name); }
        }));
        if (_tray is not null) BuildTrayMenu(); // a profile or lighting change shows in the tray menu
        if (_peripheralsChanged)
        {
            _peripheralsChanged = false;
#if !UITEST
            Peripherals.SettingsChanged();
#endif
        }
    }

    static readonly object LogLock = new();

    /// <summary>
    /// Appends a line to %APPDATA%\RigControl\rigcontrol.log. Past 200 KB it becomes rigcontrol.old.log and a new one
    /// starts, so the lines before a problem survive. Any thread: one writer at a time, or lines get lost.
    /// </summary>
    public static void Log(string line)
    {
        var text = $"{DateTime.Now:HH:mm:ss.fff} [{Environment.CurrentManagedThreadId}] {line}\n";
        lock (LogLock)
        {
            try
            {
                Directory.CreateDirectory(AppConfig.Folder);
                var path = Path.Combine(AppConfig.Folder, "rigcontrol.log");
                if (File.Exists(path) && new FileInfo(path).Length > 200_000)
                    File.Move(path, Path.Combine(AppConfig.Folder, "rigcontrol.old.log"), overwrite: true);
                File.AppendAllText(path, text);
            }
            catch { }
        }
    }

    /// <summary>Goes to a page of the main window with something to open there (see <see cref="MainWindow.Open"/>).</summary>
    public void OpenPage(string tag, object? parameter) => _window?.Open(tag, parameter);
    /// <summary>The 3D view behind the open window's pages.</summary>
    public Scene.Stage? Stage => _window?.Stage;

    public void ShowWindow() => Ui.TryEnqueue(() =>
    {
        Log($"ShowWindow (window exists: {_window is not null})");
        if (_window is null)
        {
            _window = new MainWindow();
            _window.Closed += (_, _) => _window = null; // closing frees the UI; the tray keeps running
        }
        _window.Activate();
        _window.BringToFront();
        Log("window shown");
    });

    readonly MenuFlyout _trayMenu = new();
    readonly MenuFlyoutItem _trayReadings = new() { IsEnabled = false };
    string _trayMenuShows = "";

    /// <summary>
    /// The tray icon's right-click menu: open, switch cooling profile (or make one from a preset), lighting on or off
    /// and its profile, exit. Rebuilt when something it shows changes. (PopupMenu mode runs each item's Command, never
    /// its Click event; commands come on the tray's thread, so each hops to the UI thread.)
    /// </summary>
    void BuildTrayMenu()
    {
        var cfg = Config;
        var shows = string.Join("|", cfg.ActiveCooling, string.Join(",", cfg.CoolingProfileNames()), cfg.Curves.Any(c => c.Kind == CurveKind.Graph),
            cfg.ActiveMode, string.Join(",", cfg.Modes.Select(m => m.Name)), cfg.Lighting.Enabled, cfg.Lighting.Active, string.Join(",", cfg.Lighting.Profiles.Select(p => p.Name)));
        if (shows == _trayMenuShows) return;
        _trayMenuShows = shows;

        static string Named(string text) => text.Replace("&", "&&"); // a Windows menu underlines the letter after a single one
        MenuFlyoutItem Item(string text, Action run) => new() { Text = Named(text), Command = new Command(() => Ui.TryEnqueue(() => run())) };
        ToggleMenuFlyoutItem Check(string text, bool on, Action run) => new() { Text = Named(text), IsChecked = on, Command = new Command(() => Ui.TryEnqueue(() => run())) };

        _trayMenu.Items.Clear();
        _trayMenu.Items.Add(_trayReadings);
        _trayMenu.Items.Add(Item("Open RigControl", () => { Log("tray: open"); ShowWindow(); }));
        _trayMenu.Items.Add(new MenuFlyoutSeparator());

        if (cfg.Modes.Count > 1)
        {
            var modes = new MenuFlyoutSubItem { Text = Named($"Mode: {cfg.ActiveMode}") };
            foreach (var m in cfg.Modes.Select(m => m.Name)) modes.Items.Add(Check(m, m == cfg.ActiveMode, () => SwitchMode(m)));
            _trayMenu.Items.Add(modes);
        }

        var cooling = new MenuFlyoutSubItem { Text = Named($"Cooling: {cfg.ActiveCooling}") };
        foreach (var name in cfg.CoolingProfileNames())
            cooling.Items.Add(Check(name, name == cfg.ActiveCooling, () => SwitchCoolingFromTray(name)));
        if (cfg.Curves.Any(c => c.Kind == CurveKind.Graph))
        {
            // One click to a preset: its profile, made from the one in use the first time.
            var missing = CoolingPresets.All.Where(p => !cfg.CoolingProfileNames().Contains(p.ToString())).ToList();
            if (missing.Count > 0)
            {
                cooling.Items.Add(new MenuFlyoutSeparator());
                foreach (var preset in missing)
                    cooling.Items.Add(Item($"New {preset} profile", () => CoolingPresetFromTray(preset)));
            }
        }
        _trayMenu.Items.Add(cooling);

        var lighting = new MenuFlyoutSubItem { Text = cfg.Lighting.Enabled ? Named($"Lighting: {cfg.Lighting.Current.Name}") : "Lighting: off" };
        lighting.Items.Add(Check("Lighting on", cfg.Lighting.Enabled, () =>
        {
            Config.Lighting.Enabled = !Config.Lighting.Enabled;
            Log($"tray: lighting {(Config.Lighting.Enabled ? "on" : "off")}");
            ConfigChanged();
            LightingStateChanged?.Invoke();
        }));
        if (cfg.Lighting.Profiles.Count > 1)
        {
            lighting.Items.Add(new MenuFlyoutSeparator());
            foreach (var p in cfg.Lighting.Profiles.Select(p => p.Name))
                lighting.Items.Add(Check(p, p == cfg.Lighting.Current.Name, () =>
                {
                    Config.Lighting.Active = p;
                    Log($"tray: lighting profile {p}");
                    ConfigChanged();
                    LightingStateChanged?.Invoke();
                }));
        }
        _trayMenu.Items.Add(lighting);

        _trayMenu.Items.Add(new MenuFlyoutSeparator());
        _trayMenu.Items.Add(Item("Exit", () => { Log("tray: exit"); Quit(); }));
    }

    void SwitchCoolingFromTray(string name, bool bySelf = false)
    {
        if (name == Config.ActiveCooling) return;
        Config.SwitchCooling(name);
        CoolingProfileChanged(bySelf);
    }

    void CoolingPresetFromTray(CoolingPreset preset)
    {
        Config.AddCooling(preset.ToString());
        int n = CoolingPresets.ApplyAll(Config.Curves, preset, id => Hub.Temps.FirstOrDefault(t => t.Id == id)?.Name);
        Log($"tray: cooling profile \"{preset}\" made from the preset ({n} curves reshaped)");
        CoolingProfileChanged();
    }

    void CreateTray()
    {
        TrayArt.DarkMenus();
        BuildTrayMenu();

        _tray = new TaskbarIcon
        {
            ToolTipText = "RigControl",
            Icon = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", "RigControl.ico"), TrayArt.Size, TrayArt.Size),
            ContextMenuMode = ContextMenuMode.PopupMenu,
            ContextFlyout = _trayMenu,
            NoLeftClickDelay = true,
            LeftClickCommand = new Command(ShowWindow), // a click opens the app
            DoubleClickCommand = new Command(() => Ui.TryEnqueue(ShowWindow)),
        };
        _logo = _tray.Icon;
#if UITEST
        _tray.Id = Guid.NewGuid(); // several test builds may run at once
#endif
        _tray.ForceCreate(enablesEfficiencyMode: false);
        _trayTimer = Ui.CreateTimer();
        _trayTimer.Interval = TimeSpan.FromSeconds(2);
        _trayTimer.Tick += (_, _) => { UpdateTrayTooltip(); CheckStalls(); CheckAlerts(); CheckFanLoop(); ExpireExitNote(); };
#if UITEST
        SampleHour();
#endif
        // The overview's history: a sample a second.
        _historyTimer = Ui.CreateTimer();
        _historyTimer.Interval = TimeSpan.FromSeconds(1);
        _historyTimer.Tick += (_, _) => SampleHistory();
        _historyTimer.Start();
        _trayTimer.Start();
        UpdateTrayTooltip();
    }

    long _seenTicks = -1;
    int _stuckChecks;

    /// <summary>
    /// The fan loop must keep going: a driver call that never returns would leave every fan at its last speed with
    /// nothing on screen saying so. Counted in loop passes, not time, so sleep and resume can't look like a hang.
    /// After 30 s without a pass, RigControl ends itself; its watchdog starts it afresh (and says so).
    /// </summary>
    void CheckFanLoop()
    {
        var engine = Engine;
        if (_openingFans || _quitting || !engine.Running) { _stuckChecks = 0; _seenTicks = -1; return; }
        var ticks = engine.Ticks;
        if (ticks != _seenTicks) { _seenTicks = ticks; _stuckChecks = 0; return; }
        if (++_stuckChecks < 15) return; // the tray timer runs every 2 s
        Log("fan loop: no update for 30 s (a fan or sensor driver isn't answering); ending so the watchdog starts RigControl afresh");
#if UITEST
        _stuckChecks = 0; // no watchdog here: just say so
#else
        System.Diagnostics.Process.GetCurrentProcess().Kill();
#endif
    }

    /// <summary>The overview's last hour, a reading a second (see <see cref="SensorHistory"/>).</summary>
    public SensorHistory History { get; } = new();
    long _historyTicks = -1, _historyMovedAt;
#if UITEST
    /// <summary>The tests: an hour to look at, with a gap in it. Never in the real app, which shows only what it recorded.</summary>
    void SampleHour()
    {
        if (Environment.GetEnvironmentVariable("RIGCONTROL_HOUR") != "1") return;
        long now = (long)SensorHistory.Now;
        for (int i = 3400; i > 0; i--)
            if (i is < 1500 or > 1720) { double g = i is > 500 and < 1300 ? 1 : i is > 2100 and < 2600 ? .7 : 0, n = Math.Sin(i * .9) + Math.Sin(i * .13) * 1.6; History.Add(now - i, 47 + g * 24 + n, 40 + g * 30 + n * .5, i is > 2800 and < 2960 ? null : 30 + g * 5 + n * .1, 36 + g * 28 + n); }
    }
#endif

    void SampleHistory()
    {
        // While the drivers are being opened, or the fan loop stands still, the sensors only repeat their last value: a gap.
        var (now, ticks) = (Environment.TickCount64, Engine.Ticks);
        if (ticks != _historyTicks) (_historyTicks, _historyMovedAt) = (ticks, now);
        bool fresh = !_openingFans && now - _historyMovedAt <= 2000 + Config.IntervalSeconds * 1000;
        double? If(double? v) => fresh && v is double x && !double.IsNaN(x) ? v : null;
        History.Add((long)SensorHistory.Now, If(Live.CpuSensor(Hub.Temps)?.Value), If(Live.GpuSensor(Hub.Temps)?.Value), If(Live.LiquidSensor(Hub.Temps)?.Value), If(Live.Airflow(Hub.Fans)));
    }

    readonly HashSet<string> _stallsShown = [];

    /// <summary>A Windows notification when a driven fan stops spinning (once, until it spins again).</summary>
    void CheckStalls()
    {
        foreach (var (id, st) in Engine.Status)
        {
            if (st.Channel.Card && st.Error is { } why)
            {
                if (!_stallsShown.Add(id)) continue;
                Log($"graphics card fan {id}: {why}");
                _tray?.ShowNotification("The graphics card runs its own fan again", $"{st.Channel.Name}: {why}", H.NotifyIcon.Core.NotificationIcon.Warning);
                continue;
            }
            if (!st.Stalled) { _stallsShown.Remove(id); continue; }
            if (!_stallsShown.Add(id)) continue;
            var name = Config.Fans.TryGetValue(id, out var s) && !string.IsNullOrWhiteSpace(s.Name) ? s.Name : st.Channel.Name;
            Log($"fan {id} ({name}): not spinning at {st.Target:0}%");
            _tray?.ShowNotification("A fan isn't spinning",
                $"{name} ({st.Channel.Device}) reads 0 rpm at {st.Target:0}%. Check the fan and its cable.",
                H.NotifyIcon.Core.NotificationIcon.Warning);
        }
    }

    readonly HashSet<string> _alerted = []; // what a notification is out for, until it's over
    readonly Dictionary<string, int> _hotChecks = [];

    /// <summary>Windows notifications: a device's battery is low, or the CPU or GPU stays hot. Once each, until it's over.</summary>
    void CheckAlerts()
    {
        int low = Config.LowBatteryAlert;
        var states = Peripherals.States;
        foreach (var d in Peripherals.Devices)
        {
            if (!states.TryGetValue(d.Key, out var s) || s.BatteryPercent is not int pct) continue;
            if (low > 0 && pct <= low && s.Charging != true && s.Connected != false)
            {
                if (!_alerted.Add(d.Key)) continue;
                Log($"battery low: {d.Name} {pct}%");
                _tray?.ShowNotification("Battery low", $"{d.Name} is at {pct}%.", H.NotifyIcon.Core.NotificationIcon.Warning);
            }
            else if (low == 0 || pct > low + 5 || s.Charging == true) _alerted.Remove(d.Key); // 5% of slack: a reading that hovers doesn't notify twice
        }
        Hot("hot/cpu", "The CPU", Live.CpuSensor(Hub.Temps));
        Hot("hot/gpu", "The graphics card", Live.GpuSensor(Hub.Temps));
    }

    void Hot(string key, string what, TempSensor? sensor)
    {
        int limit = Config.HotAlert;
        float? t = sensor?.Value;
        if (limit <= 0 || t is null || t < limit)
        {
            _hotChecks[key] = 0;
            if (limit <= 0 || t is null || t < limit - 5) _alerted.Remove(key);
            return;
        }
        // 20 s at or above the limit (the tray timer runs every 2 s): a spike isn't worth a notification
        if ((_hotChecks[key] = _hotChecks.GetValueOrDefault(key) + 1) < 10 || !_alerted.Add(key)) return;
        Log($"hot: {sensor!.Name} {t:0} °C (limit {limit})");
        _tray?.ShowNotification($"{what} is hot", $"{SensorLabel(sensor)} has been at {limit} °C or more for 20 seconds ({t:0} °C now).",
            H.NotifyIcon.Core.NotificationIcon.Warning);
    }

    readonly GameDetector _games = new();
    readonly AppRule _gameRule = new(); // "any game", as a rule: the game running now and the profiles chosen for games
    /// <summary>The game found running at the last look (every 2 s, while profiles for games are chosen), or null.</summary>
    public string? RunningGame { get; private set; }
    bool _fullScreen;
    /// <summary>For Settings: whether Automatic has the low mode on now, and why.</summary>
    public string LowNow => !Scene.Motion.Low ? "Not active now: no game is running." : RunningGame is { } game ? $"Active now: {game} is running." : _fullScreen ? "Active now: a game has the whole screen." : "Active now.";
    AppRule? _rule; // the app rule in force
    (string Cooling, string Lighting, string Mode) _beforeRule; // the profiles and mode in use when the first rule took over
    string? _ruleMode; // the mode it brought in
    bool _checkingRules;
    /// <summary>The low mode was chosen or left in Settings: now, not at the next look for games.</summary>
    public void CheckLowMode() => _ = CheckAppRulesAsync();

    /// <summary>
    /// Profiles that follow running apps (Settings): while a rule's program runs, its cooling and lighting profiles are
    /// in use; when it ends, the ones from before come back. A profile you pick by hand meanwhile stays until then.
    /// </summary>
    async Task CheckAppRulesAsync()
    {
        bool games = Config.GameCooling is not null || Config.GameLighting is not null || Config.GameMode is not null;
        bool drawn = Config.LowMode == LowMode.Automatic && _window is not null; // the low mode only matters to a window
        if (!drawn) Scene.Motion.Low = Config.DrawsLow(false);
        if (_checkingRules || _quitting || (Config.AppRules.Count == 0 && !games && !drawn && _rule is null)) return;
        _checkingRules = true;
        try
        {
            var (running, game, full) = await Task.Run(() =>
            {
                var all = System.Diagnostics.Process.GetProcesses();
                var names = all.Select(p => p.ProcessName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var game = games || drawn ? _games.Running(all) : null;
                foreach (var p in all) p.Dispose();
                return (names, game, drawn && GameDetector.FullScreen());
            });
            RunningGame = game;
#if UITEST
            full |= File.Exists(Path.Combine(AppConfig.Folder, "game.txt")); // the tests' game
#endif
            _fullScreen = full; Scene.Motion.Low = Config.DrawsLow(drawn && (game is not null || full));
            static string Name(string process) => process.Trim() is var n && n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n;
            // A program you listed comes first (so listing one with "No change" leaves it out); then any game.
            var rule = Config.AppRules.FirstOrDefault(r => Name(r.Process).Length > 0 && running.Contains(Name(r.Process)));
            if (rule is null && games && game is not null)
            {
                (_gameRule.Process, _gameRule.Cooling, _gameRule.Lighting, _gameRule.Mode) = (game, Config.GameCooling, Config.GameLighting, Config.GameMode);
                rule = _gameRule;
            }
            if (ReferenceEquals(rule, _rule)) return;
            if (_rule is null) _beforeRule = (Config.ActiveCooling, Config.Lighting.Active, Config.ActiveMode);
            // What the ending rule changed goes back; what the new one names comes in.
            // A mode stands for both profiles, and goes back only if you haven't picked another meanwhile.
            string? mode = rule?.Mode ?? (_ruleMode is not null && _ruleMode == Config.ActiveMode ? _beforeRule.Mode : null);
            if (mode == Config.ActiveMode || Config.Modes.All(m => m.Name != mode)) mode = null;
            string? cooling = rule is { Mode: null, Cooling: { } c } ? c : mode is null && _rule is { Mode: null, Cooling: not null } ? _beforeRule.Cooling : null;
            string? lighting = rule is { Mode: null, Lighting: { } l } ? l : mode is null && _rule is { Mode: null, Lighting: not null } ? _beforeRule.Lighting : null;
            Log(rule is null ? $"app rule: {_rule!.Process} ended" : $"app rule: {rule.Process} is running ({(rule.Mode is { } m ? $"mode {m}" : $"cooling {rule.Cooling ?? "unchanged"}, lighting {rule.Lighting ?? "unchanged"}")})");
            if (mode is not null) SwitchMode(mode, bySelf: true); // while the last rule is still known: its profiles aren't the old mode's
            _rule = rule;
            _ruleMode = rule?.Mode;
            if (lighting is not null && lighting != Config.Lighting.Active && Config.Lighting.Profiles.Any(p => p.Name == lighting))
            {
                Config.Lighting.Active = lighting;
                ConfigChanged(bySelf: true);
                LightingStateChanged?.Invoke();
            }
            if (cooling is not null && Config.CoolingProfiles.Any(p => p.Name == cooling)) SwitchCoolingFromTray(cooling, bySelf: true);
        }
        catch (Exception e) { Log($"app rules: {e.Message}"); }
        finally { _checkingRules = false; }
    }

    /// <summary>Starts a fresh instance (it waits for this one to exit), then quits. Keeps admin, no UAC prompt.</summary>
    public void Restart()
    {
        Log("restart requested");
        var args = $"--after {Environment.ProcessId}" + (_window is null ? " --tray" : "");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = false });
        Quit();
    }

    public void Quit()
    {
        _quitting = true;
        _fanWatch?.Stop();
        _window?.Close(); // first: it notes where it was (saved just below), and the app looks gone at once
        _saveTimer?.Stop();
        _applyTimer?.Stop();
        try { Config.Save(); } catch (Exception e) { Log($"config save on exit failed: {e.Message}"); }
        Log("quit");
        // Each step has its own time limit; a slow one is logged, since a restart waits for all of them.
        void Step(string name, Action? a)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try { a?.Invoke(); } catch (Exception e) { Log($"quit: {name} failed: {e.Message}"); }
            if (sw.ElapsedMilliseconds > 1000) Log($"quit: {name} took {sw.ElapsedMilliseconds} ms");
        }
        Step("fans", Engine.Dispose); // hands every fan back to the hardware
        Step("lighting", Lighting is null ? null : Lighting.Dispose);
        Step("peripherals", Peripherals is null ? null : Peripherals.Dispose);
        Step("openrgb", Rgb is null ? null : Rgb.Dispose);
        Step("seiren", _seiren is null ? null : _seiren.Dispose);
        Step("sensors", Hub.Dispose);
        Log("quit: done");
        CrashGuard.End(Environment.ProcessId); // a clean exit: the watchdog lets it be
        _trayTimer?.Stop();
        _tray?.Dispose();
        Exit();
    }

    void Crash(Exception? e)
    {
        Log($"CRASH {e?.GetType().Name}: {e?.Message}");
        try { Engine?.ReleaseDriven(); } catch { }
        try
        {
            Directory.CreateDirectory(AppConfig.Folder);
            File.AppendAllText(Path.Combine(AppConfig.Folder, "crash.log"), $"{DateTime.Now:O}\n{e}\n\n");
        }
        catch { }
    }
}

sealed class Command(Action run) : System.Windows.Input.ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => run();
}
