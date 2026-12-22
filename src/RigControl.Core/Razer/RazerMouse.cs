using System.Text.Json;
using HidSharp;

namespace RigControl.Core;

/// <summary>
/// Razer mice: DPI, DPI stages, polling rate (up to 8000 Hz), sleep timeout, low-battery warning, battery and the
/// Basilisk V3's scroll wheel (free spin, Smart Reel, acceleration), over Razer's 90-byte feature-report protocol
/// (the keyboards' transport). Which command variant and transaction id each mouse needs comes from razer-mice.json,
/// generated from openrazer (tools\gen-razer-devices.py) and UnSynapsed (tools\gen-razer-unsynapsed.py); a setting
/// missing there is never sent.
/// </summary>
public sealed class RazerMouse : IPeripheral
{
    const int ReportLength = 90;
    const byte NoStore = 0x00, VarStore = 0x01;

    internal sealed class Command
    {
        public string Cmd { get; set; } = "";
        public string Tid { get; set; } = "0xff";
        public bool VarStore { get; set; }
        /// <summary>8 kHz mice: the transaction id of the second polling-rate write, which keeps the rate in the profile.</summary>
        public string? ReceiverTid { get; set; }
    }
    internal sealed class Entry
    {
        public string Name { get; set; } = "";
        public int? DpiMax { get; set; }
        public int[]? PollRates { get; set; }
        public Dictionary<string, JsonElement> Extra { get; set; } = [];
        internal Command? Get(string feature) =>
            Extra.TryGetValue(feature, out var e) ? e.Deserialize<Command>(JsonOptions) : null;
    }

    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    static readonly Lazy<Dictionary<int, Entry>> Table = new(LoadTable);

    readonly Entry _entry;
    readonly RazerKeyboard.Transport _io;
    readonly IDisposable? _owner;
    readonly RazerButtons? _buttons;
    readonly RazerExtra[] _extras;

    public string Key { get; }
    public string Name => _entry.Name;
    public string Kind => "Mouse";
    public string Source => _stagesDetected
        ? "Razer protocol · openrazer and UnSynapsed data · DPI stages detected on the device"
        : "Razer protocol · data from openrazer and UnSynapsed";
    public PeripheralCaps Caps { get; private set; }

    // DPI stages found by probing (openrazer doesn't list them for this mouse): the transaction id that answered.
    string? _stagesTid;
    bool _stagesDetected;

    internal RazerMouse(int pid, Entry entry, RazerKeyboard.Transport io, IDisposable? owner = null)
    {
        _entry = entry;
        _io = io;
        _owner = owner;
        Key = $"razer/{pid:X4}";
        if (Get("buttons") is { } b) _buttons = new RazerButtons(Convert.ToByte(b.Tid, 16), b.Cmd == "profiles", io);
        _extras = [.. Extras(), .. _buttons?.Extras() ?? []];
        Caps = BuildCaps();
    }

    PeripheralCaps BuildCaps() => new()
    {
        DpiMax = Has("dpi_write") && Get("dpi_write")!.Cmd == "set_dpi_xy" ? _entry.DpiMax ?? 16000 : 0,
        MaxStages = Has("stages_write") ? 5 : 0,
        PollRates = Get("poll_write")?.Cmd switch
        {
            // The older command only has codes for these three (openrazer sends 500 for anything else).
            "set_polling_rate" => [.. (_entry.PollRates ?? [125, 500, 1000]).Intersect([125, 500, 1000])],
            "set_polling_rate2" or "set_polling_profile" => _entry.PollRates ?? [125, 500, 1000],
            _ => [],
        },
        SleepTimeout = Has("idle_write"),
        LowBatteryThreshold = Has("lowbat_write"),
        Battery = Has("battery"),
        Charging = Has("charging"),
        ScrollFreeSpin = Has("scroll_mode"),
        ScrollAcceleration = Has("scroll_accel"),
        SmartReel = Has("smart_reel"),
        Extras = [.. _extras.Select(e => e.Setting)],
    };

    bool Has(string feature) => Get(feature) is not null;
    Command? Get(string feature) => _stagesTid is not null && feature is "stages_read" or "stages_write"
        ? new Command { Cmd = feature == "stages_read" ? "get_dpi_stages" : "set_dpi_stages", Tid = _stagesTid, VarStore = true }
        : _entry.Get(feature);

    /// <summary>
    /// Some mice have DPI stages openrazer doesn't list (e.g. the wired DeathAdder V2, whose siblings have them).
    /// Probe once, read-only; enable stages only when the mouse answers with a sane table. Every listed mouse
    /// reads and writes stages with the same transaction id, so the one that answered is used for both.
    /// </summary>
    void DetectStages()
    {
        if (Has("stages_write") || ProbeStages() is not { } hit) return;
        _stagesTid = hit.tid;
        _stagesDetected = true;
        Caps = BuildCaps();
        AppConfig.Log?.Invoke($"razer: {Name} answers the DPI stage table (tid {hit.tid}), enabling stages");
    }

    static Dictionary<int, Entry> LoadTable()
    {
        using var s = typeof(RazerMouse).Assembly.GetManifestResourceStream("RigControl.Core.Razer.razer-mice.json")!;
        using var doc = JsonDocument.Parse(s);
        var table = new Dictionary<int, Entry>();
        foreach (var d in doc.RootElement.GetProperty("devices").EnumerateObject())
        {
            var e = new Entry();
            foreach (var p in d.Value.EnumerateObject())
            {
                switch (p.Name)
                {
                    case "name": e.Name = p.Value.GetString() ?? ""; break;
                    case "dpiMax": e.DpiMax = p.Value.ValueKind == JsonValueKind.Number ? p.Value.GetInt32() : null; break;
                    case "pollRates": e.PollRates = p.Value.ValueKind == JsonValueKind.Array ? [.. p.Value.EnumerateArray().Select(x => x.GetInt32())] : null; break;
                    default: e.Extra[p.Name] = p.Value.Clone(); break;
                }
            }
            table[Convert.ToInt32(d.Name, 16)] = e;
        }
        return table;
    }

    /// <summary>For checks: the generated table's entry for a product id (name, DPI max, features).</summary>
    internal static (string name, int? dpiMax, string[] features)? Describe(int pid) =>
        Table.Value.TryGetValue(pid, out var e) ? (e.Name, e.DpiMax, e.Extra.Keys.Order().ToArray()) : null;

    /// <summary>Every supported Razer mouse plugged in, opened on its 90-byte control interface.</summary>
    public static List<IPeripheral> FindAll()
    {
        var found = new List<IPeripheral>();
        var seen = new HashSet<int>();
        foreach (var dev in DeviceList.Local.GetHidDevices(0x1532))
        {
            if (seen.Contains(dev.ProductID) || !Table.Value.TryGetValue(dev.ProductID, out var entry)) continue;
            try
            {
                // Only the control interface takes the 90-byte feature report (+1 byte report id on Windows).
                if (dev.GetMaxFeatureReportLength() < ReportLength + 1) continue;
                // The control interface is also the pointer interface Windows holds, so open it feature-only.
                if (FeatureHandle.Open(dev.DevicePath) is not { } stream) continue;
                var mouse = new RazerMouse(dev.ProductID, entry, RazerKeyboard.HidTransport(stream), stream);
                mouse.DetectStages();
                found.Add(mouse);
                seen.Add(dev.ProductID);
            }
            catch { /* another collection of the same mouse */ }
        }
        return found;
    }

    internal static Entry? Lookup(int pid) => Table.Value.GetValueOrDefault(pid);

    /// <summary>One request → the reply's 80 argument bytes, or null (not supported, or no answer).</summary>
    byte[]? Transact(Command c, byte cls, byte id, byte size, byte[] args) => _io(Convert.ToByte(c.Tid, 16), cls, id, size, args);

    /// <summary>
    /// Read-only probe for DPI stages on mice openrazer doesn't list them for: tries the stage-table read with the
    /// transaction ids its sibling models use and accepts it only if the answer is a sane table. Returns the id that worked.
    /// </summary>
    internal (string tid, int active, List<int> stages)? ProbeStages()
    {
        foreach (var tid in new[] { "0xff", "0x3f", "0x1f" })
        {
            if (Transact(new Command { Cmd = "get_dpi_stages", Tid = tid }, 0x04, 0x86, 0x26, [VarStore]) is not { } s) continue;
            int count = s[2], active = s[1];
            if (count is < 1 or > 5 || active < 1 || active > count) continue;
            var list = Enumerable.Range(0, count).Select(i => s[4 + 7 * i] << 8 | s[5 + 7 * i]).ToList();
            if (list.All(v => v >= 100 && v <= Math.Max(Caps.DpiMax, 100))) return (tid, active, list);
        }
        return null;
    }

    /// <summary>
    /// Where the mouse keeps what it's told: the profile in use on a mouse with several (told to keep it in another, it
    /// would change nothing you can feel), the first one otherwise.
    /// </summary>
    byte Store() => Get("active_profile") is { } c && Transact(c, 0x05, 0x84, 0x01, []) is { } r && r[0] is >= 1 and <= 5 ? r[0] : VarStore;

    public PeripheralState Read()
    {
        byte store = Store();
        _buttons?.Refresh();
        int? dpi = null, poll = null, idle = null, lowbat = null, battery = null, active = null;
        bool? charging = null;
        List<int>? stages = null;

        if (Get("dpi_read") is { Cmd: "get_dpi_xy" } dr && Transact(dr, 0x04, 0x85, 0x07, [dr.VarStore ? VarStore : NoStore]) is { } a)
            dpi = a[1] << 8 | a[2];
        if (Get("stages_read") is { Cmd: "get_dpi_stages" } sr && Transact(sr, 0x04, 0x86, 0x26, [store]) is { } s)
        {
            active = s[1];
            stages = [];
            for (int i = 0; i < Math.Min((int)s[2], 5); i++) stages.Add(s[4 + 7 * i] << 8 | s[5 + 7 * i]);
        }
        if (Get("poll_read") is { } pr)
        {
            if (pr.Cmd == "get_polling_rate" && Transact(pr, 0x00, 0x85, 0x01, []) is { } p)
                poll = p[0] switch { 0x01 => 1000, 0x02 => 500, 0x08 => 125, _ => null };
            else if (pr.Cmd == "get_polling_rate2" && Transact(pr, 0x00, 0xC0, 0x01, []) is { } p2)
                poll = RazerKeyboard.Rates.FirstOrDefault(r => r.code == p2[1]).hz is int hz and > 0 ? hz : null;
            else if (pr.Cmd == "get_polling_profile" && Transact(pr, 0x00, 0x8E, 0x02, [store]) is { } p3)
                poll = p3[1] is 1 or 2 or 8 ? 1000 / p3[1] : null;
        }
        if (Get("idle_read") is { } ir && Transact(ir, 0x07, 0x83, 0x02, []) is { } t) idle = t[0] << 8 | t[1];
        if (Get("lowbat_read") is { } lr && Transact(lr, 0x07, 0x81, 0x01, []) is { } l) lowbat = (int)Math.Round(l[0] * 100 / 255.0);
        if (Get("battery") is { } br && Transact(br, 0x07, 0x80, 0x02, []) is { } b) battery = RazerKeyboard.BatteryPercent(b[1]);
        if (Get("charging") is { } cr && Transact(cr, 0x07, 0x84, 0x02, []) is { } ch) charging = ch[1] != 0;

        return new PeripheralState
        {
            Dpi = dpi, Stages = stages, ActiveStage = active, PollRate = poll, SleepSeconds = idle,
            LowBatteryPercent = lowbat, BatteryPercent = battery, Charging = charging,
            ScrollFreeSpin = Get("scroll_mode")?.Cmd == "scroll_mode2" ? ReadScroll("scroll_mode", 0xB0, store) : ReadScroll("scroll_mode", 0x94, store),
            ScrollAcceleration = ReadScroll("scroll_accel", 0x96, store), SmartReel = ReadScroll("smart_reel", 0x97, store),
            Extras = RazerExtra.ReadAll(_extras),
        };
    }

    public void Apply(PeripheralSettings want, PeripheralState now)
    {
        byte store = Store();
        // Stage table first: writing it can move the DPI to the active stage; the DPI write then settles it.
        if (want.Stages is { Count: > 0 } stages && Caps.MaxStages > 0 && Get("stages_write") is { } sw
            && (now.Stages is null || !stages.SequenceEqual(now.Stages) || want.ActiveStage != now.ActiveStage))
        {
            var list = stages.Take(Caps.MaxStages).Select(v => Math.Clamp(v, Caps.DpiMin, Math.Max(Caps.DpiMax, Caps.DpiMin))).ToList();
            var args = new List<byte> { store, (byte)Math.Clamp(want.ActiveStage ?? 1, 1, list.Count), (byte)list.Count };
            for (int i = 0; i < list.Count; i++)
                args.AddRange([(byte)i, (byte)(list[i] >> 8), (byte)list[i], (byte)(list[i] >> 8), (byte)list[i], 0, 0]);
            Transact(sw, 0x04, 0x06, 0x26, [.. args]);
        }
        if (want.Dpi is int dpi && Caps.Dpi && dpi != now.Dpi && Get("dpi_write") is { Cmd: "set_dpi_xy" } dw)
        {
            dpi = Math.Clamp(dpi, Caps.DpiMin, Caps.DpiMax);
            Transact(dw, 0x04, 0x05, 0x07, [store, (byte)(dpi >> 8), (byte)dpi, (byte)(dpi >> 8), (byte)dpi, 0, 0]);
        }
        if (want.PollRate is int rate && rate != now.PollRate && Caps.PollRates.Contains(rate) && Get("poll_write") is { } pw)
        {
            if (pw.Cmd == "set_polling_rate")
                Transact(pw, 0x00, 0x05, 0x01, [rate switch { 1000 => (byte)0x01, 125 => (byte)0x08, _ => (byte)0x02 }]);
            else if (pw.Cmd == "set_polling_rate2" && RazerKeyboard.Rates.FirstOrDefault(r => r.hz == rate).code is byte code and > 0)
            {
                // 0x00 is the rate now; the second write keeps it in the mouse's profile.
                Transact(pw, 0x00, 0x40, 0x02, [0x00, code]);
                if (pw.ReceiverTid is { } rt) Transact(new Command { Tid = rt }, 0x00, 0x40, 0x02, [store, code]);
            }
            else if (pw.Cmd == "set_polling_profile")
                Transact(pw, 0x00, 0x0E, 0x02, [store, (byte)(1000 / rate)]);
        }
        if (want.SleepSeconds is int idle && idle != now.SleepSeconds && Get("idle_write") is { } iw)
        {
            idle = Math.Clamp(idle, Caps.SleepMinSeconds, Caps.SleepMaxSeconds);
            Transact(iw, 0x07, 0x03, 0x02, [(byte)(idle >> 8), (byte)idle]);
        }
        if (want.LowBatteryPercent is int lb && lb != now.LowBatteryPercent && Get("lowbat_write") is { } lw)
            Transact(lw, 0x07, 0x01, 0x01, [(byte)Math.Clamp((int)Math.Round(lb * 255 / 100.0), 0x0C, 0x3F)]);
        WriteScroll("scroll_mode", Get("scroll_mode")?.Cmd == "scroll_mode2" ? (byte)0x30 : (byte)0x14, store, want.ScrollFreeSpin, now.ScrollFreeSpin);
        WriteScroll("scroll_accel", 0x16, store, want.ScrollAcceleration, now.ScrollAcceleration);
        WriteScroll("smart_reel", 0x17, store, want.SmartReel, now.SmartReel);
        RazerExtra.ApplyAll(_extras, want, now);
    }

    // Scroll wheel: class 0x02, one byte after the storage byte (mode: 0 tactile, 1 free spin, 2 finer notches on the V4 Pro).
    bool? ReadScroll(string feature, byte id, byte store) =>
        Get(feature) is { } c && Transact(c, 0x02, id, 0x02, [store]) is { } r ? r[1] == 1 : null;

    void WriteScroll(string feature, byte id, byte store, bool? want, bool? now)
    {
        if (want is bool on && on != now && Get(feature) is { } c) Transact(c, 0x02, id, 0x02, [store, (byte)(on ? 1 : 0)]);
    }

    // ---------------- Settings only some mice have

    IEnumerable<RazerExtra> Extras()
    {
        RazerExtra Byte(string feature, ExtraSetting s, byte cls, byte id, Func<byte[]> selector) => new(s,
            () => Transact(Get(feature)!, cls, (byte)(id | 0x80), (byte)(selector().Length + 1), selector()) is { } r && r[selector().Length] is var v && v <= Math.Max(s.Max, Math.Max(1, s.Choices.Length - 1)) ? v : null,
            v => Transact(Get(feature)!, cls, id, (byte)(selector().Length + 1), [.. selector(), (byte)v]));

        if (Has("wheel_levels"))
        {
            string[] strengths = ["Lowest", "Low", "Medium", "High", "Highest"];
            yield return Byte("wheel_levels", new() { Id = "reelLevel", Group = "Scroll wheel strength", Label = "Smart Reel: how easily it spins free", Choices = strengths }, 0x02, 0x23, () => [Store()]);
            yield return Byte("wheel_levels", new() { Id = "accelLevel", Group = "Scroll wheel strength", Label = "Scroll acceleration", Choices = strengths }, 0x02, 0x22, () => [Store()]);
        }
        if (Get("sensor") is { } sensor)
        {
            // One distance for lifting and landing, or a pair; "Separate" takes any pair, set with the two sliders.
            string[] choices = sensor.Cmd switch
            {
                "lowhigh" => ["Low", "High"],
                "pixart" => ["Low", "Medium", "High", "Lifts at 2, lands at 1", "Lifts at 3, lands at 1", "Lifts at 3, lands at 2"],
                "orca" => ["Low", "Medium", "High", "Separate"],
                _ => ["Low", "Medium", "High"],
            };
            yield return new(new() { Id = "liftOff", Group = "Sensor", Label = "Lift-off distance (when tracking stops)", Choices = choices }, () => ReadLift(sensor), v => WriteLift(sensor, v));
            if (sensor.Cmd == "orca")
            {
                yield return new(new() { Id = "liftAt", Group = "Sensor", Label = "Lifts off at", Min = 2, Max = 26 },
                    () => ReadLift(sensor) == 3 ? LiftPair(sensor)?.lift : null, v => WritePair(sensor, v, null));
                yield return new(new() { Id = "landAt", Group = "Sensor", Label = "Lands at", Min = 1, Max = 25 },
                    () => ReadLift(sensor) == 3 ? LiftPair(sensor)?.land : null, v => WritePair(sensor, null, v));
            }
        }
        if (Get("rotation") is { } turn)
            yield return new(new() { Id = "rotation", Group = "Sensor", Label = "Sensor rotation", Min = -44, Max = 44, Unit = "°" },
                () => Transact(turn, 0x0B, 0x94, 3, [1]) is { } r && r[0] == 1 && r[1] <= 1 && (sbyte)r[2] is >= -44 and <= 44 and var deg ? r[1] == 0 ? 0 : deg : null,
                v => Transact(turn, 0x0B, 0x14, 3, [1, (byte)(v == 0 ? 0 : 1), (byte)(sbyte)v]));
        if (Has("left_handed"))
            yield return Byte("left_handed", new() { Id = "leftHanded", Group = "Mouse", Label = "Left-handed use" }, 0x00, 0x33, () => []);
        if (Has("battery_type"))
            yield return Byte("battery_type", new() { Id = "batteryType", Group = "Mouse", Label = "Battery type", Choices = ["Alkaline", "Rechargeable (NiMH)", "Lithium"] }, 0x07, 0x14, () => []);
        if (Get("receiver_leds") is { } leds)
            foreach (var (i, place) in new[] { "Left light", "Middle light", "Right light" }.Index())
                yield return new(new() { Id = $"receiverLed{i}", Group = "Receiver lights", Label = place, Choices = ["Off", "Battery", "Connection", "Polling rate", "DPI"] },
                    () => Transact(leds, 0x07, 0x95, 3, []) is { } r && r[i] <= 4 ? r[i] : null,
                    v => { if (Transact(leds, 0x07, 0x95, 3, []) is { } r) { r[i] = (byte)v; Transact(leds, 0x07, 0x15, 3, r[..3]); } });
    }

    // The distance sensor: class 0x0B, always for sensor 4. Its mode is 1 (one distance), 2 (a pair from a list) or 4
    // (any pair); a mouse never told any reads 0.
    int? ReadLift(Command c)
    {
        if (Transact(c, 0x0B, 0x80, 2, []) is not { } id || id[0] != 1 || id[1] != 4) return null;
        if (Transact(c, 0x0B, 0x8B, 4, [0, 4]) is not { } r || r[1] != 4) return null;
        return (r[2], r[3]) switch
        {
            (1, var n) when n < (c.Cmd == "lowhigh" ? 2 : 3) => n,
            (2, var n) when c.Cmd == "pixart" && n < 3 => 3 + n,
            (4, _) when c.Cmd == "orca" => 3,
            _ => -1,
        };
    }

    void WriteLift(Command c, int choice)
    {
        if (c.Cmd == "orca" && choice == 3) { WritePair(c, null, null); return; }
        Transact(c, 0x0B, 0x03, 3, [0, 4, (byte)(c.Cmd is "pixart" or "height" ? 0 : 1)]);
        Transact(c, 0x0B, 0x0B, 4, choice < 3 ? [0, 4, 1, (byte)choice] : [0, 4, 2, (byte)(choice - 3)]);
    }

    (int lift, int land)? LiftPair(Command c) =>
        Transact(c, 0x0B, 0x85, 10, [0, 4]) is { } r && r[1] == 4 && r[3] is >= 1 and <= 25 && r[4] < r[3] ? (r[3] + 1, r[4] + 1) : null;

    void WritePair(Command c, int? lift, int? land)
    {
        var (was, wasLand) = LiftPair(c) ?? (13, 12); // Synapse's own starting pair
        int up = Math.Clamp(lift ?? was, 2, 26), down = Math.Clamp(land ?? wasLand, 1, 25);
        if (down >= up) { if (lift is null) up = down + 1; else down = up - 1; } // landing is always below lifting
        Transact(c, 0x0B, 0x03, 3, [0, 4, 1]);
        Transact(c, 0x0B, 0x0B, 4, [0, 4, 4, 0]);
        Transact(c, 0x0B, 0x05, 10, [0, 4, (byte)(up - 1), (byte)(down - 1)]);
    }

    public void Dispose()
    {
        try { _owner?.Dispose(); } catch { }
    }
}
