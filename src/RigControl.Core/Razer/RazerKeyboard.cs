using System.Text.Json;
using HidSharp;

namespace RigControl.Core;

/// <summary>
/// Razer keyboards: game mode (the keyboard's own Windows-key lock, Fn+F10), polling rate (up to 8000 Hz), keyswitch
/// optimisation (gaming/typing), battery with its low-battery warning and sleep timer, and on the analog Huntsmans
/// actuation and rapid trigger, over the same 90-byte feature reports as the mice. Which command and transaction id
/// each keyboard takes comes from razer-keyboards.json (tools\gen-razer-keyboards.py from openrazer,
/// tools\gen-razer-unsynapsed.py from UnSynapsed); a setting missing there is never sent.
/// </summary>
public sealed class RazerKeyboard : IPeripheral
{
    const byte GameLed = 0x08, NoStore = 0x00, VarStore = 0x01;
    const byte StatusOk = 0x02, StatusBusy = 0x01;

    /// <summary>One request (transaction id, class, command, data size, arguments) → the 80 argument bytes of the reply, or null.</summary>
    internal delegate byte[]? Transport(byte tid, byte cls, byte id, byte size, byte[] args);

    internal sealed class Command { public string Tid { get; set; } = "0xff"; public bool VarStore { get; set; } }
    internal sealed class Entry
    {
        public string Name { get; set; } = "";
        public int[]? PollRates { get; set; }
        public Dictionary<string, Command> Features { get; } = [];
        public int[] SleepMinutes { get; set; } = [];
        public Analog? Analog { get; set; }
    }

    /// <summary>An analog board: which protocol generation, the deepest actuation in tenths of a millimetre, and its switches' numbers.</summary>
    internal sealed record Analog(int Generation, int MaxTenths, byte[] Keys);

    static readonly Lazy<Dictionary<int, Entry>> Table = new(() =>
    {
        using var s = typeof(RazerKeyboard).Assembly.GetManifestResourceStream("RigControl.Core.Razer.razer-keyboards.json")!;
        using var doc = JsonDocument.Parse(s);
        var table = new Dictionary<int, Entry>();
        foreach (var d in doc.RootElement.GetProperty("devices").EnumerateObject())
        {
            var e = new Entry();
            foreach (var p in d.Value.EnumerateObject())
            {
                if (p.Name == "name") e.Name = p.Value.GetString() ?? "";
                else if (p.Name == "pollRates") e.PollRates = p.Value.ValueKind == JsonValueKind.Array ? [.. p.Value.EnumerateArray().Select(x => x.GetInt32())] : null;
                else if (p.Name == "sleepMinutes") e.SleepMinutes = [.. p.Value.EnumerateArray().Select(x => x.GetInt32())];
                else if (p.Name == "analog") e.Analog = new Analog(p.Value.GetProperty("generation").GetInt32(), p.Value.GetProperty("maxTenths").GetInt32(),
                    [.. p.Value.GetProperty("keys").EnumerateArray().Select(x => x.GetByte())]);
                else e.Features[p.Name] = new Command
                {
                    Tid = p.Value.GetProperty("tid").GetString()!,
                    VarStore = p.Value.TryGetProperty("varstore", out var v) && v.GetBoolean(),
                };
            }
            table[Convert.ToInt32(d.Name, 16)] = e;
        }
        return table;
    });

    // polling_rate2: one bit per rate
    internal static readonly (int hz, byte code)[] Rates = [(8000, 0x01), (4000, 0x02), (2000, 0x04), (1000, 0x08), (500, 0x10), (250, 0x20), (125, 0x40)];

    readonly Entry _entry;
    readonly Transport _io;
    readonly IDisposable? _owner;

    public string Key { get; }
    public string Name => _entry.Name;
    public string Kind => "Keyboard";
    public string Source => "Razer protocol · data from openrazer and UnSynapsed";
    public PeripheralCaps Caps { get; }

    internal RazerKeyboard(int pid, Entry entry, Transport io, IDisposable? owner = null)
    {
        _entry = entry;
        _io = io;
        _owner = owner;
        Key = $"razer/{pid:X4}";
        Caps = new PeripheralCaps
        {
            GameMode = Has("game_write"),
            KeyswitchOptimization = Has("keyswitch_write"),
            PollRates = Has("poll_write") ? entry.PollRates ?? [125, 500, 1000] : [],
            Battery = Has("battery"),
            Charging = Has("charging"),
            LowBatteryThreshold = Has("lowbat"),
            SleepTimeout = Has("idle"),
            SleepMinSeconds = entry.SleepMinutes.FirstOrDefault(1) * 60,
            SleepMaxSeconds = entry.SleepMinutes.LastOrDefault(15) * 60,
            FnSwap = Has("fn_swap"),
            // The first analog Huntsmans start at 1.5 mm and have no rapid trigger.
            ActuationMm = entry.Analog is { } a ? [.. Enumerable.Range(a.Generation == 1 ? 15 : 1, a.MaxTenths - (a.Generation == 1 ? 14 : 0)).Select(t => t / 10.0)] : [],
            ActuationStored = entry.Analog is not null,
            RapidTrigger = entry.Analog?.Generation == 3,
        };
    }

    /// <summary>
    /// A battery level of 0–255 in percent, or null for 0: that's what a receiver says for a device that's switched off
    /// or asleep, and one that really were empty couldn't answer.
    /// </summary>
    internal static int? BatteryPercent(byte raw) => raw == 0 ? null : (int)Math.Round(raw * 100 / 255.0);

    internal static Entry? Lookup(int pid) => Table.Value.GetValueOrDefault(pid);
    bool Has(string f) => _entry.Features.ContainsKey(f);

    byte[]? Send(string feature, byte cls, byte id, byte size, params byte[] args) =>
        _entry.Features.TryGetValue(feature, out var c) ? _io(Convert.ToByte(c.Tid, 16), cls, id, size, args) : null;

    byte Storage(string feature) => _entry.Features.TryGetValue(feature, out var c) && c.VarStore ? VarStore : NoStore;

    public static List<IPeripheral> FindAll()
    {
        var found = new List<IPeripheral>();
        foreach (var dev in DeviceList.Local.GetHidDevices(0x1532))
        {
            if (found.Any(f => f.Key == $"razer/{dev.ProductID:X4}") || Lookup(dev.ProductID) is not { } entry) continue;
            try
            {
                // The control interface takes the 90-byte feature report; Windows holds it, so open it feature-only.
                if (dev.GetMaxFeatureReportLength() < 91 || FeatureHandle.Open(dev.DevicePath) is not { } h) continue;
                found.Add(new RazerKeyboard(dev.ProductID, entry, HidTransport(h), h));
            }
            catch { /* another collection of the same keyboard */ }
        }
        return found;
    }

    /// <summary>Razer's 90-byte report: status, transaction id, data size, class, command, 80 arguments, XOR checksum.</summary>
    internal static Transport HidTransport(FeatureHandle stream)
    {
        var gate = new object();
        return (tid, cls, id, size, args) =>
        {
            var req = new byte[91];
            var r = req.AsSpan(1);
            r[1] = tid;
            r[5] = size;
            r[6] = cls;
            r[7] = id;
            args.AsSpan(0, Math.Min(args.Length, 80)).CopyTo(r[8..]);
            byte crc = 0;
            for (int i = 2; i < 88; i++) crc ^= r[i];
            r[88] = crc;
            lock (gate)
            {
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    stream.SetFeature(req);
                    Thread.Sleep(attempt == 0 ? 5 : 20);
                    var resp = new byte[91];
                    stream.GetFeature(resp);
                    var p = resp.AsSpan(1);
                    if (p[0] == StatusBusy || p[6] != cls || p[7] != id) continue;
                    return p[0] == StatusOk ? p.Slice(8, 80).ToArray() : null;
                }
            }
            return null;
        };
    }

    public PeripheralState Read()
    {
        bool? game = null, gaming = null, charging = null;
        int? poll = null, battery = null;
        if (Send("game_read", 0x03, 0x80, 0x03, Storage("game_read"), GameLed) is { } g) game = g[2] != 0;
        if (Send("poll_read", 0x00, 0xC0, 0x01) is { } p) poll = Rates.FirstOrDefault(r => r.code == p[1]).hz is int hz and > 0 ? hz : null;
        if (Send("keyswitch_read", 0x02, 0x82, 0x04) is { } k)
            gaming = !Has("keyswitch_mechanical") ? k[1] != 0x14 // 0x14 = typing
                : k.AsSpan(0, 4).SequenceEqual(Mechanical(true)) ? true : k.AsSpan(0, 4).SequenceEqual(Mechanical(false)) ? false : null;
        if (Send("battery", 0x07, 0x80, 0x02) is { } b) battery = BatteryPercent(b[1]);
        if (Send("charging", 0x07, 0x84, 0x02) is { } c) charging = c[1] != 0;
        int? lowbat = Send("lowbat", 0x07, 0x81, 0x01) is { } l ? (int)Math.Round(l[0] * 100 / 255.0) : null;
        return new PeripheralState { GameMode = game, PollRate = poll, KeyswitchGaming = gaming, BatteryPercent = battery, Charging = charging, LowBatteryPercent = lowbat,
            SleepSeconds = Send("idle", 0x07, 0x83, 0x02) is { } t && (t[0] | t[1]) != 0 ? t[0] << 8 | t[1] : null,
            FnSwap = Send("fn_swap", 0x02, 0xA8, 0x01) is { } fn && fn[0] <= 1 ? fn[0] == 0 : null, // 1: plain F-keys first
            ActuationMm = _entry.Analog is null ? null : ReadActuation(),
            RapidTrigger = Caps.RapidTrigger && Rows(0x1A, [_entry.Analog!.Keys[0]]) is { } rapid ? rapid[3] == 1 : null,
        };
    }

    public void Apply(PeripheralSettings want, PeripheralState now)
    {
        if (want.GameMode is bool on && Caps.GameMode && on != now.GameMode)
            Send("game_write", 0x03, 0x00, 0x03, Storage("game_write"), GameLed, (byte)(on ? 1 : 0));
        if (want.PollRate is int hz && hz != now.PollRate && Caps.PollRates.Contains(hz) && Rates.FirstOrDefault(r => r.hz == hz).code is byte code and > 0)
            Send("poll_write", 0x00, 0x40, 0x02, 0x00, code);
        if (want.KeyswitchGaming is bool gaming && Caps.KeyswitchOptimization && gaming != now.KeyswitchGaming)
        {
            if (Has("keyswitch_mechanical")) Send("keyswitch_write", 0x02, 0x02, 0x04, Mechanical(gaming));
            // Two commands, as Synapse sends them: the live state, then the stored one.
            else if (gaming) { Send("keyswitch_write", 0x02, 0x02, 0x04); Send("keyswitch_write", 0x02, 0x15, 0x05, 0x01); }
            else { Send("keyswitch_write", 0x02, 0x02, 0x04, 0x00, 0x14, 0x00, 0x28, 0x00); Send("keyswitch_write", 0x02, 0x15, 0x05, 0x01, 0x00, 0x14, 0x00, 0x28, 0x00); }
        }
        // Same scale as the mice: 0–255, kept within 0x0C–0x3F (about 5–25 %).
        if (want.LowBatteryPercent is int lb && Caps.LowBatteryThreshold && lb != now.LowBatteryPercent)
            Send("lowbat", 0x07, 0x01, 0x01, (byte)Math.Clamp((int)Math.Round(lb * 255 / 100.0), 0x0C, 0x3F));
        if (want.SleepSeconds is int idle && Caps.SleepTimeout)
        {
            idle = _entry.SleepMinutes.MinBy(m => Math.Abs(m * 60 - idle)) * 60; // some take only a few set times
            if (idle != now.SleepSeconds) Send("idle", 0x07, 0x03, 0x02, (byte)(idle >> 8), (byte)idle);
        }
        if (want.FnSwap is bool media && Caps.FnSwap && media != now.FnSwap) Send("fn_swap", 0x02, 0x28, 0x01, (byte)(media ? 0 : 1));
        if (_entry.Analog is not { } board) return;
        if (want.ActuationMm is double mm && now.ActuationMm is double was && Math.Abs(mm - was) > 0.04) WriteActuation(board, (int)Math.Round(mm * 10));
        if (want.RapidTrigger is bool rapid && Caps.RapidTrigger && now.RapidTrigger is bool on2 && rapid != on2)
            // 0.4 mm either way, Synapse's own starting point
            WriteRows(0x1A, board.Keys, id => [id, (byte)(rapid ? 1 : 0), .. Depth(4), .. Depth(4)]);
    }

    /// <summary>How long a mechanical switch has to settle, pressed and released, in ms: UnSynapsed's two settings.</summary>
    static byte[] Mechanical(bool gaming) => gaming ? [0, 20, 0, 40] : [1, 20, 25, 40];

    // ---------------- Analog switches
    // Each switch has its own actuation (0x19: number, release depth, press depth) and rapid trigger (0x1A: number, on,
    // up, down) in the keyboard's profile; RigControl gives them all the same. Depths are 1638 to a tenth of a millimetre.

    const int Tenth = 1638;
    static byte[] Depth(int tenths) => [(byte)(tenths * Tenth >> 8), (byte)(tenths * Tenth)];

    byte Profile() => Send("actuation", 0x05, 0x84, 0x01) is { } r && r[0] is >= 1 and <= 6 ? r[0] : (byte)1;

    /// <summary>The rows of up to 80 bytes of switches (null: no answer, or for another profile or other switches).</summary>
    byte[]? Rows(byte id, byte[] keys)
    {
        int width = id == 0x19 ? 5 : 6;
        var args = new byte[2 + width * keys.Length];
        args[1] = Profile();
        for (int i = 0; i < keys.Length; i++) args[2 + i * width] = keys[i];
        return Send("actuation", 0x02, (byte)(id | 0x80), (byte)args.Length, args) is { } r && r[1] == args[1] && keys.Index().All(k => r[2 + k.Index * width] == k.Item) ? r : null;
    }

    void WriteRows(byte id, byte[] keys, Func<byte, byte[]> row)
    {
        byte profile = Profile();
        foreach (var part in keys.Chunk(78 / (id == 0x19 ? 5 : 6)))
        {
            byte[] args = [0, profile, .. part.SelectMany(row)];
            Send("actuation", 0x02, id, (byte)args.Length, args);
        }
    }

    double? ReadActuation()
    {
        var board = _entry.Analog!;
        if (board.Generation == 1) return Send("actuation", 0x02, 0x92, 0x0A, Profile(), board.Keys[0], 0) is { } k && k[1] == board.Keys[0] ? (k[3] * 21 + 127) / 255 / 10.0 + 1.5 : null;
        return Rows(0x19, [board.Keys[0]]) is { } r && (r[5] << 8 | r[6]) is >= Tenth and var press ? Math.Round((double)press / Tenth) / 10 : null;
    }

    void WriteActuation(Analog board, int tenths)
    {
        if (board.Generation == 3)
        {
            tenths = Math.Clamp(tenths, 1, board.MaxTenths);
            byte[] release = tenths == 1 ? [1, 0] : Depth(tenths - 1); // lets go a tenth above where it counts
            WriteRows(0x19, board.Keys, id => [id, .. release, .. Depth(tenths)]);
            return;
        }
        // The first generation keeps the depth inside each key's binding: read it, change only the depth, write it back.
        tenths = Math.Clamp(tenths, 15, board.MaxTenths);
        byte press = (byte)(((tenths - 15) * 255 + 10) / 21), profile = Profile();
        foreach (var key in board.Keys)
            for (byte layer = 0; layer < 2; layer++)
            {
                if (Send("actuation", 0x02, 0x92, 0x0A, profile, key, layer) is not { } k || k[0] != profile || k[1] != key || k[2] != layer || k[4] > k[3]) continue;
                byte release = (byte)Math.Max(0, press - (k[3] - k[4]));
                Send("actuation", 0x02, 0x12, 0x0A, [.. k[..3], press, release, .. k[5..10]]);
            }
    }

    public void Dispose() => _owner?.Dispose();
}
