using System.Diagnostics;
using HidSharp;

namespace RigControl.Core;

/// <summary>
/// A setting particular to one kind of device, drawn by the device page as it's described: a switch, a list of choices
/// or a slider. Its value is a whole number: 0/1, the choice's place in the list, or the slider's value. It's shown
/// only while the device reports a value for it (-1: there, but not set to any of the choices).
/// </summary>
public sealed record ExtraSetting
{
    /// <summary>Kept in the saved settings, so it never changes.</summary>
    public string Id { get; init; } = "";
    /// <summary>The heading it's shown under.</summary>
    public string Group { get; init; } = "";
    public string Label { get; init; } = "";
    /// <summary>The choices (empty: a switch, or a slider when Max is above Min).</summary>
    public string[] Choices { get; init; } = [];
    public int Min { get; init; }
    public int Max { get; init; }
    public string Unit { get; init; } = "";
    /// <summary>
    /// Also changed elsewhere (Windows, a dial, a monitor's own buttons) and remembered there: set once, never saved, so an
    /// old value doesn't come back over a newer one.
    /// </summary>
    public bool Live { get; init; }
    /// <summary>What to ask before a choice is sent, when it can't be taken back (null: nothing).</summary>
    public string? Confirm { get; init; }
    /// <summary>Picking one brings up settings kept in the device, so what RigControl saved for it is forgotten, except <see cref="Host"/> ones.</summary>
    public bool Loads { get; init; }
    /// <summary>Done by RigControl itself, not kept in the device.</summary>
    public bool Host { get; init; }
    /// <summary>A setting of this one key (its HID usage), changed by picking the key in the drawing (see <see cref="PeripheralCaps.Keys"/>).</summary>
    public byte? Key { get; init; }
}

/// <summary>What a device can do. Anything null/false isn't offered for that device.</summary>
public sealed class PeripheralCaps
{
    public int DpiMin { get; init; } = 100;
    public int DpiMax { get; init; }
    public int DpiStep { get; init; } = 50;
    public bool Dpi => DpiMax > 0;
    public int MaxStages { get; init; }
    /// <summary>The USB ids of a microphone whose input can be shown live.</summary>
    public (int Vid, int Pid)? InputMeter { get; init; }
    /// <summary>False when only the mouse's own DPI button can switch the active stage.</summary>
    public bool StageSelectable { get; init; } = true;
    public int[] PollRates { get; init; } = [];
    public bool SleepTimeout { get; init; }
    public int SleepMinSeconds { get; init; } = 60;
    public int SleepMaxSeconds { get; init; } = 900;
    public bool LowBatteryThreshold { get; init; }
    public bool Battery { get; init; }
    public bool Charging { get; init; }

    // Mouse scroll wheel (Razer Basilisk V3)
    /// <summary>The wheel switches between tactile (notched) and free spin.</summary>
    public bool ScrollFreeSpin { get; init; }
    public bool ScrollAcceleration { get; init; }
    /// <summary>Smart Reel: a fast flick frees the wheel by itself, and it goes back to tactile when it slows.</summary>
    public bool SmartReel { get; init; }

    // Laptops (Razer Blade)
    /// <summary>Performance modes, by name (empty = none). Settings use the index.</summary>
    public string[] PerformanceModes { get; init; } = [];
    /// <summary>The mode in which CPU and GPU boost can be chosen (-1 = none).</summary>
    public int BoostMode { get; init; } = -1;
    public string[] CpuBoostLevels { get; init; } = [];
    public string[] GpuBoostLevels { get; init; } = [];
    /// <summary>The fixed fan speeds the laptop accepts, in RPM (0 = no fixed speed).</summary>
    public int FanRpmMin { get; init; }
    public int FanRpmMax { get; init; }
    /// <summary>The mode in which a fixed fan speed can be set.</summary>
    public int FixedFanMode { get; init; }
    /// <summary>Stops charging at 80 % to make the battery last.</summary>
    public bool BatteryCare { get; init; }

    // Headsets
    public bool Sidetone { get; init; }
    public int InactiveMaxMinutes { get; init; }
    /// <summary>The auto-off times it takes, in minutes (empty = any up to the maximum; 0 = never).</summary>
    public int[] InactiveChoices { get; init; } = [];
    public bool Lights { get; init; }
    public bool VoicePrompts { get; init; }
    public bool RotateToMute { get; init; }
    public bool MicVolume { get; init; }
    public bool Anc { get; init; }
    public bool Chatmix { get; init; }
    /// <summary>Names of the built-in EQ presets (empty = none).</summary>
    public string[] EqPresets { get; init; } = [];

    // Keyboards with adjustable switches
    /// <summary>The actuation depths (mm) the keyboard offers, shallow to deep (empty = not adjustable).</summary>
    public double[] ActuationMm { get; init; } = [];
    /// <summary>Actuation is kept in the keyboard's own profile, not just until it's unplugged.</summary>
    public bool ActuationStored { get; init; }
    public bool RapidTrigger { get; init; }
    /// <summary>The keyboard's own Windows-key lock (game mode).</summary>
    public bool GameMode { get; init; }
    /// <summary>Switches tuned for gaming or for typing (Razer Huntsman V2).</summary>
    public bool KeyswitchOptimization { get; init; }
    /// <summary>F1–F12 can be swapped with their media/special functions.</summary>
    public bool FnSwap { get; init; }
    /// <summary>Keyboard backlight brightness (0–100 %).</summary>
    public bool Backlight { get; init; }

    // On-board lighting a device sets itself (VIA keyboards); null = none
    public string? Lighting { get; init; }
    public bool LightingEffects { get; init; }
    public bool LightingSpeed { get; init; }
    public bool LightingColor { get; init; }

    /// <summary>The keyboard's drawing (empty: no key has settings of its own).</summary>
    public KeyCap[] Keys { get; init; } = [];

    /// <summary>Settings particular to this device.</summary>
    public ExtraSetting[] Extras { get; init; } = [];
}

/// <summary>What the device reports right now (null = unknown or not supported).</summary>
public sealed record PeripheralState
{
    public int? Dpi { get; init; }
    public List<int>? Stages { get; init; }
    public int? ActiveStage { get; init; }
    public int? PollRate { get; init; }
    public int? SleepSeconds { get; init; }
    public int? LowBatteryPercent { get; init; }
    public int? BatteryPercent { get; init; }
    public bool? Charging { get; init; }
    public bool? ScrollFreeSpin { get; init; }
    public bool? ScrollAcceleration { get; init; }
    public bool? SmartReel { get; init; }
    public int? Performance { get; init; }
    public int? CpuBoost { get; init; }
    public int? GpuBoost { get; init; }
    /// <summary>0 = the laptop sets its fans itself.</summary>
    public int? FanRpm { get; init; }
    public bool? BatteryCare { get; init; }
    /// <summary>Headsets: false when the headset is off or out of range (the dongle is still there).</summary>
    public bool? Connected { get; init; }
    public int? Sidetone { get; init; }
    public int? Chatmix { get; init; }
    public bool? MicMuted { get; init; }
    public double? ActuationMm { get; init; }
    public bool? RapidTrigger { get; init; }
    public bool? GameMode { get; init; }
    public bool? KeyswitchGaming { get; init; }
    public bool? FnSwap { get; init; }
    public int? Backlight { get; init; }
    public int? LightBrightness { get; init; }
    public int? LightEffect { get; init; }
    public int? LightSpeed { get; init; }
    public int? LightHue { get; init; }
    public int? LightSaturation { get; init; }
    public int? InactiveMinutes { get; init; }
    public int? EqPreset { get; init; }
    /// <summary>The device's extra settings by id; one it doesn't answer for is left out.</summary>
    public Dictionary<string, int>? Extras { get; init; }

    /// <summary>The same values (a record compares lists by reference, and these are read afresh each time).</summary>
    public bool SameAs(PeripheralState o) =>
        this with { Stages = null, Extras = null } == o with { Stages = null, Extras = null }
        && (Stages ?? []).SequenceEqual(o.Stages ?? [])
        && (Extras?.Count ?? 0) == (o.Extras?.Count ?? 0) && (Extras ?? []).All(e => o.Extras!.TryGetValue(e.Key, out var v) && v == e.Value);
}

/// <summary>Settings saved per device; only the ones set are applied.</summary>
public sealed class PeripheralSettings
{
    public int? Dpi { get; set; }
    public List<int>? Stages { get; set; }
    public int? ActiveStage { get; set; }
    public int? PollRate { get; set; }
    public int? SleepSeconds { get; set; }
    public int? LowBatteryPercent { get; set; }
    /// <summary>True: free spin; false: tactile.</summary>
    public bool? ScrollFreeSpin { get; set; }
    public bool? ScrollAcceleration { get; set; }
    public bool? SmartReel { get; set; }

    // Laptops: indexes into the caps' lists
    public int? Performance { get; set; }
    public int? CpuBoost { get; set; }
    public int? GpuBoost { get; set; }
    /// <summary>A fixed fan speed in RPM; 0 = the laptop sets its fans itself.</summary>
    public int? FanRpm { get; set; }
    public bool? BatteryCare { get; set; }

    // Headsets
    public int? Sidetone { get; set; }
    public int? InactiveMinutes { get; set; }
    public bool? Lights { get; set; }
    public bool? VoicePrompts { get; set; }
    public bool? RotateToMute { get; set; }
    public int? MicVolume { get; set; }
    public int? EqPreset { get; set; }
    /// <summary>0 off, 1 noise cancelling, 2 ambient.</summary>
    public int? Anc { get; set; }

    // Keyboards: one actuation depth for every analog key that has none of its own in Extras
    public double? ActuationMm { get; set; }
    public bool? RapidTrigger { get; set; }
    public bool? GameMode { get; set; }
    /// <summary>True: switches tuned for gaming; false: for typing.</summary>
    public bool? KeyswitchGaming { get; set; }
    /// <summary>True: F1–F12 do their special functions; hold Fn for the F-keys.</summary>
    public bool? FnSwap { get; set; }
    /// <summary>Keyboard backlight, 0–100 %.</summary>
    public int? Backlight { get; set; }

    // On-board lighting (0–255 each; effect 0 = off)
    public int? LightBrightness { get; set; }
    public int? LightEffect { get; set; }
    public int? LightSpeed { get; set; }
    public int? LightHue { get; set; }
    public int? LightSaturation { get; set; }

    /// <summary>Extra settings by id (see <see cref="ExtraSetting"/>).</summary>
    public Dictionary<string, int>? Extras { get; set; }

    static readonly (System.Reflection.PropertyInfo setting, System.Reflection.PropertyInfo? state)[] Plain =
        [.. typeof(PeripheralSettings).GetProperties().Where(p => p.CanWrite && p.Name != nameof(Extras)).Select(p => (p, typeof(PeripheralState).GetProperty(p.Name)))];

    /// <summary>
    /// Whatever <paramref name="from"/> sets and <paramref name="to"/> doesn't gets the value the device had (<paramref name="before"/>),
    /// since leaving a setting out leaves the device as it is. One the device doesn't report keeps the value from <paramref name="from"/>.
    /// </summary>
    public static void FillMissing(Dictionary<string, PeripheralSettings> to, Dictionary<string, PeripheralSettings> from, IReadOnlyDictionary<string, PeripheralState> before)
    {
        foreach (var (key, set) in from)
        {
            var was = before.GetValueOrDefault(key);
            if (!to.TryGetValue(key, out var other)) to[key] = other = new();
            foreach (var (setting, state) in Plain)
            {
                if (setting.GetValue(set) is not { } value || setting.GetValue(other) is not null) continue;
                value = was is null ? value : state?.GetValue(was) ?? value;
                setting.SetValue(other, value is List<int> list ? new List<int>(list) : value);
            }
            foreach (var (id, value) in set.Extras ?? [])
                (other.Extras ??= []).TryAdd(id, was?.Extras?.GetValueOrDefault(id, -1) is >= 0 and var old ? old : value);
        }
    }
}

/// <summary>A mouse, headset or other device whose settings RigControl can change.</summary>
public interface IPeripheral : IDisposable
{
    /// <summary>Stable id for saved settings, e.g. "razer/0084".</summary>
    string Key { get; }
    string Name { get; }
    /// <summary>Mouse, Headset, Keyboard…</summary>
    string Kind { get; }
    /// <summary>Where the device support comes from, shown to the user, e.g. "Razer protocol · device data from openrazer".</summary>
    string Source { get; }
    PeripheralCaps Caps { get; }
    PeripheralState Read();
    /// <summary>Applies the settings that differ from <paramref name="current"/>.</summary>
    void Apply(PeripheralSettings settings, PeripheralState current);
}

/// <summary>
/// Finds supported peripherals, keeps their state fresh (battery every 30 s), applies saved settings when a device
/// appears and whenever settings change. One background thread owns all device I/O.
/// </summary>
public sealed class PeripheralHub : IDisposable
{
    readonly Func<Dictionary<string, PeripheralSettings>> _settings;
    readonly object _lock = new();
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly Stopwatch _clock = Stopwatch.StartNew();
    volatile bool _stop, _rescan = true, _reapply;
    List<IPeripheral> _devices = [];
    Dictionary<string, PeripheralState> _states = [];

    public IReadOnlyList<IPeripheral> Devices { get { lock (_lock) return [.. _devices]; } }
    public IReadOnlyDictionary<string, PeripheralState> States { get { lock (_lock) return new Dictionary<string, PeripheralState>(_states); } }
    public event Action? Changed;
    /// <summary>
    /// The DPI, active stage or game mode changed on the device itself (its DPI button, Fn+F10), not from RigControl: the owner should
    /// take it into the saved settings, or the next re-apply would undo the button press. Raised on the hub thread.
    /// </summary>
    public event Action<string, PeripheralState>? ChangedOnDevice;

    /// <summary>
    /// A device now uses another of the configs kept in it (see <see cref="ExtraSetting.Loads"/>): the app forgets what it saved
    /// for the last one. Raised on the hub thread.
    /// </summary>
    public event Action<string>? ConfigSwitched;
    int _watchers;
    readonly Dictionary<string, PeripheralState> _lastRead = [];

    /// <summary>While someone watches (the Devices page is open), read every second so changes made on the device itself
    /// (pressing the DPI button) show up almost at once. Otherwise every 30 s.</summary>
    public void Watch(bool on)
    {
        Interlocked.Add(ref _watchers, on ? 1 : -1);
        _wake.Set();
    }

    public PeripheralHub(Func<Dictionary<string, PeripheralSettings>> settings)
    {
        _settings = settings;
        DeviceList.Local.Changed += (_, _) => { _rescan = true; _wake.Set(); }; // plugged in / out
        _thread = new Thread(Loop) { IsBackground = true, Name = "Peripherals" };
        _thread.Start();
    }

    /// <summary>Looks for devices again now (plugging one in already does this by itself).</summary>
    public void Rescan()
    {
        _rescan = true;
        _wake.Set();
    }

    /// <summary>Call after the user changed a device's settings.</summary>
    public void SettingsChanged()
    {
        _reapply = true;
        _wake.Set();
    }

    readonly Dictionary<(string key, string id), int> _once = [];
    /// <summary>Sets a <see cref="ExtraSetting.Live"/> setting, without saving it. While a slider is dragged only the latest value is sent.</summary>
    public void SetOnce(string key, string id, int value)
    {
        lock (_once) _once[(key, id)] = value;
        _wake.Set();
    }

    /// <summary>Sends what's waiting for <see cref="SetOnce"/>; true if there was anything.</summary>
    bool SendOnce()
    {
        KeyValuePair<(string key, string id), int>[] waiting;
        lock (_once) { waiting = [.. _once]; _once.Clear(); }
        foreach (var w in waiting)
            if (Devices.FirstOrDefault(d => d.Key == w.Key.key) is { } device)
                try { device.Apply(new() { Extras = new() { [w.Key.id] = w.Value } }, device.Read()); }
                catch (Exception e) { AppConfig.Log?.Invoke($"peripheral {device.Name}: {e.Message}"); }
        return waiting.Length > 0;
    }

    string _interfaces = "";

    void Loop()
    {
        double lastPoll = -1e9;
        while (!_stop)
        {
            try
            {
                if (_rescan)
                {
                    _rescan = false;
                    Thread.Sleep(500); // let a newly plugged device settle
                    Discover();
                }
                bool sent = SendOnce();
                lock (_once) if (_once.Count > 0) continue; // still being dragged: reading now would show an older value
                bool poll = sent || _clock.Elapsed.TotalSeconds - lastPoll > (Volatile.Read(ref _watchers) > 0 ? 1 : 30);
                if (_reapply || poll)
                {
                    bool apply = _reapply;
                    _reapply = false;
                    lastPoll = _clock.Elapsed.TotalSeconds;
                    Refresh(apply);
                }
            }
            catch (Exception e) { AppConfig.Log?.Invoke($"peripherals: {e.Message}"); }
            _wake.WaitOne(TimeSpan.FromSeconds(Volatile.Read(ref _watchers) > 0 ? 1 : 5));
        }
    }

    void Discover()
    {
        var found = new List<IPeripheral>();
        if (Demo.On) found.AddRange(Demo.Peripherals()); else {
        found.AddRange(RazerMouse.FindAll());
        found.AddRange(RazerKeyboard.FindAll());
        found.AddRange(RazerLaptop.FindAll());
        found.AddRange(RazerHeadset.FindAll());
        found.AddRange(RazerMicrophone.FindAll());
        found.AddRange(RazerGamepad.FindAll());
        found.AddRange(RazerGear.FindAll());
        found.AddRange(RazerSerial.FindAll());
        found.AddRange(Webcam.FindAll());
        found.AddRange(DesktopMonitor.FindAll());
        found.AddRange(HeadsetControlDevice.FindAll());
        found.AddRange(LogitechDevice.FindAll());
        found.AddRange(SteelSeriesKeyboard.FindAll());
        found.AddRange(SteelSeriesGear.FindAll());
        found.AddRange(ViaKeyboard.FindAll());
        found.AddRange(SteelSeriesMouse.FindAll());
        found.AddRange(AsusMouse.FindAll());
        found.AddRange(LogitechHidpp10Mouse.FindAll());
        }

        List<IPeripheral> old;
        lock (_lock)
        {
            old = _devices;
            // Keep open devices that are still there; their keys are stable.
            var keep = old.Where(o => found.Any(f => f.Key == o.Key)).ToList();
            foreach (var f in found.Where(f => keep.Any(k => k.Key == f.Key))) f.Dispose();
            var added = found.Where(f => keep.All(k => k.Key != f.Key)).ToList();
            foreach (var o in old.Except(keep)) o.Dispose();
            _devices = [.. keep, .. added];
            if (added.Count > 0 || keep.Count != old.Count)
                AppConfig.Log?.Invoke($"peripherals: {string.Join(", ", _devices.Select(d => d.Name))}");
            if (added.Count > 0) _reapply = true; // new device: apply its saved settings
        }
        Refresh(_reapply);
        _reapply = false;
    }

    static bool StillIn(IPeripheral d, string loads, int config)
    {
        Thread.Sleep(250);
        return d.Read().Extras?.GetValueOrDefault(loads, -1) == config;
    }

    void Refresh(bool apply)
    {
        // Cameras, monitors and serial ports come and go without HidSharp noticing.
        if (!Demo.On && DeviceInterfaces.Snapshot() is var now && now != _interfaces)
        {
            if (_interfaces != "") _rescan = true;
            _interfaces = now;
        }
        var saved = _settings();
        var states = new Dictionary<string, PeripheralState>();
        foreach (var d in Devices)
        {
            try
            {
                var state = d.Read();
                // A headset that was off gets what was changed meanwhile when it's back.
                bool back = state.Connected == true && _lastRead.TryGetValue(d.Key, out var was) && was.Connected == false;
                // Another of the configs kept in the device came up: what was saved for the last one doesn't belong to it.
                if (d.Caps.Extras.FirstOrDefault(e => e.Loads)?.Id is { } loads && state.Extras is { } x && x.GetValueOrDefault(loads, -1) is >= 0 and var config
                    && _lastRead.TryGetValue(d.Key, out var before) && before.Extras?.GetValueOrDefault(loads, config) is int old && old != config)
                {
                    // Another program talking to the device can mix up one answer, and what's saved would be gone for nothing:
                    // only a config read three times in a row counts.
                    if (!StillIn(d, loads, config) || !StillIn(d, loads, config))
                    {
                        AppConfig.Log?.Invoke($"peripheral {d.Name}: read as in config {config + 1} once, not again; ignored");
                        states[d.Key] = before;
                        _reapply |= apply;
                        continue;
                    }
                    ConfigSwitched?.Invoke(d.Key);
                }
                else if ((apply || back) && saved.TryGetValue(d.Key, out var s))
                {
                    d.Apply(s, state);
                    state = d.Read();
                }
                // Between two plain reads only the user, on the device, can have changed the DPI or stage.
                else if (_lastRead.TryGetValue(d.Key, out var last)
                         && ((state.Dpi is not null && (state.Dpi != last.Dpi || state.ActiveStage != last.ActiveStage))
                             || (state.GameMode is not null && last.GameMode is not null && state.GameMode != last.GameMode)))
                {
                    ChangedOnDevice?.Invoke(d.Key, state);
                }
                _lastRead[d.Key] = state;
                states[d.Key] = state;
            }
            catch (Exception e) { AppConfig.Log?.Invoke($"peripheral {d.Name}: {e.Message}"); }
        }
        lock (_lock) _states = states;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join(3000);
        foreach (var d in Devices) d.Dispose();
    }
}
