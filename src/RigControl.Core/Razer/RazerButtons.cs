namespace RigControl.Core;

/// <summary>
/// What the buttons of a Razer mouse do, kept in the mouse's own profile: it works on any computer, with nothing running.
/// A binding is a function, a length and up to five bytes; each button has one normally and one while a HyperShift
/// button is held. Layout and codes from UnSynapsed (MIT); reading was checked on a DeathAdder V2.
/// </summary>
sealed class RazerButtons(byte tid, bool manyProfiles, RazerKeyboard.Transport io)
{
    /// <summary>The buttons by the mouse's own number. The left button isn't here: it always stays the left button.</summary>
    static readonly (byte id, string name)[] Names =
    [
        (2, "Right button"), (3, "Wheel click"), (4, "Side button, back"), (5, "Side button, forward"),
        (6, "Right side button, back"), (7, "Right side button, forward"), (9, "Wheel up"), (10, "Wheel down"),
        (11, "DPI up button"), (12, "DPI down button"), (14, "Profile button"), (15, "Sensitivity clutch"),
        (52, "Wheel tilt left"), (53, "Wheel tilt right"), (57, "Fn button"), (96, "DPI button"), (106, "Wheel mode button"),
        (109, "Extra button 1"), (128, "Extra button 2"),
        .. Enumerable.Range(0, 12).Select(i => ((byte)(64 + i), $"Side key {i + 1}")),
        .. Enumerable.Range(0, 7).Select(i => ((byte)(80 + i), $"Side key {i + 1} (small panel)")),
    ];

    const string Kept = "Something else (kept)"; // a macro, say: shown, and never written
    internal static readonly (string label, byte[] binding)[] Actions = Build();

    static (string, byte[])[] Build()
    {
        static byte[] B(byte fn, params byte[] data) { var b = new byte[7]; b[0] = fn; b[1] = (byte)data.Length; data.CopyTo(b, 2); return b; }
        var list = new List<(string, byte[])>
        {
            (Kept, []), ("Off", B(0)),
            ("Left click", B(1, 1)), ("Right click", B(1, 2)), ("Middle click", B(1, 3)), ("Back", B(1, 4)), ("Forward", B(1, 5)),
            ("Scroll up", B(1, 9)), ("Scroll down", B(1, 10)), ("Scroll left", B(1, 0x68)), ("Scroll right", B(1, 0x69)), ("Double click", B(11, 1)),
            ("DPI up", B(6, 1)), ("DPI down", B(6, 2)), ("Next DPI stage", B(6, 6)), ("Previous DPI stage", B(6, 7)),
            ("400 DPI while held", B(6, 5, 1, 144, 1, 144)), ("800 DPI while held", B(6, 5, 3, 32, 3, 32)),
            ("HyperShift (second layer while held)", B(12, 1)), ("Next profile", B(7, 4)), ("Wheel: free spin or tactile", B(18, 1)),
            ("Volume up", B(10, 0, 0xE9)), ("Volume down", B(10, 0, 0xEA)), ("Mute", B(10, 0, 0xE2)), ("Play or pause", B(10, 0, 0xCD)),
            ("Next track", B(10, 0, 0xB5)), ("Previous track", B(10, 0, 0xB6)),
        };
        // Keys: a modifier byte (1 Ctrl, 2 Shift, 4 Alt, 8 Win) and a HID key number.
        foreach (var (label, mods, key) in new (string, byte, byte)[]
        {
            ("Ctrl + C", 1, 6), ("Ctrl + V", 1, 25), ("Ctrl + X", 1, 27), ("Ctrl + Z", 1, 29), ("Ctrl + Y", 1, 28), ("Ctrl + A", 1, 4), ("Ctrl + S", 1, 22),
            ("Ctrl + T", 1, 23), ("Ctrl + W", 1, 26), ("Alt + Tab", 4, 43), ("Alt + F4", 4, 61), ("Win + D", 8, 7), ("Win + Shift + S", 10, 22),
            ("Enter", 0, 40), ("Esc", 0, 41), ("Tab", 0, 43), ("Space", 0, 44), ("Backspace", 0, 42), ("Delete", 0, 76),
            ("Home", 0, 74), ("End", 0, 77), ("Page up", 0, 75), ("Page down", 0, 78), ("Up", 0, 82), ("Down", 0, 81), ("Left", 0, 80), ("Right", 0, 79),
        }) list.Add(($"Key: {label}", B(2, mods, key)));
        for (byte i = 0; i < 26; i++) list.Add(($"Key: {(char)('A' + i)}", B(2, 0, (byte)(4 + i))));
        for (byte i = 0; i < 10; i++) list.Add(($"Key: {(i + 1) % 10}", B(2, 0, (byte)(30 + i))));
        for (byte i = 0; i < 12; i++) list.Add(($"Key: F{i + 1}", B(2, 0, (byte)(58 + i))));
        for (byte i = 0; i < 12; i++) list.Add(($"Key: F{i + 13}", B(2, 0, (byte)(104 + i))));
        return [.. list];
    }

    internal static int ActionIndex(string label) => Array.FindIndex(Actions, a => a.label == label);

    // Read once, then again when the profile changes: 20-odd requests are too many for every second.
    Dictionary<(byte button, byte layer), byte[]>? _now;
    byte _profile;

    public IEnumerable<RazerExtra> Extras() =>
        from layer in new byte[] { 0, 1 }
        from b in Names
        select new RazerExtra(
            new ExtraSetting
            {
                Id = $"button{b.id}{(layer == 1 ? "shift" : "")}", Label = b.name, Choices = Labels,
                Group = layer == 0 ? "Buttons · kept in the mouse" : "Buttons while HyperShift is held",
            },
            () => _now is not null && _now.TryGetValue((b.id, layer), out var raw) ? Index(raw) : null,
            v => Write(b.id, layer, v));

    static readonly string[] Labels = [.. Actions.Select(a => a.label)];
    static int Index(byte[] raw) => Math.Max(0, Array.FindIndex(Actions, a => a.binding.AsSpan().SequenceEqual(raw)));

    /// <summary>Which profile's buttons to show: the one in use, or the only one (0: the buttons as they are now).</summary>
    byte? Profile() => !manyProfiles ? (byte)1 : io(tid, 5, 0x84, 1, []) is { } r && r[0] is >= 1 and <= 5 ? r[0] : null;

    /// <summary>Reads the buttons if they aren't known yet, or another profile is in use.</summary>
    public void Refresh()
    {
        if (Profile() is not byte profile || (_now is not null && profile == _profile)) return;
        if (io(tid, 2, 0x84, 80, []) is not { } list || list[0] is 0 or > 79) return;
        var now = new Dictionary<(byte, byte), byte[]>();
        foreach (var id in list.Skip(1).Take(list[0]).Where(i => Names.Any(n => n.id == i)))
            for (byte layer = 0; layer < 2; layer++)
                if (Get(profile, id, layer) is { } raw) now[(id, layer)] = raw;
        (_now, _profile) = (now, profile);
    }

    /// <summary>The layer in the answer isn't checked: a DeathAdder V2 always gives the one last written, whichever it was asked for.</summary>
    byte[]? Get(byte profile, byte id, byte layer) =>
        io(tid, 2, 0x8C, 10, [profile, id, layer]) is { } r && r[0] == profile && r[1] == id && r[4] <= 5 ? r[3..10] : null;

    /// <summary>
    /// Writes one binding and reads it back, and the button's other layer with it; a mouse that kept something else, or
    /// changed the other layer too, gets its old one again.
    /// </summary>
    void Write(byte id, byte layer, int action)
    {
        byte other = (byte)(1 - layer);
        if (action <= 0 || _now is null || Profile() is not byte profile || profile != _profile || Get(profile, id, layer) is not { } old || Get(profile, id, other) is not { } beside) return;
        var want = Actions[action].binding;
        AppConfig.Log?.Invoke($"razer: button {id}{(layer == 1 ? " (HyperShift)" : "")} in profile {profile}: {Convert.ToHexString(old)} -> {Convert.ToHexString(want)}");
        io(tid, 2, 0x0C, 10, [profile, id, layer, .. want]);
        var got = Get(profile, id, layer);
        bool spilled = Get(profile, id, other) is not { } now || !now.AsSpan().SequenceEqual(beside);
        if (got is null || !got.AsSpan().SequenceEqual(want) || spilled)
        {
            AppConfig.Log?.Invoke($"razer: button {id}: the mouse didn't keep it, putting the old one back");
            if (spilled) io(tid, 2, 0x0C, 10, [profile, id, other, .. beside]);
            io(tid, 2, 0x0C, 10, [profile, id, layer, .. old]);
            got = Get(profile, id, layer) ?? old;
        }
        _now[(id, layer)] = got;
    }
}
