using System.Text.RegularExpressions;

namespace RigControl.Core;

/// <summary>A stretch of a device's lights that sits in one place: a zone, or one fan of a controller's channel.</summary>
public sealed record LightPiece(string Key, string Zone, int Index, int Start, int Count, string Name, string Device, RgbDeviceType Type, bool Header)
{
    public string Id => $"{Key}|{Zone}|{Index}";
}

/// <summary>Which part of the 3D PC each light is on. Devices don't tell, so it's a suggestion until it's set (<see cref="PcLayout.Lights"/>).</summary>
public static partial class LightMap
{
    /// <summary>Not a part of the case: it stands in front of it, or it's only in the list.</summary>
    public const string Desk = "desk", None = "";

    [GeneratedRegex("pump|logo|kraken|display", RegexOptions.IgnoreCase)] private static partial Regex Pump();
    [GeneratedRegex(@"\bfan|fan\b|fans\b|fan\d", RegexOptions.IgnoreCase)] private static partial Regex Fan();

    public static string ZoneName(RgbZone z) => string.IsNullOrWhiteSpace(z.DisplayName) ? z.Name : z.DisplayName;

    /// <summary>What each device is called, by key. Several with one name are told apart by their tag, or numbered when the tags don't do it (memory sticks).</summary>
    public static Dictionary<string, string> Names(IReadOnlyList<IRgbTarget> targets)
    {
        var names = new Dictionary<string, string>();
        foreach (var same in targets.GroupBy(t => t.Name))
        {
            var all = same.OrderBy(t => t.Key, StringComparer.Ordinal).ToList(); // the same numbers after every search
            bool tagged = all.All(t => t.Tag.Length > 0) && all.DistinctBy(t => t.Tag).Count() == all.Count;
            for (int i = 0; i < all.Count; i++) names[all[i].Key] = all.Count == 1 ? same.Key : tagged ? $"{same.Key} · {all[i].Tag}" : $"{same.Key} {i + 1}";
        }
        return names;
    }

    public static List<LightPiece> Pieces(IEnumerable<IRgbTarget> targets) =>
    [
        .. from t in targets
           from z in t.Zones
           from p in z.Segments.Count > 1
               ? z.Segments.Select((s, i) => new LightPiece(t.Key, z.Name, i, z.StartLed + (int)s.StartIndex, (int)s.LedsCount, s.Name.Length > 0 ? s.Name : $"Fan {i + 1}", t.Name, t.Type, false))
               : [new LightPiece(t.Key, z.Name, 0, z.StartLed, (int)z.LedsCount, ZoneName(z), t.Name, t.Type, z.Resizable)]
           where p.Count > 0 && p.Start >= 0 && p.Start + p.Count <= t.LedCount
           select p,
    ];

    static bool OnDesk(RgbDeviceType t) => t is RgbDeviceType.Keyboard or RgbDeviceType.Mouse or RgbDeviceType.Mousemat or RgbDeviceType.Headset or RgbDeviceType.HeadsetStand or RgbDeviceType.Gamepad
        or RgbDeviceType.Light or RgbDeviceType.Speaker or RgbDeviceType.Microphone or RgbDeviceType.Keypad or RgbDeviceType.Laptop or RgbDeviceType.Monitor;

    /// <summary>The parts of this PC that a light can be on: its fans' spots first, then "ram1", "gpu", "pump", "board", "strip1" and "strip2".</summary>
    public static List<string> Places(PcLayout shown)
    {
        var fans = shown.Fans.Values.SelectMany(s => s).ToHashSet();
        return
        [
            .. shown.AllSpots().Where(s => fans.Contains(s) && PcLayout.PlaceOf(s) is not (PcPlace.Pump or PcPlace.Gpu) && (shown.Cooler == PcCooler.Air || PcLayout.PlaceOf(s) != PcPlace.Cpu)),
            .. Enumerable.Range(1, Math.Clamp(shown.Memory, 1, 4)).Select(i => $"ram{i}"), .. shown.NoCard ? (string[])[] : ["gpu"], .. shown.Cooler == PcCooler.Liquid ? (string[])["pump"] : [], "board", "strip1", "strip2",
        ];
    }

    /// <summary>Each light's place: where it was set to be, or a suggestion by its kind, its name and the order of the fans.</summary>
    /// <param name="suggested">The lights whose place is only suggested.</param>
    public static Dictionary<string, string> Resolve(PcLayout shown, IReadOnlyList<LightPiece> pieces, out HashSet<string> suggested)
    {
        var places = Places(shown); var at = new Dictionary<string, string>(); suggested = [];
        foreach (var p in pieces)
            if (OnDesk(p.Type)) at[p.Id] = Desk;
            else if (shown.Lights.TryGetValue(p.Id, out var set) && (set == None || places.Contains(set))) at[p.Id] = set;
            else suggested.Add(p.Id);
        var left = pieces.Where(p => !at.ContainsKey(p.Id)).ToList(); List<LightPiece> later = [];
        var free = places.Where(s => PcLayout.PlaceOf(s) is not null && !at.ContainsValue(s)).ToList(); var strips = new Queue<string>(places.Where(s => s.StartsWith("strip") && !at.ContainsValue(s)));
        string Only(string place) => places.Contains(place) ? place : None;

        var memory = left.Where(p => p.Type == RgbDeviceType.Dram).Select(p => p.Key).Distinct().ToList(); int sticks = places.Count(s => s.StartsWith("ram"));
        foreach (var p in left)
        {
            string name = p.Name + (p.Type == RgbDeviceType.Cooler ? " " + p.Device : "");
            if (p.Type == RgbDeviceType.Dram) at[p.Id] = $"ram{memory.IndexOf(p.Key) % sticks + 1}";
            else if (p.Type == RgbDeviceType.Gpu) at[p.Id] = Only("gpu");
            else if (Fan().IsMatch(p.Name) || p.Type == RgbDeviceType.Cooler && !Pump().IsMatch(name)) later.Add(p);
            else if (Pump().IsMatch(name) && p.Type is RgbDeviceType.Cooler or RgbDeviceType.LedStrip) at[p.Id] = Only("pump");
            else if (p.Type == RgbDeviceType.Motherboard && !p.Header) at[p.Id] = "board";
            else if (p.Type is RgbDeviceType.Motherboard or RgbDeviceType.LedStrip or RgbDeviceType.Case) at[p.Id] = strips.TryDequeue(out var s) ? s : None;
            else at[p.Id] = None; // a drive, an accessory: only in the list
        }
        // the fans: first those whose name says where, then the rest in order
        foreach (var p in later.ToList())
            if (PcLayout.Read(p.Name) is { } said && free.Where(s => PcLayout.PlaceOf(s) == said.Place).ToList() is { Count: > 0 } there)
            {
                var spot = there.FirstOrDefault(s => s[^1] - '1' == said.At) ?? there[0]; at[p.Id] = spot; free.Remove(spot); later.Remove(p);
            }
        foreach (var p in later) { at[p.Id] = free.Count > 0 ? free[0] : None; if (free.Count > 0) free.RemoveAt(0); }
        return at;
    }

    /// <summary>Colours along a part: the lights from one end to the other, or once around a ring (the last column is the first again).</summary>
    public static void Along(ReadOnlySpan<Rgb> leds, Span<Rgb> columns, bool ring)
    {
        if (leds.Length == 0) { columns.Clear(); return; }
        for (int c = 0; c < columns.Length; c++)
        {
            double at = c / (double)(columns.Length - 1) * (ring ? leds.Length : leds.Length - 1); int i = (int)at;
            columns[c] = Rgb.Lerp(leds[i % leds.Length], leds[ring ? (i + 1) % leds.Length : Math.Min(i + 1, leds.Length - 1)], at - i);
        }
    }
}
