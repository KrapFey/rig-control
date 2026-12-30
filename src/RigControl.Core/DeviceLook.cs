using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace RigControl.Core;

public enum KeySize { Full, Tenkeyless, Percent75, Percent65, Percent60 }

/// <summary>What a device is drawn as: its kind, and for a keyboard its keys and what else is on it.</summary>
public sealed partial record DeviceLook(RgbDeviceType Type, KeySize Size = KeySize.Full, bool Iso = false, bool Screen = false, bool Wheel = false, bool Rest = false, bool Strap = false, bool Extended = false)
{
    // Only models known to have them; ponytail: a list by name, as no keyboard says so itself.
    [GeneratedRegex(@"\bapex (pro|5|7)\b(?!.*mini)", RegexOptions.IgnoreCase)] private static partial Regex Screens();
    [GeneratedRegex(@"\bapex (pro|5|7)\b(?!.*mini)|blackwidow v[34] pro|huntsman (v2|v3 pro)|\bk(70|95|100)\b|\bg(815|910|913|915)\b", RegexOptions.IgnoreCase)] private static partial Regex Wheels();
    [GeneratedRegex(@"\bapex (pro|7)\b(?!.*mini)|blackwidow v4 pro|huntsman v3 pro|\bk(95|100)\b", RegexOptions.IgnoreCase)] private static partial Regex Rests();
    [GeneratedRegex(@"arctis", RegexOptions.IgnoreCase)] private static partial Regex Straps();
    [GeneratedRegex(@"\b(earbuds?|buds|gamebuds|hammerhead|in-ear)\b", RegexOptions.IgnoreCase)] private static partial Regex Buds();

    [GeneratedRegex(@"extended|\b\d?xxl\b|\b\dxl\b", RegexOptions.IgnoreCase)] private static partial Regex Long();

    /// <param name="keys">The keys it has, when its driver knows them.</param>
    /// <param name="leds">The names of its LEDs: a keyboard with one for each key names them.</param>
    public static DeviceLook Of(RgbDeviceType type, string name, IReadOnlyCollection<KeyCap>? keys = null, bool iso = false, IReadOnlyList<string>? leds = null, bool screen = false)
    {
        if (type == RgbDeviceType.Headset && Buds().IsMatch(name)) return new(RgbDeviceType.Earbuds);
        if (type is RgbDeviceType.Headset or RgbDeviceType.HeadsetStand) return new(type, Strap: Straps().IsMatch(name));
        if (type == RgbDeviceType.Mousemat) return new(type, Extended: Long().IsMatch(name));
        if (type != RgbDeviceType.Keyboard) return new(type);
        var has = keys is { Count: > 0 } ? keys.Select(k => k.Hid).ToHashSet() : [.. (leds ?? []).Select(l => KeyCap.HidOf(l, out _)).OfType<byte>()];
        if (keys is not { Count: > 0 } && has.Contains(0x64)) iso = true; // the key beside a short left Shift
        const byte Numpad5 = 0x5D, Up = 0x52, F5 = 0x3E, ScrollLock = 0x47, Insert = 0x49;
        var size = has.Count > 40 ? has.Contains(Numpad5) ? KeySize.Full : !has.Contains(Up) ? KeySize.Percent60 : !has.Contains(F5) ? KeySize.Percent65
                : has.Contains(ScrollLock) || has.Contains(Insert) ? KeySize.Tenkeyless : KeySize.Percent75
            : Named(name);
        return new(type, size, iso, screen || Screens().IsMatch(name), Wheels().IsMatch(name) || screen, Rests().IsMatch(name));
    }

    static KeySize Named(string name) =>
        Regex.IsMatch(name, @"tkl|tenkeyless|\b8[078]\b", RegexOptions.IgnoreCase) ? KeySize.Tenkeyless
        : Regex.IsMatch(name, @"\b75\b|75%", RegexOptions.IgnoreCase) ? KeySize.Percent75
        : Regex.IsMatch(name, @"\b6[58]\b|65%", RegexOptions.IgnoreCase) ? KeySize.Percent65
        : Regex.IsMatch(name, @"\b6[01]\b|60%|\bmini\b", RegexOptions.IgnoreCase) ? KeySize.Percent60 : KeySize.Full;

    /// <summary>A key, and its place among the keys: at most <see cref="Rows"/> rows of 32.</summary>
    public readonly record struct Placed(KeyCap Cap, int Row, int Column);
    public const int Rows = 6;
    static readonly ConcurrentDictionary<(KeySize, bool), Placed[]> _placed = [];
    public IReadOnlyList<Placed> Keys => Type != RgbDeviceType.Keyboard ? [] : _placed.GetOrAdd((Size, Iso), _ =>
        [.. KeyCap.Layout(Size).Where(k => k.Iso is null || k.Iso == Iso).GroupBy(k => k.Y).OrderBy(g => g.Key).SelectMany((g, row) => g.OrderBy(k => k.X).Select((k, i) => new Placed(k, row, i)))]);

    /// <summary>Which LED lights each key, by row and column; the nearest one by name, else from left to right. -1: no key there.</summary>
    public int[][] KeyLeds(IReadOnlyList<string> names, IReadOnlyList<float> x)
    {
        var by = new Dictionary<byte, int>(); bool? iso;
        for (int i = 0; i < names.Count; i++) if (KeyCap.HidOf(names[i], out iso) is { } hid && (iso is null || iso == Iso)) by.TryAdd(hid, i);
        var rows = Enumerable.Range(0, Rows).Select(_ => Enumerable.Repeat(-1, 32).ToArray()).ToArray(); double wide = Keys.Count == 0 ? 1 : Keys.Max(k => k.Cap.X + k.Cap.W);
        foreach (var (cap, row, column) in Keys)
            rows[row][column] = by.TryGetValue(cap.Hid, out int led) ? led : by.Count > 40 || x.Count == 0 ? -1 /* it has no light */ : Enumerable.Range(0, x.Count).MinBy(i => Math.Abs(x[i] - (cap.X + cap.W / 2) / wide));
        return rows;
    }
}
