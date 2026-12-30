using System.Diagnostics;

namespace RigControl.Core;

// ---------------------------------------------------------------- settings (saved in config.json)

public enum EffectKind { Static, Breathing, Rainbow, ColorCycle, Temperature, Off, AudioLevel, AudioSpectrum, AudioPulse }

public sealed class EffectSettings
{
    public EffectKind Kind { get; set; } = EffectKind.Rainbow;
    /// <summary>Hex colours. Static: one colour or a gradient; Breathing: cycles through them; Temperature: cold → hot.</summary>
    public List<string> Colors { get; set; } = ["#7C5CFF", "#00D4FF"];
    /// <summary>0..100.</summary>
    public double Speed { get; set; } = 50;
    /// <summary>0..100.</summary>
    public double Brightness { get; set; } = 100;
    /// <summary>Rainbow: the wave runs the other way.</summary>
    public bool Reverse { get; set; }
    /// <summary>Temperature: sensor id and the range mapped onto the colours.</summary>
    public string? Sensor { get; set; }
    public double ColdTemp { get; set; } = 35;
    public double HotTemp { get; set; } = 80;
    /// <summary>Audio effects: listen to a microphone instead of what the speakers play.</summary>
    public bool AudioInput { get; set; }
    /// <summary>Audio effects: the device to listen to (null = the Windows default).</summary>
    public string? AudioDevice { get; set; }
    /// <summary>Audio effects: 0..100, 50 = as measured.</summary>
    public double Sensitivity { get; set; } = 50;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsAudio => Kind is EffectKind.AudioLevel or EffectKind.AudioSpectrum or EffectKind.AudioPulse;
}

public enum LightingSource { Sync, Hardware, Off, Effect }

/// <summary>How an effect is laid over a device's LEDs.</summary>
public enum EffectLayout
{
    /// <summary>Each fan on its own where the controller reports its fans, otherwise across the device.</summary>
    Auto,
    /// <summary>Once across all the device's LEDs.</summary>
    Device,
    /// <summary>Each zone (header, channel) on its own.</summary>
    Zone,
    /// <summary>Each fan or strip on its own (the segments the controller reports), zones without them as a whole.</summary>
    Fan,
}

/// <summary>What one device does in a profile.</summary>
public sealed class DeviceLighting
{
    public LightingSource Source { get; set; } = LightingSource.Sync;
    /// <summary>Hardware: the device's own mode, by name, and its settings.</summary>
    public string? Mode { get; set; }
    public List<string> Colors { get; set; } = [];
    public uint? Speed { get; set; }
    public uint? Brightness { get; set; }
    public uint? Direction { get; set; }
    /// <summary>Own effect: what this device shows instead of the synced effect.</summary>
    public EffectSettings? Effect { get; set; }
    /// <summary>How the effect is laid over the LEDs (across the device, per zone or per fan).</summary>
    public EffectLayout Layout { get; set; } = EffectLayout.Auto;
    /// <summary>Synced effect: zones that do something else, by zone name. Zones not listed follow the effect.</summary>
    public Dictionary<string, ZoneLighting> Zones { get; set; } = [];
}

public enum ZoneSource { Sync, Color, Off, Leds }

/// <summary>One zone of a device that follows the synced effect: keep following it, one fixed colour, a colour per LED, or off.</summary>
public sealed class ZoneLighting
{
    public ZoneSource Source { get; set; } = ZoneSource.Sync;
    public string Color { get; set; } = "#FFFFFF";
    /// <summary>Each LED: colours from the zone's first LED on. LEDs past the end use <see cref="Color"/>.</summary>
    public List<string> Leds { get; set; } = [];
}

public sealed class LightingProfile
{
    public string Name { get; set; } = "Default";
    /// <summary>The effect every device set to <see cref="LightingSource.Sync"/> shows.</summary>
    public EffectSettings Sync { get; set; } = new();
    /// <summary>Per device, keyed by <see cref="IRgbTarget.Key"/>. Devices not listed follow the sync effect.</summary>
    public Dictionary<string, DeviceLighting> Devices { get; set; } = [];
}

public sealed class LightingConfig
{
    public bool Enabled { get; set; } = true;
    /// <summary>Every light goes dark while Windows is locked.</summary>
    public bool OffWhenLocked { get; set; }
    public string Active { get; set; } = "Default";
    public List<LightingProfile> Profiles { get; set; } = [new()];
    /// <summary>LED counts of addressable headers, by device key and zone name (hardware, so shared by all profiles).</summary>
    public Dictionary<string, Dictionary<string, int>> ZoneSizes { get; set; } = [];

    public LightingProfile Current => Profiles.FirstOrDefault(p => p.Name == Active) ?? Profiles.FirstOrDefault() ?? new();
}

// ---------------------------------------------------------------- devices

/// <summary>Anything RigControl can light: an OpenRGB device or a native one (Seiren V3).</summary>
public interface IRgbTarget
{
    string Key { get; }
    string Name { get; }
    /// <summary>Short tag that tells identical devices apart (serial tail or bus address).</summary>
    string Tag { get; }
    RgbDeviceType Type { get; }
    IReadOnlyList<RgbMode> Modes { get; }
    IReadOnlyList<RgbZone> Zones { get; }
    int LedCount { get; }
    /// <summary>Horizontal position of every LED, 0..1 (wave effects travel along it).</summary>
    float[] LedX { get; }
    /// <summary>What each LED is called, where the device says so: a keyboard names the key.</summary>
    IReadOnlyList<string> LedNames => [];
    /// <summary>Most frames per second this device should get (NZXT shares its USB link with fan control).</summary>
    int MaxFps { get; }
    /// <summary>What it's reached through: a target of the same key, link and LED count is the same device, still set up.</summary>
    object Link => this;
    void EnterDirect();
    void SetLeds(Rgb[] colors);
    void ApplyMode(int index, RgbMode mode);
}

sealed class OpenRgbTarget(OpenRgbClient client, RgbDevice dev) : IRgbTarget
{
    public RgbDevice Device => dev;
    public object Link => client;
    public string Key => dev.Key;
    public string Name => string.IsNullOrWhiteSpace(dev.DisplayName) ? dev.Name : dev.DisplayName;
    public string Tag => dev.Serial.Trim() is { Length: >= 4 } s ? s[^4..]
        : dev.Location.Split(' ', ',', '#').LastOrDefault(p => p.Length > 0) ?? "";
    public RgbDeviceType Type => dev.Type;
    public IReadOnlyList<RgbMode> Modes => dev.Modes;
    public IReadOnlyList<RgbZone> Zones => dev.Zones;
    public int LedCount => dev.Leds.Count;
    public float[] LedX { get; } = Layout(dev);
    public IReadOnlyList<string> LedNames => dev.Leds;
    // ponytail: fixed caps; per-device tuning if another controller turns out to choke on its own.
    public int MaxFps =>
        dev.Vendor.Contains("NZXT", StringComparison.OrdinalIgnoreCase) ? 10 // shares its USB link with fan control
        : dev.Location.StartsWith("I2C", StringComparison.OrdinalIgnoreCase) ? 15 // RAM/GPU: slow SMBus/I2C, can't keep up with 30
        : dev.Vendor.Contains("Philips", StringComparison.OrdinalIgnoreCase) ? 2 // a Hue bridge takes about ten commands a second, for all its lamps together
        : 30;

    public void EnterDirect()
    {
        if (dev.DirectModeIndex is int i and >= 0) client.UpdateMode(dev.Index, i, dev.Modes[i]);
    }

    public void SetLeds(Rgb[] colors) => client.UpdateLeds(dev.Index, colors);
    public void ApplyMode(int index, RgbMode mode) => client.UpdateMode(dev.Index, index, mode);

    static float[] Layout(RgbDevice dev)
    {
        var x = new float[dev.Leds.Count];
        foreach (var z in dev.Zones)
        {
            if (z.Matrix is { } m && z.MatrixWidth > 1)
            {
                for (int row = 0; row < z.MatrixHeight; row++)
                    for (int col = 0; col < z.MatrixWidth; col++)
                    {
                        var led = m[row * z.MatrixWidth + col];
                        if (led != uint.MaxValue && z.StartLed + led < x.Length) x[z.StartLed + led] = col / (float)(z.MatrixWidth - 1);
                    }
            }
            else
            {
                for (int i = 0; i < z.LedsCount && z.StartLed + i < x.Length; i++)
                    x[z.StartLed + i] = (z.StartLed + i) / (float)Math.Max(1, x.Length - 1);
            }
        }
        return x;
    }
}

sealed class SeirenTarget(SeirenV3 mic) : IRgbTarget
{
    static readonly RgbMode[] ModeList =
    [
        new() { Name = "Direct", Flags = ModeFlags.HasPerLedColor, ColorMode = ColorMode.PerLed },
        new() { Name = "Static", Flags = ModeFlags.HasModeSpecificColor | ModeFlags.HasBrightness, ColorsMin = 1, ColorsMax = 1, Colors = [new(124, 92, 255)], BrightnessMax = 100, Brightness = 100, ColorMode = ColorMode.ModeSpecific },
        new() { Name = "Breathing", Flags = ModeFlags.HasModeSpecificColor | ModeFlags.HasRandomColor | ModeFlags.HasBrightness, ColorsMin = 1, ColorsMax = 1, Colors = [new(0, 212, 255)], BrightnessMax = 100, Brightness = 100, ColorMode = ColorMode.ModeSpecific },
        new() { Name = "Spectrum Cycle", Flags = ModeFlags.HasBrightness, BrightnessMax = 100, Brightness = 100 },
        new() { Name = "Wave", Flags = ModeFlags.HasDirectionLR | ModeFlags.HasBrightness, BrightnessMax = 100, Brightness = 100 },
        new() { Name = "Off" },
    ];

    public SeirenV3 Mic => mic;
    public string Key => "native/razer-seiren-v3";
    public string Name => "Razer Seiren V3 Chroma";
    public string Tag => "";
    public RgbDeviceType Type => RgbDeviceType.Microphone;
    public IReadOnlyList<RgbMode> Modes => ModeList;
    // Two rings, checked on the mic (Checks --seiren): LEDs 0-5 go round the bottom ring, 6-9 round the top one.
    const int Bottom = 6, Top = SeirenV3.LedCount - Bottom;
    public IReadOnlyList<RgbZone> Zones { get; } =
    [
        new RgbZone { Name = "Bottom ring", Type = 1, StartLed = 0, LedsCount = Bottom, LedsMin = Bottom, LedsMax = Bottom },
        new RgbZone { Name = "Top ring", Type = 1, StartLed = Bottom, LedsCount = Top, LedsMin = Top, LedsMax = Top },
    ];
    public int LedCount => SeirenV3.LedCount;
    // Where each LED sits round its ring, as a clock (0 = 12 o'clock, going clockwise), so both rings show an effect
    // together: LEDs at the same spot get the same colour. Seen on the mic: LED 0 is at 6 o'clock (the front) and the
    // bottom ring goes clockwise to LED 5 at 4 o'clock; the top ring goes the other way, LED 6 at 12 o'clock and
    // LED 7 at 9 o'clock.
    public float[] LedX { get; } =
    [
        .. Enumerable.Range(0, Bottom).Select(i => (0.5f + i / (float)Bottom) % 1),
        .. Enumerable.Range(0, Top).Select(i => (1 - i / (float)Top) % 1),
    ];
    public int MaxFps => 30;

    public object Link => mic;
    public void EnterDirect() => mic.SetEffect(SeirenV3.Effect.Custom);
    public void SetLeds(Rgb[] colors) => mic.SetFrame(colors);

    public void ApplyMode(int index, RgbMode mode)
    {
        if (mode.Flags.HasFlag(ModeFlags.HasBrightness)) mic.SetBrightness((byte)(Math.Clamp(mode.Brightness, 0, 100) * 255 / 100));
        var color = mode.ColorMode == ColorMode.ModeSpecific && mode.Colors.Count > 0 ? mode.Colors[0] : (Rgb?)null;
        switch (mode.Name)
        {
            case "Static": mic.SetEffect(SeirenV3.Effect.Static, color ?? new(255, 255, 255)); break;
            case "Breathing": mic.SetEffect(SeirenV3.Effect.Breathing, color); break;
            case "Spectrum Cycle": mic.SetEffect(SeirenV3.Effect.Spectrum); break;
            case "Wave": mic.SetEffect(SeirenV3.Effect.Wave, waveDirection: (byte)(mode.Direction == 1 ? 2 : 1)); break;
            case "Off": mic.SetEffect(SeirenV3.Effect.None); break;
            default: mic.SetEffect(SeirenV3.Effect.Custom); break;
        }
    }
}

// ---------------------------------------------------------------- effects

public static class EffectMath
{
    static readonly Rgb[] HeatDefault = [new(0, 212, 255), new(124, 92, 255), new(255, 150, 60), new(255, 40, 70)];

    /// <summary>Seconds per cycle for a 0..100 speed: 10 s slowest, 1 s fastest.</summary>
    public static double Period(double speed) => 10 - 9 * Math.Clamp(speed, 0, 100) / 100;

    /// <summary>Renders one frame of an effect into <paramref name="output"/>.</summary>
    static readonly Rgb[] MeterDefault = [new(0, 220, 120), new(255, 210, 0), new(255, 40, 60)];

    public static void Render(EffectSettings e, double t, ReadOnlySpan<float> ledX, double? temp, Span<Rgb> output, AudioFrame? audio = null)
    {
        // Parsed on the stack: this runs per device on every frame.
        int n = e.Colors.Count;
        Span<Rgb> parsed = n <= 16 ? stackalloc Rgb[Math.Max(n, 1)] : new Rgb[n];
        parsed[0] = new Rgb(255, 255, 255); // no colours: white
        for (int i = 0; i < n; i++) parsed[i] = Rgb.Parse(e.Colors[i]);
        ReadOnlySpan<Rgb> colors = parsed, heat = n >= 2 ? parsed : HeatDefault;
        double p = Period(e.Speed), k = Math.Clamp(e.Brightness, 0, 100) / 100;
        if (e.IsAudio)
        {
            RenderAudio(e, colors, ledX, audio ?? AudioFrame.Silent, output, k);
            return;
        }
        for (int i = 0; i < output.Length; i++)
        {
            double x = i < ledX.Length ? ledX[i] : 0;
            Rgb c = e.Kind switch
            {
                EffectKind.Static => Gradient(colors, x),
                EffectKind.Breathing => colors[(int)(t / p) % colors.Length].Scale((1 - Math.Cos(2 * Math.PI * t / p)) / 2),
                EffectKind.Rainbow => Rgb.Hsv(360 * (e.Reverse ? x + t / p : x - t / p)),
                EffectKind.ColorCycle => Rgb.Hsv(360 * t / p),
                EffectKind.Temperature => Gradient(heat,
                    temp is double tv ? Math.Clamp((tv - e.ColdTemp) / Math.Max(1, e.HotTemp - e.ColdTemp), 0, 1) : 1), // no reading: show hot
                _ => default,
            };
            output[i] = c.Scale(k);
        }
    }

    /// <summary>Colour at <paramref name="f"/> (0..1) along evenly spaced stops.</summary>
    public static Rgb Gradient(ReadOnlySpan<Rgb> stops, double f)
    {
        if (stops.Length == 1) return stops[0];
        f = Math.Clamp(f, 0, 1) * (stops.Length - 1);
        int i = Math.Min((int)f, stops.Length - 2);
        return Rgb.Lerp(stops[i], stops[i + 1], f - i);
    }

    /// <summary>Paints zones that don't follow the synced effect over its frame (a fixed colour, a colour per LED, or off).</summary>
    public static void ApplyZones(Span<Rgb> frame, IReadOnlyList<RgbZone> zones, IReadOnlyDictionary<string, ZoneLighting>? settings)
    {
        if (settings is null || settings.Count == 0) return;
        foreach (var z in zones)
        {
            if (!settings.TryGetValue(z.Name, out var zl) || zl.Source == ZoneSource.Sync) continue;
            int start = Math.Clamp(z.StartLed, 0, frame.Length), end = Math.Clamp(z.StartLed + (int)z.LedsCount, start, frame.Length);
            if (zl.Source == ZoneSource.Leds)
            {
                var fill = Rgb.Parse(zl.Color);
                for (int i = start; i < end; i++) frame[i] = i - start < zl.Leds.Count ? Rgb.Parse(zl.Leds[i - start]) : fill;
                continue;
            }
            frame[start..end].Fill(zl.Source == ZoneSource.Color ? Rgb.Parse(zl.Color) : default);
        }
    }

    /// <summary>
    /// Where each LED sits along the effect (0..1) for a layout: once across the device, or starting over in each zone or
    /// each fan, so every fan shows the whole effect instead of one slice of it.
    /// </summary>
    public static float[] LayoutX(IRgbTarget target, EffectLayout layout)
    {
        bool hasFans = target.Zones.Any(z => z.Segments.Count > 1);
        if (layout == EffectLayout.Auto) layout = hasFans ? EffectLayout.Fan : EffectLayout.Device;
        if (layout == EffectLayout.Device) return target.LedX;
        var x = (float[])target.LedX.Clone();
        foreach (var z in target.Zones)
        {
            void Span(int start, int count)
            {
                for (int i = 0; i < count && start + i < x.Length; i++)
                    if (start + i >= 0) x[start + i] = count <= 1 ? 0 : i / (float)(count - 1);
            }
            Span(z.StartLed, (int)z.LedsCount);
            if (layout == EffectLayout.Fan)
                foreach (var s in z.Segments) Span(z.StartLed + (int)s.StartIndex, (int)s.LedsCount);
        }
        return x;
    }

    /// <summary>Sensitivity 0..100 as a gain: 50 = 1x, 0 = 0.25x, 100 = 4x.</summary>
    public static double Gain(double sensitivity) => Math.Pow(2, (Math.Clamp(sensitivity, 0, 100) - 50) / 25);

    static void RenderAudio(EffectSettings e, ReadOnlySpan<Rgb> colors, ReadOnlySpan<float> ledX, AudioFrame a, Span<Rgb> output, double k)
    {
        double gain = Gain(e.Sensitivity);
        bool custom = e.Colors.Count >= 2; // one colour: the level meter uses green→red, the spectrum a rainbow
        for (int i = 0; i < output.Length; i++)
        {
            double x = i < ledX.Length ? ledX[i] : 0;
            Rgb c;
            switch (e.Kind)
            {
                case EffectKind.AudioLevel:
                {
                    // A VU meter along the device: lit up to the level, the edge LED partly.
                    double level = Math.Clamp(a.Level * gain, 0, 1);
                    double lit = Math.Clamp((level - x) * 12 + 1, 0, 1);
                    c = Gradient(custom ? colors : (ReadOnlySpan<Rgb>)MeterDefault, x).Scale(lit);
                    break;
                }
                case EffectKind.AudioSpectrum:
                {
                    // Bass at one end, treble at the other; each LED as bright as its band.
                    double pos = x * (a.Bands.Length - 1);
                    int b = (int)pos;
                    double f = pos - b, v = b + 1 < a.Bands.Length ? a.Bands[b] * (1 - f) + a.Bands[b + 1] * f : a.Bands[^1];
                    c = (custom ? Gradient(colors, x) : Rgb.Hsv(300 * x)).Scale(Math.Clamp(v * gain, 0, 1));
                    break;
                }
                default: // AudioPulse
                {
                    // The whole device flashes on each beat, stepping through the colours; a glow follows the level.
                    var col = colors[a.Beats % colors.Length];
                    c = col.Scale(Math.Clamp(Math.Max(a.Beat, a.Level * gain * 0.3), 0, 1));
                    break;
                }
            }
            output[i] = c.Scale(k);
        }
    }

    /// <summary>Static frames never change; everything else animates.</summary>
    public static bool Animated(EffectSettings e) => e.IsAudio || e.Kind is EffectKind.Breathing or EffectKind.Rainbow or EffectKind.ColorCycle or EffectKind.Temperature;
}

// ---------------------------------------------------------------- engine

/// <summary>
/// Applies a lighting profile to every device and renders synced effects on its own thread.
/// The UI reads <see cref="Frames"/> for live previews.
/// </summary>
public sealed class LightingEngine : IDisposable
{
    readonly Func<string, double?> _temperature;
    // Owned by the lighting thread. Other threads hand changes over (the _new* fields) and the thread takes them at the
    // start of its next pass, so a pass that's busy talking to devices never keeps the UI waiting.
    List<IRgbTarget> _targets = [];
    LightingProfile _profile = new();
    bool _enabled = true;
    List<IRgbTarget>? _newTargets;
    sealed record NewSettings(LightingProfile Profile, bool Enabled);
    NewSettings? _newSettings;
    string? _newIdentify;
    volatile List<IRgbTarget> _latestTargets = [];
    readonly Dictionary<string, string> _applied = [];        // key -> what was last applied (to avoid resending)
    readonly Dictionary<string, (double at, Rgb[] frame)> _sent = [];
    readonly Thread _thread;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly ManualResetEventSlim _wake = new(false, 0); // no spinning before it sleeps: at 30 waits a second that took more processor time than all the rest
    volatile bool _stop;
    double _smoothTemp = double.NaN;
    readonly Dictionary<string, double> _smoothBySensor = [];
    readonly Dictionary<(string key, EffectLayout layout), float[]> _layouts = [];
    string? _identify;
    double _identifyUntil;

    /// <summary>Last frame per device (copy-on-write; safe to read from any thread).</summary>
    public IReadOnlyDictionary<string, Rgb[]> Frames { get; private set; } = new Dictionary<string, Rgb[]>();
    public IReadOnlyList<IRgbTarget> Targets => _latestTargets;
    public event Action? TargetsChanged;
    /// <summary>The effect clock. Previews use it so the app and the lights stay in step.</summary>
    public double Now => _clock.Elapsed.TotalSeconds;
    readonly AudioListener _audio = new();
    /// <summary>What the audio effects see right now (silent when no audio effect is active).</summary>
    public AudioFrame CurrentAudio => _audio.Current;

    /// <summary>The temperature the effect is using now (smoothed), when the effect is Temperature.</summary>
    volatile bool _dark;
    /// <summary>While set, every device RigControl lights is dark (Windows is locked); the profile comes back after.</summary>
    public bool Dark { get => _dark; set { _dark = value; _wake.Set(); } }

    public double? CurrentTemperature => double.IsNaN(_smoothTemp) ? null : _smoothTemp;

    public LightingEngine(Func<string, double?> temperature)
    {
        _temperature = temperature;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Lighting" };
        _thread.Start();
    }

    /// <summary>Whether a light and a device with settings are the same thing: by its USB ids, or by its name.</summary>
    public static bool SameDevice(IRgbTarget light, IPeripheral device)
    {
        var vendor = device.Key.Split('/') is ["razer" or "steelseries", { Length: 4 } pid] ? $"VID_{(device.Key[0] == 'r' ? "1532" : "1038")}&PID_{pid}" : null;
        static string Plain(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToUpperInvariant();
        return vendor is not null && light.Key.Contains(vendor, StringComparison.OrdinalIgnoreCase) || Plain(light.Name) == Plain(device.Name);
    }

    /// <summary>Every device the engine and native drivers offer, in a stable order.</summary>
    public static List<IRgbTarget> TargetsFrom(RgbEngine? engine, SeirenV3? seiren)
    {
        var list = new List<IRgbTarget>();
        if (engine?.Client is { } client) list.AddRange(engine.Devices.Select(d => (IRgbTarget)new OpenRgbTarget(client, d)));
        if (seiren is not null) list.Add(new SeirenTarget(seiren));
        return list;
    }

    public void SetTargets(IEnumerable<IRgbTarget> targets)
    {
        List<IRgbTarget> list = [.. targets];
        _latestTargets = list;
        Volatile.Write(ref _newTargets, list);
        TargetsChanged?.Invoke();
        _wake.Set();
    }

    /// <summary>Pulses one device bright white for 4 seconds so you can see which it is, then restores it.</summary>
    public void Identify(string key)
    {
        Volatile.Write(ref _newIdentify, key);
        _wake.Set();
    }

    /// <summary>Sends every device its colours again: something else changed them for a moment.</summary>
    public void Resend() { _resend = true; _wake.Set(); }
    volatile bool _resend;

    public void Apply(LightingConfig config)
    {
        var profile = Clone(config.Current);
        Volatile.Write(ref _newSettings, new NewSettings(profile, config.Enabled));
        // Listen only while an audio effect is lit (the microphone only when chosen; Windows shows it in use).
        // One source at a time: the synced effect's, else the first device's own audio effect.
        var s = profile.Sync.IsAudio ? profile.Sync
            : profile.Devices.Values.Where(d => d.Source == LightingSource.Effect).Select(d => d.Effect).FirstOrDefault(e => e?.IsAudio == true);
        _audio.Listen(config.Enabled && s is { IsAudio: true } ? (s.AudioInput, s.AudioDevice) : null);
        _wake.Set();
    }

    /// <summary>Takes the changes other threads handed over since the last pass (lighting thread only).</summary>
    void TakeChanges()
    {
        if (_resend) { _resend = false; _sent.Clear(); }
        if (Interlocked.Exchange(ref _newTargets, null) is { } targets)
        {
            // While OpenRGB detects, the list grows a few times: devices that were there already go on undisturbed.
            var same = targets.Where(n => _targets.Any(o => o.Key == n.Key && o.LedCount == n.LedCount && ReferenceEquals(o.Link, n.Link)))
                .Select(n => n.Key).ToHashSet();
            _targets = targets;
            _layouts.Clear();
            foreach (var gone in _applied.Keys.Where(k => !same.Contains(k)).ToList()) _applied.Remove(gone);
            foreach (var gone in _sent.Keys.Where(k => !same.Contains(k)).ToList()) _sent.Remove(gone);
        }
        if (Interlocked.Exchange(ref _newSettings, null) is { } s)
        {
            if (_enabled != s.Enabled)
            {
                // Back on: something else may have changed the devices meanwhile, so set them up again.
                _applied.Clear();
                _sent.Clear();
            }
            _profile = s.Profile;
            _enabled = s.Enabled;
        }
        if (Interlocked.Exchange(ref _newIdentify, null) is { } key)
        {
            _identify = key;
            _identifyUntil = _clock.Elapsed.TotalSeconds + 4;
            _applied.Remove(key); // forces Direct mode now, and the profile back afterwards
        }
    }

    static LightingProfile Clone(LightingProfile p) =>
        System.Text.Json.JsonSerializer.Deserialize<LightingProfile>(System.Text.Json.JsonSerializer.Serialize(p))!;

    void Loop()
    {
        double next = 0;
        bool precise = false;
        while (!_stop)
        {
            double fps = 0;
            try { fps = Tick(); } catch (Exception e) { AppConfig.Log?.Invoke($"lighting: {e.Message}"); }
            // Windows sleeps in ~16 ms steps by default, which turns 30 fps into 21: ask for 1 ms steps while animating.
            if (fps > 0 != precise)
            {
                precise = fps > 0;
                _ = precise ? timeBeginPeriod(1) : timeEndPeriod(1);
            }
            // A fixed beat rather than "tick, then sleep a frame": the time a tick takes doesn't slow the rate.
            double now = _clock.Elapsed.TotalSeconds;
            if (fps <= 0) next = now + 1;
            else if (now >= next) next = Math.Max(next + 1 / fps, now);
            _wake.Wait(TimeSpan.FromSeconds(Math.Max(0, next - now)));
            _wake.Reset();
        }
        if (precise) _ = timeEndPeriod(1);
    }

    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

    /// <summary>One pass over all devices. Returns the frame rate the fastest animated device needs (0 = none).</summary>
    double Tick()
    {
        TakeChanges();
        return Pass(_targets, _profile, _enabled);
    }

    double Pass(List<IRgbTarget> targets, LightingProfile profile, bool enabled)
    {
        if (_identify is not null && _clock.Elapsed.TotalSeconds > _identifyUntil)
        {
            _applied.Remove(_identify); // restore its profile setting (e.g. a hardware mode)
            _identify = null;
        }
        if (!enabled && _identify is null) return 0;

        double t = _clock.Elapsed.TotalSeconds, fps = 0;
        var sync = profile.Sync;
        double? temp = null;
        if (sync.Kind == EffectKind.Temperature && sync.Sensor is not null && _temperature(sync.Sensor) is double raw)
        {
            _smoothTemp = double.IsNaN(_smoothTemp) ? raw : _smoothTemp + (raw - _smoothTemp) * 0.15; // calm, no flicker
            temp = _smoothTemp;
        }

        var audioNow = _audio.Current;
        double? TempFor(EffectSettings e)
        {
            if (e == sync) return temp;
            if (e.Kind != EffectKind.Temperature || e.Sensor is null || _temperature(e.Sensor) is not double r) return null;
            var v = _smoothBySensor.TryGetValue(e.Sensor, out var prev) ? prev + (r - prev) * 0.15 : r;
            _smoothBySensor[e.Sensor] = v;
            return v;
        }
        var frames = new Dictionary<string, Rgb[]>(Frames);
        bool dark = _dark;
        foreach (var target in targets)
        {
            profile.Devices.TryGetValue(target.Key, out var dl);
            var source = dark ? LightingSource.Off : dl?.Source ?? LightingSource.Sync;
            bool identify = target.Key == _identify;
            if (!enabled && !identify) continue;
            try
            {
                if (!identify && source == LightingSource.Hardware && dl!.Mode is string name)
                {
                    ApplyHardware(target, dl, name);
                    frames[target.Key] = HardwarePreview(target, dl);
                    continue;
                }

                if (_applied.GetValueOrDefault(target.Key) != "direct")
                {
                    target.EnterDirect();
                    _applied[target.Key] = "direct";
                    _sent.Remove(target.Key);
                }

                // Slower devices take every 2nd or 3rd tick, and nothing is worked out for them in between;
                // the margin keeps a tick that lands a hair early from being skipped.
                var last = _sent.GetValueOrDefault(target.Key);
                if (last.frame is not null && t - last.at < 1.0 / target.MaxFps - 0.008)
                {
                    fps = Math.Max(fps, target.MaxFps); // come back for it
                    continue;
                }

                var frame = new Rgb[target.LedCount];
                if (identify) Array.Fill(frame, new Rgb(255, 255, 255).Scale(0.15 + 0.85 * Math.Abs(Math.Sin(t * Math.PI * 2))));
                var effect = source == LightingSource.Effect && dl?.Effect is { } own ? own : source == LightingSource.Sync ? sync : null;
                if (!identify && effect is not null)
                {
                    var layout = dl?.Layout ?? EffectLayout.Auto;
                    if (!_layouts.TryGetValue((target.Key, layout), out var x)) _layouts[(target.Key, layout)] = x = EffectMath.LayoutX(target, layout);
                    EffectMath.Render(effect, t, x, TempFor(effect), frame, effect.IsAudio ? audioNow : null);
                    EffectMath.ApplyZones(frame, target.Zones, dl?.Zones);
                }
                frames[target.Key] = frame;

                bool animated = identify || (effect is not null && EffectMath.Animated(effect));
                if (animated) fps = Math.Max(fps, target.MaxFps);
                // Send changes, and resend unchanged frames every few seconds in case a device reset.
                if (last.frame is null || t - last.at > 5 || !last.frame.AsSpan().SequenceEqual(frame))
                {
                    target.SetLeds(frame);
                    _sent[target.Key] = (t, frame);
                }
            }
            catch (Exception e) { AppConfig.Log?.Invoke($"lighting {target.Name}: {e.Message}"); }
        }
        Frames = frames;
        return fps;
    }

    void ApplyHardware(IRgbTarget target, DeviceLighting dl, string modeName)
    {
        var signature = $"hw:{modeName}:{string.Join(',', dl.Colors)}:{dl.Speed}:{dl.Brightness}:{dl.Direction}";
        if (_applied.GetValueOrDefault(target.Key) == signature) return;
        int index = target.Modes.ToList().FindIndex(m => m.Name == modeName);
        if (index < 0) return;
        var src = target.Modes[index];
        var mode = new RgbMode
        {
            Name = src.Name, Flags = src.Flags, SpeedMin = src.SpeedMin, SpeedMax = src.SpeedMax,
            BrightnessMin = src.BrightnessMin, BrightnessMax = src.BrightnessMax, ColorsMin = src.ColorsMin, ColorsMax = src.ColorsMax,
            Speed = dl.Speed ?? src.Speed, Brightness = dl.Brightness ?? src.Brightness, Direction = dl.Direction ?? src.Direction,
            ColorMode = src.ColorMode, Colors = [.. src.Colors],
        };
        if (dl.Colors.Count > 0 && src.Flags.HasFlag(ModeFlags.HasModeSpecificColor))
        {
            mode.ColorMode = ColorMode.ModeSpecific;
            mode.Colors = [.. dl.Colors.Take((int)Math.Max(1, src.ColorsMax)).Select(Rgb.Parse)];
        }
        target.ApplyMode(index, mode);
        _applied[target.Key] = signature;
        _sent.Remove(target.Key);
    }

    static Rgb[] HardwarePreview(IRgbTarget target, DeviceLighting dl)
    {
        var colors = dl.Colors.Count > 0 ? dl.Colors.Select(Rgb.Parse).ToArray() : [new Rgb(90, 90, 110)];
        return [.. Enumerable.Range(0, target.LedCount).Select(i => EffectMath.Gradient(colors, target.LedX.ElementAtOrDefault(i)))];
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join(2000);
        _audio.Dispose();
    }
}
