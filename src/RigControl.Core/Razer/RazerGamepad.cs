using HidSharp;

namespace RigControl.Core;

/// <summary>
/// Razer's wireless and tournament controllers: Wolverine V3 and V4, Raiju V3 Pro and the Kitsune arcade board, connected
/// in a PC mode. Changes go to the profile that's active on the controller, and stay in it. Protocol from UnSynapsed
/// (MIT), which only simulated it.
/// </summary>
static class RazerGamepad
{
    const int Kitsune = 0x1013;

    /// <summary>Name, the controller it's the receiver or other USB mode of, and the polling rates it takes.</summary>
    internal sealed record Model(string Name, int Main, int[] Rates, bool Receiver = false);

    static readonly int[] Fast = [250, 1000, 2000, 4000, 8000], Fast4 = [250, 500, 1000, 2000, 4000, 8000];
    internal static readonly Dictionary<int, Model> Models = new()
    {
        [0x0A45] = new("Razer Wolverine V3 Tournament Edition", 0x0A45, [250, 1000]),
        [0x0A4C] = new("Razer Wolverine V3 Pro", 0x0A4C, [250, 1000]),
        [0x0A57] = new("Razer Wolverine V3 Pro 8K PC", 0x0A57, Fast),
        [0x0A59] = new("Razer Wolverine V3 Pro 8K PC (Receiver)", 0x0A57, Fast, true),
        [0x0A5A] = new("Razer Wolverine V3 Tournament Edition 8K PC", 0x0A5A, Fast),
        [0x0A74] = new("Razer Wolverine V4 Pro", 0x0A74, Fast4),
        [0x0A75] = new("Razer Wolverine V4 Pro", 0x0A74, Fast4),
        [0x0A78] = new("Razer Wolverine V4 Pro (Receiver)", 0x0A74, Fast4, true),
        [0x0A79] = new("Razer Wolverine V4 Pro (Receiver)", 0x0A74, Fast4, true),
        [0x0A7C] = new("Razer Wolverine V4 Tournament Edition", 0x0A7C, Fast4),
        [0x0A7D] = new("Razer Wolverine V4 Tournament Edition", 0x0A7C, Fast4),
        [Kitsune] = new("Razer Kitsune", Kitsune, [250, 1000]),
        [0x1025] = new("Razer Raiju V3 Pro", 0x1025, [250, 500, 1000, 2000]),
        [0x1027] = new("Razer Raiju V3 Pro (Receiver)", 0x1025, [250, 500], true),
        [0x1030] = new("Razer Raiju V3 Pro Signature Edition", 0x1030, [250, 500, 1000, 2000]),
        [0x1032] = new("Razer Raiju V3 Pro Signature Edition (Receiver)", 0x1030, [250, 500], true),
    };

    public static List<IPeripheral> FindAll()
    {
        var found = new List<IPeripheral>();
        foreach (var dev in DeviceList.Local.GetHidDevices(0x1532))
        {
            if (!Models.TryGetValue(dev.ProductID, out var m) || found.Any(f => f.Key == $"razer/{dev.ProductID:X4}")) continue;
            bool slow = m.Main is 0x0A57 or 0x0A74 or 0x0A7C;
            byte report = (byte)(slow ? 10 : 4);
            if (!RazerExtra.HasFeature(dev, m.Main == Kitsune ? 2 : 1, report, 91) || FeatureHandle.Open(dev.DevicePath) is not { } h) continue;
            found.Add(Create(dev.ProductID, RazerExtra.NumberedTransport(r => { Thread.Sleep(slow ? 30 : 10); h.SetFeature(r); }, h.GetFeature, report, 91, 3, 89, slow ? 30 : 10), h));
        }
        return found;
    }

    internal static ExtrasDevice Create(int pid, RazerKeyboard.Transport raw, IDisposable? owner = null)
    {
        var model = Models[pid];
        int main = model.Main;
        bool battery = main is 0x0A4C or 0x0A57 or 0x0A74 or 0x1025 or 0x1030, oldPoll = main is 0x0A45 or 0x0A4C;
        var io = RazerExtra.Counting(raw, 0, 0, 30);
        byte slot = 1; // the active profile, asked before each round of reading or writing
        bool Online() => main == Kitsune || (io(0, 5, 0x84, 1, []) is { } r && r[0] is >= 1 and <= 4 && (slot = r[0]) > 0);

        // What follows the selectors in the reply (which repeats them), or null.
        byte[]? Get(byte cls, byte id, byte size, params byte[] sel) =>
            io(0, cls, (byte)(id | 0x80), size, sel) is { } r && r.AsSpan(0, sel.Length).SequenceEqual(sel) ? r[sel.Length..] : null;
        void Set(byte cls, byte id, params byte[] args) => io(0, cls, id, (byte)args.Length, args);
        RazerExtra Switch(string id, string group, string label, byte cmd, params byte[] sel) => new(new() { Id = id, Group = group, Label = label },
            () => Get(0x0C, cmd, (byte)(sel.Length + 2), [slot, .. sel]) is { } r && r[0] <= 1 ? r[0] : null, v => Set(0x0C, cmd, [slot, .. sel, (byte)v]));
        // One of a list of values, by place
        RazerExtra Pick(string id, string group, string label, string[] names, int[] values, byte cmd, params byte[] sel) =>
            new(new() { Id = id, Group = group, Label = label, Choices = names },
                () => Get(0x0C, cmd, (byte)(sel.Length + 2), [slot, .. sel]) is { } r ? Array.IndexOf(values, r[0]) : null,
                v => Set(0x0C, cmd, [slot, .. sel, (byte)values[v]]));
        static string[] Percents(int[] v) => [.. v.Select(p => p == 0 ? "Off" : $"{p} %")];

        var extras = new List<RazerExtra>();
        int[] socd = main switch { Kitsune => [0, 2, 1, 4, 3], 0x1025 or 0x1030 => [0, 2, 1, 3], 0x0A74 or 0x0A7C => [0, 2, 1], _ => [] };
        if (socd.Length > 0)
            extras.Add(Pick("socd", "Directions", "Opposite directions pressed together",
                [.. socd.Select(v => new[] { "Neutral", "The last one counts", "The first one counts", "Both are sent", "Up always wins" }[v])], socd, 0x1B));
        if (main == Kitsune) extras.Add(Switch("instantSwitch", "Buttons", "Instant mode switching", 0x1C));
        else
        {
            extras.Add(Switch("fourWay", "Directions", "D-pad without diagonals", 0x17));
            int[] zones = [0, 3, 5, 7, 9, 11, 13, 15], clutch = [0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100];
            // Nine bytes with settings not offered here too, so they're read, changed and sent back.
            byte[]? Zone(byte side) => Get(0x0C, 0x05, 9, slot, side) is { } r && r[0] == 0 && r[6] <= 1 && Array.IndexOf(zones, r[1]) >= 0 ? r[..7] : null;
            void Edit(byte side, int at, byte value) { if (Zone(side) is { } z) { z[at] = value; Set(0x0C, 0x05, [slot, side, .. z]); } }
            foreach (var (side, name) in new[] { ((byte)1, "Left"), ((byte)2, "Right") })
            {
                extras.Add(new(new() { Id = $"deadzone{side}", Group = "Sticks", Label = $"{name} stick deadzone", Choices = Percents(zones) },
                    () => Zone(side) is { } z ? Array.IndexOf(zones, z[1]) : null, v => Edit(side, 1, (byte)zones[v])));
                extras.Add(Pick($"clutch{side}", "Sticks", $"{name} stick sensitivity clutch", Percents(clutch), clutch, 0x02, side));
                extras.Add(Switch($"circular{side}", "Sticks", $"{name} stick kept to a circle", 0x12, side));
            }
            extras.Add(new(new() { Id = "preventDouble", Group = "Sticks", Label = "Prevent double deadzones" },
                () => (Zone(1)?[6], Zone(2)?[6]) switch { (null, _) or (_, null) => null, (byte a, byte b) => a == b ? a : -1 },
                v => { Edit(1, 6, (byte)v); Edit(2, 6, (byte)v); }));
        }
        if (main is not (Kitsune or 0x0A5A))
            foreach (var (side, name) in new[] { ((byte)1, "Left"), ((byte)2, "Right") })
            {
                string group = $"{name} trigger";
                bool? Digital() => Get(0x0C, 0x15, 3, slot, side) is { } r && r[0] <= 1 ? r[0] == 1 : null;
                byte[]? Range() => Digital() == false && Get(0x0C, 0x13, 4, slot, side) is { } r && r[0] < r[1] && r[1] <= 100 ? r[..2] : null;
                byte[]? Point() => Digital() == true && Get(0x0C, 0x16, 4, slot, side) is { } r && r[0] <= 100 && r[1] <= 1 ? r[..2] : null;
                extras.Add(Pick($"trigger{side}", group, "Works as", ["Analog trigger", "Button"], [0, 1], 0x15, side));
                // Start stays below end: the one that's moved pushes the other along.
                extras.Add(new(new() { Id = $"triggerStart{side}", Group = group, Label = "Starts at", Max = 99, Unit = " %" }, () => Range()?[0],
                    v => { if (Range() is { } r) Set(0x0C, 0x13, slot, side, (byte)v, Math.Max(r[1], (byte)(v + 1))); }));
                extras.Add(new(new() { Id = $"triggerEnd{side}", Group = group, Label = "Full at", Min = 1, Max = 100, Unit = " %" }, () => Range()?[1],
                    v => { if (Range() is { } r) Set(0x0C, 0x13, slot, side, Math.Min(r[0], (byte)(v - 1)), (byte)v); }));
                extras.Add(new(new() { Id = $"triggerPoint{side}", Group = group, Label = "Presses at", Min = 1, Max = 100, Unit = " %" }, () => Point() is { } r ? Math.Max((byte)1, r[0]) : null,
                    v => { if (Point() is { } r) Set(0x0C, 0x16, slot, side, (byte)v, r[1]); }));
                extras.Add(new(new() { Id = $"triggerRapid{side}", Group = group, Label = "Rapid trigger" }, () => Point()?[1],
                    v => { if (Point() is { } r) Set(0x0C, 0x16, slot, side, Math.Max((byte)1, r[0]), (byte)v); }));
            }
        if (main is 0x0A45 or 0x0A4C or 0x0A74 or 0x0A7C)
        {
            int[] gains = [0, 17, 33, 50, 67, 83, 100];
            foreach (var (id, name) in new[] { ((byte)6, "Left, fine"), ((byte)5, "Right, fine"), ((byte)8, "Left, strong"), ((byte)7, "Right, strong") })
                extras.Add(Pick($"motor{id}", "Vibration", name, Percents(gains), gains, 0x06, id));
        }
        if (battery && !model.Receiver)
        {
            int[] minutes = [5, 15, 30, 45, 60];
            bool little = main == 0x0A4C; // the one that sends its seconds low byte first
            extras.Add(new(new() { Id = "sleep", Group = "Power", Label = "Sleep after", Choices = [.. minutes.Select(m => $"{m} minutes")] },
                () => Get(7, 0x03, 2) is { } r ? Array.IndexOf(minutes, (little ? r[1] << 8 | r[0] : r[0] << 8 | r[1]) / 60) : null,
                v => { int s = minutes[v] * 60; byte hi = (byte)(s >> 8), lo = (byte)s; Set(7, 0x03, little ? [lo, hi] : [hi, lo]); }));
        }

        int scale = oldPoll ? 1000 : 8000;
        byte pollCmd = (byte)(oldPoll ? 0x0E : 0x40);
        return new($"razer/{pid:X4}", model.Name, "Gamepad", "Razer protocol · data from UnSynapsed", [.. extras], owner)
        {
            Online = Online,
            Battery = battery ? () => Get(7, 0x00, 2, 0) is { } r ? (int)Math.Round(r[0] / 2.55) : null : null,
            Charging = battery ? () => Get(7, 0x04, 2, 0) is { } r ? r[0] is 1 or 4 or 5 : null : null,
            // The V3 Pro has one USB id for cable and receiver, and only takes a rate by cable: its receiver answers 00/93.
            Poll = (model.Rates, () => (main != 0x0A4C || io(0, 0, 0x93, 4, []) is null) && Get(0, pollCmd, 2, slot) is { } r && r[0] > 0 && model.Rates.Contains(scale / r[0]) ? scale / r[0] : null,
                hz => Set(0, pollCmd, slot, (byte)(scale / hz))),
        };
    }
}
