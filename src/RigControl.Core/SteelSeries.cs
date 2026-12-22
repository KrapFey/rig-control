using System.Diagnostics;
using HidSharp;

namespace RigControl.Core;

/// <summary>
/// SteelSeries Apex Pro keyboards with adjustable switches: one actuation depth for every analog key, rapid trigger, rapid
/// tap, the configs kept in the keyboard, and its little screen. Two sets of commands:
/// <list type="bullet">
/// <item>Apex Pro, Apex Pro TKL (2019) and Apex Pro Gen 3, all on firmware 4.16.8: from steelmc (MIT), whose reading of
/// the firmware says the three run the same code. Every command here was tried on an original Apex Pro.</item>
/// <item>Apex Pro TKL (2023), TKL Gen 3 and Mini, wired: from the OpenMouse keyboard-protocol project, steelseriesgg-rs,
/// omni (tried on a TKL Gen 3) and websteel (tried on a Mini).</item>
/// </list>
/// A model whose commands were read from one firmware is left alone on any other. Settings live in the keyboard's memory: a
/// replug restores its own config, and RigControl applies its settings again when the keyboard appears. Only "save to a
/// config" writes the keyboard's flash, and only when the user picks it.
/// </summary>
public sealed class SteelSeriesKeyboard : IPeripheral
{
    /// <summary>
    /// Sends one report (report id 0 first): up to 65 bytes as an output report, longer as a feature report. With
    /// <paramref name="valid"/>, returns the reply it accepts, without the report id.
    /// </summary>
    internal delegate byte[]? Transport(byte[] report, Func<byte[], bool>? valid);

    /// <summary>
    /// One model. <paramref name="Old"/>: the 2019 command set. <paramref name="Firmware"/>: the only one its commands are known
    /// for (null: any). <paramref name="ScreenColumns"/>: its screen takes bytes of 8 pixels downwards rather than across (null: no screen).
    /// </summary>
    internal sealed record Model(int Pid, string Name, bool Old, string? Firmware, (int tenths, byte press, byte release)[] Levels, bool? ScreenColumns)
    {
        /// <summary>Settings can be read back (the 2019 set always can).</summary>
        public bool Reads { get; init; }
        /// <summary>Its configs can be switched and rapid tap set, though not read back.</summary>
        public bool Tap { get; init; }
    }

    internal static readonly Model[] Models =
    [
        new(0x1610, "SteelSeries Apex Pro", true, "4.16.8", OldLevels(), false) { Reads = true },
        new(0x1614, "SteelSeries Apex Pro TKL", true, "4.16.8", OldLevels(), false) { Reads = true },
        new(0x1640, "SteelSeries Apex Pro Gen 3", true, "4.16.8", OldLevels(), true) { Reads = true },
        new(0x1628, "SteelSeries Apex Pro TKL (2023)", false, null, [.. TklLevels().Select((l, i) => (i + 1, l.press, l.release))], false),
        new(0x1642, "SteelSeries Apex Pro TKL Gen 3", false, "1.19.7",
        [
            (1, 4, 4), (2, 4, 3), (4, 7, 5), (6, 10, 8), (8, 13, 11), (10, 17, 15), (12, 22, 19), (14, 27, 24), (16, 34, 30), (18, 40, 37),
            (20, 49, 44), (22, 59, 54), (24, 72, 65), (26, 86, 79), (28, 103, 94), (30, 124, 113), (32, 148, 136), (34, 180, 164), (37, 209, 199), (40, 219, 213),
        ], true) { Reads = true },
        new(0x161E, "SteelSeries Apex Pro Mini", false, "1.19.7",
        [
            (1, 6, 6), (2, 6, 5), (3, 7, 6), (4, 9, 7), (5, 11, 9), (6, 13, 11), (7, 15, 13), (8, 18, 15), (9, 20, 18), (10, 23, 20),
            (11, 25, 23), (12, 28, 25), (13, 31, 28), (14, 35, 31), (15, 38, 35), (16, 42, 38), (17, 46, 42), (18, 50, 46), (19, 54, 50), (20, 59, 54),
            (21, 64, 59), (22, 70, 64), (23, 76, 70), (24, 83, 76), (25, 90, 83), (26, 97, 90), (27, 105, 97), (28, 114, 105), (29, 123, 114), (30, 133, 123),
            (31, 145, 133), (32, 157, 145), (33, 171, 157), (34, 185, 171), (35, 193, 185), (36, 201, 193), (37, 209, 201), (38, 218, 209), (39, 218, 211), (40, 218, 213),
        ], null) { Tap = true },
    ];

    /// <summary>The 68 analog keys by HID usage, in GG's table order.</summary>
    static readonly byte[] TklKeys =
    [
        0x35, 0x1e, 0x1f, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x2d, 0x2e, 0x89,
        0x2b, 0x14, 0x1a, 0x08, 0x15, 0x17, 0x1c, 0x18, 0x0c, 0x12, 0x13, 0x2f, 0x30, 0x31,
        0x39, 0x04, 0x16, 0x07, 0x09, 0x0a, 0x0b, 0x0d, 0x0e, 0x0f, 0x33, 0x34, 0x32, 0x28,
        0xe1, 0x64, 0x1d, 0x1b, 0x06, 0x19, 0x05, 0x11, 0x10, 0x36, 0x37, 0x38, 0x87, 0xe5,
        0xe0, 0xe3, 0xe2, 0x8b, 0x2c, 0x8a, 0x88, 0xe6, 0xe7, 0xf0, 0xe4, 0x2a,
    ];
    /// <summary>GG's (actuation, reset) raw pair for 0.1 … 4.0 mm in 0.1 mm steps on the TKL (2023).</summary>
    static (byte press, byte release)[] TklLevels() =>
    [
        (5, 5), (5, 4), (6, 5), (8, 6), (10, 8), (12, 10), (14, 12), (16, 14), (18, 16), (21, 18),
        (24, 21), (27, 24), (30, 27), (33, 29), (36, 33), (39, 36), (43, 40), (47, 42), (52, 47), (57, 52),
        (62, 57), (68, 62), (74, 68), (81, 74), (88, 81), (95, 87), (104, 95), (114, 104), (124, 114), (134, 123),
        (147, 134), (161, 147), (175, 161), (189, 174), (197, 189), (206, 197), (215, 206), (224, 215), (224, 217), (224, 219),
    ];

    /// <summary>Keys with a sensor, by HID usage (LGUI can't be changed this way, so it isn't here).</summary>
    static readonly byte[] OldKeys =
    [
        0x35, 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x2D, 0x2E, 0x89, 0x2B, 0x14, 0x1A, 0x08, 0x15,
        0x17, 0x1C, 0x18, 0x0C, 0x12, 0x13, 0x2F, 0x30, 0x31, 0x39, 0x04, 0x16, 0x07, 0x09, 0x0A, 0x0B, 0x0D, 0x0E, 0x0F,
        0x33, 0x34, 0x32, 0x28, 0xE1, 0x64, 0x1D, 0x1B, 0x06, 0x19, 0x05, 0x11, 0x10, 0x36, 0x37, 0x38, 0x87, 0xE5, 0xE0,
        0xE2, 0x8B, 0x2C, 0x8A, 0x88, 0xE6, 0xE7, 0xF0, 0xE4, 0x2A,
    ];
    /// <summary>The 2019 firmware's 20 actuation levels (tenths of a mm), and the thresholds its press and release points come from.</summary>
    static (int, byte, byte)[] OldLevels()
    {
        int[] tenths = [1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 22, 24, 26, 28, 30, 32, 34, 37, 40];
        byte[] t =
        [
            5, 5, 4, 5, 6, 8, 10, 12, 14, 16, 18, 21, 23, 26, 28, 31, 34, 38, 42, 46, 50, 55, 60, 65, 71, 77, 84, 91, 99, 108,
            118, 128, 139, 151, 165, 180, 201, 206, 210, 215,
        ];
        return [.. tenths.Select((mm, i) => i == 0 ? (mm, t[1], t[1]) : i == tenths.Length - 1 ? (mm, t[^1], t[^2]) : (mm, t[2 * i + 2], t[2 * i + 1]))];
    }

    const byte Rapid = 2, Normal = 0;
    static readonly double[] Distances = [0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0, 1.5, 2.0];
    const byte W = 0x1A, A = 0x04, S = 0x16, D = 0x07;
    static readonly (byte a, byte b)[][] TapPairs = [[(A, D)], [(W, S)], [(A, D), (W, S)]];

    readonly Model _m;
    readonly Transport _io;
    readonly IDisposable? _owner;
    readonly byte[] _keys; // the keys this keyboard really has
    readonly RazerExtra[] _extras;
    int _tapOn = -1, _tapKeys = -1, _tapMode, _config = -1; // as read, or as last set where the keyboard can't be asked
    Dictionary<(byte layer, byte key), byte[]> _bound = []; // what the keys send, read again when the config changes
    int _boundIn = -1, _deepAt;

    public string Key { get; }
    public string Name => _m.Name;
    public string Kind => "Keyboard";
    public string Source => _m.Old ? "SteelSeries protocol · from steelmc" : "SteelSeries protocol · from OpenMouse, omni and websteel";
    public PeripheralCaps Caps { get; }

    internal SteelSeriesKeyboard(Model model, Transport io, IDisposable? owner = null)
    {
        _m = model;
        _io = io;
        _owner = owner;
        Key = $"steelseries/{model.Pid:X4}";
        _keys = model.Old ? FittedOldKeys() : TklKeys;
        _extras = [.. Extras()];
        Caps = new PeripheralCaps { ActuationMm = [.. model.Levels.Select(l => l.tenths / 10.0)], RapidTrigger = true, Extras = [.. _extras.Select(e => e.Setting)] };
    }

    IEnumerable<RazerExtra> Extras()
    {
        const string rapid = "RAPID TRIGGER AND RAPID TAP", kept = "CONFIGS KEPT IN THE KEYBOARD";
        if (_m.Old || _m.Reads || _m.Tap)
            yield return new(new() { Id = "rapidDistance", Group = rapid, Label = "Rapid trigger: travel that counts", Choices = [.. Distances.Select(d => $"{d:0.0} mm")] },
                () => ReadDistance(), i => SetPerKey(_m.Old ? 0x34 : 0x65, (byte)Math.Round(Distances[i] * 10)));
        if (_m.Old || _m.Tap)
        {
            yield return new(new() { Id = "rapidTap", Group = rapid, Label = "Rapid tap (of two keys, one counts)" }, () => _tapOn, on =>
            {
                Send(_m.Old ? [0x1A, (byte)on] : [0x38, 0x66, (byte)on]);
                _tapOn = on;
            });
            yield return new(new() { Id = "rapidTapKeys", Group = rapid, Label = "Rapid tap keys", Choices = ["A and D", "W and S", "A and D, W and S"] },
                () => _tapKeys, k => SetPairs(k, _tapMode));
            yield return new(new() { Id = "rapidTapMode", Group = rapid, Label = "With both keys held", Choices = ["The last pressed counts", "A or W counts", "D or S counts", "Neither counts"] },
                () => _tapMode, m =>
                {
                    _tapMode = m;
                    if (_tapKeys >= 0) SetPairs(_tapKeys, m); // pairs RigControl doesn't know are left alone
                });
        }
        if (_m.Old)
        {
            foreach (var (key, name) in Remappable)
                yield return new(new() { Id = $"key{key:X2}", Group = "WHAT KEYS DO", Label = name, Choices = KeyLabels },
                    () => _bound.TryGetValue((0, key), out var r) ? KeyAction(key, r) : null, i => Bind(0, key, i == 1 ? [0x51, key, 0, 0, 0] : KeyActions[i].record));
            yield return new(new() { Id = "deepW", Group = "WHAT KEYS DO", Label = "W, pressed almost all the way, adds", Choices = [.. Deep.Select(d => d.label)] },
                () => !_bound.TryGetValue((2, W), out var r) ? null : _deepAt == 0xFF ? 0 : Array.FindIndex(Deep, d => d.key != 0 && r.AsSpan().SequenceEqual(new byte[] { 0x51, d.key, 0, 0, 0 })), i =>
                {
                    if (i > 0) Bind(2, W, [0x51, Deep[i].key, 0, 0, 0]);
                    var (press, release) = i > 0 ? Level(3.4) : ((byte)0xFF, (byte)0xFF);
                    Send([0x33, 2, 1, W, press, release]);
                    _deepAt = press;
                });
        }
        string[] five = ["Config 1", "Config 2", "Config 3", "Config 4", "Config 5"];
        if (_m.Old || _m.Tap)
            yield return new(new() { Id = "config", Group = kept, Label = "Config in use", Choices = five, Live = true, Loads = true }, () => _config, i =>
            {
                Send(_m.Old ? [0x89, (byte)(i + 1)] : [0xB2, (byte)i]);
                if (!_m.Old) { Thread.Sleep(100); Send([0x34]); } // as GG does after a switch
                _config = i;
                Thread.Sleep(600); // it loads the config from flash
            });
        if (_m.Old)
            yield return new(new()
            {
                Id = "saveConfig", Group = kept, Label = "Save the settings in use to", Choices = five, Live = true,
                Confirm = "The keyboard's settings as they are now replace what's in this config, and stay when it's unplugged. This can't be undone.",
            }, () => -1, i =>
            {
                Send([0x09, (byte)(i + 1)]);
                for (int wait = 0; wait < 20 && ReadConfig() is null; wait++) Thread.Sleep(100); // it doesn't answer while it writes
            });
        if (_m.ScreenColumns is not null)
            yield return new(new() { Id = "screen", Group = "SCREEN", Label = "The keyboard's screen shows", Choices = ["Its own", "Temperatures", "Clock"], Host = true }, () => _screen, SetScreen);
    }

    public static List<IPeripheral> FindAll()
    {
        var found = new List<IPeripheral>();
        foreach (var dev in DeviceList.Local.GetHidDevices(0x1038))
        {
            try
            {
                if (Models.FirstOrDefault(m => m.Pid == dev.ProductID) is not { } model || !IsVendorCollection(dev) || dev.GetMaxOutputReportLength() != 65
                    || dev.GetMaxFeatureReportLength() < 513 || found.Any(f => f.Key == $"steelseries/{model.Pid:X4}") || !dev.TryOpen(out HidStream s)) continue;
                var io = HidTransport(s, dev.GetMaxFeatureReportLength());
                if (model.Firmware is { } known && FirmwareOf(io) is var fw && fw != known)
                {
                    AppConfig.Log?.Invoke($"steelseries: {model.Name} firmware {fw ?? "unknown"} isn't the one its commands were checked on ({known}); left alone");
                    s.Dispose();
                    continue;
                }
                found.Add(new SteelSeriesKeyboard(model, io, s));
            }
            catch (Exception e) { AppConfig.Log?.Invoke($"steelseries: {e.Message}"); }
        }
        return found;
    }

    /// <summary>The firmware version, asked with 90: "4.16.8" (the newer keyboards put 90 00 before it).</summary>
    internal static string? FirmwareOf(Transport io)
    {
        static string Text(byte[] r) => System.Text.Encoding.ASCII.GetString(r.AsSpan(r[0] == 0x90 ? 2 : 0)).Split('\0')[0];
        return io([0, 0x90], r => r.Length >= 16 && Version.TryParse(Text(r), out _)) is { } reply ? Text(reply) : null;
    }

    /// <summary>The command interface: vendor usage page 0xFFC0.</summary>
    static bool IsVendorCollection(HidDevice dev)
    {
        var d = dev.GetRawReportDescriptor();
        return d.Length >= 3 && d[0] == 0x06 && d[1] == 0xC0 && d[2] == 0xFF;
    }

    static Transport HidTransport(HidStream s, int featureLength)
    {
        var gate = new object(); // the screen is drawn from its own thread
        s.ReadTimeout = 30;
        return (report, valid) =>
        {
            lock (gate)
            {
                bool feature = report.Length > 65;
                var buf = new byte[feature ? featureLength : 65];
                report.AsSpan(0, Math.Min(report.Length, buf.Length)).CopyTo(buf);
                // Replies carry no number: retry a few times, as a reply right after a write can get lost.
                for (int attempt = 0; attempt < (valid is null ? 1 : 10); attempt++)
                {
                    if (feature) s.SetFeature(buf); else s.Write(buf);
                    if (valid is null) { Thread.Sleep(feature ? 13 : 5); return null; } // a write that arrives straight after another replaces it
                    if (feature)
                    {
                        Thread.Sleep(13);
                        var got = new byte[featureLength];
                        s.GetFeature(got);
                        if (valid(got[1..])) return got[1..];
                        continue;
                    }
                    var clock = Stopwatch.StartNew();
                    var r = new byte[65];
                    while (clock.ElapsedMilliseconds < 30)
                    {
                        int n;
                        try { n = s.Read(r, 0, r.Length); } catch (TimeoutException) { break; }
                        var data = r.AsSpan(1, Math.Max(0, n - 1)).ToArray(); // drop the report id Windows puts first
                        if (valid(data)) return data;
                    }
                }
                return null;
            }
        };
    }

    void Send(byte[] command) => _io([0, .. command], null);

    // ---- the 2019 command set

    /// <summary>Asks a per-key read command about keys, 12 at a time (10 with a layer); yields (hid, reply bytes after the hid).</summary>
    IEnumerable<(byte hid, byte[] value)> PerKey(byte command, int stride, byte[] keys, byte? layer = null)
    {
        foreach (var part in keys.Chunk(layer is null ? 12 : 10))
        {
            byte[] head = layer is byte l ? [0, command, l, (byte)part.Length] : [0, command, (byte)part.Length];
            var req = new byte[65];
            head.CopyTo(req, 0);
            for (int i = 0; i < part.Length; i++) req[head.Length + i * stride] = part[i];
            var reply = _io(req, r => r.Length >= part.Length * stride && part.Select((h, i) => r[i * stride] == h).All(x => x));
            if (reply is null) yield break;
            for (int i = 0; i < part.Length; i++) yield return (part[i], reply[(i * stride + 1)..((i + 1) * stride)]);
        }
    }

    /// <summary>Keys whose calibration shows a switch is fitted (ISO and JIS keys only exist on some boards; the original Apex Pro reports them all).</summary>
    byte[] FittedOldKeys()
    {
        var fitted = PerKey(0xDA, 5, OldKeys)
            .Where(k => (k.value[0] | k.value[1] << 8, k.value[2] | k.value[3] << 8) is var (top, rest) && (top, rest) != (2900, 928) && top > rest && rest > 0)
            .Select(k => k.hid).ToArray();
        return fitted.Length > 0 ? fitted : OldKeys;
    }

    int? ReadConfig() => _io([0, 0xE2], r => r[0] is >= 1 and <= 5) is { } r ? r[0] - 1 : null;

    /// <summary>Rapid tap: on, which of <see cref="TapPairs"/> (-1: others), and what counts with both held. Ten slots of {slot, key, key, mode, 0, 0}.</summary>
    (int on, int keys, int mode)? ReadTap()
    {
        if (_io([0, 0x9A], r => r[0] <= 1 && r.AsSpan(1).IndexOfAnyExcept((byte)0) < 0) is not { } on || _io([0, 0x9B, 10, 0], r => r.Length >= 63 && r[0] == 0x9B && r[2] == 10) is not { } r) return null;
        var set = Enumerable.Range(0, 10).Select(i => (a: r[4 + 6 * i], b: r[5 + 6 * i], mode: r[6 + 6 * i] & 0x7F)).Where(p => p.a != 0 && p.b != 0).ToList();
        int mode = set.Count > 0 && set.All(p => p.mode == set[0].mode) && set[0].mode <= 3 ? set[0].mode : -1;
        return (on[0], Array.FindIndex(TapPairs, t => t.SequenceEqual(set.Select(p => (p.a, p.b)))), mode);
    }

    /// <summary>Keys people move most. ponytail: a choice for every key would need a keyboard drawing to pick from; the commands take any key.</summary>
    static readonly (byte key, string name)[] Remappable =
    [
        (0x39, "Caps Lock"), (0xE0, "Left Ctrl"), (0xE3, "Left Win"), (0xE2, "Left Alt"), (0xE6, "Right Alt"), (0xE4, "Right Ctrl"),
        (0x46, "Print Screen"), (0x47, "Scroll Lock"), (0x48, "Pause"), (0x49, "Insert"), (0x4B, "Page Up"), (0x4E, "Page Down"),
    ];
    static readonly (string label, byte key)[] Deep = [("Nothing", 0), ("Left Shift (sprint)", 0xE1), ("Left Ctrl", 0xE0), ("Space", 0x2C), ("E", 0x08), ("F", 0x09)];

    /// <summary>What a key can do: a kind (0 nothing, 51 up to four keys, 61 a media key) and four bytes. The list is the Razer mouse buttons', where it fits.</summary>
    static readonly (string label, byte[] record)[] KeyActions =
    [
        ("Something else (kept)", []), ("Its own key", []),
        ("Left Ctrl", [0x51, 0xE0, 0, 0, 0]), ("Left Shift", [0x51, 0xE1, 0, 0, 0]), ("Left Alt", [0x51, 0xE2, 0, 0, 0]), ("Windows", [0x51, 0xE3, 0, 0, 0]),
        ("Caps Lock", [0x51, 0x39, 0, 0, 0]), ("Print Screen", [0x51, 0x46, 0, 0, 0]),
        .. RazerButtons.Actions.Select(a => (a.label, KeyRecord(a.binding))).Where(a => a.Item2.Length > 0),
    ];
    static readonly string[] KeyLabels = [.. KeyActions.Select(a => a.label)];

    static byte[] KeyRecord(byte[] razer) => razer switch
    {
        [0, ..] => new byte[5],
        [2, _, var mods, var key, ..] => [.. new byte[] { 0x51 }.Concat(Enumerable.Range(0, 4).Where(i => (mods >> i & 1) != 0).Select(i => (byte)(0xE0 + i))).Append(key).Concat(new byte[4]).Take(5)],
        [10, _, _, var usage, ..] => [0x61, usage, 0, 0, 0],
        _ => [],
    };

    static int KeyAction(byte key, byte[] r) => r.AsSpan().SequenceEqual(new byte[] { 0x51, key, 0, 0, 0 }) ? 1
        : r[0] == 0 ? Array.FindIndex(KeyActions, a => a.record is [0, ..]) : Math.Max(0, Array.FindIndex(KeyActions, a => a.record.AsSpan().SequenceEqual(r)));

    void Bind(byte layer, byte key, byte[] record)
    {
        if (record.Length != 5) return; // "kept"
        Send([0x63, layer, 1, key, .. record]);
        if (PerKey(0xE3, 6, [key], layer).Select(k => k.value).FirstOrDefault() is { } got) _bound[(layer, key)] = got;
    }

    void ReadBindings()
    {
        var bound = PerKey(0xE3, 6, [.. Remappable.Select(k => k.key)], 0).ToDictionary(k => ((byte)0, k.hid), k => k.value);
        foreach (var (key, value) in PerKey(0xE3, 6, [W], 2)) bound[(2, key)] = value;
        if (bound.Count <= Remappable.Length || PerKey(0xB3, 3, [W], 2).FirstOrDefault().value is not { } deep) return; // asked again next time
        (_bound, _boundIn, _deepAt) = (bound, _config, deep[0]);
    }

    // ---- both

    void SetPairs(int choice, int mode)
    {
        _tapKeys = choice;
        var pairs = TapPairs[choice];
        var slots = Enumerable.Range(0, 10).SelectMany(i => i < pairs.Length ? new byte[] { (byte)i, pairs[i].a, pairs[i].b, (byte)Math.Max(0, mode), 0, 0 } : [(byte)i, 0, 0, 0, 0, 0]);
        Send(_m.Old ? [0x1B, 10, .. slots] : [0x38, 0x67, 10, .. slots]);
    }

    /// <summary>One value for every key: the release mode or the rapid trigger distance.</summary>
    void SetPerKey(int command, byte value)
    {
        if (!_m.Old) { SendFeature([0x38, (byte)command, (byte)_keys.Length, .. _keys.SelectMany(k => new[] { k, value })]); return; }
        foreach (var part in _keys.Chunk(30)) Send([(byte)command, (byte)part.Length, .. part.SelectMany(k => new[] { k, value })]);
    }

    void SendFeature(byte[] command) => _io([0, .. command], null);

    /// <summary>The newer set's read-back: B8 and the table asked for, answered with 00 B8 00 (table) 44 …; null where it isn't known to work.</summary>
    List<byte[]>? Table(byte table, int stride)
    {
        int head = table == 0x61 ? 5 : 4; // after the report id: B8 00 table count [layer]
        var req = new byte[66]; // longer than an output report: a feature report
        (req[1], req[2], req[3]) = (0xB8, table, (byte)_keys.Length);
        var r = _io(req, r => r.Length >= head + _keys.Length * stride && r[0] == 0xB8 && r[1] == 0 && r[2] == table && r[3] == _keys.Length);
        return r is null ? null : [.. r.Skip(head).Take(_keys.Length * stride).Chunk(stride).Where(k => k[0] is not (0x32 or 0x64 or >= 0x87 and <= 0x8B))];
    }

    static byte? Most(IEnumerable<byte>? values) => values?.GroupBy(v => v).MaxBy(g => g.Count())?.Key;

    int? ReadDistance() => (_m.Old ? Most(PerKey(0xB4, 2, _keys).Select(k => k.value[0])) : _m.Reads ? Most(Table(0x65, 2)?.Select(k => k[1])) : 0) is byte v
        ? Array.IndexOf(Distances, v / 10.0) : _m.Old || _m.Reads ? null : -1;

    internal (byte press, byte release) Level(double mm)
    {
        var l = _m.Levels.MinBy(l => Math.Abs(l.tenths / 10.0 - mm));
        return (l.press, l.release);
    }

    public PeripheralState Read()
    {
        if (_m.Old)
        {
            _config = ReadConfig() ?? _config;
            if (ReadTap() is { } tap) (_tapOn, _tapKeys, _tapMode) = tap;
            if (_boundIn != _config) ReadBindings();
        }
        PeripheralState state = new() { Extras = RazerExtra.ReadAll(_extras) };
        if (!_m.Reads) return state; // only what was set is known
        // What most keys use: the depth as the nearest level, and rapid trigger.
        var press = Most(_m.Old ? PerKey(0xB1, 3, _keys).Select(k => k.value[0]) : Table(0x61, 3)?.Select(k => k[1]));
        var mode = Most(_m.Old ? PerKey(0xB2, 2, _keys).Select(k => k.value[0]) : Table(0x62, 2)?.Select(k => k[1]));
        return state with
        {
            ActuationMm = press is byte p ? _m.Levels.MinBy(l => Math.Abs(l.press - p)).tenths / 10.0 : null,
            RapidTrigger = mode is byte m ? m == Rapid : null,
        };
    }

    public void Apply(PeripheralSettings want, PeripheralState now)
    {
        if (want.ActuationMm is double mm && mm != now.ActuationMm)
        {
            var (press, release) = Level(mm);
            if (_m.Old) foreach (var part in _keys.Chunk(20)) Send([0x31, (byte)part.Length, .. part.SelectMany(k => new[] { k, press, release })]);
            else SendFeature([0x38, 0x61, (byte)_keys.Length, 0, .. _keys.SelectMany(k => new[] { k, press, release })]);
        }
        if (want.RapidTrigger is bool rt && rt != now.RapidTrigger) SetPerKey(_m.Old ? 0x32 : 0x62, rt ? Rapid : Normal);
        RazerExtra.ApplyAll(_extras, want, now);
    }

    // ---- the screen, 128 × 40 pixels

    /// <summary>Draws what the screen shows (1: temperatures, 2: clock), row by row, true for a lit pixel. Set by the app; null: nothing to show.</summary>
    public static Func<int, bool[]?>? DrawScreen { get; set; }
    int _screen;
    Timer? _redraw;
    readonly object _screenLock = new();

    void SetScreen(int what)
    {
        lock (_screenLock)
        {
            _screen = what;
            if (what == 0) { _redraw?.Dispose(); _redraw = null; Send(_m.Old ? [0x69] : [0x1F, 0x82]); }
            else _redraw ??= new Timer(_ => Redraw(), null, 0, 1000);
        }
    }

    void Redraw()
    {
        if (!Monitor.TryEnter(_screenLock)) return;
        try { if (_screen != 0 && DrawScreen?.Invoke(_screen) is { } pixels) SendFeature([.. _m.Old ? new byte[] { 0x61 } : [0x1F, 0x81], .. Pack(pixels, _m.ScreenColumns == true)]); }
        catch { } // unplugged: the device list notices
        finally { Monitor.Exit(_screenLock); }
    }

    internal static byte[] Pack(bool[] pixels, bool columns)
    {
        var bytes = new byte[640];
        for (int y = 0; y < 40; y++)
            for (int x = 0; x < 128; x++)
                if (pixels[y * 128 + x]) bytes[columns ? y / 8 * 128 + x : y * 16 + x / 8] |= (byte)(columns ? 1 << y % 8 : 0x80 >> x % 8);
        return bytes;
    }

    public void Dispose()
    {
        if (_screen != 0) try { SetScreen(0); } catch { }
        _owner?.Dispose();
    }
}
