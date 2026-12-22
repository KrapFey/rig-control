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
/// <item>The wireless TKLs and Mini, on their cable or 2.4 GHz receiver: from OpenGG's notes (tried on a TKL Wireless Gen 3)
/// and steelseriesgg-rs. The receiver takes the cable's commands with 40 added; the keyboard answers each with a status.</item>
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
        /// <summary>A wireless keyboard: what's added to its commands, 40 through the receiver and 0 on the cable (null: a wired one).</summary>
        public byte? Radio { get; init; }
        public bool Mini => Pid is 0x161E or 0x1624 or 0x1626 or 0x1648;
    }

    internal static readonly Model[] Models =
    [
        new(0x1610, "SteelSeries Apex Pro", true, "4.16.8", OldLevels(), false) { Reads = true },
        new(0x1614, "SteelSeries Apex Pro TKL", true, "4.16.8", OldLevels(), false) { Reads = true },
        new(0x1640, "SteelSeries Apex Pro Gen 3", true, "4.16.8", OldLevels(), true) { Reads = true },
        new(0x1628, "SteelSeries Apex Pro TKL (2023)", false, null, Tenths(TklLevels()), false),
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
        // As the TKL Gen 3 and the Mini, with GG's own depths for each. Their firmware versions aren't known, so any is taken.
        new(0x1660, "SteelSeries Apex Pro TKL Cyber", false, null, Tenths(CyberLevels()), true) { Reads = true },
        new(0x1662, "SteelSeries Apex Pro TKL Steel", false, null, Tenths(SteelLevels()), true) { Reads = true },
        new(0x1648, "SteelSeries Apex Pro Mini Gen 3", false, null, Tenths(MiniGen3Levels()), null) { Tap = true },
        new(0x1632, "SteelSeries Apex Pro TKL Wireless (2023), on its cable", false, null, Tenths(TklLevels()), false) { Tap = true, Radio = 0 },
        new(0x1630, "SteelSeries Apex Pro TKL Wireless (2023)", false, null, Tenths(TklLevels()), false) { Tap = true, Radio = 0x40 },
        new(0x1646, "SteelSeries Apex Pro TKL Wireless Gen 3, on its cable", false, "3.24.1", Tenths(TklWirelessLevels()), true) { Tap = true, Radio = 0 },
        new(0x1644, "SteelSeries Apex Pro TKL Wireless Gen 3", false, "3.24.1", Tenths(TklWirelessLevels()), true) { Tap = true, Radio = 0x40 },
        new(0x1626, "SteelSeries Apex Pro Mini Wireless, on its cable", false, "3.24.1", Tenths(MiniWirelessLevels()), null) { Tap = true, Radio = 0 },
        new(0x1624, "SteelSeries Apex Pro Mini Wireless", false, "3.24.1", Tenths(MiniWirelessLevels()), null) { Tap = true, Radio = 0x40 },
    ];

    static (int, byte, byte)[] Tenths((byte press, byte release)[] levels) => [.. levels.Select((l, i) => (i + 1, l.press, l.release))];

    /// <summary>The 68 analog keys by HID usage, in GG's table order.</summary>
    internal static readonly byte[] TklKeys =
    [
        0x35, 0x1e, 0x1f, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x2d, 0x2e, 0x89,
        0x2b, 0x14, 0x1a, 0x08, 0x15, 0x17, 0x1c, 0x18, 0x0c, 0x12, 0x13, 0x2f, 0x30, 0x31,
        0x39, 0x04, 0x16, 0x07, 0x09, 0x0a, 0x0b, 0x0d, 0x0e, 0x0f, 0x33, 0x34, 0x32, 0x28,
        0xe1, 0x64, 0x1d, 0x1b, 0x06, 0x19, 0x05, 0x11, 0x10, 0x36, 0x37, 0x38, 0x87, 0xe5,
        0xe0, 0xe3, 0xe2, 0x8b, 0x2c, 0x8a, 0x88, 0xe6, 0xe7, 0xf0, 0xe4, 0x2a,
    ];
    /// <summary>The Mini's: its first key is Esc.</summary>
    internal static readonly byte[] MiniKeys = [0x29, .. TklKeys.Skip(1)];
    /// <summary>GG's (actuation, reset) raw pair for 0.1 … 4.0 mm in 0.1 mm steps on the TKL (2023), wired and wireless.</summary>
    static (byte press, byte release)[] TklLevels() =>
    [
        (5, 5), (5, 4), (6, 5), (8, 6), (10, 8), (12, 10), (14, 12), (16, 14), (18, 16), (21, 18),
        (24, 21), (27, 24), (30, 27), (33, 29), (36, 33), (39, 36), (43, 40), (47, 42), (52, 47), (57, 52),
        (62, 57), (68, 62), (74, 68), (81, 74), (88, 81), (95, 87), (104, 95), (114, 104), (124, 114), (134, 123),
        (147, 134), (161, 147), (175, 161), (189, 174), (197, 189), (206, 197), (215, 206), (224, 215), (224, 217), (224, 219),
    ];

    /// <summary>The same for the later ones, where a key is released at the step before's depth, but for the last two on some.</summary>
    static (byte press, byte release)[] Steps(byte[] press, byte? next = null, byte? last = null) =>
        [.. press.Select((p, i) => (p, i switch { 0 => p, 1 => (byte)(p - 1), 38 when next is { } n => n, 39 when last is { } l => l, _ => press[i - 1] }))];
    static (byte press, byte release)[] CyberLevels() => Steps(
    [
        6, 6, 7, 9, 12, 14, 16, 18, 20, 23, 26, 30, 33, 36, 40, 44, 48, 53, 58, 63,
        69, 75, 81, 88, 96, 105, 114, 123, 134, 145, 158, 171, 185, 199, 206, 214, 218, 222, 226, 230,
    ]);
    static (byte press, byte release)[] SteelLevels() => Steps(
    [
        6, 6, 7, 9, 11, 13, 15, 18, 21, 23, 26, 29, 32, 36, 39, 43, 47, 52, 57, 62,
        68, 74, 81, 88, 95, 103, 112, 122, 133, 144, 156, 169, 182, 197, 205, 213, 217, 221, 225, 229,
    ]);
    static (byte press, byte release)[] MiniGen3Levels() => Steps(
    [
        5, 5, 6, 8, 10, 12, 14, 16, 18, 20, 23, 26, 28, 31, 34, 38, 42, 46, 50, 55,
        60, 65, 71, 78, 85, 92, 100, 108, 118, 128, 140, 153, 167, 182, 187, 193, 199, 205, 211, 217,
    ]);
    static (byte press, byte release)[] TklWirelessLevels() => Steps(
    [
        4, 4, 5, 7, 8, 10, 12, 14, 16, 18, 20, 22, 25, 28, 31, 34, 38, 41, 45, 49,
        54, 59, 65, 71, 78, 85, 93, 102, 112, 122, 134, 147, 162, 177, 186, 196, 206, 216, 216, 216,
    ], 208, 210);
    static (byte press, byte release)[] MiniWirelessLevels() => Steps(
    [
        6, 6, 7, 9, 11, 13, 15, 18, 20, 23, 25, 28, 31, 34, 38, 42, 46, 50, 54, 59,
        64, 70, 76, 82, 89, 96, 104, 113, 123, 133, 145, 157, 171, 184, 192, 200, 208, 217, 217, 217,
    ], 210, 212);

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

    const byte Normal = 0;
    byte Rapid => (byte)(_m.Radio is null ? 2 : 1);
    static readonly double[] Distances = [0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0, 1.5, 2.0];

    readonly Model _m;
    readonly Transport _io;
    readonly IDisposable? _owner;
    readonly byte[] _keys; // the keys this keyboard really has
    readonly KeyCap[] _caps;
    readonly byte[] _drawn;
    readonly RazerExtra[] _extras;
    int _tapOn = -1, _tapMode, _config = -1; // as read, or as last set where the keyboard can't be asked
    List<(byte a, byte b, byte mode)>? _pairs; // rapid tap's keys, null: not known
    /// <summary>What each key has for depth (press and release point), release mode and rapid trigger distance: as read, or as last set.</summary>
    readonly Dictionary<byte, byte[]>?[] _now = new Dictionary<byte, byte[]>?[3];
    static readonly (string id, byte set, byte read, int stride, byte table)[] PerKeySettings = [("depth", 0x31, 0xB1, 3, 0x61), ("rapid", 0x32, 0xB2, 2, 0x62), ("distance", 0x34, 0xB4, 2, 0x65)];
    Dictionary<(byte layer, byte key), byte[]> _bound = []; // what the keys send, read again when the config changes
    Dictionary<byte, byte> _deepAt = []; // where a key's deep press starts, FF: it has none
    int _boundIn = -1;

    public string Key { get; }
    public string Name => _m.Name;
    public string Kind => "Keyboard";
    public string Source => _m.Radio is not null ? "SteelSeries protocol · from OpenGG" : _m.Old ? "SteelSeries protocol · from steelmc" : "SteelSeries protocol · from OpenMouse, omni and websteel";
    public PeripheralCaps Caps { get; }

    internal SteelSeriesKeyboard(Model model, Transport io, IDisposable? owner = null)
    {
        _m = model;
        _io = io;
        _owner = owner;
        Key = $"steelseries/{model.Pid:X4}";
        _keys = model.Old ? FittedOldKeys() : model.Mini ? MiniKeys : TklKeys;
        _caps = KeyCap.Layout(navigation: !model.Mini, numpad: model.Pid is 0x1610 or 0x1640);
        _drawn = [.. _caps.Select(c => c.Hid).Distinct()];
        _extras = [.. Extras()];
        Caps = new PeripheralCaps { ActuationMm = [.. model.Levels.Select(l => l.tenths / 10.0)], RapidTrigger = true, Keys = _caps, Extras = [.. _extras.Select(e => e.Setting)] };
    }

    IEnumerable<RazerExtra> Extras()
    {
        const string rapid = "RAPID TRIGGER AND RAPID TAP", kept = "CONFIGS KEPT IN THE KEYBOARD";
        if (HasDistance)
            yield return new(new() { Id = "rapidDistance", Group = rapid, Label = "Rapid trigger: travel that counts", Choices = [.. Distances.Select(d => $"{d:0.0} mm")] },
                () => Most(2) is { } v ? Index(2, v) : _m.Reads ? null : -1, _ => { }); // written with the keys' own, in Apply
        if (_m.Old || _m.Tap)
        {
            yield return new(new() { Id = "rapidTap", Group = rapid, Label = "Rapid tap (of two keys, one counts)" }, () => _tapOn, on =>
            {
                if (_m.Radio is not null) { if (!Radio(0x17, (byte)on)) return; }
                else Send(_m.Old ? [0x1A, (byte)on] : [0x38, 0x66, (byte)on]);
                _tapOn = on;
            });
            yield return new(new() { Id = "rapidTapMode", Group = rapid, Label = "With both keys held", Choices = ["The last pressed counts", "The first of the pair counts", "The second of the pair counts", "Neither counts"] },
                () => _pairs is not [var first, ..] ? _tapMode : first.mode <= 3 && _pairs.All(p => p.mode == first.mode) ? first.mode : -1, m =>
                {
                    _tapMode = m;
                    if (_pairs is { Count: > 0 }) SetPairs([.. _pairs.Select(p => (p.a, p.b, (byte)m))]);
                });
        }
        foreach (var e in KeyExtras()) yield return e;
        string[] five = ["Config 1", "Config 2", "Config 3", "Config 4", "Config 5"];
        if (_m.Old || _m.Tap)
            yield return new(new() { Id = "config", Group = kept, Label = "Config in use", Choices = five, Live = true, Loads = true }, () => _config, i =>
            {
                if (_m.Radio is not null) { if (!Radio(0x13, (byte)i) || !Radio(0x28, 0)) return; }
                else Send(_m.Old ? [0x89, (byte)(i + 1)] : [0xB2, (byte)i]);
                if (!_m.Old && _m.Radio is null) { Thread.Sleep(100); Send([0x34]); } // as GG does after a switch
                _config = i;
                Array.Clear(_now); // where they can't be read, the new config's values aren't known
                _pairs = null;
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
        yield return new(new() { Id = "iso", Group = "DRAWING", Label = "European keyboard (tall Enter)", Host = true }, () => _iso, v => _iso = v); // the keyboard doesn't tell
        if (_m.ScreenColumns is not null)
            yield return new(new() { Id = "screen", Group = "SCREEN", Label = "The keyboard's screen shows", Choices = ["Its own", "Temperatures", "Clock", "Now playing (or the clock)", "A picture or GIF"], Host = true }, () => _screen, SetScreen);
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
                var io = HidTransport(s, dev.GetMaxFeatureReportLength(), model.Radio is not null);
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

    /// <param name="radio">A wireless keyboard: it answers features with an input report too, and later.</param>
    static Transport HidTransport(HidStream s, int featureLength, bool radio)
    {
        var gate = new object(); // the screen is drawn from its own thread
        int patience = radio ? 300 : 30;
        s.ReadTimeout = patience;
        return (report, valid) =>
        {
            lock (gate)
            {
                bool feature = report.Length > 65;
                var buf = new byte[feature ? featureLength : 65];
                report.AsSpan(0, Math.Min(report.Length, buf.Length)).CopyTo(buf);
                // Replies carry no number: retry a few times, as a reply right after a write can get lost.
                for (int attempt = 0; attempt < (valid is null || radio ? 1 : 10); attempt++)
                {
                    if (feature) s.SetFeature(buf); else s.Write(buf);
                    if (valid is null) { Thread.Sleep(feature ? 13 : 5); return null; } // a write that arrives straight after another replaces it
                    if (feature && !radio)
                    {
                        Thread.Sleep(13);
                        var got = new byte[featureLength];
                        s.GetFeature(got);
                        if (valid(got[1..])) return got[1..];
                        continue;
                    }
                    var clock = Stopwatch.StartNew();
                    var r = new byte[65];
                    while (clock.ElapsedMilliseconds < patience)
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

    // ---- the wireless ones

    /// <summary>A wireless keyboard's own lighting was brought back for a moment, so what it was shown has to be sent again.</summary>
    public static event Action? LightingReleased;
    bool _linked = true; // the receiver has its keyboard
    (int percent, bool charging)? _battery;

    /// <summary>
    /// Sends a command to a wireless keyboard and waits for its status. While it's shown lighting live it ignores commands,
    /// so without an answer that's ended first (OpenGG found this).
    /// </summary>
    bool Radio(byte command, params byte[] body)
    {
        if (!_linked) return false;
        command |= _m.Radio!.Value;
        byte[]? reply = null;
        for (int attempt = 0; attempt < 4 && reply is null; attempt++)
        {
            if (attempt > 0) { Send([(byte)(0x22 | _m.Radio.Value)]); Thread.Sleep(31); }
            reply = _io([0, command, .. body], r => r.Length > 1 && r[0] == command);
            if (reply is not null && attempt > 0) LightingReleased?.Invoke();
        }
        Thread.Sleep(31); // the shortest time between two commands that OpenGG found to work
        if (reply is [_, 0, ..]) return true;
        AppConfig.Log?.Invoke($"steelseries: {Name} {(reply is null ? "didn't answer" : $"refused ({reply[1]:X2})")} command {command:X2}");
        return false;
    }

    /// <summary>Whether the keyboard is on, and its battery.</summary>
    void ReadLink(byte radio)
    {
        if (radio != 0 && _io([0, 0xBC], r => r.Length > 1 && r[0] == 0xBC) is { } link) _linked = link[1] == 1; // no answer: as it was
        if (!_linked)
        {
            // it comes back with its own config, so nothing that was set is known any more
            Array.Clear(_now);
            (_tapOn, _config, _pairs, _battery) = (-1, -1, null, null);
            return;
        }
        // ponytail: 5 % steps from 1, as SteelSeries' wireless mice; nobody has compared it with GG on a keyboard
        byte ask = (byte)(0x92 | radio);
        if (_io([0, ask], r => r.Length > 1 && r[0] == ask) is { } b && (b[1] & 0x7F) is > 0 and var level) _battery = (Math.Min((level - 1) * 5, 100), (b[1] & 0x80) != 0);
    }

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

    /// <summary>Rapid tap's switch and pairs. Ten slots of {slot, key, key, mode, 0, 0}; the mode is what counts with both held.</summary>
    void ReadTap()
    {
        if (_io([0, 0x9A], r => r[0] <= 1 && r.AsSpan(1).IndexOfAnyExcept((byte)0) < 0) is not { } on || _io([0, 0x9B, 10, 0], r => r.Length >= 63 && r[0] == 0x9B && r[2] == 10) is not { } r) return;
        _tapOn = on[0];
        _pairs = [.. Enumerable.Range(0, 10).Select(i => (a: r[4 + 6 * i], b: r[5 + 6 * i], mode: (byte)(r[6 + 6 * i] & 0x7F))).Where(p => p.a != 0 && p.b != 0)];
    }

    // ---- single keys

    int _iso;
    bool HasDistance => _m.Old || _m.Reads || _m.Tap;

    /// <summary>What each key of the drawing can have of its own. Depth, rapid trigger and distance are written together in <see cref="Apply"/>.</summary>
    IEnumerable<RazerExtra> KeyExtras()
    {
        string[] depths = [.. _m.Levels.Select(l => $"{l.tenths / 10.0:0.0} mm")], distances = [.. Distances.Select(d => $"{d:0.0} mm")];
        RazerExtra One(int t, byte key, string label, string[] choices) => new(new() { Id = $"{PerKeySettings[t].id}{key:X2}", Key = key, Label = label, Choices = choices },
            () => _now[t]?.GetValueOrDefault(key) is { } v ? Index(t, v) : null, _ => { });
        foreach (var key in _drawn)
        {
            bool analog = _keys.Contains(key);
            if (analog)
            {
                yield return One(0, key, "Actuation (travel before it counts)", depths);
                yield return One(1, key, "Rapid trigger", []);
                if (HasDistance) yield return One(2, key, "Rapid trigger: travel that counts", distances);
                if (_m.Old || _m.Tap)
                    yield return new(new() { Id = $"tap{key:X2}", Key = key, Max = 255 }, () => _pairs is null ? _m.Old ? null : -1 : _pairs.FirstOrDefault(p => p.a == key).b, with =>
                    {
                        // the pair's other key by its HID usage, 0: none
                        var rest = (_pairs ?? []).Where(p => with == 0 ? p.a != key : p.a != key && p.b != key && p.a != with && p.b != with).ToList();
                        if (with != 0 && with != key && rest.Count < 10 && _keys.Contains((byte)with)) rest.Add((key, (byte)with, (byte)_tapMode));
                        SetPairs(rest);
                    });
            }
            if (!_m.Old || key == 0xF0) continue; // Fn does its work inside the keyboard
            yield return new(new() { Id = $"key{key:X2}", Key = key, Label = "What it does", Choices = KeyLabels },
                () => _bound.TryGetValue((0, key), out var r) ? KeyAction(key, r) : null, i => Bind(0, key, i == 1 ? [0x51, key, 0, 0, 0] : KeyActions[i].record));
            if (!analog) continue;
            yield return new(new() { Id = $"deep{key:X2}", Key = key, Label = "Pressed almost all the way, it adds", Choices = DeepLabels },
                () => !_bound.TryGetValue((2, key), out var r) || !_deepAt.TryGetValue(key, out var at) ? null : at == 0xFF ? 1 : Math.Max(0, Array.FindIndex(DeepActions, a => a.record.AsSpan().SequenceEqual(r))), i =>
                {
                    if (i == 0) return; // "kept"
                    if (i > 1) Bind(2, key, DeepActions[i].record);
                    var (press, release) = i > 1 ? Level(3.4) : ((byte)0xFF, (byte)0xFF);
                    Send([0x33, 2, 1, key, press, release]);
                    _deepAt[key] = press;
                });
        }
    }

    /// <summary>A value's place in the setting's choices (-1: none of them).</summary>
    int Index(int t, byte[] v) => t switch
    {
        0 => Array.IndexOf(_m.Levels, _m.Levels.MinBy(l => Math.Abs(l.press - v[0]) * 256 + Math.Abs(l.release - v[1]))),
        1 => v[0] == Rapid ? 1 : 0,
        _ => Array.IndexOf(Distances, v[0] / 10.0),
    };

    byte[]? Value(int t, int i) => t switch
    {
        0 when i >= 0 && i < _m.Levels.Length => [_m.Levels[i].press, _m.Levels[i].release],
        1 when i is 0 or 1 => [i == 1 ? Rapid : Normal],
        2 when i >= 0 && i < Distances.Length => [(byte)Math.Round(Distances[i] * 10)],
        _ => null,
    };

    /// <summary>What a key should have: its own setting, else the one for all keys (null: neither is set, so it's left alone).</summary>
    byte[]? Wanted(int t, byte key, PeripheralSettings want)
    {
        if (want.Extras?.TryGetValue($"{PerKeySettings[t].id}{key:X2}", out var own) == true && Value(t, own) is { } v) return v;
        return t switch
        {
            0 => want.ActuationMm is double mm && Level(mm) is var (press, release) ? [press, release] : null,
            1 => want.RapidTrigger is bool on ? Value(1, on ? 1 : 0) : null,
            _ => want.Extras?.TryGetValue("rapidDistance", out var d) == true ? Value(2, d) : null,
        };
    }

    /// <summary>Writes one per-key setting to the keys that don't have what's wanted yet.</summary>
    void ApplyKeys(int t, PeripheralSettings want)
    {
        var (_, set, _, _, table) = PerKeySettings[t];
        var now = _now[t] ?? [];
        var change = new Dictionary<byte, byte[]>();
        foreach (var k in _keys)
            if (Wanted(t, k, want) is { } v && !(_m.Reads && now.TryGetValue(k, out var has) && has.AsSpan().SequenceEqual(v))) change[k] = v;
        if (change.Count == 0) return;
        if (_m.Old)
            foreach (var part in change.Chunk(t == 0 ? 20 : 30)) Send([set, (byte)part.Length, .. part.SelectMany(c => c.Value.Prepend(c.Key))]);
        else
        {
            // Always the whole table, so every key's value has to be known.
            if (_keys.Any(k => !change.ContainsKey(k) && !now.ContainsKey(k))) return;
            byte count = (byte)_keys.Length;
            var rows = _keys.SelectMany(k => (change.GetValueOrDefault(k) ?? now[k]).Prepend(k));
            if (_m.Radio is not null)
            {
                if (!(t == 0 ? Radio(0x2F, [0, count, .. rows]) : Radio(t == 1 ? (byte)0x36 : (byte)0x37, [count, .. rows]))) return;
            }
            else SendFeature(t == 0 ? [0x38, table, count, 0, .. rows] : [0x38, table, count, .. rows]);
        }
        foreach (var (k, v) in change) now[k] = v;
        _now[t] = now;
    }

    /// <summary>What a key can do: a kind (0 nothing, 51 up to four keys, 61 a media key) and four bytes. The list is the Razer mouse buttons', where it fits.</summary>
    static readonly (string label, byte[] record)[] KeyActions =
    [
        ("Something else (kept)", []), ("Its own key", []),
        ("Left Ctrl", [0x51, 0xE0, 0, 0, 0]), ("Left Shift", [0x51, 0xE1, 0, 0, 0]), ("Left Alt", [0x51, 0xE2, 0, 0, 0]), ("Windows", [0x51, 0xE3, 0, 0, 0]),
        ("Caps Lock", [0x51, 0x39, 0, 0, 0]), ("Print Screen", [0x51, 0x46, 0, 0, 0]),
        .. RazerButtons.Actions.Select(a => (a.label, KeyRecord(a.binding))).Where(a => a.Item2.Length > 0),
    ];
    static readonly string[] KeyLabels = [.. KeyActions.Select(a => a.label)];
    static readonly (string label, byte[] record)[] DeepActions = [KeyActions[0], ("Nothing", []), .. KeyActions.Skip(2).Where(a => a.record[0] != 0)];
    static readonly string[] DeepLabels = [.. DeepActions.Select(a => a.label)];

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
        byte[] all = [.. _drawn.Where(k => k != 0xF0)], analog = [.. all.Where(k => _keys.Contains(k))];
        _bound = PerKey(0xE3, 6, all, 0).ToDictionary(k => ((byte)0, k.hid), k => k.value);
        foreach (var (key, value) in PerKey(0xE3, 6, analog, 2)) _bound[(2, key)] = value;
        _deepAt = PerKey(0xB3, 3, analog, 2).ToDictionary(k => k.hid, k => k.value[0]);
        if (_bound.Count == all.Length + analog.Length && _deepAt.Count == analog.Length) _boundIn = _config; // else asked again next time
    }

    // ---- both

    void SetPairs(List<(byte a, byte b, byte mode)> pairs)
    {
        var slots = Enumerable.Range(0, 10).SelectMany(i => i < pairs.Count ? new byte[] { (byte)i, pairs[i].a, pairs[i].b, pairs[i].mode, 0, 0 } : [(byte)i, 0, 0, 0, 0, 0]);
        if (_m.Radio is not null) { if (!Radio(0x18, [10, .. slots])) return; }
        else Send(_m.Old ? [0x1B, 10, .. slots] : [0x38, 0x67, 10, .. slots]);
        _pairs = pairs;
    }

    void SendFeature(byte[] command) => _io([0, .. command], null);

    /// <summary>The newer set's read-back: B8 and the table asked for, answered with 00 B8 00 (table) 44 …; null where it isn't known to work.</summary>
    List<byte[]>? Table(byte table, int stride)
    {
        int head = table == 0x61 ? 5 : 4; // after the report id: B8 00 table count [layer]
        var req = new byte[66]; // longer than an output report: a feature report
        (req[1], req[2], req[3]) = (0xB8, table, (byte)_keys.Length);
        var r = _io(req, r => r.Length >= head + _keys.Length * stride && r[0] == 0xB8 && r[1] == 0 && r[2] == table && r[3] == _keys.Length);
        return r is null ? null : [.. r.Skip(head).Take(_keys.Length * stride).Chunk(stride)];
    }

    /// <summary>What most keys have, for the setting that's for all of them.</summary>
    byte[]? Most(int t) => _now[t]?.Values.GroupBy(v => Convert.ToHexString(v)).MaxBy(g => g.Count())?.First();

    internal (byte press, byte release) Level(double mm)
    {
        var l = _m.Levels.MinBy(l => Math.Abs(l.tenths / 10.0 - mm));
        return (l.press, l.release);
    }

    public PeripheralState Read()
    {
        if (_m.Radio is { } radio)
        {
            ReadLink(radio);
            return !_linked ? new() { Connected = false }
                : new() { Connected = true, BatteryPercent = _battery?.percent, Charging = _battery?.charging, Extras = RazerExtra.ReadAll(_extras) };
        }
        if (_m.Old)
        {
            _config = ReadConfig() ?? _config;
            ReadTap();
            if (_boundIn != _config) ReadBindings();
        }
        if (_m.Reads)
            for (int t = 0; t < (HasDistance ? 3 : 2); t++)
            {
                var (_, _, read, stride, table) = PerKeySettings[t];
                var keys = new Dictionary<byte, byte[]>();
                if (_m.Old) foreach (var (hid, value) in PerKey(read, stride, _keys)) keys[hid] = value;
                else foreach (var k in Table(table, stride) ?? []) keys[k[0]] = k[1..];
                _now[t] = keys.Count > 0 ? keys : null;
            }
        PeripheralState state = new() { Extras = RazerExtra.ReadAll(_extras) };
        if (!_m.Reads) return state; // only what was set is known
        return state with
        {
            ActuationMm = Most(0) is { } depth ? _m.Levels[Index(0, depth)].tenths / 10.0 : null,
            RapidTrigger = Most(1) is { } mode ? mode[0] == Rapid : null,
        };
    }

    public void Apply(PeripheralSettings want, PeripheralState now)
    {
        if (!_linked) return; // the device list applies them when it's back
        for (int t = 0; t < (HasDistance ? 3 : 2); t++) ApplyKeys(t, want);
        RazerExtra.ApplyAll(_extras, want, now);
    }

    // ---- the screen, 128 × 40 pixels

    /// <summary>Draws what the screen shows (1: temperatures, 2: clock, 3: now playing, 4: the user's picture), row by row, true for a lit pixel. Set by the app; null: nothing to show.</summary>
    public static Func<int, bool[]?>? DrawScreen { get; set; }
    int _screen;
    Timer? _redraw;
    readonly object _screenLock = new();
    bool[] _shown = [];
    long _shownAt;

    void SetScreen(int what)
    {
        lock (_screenLock)
        {
            _screen = what;
            _shown = [];
            if (what == 0) { _redraw?.Dispose(); _redraw = null; if (_m.Radio is not null) Radio(0x0B, new byte[640]); else Send(_m.Old ? [0x69] : [0x1F, 0x82]); }
            else
            {
                _redraw ??= new Timer(_ => Redraw());
                // What moves, ten times a second. ponytail: once a second on the wireless ones, for the battery and because
                // each picture can interrupt live lighting; faster if someone with one says it's fine.
                _redraw.Change(0, what > 2 && _m.Radio is null ? 100 : 1000);
            }
        }
    }

    void Redraw()
    {
        if (!Monitor.TryEnter(_screenLock)) return;
        try
        {
            if (_screen == 0 || !_linked || DrawScreen?.Invoke(_screen) is not { } pixels) return;
            // The same picture again only once a second, so the keyboard doesn't go back to its own.
            if (pixels.AsSpan().SequenceEqual(_shown) && Environment.TickCount64 - _shownAt < (_m.Radio is null ? 950 : 9950)) return;
            var picture = Pack(pixels, _m.ScreenColumns == true);
            if (_m.Radio is not null) { if (!Radio(0x0A, picture)) return; }
            else SendFeature([.. _m.Old ? new byte[] { 0x61 } : [0x1F, 0x81], .. picture]);
            (_shown, _shownAt) = (pixels, Environment.TickCount64);
        }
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
