using HidSharp;

namespace RigControl.Core;

/// <summary>
/// Razer's older headsets, earbuds, speakers, gaming chairs and seat haptics: the settings each keeps itself. Protocols
/// from UnSynapsed (MIT), which only simulated them. The lighting they have is OpenRGB's.
/// </summary>
static class RazerGear
{
    const string Source = "Razer protocol · data from UnSynapsed";
    /// <summary>Class, command, size, arguments → the 80 argument bytes of the reply, or null. The read is the command | 0x80.</summary>
    internal delegate byte[]? Io(byte cls, byte cmd, byte size, params byte[] args);

    /// <summary>How a device is reached: its USB interface, report number and length, where the checksum starts, transaction number.</summary>
    internal sealed record Device(string Name, string Kind, int Interface, byte Report, int Length, byte Tid = 0x1F, int CrcFrom = 3);

    internal static readonly Dictionary<int, Device> Numbered = new()
    {
        [0x0532] = new("Razer Leviathan V2", "Speakers", 2, 8, 65),
        [0x05A3] = new("Razer Leviathan V2", "Speakers", 0, 8, 64),
        [0x0548] = new("Razer Leviathan V2 Pro", "Speakers", 4, 8, 65),
        [0x054A] = new("Razer Leviathan V2 X", "Speakers", 0, 7, 91),
        [0x055A] = new("Razer Nommo V2 Pro", "Speakers", 0, 7, 91),
        [0x055C] = new("Razer Nommo V2", "Speakers", 0, 7, 91),
        [0x055E] = new("Razer Nommo V2 X", "Speakers", 0, 7, 91),
        [0x0570] = new("Razer Clio", "Speakers", 0, 7, 65, CrcFrom: 1),
        [0x05A2] = new("Razer Clio X", "Speakers", 0, 7, 65, CrcFrom: 1),
        [0x0518] = new("Razer Nommo Pro", "Speakers", 1, 0, 91),
        [0x0F45] = new("Razer Freyja", "Chair", 0, 0, 91, Tid: 0),
        [0x0F6D] = new("Razer Soma Sensa HD Haptics", "Chair", 0, 0, 91, Tid: 0),
        [0x0F64] = new("Razer Soma Chroma", "Chair", 0, 0, 91),
        [0x0F66] = new("Razer Soma Pro", "Chair", 2, 16, 91),
    };

    internal static readonly Dictionary<int, (string Name, int Interface)> Earbuds = new()
    {
        [0x0A61] = ("Razer Hammerhead V3 HyperSpeed", 3),
        [0x0A64] = ("Razer Hammerhead V3 X HyperSpeed", 0),
        [0x0A68] = ("Razer Hammerhead V3 X HyperSpeed for Xbox", 0),
        [0x0A6C] = ("Razer Hammerhead V3 X HyperSpeed for PlayStation", 0),
        [0x0A81] = ("Razer Hammerhead V3 X HyperSpeed (Kuromi)", 0),
    };

    internal static readonly Dictionary<int, (string Name, int Interface)> Avnera = new()
    {
        [0x051A] = ("Razer Nari Ultimate", 5), [0x051C] = ("Razer Nari", 5), [0x051E] = ("Razer Nari Essential", 3), [0x0528] = ("Razer BlackShark V2 Pro (2020)", 3),
    };

    /// <summary>The lighting zone its brightness is under (0: it doesn't say one).</summary>
    internal static readonly Dictionary<int, (string Name, byte Zone)> Kraken = new()
    {
        [0x0521] = ("Razer Kraken Kitty Edition", 4), [0x0526] = ("Razer Kraken X USB", 0), [0x0537] = ("Razer Kraken V3 X", 15), [0x0533] = ("Razer Kraken V3 HyperSense", 1),
        [0x0549] = ("Razer Kraken V3", 1), [0x0554] = ("Razer Kraken Kitty V2 Pro", 1), [0x056D] = ("Razer Kraken V4 X", 1),
    };

    public static List<IPeripheral> FindAll()
    {
        var found = new List<IPeripheral>();
        foreach (var dev in DeviceList.Local.GetHidDevices(0x1532))
        {
            int pid = dev.ProductID;
            if (found.Any(f => f.Key == $"razer/{pid:X4}")) continue;
            try
            {
                if (Numbered.TryGetValue(pid, out var n) && RazerExtra.HasFeature(dev, n.Interface, n.Report, n.Length) && FeatureHandle.Open(dev.DevicePath) is { } h)
                    found.Add(Create(pid, n.Report == 0 ? RazerKeyboard.HidTransport(h)
                        : RazerExtra.NumberedTransport(h.SetFeature, h.GetFeature, n.Report, n.Length, n.CrcFrom, n.Length - 2, pid == 0x0F66 ? 40 : 15), h));
                else if (Earbuds.TryGetValue(pid, out var e) && RazerExtra.HasFeature(dev, e.Interface, 2, 64) && FeatureHandle.Open(dev.DevicePath) is { } eh)
                    found.Add(CreateEarbuds(pid, r => { Thread.Sleep(50); eh.SetFeature(r); }, eh.GetFeature, eh));
                else if (Avnera.TryGetValue(pid, out var a) && RazerExtra.HasFeature(dev, a.Interface, 0xFF, 64) && FeatureHandle.Open(dev.DevicePath) is { } ah)
                    found.Add(CreateAvnera(pid, ah.SetFeature, ah.GetFeature, ah));
                else if (Kraken.TryGetValue(pid, out _) && RazerExtra.OnInterface(dev, 3) && dev.GetMaxOutputReportLength() >= 37 && dev.TryOpen(out var stream))
                    found.Add(CreateKraken(pid, new RazerHeadset.ReportIo(stream), stream));
            }
            catch { /* another collection of the same device */ }
        }
        return found;
    }

    // ---- Speakers and chairs: Razer's usual report, in differently numbered envelopes ----

    internal static ExtrasDevice Create(int pid, RazerKeyboard.Transport transport, IDisposable? owner = null)
    {
        var d = Numbered[pid];
        byte[]? io(byte cls, byte cmd, byte size, params byte[] args) => transport(d.Tid, cls, cmd, size, args);
        var extras = new List<RazerExtra>();
        if (pid is 0x0532 or 0x05A3 or 0x0548 or 0x055A or 0x055C)
        {
            byte bank = (byte)(pid == 0x0548 ? 1 : 0);
            extras.Add(new(new() { Id = "subwoofer", Group = "Sound", Label = "Subwoofer level", Min = 1, Max = 7 },
                () => At(io(8, 0x87, 2, bank), 1, bank) is int v and >= 1 and <= 7 ? v : null, v => io(8, 0x07, 2, bank, (byte)v)));
        }
        if (pid is 0x0570 or 0x05A2 or 0x0F66) extras.Add(Pick(io, "eq", "Sound", "Equalizer", 8, 0x02, [0], ["Game", "Music", "Movie", "Custom"], [1, 2, 3, 16]));
        if (pid == 0x0548)
        {
            extras.Add(Pick(io, "output", "Sound", "Play through", 8, 0x11, [1], ["Soundbar", "Headset"], [0, 1]));
            extras.Add(Pick(io, "audioMode", "Sound", "Audio mode", 8, 0x10, [0], ["Stereo", "THX virtual headset", "THX virtual speakers", "Room fill"], [0, 1, 2, 3]));
            extras.Add(Pick(io, "normalize", "Sound", "Sound normalization", 8, 0x12, [0], [], [0, 1]));
        }
        if (pid == 0x0518)
        {
            extras.Add(new(new() { Id = "bass", Group = "Sound", Label = "Bass", Max = 100, Unit = " %" }, () => At(io(8, 0x87, 2, 0), 1, 0) is int v and <= 100 ? v : null, v => io(8, 0x07, 2, 0, (byte)v)));
            extras.Add(Pick(io, "input", "Sound", "Input", 8, 0x0A, [0], ["USB", "Bluetooth", "AUX", "Optical"], [4, 3, 2, 1]));
        }
        if (pid is 0x0F66 or 0x0F6D)
        {
            // One value pair: on, and the strength it keeps while off.
            int[]? Haptics() => io(0x16, 0xA5, 0) is { } r && r[0] <= 1 && r[1] <= 6 ? [r[0], r[1]] : null;
            extras.Add(new(new() { Id = "haptics", Group = "Haptics", Label = "Haptics", Choices = ["Off", "1", "2", "3", "4", "5", "6"] },
                () => Haptics() is { } h ? h[0] * h[1] : null, v => io(0x16, 0x25, 2, (byte)(v > 0 ? 1 : 0), (byte)(v > 0 ? v : Math.Max(1, Haptics()?[1] ?? 3)))));
        }
        int[] gains = [0, 17, 33, 50, 67, 83, 100];
        string[] percents = [.. gains.Select(g => g == 0 ? "Off" : $"{g} %")];
        if (pid == 0x0F45)
            extras.Add(new(new() { Id = "gain", Group = "Haptics", Label = "Strength", Choices = percents },
                () => At(io(0x16, 0x88, 3), 4) is int v ? Array.IndexOf(gains, v) : null, v => io(0x16, 0x08, 5, 0, 0, 0, 0, (byte)gains[v])));
        if (pid is 0x0F45 or 0x0F6D)
            foreach (var (zone, id, name) in new[] { (340, "upperBack", "Upper back"), (325, "lowerBack", "Lower back"), (226, "leftLeg", "Left leg"), (126, "rightLeg", "Right leg") })
            {
                byte hi = (byte)(zone >> 8), lo = (byte)zone;
                extras.Add(new(new() { Id = id, Group = "Haptics", Label = name, Choices = percents },
                    () => At(io(0x16, 0x89, 3, 0, hi, lo), 4, 0, hi, lo) is int v ? Array.IndexOf(gains, v) : null, v => io(0x16, 0x09, 5, 0, hi, lo, 0, (byte)gains[v])));
            }
        if (pid is not (0x0532 or 0x05A3 or 0x0518 or 0x0F45))
        {
            byte size = (byte)(pid is 0x0570 or 0x05A2 or 0x0F66 ? 3 : 2);
            if (pid != 0x054A) extras.Add(new(new() { Id = "autoSleep", Group = "Power", Label = "Sleep when nothing plays" },
                () => At(io(7, 0x88, size, 0), 1, 0) is int v and <= 1 ? v : null, v => io(7, 0x08, size, 0, (byte)v)));
            extras.Add(Sleep(io, d.Kind == "Chair" || pid == 0x05A2 ? [20, 30, 40, 50, 60] : pid == 0x0570 ? [15, 20, 30, 45, 60] : [15, 30, 45]));
        }
        return new($"razer/{pid:X4}", d.Name, d.Kind, Source, [.. extras], owner)
        {
            // The Soma Pro is behind a receiver: it has to say one chair is there.
            Online = pid == 0x0F66 ? () => io(0, 0xBF, 80) is { } r && r[0] == 1 && r[1] == 1 : null,
            Battery = pid == 0x0570 ? () => At(io(7, 0x80, 2, 0), 1) is int v ? (int)Math.Round(v / 2.55) : null : null,
            Charging = pid == 0x0570 ? () => At(io(7, 0x84, 2, 0), 1) is int v ? v == 1 : null : null,
        };
    }

    /// <summary>The byte at <paramref name="i"/> of a reply that starts by repeating the selectors, or null.</summary>
    static int? At(byte[]? reply, int i, params byte[] sel) => reply is { } r && r.AsSpan(0, sel.Length).SequenceEqual(sel) ? r[i] : null;

    /// <summary>A setting that's one of a few codes after its selectors; with no names, a switch.</summary>
    static RazerExtra Pick(Io io, string id, string group, string label, byte cls, byte cmd, byte[] sel, string[] names, byte[] codes) =>
        new(new() { Id = id, Group = group, Label = label, Choices = names },
            () => At(io(cls, (byte)(cmd | 0x80), (byte)(sel.Length + 1), sel), sel.Length, sel) is int v ? Array.IndexOf(codes, (byte)v) : null,
            v => io(cls, cmd, (byte)(sel.Length + 1), [.. sel, codes[v]]));

    static RazerExtra Sleep(Io io, int[] minutes) => new(new() { Id = "sleep", Group = "Power", Label = "Sleep after", Choices = [.. minutes.Select(m => $"{m} minutes")] },
        () => io(7, 0x83, 2) is { } r ? Array.IndexOf(minutes, (r[0] << 8 | r[1]) / 60) : null,
        v => io(7, 0x03, 2, (byte)(minutes[v] * 60 >> 8), (byte)(minutes[v] * 60)));

    // ---- Earbuds, through their 2.4 GHz receiver ----

    internal static ExtrasDevice CreateEarbuds(int pid, Action<byte[]> set, Action<byte[]> get, IDisposable? owner = null)
    {
        int seq = 0;
        byte[]? Send(bool plain, byte cls, byte cmd, byte size, byte[] args)
        {
            var o = new byte[64];
            seq = seq % 31 + 1;
            o[0] = 2;
            o[2] = (byte)(plain ? seq : 0x60 | seq);
            (o[6], o[7], o[8]) = (size, cls, cmd);
            args.CopyTo(o, 9);
            o[62] = Xor(o);
            set(o);
            for (int i = 0; i < 3; i++)
            {
                Thread.Sleep(100);
                var r = new byte[64];
                r[0] = 2;
                get(r);
                if (r[2] == o[2] && r[7] == cls && r[8] == cmd && r[62] == Xor(r)) return r[1] == 2 ? r[9..62] : null;
            }
            return null;
        }
        static byte Xor(byte[] b) { byte x = 0; for (int i = 3; i < 62; i++) x ^= b[i]; return x; }
        byte[]? io(byte cls, byte cmd, byte size, params byte[] args) => Send(false, cls, cmd, size, args);
        // The size of a read is that of what's asked, not of the answer.
        RazerExtra Switch(string id, string group, string label, byte cls, byte cmd, byte readSize, params byte[] sel) => new(new() { Id = id, Group = group, Label = label },
            () => At(io(cls, (byte)(cmd | 0x80), readSize, sel), sel.Length, sel) is int v and <= 1 ? v : null, v => io(cls, cmd, (byte)(sel.Length + 1), [.. sel, (byte)v]));

        var extras = new List<RazerExtra>
        {
            Switch("gestures", "Controls", "Touch gestures", 0x18, 0x22, 2, 1),
            Switch("autoPause", "Controls", "Pause when taken out", 0x18, 0x1E, 1, 1),
            Switch("doNotDisturb", "Controls", "Do not disturb", 0x18, 0x05, 1, 1),
            Switch("prompts", "Controls", "Voice prompts", 0x18, 0x10, 2, 1, 0xFF),
            Switch("autoSleep", "Power", "Sleep when nothing plays", 7, 0x08, 1, 1),
        };
        int[] minutes = [5, 15, 30, 45, 60];
        extras.Add(new(new() { Id = "sleep", Group = "Power", Label = "Sleep after", Choices = [.. minutes.Select(m => $"{m} minutes")] },
            () => io(7, 0x83, 0) is { } r ? Array.IndexOf(minutes, (r[0] << 8 | r[1]) / 60) : null, v => io(7, 0x03, 2, (byte)(minutes[v] * 60 >> 8), (byte)(minutes[v] * 60))));
        if (pid == 0x0A61)
        {
            byte[] modes = [0, 1, 80];
            byte[]? Anc() => io(0x18, 0x86, 1, 1) is { } r && r[0] == 1 ? r[1..3] : null;
            extras.Insert(0, new(new() { Id = "anc", Group = "Sound", Label = "Noise control", Choices = ["Off", "Noise cancelling", "Ambient sound"] },
                () => Anc() is { } a ? Array.IndexOf(modes, a[0]) : null, v => { if (Anc() is { } a) io(0x18, 0x06, 3, 1, modes[v], a[1]); }));
        }
        return new($"razer/{pid:X4}", Earbuds[pid].Name, "Earbuds", Source, [.. extras], owner) { Online = () => At(Send(pid != 0x0A81, 0x18, 0x9A, 1, [1]), 1, 1) > 0 };
    }

    // ---- Nari and the first BlackShark V2 Pro: their Avnera chip's own memory cells ----

    internal static ExtrasDevice CreateAvnera(int pid, Action<byte[]> set, Action<byte[]> get, IDisposable? owner = null)
    {
        void Write(params byte[] request)
        {
            var o = new byte[64];
            (o[0], o[1]) = (255, 10);
            request.CopyTo(o, 3);
            set(o);
            Thread.Sleep(100);
        }
        // What follows the expected start of the reply, or null
        byte[]? Ask(byte[] request, byte[] start)
        {
            Write(request);
            for (int i = 0; i < 3; i++)
            {
                if (i > 0) Thread.Sleep(100);
                var r = new byte[64];
                r[0] = 255;
                get(r);
                if (r.AsSpan(3, start.Length).SequenceEqual(start)) return r[(3 + start.Length)..];
            }
            return null;
        }

        var extras = new List<RazerExtra>();
        if (pid == 0x051A)
        {
            byte[]? Haptic() => Ask([0xFD, 4, 2, 0xF1, 3, 0x20, 0], [0xFE, 2, 4, 0x1F, 6, 0x20]) is { } r && r[0] <= 1 && r[1] is >= 20 and <= 100 ? r[..2] : null;
            void SetHaptic(int on, int level) => Write(0xFF, 4, 2, 0xF1, 6, 0x20, (byte)on, (byte)level, 0);
            extras.Add(new(new() { Id = "haptics", Group = "Haptics", Label = "HyperSense haptics" }, () => Haptic()?[0], v => { if (Haptic() is { } h) SetHaptic(v, h[1]); }));
            extras.Add(new(new() { Id = "hapticLevel", Group = "Haptics", Label = "Strength", Choices = [.. Enumerable.Range(2, 9).Select(n => $"{n * 10} %")] },
                () => Haptic() is { } h ? h[1] % 10 == 0 ? h[1] / 10 - 2 : -1 : null, v => { if (Haptic() is { } h) SetHaptic(h[0], (v + 2) * 10); }));
        }
        if (pid is 0x051A or 0x051C)
            extras.Add(new(new() { Id = "brightness", Group = "Lighting", Label = "Brightness", Max = 100, Unit = " %" },
                () => Ask([0xFD, 4, 0x12, 0xF1, 2, 0x71], [0xFE, 0x12, 4, 0x1F, 3, 0x71]) is { } r ? (int)Math.Round(r[0] / 2.55) : null,
                v => Write(0xFF, 4, 0x12, 0xF1, 3, 0x71, (byte)Math.Round(v * 2.55))));
        byte[]? Power() => Ask([0xFD, 4, 0x12, 0xF1, 2, 0x41], [0xFE, 0x12, 4, 0x1F, 5, 0x41]) is { } r && r[0] <= 1 ? r[..3] : null;
        int[] minutes = [15, 30, 45, 60];
        extras.Add(new(new() { Id = "autoSleep", Group = "Power", Label = "Switch off when nothing plays" }, () => Power()?[0],
            v => { if (Power() is { } p) Write(0xFF, 4, 0x12, 0xF1, 5, 0x41, (byte)v, p[1], p[2]); }));
        extras.Add(new(new() { Id = "sleep", Group = "Power", Label = "Switch off after", Choices = [.. minutes.Select(m => $"{m} minutes")] },
            () => Power() is { } p ? Array.IndexOf(minutes, (p[1] | p[2] << 8) / 60) : null,
            v => { if (Power() is { } p) Write(0xFF, 4, 0x12, 0xF1, 5, 0x41, p[0], (byte)(minutes[v] * 60), (byte)(minutes[v] * 60 >> 8)); }));

        return new($"razer/{pid:X4}", Avnera[pid].Name, "Headset", Source, [.. extras], owner)
        {
            Online = () => Ask([0xFD, 4, 0, 0, 5, 0x81, 0xAA, 0xC6, 1], [0xFE, 0, 4, 0x0F, 5, 0x81, 0xAA, 0xC6]) is { } r && r[0] == 1,
            Fresh = 25, // a round takes most of a second
        };
    }

    // ---- Wired Krakens ----

    internal static ExtrasDevice CreateKraken(int pid, RazerHeadset.IReportIo io, IDisposable? owner = null)
    {
        var (name, zone) = Kraken[pid];
        byte[]? Send(Func<byte[], bool>? accept, params byte[] start)
        {
            var o = new byte[37];
            start.CopyTo(o, 0);
            if (start[0] == 96) { byte sum = 0; for (int i = 1; i < 36; i++) sum -= o[i]; o[36] = sum; }
            var reply = io.Exchange(o, accept, 300);
            if (accept is null) Thread.Sleep(30);
            return reply;
        }
        var extras = new List<RazerExtra>
        {
            new(new() { Id = "brightness", Group = "Lighting", Label = "Brightness", Max = 100, Unit = " %" },
                () => Send(r => r[0] == 65 && r[1] == 130 && (zone == 0 || r[3] == zone), 64, 130, zone) is { } r ? (int)Math.Round(r[zone == 0 ? 3 : 4] / 2.55) : null,
                v => { byte b = (byte)Math.Round(v * 2.55); Send(null, zone == 0 ? [64, 2, 0, b] : [64, 2, 0, zone, b]); }),
        };
        if (pid == 0x0533)
        {
            byte[]? Haptic() => Send(r => r[0] == 97 && r[1] == 139, 96, 139) is { } r && r[4] <= 1 && r[5] is >= 1 and <= 3 ? [r[4], r[5]] : null;
            void Set(int on, int level) => Send(null, 96, 138, 1, (byte)on, (byte)level);
            extras.Add(new(new() { Id = "haptics", Group = "Haptics", Label = "HyperSense haptics" }, () => Haptic()?[0], v => { if (Haptic() is { } h) Set(v, h[1]); }));
            extras.Add(new(new() { Id = "hapticLevel", Group = "Haptics", Label = "Strength", Choices = ["Low", "Medium", "High"] }, () => Haptic() is { } h ? h[1] - 1 : null, v => { if (Haptic() is { } h) Set(h[0], v + 1); }));
        }
        return new($"razer/{pid:X4}", name, "Headset", Source, [.. extras], owner);
    }
}
