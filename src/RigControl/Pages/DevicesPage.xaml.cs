using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RigControl.Controls;
using RigControl.Core;
using RigControl.Scene;
using System.Numerics;
using Microsoft.UI.Xaml.Automation;

namespace RigControl.Pages;

/// <summary>A one-click DPI value; highlighted when it's the current one.</summary>
public sealed class DpiPreset(PeripheralCard card, int value) : Observable
{
    static readonly Microsoft.UI.Xaml.Media.Brush On = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentBrush"];
    static readonly Microsoft.UI.Xaml.Media.Brush Off = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0x14, 255, 255, 255));
    public int Value { get; } = value;
    public string Label { get; } = value.ToString();
    public Microsoft.UI.Xaml.Media.Brush Background => (int)card.Dpi == Value ? On : Off;
    public Microsoft.UI.Xaml.Media.Brush Foreground => (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[(int)card.Dpi == Value ? "OnInk" : "Ink"];
    public void Pick() => card.Dpi = Value;
    public void Refresh() { Raise(nameof(Background)); Raise(nameof(Foreground)); }
}

public sealed class StageVm(PeripheralCard card, int index, int max) : Observable
{
    public string Group { get; } = $"stages-{card.Key}";
    public bool Selectable => card.StagesSelectable;
    public string Label { get; } = $"{index + 1}";
    public double Max { get; } = max;
    public bool Active
    {
        get => card.ActiveStage == index + 1;
        set { if (value) card.ActiveStage = index + 1; }
    }
    public double Value
    {
        get => card.StageValue(index);
        set { if (!double.IsNaN(value)) card.SetStage(index, (int)value); }
    }
    public void Refresh() { Raise(nameof(Active)); Raise(nameof(Value)); }
}

/// <summary>An extra setting the device describes itself: a switch, a choice or a slider.</summary>
public sealed class ExtraVm(ExtraSetting setting, Func<int> now, Action<int> set, string placeholder = "Not set") : Observable
{
    static Visibility Show(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
    public string Id => setting.Id;
    public string Label => setting.Label;
    public string[] Choices => setting.Choices;
    public string? Confirm => setting.Confirm;
    public bool Loads => setting.Loads;
    public string Placeholder => Confirm is null ? placeholder : "Choose one…";
    bool IsSlider => setting.Choices.Length == 0 && setting.Max > setting.Min;
    public Visibility ChoiceVisibility => Show(setting.Choices.Length > 0);
    public Visibility SliderVisibility => Show(IsSlider);
    public Visibility SwitchVisibility => Show(setting.Choices.Length == 0 && !IsSlider);
    public double Min => setting.Min;
    public double Max => IsSlider ? setting.Max : 1;
    int Now => now();
    public int Index => setting.Choices.Length > 0 ? Now : -1;
    public bool On => Now == 1;
    public double Value => IsSlider ? Now : 0;
    /// <summary>What it is now, in words.</summary>
    public string Said => Choices.Length > 0 ? Now >= 0 && Now < Choices.Length ? Choices[Now] : "" : IsSlider ? $"{Now}{setting.Unit}" : On ? "On" : "Off";
    public string SliderText => $"{setting.Label} · {Now}{setting.Unit}";
    public void Pick(int value)
    {
        if (value == Now) return;
        set(value);
        Refresh();
    }
    public void Refresh() => Raise(string.Empty);
}

/// <summary>Extra settings under one heading.</summary>
public sealed record ExtraGroup(string Title, List<ExtraVm> Items)
{
    public string Section => "at:" + Title;
    public string Said => Title.Length > 3 && Title == Title.ToUpperInvariant() ? Title[0] + Title[1..].ToLowerInvariant() : Title;
}

/// <summary>What a label beside the drawn device says: a setting, what it is now, the part it's about, and where to change it.</summary>
sealed record Topic(string Name, string Value, string Part, string Tab, string Section);

/// <summary>One device's settings. Shows saved values, or what the device reports when nothing is saved.</summary>
public sealed class PeripheralCard : Observable
{
    readonly IPeripheral _device;
    PeripheralState _state;

    public PeripheralCard(IPeripheral device, PeripheralState? state)
    {
        _device = device;
        _state = state ?? new PeripheralState();
        PollOptions = [.. device.Caps.PollRates.Select(r => $"{r} Hz")];
        Presets = [.. new[] { 400, 800, 1200, 1600, 3200, 6400, 12800, 16000, 20000, 26000, 30000 }
            .Where(v => v >= device.Caps.DpiMin && v <= device.Caps.DpiMax).Select(v => new DpiPreset(this, v))];
        Stages = [.. Enumerable.Range(0, device.Caps.MaxStages).Select(i => new StageVm(this, i, device.Caps.DpiMax))];
        BuildExtras();
    }

    public string Key => _device.Key;
    public string Name => _device.Name;

    public string Source => $"{_device.Kind} · {_device.Source}";
    /// <summary>One line of what matters now, for the overview tile.</summary>
    public string Vital
    {
        get
        {
            if (_state.Connected == false) return "Off or out of range";
            if (_device.Kind == "Headset")
            {
                var parts = new List<string> { "On" };
                if (_state.MicMuted == true) parts.Add("mic muted");
                if (_state.Sidetone is int st) parts.Add($"sidetone {st * 100 / 128}%");
                return string.Join(" · ", parts);
            }
            var bits = new List<string>();
            if (Caps.Lighting is not null) bits.Add(LightEffectValue == 0 && Caps.LightingEffects ? "lighting off" : $"lighting {LightBrightnessValue:0}%");
            if (Caps.ActuationMm.Length > 0 && ActuationKnown) bits.Add($"actuation {ActuationMm:0.0} mm");
            if (Caps.RapidTrigger && (Saved.RapidTrigger ?? _state.RapidTrigger) is bool rt) bits.Add(rt ? "rapid trigger" : "rapid trigger off");
            if (Caps.GameMode && (Saved.GameMode ?? _state.GameMode) == true) bits.Add("game mode");
            if (PerformanceIndex >= 0 && PerformanceIndex < Caps.PerformanceModes.Length) bits.Add(Caps.PerformanceModes[PerformanceIndex]);
            if (FixedFanVisibility == Visibility.Visible) bits.Add(FixedFanOn ? $"fans {FanRpm} RPM" : "fans automatic");
            if (Caps.Dpi) bits.Add($"{Dpi:0} DPI");
            if (Caps.MaxStages > 0) bits.Add($"stage {ActiveStage} of {CurrentStages.Count}");
            if ((Saved.PollRate ?? _state.PollRate) is int hz) bits.Add($"{hz} Hz");
            return bits.Count > 0 ? string.Join(" · ", bits) : _device.Kind;
        }
    }

    public string Glyph => GlyphFor(_device.Kind);
    /// <summary>The kind of thing it's drawn as.</summary>
    internal RgbDeviceType Type => TypeOf(_device.Kind);
    internal static RgbDeviceType TypeOf(string kind) => kind switch
    {
        "Mouse" => RgbDeviceType.Mouse, "Keyboard" => RgbDeviceType.Keyboard, "Headset" => RgbDeviceType.Headset, "Earbuds" => RgbDeviceType.Earbuds, "Webcam" => RgbDeviceType.Webcam, "Chair" => RgbDeviceType.Chair, "Stream controller" => RgbDeviceType.Keypad, "Laptop" => RgbDeviceType.Laptop, "Microphone" => RgbDeviceType.Microphone,
        "Monitor" => RgbDeviceType.Monitor, "Gamepad" => RgbDeviceType.Gamepad, "Speakers" => RgbDeviceType.Speaker, "Mouse mat" => RgbDeviceType.Mousemat, "Headset stand" => RgbDeviceType.HeadsetStand, _ => RgbDeviceType.Unknown,
    };


    internal DeviceLook Look => DeviceLook.Of(Type, Name, [.. Caps.Keys], IsoLayout, App.Instance!.Lighting.Targets.FirstOrDefault(t => t.Key == LightingKey)?.LedNames, Caps.Extras.Any(e => e.Id == "screen"));

    /// <summary>What there is to set, for the labels beside the drawn device.</summary>
    internal List<Topic> Topics()
    {
        var all = new List<Topic>(); void Add(string name, string value, string section, string tab = General) => all.Add(new(name, value, DevicePart.Of(section), tab, section));
        string keys = Tabs.Contains(KeysTab) ? KeysTab : General;
        if (Caps.Dpi) Add("DPI", DpiText, "dpi");
        if (PollIndex >= 0) Add("Polling rate", PollOptions[PollIndex], "polling");
        if (ScrollVisibility == Visibility.Visible) Add("Scroll wheel", Caps.ScrollFreeSpin ? FreeSpinOn ? "Free spin" : "Tactile" : "", "wheel");
        if (Caps.Sidetone) all.Add(new("Sidetone", $"{SidetoneValue * 100 / 128:0}%", "mic", General, "sound"));
        if (Caps.EqPresets.Length > 0) Add("EQ preset", EqIndex >= 0 && EqIndex < EqOptions.Count ? EqOptions[EqIndex] : "Not reported", "sound");
        if (Caps.ActuationMm.Length > 0) Add("Actuation", ActuationKnown ? $"{ActuationMm:0.0} mm" : "Its own", "keys", keys);
        if (Caps.PerformanceModes.Length > 0 && PerformanceIndex >= 0 && PerformanceIndex < Caps.PerformanceModes.Length) Add("Performance", Caps.PerformanceModes[PerformanceIndex], "performance");
        if (Caps.FanRpmMax > 0) all.Add(new("Fans", FanRpmVisibility == Visibility.Visible ? $"{FanRpm} rpm" : "Automatic", "fans", General, "performance"));
        if (Caps.BatteryCare) all.Add(new("Battery care", BatteryCareOn ? "Stops at 80%" : "Off", "power", General, "performance"));
        if (Caps.Lighting is not null && LightingKey is null) Add("Lighting", $"{LightBrightnessValue:0}%", "lights");
        foreach (var g in ExtraGroups.Except(ConfigGroups)) if (g.Title != "DRAWING") Add(g.Said.Split(" · ")[0], g.Items.Count == 1 ? g.Items[0].Said : $"{g.Items.Count} settings", g.Title, TabOf(g.Title, g.Items.Count));
        if (LightingKey is { } light && LightingPage.Cards(App.Instance!.Lighting.Targets).FirstOrDefault(c => c.Key == light) is { } lit) Add("Lighting", lit.Shows, "lights", LightingTab);
        if (_state.BatteryPercent is int b) all.Add(new("Battery", $"{b}%{(_state.Charging == true ? ", charging" : "")}", "power", General, PowerVisibility == Visibility.Visible ? "power" : HeadsetVisibility == Visibility.Visible ? "sound" : "Power"));
        return all;
    }
    /// <summary>The keyboard's keys are open: they need the room, and are the picture themselves.</summary>
    internal bool Wide => _split && Caps.Keys.Length > 0 && _tab == KeysTab;

    public static string GlyphFor(string kind) => kind switch { "Headset" => "", "Keyboard" => "", "Laptop" => "", "Microphone" => "", "Gamepad" => "", "Webcam" => "", "Monitor" => "", "Speakers" => "", "Earbuds" => "", "Chair" => "", "Stream controller" => "", _ => "" };
    PeripheralCaps Caps => _device.Caps;

    static AppConfig Cfg => App.Instance!.Config;
    PeripheralSettings Saved => Cfg.Peripherals.TryGetValue(Key, out var s) ? s : new PeripheralSettings();
    PeripheralSettings Edit()
    {
        if (!Cfg.Peripherals.TryGetValue(Key, out var s)) Cfg.Peripherals[Key] = s = new PeripheralSettings();
        return s;
    }
    static void Changed() => App.Instance!.PeripheralSettingsChanged();

    public void Update(PeripheralState? state)
    {
        // Refreshed every second while the page is open: only touch the UI when the device reports something new,
        // so a value being typed isn't reset.
        if (state is null || state.SameAs(_state)) return;
        _state = state;
        Raise(string.Empty);
        foreach (var s in Stages) s.Refresh();
        foreach (var p in Presets) p.Refresh();
        if (_extraIds != ExtraIds()) BuildExtras();
        else foreach (var g in ExtraGroups.Concat(KeyGroups)) foreach (var e in g.Items) e.Refresh();
    }

    // ---------------- Extra settings: the ones the device answers for just now
    public List<ExtraGroup> ExtraGroups { get; private set; } = [];
    public List<ExtraGroup> ConfigGroups { get; private set; } = [];
    /// <summary>The extra settings on the open tab.</summary>
    public List<ExtraGroup> OtherGroups { get; private set; } = [];

    // ---------------- Tabs, for a device with a lot of settings
    internal const string KeysTab = "Keys"; const string General = "General", LightingTab = "Lighting";
    /// <summary>The tab last open per device, so it's still open when you come back.</summary>
    public static readonly Dictionary<string, string> OpenTabs = [];
    /// <summary>Empty: everything fits on one page.</summary>
    public List<string> Tabs { get; private set; } = [];
    string _tab = General;
    bool _split;

    public string? LightingKey => App.Instance!.Lighting.Targets.FirstOrDefault(t => LightingEngine.SameDevice(t, _device))?.Key;

    /// <summary>The tab an extra group is on: its own when it's worth one, else with the general settings.</summary>
    string TabOf(string group, int count)
    {
        if (!_split) return General;
        if (group == "DRAWING") return KeysTab;
        if (group.StartsWith("RAPID TRIGGER", StringComparison.OrdinalIgnoreCase)) return "Rapid trigger";
        if (count < 3 && !(Caps.Keys.Length > 0 && group.Equals("SCREEN", StringComparison.OrdinalIgnoreCase))) return General;
        var name = group.Split(" · ")[0];
        return char.ToUpper(name[0]) + name[1..].ToLowerInvariant();
    }

    bool HasGeneral => _device.Kind == "Headset" || new[] { LightingVisibility, KeyboardSwitchesVisibility, BacklightVisibility, LaptopVisibility, DpiVisibility, PollVisibility, ScrollVisibility, PowerVisibility, MeterVisibility }.Contains(Visibility.Visible);

    void ArrangeTabs()
    {
        var groups = Caps.Extras.Where(e => e.Key is null && !e.Loads && _state.Extras?.ContainsKey(e.Id) == true).GroupBy(e => e.Group).Where(g => !Caps.Extras.Any(e => e.Loads && e.Group == g.Key)).ToList();
        _split = Caps.Keys.Length > 0 || groups.Sum(g => g.Count()) > 6;
        List<string> tabs = [.. groups.Select(g => TabOf(g.Key, g.Count())).Distinct()];
        bool keys = _split && (Caps.Keys.Length > 0 || Caps.ActuationMm.Length > 0);
        Tabs = [.. new[] { HasGeneral || tabs.Contains(General) ? General : null, keys ? KeysTab : null }.OfType<string>(), .. tabs.Where(t => t is not (General or KeysTab)), .. LightingKey is null ? Array.Empty<string>() : [LightingTab]];
        if (Tabs.Count < 2) Tabs = [];
        _tab = OpenTabs.TryGetValue(Key, out var open) && Tabs.Contains(open) ? open : Tabs.FirstOrDefault() ?? General;
    }

    public string Tab
    {
        get => _tab;
        set
        {
            if (value == _tab) return;
            OpenTabs[Key] = _tab = value;
            ShowTab();
        }
    }

    void ShowTab()
    {
        OtherGroups = [.. ExtraGroups.Except(ConfigGroups).Where(g => TabOf(g.Title, g.Items.Count) == _tab)];
        Raise(nameof(OtherGroups));
        Raise(nameof(GeneralTab));
        Raise(nameof(KeyTab));
        Raise(nameof(PictureVisibility));
    }

    public Visibility TabsVisibility => Show(Tabs.Count > 0);
    public Visibility GeneralTab => Show(_tab == General && HasGeneral);
    public Visibility KeyTab => Show((Caps.Keys.Length > 0 || Caps.ActuationMm.Length > 0) && _tab == (_split ? KeysTab : General));
    public bool OnLighting => _tab == LightingTab;

    /// <summary>Every setting by name with the tab it's on, for the search box.</summary>
    public IEnumerable<(string label, string tab)> Findable()
    {
        (string, bool, string)[] own =
        [
            ("DPI", Caps.Dpi, General), ("DPI stages", Caps.MaxStages > 0, General), ("Polling rate", Caps.PollRates.Length > 0, General), ("Sleep after", Caps.SleepTimeout, General), ("Low-battery warning", Caps.LowBatteryThreshold, General),
            ("Scroll wheel", ScrollVisibility == Visibility.Visible, General), ("Sidetone", Caps.Sidetone, General), ("Microphone volume", Caps.MicVolume, General), ("EQ preset", Caps.EqPresets.Length > 0, General), ("Noise cancelling", Caps.Anc, General), ("Auto-off", Caps.InactiveMaxMinutes > 0, General),
            ("Performance", Caps.PerformanceModes.Length > 0, General), ("Battery care", Caps.BatteryCare, General), ("Game mode", Caps.GameMode, General), ("Backlight", Caps.Backlight, General),
            ("Actuation", Caps.ActuationMm.Length > 0, KeysTab), ("Rapid trigger", Caps.RapidTrigger, KeysTab), ("Single keys", Caps.Keys.Length > 0, KeysTab), ("Lighting", LightingKey is not null, LightingTab),
        ];
        foreach (var (label, has, tab) in own) if (has) yield return (label, tab);
        foreach (var g in ExtraGroups) foreach (var e in g.Items) yield return (e.Label, TabOf(g.Title, g.Items.Count));
    }
    public Visibility ConfigVisibility => Show(Caps.Extras.Any(e => e.Loads));
    string _extraIds = "";
    string ExtraIds() => string.Join(",", Caps.Extras.Where(e => _state.Extras?.ContainsKey(e.Id) == true).Select(e => e.Id));
    void BuildExtras()
    {
        _extraIds = ExtraIds();
        ArrangeTabs();
        ExtraGroups = [.. Caps.Extras.Where(e => e.Key is null && _state.Extras?.ContainsKey(e.Id) == true).GroupBy(e => e.Group)
            .Select(g => new ExtraGroup(g.Key, [.. g.Select(e => new ExtraVm(e, () => ExtraValue(e.Id), v => SetExtra(e.Id, v)))]))];
        ConfigGroups = [.. ExtraGroups.Where(g => g.Items.Any(e => e.Loads))];
        Raise(nameof(ConfigGroups));
        Raise(nameof(Tabs));
        ShowTab();
        PickKeys(PickedKeys); // what single keys can have may have changed too
    }
    public int ExtraValue(string id) => Saved.Extras?.TryGetValue(id, out var v) == true ? v : _state.Extras?.GetValueOrDefault(id, -1) ?? -1;
    public void SetExtra(string id, int value)
    {
        if (Caps.Extras.First(e => e.Id == id).Live)
        {
            _state = _state with { Extras = new(_state.Extras ?? []) { [id] = value } }; // show it at once; the next read confirms or corrects it
            App.Instance!.Peripherals.SetOnce(Key, id, value);
            return;
        }
        (Edit().Extras ??= [])[id] = value;
        Raise(nameof(PictureVisibility));
        Changed();
    }

    // ---------------- A picture on the keyboard's screen
    public Visibility PictureVisibility => Show(OtherGroups.Any(g => g.Items.Any(e => e.Id == "screen")) && ExtraValue("screen") == 4);
    string _pictureNote = "Shown in black and white at 128 × 40, so simple, high-contrast pictures look best. RigControl keeps its own copy.";
    public string PictureNote { get => _pictureNote; set { _pictureNote = value; Raise(nameof(PictureNote)); } }

    // ---------------- Single keys, picked in the keyboard's drawing
    public Visibility KeysVisibility => Show(Caps.Keys.Length > 0);
    /// <summary>The keys as plain buttons, where the drawn keyboard can't be picked from (<see cref="Controls.KeyPicker.Plain"/>).</summary>
    internal static bool PlainKeys;
    public Visibility PlainKeysVisibility => Show(PlainKeys && Caps.Keys.Length > 0);
    public double KeysGap => Caps.Keys.Length > 0 ? 36 : 0;
    public GridLength KeysColumn => Caps.Keys.Length > 0 ? new(1, GridUnitType.Star) : new(0);
    public bool IsoLayout => ExtraValue("iso") == 1;
    public IEnumerable<KeyCap> KeyCaps => Caps.Keys.Where(k => k.Iso is null || k.Iso == IsoLayout);
    /// <summary>By HID usage, in the order they were picked.</summary>
    public List<byte> PickedKeys { get; private set; } = [];
    public List<ExtraGroup> KeyGroups { get; private set; } = [];
    public Visibility NoKeyVisibility => Show(PickedKeys.Count == 0);
    public Visibility KeyVisibility => Show(PickedKeys.Count > 0);
    public string KeyHint => Caps.Extras.Any(e => e.Key is not null && _state.Extras?.ContainsKey(e.Id) == true)
        ? PlainKeys ? "Click a key to give it settings of its own. Ctrl + click adds more keys." : "Click a key to give it settings of its own, or drag over several. Ctrl + click adds more keys."
        : "This keyboard can't be asked for its settings: set the actuation for all keys above first, then single keys can differ from it.";

    string KeyName(byte key) => KeyCaps.FirstOrDefault(c => c.Hid == key)?.Label ?? "";
    Dictionary<string, ExtraSetting>? _keySettings;
    /// <summary>A key's setting of one kind ("depth", "tap"…), if the keyboard answers for it.</summary>
    ExtraSetting? KeySetting(string kind, byte key) =>
        (_keySettings ??= Caps.Extras.Where(e => e.Key is not null).ToDictionary(e => e.Id)).TryGetValue($"{kind}{key:X2}", out var e) && _state.Extras?.ContainsKey(e.Id) == true ? e : null;

    public double? KeyDepth(byte key) => KeySetting("depth", key) is { } e && ExtraValue(e.Id) is >= 0 and var i && i < Caps.ActuationMm.Length ? Caps.ActuationMm[i] : null;

    /// <summary>What a key does besides its own, in words.</summary>
    public string[] KeyDoes(byte key)
    {
        var does = new List<string>();
        if (KeySetting("key", key) is { } own && ExtraValue(own.Id) is var o and not (1 or -1)) does.Add($"Does: {own.Choices[o]}");
        if (KeySetting("deep", key) is { } deep && ExtraValue(deep.Id) is var d and not (1 or -1)) does.Add($"Pressed deep, adds: {deep.Choices[d]}");
        if (KeySetting("tap", key) is not null && ExtraValue("rapidTap") == 1 && TapPartner(key) is > 0 and var with) does.Add($"Rapid tap with {KeyName(with)}");
        return [.. does];
    }

    byte TapPartner(byte key) => ExtraValue($"tap{key:X2}") is > 0 and var b ? (byte)b
        : Caps.Extras.FirstOrDefault(e => e.Key is not null && e.Id.StartsWith("tap") && ExtraValue(e.Id) == key)?.Key ?? 0;

    public void PickKeys(IEnumerable<byte> keys)
    {
        PickedKeys = [.. keys];
        var items = new List<ExtraVm>();
        foreach (var kind in new[] { "depth", "rapid", "distance", "key", "deep" })
        {
            var each = PickedKeys.Select(k => KeySetting(kind, k)).OfType<ExtraSetting>().ToArray();
            if (each.Length == 0 || each.Length != PickedKeys.Count) continue; // only what all of them have
            items.Add(new(each[0], () => each.Select(e => ExtraValue(e.Id)).Distinct().ToArray() is [var same] ? same : -1,
                v => SetExtras(each.ToDictionary(e => e.Id, _ => v)), each.Length > 1 ? "Different" : "Not set"));
        }
        if (PickedKeys is [var a, var b] && KeySetting("tap", a) is not null && KeySetting("tap", b) is not null)
            items.Add(new(new() { Label = $"Rapid tap: only one of {KeyName(a)} and {KeyName(b)} counts" }, () => TapPartner(a) == b && ExtraValue("rapidTap") == 1 ? 1 : 0, on => PairKeys(a, b, on == 1)));
        KeyGroups = items.Count == 0 ? [] : [new(PickedKeys.Count > 6 ? $"{PickedKeys.Count} keys" : string.Join(" + ", PickedKeys.Select(KeyName)), items)];
        Raise(string.Empty);
    }

    void PairKeys(byte a, byte b, bool on)
    {
        // A key is in one pair at most: the pairs these two are in now end first.
        var set = Caps.Extras.Where(e => e.Key is not null && e.Id.StartsWith("tap") && ExtraValue(e.Id) is > 0 and var with && (e.Key == a || e.Key == b || with == a || with == b))
            .ToDictionary(e => e.Id, _ => 0);
        if (on) (set[$"tap{a:X2}"], set["rapidTap"]) = (b, 1);
        SetExtras(set);
    }

    void SetExtras(Dictionary<string, int> values)
    {
        var x = Edit().Extras ??= [];
        foreach (var (id, v) in values) x[id] = v;
        Raise(string.Empty);
        foreach (var g in ExtraGroups.Concat(KeyGroups)) foreach (var e in g.Items) e.Refresh();
        Changed();
    }

    /// <summary>The picked keys back to what all keys have, doing their own thing.</summary>
    public void ResetKeys()
    {
        var x = Edit().Extras ??= [];
        foreach (var k in PickedKeys)
        {
            // With a setting saved for all keys, a key without its own follows it; else it gets what most keys have.
            void Follow(string kind, bool saved, int most)
            {
                if (KeySetting(kind, k) is not { } e) return;
                if (saved) x.Remove(e.Id); else if (most >= 0) x[e.Id] = most;
            }
            Follow("depth", Saved.ActuationMm is not null, _state.ActuationMm is double mm ? Array.IndexOf(Caps.ActuationMm, mm) : -1);
            Follow("rapid", Saved.RapidTrigger is not null, _state.RapidTrigger is bool on ? on ? 1 : 0 : -1);
            Follow("distance", x.ContainsKey("rapidDistance"), _state.Extras?.GetValueOrDefault("rapidDistance", -1) ?? -1);
            foreach (var kind in new[] { "key", "deep" }) if (KeySetting(kind, k) is { } own) x[own.Id] = 1;
            if (KeySetting("tap", k) is not null && TapPartner(k) is > 0 and var with) PairKeys(k, with, false);
        }
        SetExtras([]);
    }

    // ---------------- Microphone meter
    public (int Vid, int Pid)? InputMeter => Caps.InputMeter;
    public Visibility MeterVisibility => Show(Caps.InputMeter is not null);
    double _level = Core.InputMeter.Floor;
    public double Level { get => _level; set { if (Set(ref _level, value)) { Raise(nameof(LevelText)); Raise(nameof(LevelBrush)); Raise(nameof(LevelWidth)); } } }
    public double LevelWidth => 260 * (1 - _level / Core.InputMeter.Floor);
    public string LevelText => _level <= Core.InputMeter.Floor ? "quiet" : $"{_level:0} dB{(_level > -1 ? " · too loud, turn it down" : "")}";
    public Microsoft.UI.Xaml.Media.Brush LevelBrush => new Microsoft.UI.Xaml.Media.SolidColorBrush(_level > -1 ? Microsoft.UI.Colors.OrangeRed : _level > -12 ? Microsoft.UI.Colors.Gold : Microsoft.UI.Colors.LimeGreen);

    // ---------------- Headsets
    public Visibility HeadsetVisibility => _device.Kind == "Headset" ? Visibility.Visible : Visibility.Collapsed;
    public bool HeadsetOff => _state.Connected == false;
    static Visibility Show(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ChatmixVisibility => Show(Caps.Chatmix && _state.Chatmix is not null);
    public double ChatmixValue => _state.Chatmix ?? 64;
    public string ChatmixText => _state.Chatmix is int c ? (c < 60 ? $"more game · {100 - c * 100 / 128}%" : c > 68 ? $"more chat · {c * 100 / 128}%" : "balanced") : "";
    public Visibility SidetoneVisibility => Show(Caps.Sidetone);
    public double SidetoneValue => Saved.Sidetone ?? _state.Sidetone ?? 0;
    public string SidetoneText => $"Sidetone (hear your own voice) · {SidetoneValue * 100 / 128:0}%";
    public Visibility MicVolumeVisibility => Show(Caps.MicVolume);
    public double MicVolumeValue => Saved.MicVolume ?? 100;
    public string MicVolumeText => $"Microphone volume · {MicVolumeValue * 100 / 128:0}%";
    public Visibility InactiveVisibility => Show(Caps.InactiveMaxMinutes > 0);
    public double InactiveMax => Math.Max(1, Caps.InactiveMaxMinutes);
    public double InactiveValue => Saved.InactiveMinutes ?? _state.InactiveMinutes ?? 30;
    public string InactiveText => InactiveValue == 0 ? "Auto-off: never" : $"Auto-off after {InactiveValue:0} min idle";
    public Visibility EqVisibility => Show(Caps.EqPresets.Length > 0);
    public List<string> EqOptions => [.. Caps.EqPresets.Select(p => System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(p))];
    public int EqIndex => Saved.EqPreset ?? _state.EqPreset ?? -1;
    public Visibility AncVisibility => Show(Caps.Anc);
    public List<string> AncOptions { get; } = ["Off", "Noise cancelling", "Ambient sound"];
    public int AncIndex => Saved.Anc ?? -1;
    public Visibility LightsVisibility => Show(Caps.Lights);
    public bool LightsOn => Saved.Lights ?? true;
    public Visibility VoiceVisibility => Show(Caps.VoicePrompts);
    public bool VoicePromptsOn => Saved.VoicePrompts ?? true;
    public Visibility RotateVisibility => Show(Caps.RotateToMute);
    public bool RotateOn => Saved.RotateToMute ?? true;

    /// <summary>Headset and keyboard controls report here (only from user input); saves and sends.</summary>
    public void Set(string what, double value)
    {
        var s = Edit();
        switch (what)
        {
            case "sidetone": s.Sidetone = (int)Math.Round(value); break;
            case "micvolume": s.MicVolume = (int)Math.Round(value); break;
            case "inactive":
                int min = (int)Math.Round(value);
                s.InactiveMinutes = Caps.InactiveChoices.Length == 0 ? min : Caps.InactiveChoices.MinBy(c => Math.Abs(c - min)); // some take only a few set times
                break;
            case "eq": s.EqPreset = (int)value; break;
            case "anc": s.Anc = (int)value; break;
            case "lights": s.Lights = value != 0; break;
            case "voice": s.VoicePrompts = value != 0; break;
            case "rotate": s.RotateToMute = value != 0; break;
            case "actuation": s.ActuationMm = Caps.ActuationMm[Math.Clamp((int)Math.Round(value), 0, Caps.ActuationMm.Length - 1)]; break;
            case "rapid": s.RapidTrigger = value != 0; break;
            case "gamemode": s.GameMode = value != 0; break;
            case "keyswitch": s.KeyswitchGaming = value != 0; break;
            case "fnswap": s.FnSwap = value != 0; break;
            case "freespin": s.ScrollFreeSpin = value != 0; break;
            case "smartreel": s.SmartReel = value != 0; break;
            case "scrollaccel": s.ScrollAcceleration = value != 0; break;
            case "perf": s.Performance = (int)value; break;
            // Boosts and a fixed fan speed belong to one mode each: choosing one picks that mode too.
            case "cpuboost": s.CpuBoost = (int)value; s.Performance = Caps.BoostMode; break;
            case "gpuboost": s.GpuBoost = (int)value; s.Performance = Caps.BoostMode; break;
            case "fixedfan": s.FanRpm = value != 0 ? (int)FanRpmValue : 0; s.Performance = Caps.FixedFanMode; break;
            case "fanrpm": s.FanRpm = (int)Math.Round(value / 100) * 100; s.Performance = Caps.FixedFanMode; break;
            case "batterycare": s.BatteryCare = value != 0; break;
            case "backlight": s.Backlight = (int)Math.Round(value); break;
            case "lbright": s.LightBrightness = (int)Math.Round(value * 255 / 100); break;
            case "lspeed": s.LightSpeed = (int)Math.Round(value * 255 / 100); break;
            case "lhue": s.LightHue = (int)Math.Round(value); break;
            case "lsat": s.LightSaturation = (int)Math.Round(value * 255 / 100); break;
            default: return;
        }
        Raise(string.Empty);
        Changed();
    }

    // ---------------- Mouse scroll wheel
    public Visibility ScrollVisibility => Show(Caps.ScrollFreeSpin || Caps.SmartReel || Caps.ScrollAcceleration);
    public Visibility FreeSpinVisibility => Show(Caps.ScrollFreeSpin);
    public bool FreeSpinOn => Saved.ScrollFreeSpin ?? _state.ScrollFreeSpin ?? false;
    public Visibility SmartReelVisibility => Show(Caps.SmartReel);
    public bool SmartReelOn => Saved.SmartReel ?? _state.SmartReel ?? false;
    public Visibility ScrollAccelVisibility => Show(Caps.ScrollAcceleration);
    public bool ScrollAccelOn => Saved.ScrollAcceleration ?? _state.ScrollAcceleration ?? false;

    // ---------------- Laptops
    public Visibility LaptopVisibility => Show(Caps.PerformanceModes.Length > 0);
    public List<string> PerformanceOptions => [.. Caps.PerformanceModes];
    public int PerformanceIndex => Saved.Performance ?? _state.Performance ?? -1;
    public Visibility BoostVisibility => Show(Caps.BoostMode >= 0 && PerformanceIndex == Caps.BoostMode);
    public List<string> CpuBoostOptions => [.. Caps.CpuBoostLevels];
    public int CpuBoostIndex => Saved.CpuBoost ?? _state.CpuBoost ?? -1;
    public List<string> GpuBoostOptions => [.. Caps.GpuBoostLevels];
    public int GpuBoostIndex => Saved.GpuBoost ?? _state.GpuBoost ?? -1;
    int FanRpm => Saved.FanRpm ?? _state.FanRpm ?? 0;
    public Visibility FixedFanVisibility => Show(Caps.FanRpmMax > 0 && PerformanceIndex == Caps.FixedFanMode);
    public bool FixedFanOn => FanRpm > 0;
    public Visibility FanRpmVisibility => Show(Caps.FanRpmMax > 0 && PerformanceIndex == Caps.FixedFanMode && FixedFanOn);
    public double FanRpmMin => Caps.FanRpmMin;
    public double FanRpmMax => Caps.FanRpmMax;
    public double FanRpmValue => FanRpm > 0 ? FanRpm : Caps.FanRpmMin;
    public string FanRpmText => $"Fan speed · {FanRpmValue:0} RPM";
    public Visibility BatteryCareVisibility => Show(Caps.BatteryCare);
    public bool BatteryCareOn => Saved.BatteryCare ?? _state.BatteryCare ?? false;

    // ---------------- Keyboards
    public Visibility ActuationVisibility => Show(Caps.ActuationMm.Length > 0);
    bool ActuationKnown => (Saved.ActuationMm ?? _state.ActuationMm) is not null;
    double ActuationMm => Saved.ActuationMm ?? _state.ActuationMm ?? 2.0;
    public double ActuationMax => Math.Max(0, Caps.ActuationMm.Length - 1);
    public double ActuationIndex => Caps.ActuationMm.Length == 0 ? 0
        : Array.IndexOf(Caps.ActuationMm, Caps.ActuationMm.MinBy(m => Math.Abs(m - ActuationMm)));
    public string ActuationText => ActuationKnown
        ? $"Actuation (how far a key travels before it counts) · {ActuationMm:0.0} mm"
        : "Actuation (how far a key travels before it counts) · the keyboard's own setting until you move this";
    public string ActuationNote => Caps.ActuationStored
        ? "Applies to every analog key, and replaces any depth set for single keys. Kept in the keyboard's profile in use."
        : "Applies to every analog key" + (Caps.Keys.Length > 0 ? " that has no depth of its own" : "") + ". Lives in the keyboard's memory: a replug brings back its own profile, and RigControl sets it again.";
    public Visibility RapidVisibility => Show(Caps.RapidTrigger);
    public Visibility GameModeVisibility => Show(Caps.GameMode);
    public bool GameModeOn => Saved.GameMode ?? _state.GameMode ?? false;
    public Visibility KeyswitchVisibility => Show(Caps.KeyswitchOptimization);
    public bool KeyswitchGaming => Saved.KeyswitchGaming ?? _state.KeyswitchGaming ?? true;
    public Visibility FnSwapVisibility => Show(Caps.FnSwap);
    public bool FnSwapOn => Saved.FnSwap ?? _state.FnSwap ?? false;
    public Visibility BacklightVisibility => Show(Caps.Backlight);
    public double BacklightValue => Saved.Backlight ?? _state.Backlight ?? 100;
    public string BacklightText => $"Backlight · {BacklightValue:0}%";
    public Visibility KeyboardSwitchesVisibility => Show(Caps.GameMode || Caps.KeyswitchOptimization || Caps.FnSwap);
    public bool RapidOn => Saved.RapidTrigger ?? _state.RapidTrigger ?? false;

    // ---------------- On-board lighting (VIA keyboards)
    public Visibility LightingVisibility => Show(Caps.Lighting is not null);
    public string LightingTitle => $"On-board lighting ({Caps.Lighting})";
    public double LightBrightnessValue => Math.Round((Saved.LightBrightness ?? _state.LightBrightness ?? 255) * 100 / 255.0);
    public string LightBrightnessText => $"Brightness · {LightBrightnessValue:0}%";
    public Visibility LightEffectVisibility => Show(Caps.LightingEffects);
    // What the keyboard reports wins: it clamps an effect number past its last one, and this shows that.
    int LightEffectValue => _state.LightEffect ?? Saved.LightEffect ?? 1;
    public string LightEffectText => LightEffectValue == 0 ? "Off" : $"Effect {LightEffectValue}";
    public void EffectPrev() => SetEffect(Math.Max(0, LightEffectValue - 1));
    public void EffectNext() => SetEffect(Math.Min(255, LightEffectValue + 1));
    void SetEffect(int v)
    {
        Edit().LightEffect = v;
        _state = _state with { LightEffect = v }; // show it at once; the next read confirms or corrects it
        Raise(nameof(LightEffectText));
        Changed();
    }
    public Visibility LightSpeedVisibility => Show(Caps.LightingSpeed);
    public double LightSpeedValue => Math.Round((Saved.LightSpeed ?? _state.LightSpeed ?? 128) * 100 / 255.0);
    public string LightSpeedText => $"Effect speed · {LightSpeedValue:0}%";
    public Visibility LightColorVisibility => Show(Caps.LightingColor);
    public double LightHueValue => Saved.LightHue ?? _state.LightHue ?? 0;
    public double LightSatValue => Math.Round((Saved.LightSaturation ?? _state.LightSaturation ?? 255) * 100 / 255.0);
    public string LightSatText => $"Saturation · {LightSatValue:0}%";
    public Microsoft.UI.Xaml.Media.SolidColorBrush LightSwatch => new(Hsv(LightHueValue / 255.0 * 360, LightSatValue / 100, 1));
    static Windows.UI.Color Hsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        var (r, g, b) = (h % 360) switch { < 60 => (c, x, 0d), < 120 => (x, c, 0d), < 180 => (0d, c, x), < 240 => (0d, x, c), < 300 => (x, 0d, c), _ => (c, 0d, x) };
        return Windows.UI.Color.FromArgb(255, (byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    public List<DpiPreset> Presets { get; }
    public void StepUp() => Dpi = Dpi + 50;
    public void StepDown() => Dpi = Dpi - 50;

    // Battery
    public Visibility BatteryVisibility => _state.BatteryPercent is null ? Visibility.Collapsed : Visibility.Visible;
    public string BatteryText => _state.BatteryPercent is int b ? $"{b}%" : "";
    public string BatteryGlyph => BatteryGlyphFor(_state);
    public static string BatteryGlyphFor(PeripheralState s) =>
        s.Charging == true ? "" : s.BatteryPercent switch { >= 80 => "", >= 50 => "", >= 20 => "", _ => "" };

    // DPI
    public Visibility DpiVisibility => Caps.Dpi ? Visibility.Visible : Visibility.Collapsed;
    public double DpiMin => Caps.DpiMin;
    public double DpiMax => Math.Max(Caps.DpiMax, Caps.DpiMin + 50);
    public double Dpi
    {
        get => Saved.Dpi ?? _state.Dpi ?? 800;
        set
        {
            var v = Math.Clamp((int)(Math.Round(value / 50) * 50), Caps.DpiMin, Math.Max(Caps.DpiMax, Caps.DpiMin));
            if (v == (int)Dpi) return;
            var s = Edit();
            s.Dpi = v;
            if (Caps.MaxStages > 0)
            {
                // Like Synapse: the current DPI is the active stage, so the DPI button cycles from where you are.
                var list = new List<int>(CurrentStages);
                int i = Math.Clamp(ActiveStage, 1, list.Count) - 1;
                list[i] = v;
                s.Stages = list;
                s.ActiveStage = i + 1;
                foreach (var st in Stages) st.Refresh();
            }
            Raise(nameof(Dpi));
            Raise(nameof(DpiText));
            foreach (var p in Presets) p.Refresh();
            Changed();
        }
    }
    public string DpiText => $"{Dpi:0}";

    // Stages
    public Visibility StagesVisibility => Caps.MaxStages > 0 ? Visibility.Visible : Visibility.Collapsed;
    public bool StagesSelectable => Caps.StageSelectable;
    public string StagesTitle => Caps.StageSelectable ? "The DPI button cycles through these." : "The DPI button cycles through these, and picks the active one.";
    public List<StageVm> Stages { get; }
    List<int> CurrentStages => Saved.Stages ?? _state.Stages ?? [400, 800, 1600, 3200, 6400];
    public int ActiveStage
    {
        get => Saved.ActiveStage ?? _state.ActiveStage ?? 1;
        set
        {
            var s = Edit();
            s.Stages ??= [.. CurrentStages];
            s.ActiveStage = value;
            if (value >= 1 && value <= s.Stages.Count) s.Dpi = s.Stages[value - 1]; // selecting a stage switches to its DPI
            Raise(nameof(Dpi));
            Raise(nameof(DpiText));
            foreach (var p in Presets) p.Refresh();
            Changed();
            foreach (var st in Stages) st.Refresh();
        }
    }
    public double StageValue(int i) => i < CurrentStages.Count ? CurrentStages[i] : 0;
    public void SetStage(int i, int v)
    {
        var list = new List<int>(CurrentStages);
        while (list.Count <= i) list.Add(800);
        v = Math.Clamp((int)(Math.Round(v / 50.0) * 50), Caps.DpiMin, Math.Max(Caps.DpiMax, Caps.DpiMin));
        if (list[i] == v) return;
        list[i] = v;
        var s = Edit();
        s.Stages = list;
        s.ActiveStage ??= ActiveStage;
        if (i + 1 == s.ActiveStage)
        {
            s.Dpi = v; // editing the active stage changes the current DPI too
            Raise(nameof(Dpi));
            Raise(nameof(DpiText));
            foreach (var p in Presets) p.Refresh();
        }
        Changed();
    }

    // Polling
    public Visibility PollVisibility => Caps.PollRates.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public List<string> PollOptions { get; }
    public int PollIndex
    {
        get => Array.IndexOf(Caps.PollRates, Saved.PollRate ?? _state.PollRate ?? 0);
        set
        {
            if (value < 0 || value >= Caps.PollRates.Length || Caps.PollRates[value] == Saved.PollRate) return;
            Edit().PollRate = Caps.PollRates[value];
            Changed();
        }
    }

    // Power
    public Visibility PowerVisibility => Caps.SleepTimeout || Caps.LowBatteryThreshold ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SleepVisibility => Caps.SleepTimeout ? Visibility.Visible : Visibility.Collapsed;
    public double SleepMin => Caps.SleepMinSeconds / 60.0;
    public double SleepMax => Math.Max(Caps.SleepMaxSeconds, Caps.SleepMinSeconds + 60) / 60.0;
    public double SleepMinutes
    {
        get => (Saved.SleepSeconds ?? _state.SleepSeconds ?? 300) / 60.0;
        set
        {
            var secs = (int)Math.Round(value) * 60;
            if (secs == Saved.SleepSeconds) return;
            Edit().SleepSeconds = secs;
            Raise(nameof(SleepText));
            Changed();
        }
    }
    public string SleepText => $"Sleep after {SleepMinutes:0} min idle";
    public Visibility LowBatteryVisibility => Caps.LowBatteryThreshold ? Visibility.Visible : Visibility.Collapsed;
    public double LowBattery
    {
        get => Saved.LowBatteryPercent ?? _state.LowBatteryPercent ?? 10;
        set
        {
            var v = (int)Math.Round(value);
            if (v == Saved.LowBatteryPercent) return;
            Edit().LowBatteryPercent = v;
            Raise(nameof(LowBatteryText));
            Changed();
        }
    }
    public string LowBatteryText => $"Low-battery warning at {LowBattery:0}%";
}

/// <summary>The devices in a list, the open one drawn as its kind in the middle, its settings at the right.</summary>
public sealed partial class DevicesPage : Page, IKeepsPlace
{
    public string? Place => _open && Open?.Card is { } c ? $"{_key}|{c.Tab}" : _key;

    sealed record Row(PeripheralCard Card, RadioButton Button, TextBlock Vital, StackPanel Battery);
    sealed record Said(Topic Topic, Button Button, TextBlock Value);

    readonly List<Row> _rows = [];
    readonly List<Said> _labels = [];
    string? _key, _section;
    string? _want; // the one chosen last: it opens again when it is plugged back in
    bool _loading;
    /// <summary>The settings show: only once one of them, or all, were chosen. A device opens on its drawing.</summary>
    bool _open;

    static App AppI => App.Instance!;
    static Stage? View => AppI.Stage;
    DevicePage? Open => Detail.Content as DevicePage;
    static Style Res(string key) => (Style)Application.Current.Resources[key];

    public DevicesPage()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Arrange();
        Keys.Picked += () => { if (!_open || Open?.Card?.Wide != true) { Open?.Open(PeripheralCard.KeysTab, "keys"); Unfold(true); } };
        KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Escape && _open) { Unfold(false); e.Handled = true; } };
        Loaded += (_, _) =>
        {
            AppI.Peripherals.Changed += OnChanged; AppI.LightingStateChanged += Relight; AppI.Peripherals.Watch(true);
            if (View is { } v) { v.Band = false; v.Arranged += Arrange; }
#if UITEST
            if (Environment.GetEnvironmentVariable("RIGCONTROL_KEYS") is { Length: > 0 } steps) { var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) }; wait.Tick += (_, _) => { wait.Stop(); Keys.Act(steps); }; wait.Start(); }
#endif
            Motion.Enter(ListScroll, x: -30); Motion.Enter(Panel, x: 60);
            Build();
        };
        Unloaded += (_, _) => { AppI.Peripherals.Changed -= OnChanged; AppI.LightingStateChanged -= Relight; AppI.Peripherals.Watch(false); Open?.End(); Keys.Show(null, null, null, false, false); };
    }

    /// <summary>A device key opens that device (from the overview), "key|tab" that part of it (from the search box).</summary>
    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        if ((e.Parameter as string)?.Split('|') is not [var key, .. var tab]) return;
        _key = _want = key;
        if (tab is [var open]) { PeripheralCard.OpenTabs[key] = open; _open = true; }
    }

    /// <summary>The PC comes back before the next page arranges it.</summary>
    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        if (View is { } v) { v.Arranged -= Arrange; v.Alone = null; v.Uncovered = true; }
    }

    // ---- the list

    void OnChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        var hub = AppI.Peripherals;
        if (!hub.Devices.Select(d => d.Key).SequenceEqual(_rows.Select(r => r.Card.Key))) { Build(); return; }
        foreach (var r in _rows) { r.Card.Update(hub.States.GetValueOrDefault(r.Card.Key)); Say(r); }
        SayLabels();
    });
    void Relight() { View?.Remodel(); Arrange(); }

    void Build()
    {
        var hub = AppI.Peripherals; _loading = true; _rows.Clear(); List.Children.Clear();
        foreach (var d in hub.Devices)
        {
            var card = new PeripheralCard(d, hub.States.GetValueOrDefault(d.Key));
            var vital = new TextBlock { Style = Res("Caption"), TextTrimming = TextTrimming.CharacterEllipsis };
            var battery = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Children = { new FontIcon { FontSize = 13 }, new TextBlock { FontSize = 13 } } };
            var line = new Grid { ColumnSpacing = 10, RowSpacing = 1, ColumnDefinitions = { new() { Width = GridLength.Auto }, new(), new() { Width = GridLength.Auto } }, RowDefinitions = { new(), new() } };
            void Put(FrameworkElement e, int column, int row, int across = 1) { Grid.SetColumn(e, column); Grid.SetRow(e, row); Grid.SetColumnSpan(e, across); line.Children.Add(e); }
            var icon = new FontIcon { Glyph = card.Glyph, FontSize = 16, Width = 20, VerticalAlignment = VerticalAlignment.Center }; Grid.SetRowSpan(icon, 2); Put(icon, 0, 0);
            Put(new TextBlock { Text = card.Name, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis }, 1, 0); Put(battery, 2, 0); Put(vital, 1, 1, 2);
            var b = new RadioButton { Style = Res("ListRow"), GroupName = "Devices", Padding = new(14, 7, 10, 8), Content = line, IsChecked = false };
            b.Checked += (_, _) => { if (!_loading) { _want = card.Key; Select(card.Key); } }; List.Children.Add(b); var r = new Row(card, b, vital, battery); _rows.Add(r); Say(r);
        }
        bool none = _rows.Count == 0; Empty.Visibility = none ? Visibility.Visible : Visibility.Collapsed; Panel.Visibility = Drawn.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        _loading = false;
        Select(_rows.FirstOrDefault(r => r.Card.Key == _want)?.Card.Key ?? _rows.FirstOrDefault(r => r.Card.Key == _key)?.Card.Key ?? _rows.FirstOrDefault()?.Card.Key); // the same one stays open when others come and go
    }

    static void Say(Row r)
    {
        var c = r.Card; r.Vital.Text = c.Vital; r.Battery.Visibility = c.BatteryVisibility; ((FontIcon)r.Battery.Children[0]).Glyph = c.BatteryGlyph; ((TextBlock)r.Battery.Children[1]).Text = c.BatteryText;
        AutomationProperties.SetName(r.Button, c.Name); AutomationProperties.SetItemStatus(r.Button, c.Vital + (c.BatteryText.Length > 0 ? $", battery {c.BatteryText}" : ""));
    }

    /// <summary>Opens a device's settings and draws it.</summary>
    void Select(string? key)
    {
        _loading = true; foreach (var r in _rows) if (r.Card.Key == key) r.Button.IsChecked = true; _loading = false;
        if (key is null) { _key = null; Detail.Content = null; if (View is { } v) v.Alone = null; Arrange(); return; }
        if (key != _key || Open is null)
        {
            if (key != _key) _open = false;
            (_key, _section) = (key, null); // the one that's open stays as it is
            Detail.Navigate(typeof(DevicePage), key, new Microsoft.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo()); Detail.BackStack.Clear();
            if (Open is { } page) { page.About += s => { if (page == Open && s != _section) { _section = s; Arrange(); } }; page.Moved += () => { if (page == Open) { SayRow(); Arrange(); } }; }
        }
        if (View is { } view && _rows.FirstOrDefault(r => r.Card.Key == key)?.Card is { } card) view.Alone = (card.LightingKey ?? card.Key, card.Look);
        Arrange();
    }
    void SayRow() { if (_rows.FirstOrDefault(r => r.Card.Key == _key) is { } r) Say(r); }

    /// <summary>Shows the settings beside the drawing (under a keyboard, for its keys), or puts them away.</summary>
    void Unfold(bool open)
    {
        bool was = _open; _open = open; if (!open) _section = null; Arrange();
        if (open && !was) Motion.Enter(Panel, x: 60); else if (!open && was) All.Focus(FocusState.Programmatic);
    }
    void All_Click(object sender, RoutedEventArgs e) => Unfold(true);
    void Close_Click(object sender, RoutedEventArgs e) => Unfold(false);

    // ---- the device and its labels

    void Arrange()
    {
        double w = ActualWidth, h = ActualHeight; if (w < 1 || View is not { ActualHeight: > 1 } v) return;
        FootRow.Height = new(v.FooterHeight); double left = 34 + ListScroll.Width + 24, bottom = h - v.FooterHeight; bool shown = _key is not null && (_open || v.Problem is not null), plain = PeripheralCard.PlainKeys = KeyPicker.Plain(v), keys = shown && Open?.Card?.Wide == true;
        bool wide = keys && plain, below = keys && !plain; // the keys' settings go under the keyboard, which needs the width; only the plain keys cover it
        Panel.Visibility = shown ? Visibility.Visible : Visibility.Collapsed; Shut.Visibility = v.Problem is null ? Visibility.Visible : Visibility.Collapsed; if (Open is { } page) page.Shown = shown;
        Panel.Width = keys ? w - left : Math.Clamp(w * .36, 392, 540); Panel.Height = below ? Math.Clamp(h * .4, 236, 400) : double.NaN; Panel.VerticalAlignment = below ? VerticalAlignment.Bottom : VerticalAlignment.Stretch; Panel.Margin = new(0, below ? 0 : 64, 0, 0);
        v.Uncovered = !wide && _key is not null; Hud.Visibility = wide ? Visibility.Collapsed : Visibility.Visible; All.Visibility = shown || _key is null ? Visibility.Collapsed : Visibility.Visible;
        if (wide || _key is null || v.Alone is not { } alone) { Label([], 0, 0, 0, 0); Keys.Show(null, null, null, false, false); return; }
        double right = shown && !below ? w - Panel.Width : w - 34; if (below) bottom -= Panel.Height - 34; const double Wide = 138; bool labels = !below && right - left > (alone.Look.Type == RgbDeviceType.Keyboard ? 700 : 500); // too narrow for words beside it: the settings say it all
        double x0 = labels ? left + Wide + 26 : left + 10, x1 = labels ? right - Wide - 38 : right - 24;
        var parts = Desk.Parts(alone.Look); string? part = below ? "keys" : _section is null ? null : DevicePart.Of(_section); All.Margin = new((x0 + x1) / 2 - 62, 0, 0, 14); All.Width = 124;
        var shot = Shots.Device(v.Model, alone.Look, part is not null && parts.ContainsKey(part) ? part : null, (float)w, (float)h, new((float)x0, 90, (float)x1, (float)bottom - (shown ? 50 : 84)));
        var topics = labels && Open?.Card is { } card ? card.Topics() : [];
        // each on the side its part is on, in the order of their heights: the lines don't cross
        var vp = shot.Matrix((float)w, (float)h, out _); var at = topics.Select(t => (Topic: t, Anchor: parts.TryGetValue(t.Part, out var p) ? p : parts.TryGetValue("body", out p) ? p : (Vector3?)null)).Select(t => (t.Topic, t.Anchor, On: t.Anchor is { } a ? Shot.Project(vp, a, (float)w, (float)h) : new Vector2(float.MaxValue))).OrderBy(t => t.On.X).Take(10).ToList();
        int half = Math.Clamp(at.Count(t => t.On.X < (x0 + x1) / 2), at.Count - 5, 5); var lines = new List<Leader>(); Label([.. at.Select(t => t.Topic)], left, right, bottom, Wide);
        for (int side = 0; side < 2; side++)
        {
            var column = (side == 0 ? at.Take(half) : at.Skip(half)).ToList(); if (column.Count == 0) continue;
            double[] tall = [.. column.Select(_ => Math.Min(84, (bottom - 150) / column.Count))]; Vector2[] to = [.. column.Select(t => t.Anchor is null ? new(t.On.X, (float)bottom) : t.On)]; double from = side == 0 ? left + Wide + 20 : right - Wide - 32;
            var order = LabelColumn.Order(to, tall, from, 90, bottom - 20, 27); var tops = LabelColumn.Spread([.. order.Select(i => to[i].Y - 27.0)], tall, 90, bottom - 20);
            for (int i = 0; i < order.Length; i++)
            {
                var t = column[order[i]]; double top = tops[i];
                var label = _labels.First(l => l.Topic.Name == t.Topic.Name); double x = side == 0 ? left : right - Wide - 12; Canvas.SetLeft(label.Button, x); Canvas.SetTop(label.Button, top);
                if (t.Anchor is { } a) lines.Add(side == 0 ? new(a, (float)(x + Wide + 4), (float)(x + Wide + 20), (float)top + 27, t.Topic.Name) : new(a, (float)x - 4, (float)x - 20, (float)top + 27, t.Topic.Name));
            }
        }
        bool pick = !plain && Open?.Card is { KeysVisibility: Visibility.Visible }; // what sits on the keys has to stay on them
        bool moves = v.Shot != shot && _size == (w, h); v.Go(shot, [.. lines], leading: true, tilt: !pick, glide: _size == (w, h), bottom: h - v.FooterHeight); _size = (w, h); SayLabels();
        Keys.Show(pick ? Open!.Card : null, alone.Look, p => Shot.Project(vp, p, (float)w, (float)h), below, moves);
    }
    (double, double) _size;

    /// <summary>One button per topic; those that are there already stay.</summary>
    void Label(List<Topic> topics, double left, double right, double bottom, double wide)
    {
        if (_labels.Select(l => l.Topic.Name + l.Topic.Section).Order().SequenceEqual(topics.Select(t => t.Name + t.Section).Order())) return;
        _labels.Clear(); Hud.Children.Clear();
        foreach (var t in topics)
        {
            var value = new TextBlock { FontSize = 17, TextTrimming = TextTrimming.CharacterEllipsis };
            var b = new Button { Style = Res("Plain"), Width = wide, Padding = new(10, 5, 10, 6), Content = new StackPanel { Children = { new TextBlock { Text = t.Name, Style = Res("Caption"), TextTrimming = TextTrimming.CharacterEllipsis }, value } } };
            b.Click += (_, _) => { _section = t.Section; Unfold(true); Open?.Open(t.Tab, t.Section); Arrange(); };
            Hud.Children.Add(b); _labels.Add(new(t, b, value));
        }
        Motion.Enter(Hud, y: 10);
    }

    void SayLabels()
    {
        if (_labels.Count == 0 || Open?.Card is not { } card) return;
        var now = card.Topics();
        foreach (var l in _labels) if (now.FirstOrDefault(t => t.Name == l.Topic.Name) is { } t && l.Value.Text != t.Value) { l.Value.Text = t.Value; AutomationProperties.SetName(l.Button, $"{t.Name}, {t.Value}"); ToolTipService.SetToolTip(l.Button, t.Value); }
    }

    // ---- the foot

    /// <summary>The searchable list of supported devices (Back returns here).</summary>
    void Supported_Click(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(SupportedPage), null, new Microsoft.UI.Xaml.Media.Animation.DrillInNavigationTransitionInfo());

    /// <summary>Looks for devices again; the button says so for a few seconds while detection runs.</summary>
    async void Rescan_Click(object sender, RoutedEventArgs e)
    {
        RescanButton.IsEnabled = false;
        RescanText.Text = "Scanning…";
        AppI.Peripherals.Rescan();
        await Task.Delay(TimeSpan.FromSeconds(2)); // the list refreshes when the scan finishes; this is just feedback
        RescanButton.IsEnabled = true;
        RescanText.Text = "Rescan";
    }
}
