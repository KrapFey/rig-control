namespace RigControl.Core;

public enum PcCase { Tower, Compact, Showcase }
public enum PcCooler { Air, Liquid }
public enum PcPlace { Front, Top, Bottom, Rear, Side, Cpu, Pump, Gpu }

/// <summary>What the 3D PC looks like and where its fans sit (Your PC). Generic parts, not a replica.</summary>
public sealed class PcLayout
{
    public PcCase Case { get; set; }
    public PcCooler Cooler { get; set; }
    public PcPlace Radiator { get; set; } = PcPlace.Top;
    /// <summary>The radiator's length in fans (1 to 3: 120, 240 or 360 mm).</summary>
    public int RadiatorFans { get; set; } = 2;
    /// <summary>The setup was skipped: the layout stays a guess, and nothing asks again.</summary>
    public bool Skipped { get; set; }
    /// <summary>The fans' rings show the lighting's colours instead of the temperature.</summary>
    public bool RingsShowLighting { get; set; }
    /// <summary>Fan id -> the spots it drives, e.g. "front1" (one channel can drive several fans). None: not in the picture.</summary>
    public Dictionary<string, List<string>> Fans { get; set; } = [];

    /// <summary>The spots a case has for fans, "front1" and so on, the ones filled first at the front.</summary>
    public static IReadOnlyList<string> Spots(PcCase c, PcCooler cooler) =>
    [
        .. c switch
        {
            PcCase.Compact => (string[])["front1", "front2", "rear1", "top1", "top2", "bottom1", "bottom2"],
            PcCase.Showcase => ["side1", "side2", "side3", "rear1", "top1", "top2", "top3", "bottom1", "bottom2", "bottom3"],
            _ => ["front1", "front2", "front3", "rear1", "top1", "top2", "top3", "bottom1", "bottom2"],
        },
        "cpu1", .. cooler == PcCooler.Liquid ? (string[])["pump1"] : [], "gpu1",
    ];

    public static PcPlace? PlaceOf(string spot) => Enum.TryParse<PcPlace>(spot.TrimEnd('1', '2', '3'), true, out var p) && spot[^1] is >= '1' and <= '3' ? p : null;

    /// <summary>Several fans can share these spots (two CPU fan headers); a case spot holds one.</summary>
    public static bool Shared(string spot) => PlaceOf(spot) is PcPlace.Cpu or PcPlace.Pump or PcPlace.Gpu;

    /// <summary>Where a radiator fits in a case, and its longest length there.</summary>
    public static IReadOnlyDictionary<PcPlace, int> RadiatorPlaces(PcCase c) =>
        Spots(c, PcCooler.Air).Where(s => !Shared(s)).GroupBy(s => PlaceOf(s)!.Value).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>The spots the radiator covers, or none with an air cooler.</summary>
    public IReadOnlyList<string> RadiatorSpots()
    {
        if (Cooler != PcCooler.Liquid) return [];
        var at = Spots(Case, Cooler).Where(s => !Shared(s) && PlaceOf(s) == Radiator).ToList();
        int n = Math.Clamp(RadiatorFans, 1, 3);
        return at.Count <= n ? at : Radiator == PcPlace.Top ? at[^n..] : at[..n]; // at the top, away from the rear fan
    }

    /// <summary>Puts a fan on a spot, or takes it off; whatever sat there makes room.</summary>
    public void Toggle(string fan, string spot)
    {
        if (!Fans.TryGetValue(fan, out var mine)) Fans[fan] = mine = [];
        if (mine.Remove(spot)) return;
        if (!Shared(spot)) foreach (var f in Fans.Values) f.Remove(spot);
        mine.Add(spot);
    }

    /// <summary>
    /// The layout to show: the saved one, with a guess for every fan it doesn't know (all of them before the setup).
    /// Guesses go by a fan's name and the device it's on. The saved layout isn't changed.
    /// </summary>
    /// <param name="liquidDevice">The device with a coolant sensor, if there is one.</param>
    /// <param name="guessed">The fans whose spot is a guess.</param>
    public static PcLayout Resolve(PcLayout? saved, IReadOnlyList<StarterFan> fans, string? liquidDevice, out HashSet<string> guessed)
    {
        static bool Has(StarterFan f, params string[] words) => words.Any(w => f.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
        static bool Gpu(StarterFan f) => f.Id.Contains("gpu", StringComparison.OrdinalIgnoreCase);
        bool Pump(StarterFan f) => Has(f, "pump");
        bool Rad(StarterFan f) => !Pump(f) && !Gpu(f) && (Has(f, "radiator", "rad ", "aio") || liquidDevice is not null && f.Device == liquidDevice);

        bool chosen = saved is { Skipped: false };
        var l = new PcLayout { RingsShowLighting = saved?.RingsShowLighting ?? false, Skipped = saved?.Skipped ?? false };
        if (chosen) (l.Case, l.Cooler, l.Radiator, l.RadiatorFans) = (saved!.Case, saved.Cooler, saved.Radiator, saved.RadiatorFans);
        else
        {
            l.Cooler = liquidDevice is not null || fans.Any(Pump) ? PcCooler.Liquid : PcCooler.Air;
            l.RadiatorFans = fans.Count(Rad) is > 0 and var n ? Math.Min(n, 3) : 2;
        }
        // A radiator place the case hasn't got (edited by hand, or another case since) goes to one it has.
        var places = RadiatorPlaces(l.Case);
        if (!places.ContainsKey(l.Radiator)) l.Radiator = PcPlace.Top;
        l.RadiatorFans = Math.Clamp(l.RadiatorFans, 1, places[l.Radiator]);

        var spots = Spots(l.Case, l.Cooler);
        if (chosen)
            foreach (var f in fans)
                if (saved!.Fans.TryGetValue(f.Id, out var at)) l.Fans[f.Id] = [.. at.Where(spots.Contains).Distinct()];

        bool Free(string spot) => Shared(spot) || !l.Fans.Values.Any(a => a.Contains(spot));
        var unknown = fans.Where(f => !l.Fans.ContainsKey(f.Id)).ToList();
        guessed = [.. unknown.Select(f => f.Id)];
        var radiator = l.RadiatorSpots();
        void Put(StarterFan f, IEnumerable<string> at) => l.Fans[f.Id] = [.. at.Where(spots.Contains).Where(Free)];
        IEnumerable<string> At(PcPlace p) => spots.Where(s => PlaceOf(s) == p && !radiator.Contains(s)).Concat(radiator.Where(s => PlaceOf(s) == p));

        // Names that say it first, so a nameless fan never takes a named one's spot.
        var radFans = unknown.Where(Rad).ToList();
        // Many coolers' fans hang on the CPU fan header: with no other fan for the radiator, that's them.
        if (l.Cooler == PcCooler.Liquid && radFans.Count == 0 && !fans.Any(f => l.Fans.TryGetValue(f.Id, out var a) && a.Any(radiator.Contains))
            && unknown.FirstOrDefault(f => Has(f, "cpu") && !Gpu(f) && !Pump(f)) is { } header) radFans = [header];
        foreach (var f in unknown)
        {
            if (Gpu(f)) Put(f, ["gpu1"]);
            else if (Pump(f)) Put(f, ["pump1"]);
            else if (radFans.Contains(f)) Put(f, radFans.Count == 1 ? radiator : radiator.Where(Free).Take(1));
            else if (Has(f, "cpu")) Put(f, ["cpu1"]);
            else if (Has(f, "front", "intake")) Put(f, At(l.Case == PcCase.Showcase ? PcPlace.Side : PcPlace.Front).Where(Free).Take(1));
            else if (Has(f, "rear", "back", "exhaust")) Put(f, At(PcPlace.Rear).Take(1));
            else if (Has(f, "top")) Put(f, At(PcPlace.Top).Where(Free).Take(1));
            else if (Has(f, "bottom")) Put(f, At(PcPlace.Bottom).Where(Free).Take(1));
            else if (Has(f, "side")) Put(f, At(PcPlace.Side).Where(Free).Take(1));
        }
        foreach (var f in unknown.Where(f => !l.Fans.ContainsKey(f.Id)).ToList())
            Put(f, spots.Where(s => !Shared(s) && !radiator.Contains(s) && Free(s)).Take(1));
        return l;
    }
}
