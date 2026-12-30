namespace RigControl.Core;

/// <summary>
/// Made-up hardware for screenshots and demos: fans, sensors, a mouse, a headset, a keyboard and RGB devices with
/// generic names and no serials. Only the UI-test build can switch it on (RIGCONTROL_DEMO=1); nothing real is touched.
/// </summary>
public static class Demo
{
    public static bool On { get; set; }
    /// <summary>Another PC to show: "air" (no liquid cooling), "many" (14 fans, 7 curves) "full" (12 fans, a tower cooler with two of them) or "wait" (the same, four with names that say nothing).
    /// "live": the fans in fans.txt in the settings folder, one name a line (! before it: not connected), read again at every rescan; "nogpu" and "liquid" on a line of their own.</summary>
    public static string Variant { get; set; } = "";

    static readonly DateTime Start = DateTime.UtcNow;
    static double T => (DateTime.UtcNow - Start).TotalSeconds;

    // ---------------- Fans and sensors
    class DemoFan(string id, string name, string device, double rpmAtFull) : FanChannel(id, name, device)
    {
        double _duty = 45;
        bool _spinning = true;
        public bool On = true;
        public override void Set(float percent) => _duty = percent;
        public override void Release() { }
        public virtual void Tick()
        {
            Duty = (float)_duty;
            // like a real fan: it stops below 14% and needs 22% to start again
            _spinning = _duty >= (_spinning ? 14 : 22);
            Rpm = _spinning ? (float)(_duty / 100 * rpmAtFull + Math.Sin(T * 1.3 + rpmAtFull) * 12) : 0;
            Connected = On; if (!On) Rpm = 0;
        }
    }

    /// <summary>A graphics card's fan. RIGCONTROL_CARD: "stopped" (it stands still by itself), "refuses" (takes no speed), "ties" (drives both fans as one), "reads" (can't be set).</summary>
    sealed class DemoCard(string id, string name) : DemoFan(id, name, "Graphics card", 3200)
    {
        static readonly string Is = Environment.GetEnvironmentVariable("RIGCONTROL_CARD") ?? "";
        static float? _tied;
        float? _set; double _at = Is == "stopped" ? 0 : 38;
        public override double Min => 30;
        public override string? ReadOnly => Is == "reads" ? "The card's driver only reports this fan's speed. It can't be set from here." : null;
        public override void Set(float percent) { if (Is != "refuses") _tied = _set = Math.Clamp(percent, 30, 100); }
        public override void Release() => _tied = _set = null;
        public override void Tick()
        {
            double to = (Is == "ties" ? _tied : _set) ?? (Is == "stopped" ? 0 : 38);
            _at += Math.Clamp(to - _at, -6, 6); Duty = (float)to; Rpm = _at < 15 ? 0 : (float)(_at * 32); Connected = null;
        }
    }

    static IEnumerable<(TempSensor sensor, double baseTemp, double swing, double period)> Temps => Variant == "live" ? AllTemps.Where(t => !(Told("nogpu") && t.sensor.Id.Contains("gpu")) && (t.sensor.Name != "Liquid" || Told("liquid"))) : Variant is "air" or "full" or "wait" ? AllTemps.Where(t => t.sensor.Name != "Liquid") : AllTemps;
    static readonly List<(TempSensor sensor, double baseTemp, double swing, double period)> AllTemps =
    [
        (new("/demo/cpu/temperature/0", "CPU Package", "CPU"), 52, 9, 47),
        (new("/demo/cpu/temperature/1", "Core Max", "CPU"), 55, 10, 47),
        (new("/demo/gpu/temperature/0", "GPU Core", "Graphics card"), 47, 7, 61),
        (new("/demo/gpu/temperature/1", "GPU Hot Spot", "Graphics card"), 58, 8, 61),
        (new("/demo/lpc/temperature/0", "System", "Motherboard"), 34, 2, 90),
        (new("/demo/lpc/temperature/1", "VRM", "Motherboard"), 46, 4, 75),
        (new("/demo/liquid/temperature/0", "Liquid", "AIO cooler"), 31, 1.5, 120),
        (new("/demo/nvme/temperature/0", "Composite", "NVMe SSD"), 39, 3, 100),
    ];

    static List<DemoFan> Fans => Variant switch { "air" => AirFans, "many" => ManyFans, "full" or "wait" => FullFans, "live" => LiveFans, _ => UsualFans };
    static readonly List<DemoFan> AirFans = [new("/demo/fan/0", "CPU fan", "Motherboard", 1900), new("/demo/fan/4", "Front 1", "Fan hub", 1500), new("/demo/fan/5", "Front 2", "Fan hub", 1500), new("/demo/fan/7", "Rear", "Motherboard", 1400)];
    static readonly List<DemoFan> ManyFans = [.. Usual(), new DemoCard("/demo/gpu/fan/1", "GPU Fan 1"), .. Enumerable.Range(8, 5).Select(i => new DemoFan($"/demo/fan/{i}", $"Fan #{i} on the second controller", "Fan hub 2", 1500))];
    static string[] _lines = []; static List<DemoFan> LiveFans = [];
    static bool Told(string word) => _lines.Contains(word);
    static string LivePath => Path.Combine(AppConfig.Folder, "fans.txt");
    static void ReadLive(bool open)
    {
        try { _lines = File.Exists(LivePath) ? File.ReadAllLines(LivePath) : []; } catch (IOException) { return; } // being written
        var fans = _lines.Where(l => l.Length > 0 && l is not ("nogpu" or "liquid")).Select(l => (name: l.TrimStart('!'), on: l[0] != '!')).ToList();
        if (open) LiveFans = [.. fans.Select(f => f.name.StartsWith("GPU") ? new DemoCard($"/demo/gpu/fan/{f.name}", f.name) : new DemoFan($"/demo/fan/{f.name}", f.name, "Fan hub", 2300))];
        foreach (var f in LiveFans) f.On = !fans.Any(x => !x.on && x.name == f.Name);
    }
    static readonly string[] FullNames = ["CPU Front", "CPU Back", "Bottom Front", "Bottom Mid", "Bottom Back", "Exhaust fan", "Front Top", "Front Mid", "Front Bottom", "Top Back", "Top Front", "Top Mid"];
    static readonly List<DemoFan> FullFans =
    [
        .. FullNames.Select((n, i) => new DemoFan($"/demo/fan/{i}", Variant == "wait" && (i is 2 or 3 or 9 or 10) ? $"Fan #{i}" : n, i is 0 or 1 or 5 ? "Motherboard" : $"Fan hub {1 + i / 4}", 2300 + i * 23 % 60)),
        new DemoCard("/demo/gpu/fan/1", "GPU Fan 1"), new DemoCard("/demo/gpu/fan/2", "GPU Fan 2"),
    ];
    static readonly List<DemoFan> UsualFans = Usual();
    static List<DemoFan> Usual() =>
    [
        new("/demo/fan/0", "CPU fan", "Motherboard", 1900),
        new("/demo/fan/1", "Pump", "AIO cooler", 2800),
        new("/demo/fan/2", "Radiator 1", "AIO cooler", 1700),
        new("/demo/fan/3", "Radiator 2", "AIO cooler", 1700),
        new("/demo/fan/4", "Front 1", "Fan hub", 1500),
        new("/demo/fan/5", "Front 2", "Fan hub", 1500),
        new("/demo/fan/6", "Front 3", "Fan hub", 1500),
        new("/demo/fan/7", "Rear", "Motherboard", 1400),
    ];

    internal static void Fill(HardwareHub hub)
    {
        if (Variant == "live") ReadLive(open: true);
        hub.Temps.AddRange(Temps.Select(t => t.sensor));
        hub.Fans.AddRange(Fans);
        Tick();
    }

    internal static void Tick()
    {
        if (Variant == "live") ReadLive(open: false);
        foreach (var (s, b, swing, period) in Temps) s.Value = (float)(b + swing * Math.Sin(T * 2 * Math.PI / period));
        foreach (var f in Fans) f.Tick();
    }

    /// <summary>A config that puts the demo fans on curves, so the dashboard looks like a set-up PC.</summary>
    public static AppConfig Config()
    {
        var c = UsualConfig();
        var ids = Fans.Select(f => f.Id).ToHashSet();
        foreach (var id in c.Fans.Keys.Where(id => !ids.Contains(id)).ToList()) c.Fans.Remove(id);
        if (Variant is "air" or "full" or "wait") c.Curves.RemoveAll(x => x.Name == "Liquid");
        if (Variant == "live") { c.Fans.Clear(); c.Curves.RemoveAll(x => x.Name == "Liquid"); }
        if (Variant == "many")
        {
            c.Curves.Add(new() { Name = "Steady", Kind = CurveKind.Flat, Percent = 45 });
            c.Curves.Add(new() { Name = "Drives and voltage regulators", Source = "/demo/nvme/temperature/0", Points = [new(30, 25), new(60, 100)] });
            c.Curves.Add(new() { Name = "Quiet nights", Kind = CurveKind.Mix, Inputs = ["CPU", "GPU", "Liquid"], Mix = MixFunction.Average });
            foreach (var f in Fans.Skip(9)) c.Fans[f.Id] = new() { Enabled = true, Curve = "Drives and voltage regulators" };
        }
        if (Variant is "full" or "wait")
        {
            c.Fans.Clear();
            for (int i = 0; i < 12; i++) c.Fans[$"/demo/fan/{i}"] = new() { Enabled = true, Curve = i < 2 ? "CPU" : i < 5 ? "GPU" : "Case" };
        }
        return c;
    }

    static AppConfig UsualConfig() => new()
    {
        Curves =
        [
            new() { Name = "CPU", Source = "/demo/cpu/temperature/0", Points = [new(35, 25), new(60, 45), new(80, 100)], Deadband = 2, ResponseSeconds = 2 },
            new() { Name = "GPU", Source = "/demo/gpu/temperature/0", Points = [new(40, 30), new(65, 60), new(80, 100)], Deadband = 2, ResponseSeconds = 2 },
            new() { Name = "Liquid", Source = "/demo/liquid/temperature/0", Points = [new(28, 30), new(36, 70), new(40, 100)] },
            new() { Name = "Case", Kind = CurveKind.Mix, Inputs = ["CPU", "GPU"], Mix = MixFunction.Max },
        ],
        Fans = new()
        {
            ["/demo/fan/0"] = new() { Enabled = true, Curve = "CPU" },
            ["/demo/fan/1"] = new() { Enabled = true, Manual = 70 },
            ["/demo/fan/2"] = new() { Enabled = true, Curve = "Liquid" },
            ["/demo/fan/3"] = new() { Enabled = true, Curve = "Liquid" },
            ["/demo/fan/4"] = new() { Enabled = true, Curve = "Case" },
            ["/demo/fan/5"] = new() { Enabled = true, Curve = "Case" },
            ["/demo/fan/6"] = new() { Enabled = true, Curve = "Case" },
            ["/demo/fan/7"] = new() { Enabled = true, Curve = "Case" },
        },
    };

    // ---------------- Devices with settings
    /// <summary>For the checks: the keyboard's next answer names this config, once, as when another program talks to it too.</summary>
    internal static int? Misread;

    sealed class DemoPeripheral(string key, string name, string kind, PeripheralCaps caps, PeripheralState state) : IPeripheral
    {
        PeripheralState _state = state;
        public string Key => key;
        public string Name => name;
        public string Kind => kind;
        public string Source => "demo device";
        public PeripheralCaps Caps => caps;
        public PeripheralState Read()
        {
            if (Misread is not { } wrong || _state.Extras?.ContainsKey("config") != true) return _state;
            Misread = null;
            return _state with { Extras = new(_state.Extras) { ["config"] = wrong } };
        }
        public void Apply(PeripheralSettings s, PeripheralState now) => _state = _state with
        {
            Dpi = s.Dpi ?? _state.Dpi, Stages = s.Stages ?? _state.Stages, ActiveStage = s.ActiveStage ?? _state.ActiveStage,
            PollRate = s.PollRate ?? _state.PollRate, Sidetone = s.Sidetone ?? _state.Sidetone,
            ScrollFreeSpin = s.ScrollFreeSpin ?? _state.ScrollFreeSpin, SmartReel = s.SmartReel ?? _state.SmartReel,
            ScrollAcceleration = s.ScrollAcceleration ?? _state.ScrollAcceleration,
            GameMode = s.GameMode ?? _state.GameMode, FnSwap = s.FnSwap ?? _state.FnSwap, Backlight = s.Backlight ?? _state.Backlight,
            ActuationMm = s.ActuationMm ?? _state.ActuationMm, RapidTrigger = s.RapidTrigger ?? _state.RapidTrigger,
            LightBrightness = s.LightBrightness ?? _state.LightBrightness, LightEffect = s.LightEffect ?? _state.LightEffect,
            LightSpeed = s.LightSpeed ?? _state.LightSpeed, LightHue = s.LightHue ?? _state.LightHue, LightSaturation = s.LightSaturation ?? _state.LightSaturation,
            Performance = s.Performance ?? _state.Performance, CpuBoost = s.CpuBoost ?? _state.CpuBoost, GpuBoost = s.GpuBoost ?? _state.GpuBoost,
            FanRpm = s.FanRpm ?? _state.FanRpm, BatteryCare = s.BatteryCare ?? _state.BatteryCare,
            Extras = _state.Extras?.ToDictionary(e => e.Key, e => s.Extras?.TryGetValue(e.Key, out var v) == true ? v
                : e.Key.StartsWith("depth") && s.ActuationMm is double mm ? Array.IndexOf(caps.ActuationMm, mm) : e.Value),
        };
        public void Dispose() { }
    }

    static readonly ExtraSetting[] DemoSensor =
    [
        new() { Id = "liftOff", Group = "Sensor", Label = "Lift-off distance (when tracking stops)", Choices = ["Low", "Medium", "High", "Separate"] },
        new() { Id = "rotation", Group = "Sensor", Label = "Sensor rotation", Min = -44, Max = 44, Unit = "°" },
    ];
    static readonly ExtraSetting[] DemoButtons = [.. new RazerButtons(0, false, (_, _, _, _, _) => null).Extras().Select(e => e.Setting)];

    static readonly PeripheralCaps DemoKeyboard = new SteelSeriesKeyboard(SteelSeriesKeyboard.Models[0], (_, _) => null).Caps;
    /// <summary>Every key alike, but for WASD, a remapped Caps Lock and a sprint on W.</summary>
    static Dictionary<string, int> DemoKeys()
    {
        var x = new Dictionary<string, int> { ["rapidDistance"] = 1, ["rapidTap"] = 1, ["rapidTapMode"] = 0, ["config"] = 0, ["saveConfig"] = -1, ["iso"] = 0, ["screen"] = 1 };
        foreach (var e in DemoKeyboard.Extras.Where(e => e.Key is not null))
            x[e.Id] = e.Id[..^2] switch { "depth" => e.Key is 0x1A or 0x04 or 0x16 or 0x07 ? 2 : 6, "tap" => e.Key == 0x04 ? 0x07 : 0, _ => 1 };
        (x["key39"], x["deep1A"]) = (2, 3);
        return x;
    }

    /// <summary>The devices, without those named in unplugged.txt in the settings folder (read at every rescan).</summary>
    internal static List<IPeripheral> Peripherals()
    {
        string[] gone = []; try { gone = File.ReadAllLines(Path.Combine(AppConfig.Folder, "unplugged.txt")); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return [.. AllPeripherals().Where(p => !gone.Contains(p.Name))];
    }
    static List<IPeripheral> AllPeripherals() => Variant == "wait" ? [] :
    [
        new DemoPeripheral("demo/mouse", "Wireless gaming mouse", "Mouse",
            new PeripheralCaps { DpiMin = 100, DpiMax = 26000, MaxStages = 5, PollRates = [125, 500, 1000, 2000, 4000], SleepTimeout = true, LowBatteryThreshold = true, Battery = true, Charging = true,
                ScrollFreeSpin = true, SmartReel = true, ScrollAcceleration = true, Extras = [.. DemoSensor, .. DemoButtons] },
            new PeripheralState { Dpi = 1600, Stages = [400, 800, 1600, 3200, 6400], ActiveStage = 3, PollRate = 1000, SleepSeconds = 300, LowBatteryPercent = 10, BatteryPercent = 82, Charging = false,
                ScrollFreeSpin = false, SmartReel = true, ScrollAcceleration = false,
                Extras = new() { ["liftOff"] = 1, ["rotation"] = 0, ["button2"] = RazerButtons.ActionIndex("Right click"), ["button3"] = RazerButtons.ActionIndex("Middle click"),
                    ["button4"] = RazerButtons.ActionIndex("Back"), ["button5"] = RazerButtons.ActionIndex("Forward"), ["button96"] = RazerButtons.ActionIndex("Next DPI stage"),
                    ["button4shift"] = RazerButtons.ActionIndex("Key: Ctrl + C"), ["button5shift"] = RazerButtons.ActionIndex("Key: Ctrl + V") } }),
        new DemoPeripheral("demo/headset", "Wireless headset", "Headset",
            new PeripheralCaps { Battery = true, Sidetone = true, InactiveMaxMinutes = 90, Lights = true, VoicePrompts = true, MicVolume = true, Chatmix = true, EqPresets = ["flat", "bass boost", "focus", "smiley"] },
            new PeripheralState { Connected = true, BatteryPercent = 64, Charging = false, Sidetone = 40, Chatmix = 64 }),
        new DemoPeripheral("demo/keyboard", "Hall-effect keyboard", "Keyboard",
            new PeripheralCaps { ActuationMm = DemoKeyboard.ActuationMm, Keys = DemoKeyboard.Keys, RapidTrigger = true, Lighting = "RGB matrix", LightingEffects = true, LightingSpeed = true, LightingColor = true, GameMode = true, FnSwap = true, Backlight = true, PollRates = [125, 500, 1000, 8000],
                Extras = DemoKeyboard.Extras },
            new PeripheralState { ActuationMm = 1.2, RapidTrigger = true, LightBrightness = 200, LightEffect = 4, LightSpeed = 128, LightHue = 180, LightSaturation = 255, GameMode = false, FnSwap = true, Backlight = 70, PollRate = 1000,
                Extras = DemoKeys() }),
        new DemoPeripheral("demo/laptop", "Gaming laptop", "Laptop",
            new PeripheralCaps { PerformanceModes = ["Balanced", "Custom"], BoostMode = 1, CpuBoostLevels = ["Low", "Medium", "High", "Boost"], GpuBoostLevels = ["Low", "Medium", "High"],
                FanRpmMin = 2200, FanRpmMax = 5000, FixedFanMode = 0, BatteryCare = true },
            new PeripheralState { Performance = 0, FanRpm = 3200, CpuBoost = 1, GpuBoost = 1, BatteryCare = true }),
        new DemoPeripheral("demo/mic", "Streaming microphone", "Microphone",
            new PeripheralCaps { Extras = new RazerMicrophone(0x056F, (_, _, _, _, _) => null, sound: RazerMicrophone.Sound(0x056F)).Caps.Extras, InputMeter = (0, 0) },
            new PeripheralState { Extras = new() { ["micMute"] = 0, ["micLevel"] = 86, ["headphoneLevel"] = 50, ["monitor"] = 1, ["monitorLevel"] = 70, ["sampleRate"] = 2, ["gain"] = 2, ["dial"] = 0, ["peak"] = 1, ["muteLight"] = 1, ["dialHeadphones"] = 1, ["dialMic"] = 1 } }),
        new DemoPeripheral("demo/monitor", "27-inch monitor", "Monitor",
            new PeripheralCaps { Extras = [new() { Id = "brightness", Group = "Picture", Label = "Brightness", Max = 100, Unit = " %", Live = true }, new() { Id = "contrast", Group = "Picture", Label = "Contrast", Max = 100, Unit = " %", Live = true }] },
            new PeripheralState { Extras = new() { ["brightness"] = 70, ["contrast"] = 50 } }),
        new DemoPeripheral("demo/gamepad", "Wireless gamepad", "Gamepad", RazerGamepad.Create(0x0A74, (_, _, _, _, _) => null).Caps,
            new PeripheralState { BatteryPercent = 78, PollRate = 1000, Extras = new() { ["socd"] = 1, ["fourWay"] = 0, ["deadzone1"] = 2, ["clutch1"] = 0, ["circular1"] = 1, ["deadzone2"] = 2, ["clutch2"] = 3, ["circular2"] = 1, ["preventDouble"] = 1,
                ["trigger1"] = 0, ["triggerStart1"] = 5, ["triggerEnd1"] = 90, ["trigger2"] = 1, ["triggerPoint2"] = 30, ["triggerRapid2"] = 1, ["motor5"] = 4, ["motor6"] = 4, ["motor7"] = 6, ["motor8"] = 6, ["sleep"] = 1 } }),
        .. Variant == "many" ? new[] { ("Webcam", "Picture"), ("Speakers", "Sound"), ("Earbuds", "Sound"), ("Chair", "Haptics"), ("Stream controller", "Screen"), ("Headset", "Sound") }.Select(d =>
            new DemoPeripheral("demo/" + d.Item1.ToLowerInvariant() + "2", d.Item1 == "Headset" ? "Headset that is off" : $"{d.Item1} of another make", d.Item1,
                new PeripheralCaps { Extras = [new() { Id = "level", Group = d.Item2, Label = "Level", Max = 100, Unit = " %", Live = true }], Sidetone = d.Item1 == "Headset" },
                new PeripheralState { Connected = d.Item1 != "Headset", Extras = new() { ["level"] = 60 } })) : [],
    ];

    // ---------------- RGB devices
    sealed class DemoRgb(string key, string name, RgbDeviceType type, int leds, params (string name, int leds, bool resizable)[] zones) : IRgbTarget
    {
        static readonly RgbMode[] ModeList =
        [
            new() { Name = "Direct", Flags = ModeFlags.HasPerLedColor, ColorMode = ColorMode.PerLed },
            new() { Name = "Breathing", Flags = ModeFlags.HasModeSpecificColor | ModeFlags.HasSpeed, SpeedMin = 0, SpeedMax = 4, Speed = 2, ColorsMin = 1, ColorsMax = 1, Colors = [new(255, 90, 30)] },
            new() { Name = "Wave", Flags = ModeFlags.HasDirectionLR | ModeFlags.HasDirectionUD | ModeFlags.HasSpeed | ModeFlags.HasBrightness, SpeedMin = 5, SpeedMax = 1, Speed = 3, BrightnessMax = 4, Brightness = 4 },
            new() { Name = "Off" },
        ];
        public string Key => key;
        public string Name => name;
        public string Tag => "";
        public RgbDeviceType Type => type;
        public IReadOnlyList<RgbMode> Modes => ModeList;
        public IReadOnlyList<RgbZone> Zones { get; } = zones.Length == 0
            ? [new RgbZone { Name = "LEDs", Type = 1, LedsCount = (uint)leds, LedsMin = (uint)leds, LedsMax = (uint)leds }]
            : [.. zones.Select((z, i) => new RgbZone { Name = z.name, Type = 1, LedsCount = (uint)z.leds, LedsMin = z.resizable ? 0u : (uint)z.leds, LedsMax = z.resizable ? 120u : (uint)z.leds, StartLed = zones.Take(i).Sum(p => p.leds) })];
        public int LedCount => leds;
        public IReadOnlyList<string> LedNames { get; } = type != RgbDeviceType.Keyboard ? [] : [.. KeyCap.Layout(KeySize.Full).Where(k => k.Iso != true).OrderBy(k => k.Y).ThenBy(k => k.X).Select(k => "Key: " + k.Hid switch
            { 0xE0 => "Left Control", 0xE1 => "Left Shift", 0xE2 => "Left Alt", 0xE3 => "Left Windows", 0xE4 => "Right Control", 0xE5 => "Right Shift", 0xE6 => "Right Alt", 0xE7 => "Right Windows", >= 0x59 and <= 0x61 => $"Number Pad {k.Hid - 0x58}",
              0x53 => "Num Lock", 0x54 or 0x55 or 0x56 or 0x57 or 0x58 or 0x62 or 0x63 => "Number Pad " + k.Label, _ => k.Label })];
        public float[] LedX { get; } = [.. Enumerable.Range(0, leds).Select(i => i / (float)Math.Max(1, leds - 1))];
        public int MaxFps => 30;
        public void EnterDirect() { }
        public void SetLeds(Rgb[] colors) { }
        public void ApplyMode(int index, RgbMode mode) { }
    }

    public static IEnumerable<IRgbTarget> RgbDevices(Func<string, string, int?>? size = null)
    {
        int header = size?.Invoke("demo/rgb/board", "ARGB header 1") ?? 8;
        // A controller that reports which fans hang off each channel (like an NZXT hub does), so effects can run per fan.
        static DemoRgb Fans(DemoRgb d, int perFan)
        {
            foreach (var z in d.Zones)
                for (uint s = 0; s < z.LedsCount / perFan; s++)
                    z.Segments.Add(new RgbSegment { Name = $"Fan {s + 1}", StartIndex = s * (uint)perFan, LedsCount = (uint)perFan });
            return d;
        }
        var kind = Variant; if (kind == "wait") return [];
        return
    [
        new DemoRgb("demo/rgb/ram1", "RGB memory", RgbDeviceType.Dram, 8),
        new DemoRgb("demo/rgb/ram2", "RGB memory", RgbDeviceType.Dram, 8),
        new DemoRgb("demo/rgb/gpu", "Graphics card", RgbDeviceType.Gpu, 12),
        new DemoRgb("demo/rgb/board", "Motherboard", RgbDeviceType.Motherboard, 8 + header, ("Back panel", 4, false), ("Chipset", 4, false), ("ARGB header 1", header, true)),
        new DemoRgb("demo/rgb/fans", "Case fans (ARGB)", RgbDeviceType.Cooler, 48, ("Front fan 1", 16, false), ("Front fan 2", 16, false), ("Front fan 3", 16, false)),
        new DemoRgb("demo/rgb/kb", "Hall-effect keyboard", RgbDeviceType.Keyboard, 104),
        Fans(new DemoRgb("demo/rgb/hub", "Fan & LED controller", RgbDeviceType.LedStrip, 40, ("Channel 1", 24, false), ("Channel 2", 16, false)), 8),
        .. kind is "air" or "full" ? (IRgbTarget[])[] : [new DemoRgb("demo/rgb/pump", "Liquid cooler", RgbDeviceType.Cooler, 12, ("Pump", 12, false))],
        new DemoRgb("demo/rgb/mouse", "Wireless gaming mouse", RgbDeviceType.Mouse, 14, ("Wheel", 2, false), ("Logo", 2, false), ("Underglow", 10, false)),
        new DemoRgb("demo/rgb/mat", "Mouse mat", RgbDeviceType.Mousemat, 15),
        new DemoRgb("demo/rgb/headset", "Wireless headset", RgbDeviceType.Headset, 2),
        new DemoRgb("demo/rgb/mic", "Streaming microphone", RgbDeviceType.Microphone, 10, ("Bottom ring", 6, false), ("Top ring", 4, false)),
        .. kind == "many" ? (IRgbTarget[])
        [
            new DemoRgb("demo/rgb/lamp1", "Desk lamp", RgbDeviceType.Light, 1), new DemoRgb("demo/rgb/lamp2", "Desk lamp", RgbDeviceType.Light, 1), new DemoRgb("demo/rgb/pad", "Wireless gamepad", RgbDeviceType.Gamepad, 8),
            new DemoRgb("demo/rgb/speakers", "Speakers", RgbDeviceType.Speaker, 24), new DemoRgb("demo/rgb/monitor", "27-inch monitor", RgbDeviceType.Monitor, 30), new DemoRgb("demo/rgb/keypad", "Keypad", RgbDeviceType.Keypad, 20),
            new DemoRgb("demo/rgb/strip", "LED strip", RgbDeviceType.LedStrip, 60), new DemoRgb("demo/rgb/stand", "Headset stand", RgbDeviceType.HeadsetStand, 12), new DemoRgb("demo/rgb/ssd", "Drive", RgbDeviceType.Storage, 8), new DemoRgb("demo/rgb/laptop", "Gaming laptop", RgbDeviceType.Laptop, 87),
        ] : [],
    ];
    }
}
