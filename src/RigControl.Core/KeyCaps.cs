namespace RigControl.Core;

/// <summary>
/// One key of a keyboard's drawing: its HID usage, what's printed on it, and where it is, in key widths.
/// <paramref name="Iso"/>: only on the European (ISO) or the American (ANSI) layout; null: on both.
/// </summary>
public sealed record KeyCap(byte Hid, string Label, double X, double Y, double W = 1, double H = 1, bool? Iso = null)
{
    // ponytail: labels as on an American keyboard; ask Windows for the names if people on other layouts mind
    /// <summary>A full-size, tenkeyless or 60 % keyboard as SteelSeries lays them out.</summary>
    public static KeyCap[] Layout(bool navigation, bool numpad)
    {
        var keys = new List<KeyCap>();
        void Row(double x, double y, params (byte hid, string label, double w)[] row)
        {
            foreach (var (hid, label, w) in row) { keys.Add(new(hid, label, x, y, w)); x += w; }
        }
        (byte, string, double)[] Of(string labels, params byte[] hids) => [.. labels.Split(' ').Zip(hids, (l, h) => (h, l, 1.0))];

        double top = navigation ? 1.25 : 0; // the 60 % one has no row of F-keys
        if (navigation)
        {
            Row(0, 0, (0x29, "Esc", 1));
            Row(2, 0, Of("F1 F2 F3 F4", 0x3A, 0x3B, 0x3C, 0x3D));
            Row(6.5, 0, Of("F5 F6 F7 F8", 0x3E, 0x3F, 0x40, 0x41));
            Row(11, 0, Of("F9 F10 F11 F12", 0x42, 0x43, 0x44, 0x45));
            Row(15.25, top, Of("Ins Home PgUp", 0x49, 0x4A, 0x4B));
            Row(15.25, top + 1, Of("Del End PgDn", 0x4C, 0x4D, 0x4E));
            Row(16.25, top + 3, (0x52, "↑", 1));
            Row(15.25, top + 4, Of("← ↓ →", 0x50, 0x51, 0x4F));
        }
        Row(0, top, [(navigation ? (byte)0x35 : (byte)0x29, navigation ? "`" : "Esc `", 1), .. Of("1 2 3 4 5 6 7 8 9 0 - =", 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x2D, 0x2E), (0x2A, "Backspace", 2)]);
        Row(0, top + 1, [(0x2B, "Tab", 1.5), .. Of("Q W E R T Y U I O P [ ]", 0x14, 0x1A, 0x08, 0x15, 0x17, 0x1C, 0x18, 0x0C, 0x12, 0x13, 0x2F, 0x30)]);
        Row(0, top + 2, [(0x39, "Caps", 1.75), .. Of("A S D F G H J K L ; '", 0x04, 0x16, 0x07, 0x09, 0x0A, 0x0B, 0x0D, 0x0E, 0x0F, 0x33, 0x34)]);
        Row(2.25, top + 3, [.. Of("Z X C V B N M , . /", 0x1D, 0x1B, 0x06, 0x19, 0x05, 0x11, 0x10, 0x36, 0x37, 0x38), (0xE5, "Shift", 2.75)]);
        Row(0, top + 4, (0xE0, "Ctrl", 1.25), (0xE3, "Win", 1.25), (0xE2, "Alt", 1.25), (0x2C, "Space", 6.25), (0xE6, "Alt", 1.25), (0xE7, "Win", 1.25), (0xF0, "Fn", 1.25), (0xE4, "Ctrl", 1.25));
        keys.AddRange([
            new(0x31, "\\", 13.5, top + 1, 1.5, Iso: false), new(0x28, "Enter", 12.75, top + 2, 2.25, Iso: false), new(0xE1, "Shift", 0, top + 3, 2.25, Iso: false),
            new(0x32, "#", 12.75, top + 2, Iso: true), new(0x28, "Enter", 13.75, top + 1, 1.25, 2, true), new(0xE1, "Shift", 0, top + 3, 1.25, Iso: true), new(0x64, "\\", 1.25, top + 3, Iso: true),
        ]);
        if (numpad)
        {
            Row(15.25, 0, Of("PrtSc ScrLk Pause", 0x46, 0x47, 0x48));
            Row(18.5, top, Of("Num / * -", 0x53, 0x54, 0x55, 0x56));
            Row(18.5, top + 1, Of("7 8 9", 0x5F, 0x60, 0x61));
            Row(18.5, top + 2, Of("4 5 6", 0x5C, 0x5D, 0x5E));
            Row(18.5, top + 3, Of("1 2 3", 0x59, 0x5A, 0x5B));
            Row(18.5, top + 4, (0x62, "0", 2), (0x63, ".", 1));
            keys.AddRange([new(0x57, "+", 21.5, top + 1, 1, 2), new(0x58, "Enter", 21.5, top + 3, 1, 2)]);
        }
        return [.. keys];
    }

    /// <summary>The key next to one, to the left, right, above or below: the nearest in the same row, or in the next row with any.</summary>
    public static KeyCap? Beside(IEnumerable<KeyCap> keys, KeyCap at, (int X, int Y) to)
    {
        double cx = at.X + at.W / 2, cy = at.Y + at.H / 2;
        return keys.Where(k => k != at).Select(k => (k, dx: k.X + k.W / 2 - cx, dy: k.Y + k.H / 2 - cy, over: Math.Min(k.X + k.W, at.X + at.W) - Math.Max(k.X, at.X), beside: Math.Min(k.Y + k.H, at.Y + at.H) - Math.Max(k.Y, at.Y)))
            .Where(t => to.X != 0 ? t.dx * to.X > 0 && t.beside > .3 : t.dy * to.Y > 0 && t.over <= t.k.W && Math.Abs(t.dy) > .3 && (t.over > 0 || Math.Abs(t.dx) < 3))
            .OrderBy(t => to.X != 0 ? Math.Abs(t.dx) : Math.Abs(t.dy) + (t.over > 0 ? 0 : 1) + Math.Abs(t.dx) * .1).Select(t => t.k).FirstOrDefault();
    }

    /// <summary>The keys of a keyboard of one size, for both layouts.</summary>
    public static KeyCap[] Layout(KeySize size)
    {
        if (size is KeySize.Full or KeySize.Tenkeyless or KeySize.Percent60)
        {
            var known = Layout(navigation: size != KeySize.Percent60, numpad: size == KeySize.Full);
            return size == KeySize.Tenkeyless ? [.. known, new(0x46, "PrtSc", 15.25, 0), new(0x47, "ScrLk", 16.25, 0), new(0x48, "Pause", 17.25, 0)] : known;
        }
        // the arrows and a column of others right beside the letters
        double top = size == KeySize.Percent75 ? 1.12 : 0;
        List<KeyCap> keys = [.. Layout(navigation: false, numpad: false).Where(k => k.Y < 4 && k.Hid != 0xE5).Select(k => k with { Y = k.Y + top })];
        void Row(double x, double y, params (byte hid, string label, double w)[] row) { foreach (var (hid, label, w) in row) { keys.Add(new(hid, label, x, y, w)); x += w; } }
        Row(12.25, top + 3, (0xE5, "Shift", 1.75), (0x52, "↑", 1), (0x4D, "End", 1));
        Row(0, top + 4, (0xE0, "Ctrl", 1.25), (0xE3, "Win", 1.25), (0xE2, "Alt", 1.25), (0x2C, "Space", 6.25), (0xE6, "Alt", 1), (0xF0, "Fn", 1), (0xE4, "Ctrl", 1), (0x50, "←", 1), (0x51, "↓", 1), (0x4F, "→", 1));
        if (top > 0)
        {
            keys[keys.FindIndex(k => k.Hid == 0x29)] = new(0x35, "`", 0, top);
            string[] f = ["Esc", .. Enumerable.Range(1, 12).Select(i => $"F{i}"), "PrtSc", "Del", "Pause"]; byte[] hids = [0x29, .. Enumerable.Range(0x3A, 12).Select(i => (byte)i), 0x46, 0x4C, 0x48];
            for (int i = 0; i < f.Length; i++) keys.Add(new(hids[i], f[i], i, 0));
            keys.AddRange([new(0x4B, "PgUp", 15, top), new(0x4E, "PgDn", 15, top + 1), new(0x4A, "Home", 15, top + 2)]);
        }
        else { keys.Add(new(0x4C, "Del", 15, 0)); keys.Add(new(0x4B, "PgUp", 15, 1)); keys.Add(new(0x4E, "PgDn", 15, 2)); }
        return [.. keys];
    }

    static readonly Dictionary<string, byte> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Escape"] = 0x29, ["Print Screen"] = 0x46, ["Scroll Lock"] = 0x47, ["Pause/Break"] = 0x48, ["Insert"] = 0x49, ["Home"] = 0x4A, ["Page Up"] = 0x4B, ["Delete"] = 0x4C, ["End"] = 0x4D, ["Page Down"] = 0x4E,
        ["Right Arrow"] = 0x4F, ["Left Arrow"] = 0x50, ["Down Arrow"] = 0x51, ["Up Arrow"] = 0x52, ["Num Lock"] = 0x53, ["Number Pad /"] = 0x54, ["Number Pad *"] = 0x55, ["Number Pad -"] = 0x56, ["Number Pad +"] = 0x57, ["Number Pad Enter"] = 0x58, ["Number Pad ."] = 0x63, ["Number Pad 0"] = 0x62,
        ["Left Control"] = 0xE0, ["Left Shift"] = 0xE1, ["Left Alt"] = 0xE2, ["Left Windows"] = 0xE3, ["Right Control"] = 0xE4, ["Right Shift"] = 0xE5, ["Right Alt"] = 0xE6, ["Right Windows"] = 0xE7, ["Right Fn"] = 0xF0, ["Right Function"] = 0xF0, ["Left Fn"] = 0xF0, ["Caps Lock"] = 0x39, ["Space"] = 0x2C, ["Tab"] = 0x2B, ["Enter"] = 0x28, ["Backspace"] = 0x2A, ["\\"] = 0x31, ["Menu"] = 0x65,
    };
    static readonly Dictionary<string, byte> Labels = Layout(navigation: true, numpad: false).Where(k => k.Iso is null && k.Label is not ("Ctrl" or "Shift" or "Alt" or "Win")).ToDictionary(k => k.Label, k => k.Hid);

    /// <summary>The key an LED is under, from the name OpenRGB gives it ("Key: Left Shift"); null: not a key's.</summary>
    /// <param name="iso">Only on one of the two layouts ("Key: \ (ISO)").</param>
    public static byte? HidOf(string led, out bool? iso)
    {
        iso = led.EndsWith("(ISO)") ? true : led.EndsWith("(ANSI)") ? false : null;
        var name = led.Replace("(ISO)", "").Replace("(ANSI)", "").Trim(); if (name.StartsWith("Key: ")) name = name[5..].Trim();
        if (name == "\\" && iso == true) return 0x64;
        if (name == "#") return 0x32;
        if (name.StartsWith("Number Pad ") && name.Length == 12 && name[11] is >= '1' and <= '9') return (byte)(0x59 + name[11] - '1');
        return Names.TryGetValue(name, out var hid) || Labels.TryGetValue(name.Length == 1 ? name.ToUpperInvariant() : name, out hid) ? hid : null;
    }
}
