using System.Diagnostics;
using System.Text.Json;
using HidSharp;

namespace RigControl.Core;

/// <summary>
/// Razer headsets: battery, sidetone, auto-off, and EQ presets on the BlackShark V3 X family. Everything set is kept in
/// the headset. Four kinds of USB conversation ask for the same few things; which one a headset has comes from
/// razer-headsets.json (tools\gen-razer-unsynapsed.py). All of it from UnSynapsed (MIT), which only simulated it.
/// </summary>
public sealed class RazerHeadset : IPeripheral
{
    /// <summary>What a headset can be asked, by the number most of them use for it.</summary>
    internal enum Ask : byte { Connected = 32, Battery = 33, Charging = 42, SidetoneOn = 24, Sidetone = 25, IdleMinutes = 44, EqPreset = 1 }

    /// <summary>One headset's conversation: reads give null when there's no answer.</summary>
    internal interface ILink : IDisposable
    {
        int? Get(Ask what);
        void Set(Ask what, int value);
    }

    internal sealed record Entry(string Name, string Link, int Interface, bool Receiver, int[] Idle);

    static readonly Lazy<Dictionary<int, Entry>> Table = new(() =>
    {
        using var s = typeof(RazerHeadset).Assembly.GetManifestResourceStream("RigControl.Core.Razer.razer-headsets.json")!;
        using var doc = JsonDocument.Parse(s);
        return doc.RootElement.GetProperty("devices").EnumerateObject().ToDictionary(d => Convert.ToInt32(d.Name, 16), d => new Entry(
            d.Value.GetProperty("name").GetString()!, d.Value.GetProperty("link").GetString()!, d.Value.GetProperty("interface").GetInt32(),
            d.Value.GetProperty("receiver").GetBoolean(), [.. d.Value.GetProperty("idle").EnumerateArray().Select(x => x.GetInt32())]));
    });

    internal static Entry? Lookup(int pid) => Table.Value.GetValueOrDefault(pid);

    const int SidetoneMax = 15;
    const double Fresh = 5; // seconds a reading is kept: asking takes tens of milliseconds a setting
    readonly ILink _link;
    readonly Entry _entry;
    readonly int[] _eq; // the headset's numbers for the presets offered
    PeripheralState _state = new();
    long _readAt;

    public string Key { get; }
    public string Name => _entry.Name;
    public string Kind => "Headset";
    public string Source => "Razer protocol · data from UnSynapsed";
    public PeripheralCaps Caps { get; }

    internal RazerHeadset(int pid, Entry entry, ILink link)
    {
        _entry = entry;
        _link = link;
        Key = $"razer/{pid:X4}";
        bool t3 = entry.Link == "t3", kitty = pid == 0x05A4;
        _eq = !t3 ? [] : kitty ? [1, 2, 3] : [0, 1, 2, 3];
        Caps = new PeripheralCaps
        {
            Battery = entry.Link != "mxic", // how to ask these isn't known
            Charging = entry.Link != "mxic",
            Sidetone = !kitty,
            InactiveMaxMinutes = entry.Idle.Max(),
            InactiveChoices = entry.Idle,
            EqPresets = [.. _eq.Select(n => new[] { "default", "game", "music", "movie" }[n])],
        };
    }

    public static List<IPeripheral> FindAll()
    {
        var found = new List<IPeripheral>();
        foreach (var dev in DeviceList.Local.GetHidDevices(0x1532))
        {
            if (Lookup(dev.ProductID) is not { } e || found.Any(f => f.Key == $"razer/{dev.ProductID:X4}")) continue;
            try
            {
                if (!dev.DevicePath.Contains($"mi_{e.Interface:x2}", StringComparison.OrdinalIgnoreCase)) continue;
                ILink link;
                if (e.Link == "t3")
                {
                    // Windows splits the interface up; the settings are on its 64-byte feature report.
                    if (dev.GetMaxFeatureReportLength() != 64 || FeatureHandle.Open(dev.DevicePath) is not { } h) continue;
                    link = new T3Link(RazerExtra.NumberedTransport(h.SetFeature, h.GetFeature, 0x07, 64, 3, 62, 50), e.Receiver, dev.ProductID is 0x05B2 or 0x05B3, h);
                }
                else
                {
                    if (dev.GetMaxOutputReportLength() < 64 || dev.GetMaxInputReportLength() < 64 || !dev.TryOpen(out HidStream s)) continue;
                    var io = new ReportIo(s);
                    link = e.Link switch
                    {
                        "audio" => new AudioLink(io, e.Receiver, numbered: dev.ProductID is 0x0565 or 0x056E),
                        "v4" => new V4Link(io, e.Receiver),
                        _ => new MxicLink(io, (byte)(dev.ProductID is 0x0539 or 0x053B ? 1 : 2)),
                    };
                }
                found.Add(new RazerHeadset(dev.ProductID, e, link));
            }
            catch { /* another collection of the same headset */ }
        }
        return found;
    }

    public PeripheralState Read()
    {
        if (_readAt != 0 && Stopwatch.GetElapsedTime(_readAt).TotalSeconds < Fresh) return _state;
        _state = ReadNow();
        _readAt = Stopwatch.GetTimestamp();
        return _state;
    }

    PeripheralState ReadNow()
    {
        if (_link.Get(Ask.Connected) != 1) return new PeripheralState { Connected = false };
        int? level = Caps.Sidetone ? _link.Get(Ask.Sidetone) : null;
        if (level > 0 && _link.Get(Ask.SidetoneOn) == 0) level = 0;
        return new PeripheralState
        {
            Connected = true,
            BatteryPercent = Caps.Battery && _link.Get(Ask.Battery) is int b and <= 100 ? b : null,
            Charging = Caps.Charging && _link.Get(Ask.Charging) is int c ? c != 0 : null,
            Sidetone = level is int l and <= SidetoneMax ? (int)Math.Round(l * 128.0 / SidetoneMax) : null,
            InactiveMinutes = _link.Get(Ask.IdleMinutes),
            EqPreset = _eq.Length > 0 && _link.Get(Ask.EqPreset) is int p && Array.IndexOf(_eq, p) is >= 0 and var i ? i : null,
        };
    }

    public void Apply(PeripheralSettings want, PeripheralState now)
    {
        // A receiver may say yes for a headset that's off, which then never hears of it. It's applied when it's back.
        if (now.Connected != true || _link.Get(Ask.Connected) != 1) return;
        if (want.Sidetone is int st && now.Sidetone is int was)
        {
            int level = (int)Math.Round(Math.Clamp(st, 0, 128) * SidetoneMax / 128.0);
            if (level != (int)Math.Round(was * SidetoneMax / 128.0))
            {
                // The level first, then the switch some have beside it: on at an old, loud level would be a fright.
                _link.Set(Ask.Sidetone, level);
                if (_link.Get(Ask.SidetoneOn) is int on && on != (level > 0 ? 1 : 0)) _link.Set(Ask.SidetoneOn, level > 0 ? 1 : 0);
            }
        }
        if (want.InactiveMinutes is int idle && now.InactiveMinutes is int had)
        {
            idle = _entry.Idle.MinBy(m => Math.Abs(m - idle));
            if (idle != had) _link.Set(Ask.IdleMinutes, idle);
        }
        if (want.EqPreset is int eq && eq >= 0 && eq < _eq.Length && eq != now.EqPreset) _link.Set(Ask.EqPreset, _eq[eq]);
        _readAt = 0;
    }

    public void Dispose() => _link.Dispose();

    // ---------------- The four conversations

    /// <summary>Output reports answered by input reports. Every program that has the headset open gets every answer.</summary>
    internal interface IReportIo : IDisposable
    {
        /// <summary>Sends 64 bytes and gives the first report <paramref name="accept"/> takes, or null after <paramref name="ms"/>. (No accept: nothing answers.)</summary>
        byte[]? Exchange(byte[] report, Func<byte[], bool>? accept, int ms = 400);
    }

    internal sealed class ReportIo(HidStream stream) : IReportIo
    {
        public byte[]? Exchange(byte[] report, Func<byte[], bool>? accept, int ms)
        {
            Thread.Sleep(10);
            var padded = new byte[stream.Device.GetMaxOutputReportLength()];
            report.CopyTo(padded, 0);
            stream.Write(padded);
            if (accept is null) return null;
            var clock = Stopwatch.StartNew();
            while (ms - (int)clock.ElapsedMilliseconds is > 0 and var left)
            {
                stream.ReadTimeout = left;
                try { var r = stream.Read(); if (r.Length < 64) Array.Resize(ref r, 64); if (accept(r)) return r; }
                catch (TimeoutException) { return null; }
            }
            return null;
        }
        public void Dispose() => stream.Dispose();
    }

    static byte Xor(byte[] b, int from, int to) { byte x = 0; for (int i = from; i < to; i++) x ^= b[i]; return x; }

    /// <summary>BlackShark V3 X HyperSpeed, Barracuda V2 X, Kraken Kitty V3 BT: Razer's usual report, shortened.</summary>
    internal sealed class T3Link(RazerKeyboard.Transport io, bool receiver, bool sidetoneSwitch, IDisposable? owner = null) : ILink
    {
        const byte Tid = 0x1F;
        public int? Get(Ask what)
        {
            switch (what)
            {
                case Ask.Connected: return !receiver ? 1 : io(Tid, 0x00, 0xB8, 1, []) is { } on ? on[0] : null;
                case Ask.Battery: return io(Tid, 0x07, 0x80, 2, [0]) is { } b ? b[1] : null;
                case Ask.Charging: return io(Tid, 0x07, 0x84, 2, [0]) is { } c ? c[1] is 1 or 4 or 5 ? 1 : 0 : null;
                // [0, level], or [0, channel 3, level] from others
                case Ask.Sidetone: return io(Tid, 0x18, 0x83, 3, [0, 3]) is { } s ? s[79] == 2 ? s[1] : s[2] : null;
                case Ask.SidetoneOn: return sidetoneSwitch && io(Tid, 0x18, 0x84, 3, [0, 3]) is { } w ? w[2] : null;
                case Ask.IdleMinutes: return io(Tid, 0x07, 0x83, 2, []) is { } t && (t[0] << 8 | t[1]) is <= 3600 and var secs ? secs / 60 : null;
                case Ask.EqPreset: return io(Tid, 0x18, 0x80, 2, [0, 1]) is { } e ? e[3] : null;
                default: return null;
            }
        }
        public void Set(Ask what, int v)
        {
            switch (what)
            {
                case Ask.Sidetone: io(Tid, 0x18, 0x03, 3, [0, 3, (byte)v]); break;
                case Ask.SidetoneOn: io(Tid, 0x18, 0x04, 3, [0, 3, (byte)v]); break;
                case Ask.IdleMinutes: io(Tid, 0x07, 0x03, 2, [(byte)(v * 60 >> 8), (byte)(v * 60)]); break;
                case Ask.EqPreset: io(Tid, 0x18, 0x00, 4, [0, 1, 0, (byte)v]); break;
            }
        }
        public void Dispose() => owner?.Dispose();
    }

    /// <summary>BlackShark V2 HyperSpeed, V3 and V3 Pro, Kraken V4 family, Barracuda X Chroma, Kraken Kitty V3 Pro: a command inside the report.</summary>
    internal sealed class AudioLink(IReportIo io, bool receiver, bool numbered) : ILink
    {
        byte _seq;
        int? Run(Ask what, int? value)
        {
            if (what == Ask.EqPreset) return null;
            if (what == Ask.Connected && !receiver) return 1;
            _seq = (byte)(_seq % 31 + 1);
            var b = new byte[64];
            b[0] = 2;
            b[2] = (byte)(numbered ? 0x60 | _seq : 0x60);
            b[6] = (byte)(value is null ? 4 : 5);
            b[9] = (byte)(receiver && what != Ask.Connected ? 0x80 : 0); // for the headset, not its receiver
            b[10] = (byte)((byte)what | (value is null ? 0 : 0x80));
            if (value is int v) { b[12] = 1; b[13] = (byte)v; }
            b[62] = Xor(b, 0, 62);
            return io.Exchange(b, r => r[0] == 2 && r[2] == b[2] && r[9] == b[9] && r[10] == b[10] && r[62] == Xor(r, 0, 62)) is { } a && a[1] == 2 && a[11] == 1 && a[12] == 1 ? a[13] : null;
        }
        public int? Get(Ask what) => Run(what, null);
        public void Set(Ask what, int value) => Run(what, value);
        public void Dispose() => io.Dispose();
    }

    /// <summary>Barracuda V2 Pro: the commands of T3 in output reports, for a target of its own.</summary>
    internal sealed class V4Link(IReportIo io, bool receiver) : ILink
    {
        byte[]? Run(byte tid, byte size, byte cls, byte id, params byte[] args)
        {
            var b = new byte[64];
            (b[0], b[2], b[6], b[7], b[8]) = (2, tid, size, cls, id);
            args.CopyTo(b, 9);
            b[62] = Xor(b, 3, 62);
            return io.Exchange(b, r => r[0] == 2 && r[2] == tid && r[7] == cls && r[8] == id && r[62] == Xor(r, 3, 62)) is { } a && a[1] == 2 ? a[9..62] : null;
        }
        public int? Get(Ask what) => what switch
        {
            Ask.Connected => !receiver ? 1 : Run(0xE0, 1, 0x18, 0x9A, 0) is { } on ? on[0] : null,
            Ask.Battery => Run(0x60, 0, 0x07, 0x80) is { } b ? b[1] : null,
            Ask.Charging => Run(0x60, 2, 0x07, 0x84) is { } c ? c[1] is 1 or 4 or 5 ? 1 : 0 : null,
            Ask.Sidetone => Run(0x60, 2, 0x18, 0x83, 1, 3) is { } s && s[1] == 3 ? s[2] : null,
            Ask.SidetoneOn => Run(0x60, 2, 0x18, 0x84, 1, 3) is { } w && w[1] == 3 ? w[2] : null,
            Ask.IdleMinutes => Run(0x60, 0, 0x07, 0x83) is { } t && (t[0] << 8 | t[1]) is <= 3600 and var secs ? secs / 60 : null,
            _ => null,
        };
        public void Set(Ask what, int v)
        {
            switch (what)
            {
                case Ask.Sidetone: Run(0x60, 3, 0x18, 0x03, 1, 3, (byte)v); break;
                case Ask.SidetoneOn: Run(0x60, 3, 0x18, 0x04, 1, 3, (byte)v); break;
                case Ask.IdleMinutes: Run(0x60, 2, 0x07, 0x03, (byte)(v * 60 >> 8), (byte)(v * 60)); break;
            }
        }
        public void Dispose() => io.Dispose();
    }

    /// <summary>
    /// Barracuda, Barracuda Pro, BlackShark V2 Pro (2023): "PA" questions and "PI" answers. The receiver passes them on to
    /// the headset only in remote mode, so each one switches that on and back off.
    /// </summary>
    internal sealed class MxicLink(IReportIo io, byte report) : ILink
    {
        const byte GetRemote = 224, SetRemote = 225;

        int? Run(byte cmd, byte? value)
        {
            bool remote = cmd is GetRemote or SetRemote;
            int at = report == 1 ? 3 : 5, n = (remote ? 1 : 3) + (value is null ? 0 : 1);
            var b = new byte[64];
            (b[0], b[1], b[2]) = (report, 0x80, (byte)(n + 5));
            (b[at], b[at + 1], b[at + 2], b[at + 3], b[at + 4], b[at + 5]) = ((byte)'P', (byte)'A', (byte)(remote ? 14 : 8), (byte)(report == 1 ? 8 : 0), (byte)n, cmd);
            if (!remote) b[at + 7] = (byte)(value is null ? 0 : 1);
            if (value is byte v) b[at + 4 + n] = v;
            // "PI", the kind, five bytes, a length, then the command again and at the end the value
            int start = report == 1 ? 3 : 2;
            bool Mine(byte[] r) => r[0] == report && r[start] == 'P' && r[start + 1] == 'I' && r[start + 2] == (remote ? 14 : 8)
                && r[start + 8] == (remote ? 2 : 4) && r[start + 10] == cmd && (remote || (r[start + 11] == 1 && r[start + 12] == 1));
            return io.Exchange(b, r => cmd != SetRemote && Mine(r), cmd == SetRemote ? 20 : 150) is { } a ? a[start + 9 + a[start + 8]] : null;
        }

        int? Remote(Func<int?> ask)
        {
            if (Run(GetRemote, null) is not int was) return null;
            if (was == 0) { Run(SetRemote, 1); if (Run(GetRemote, null) != 1) { Run(SetRemote, 0); return null; } }
            try { return ask(); }
            finally { if (was == 0) Run(SetRemote, 0); }
        }

        public int? Get(Ask what) => what is Ask.EqPreset or Ask.Battery or Ask.Charging ? null : Remote(() => Run((byte)what, null));
        public void Set(Ask what, int value) => Remote(() => Run((byte)((byte)what | 0x80), (byte)value));
        public void Dispose() => io.Dispose();
    }
}
