namespace RigControl.Core;

public enum PcCase { Tower, Compact, Showcase }
public enum PcCooler { Air, Liquid }
public enum PcColor { Black, White }
/// <summary>How a fan is mounted: it blows into the case or out of it. On a CPU cooler Out is towards the back, In towards the front.</summary>
public enum PcAir { In, Out }
public enum PcPlace { Front, Top, Bottom, Rear, Side, Cpu, Pump, Gpu }

/// <summary>What the 3D PC looks like and where its fans sit (Your PC). Generic parts, not a replica.</summary>
public sealed class PcLayout
{
    public PcCase Case { get; set; }
    public PcCooler Cooler { get; set; }
    public PcPlace Radiator { get; set; } = PcPlace.Top;
    /// <summary>The radiator's length in fans (1 to 3: 120, 240 or 360 mm).</summary>
    public int RadiatorFans { get; set; } = 2;
    public PcColor Color { get; set; }
    /// <summary>Glass at the front instead of a filter (a showcase always has it).</summary>
    public bool GlassFront { get; set; }
    /// <summary>Memory modules, 1 to 4.</summary>
    public int Memory { get; set; } = 2;
    /// <summary>A short graphics card with two fans instead of a long one with three.</summary>
    public bool ShortCard { get; set; }
    /// <summary>The graphics card's fans, 1 to 3; 0: as many as a card of that size has. A card can report fewer: two of them on one channel.</summary>
    public int CardFans { get; set; }
    /// <summary>Which channel drives each of the card's fans, from the back to the front; "" or missing: not set.</summary>
    public List<string> CardFanOf { get; set; } = [];
    /// <summary>In a layout to show: which fans share a channel is only suggested. No card says so itself.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool CardSuggested { get; private set; }
    /// <summary>No graphics card (before the setup: there's no sensor or fan of one).</summary>
    public bool NoCard { get; set; }
    /// <summary>An air cooler with two fin stacks, and room for a third fan.</summary>
    public bool DualTower { get; set; }
    /// <summary>A small cooler with a fan of its own, as it comes with a processor. Only with <see cref="PcCooler.Air"/>.</summary>
    public bool Stock { get; set; }
    /// <summary>
    /// The cooler was picked by you. Without this it follows the fans. The first builds saved Air as a default without
    /// saying so, so that counts as not picked; a liquid cooler or a twin tower was never a default.
    /// </summary>
    public bool CoolerChosen { get; set; }
    /// <summary>The setup was skipped: the layout stays a guess, and nothing asks again.</summary>
    public bool Skipped { get; set; }
    /// <summary>The fans' rings show the lighting's colours instead of the temperature.</summary>
    public bool RingsShowLighting { get; set; }
    /// <summary>Each fan's location: its hardware id -> the spots it drives, e.g. "front1" (one channel can drive several fans), or Off. Not in here: it has only a suggestion.</summary>
    public Dictionary<string, List<string>> Fans { get; set; } = [];
    /// <summary>Which way a fan blows, where it was set.</summary>
    public Dictionary<string, PcAir> Airflow { get; set; } = [];
    /// <summary>Which part a light is on, where it was set (<see cref="LightMap"/>): the light's id -> "front1", "ram2", "strip1", or "" for none.</summary>
    public Dictionary<string, string> Lights { get; set; } = [];

    /// <summary>In at the front, bottom and side, out at the top and back; a cooler's fans towards the back.</summary>
    public static PcAir Usual(PcPlace p) => p is PcPlace.Front or PcPlace.Bottom or PcPlace.Side ? PcAir.In : PcAir.Out;
    public PcAir AirOf(string fan, string spot) => Airflow.TryGetValue(fan, out var a) ? a : Usual(PlaceOf(spot) ?? PcPlace.Front);

    /// <summary>The spots a case has for fans, "front1" and so on, the ones filled first at the front.</summary>
    public static IReadOnlyList<string> Spots(PcCase c, PcCooler cooler, bool dual = false, bool stock = false) =>
    [
        .. c switch
        {
            PcCase.Compact => (string[])["front1", "front2", "rear1", "top1", "top2", "bottom1", "bottom2"],
            PcCase.Showcase => ["side1", "side2", "side3", "rear1", "top1", "top2", "top3", "bottom1", "bottom2", "bottom3"],
            _ => ["front1", "front2", "front3", "rear1", "top1", "top2", "top3", "bottom1", "bottom2", "bottom3", "side1", "side2", "side3", "rear2"],
        },
        .. cooler == PcCooler.Liquid ? (string[])["cpu1", "pump1"] : stock ? ["cpu1"] : dual ? ["cpu1", "cpu2", "cpu3"] : ["cpu1", "cpu2"], "gpu1",
    ];

    /// <summary>The spots of this PC.</summary>
    public IReadOnlyList<string> AllSpots() => Spots(Case, Cooler, DualTower, Stock);

    public static PcPlace? PlaceOf(string spot) => Enum.TryParse<PcPlace>(spot.TrimEnd('1', '2', '3'), true, out var p) && spot[^1] is >= '1' and <= '3' ? p : null;

    /// <summary>Several fans can share these spots (two CPU fan headers); a case spot holds one.</summary>
    public static bool Shared(string spot) => PlaceOf(spot) is PcPlace.Cpu or PcPlace.Pump or PcPlace.Gpu;

    /// <summary>Where a radiator fits in a case, and its longest length there.</summary>
    public static IReadOnlyDictionary<PcPlace, int> RadiatorPlaces(PcCase c) =>
        Spots(c, PcCooler.Air).Where(s => !Shared(s)).GroupBy(s => PlaceOf(s)!.Value).ToDictionary(g => g.Key, g => g.Key == PcPlace.Rear ? 1 : g.Count());

    /// <summary>The spots the radiator covers, or none with an air cooler.</summary>
    public IReadOnlyList<string> RadiatorSpots()
    {
        if (Cooler != PcCooler.Liquid) return [];
        var at = Spots(Case, Cooler).Where(s => !Shared(s) && PlaceOf(s) == Radiator).ToList();
        int n = Math.Clamp(RadiatorFans, 1, 3);
        return at.Count <= n ? at : Radiator == PcPlace.Top ? at[^n..] : at[..n]; // at the top, away from the rear fan
    }

    /// <summary>In place of spots: not shown on the PC, by choice.</summary>
    public const string Off = "off";

    /// <summary>One fan to a spot, except a pump's, a graphics card's, and the one processor spot under a liquid cooler.</summary>
    static bool Alone(string spot, PcCooler cooler) => !Shared(spot) || cooler == PcCooler.Air && PlaceOf(spot) == PcPlace.Cpu;

    /// <summary>
    /// Sets a fan's location (null: not shown). Whoever has that spot changes places with it. A fan that comes to another
    /// side blows the way that side's fans usually do.
    /// </summary>
    /// <param name="shown">The layout as shown, suggestions included: what the fans move from. Its case and cooler are kept too, as the spots belong to them.</param>
    /// <param name="from">Which of its spots it leaves; null = all of them.</param>
    /// <param name="also">It keeps its other spots: one channel, several fans.</param>
    public void SetPlace(string fan, string? spot, PcLayout shown, string? from = null, bool also = false)
    {
        KeepShape(shown);
        if (spot is null) { Fans[fan] = [Off]; return; }
        List<string> mine = [.. shown.Fans.GetValueOrDefault(fan) ?? []]; if (mine.Contains(spot) && Fans.ContainsKey(fan) && (also || mine.Count == 1)) return;
        from ??= also ? null : mine.FirstOrDefault(s => s != spot);
        if (Alone(spot, shown.Cooler))
            foreach (var (other, at) in shown.Fans.Where(f => f.Key != fan && f.Value.Contains(spot)).ToList())
            {
                List<string> theirs = [.. at.Where(s => s != spot)]; if (from is not null) { theirs.Add(from); Turn(other, spot, from); }
                if (theirs.Count > 0) Fans[other] = theirs; else Fans.Remove(other); // no place to go to: a suggestion again
            }
        if (from is not null) Turn(fan, from, spot);
        Fans[fan] = also ? [.. mine.Where(s => s != from), spot] : from is null || mine.Count <= 1 ? [spot] : [.. mine.Where(s => s != from), spot];
        void Turn(string who, string was, string now) { if (PlaceOf(was) != PlaceOf(now)) Airflow.Remove(who); }
    }

    /// <summary>One of a fan's several spots, or its only one, is given up.</summary>
    public void LeavePlace(string fan, string spot, PcLayout shown)
    {
        KeepShape(shown); List<string> left = [.. (shown.Fans.GetValueOrDefault(fan) ?? []).Where(s => s != spot)]; Fans[fan] = left.Count > 0 ? left : [Off];
    }

    /// <summary>Which way it blows. Its place is kept with it, or the setting would say nothing.</summary>
    public void SetAirflow(string fan, PcAir air, PcLayout shown)
    {
        KeepShape(shown); if (!Fans.ContainsKey(fan) && shown.Fans.GetValueOrDefault(fan) is { Count: > 0 } at) Fans[fan] = [.. at];
        Airflow[fan] = air;
    }

    /// <summary>The suggestions become settings.</summary>
    public void Accept(PcLayout shown, IEnumerable<string> suggested)
    {
        KeepShape(shown);
        foreach (var id in suggested) if (shown.Fans.GetValueOrDefault(id) is { Count: > 0 } at) { Fans[id] = [.. at]; Airflow[id] = shown.AirOf(id, at[0]); }
    }

    /// <summary>The parts the spots belong to, as shown.</summary>
    public void KeepShape(PcLayout shown)
    {
        if (!Skipped) return;
        (Case, Cooler, Radiator, RadiatorFans, NoCard, DualTower, Skipped) = (shown.Case, shown.Cooler, shown.Radiator, shown.RadiatorFans, shown.NoCard, shown.DualTower, false);
    }

    /// <summary>Where on its side a spot is, in words: "upper", "towards the front".</summary>
    public static string SayAt(string spot, int of)
    {
        int n = spot[^1] - '1'; var place = PlaceOf(spot);
        if (place == PcPlace.Cpu) return n switch { 0 => "Front side", 1 => "Back side", _ => "In the middle" };
        if (of < 2) return "";
        var row = place is PcPlace.Top or PcPlace.Bottom ? (string[])["Towards the back", "Middle", "Towards the front"] : ["Upper", "Middle", "Lower"];
        return of == 2 && n == 1 ? row[2] : row[Math.Min(n, 2)];
    }

    static readonly string[] Vertical = ["top", "mid", "bottom"], Deep = ["back", "mid", "front"];

    /// <summary>
    /// What a fan's name says about its place: "Front Top" is the upper one at the front, "Top Front" the one at the top
    /// nearest the front. At counts from the top, or from the back, 0 to 2; for the CPU's fans 0 is the one towards the front.
    /// Null when it says nothing; not Clear when it can be read two ways.
    /// </summary>
    public static (PcPlace Place, int? At, bool Clear)? Read(string name)
    {
        var words = System.Text.RegularExpressions.Regex.Matches(name, @"\p{Lu}+(?!\p{Ll})|\p{Lu}?\p{Ll}+|\d+").Select(m => m.Value.ToLowerInvariant())
            .Select(w => w.Length > 5 && w.EndsWith("fan") ? w[..^3] : w)
            .Select(w => w switch { "upper" => "top", "lower" => "bottom", "middle" or "center" or "centre" or "central" => "mid", "rear" => "back", _ => w }).ToList();
        int? number = words.Where(w => w is "1" or "2" or "3").Select(w => (int?)(w[0] - '1')).FirstOrDefault();
        if (words.Contains("cpu"))
            return (PcPlace.Cpu, words.Any(w => w is "front" or "intake" or "push") ? 0 : words.Any(w => w is "back" or "exhaust" or "pull" or "opt") ? 1 : words.Contains("mid") ? 2 : number ?? 0, true);

        // "Upper front": upper only ever says where along a side
        bool along = System.Text.RegularExpressions.Regex.IsMatch(name, @"^\W*(upper|lower)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var said = words.Where(w => w is "front" or "top" or "bottom" or "side" or "back").Distinct().ToList(); bool mid = words.Contains("mid");
        if (along && said.Count > 1) (said[0], said[1]) = (said[1], said[0]);
        if (said.Count == 0)
            return words.Contains("exhaust") ? (PcPlace.Rear, null, number is null) : words.Contains("intake") ? (PcPlace.Front, mid ? 1 : number, false) : null;

        var place = said[0] switch { "front" => PcPlace.Front, "top" => PcPlace.Top, "bottom" => PcPlace.Bottom, "side" => PcPlace.Side, _ => PcPlace.Rear };
        var row = place is PcPlace.Top or PcPlace.Bottom ? Deep : Vertical;
        int at = said.Count > 1 ? Array.IndexOf(row, said[1]) : mid ? 1 : -1;
        bool odd = said.Count > 2 || said.Count > 1 && (at < 0 || mid || place == PcPlace.Rear) // "Front rear", "Rear top"
            || words.IndexOf("intake") is >= 0 and var intake && intake < words.FindIndex(x => x == said[0]) && (place is PcPlace.Top or PcPlace.Bottom) && said.Count == 1; // "Intake top": the front's?
        return (place, at >= 0 ? at : number, !odd);
    }

    /// <summary>
    /// The layout to show: every fan where its setting says, and a suggestion for each fan that has none, by its name and
    /// device. A setting always wins, whatever the fan is called. The saved layout isn't changed.
    /// </summary>
    /// <param name="liquidDevice">The device with a coolant sensor, if there is one.</param>
    /// <param name="suggested">The fans whose place is only suggested.</param>
    /// <param name="card">Whether a graphics card was found.</param>
    public static PcLayout Resolve(PcLayout? saved, IReadOnlyList<StarterFan> fans, string? liquidDevice, out HashSet<string> suggested, bool card = true)
    {
        static bool Has(StarterFan f, params string[] words) => words.Any(w => f.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
        static bool Gpu(StarterFan f) => FanChannel.OnCard(f.Id);
        bool Pump(StarterFan f) => Has(f, "pump");
        bool Rad(StarterFan f) => !Pump(f) && !Gpu(f) && (Has(f, "radiator", "rad ", "aio") || liquidDevice is not null && f.Device == liquidDevice && Read(f.Name) is not { Clear: true });

        // The name you gave it counts, else the header it's on: "Front top" on the pump header is no pump.
        fans = [.. fans.Select(f => f.Header is { } h && Read(f.Name) is null && !Pump(f) && !Has(f, "radiator", "rad ", "aio") ? f with { Name = $"{f.Name} {h}" } : f)];

        bool chosen = saved is { Skipped: false };
        var l = new PcLayout { RingsShowLighting = saved?.RingsShowLighting ?? false, Skipped = saved?.Skipped ?? false };
        if (saved is not null) (l.Color, l.GlassFront, l.Memory, l.ShortCard, l.DualTower, l.Lights) = (saved.Color, saved.GlassFront, Math.Clamp(saved.Memory, 1, 4), saved.ShortCard, saved.DualTower, new(saved.Lights ?? []));
        // The card's fans: as many as there are channels at least, and each on one of them.
        List<string> channels = [.. fans.Where(Gpu).Select(f => f.Id)];
        l.CardFans = Math.Clamp(Math.Max(saved?.CardFans is > 0 and var said ? said : l.ShortCard ? 2 : 3, channels.Count), 1, 3);
        for (int i = 0; i < l.CardFans; i++)
        {
            bool set = saved?.CardFanOf.ElementAtOrDefault(i) is { } c && channels.Contains(c); l.CardSuggested |= !set && channels.Count > 1 && channels.Count < l.CardFans;
            // three fans on two channels: most likely the outer two together
            l.CardFanOf.Add(set ? saved!.CardFanOf[i] : channels.Count == 0 ? "" : channels[i % channels.Count]);
        }
        l.NoCard = chosen ? saved!.NoCard : !card;
        if (chosen) (l.Case, l.Cooler, l.Radiator, l.RadiatorFans, l.Stock, l.CoolerChosen) = (saved!.Case, saved.Cooler, saved.Radiator, saved.RadiatorFans, saved.Stock, saved.CoolerChosen);
        else l.RadiatorFans = fans.Count(Rad) is > 0 and var n ? Math.Min(n, 3) : 2;
        int onCpu = fans.Count(f => !Gpu(f) && !Pump(f) && !Rad(f) && (saved?.Fans.GetValueOrDefault(f.Id) is { Count: > 0 } at && at is not [Off] ? at.Any(s => PlaceOf(s) == PcPlace.Cpu) : Read(f.Name) is { Place: PcPlace.Cpu }));
        if (!(chosen && (saved!.CoolerChosen || saved.Cooler == PcCooler.Liquid || saved.DualTower)))
        {
            // Not picked: a pump or a radiator means liquid, fans on the CPU a tower with one on each side, none a small cooler.
            l.Cooler = liquidDevice is not null || fans.Any(f => Pump(f) || Rad(f)) ? PcCooler.Liquid : PcCooler.Air;
            l.Stock = l.Cooler == PcCooler.Air && onCpu == 0;
            l.DualTower = l.Cooler == PcCooler.Air && onCpu > 2; // a third fan needs its middle
        }
        else l.Stock &= l.Cooler == PcCooler.Air && !l.DualTower && onCpu < 2; // two fans don't fit on a small cooler
        // A radiator place the case hasn't got (edited by hand, or another case since) goes to one it has.
        var places = RadiatorPlaces(l.Case);
        if (!places.ContainsKey(l.Radiator)) l.Radiator = PcPlace.Top;
        l.RadiatorFans = Math.Clamp(l.RadiatorFans, 1, places[l.Radiator]);

        var spots = l.AllSpots();
        bool Free(string spot) => !Alone(spot, l.Cooler) || !l.Fans.Values.Any(a => a.Contains(spot));
        foreach (var f in fans)
        {
            if (Gpu(f)) { l.Fans[f.Id] = ["gpu1"]; continue; } // always where the card is
            if (saved?.Fans.TryGetValue(f.Id, out var at) != true || at!.Count == 0) continue;
            List<string> has = [.. at.Where(s => s != "gpu1" && spots.Contains(s)).Distinct().Where(Free)]; if (has.Count > 0 || at is [Off]) l.Fans[f.Id] = has; // a spot this case hasn't got: suggested anew
            if (saved.Airflow.TryGetValue(f.Id, out var air)) l.Airflow[f.Id] = air;
        }
        var radiator = l.RadiatorSpots(); var unknown = fans.Where(f => !l.Fans.ContainsKey(f.Id)).ToList();
        suggested = [.. unknown.Select(f => f.Id)];
        void Put(StarterFan f, IEnumerable<string> at) => l.Fans[f.Id] = [.. at.Where(spots.Contains).Where(Free)];
        List<string> Row(PcPlace p) => [.. spots.Where(s => PlaceOf(s) == p)];
        PcPlace Here(PcPlace p) => Row(p).Count > 0 ? p : p == PcPlace.Front ? PcPlace.Side : p == PcPlace.Side ? PcPlace.Front : p; // the side of a showcase is where others have their front

        // The spot a name settles on, if it does.
        string? Said(StarterFan f)
        {
            if (Gpu(f) || Pump(f) || Rad(f) || Read(f.Name) is not { Clear: true } r || Here(r.Place) != r.Place) return null;
            var row = Row(r.Place); int n = row.Count, at = r.At ?? (r.Place == PcPlace.Rear || n == 1 ? 0 : -1);
            if (r.Place == PcPlace.Cpu && l.Cooler == PcCooler.Liquid) return "cpu1";
            if (at == 2 && n == 2 && r.Place != PcPlace.Cpu) at = 1; // the lower of two
            return at >= 0 && at < n ? row[at] : null;
        }
        var radFans = unknown.Where(Rad).ToList();
        // Many coolers' fans hang on the CPU fan header: with no other fan for the radiator, that's them.
        if (l.Cooler == PcCooler.Liquid && radFans.Count == 0 && !l.Fans.Values.Any(a => a.Any(radiator.Contains)) && !unknown.Any(f => Said(f) is { } s && radiator.Contains(s))
            && unknown.FirstOrDefault(f => Has(f, "cpu") && !Gpu(f) && !Pump(f)) is { } header) radFans = [header];
        // First the names that say it, so another never takes their spot.
        foreach (var f in unknown.Except(radFans)) if (Said(f) is { } spot && Free(spot)) Put(f, [spot]);
        foreach (var f in unknown.Where(f => !l.Fans.ContainsKey(f.Id)))
        {
            if (Pump(f)) Put(f, ["pump1"]);
            else if (radFans.Contains(f)) Put(f, radFans.Count == 1 ? radiator : radiator.Where(Free).Take(1));
            else if (Read(f.Name) is { } r && Row(Here(r.Place)).OrderBy(radiator.Contains).FirstOrDefault(Free) is { } spot) Put(f, [spot]);
        }
        foreach (var f in unknown.Where(f => !l.Fans.ContainsKey(f.Id)).ToList())
            Put(f, spots.Where(s => !Shared(s) && !radiator.Contains(s) && Free(s)).Take(1));
        // "Top intake" says how it blows
        foreach (var f in unknown)
            if (l.Fans[f.Id].FirstOrDefault() is { } spot && !Shared(spot) && (Has(f, "intake") || Has(f, "exhaust")) && !l.Airflow.ContainsKey(f.Id)) l.Airflow[f.Id] = Has(f, "intake") ? PcAir.In : PcAir.Out;
        return l;
    }
}
