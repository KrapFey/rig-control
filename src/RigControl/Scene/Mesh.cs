using System.Numerics;
using System.Runtime.InteropServices;
using RigControl.Core;

namespace RigControl.Scene;

[StructLayout(LayoutKind.Sequential)]
public struct Vertex { public Vector3 Pos, Normal; public uint Color, Part; } // Part: its row of light colours and how visible it is (PcModel.RowOf)

/// <summary>A place for a fan. Normal is the side the fan shows inside the case; its body extends that way from At.</summary>
public readonly record struct Spot(string Id, PcPlace Place, float Size, Vector3 At, Vector3 Normal, bool Framed = true)
{
    public float Depth => Size * .12f;
    public Vector3 X => Vector3.Normalize(Vector3.Cross(MathF.Abs(Normal.Y) > .5f ? Vector3.UnitX : Vector3.UnitY, Normal));
    public Vector3 Y => Vector3.Cross(Normal, X);
}

/// <summary>A PC for the 3D view: its case and parts as triangles, and the spots fans go. Y points down; back wall at z -140.</summary>
public sealed class PcModel
{
    public PcLayout Layout { get; }
    public Spot[] Spots { get; }
    /// <summary>The spots with a fan, in the order they're drawn; fan ids beside them (null: turns with no reading).</summary>
    public Spot[] Fans { get; }
    public string[] FanIds { get; }
    /// <summary>Which of them blow into the case (on the CPU's cooler: towards the front).</summary>
    public bool[] In { get; }
    /// <summary>One part without the rest (the model gallery): "cooler", "card", "memory" or "fan".</summary>
    public string? Only { get; init; }
    /// <summary>Built when first asked for, on the view's own thread.</summary>
    public Mesh Case => field ??= Build();
    public Vector3 Center { get; }

    const float Left = -330, Top = -330;
    readonly float _right, _bottom, _aside;

    // ---- what's lit: a row of colours for each part (row 0: the case itself), then for the desk, then for the fans
    public const int DeskRow = 10, MostDesk = 8, FanRow = DeskRow + MostDesk, MostFans = 32, KeyRow = FanRow + MostFans, Rows = KeyRow + DeviceLook.Rows; // 56, as in Shaders.hlsl
    public static int RowOf(string place) => place switch { "ram1" => 1, "ram2" => 2, "ram3" => 3, "ram4" => 4, "gpu" => 5, "pump" => 6, "board" => 7, "strip1" => 8, "strip2" => 9, _ => 0 };
    /// <summary>The devices in front of the case, as "key" and kind, and where each stands.</summary>
    public (string Key, DeviceLook Look)[] Desk { get; }
    /// <summary>Which of them has a row of lights for each row of its keys: the first keyboard.</summary>
    public int Keyboard => Array.FindIndex(Desk, d => d.Look.Type == RgbDeviceType.Keyboard);
    public Vector3[] DeskAt { get; }
    /// <summary>Which of the strips and the motherboard's lights this PC has.</summary>
    readonly IReadOnlySet<string> _extras;
    /// <summary>The device alone, without the PC (Devices).</summary>
    public bool Alone { get; }
    /// <summary>What can be pointed at, and its box: "ram1", "gpu", "desk:" and a device's key.</summary>
    public List<(string Place, Vector3 Lo, Vector3 Hi)> Parts { get; } = [];
    /// <summary>The lights that parts other than fans throw: their row, where along it, from where, how strong.</summary>
    public List<(int Row, float U, Vector3 At, float Strength)> Lamps { get; } = [];
    public float Ground => Alone ? 0 : _bottom + 37;

    static int[] Sticks(int n) => n switch { 1 => [1], 2 => [1, 3], 3 => [0, 1, 3], _ => [0, 1, 2, 3] };

    void FindParts()
    {
        void Part(string place, Vector3 mid, Vector3 size) => Parts.Add((place, mid - size / 2, mid + size / 2));
        if (!Alone)
        {
            var sticks = Sticks(Layout.Memory); for (int i = 0; i < sticks.Length; i++) Part($"ram{i + 1}", new(12 + sticks[i] * 23, -130, -90), new(21, 186, 66));
            Lamps.Add((1, .5f, new(46, -130, -34), .5f)); Lamps.Add((5, .5f, new(-80, 112, 104), Layout.NoCard ? 0 : .55f));
            if (!Layout.NoCard) Part("gpu", new((-288 + CardEnd) / 2, 80, -28), new(CardEnd + 288, 88, 212));
            if (Layout.Cooler == PcCooler.Liquid) Part("pump", new(-100, -130, -92), new(104, 104, 60));
            float w = _right - Left - 70, x = (Left + _right) / 2;
            if (_extras.Contains("board")) { Part("board", new(-264, -160, -98), new(52, 200, 70)); Lamps.Add((7, .5f, new(-246, -160, -40), .3f)); }
            foreach (var (place, y, row) in ((string, float, int)[])[("strip1", Top + 9, 8), ("strip2", _bottom - 8, 9)])
                if (_extras.Contains(place)) { Part(place, new(x, y, 124), new(w, 16, 18)); foreach (float u in (float[])[.2f, .8f]) Lamps.Add((row, u, new(x + (u - .5f) * w, y + (row == 8 ? 26 : -26), 112), .42f)); }
        }
        for (int i = 0; i < Desk.Length; i++)
        {
            var s = Scene.Desk.Size(Desk[i].Look); Part("desk:" + Desk[i].Key, DeskAt[i] - new Vector3(0, s.Y / 2, 0), s);
            foreach (var (u, at, strength) in Scene.Desk.Lamps(Desk[i].Look)) Lamps.Add((DeskRow + i, u, DeskAt[i] + at, strength));
        }
    }

    /// <summary>One device by itself.</summary>
    public PcModel(string key, DeviceLook look)
    {
        Alone = true; Layout = new(); _extras = new HashSet<string>(); Spots = Fans = []; FanIds = []; In = []; Desk = [(key, look)]; DeskAt = [default]; Center = new(0, -Scene.Desk.Size(look).Y / 2, 0); FindParts();
    }

    /// <param name="waiting">Fans with no place yet: they stand in front of the case.</param>
    /// <param name="extras">The lights it has besides its fans, memory, card and pump: "board", "strip1", "strip2".</param>
    /// <param name="desk">Devices in front of the case.</param>
    public PcModel(PcLayout layout, IReadOnlyList<string>? waiting = null, IReadOnlySet<string>? extras = null, IReadOnlyList<(string, DeviceLook)>? desk = null)
    {
        _extras = extras ?? new HashSet<string>(); Desk = [.. (desk ?? []).Take(MostDesk)];
        Layout = layout; var wait = (waiting ?? []).Take(6).ToList(); _aside = (wait.Count + 1) / 2 * 128;
        (_right, _bottom) = layout.Case == PcCase.Compact ? (250, 215) : (330, 330);
        Center = new((Left + _right) / 2, (Top + _bottom) / 2, 0);
        var radiator = layout.RadiatorSpots();
        Spots = [.. layout.AllSpots().Where(s => s != "gpu1").Select(s => Place(s, radiator.Contains(s)))];
        var used = Spots.Select(s => (s, id: layout.Fans.FirstOrDefault(f => f.Value.Contains(s.Id)).Key)).Where(x => x.id is not null).ToList();
        // the card's fans, spread along it
        int cards = Math.Max(1, layout.CardFans); float pitch = (CardEnd + 288) / cards;
        Spot[] own = layout.NoCard ? [] : [.. Enumerable.Range(0, cards).Select(i => new Spot("gpu1", PcPlace.Gpu, Math.Min(128, pitch - 8), new(-288 + pitch * (i + .5f), CardY, -28), Vector3.UnitY, false))];
        if (layout.Stock && !used.Any(x => x.s.Id == "cpu1")) own = [Spots.First(s => s.Id == "cpu1"), .. own]; // a small cooler has a fan, though no header reports it
        Fans = [.. used.Where(x => x.s.Place != PcPlace.Pump).Select(x => x.s), .. wait.Select((_, i) => new Spot("wait", PcPlace.Pump, 118, new(_right + 120 + i / 2 * 128, _bottom - 28 - i % 2 * 126, 60), Vector3.UnitZ)), .. own];
        FanIds = [.. used.Where(x => x.s.Place != PcPlace.Pump).Select(x => x.id), .. wait, .. own.Where(s => s.Place == PcPlace.Cpu).Select(_ => ""), .. own.Where(s => s.Place == PcPlace.Gpu).Select((_, i) => layout.CardFanOf.ElementAtOrDefault(i) ?? "")];
        In = [.. Fans.Select((s, i) => layout.AirOf(FanIds[i], s.Id) == PcAir.In)];
        DeskAt = Scene.Desk.Arrange([.. Desk.Select(d => d.Look)], Left, _right + 47, _bottom + 37); FindParts();
    }

    Spot Place(string id, bool onRadiator)
    {
        int n = id[^1] - '1'; float off = onRadiator ? 46 : 0, cx = Center.X; bool compact = Layout.Case == PcCase.Compact;
        return PcLayout.PlaceOf(id) switch
        {
            PcPlace.Front => new(id, PcPlace.Front, 200, new(_right - 4 - off, compact ? -161 + n * 206 : (n - 1) * 212, 0), -Vector3.UnitX),
            PcPlace.Top => new(id, PcPlace.Top, 186, new(compact ? cx - 95 + n * 190 : (n - 1) * 190, Top + 3 + off, 0), Vector3.UnitY),
            PcPlace.Bottom => new(id, PcPlace.Bottom, 186, new(compact ? cx - 95 + n * 190 : (n - 1) * 190, _bottom - 3 - off, 0), -Vector3.UnitY),
            PcPlace.Side => new(id, PcPlace.Side, 194, new(230, (n - 1) * 206, -137 + off), Vector3.UnitZ),
            PcPlace.Rear => new(id, PcPlace.Rear, n == 0 ? 176 : 132, new(Left + off, n == 0 ? -198 : -40, 0), Vector3.UnitX),
            PcPlace.Pump => new(id, PcPlace.Pump, 92, new(-100, -130, -84), Vector3.UnitZ),
            _ when Layout.Stock => new(id, PcPlace.Cpu, 128, new(-100, -130, -56), Vector3.UnitZ),
            _ when Layout.Cooler == PcCooler.Liquid => new(id, PcPlace.Cpu, 92, new(-100, -130, -52), Vector3.UnitZ),
            // on the fins: one pushes from the front (a little higher, over the memory), one pulls towards the back
            _ => n switch { 0 => new(id, PcPlace.Cpu, 184, new(Layout.DualTower ? -33 : -58, -130, 42), Vector3.UnitX), 1 => new(id, PcPlace.Cpu, 184, new(Layout.DualTower ? -151 : -142, -130, 32), -Vector3.UnitX), _ => new(id, PcPlace.Cpu, 184, new(-81, -130, 32), -Vector3.UnitX) },
        };
    }

    /// <summary>The corners of all of it, feet and roof included.</summary>
    public IEnumerable<Vector3> Corners() { foreach (var x in (float[])[Left - 10, _right + (_aside > 0 ? 52 + _aside : Layout.Case == PcCase.Showcase ? 10 : 47)]) foreach (var y in (float[])[Top - 25, _bottom + 37]) foreach (var z in (float[])[Behind, 146]) yield return new(x, y, z); }

    /// <summary>The middle of a place, for the camera: its own spots, or the case's middle when it has none.</summary>
    public Vector3 Middle(PcPlace place, bool radiatorOnly = false)
    {
        if (place == PcPlace.Gpu) return new(-40, 80, 0);
        if (place is PcPlace.Cpu or PcPlace.Pump) return new(-100, -130, Layout.Cooler == PcCooler.Air && !Layout.Stock ? 20 : -60);
        var at = Spots.Where(s => s.Place == place && (!radiatorOnly || Layout.RadiatorSpots().Contains(s.Id))).ToList();
        return at.Count == 0 ? Center : at.Aggregate(Vector3.Zero, (a, s) => a + s.At) / at.Count;
    }

    /// <summary>The power supply sits behind the motherboard, so the floor is free; a tower with nothing on its floor has it under a cover.</summary>
    public bool Covered => Layout.Case == PcCase.Tower && Layout.Radiator != PcPlace.Bottom && !Layout.Fans.Values.Any(a => a.Any(s => PcLayout.PlaceOf(s) == PcPlace.Bottom));
    /// <summary>How far the case reaches behind the motherboard.</summary>
    public float Behind => Layout.Case == PcCase.Compact || Covered ? -168 : -262;
    /// <summary>Where the graphics card ends, towards the front.</summary>
    float CardEnd => -288 + (Layout.ShortCard ? 300 : 432);
    public const float CardY = 119;

    Mesh Build()
    {
        const int Metal = Mesh.Metal, Gloss = Mesh.Gloss, Soft = Mesh.Soft;
        if (Alone) { var d = new Mesh(); d.EndCase(); Scene.Desk.Build(d, Desk[0].Look, DeskAt[0], DeskRow, Keyboard == 0); d.BeginFloor(); Floor(d); d.BeginGlass(); return d; }
        if (Only is not null)
        {
            var p = new Mesh(); if (Only == "cooler") { Cooler(p); p.Part = 0; Radiator(p); } else if (Only == "memory") Memory(p); else if (Only == "card") { p.Part = 5; Card(p, 164); }
            else p.Tube(new(-322, -120, -40), new(-322, -100, -60), new(-318, -60, -70), new(-318, -40, -110), 2.4f, 0x141517 | Mesh.Soft, 10, 6); // a fan's lead
            p.EndCase(); p.BeginFloor(); p.BeginGlass(); return p;
        }
        var m = new Mesh(); float R = _right, B = _bottom, h = B - Top, cx = Center.X, cy = Center.Y, back = Behind, deep = 142 - back, mz = (142 + back) / 2; bool compact = Layout.Case == PcCase.Compact, white = Layout.Color == PcColor.White;
        int shell = white ? 0xaeb1b3 : 0x2b2e31, inside = white ? 0x94989b : 0x26292c, trim = (white ? 0xc8cbcc : 0x3b3f43) | Gloss, dark = 0x141517;
        bool sides = Layout.Case == PcCase.Showcase || Layout.Fans.Values.Any(a => a.Any(s => PcLayout.PlaceOf(s) == PcPlace.Side)) || Layout.RadiatorSpots().Any(s => PcLayout.PlaceOf(s) == PcPlace.Side);

        // ---- the case: tray, floor, roof, front, feet
        m.Box(cx, cy, -145, R - Left, h, 10, inside, 1); m.Box((R + Left) / 2, B + 6, mz, R - Left + 4, 12, deep, shell, 2);
        m.Box((R + Left) / 2, Top - 9, mz, R - Left + 4, 18, deep, shell, 3); m.Box((R + Left) / 2, Top - 21, mz, R - Left - 30, 8, deep - 30, dark, 2);
        for (int i = 0; i < (int)((R - Left - 60) / 11); i++) m.Box(Left + 36 + i * 11, Top - 21, 128, 5, 7, 5, shell, 1); // the roof's vent
        bool open = Layout.Case == PcCase.Showcase; // a showcase has glass at the front too
        if (open) { m.Box(R + 5, cy, -138, 10, h, 14, trim, 2); m.Box(R + 4, B + 2, mz, 12, 20, deep, shell, 2); }
        else
        {
            m.Box(R + 24, cy - 3, mz, 44, h + 36, deep, shell, 7); m.Box(R + 1, cy, 0, 3, h - 4, 272, dark, .5f);
            for (int i = 0; i < (int)(h / 13); i++) m.Box(R + 26, Top + 14 + i * 13, 141.5f, 22, 5, 3, dark, 1); // air goes in along the front's edge
        }
        foreach (var x in (float[])[Left + 60, R - 40]) foreach (var z in (float[])[100, back + 50]) { m.Box(x, B + 22, z, 84, 20, 40, trim, 4); m.Box(x, B + 34, z, 76, 5, 34, 0x101112 | Soft, 1); }
        m.Box(cx + 40, B + 14, 141, 150, 5, 8, trim, 2); // the dust filter's grip
        // the frame the glass closes on, with its catches
        m.Box((R + Left) / 2, Top - 3, 141, R - Left + 8, 8, 7, trim, 2); m.Box((R + Left) / 2, B + 3, 141, R - Left + 8, 8, 7, trim, 2); m.Box(Left - 1, cy, 141, 8, h, 7, trim, 2); if (!open) m.Box(R + 1, cy, 141, 8, h, 7, trim, 2);
        foreach (var y in (float[])[Top + 30, B - 30]) m.Knob(new(Left - 1, y, 144), 6, 5, 0x6c7277 | Metal);
        // buttons and sockets on the roof's edge
        if (!open) { m.Knob(new(R + 24, Top - 9, 140), 5, 4, 0x6c7277 | Metal); foreach (var x in (float[])[R - 16, R - 46]) m.Box(x, Top - 9, 141.5f, 20, 6, 3, dark, 1); }

        // ---- the back, cut low so it doesn't hide the inside: sockets, slot covers, and the power supply's chamber
        m.Box(Left - 3, cy, -112, 6, h, 60, shell, 1); m.Box(Left - 3, B - 24, 0, 6, 48, 280, shell, 1); m.Box(Left - 3, Top + 12, 0, 6, 24, 280, shell, 1);
        for (int i = 0; i < (compact ? 4 : 7); i++) { float y = 52 + i * 33; if (y > B - 40) break; m.Box(Left - 7, y, -82, 5, 22, 118, 0x8d9296 | Metal, 1.5f); for (int k = 0; k < 7; k++) m.Box(Left - 10, y, -128 + k * 14, 2, 12, 6, dark, .5f); }
        foreach (var (y, sh, sw) in ((float, float, float)[])[(-236, 14, 30), (-212, 14, 30), (-188, 14, 34), (-160, 22, 30), (-128, 22, 30), (-96, 14, 34)]) { m.Box(Left - 7, y, -104, 5, sh + 6, sw + 8, 0x8d9296 | Metal, 1); m.Box(Left - 10, y, -104, 3, sh, sw, dark, .5f); }
        if (back < -200)
        {
            m.Box(cx, cy, back + 4, R - Left, h, 8, shell, 2); m.Box(Left + 3, cy, (back - 150) / 2, 8, h, -150 - back, shell, 1);
            m.Box(Left - 3, B - 110, (back - 150) / 2, 6, 170, 92, 0x3a3d40 | Metal, 2); // the power supply's back: grille and socket
            for (int i = 0; i < 11; i++) m.Box(Left - 7, B - 178 + i * 10, (back - 150) / 2, 3, 5, 78, dark, .5f);
            m.Box(Left - 8, B - 46, -186, 6, 26, 36, dark, 2); m.Box(Left - 8, B - 46, -226, 6, 24, 18, 0x55595d, 2);
            for (int i = 0; i < 16; i++) m.Box(Left - 2, Top + 60 + i * 13, (back - 150) / 2, 4, 6, 70, dark, .5f);
        }

        // ---- on the tray: rubber-lined holes, drives, a hub with its leads
        float hole = 164; float[] holes = compact ? [-190, -20] : [-205, -30, 150]; if (R < 300) hole = 172;
        foreach (var y in holes) { m.Box(hole, y, -139, 34, 112, 5, 0x1b1d1f | Soft, 2); m.Box(hole, y, -137.5f, 20, 98, 4, 0x08090a, 1); }
        m.Box(-215, Top + 18, -139, 90, 22, 5, 0x1b1d1f | Soft, 2); m.Box(-215, Top + 18, -137.5f, 78, 11, 4, 0x08090a, 1);
        if (!sides && !compact)
        {
            foreach (var y in (float[])[-196, -30]) // two drives
            {
                m.Box(244, y, -130, 116, 158, 14, 0x53585c | Metal, 3); m.Box(244, y - 10, -122.4f, 92, 104, 1.5f, 0x212427 | Gloss, .5f); m.Box(244, y - 44, -121.4f, 64, 4, 1, 0x9aa0a4, .3f); m.Box(226, y - 32, -121.4f, 28, 3, 1, 0x6c7175, .3f);
                m.Box(244, y + 84, -130, 40, 12, 9, dark, 1); foreach (var sx in (float[])[-50, 50]) foreach (var sy in (float[])[-70, 70]) m.Knob(new(244 + sx, y + sy, -123), 3.4f, 1.5f, 0xb4b9bc | Metal);
            }
            if (!Covered) { m.Box(244, 152, -128, 104, 128, 18, 0x2a2d30 | Gloss, 4); for (int i = 0; i < 5; i++) m.Box(214, 108 + i * 22, -117, 26, 12, 8, dark, 1); m.Box(272, 152, -118, 3, 96, 2, 0x8b9094 | Metal, .5f); }
        }

        // ---- motherboard
        float bh = compact ? 402 : 474, by = -262 + bh / 2; const float bx = -88;
        m.Box(bx, by, -133, 404, bh, 5, 0x1f2426 | Gloss, 1);
        foreach (var x in (float[])[-280, -90, 104]) foreach (var y in (float[])[-252, -8, -272 + bh]) m.Knob(new(x, y, -130.5f), 4, 2.5f, 0x7f8589 | Metal);
        for (int i = 0; i < 9; i++) { m.Box(-236 + i * 4, 178 - i * 2, -130.2f, 1.2f, 60, .8f, 0x39413f, .2f); m.Box(-30 + i * 4.5f, -16, -130.2f, 1.2f, 40, .8f, 0x39413f, .2f); }
        // the cover over the sockets, and finned heatsinks around the processor
        m.Box(-264, -160, -101, 48, 196, 60, 0x33373a | Gloss, 7); m.Box(-262, -160, -70, 34, 176, 5, 0x6d7377 | Metal, 2);
        for (int i = 0; i < 8; i++) m.Box(-232, -226 + i * 18, -108, 18, 12, 44, 0x777d81 | Metal, 1.5f);
        m.Box(-126, -243, -112, 178, 26, 36, 0x3e4347 | Metal, 3); for (int i = 0; i < 14; i++) m.Box(-208 + i * 12.6f, -243, -92, 7, 26, 9, 0x7b8185 | Metal, 1);
        for (int i = 0; i < 8; i++) m.Box(-206 + i * 22, -218, -124, 15, 13, 12, 0x3c4043, 1.5f); // chokes
        for (int i = 0; i < 6; i++) m.Knob(new(-200 + i * 17, -196, -131), 5, 13, 0x8f9599 | Metal); for (int i = 0; i < 5; i++) m.Knob(new(-264 + i * 14, compact ? 126 : 168, -131), 5, 13, 0xb39a5c | Metal);
        m.Box(-100, -130, -126, 92, 92, 10, 0x5d6266 | Metal, 2);
        // slots, covers for the small drives, the chipset
        void Slot(float y, float w) { m.Box(-240 + w / 2, y, -125, w, 11, 13, 0x3a3e41 | Gloss, 1.5f); m.Box(-240 + w / 2, y, -118, w - 8, 3, 2, 0x0d0e0f, .3f); }
        Slot(72, 232); Slot(142, 60); if (!compact) Slot(196, 232);
        void Cover(float x, float y, float w, float t) { m.Box(x, y, -122, w, t, 15, 0x4b5054 | Metal, 3); m.Box(x - w / 2 + 14, y, -114, 2, t - 12, 1, 0x1f2224, .3f); m.Knob(new(x + w / 2 - 10, y, -114.6f), 4, 2, 0xb4b9bc | Metal); for (int i = 0; i < 3; i++) m.Box(x + w / 2 - 40 - i * 9, y, -114, 2.5f, t - 10, 1.2f, 0x212426, .3f); }
        Cover(-120, 14, 226, 34); if (!compact) Cover(-110, 168, 170, 30);
        float cs = compact ? 118 : 172; m.Box(56, cs, -119, 92, 78, 20, 0x3f4448 | Metal, 5); m.Box(56, cs, -108, 78, 64, 4, 0x575d61 | Metal, 3); for (int i = 0; i < 4; i++) m.Box(36 + i * 13, cs, -105.5f, 3, 46, 1.4f, 0x202325, .4f);
        for (int i = 0; i < 4; i++) m.Box(105, 10 + i * 17, -124, 18, 12, 14, dark, 1); for (int i = 0; i < 6; i++) m.Box(-262 + i * 40, -272 + bh, -125, 24, 9, 12, dark, 1); // plugs along the edges
        m.Knob(new(-6, compact ? 128 : 206, -131), 8, 5, 0x7f8589 | Metal);

        for (int i = 0; i < 4; i++) { m.Box(12 + i * 23, -130, -126, 9, 186, 12, 0x2c3033 | Gloss, 1); foreach (var y in (float[])[-226, -34]) m.Box(12 + i * 23, y, -120, 10, 9, 20, 0x54595c, 2); }
        Memory(m);

        m.Part = 0; Cooler(m); m.Part = 5; if (!Layout.NoCard) Card(m, hole); m.Part = 0;

        // ---- sleeved cables, from the holes in the tray
        int a1 = 0x2f3337 | Soft, a2 = (white ? 0xe4e6e7 : 0x7d8387) | Soft;
        m.Box(106, -128, -120, 18, 98, 22, 0x17181a | Gloss, 2);
        for (int row = 0; row < 2; row++) for (int i = 0; i < 12; i++) { float y = -170.5f + i * 7.7f; m.Tube(new(108 + row * 7, y, -112), new(112 + row * 8, y, -52 - row * 12), new(hole - 8 + row * 9, holes[0] - 26 + i * 4.8f, -40 - row * 14), new(hole - 4 + row * 8, holes[0] - 26 + i * 4.8f, -140), 3.3f, i % 4 == 1 ? a2 : a1, 14, 6); }
        for (int i = 0; i < 2; i++) m.Box(131 + i * 12, -158 + i * -12, -66 + i * -5, 5, 92, 22, 0x17181a, 2); // combs
        m.Box(-215, -262, -119, 58, 18, 20, 0x17181a | Gloss, 2);
        for (int i = 0; i < 8; i++) m.Tube(new(-239 + i * 7, -266, -112), new(-239 + i * 7, -272, -66), new(-242 + i * 8, Top + 16, -74), new(-242 + i * 8, Top + 18, -140), 3.3f, i % 4 == 1 ? a2 : a1, 12, 6);
        foreach (var f in Fans.Where(s => s.Place is PcPlace.Front && !Layout.RadiatorSpots().Contains(s.Id))) m.Tube(f.At + new Vector3(-14, f.Size * .42f, -90), f.At + new Vector3(-20, f.Size * .5f, -118), new(296, f.At.Y + f.Size * .4f, -134), new(288, Math.Min(f.At.Y + 70, B - 20), -139), 2.4f, dark | Soft, 10, 5);

        if (Covered)
        {
            m.Box(-57, 275, 0, 546, 110, 278, shell, 4); m.Box(-57, 219, 0, 546, 3, 279, trim, 1);
            m.Box(-168, 275, 138.5f, 250, 80, 3, dark, 2); for (int i = 0; i < 24; i++) m.Box(-286 + i * 10.4f, 275, 140, 4, 74, 2, 0x4a4f53 | Metal, .5f); // its supply, behind a grille
            for (int i = 0; i < 12; i++) m.Box(-240 + i * 26, 217, 40, 16, 2, 120, dark, .5f);
        }
        Radiator(m);
        m.EndCase();
        float wide = R - Left - 70, mid = (Left + R) / 2;
        if (_extras.Contains("board")) { m.Part = 7; m.Box(-262, -160, -66, 7, 164, 4, 0xffffff, 1.5f, true); }
        foreach (var (place, y, row) in ((string, float, int)[])[("strip1", Top + 7, 8), ("strip2", B - 6, 9)])
            if (_extras.Contains(place)) { m.Part = row; m.Box(mid, y, 126, wide, 6, 9, 0x1b1d1f | Soft, 1); m.Box(mid, y + (row == 8 ? 3.6f : -3.6f), 126, wide - 6, 3, 6, 0xffffff, 1, true); m.Box(mid, y, 131, wide - 6, 3.4f, 2, 0xffffff, .8f, true); }
        for (int i = 0; i < Desk.Length; i++) Scene.Desk.Build(m, Desk[i].Look, DeskAt[i], DeskRow + i, Keyboard == i);
        m.Part = 0; m.BeginFloor(); Floor(m); m.BeginGlass();
        m.Quad(new(Left + 3, Top + 1, 145), new(R - 3, Top + 1, 145), new(R - 3, B - 1, 145), new(Left + 3, B - 1, 145), Vector3.UnitZ, 0x9fb4bd);
        if (open || Layout.GlassFront) m.Quad(new(R + (open ? 9 : 47), Top, -130), new(R + (open ? 9 : 47), Top, 138), new(R + (open ? 9 : 47), B, 138), new(R + (open ? 9 : 47), B, -130), Vector3.UnitX, 0x9fb4bd);
        return m;
    }

    /// <summary>Memory: metal covers, lit along the top.</summary>
    void Memory(Mesh m)
    {
        const int Metal = Mesh.Metal;
        foreach (int i in Sticks(Layout.Memory))
        {
            m.Part++; float x = 12 + i * 23; m.Box(x, -130, -93, 9, 178, 56, 0x1f2325, 1); m.Box(x, -130, -88, 14, 172, 46, 0x595f63 | Metal, 2.5f);
            m.Box(x, -190, -88, 15.4f, 34, 30, 0x2c3033 | Metal, 1.5f); m.Box(x, -70, -88, 15.4f, 34, 30, 0x2c3033 | Metal, 1.5f); m.Box(x, -130, -61, 9, 172, 9, 0xffffff, 3, true);
        }
    }

    /// <summary>What it stands on: seen only by the light that falls on it.</summary>
    void Floor(Mesh m) { float y = Ground + 1, s = Alone ? 700 : 1500; m.Quad(new(Center.X - s, y, -s), new(Center.X + s, y, -s), new(Center.X + s, y, s), new(Center.X - s, y, s), -Vector3.UnitY, 0); }

    void Cooler(Mesh m)
    {
        const int Metal = Mesh.Metal;
        m.Box(-100, -130, -114, 72, 72, 16, 0x8b9195 | Metal, 3);
        if (Layout.Cooler == PcCooler.Liquid) { m.Box(-100, -130, -119, 104, 104, 8, 0x33373a | Metal, 3); m.Part = 6; m.Pump(new(-100, -130, -110), 48, 34); m.Part = 0; return; }
        if (Layout.Stock)
        {
            // a small one: fins around a core, and its own fan on top
            m.Knob(new(-100, -130, -62), 30, 44, 0x9ea4a8 | Metal);
            for (int i = 0; i < 36; i++) { var (s, c) = MathF.SinCos(i * MathF.Tau / 36); m.Tube(new(-100 + c * 26, -130 + s * 26, -84), new(-100 + c * 38, -130 + s * 38, -84), new(-100 + c * 50, -130 + s * 50, -84), new(-100 + c * 62, -130 + s * 62, -84), 2.2f, 0xa9afb3 | Metal, 3, 4); }
            return;
        }
        // one stack of fins between two fans, or two stacks with room for a third
        (float x, float w)[] stacks = Layout.DualTower ? [(-57, 46), (-127, 46)] : [(-100, 82)];
        foreach (var (x, w) in stacks)
        {
            for (int i = 0; i < 24; i++) m.Box(x, -130, -50 + i * 5.6f, w, 182, 1.7f, 0xa9afb3 | Metal, .4f);
            m.Box(x, -130, 85, w + 2, 184, 5, 0x34383b | Metal, 2.5f); m.Box(x, -130, 88.2f, w - 22, 120, 2, 0x4c5155 | Metal, 1);
            for (int i = 0; i < 6; i++)
            {
                float y = -204 + i * 29.6f, px = x + (i % 2 * 2 - 1) * w * .22f, foot = -152 + i * 8.8f;
                m.Tube(new(-100 + (x + 100) * .4f, foot, -112), new(px, foot, -100), new(px, y, -96), new(px, y, -48), 5, 0xb98a68 | Metal, 12, 8);
                m.Tube(new(px, y, -50), new(px, y, -10), new(px, y, 40), new(px, y, 92), 5, 0xb98a68 | Metal, 1, 10); m.Knob(new(px, y, 88), 5.4f, 5, 0x7d8286 | Metal);
            }
        }
        // the wires that hold the fans
        float first = stacks[0].x + stacks[0].w / 2, last = stacks[^1].x - stacks[^1].w / 2;
        foreach (var y in (float[])[-206, -54]) { m.Box((first + last) / 2, y, 60, first - last + 44, 2, 2, 0xc2c7ca | Metal, .6f); m.Box((first + last) / 2, y, -30, first - last + 44, 2, 2, 0xc2c7ca | Metal, .6f); }
    }

    /// <summary>The graphics card: backplate, fins, a shroud around its fans, its bracket, power lead and support.</summary>
    void Card(Mesh m, float hole)
    {
        const int Metal = Mesh.Metal, Gloss = Mesh.Gloss, Soft = Mesh.Soft; float a = -288, b = CardEnd, l = b - a, x = (a + b) / 2, z = -28;
        m.Box(x, 42, z, l, 5, 196, 0x43484c | Metal, 2); m.Box(b - 62, 38.8f, z, 76, 2, 120, 0x111213, .5f); for (int i = 0; i < 7; i++) m.Box(b - 92 + i * 10, 38, z, 4, 2, 116, 0x5b6165 | Metal, .5f);
        m.Box(x - 40, 38.6f, z + 60, l * .5f, 1.5f, 3, 0x9ba1a5 | Metal, .4f); foreach (var sx in (float[])[a + 14, x - 30, b - 14]) foreach (var sz in (float[])[-84, 84]) m.Box(sx, 38.8f, z + sz, 6, 2, 6, 0xb4b9bc | Metal, 1);
        m.Box(x, 48, z - 4, l - 6, 6, 184, 0x14201b | Gloss, .5f); // its board
        for (int i = 0; i < (int)(l / 6.4f); i++) m.Box(a + 8 + i * 6.4f, 70, z - 2, 1.8f, 38, 184, 0x9aa0a4 | Metal, .3f); // fins
        m.Box(x, 102, z, l, 28, 198, 0x35393c | Gloss, 7); m.Box(x, 90, z + 97, l * .94f, 5, 5, 0x74797d | Metal, 1.5f);
        // the side you see: panels over the fins with openings between, and the light
        m.Box(a + l * .2f, 71, z + 94, l * .34f, 40, 9, 0x3e4347 | Gloss, 4); m.Box(b - l * .2f, 71, z + 94, l * .34f, 40, 9, 0x3e4347 | Gloss, 4); m.Box(x, 58, z + 95, l * .3f, 13, 8, 0x5d6367 | Metal, 2);
        m.Box(x, 104, z + 100, l * .72f, 5, 4, 0xffffff, 1.5f, true);
        m.Box(a - 5, 78, z, 5, 96, 210, 0xa6acb0 | Metal, 1); for (int i = 0; i < 8; i++) m.Box(a - 9, 92, z - 76 + i * 20, 3, 36, 8, 0x0f1011, .5f);
        foreach (var f in Fans.Where(f => f.Place == PcPlace.Gpu)) m.Disc(f.At with { Y = CardY - 2.4f }, f.Size / 2 - 1, 0x111213);
        m.Box(-64, 116, -118, 160, 5, 8, 0xc7a55a | Metal, 1);
        // power, bowing out before it goes back through the tray
        float px = Math.Min(b - 100, 60); m.Box(px, 62, z + 100, 50, 14, 16, 0x141517 | Gloss, 2); bool white = Layout.Color == PcColor.White; float y0 = _bottom > 300 ? 150 : 70;
        for (int row = 0; row < 2; row++) for (int i = 0; i < 6; i++)
            m.Tube(new(px - 18 + i * 7.3f, 59 + row * 6, z + 106), new(px - 6 + i * 9, 52 + row * 6, 150 - i * 3), new(hole + 34 - i * 2, y0 - 70 + row * 5 + i * 7, 60 - i * 6), new(hole - 6 + row * 7, y0 - 22 + i * 7, -140), 3.3f, i % 4 == 1 ? (white ? 0xe4e6e7 : 0x7d8387) | Soft : 0x2f3337 | Soft, 18, 6);
        // a bracket from the tray carries the far end
        m.Box(b - 12, 160, -132, 26, 92, 6, 0x4b5054 | Metal, 2); m.Box(b - 12, 124, -52, 18, 6, 164, 0x4b5054 | Metal, 2); m.Box(b - 12, 121, 18, 26, 4, 26, 0x17181a | Soft, 1);
    }

    /// <summary>The radiator between the case's wall and its fans, with fins on the side you see and the tubes to the pump.</summary>
    void Radiator(Mesh m)
    {
        var on = Layout.RadiatorSpots().Select(id => Spots.First(s => s.Id == id)).ToList();
        if (on.Count == 0) return;
        var c = on.Aggregate(Vector3.Zero, (a, s) => a + s.At) / on.Count - on[0].Normal * 23;
        float len = (on.Count == 1 ? on[0].Size : Vector3.Distance(on[0].At, on[^1].At) + on[0].Size) + 22, across = 190;
        bool tall = on[0].Place is PcPlace.Front or PcPlace.Rear or PcPlace.Side, side = on[0].Place == PcPlace.Side;
        if (side) m.Box(c.X, c.Y, c.Z, across, len, 44, 0x34373a, 2);
        else if (tall) m.Box(c.X, c.Y, c.Z, 44, len, 232, 0x34373a, 2);
        else m.Box(c.X, c.Y, c.Z, len, 44, 232, 0x34373a, 2);
        if (!side)
            for (int i = 0; i < (int)((len - 20) / 7); i++)
            {
                float d = -len / 2 + 13 + i * 7;
                if (tall) m.Box(c.X, c.Y + d, 116.5f, 32, 3, 3, 0x70757a, .4f); else m.Box(c.X + d, c.Y, 116.5f, 3, 32, 3, 0x70757a, .4f);
            }
        // the end nearest the pump has the fittings
        Vector3 pump = new(-62, -130, -96), along = tall ? Vector3.UnitY : Vector3.UnitX, n = on[0].Normal;
        float end = Vector3.Dot(pump - c, along) < 0 ? -1 : 1; var fit = c + along * end * (len / 2 - 34) + n * 20 + (side ? Vector3.Zero : new(0, 0, -104));
        for (int i = 0; i < 2; i++)
        {
            var a = pump + new Vector3(0, i * 34 - 17, 0); var b = fit - along * end * i * 34;
            m.Tube(a, a + new Vector3(70 + i * 40, i * 20, 80), b + n * (90 + i * 24) + new Vector3(0, 0, 50), b, 8, 0x25272a);
        }
    }
}

/// <summary>Plain triangles. A colour's top byte is its material; alpha 255 = glows.</summary>
public sealed class Mesh
{
    public readonly List<Vertex> V = [];
    /// <summary>From here on it's glass: drawn last, seen through, no shadow.</summary>
    public int Glass { get; private set; } = -1;
    /// <summary>The case and its parts end here; then come its extra lights and the desk, then (from Floor on) what it stands on.</summary>
    public int Core { get; private set; } public int Floor { get; private set; }
    public void EndCase() => Core = V.Count;
    public void BeginFloor() => Floor = V.Count;
    /// <summary>What the triangles added from now on belong to.</summary>
    public int Part;
    public void BeginGlass() => Glass = V.Count;

    public const int Metal = 1 << 24, Gloss = 2 << 24, Soft = 3 << 24;
    static uint C(int rgb, bool glow = false) => glow ? At(.5f) : (uint)((rgb >> 16 & 255) | (rgb & 0xff00) | (rgb & 255) << 16) | (uint)(rgb >> 24) << 27;
    void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 n, uint col) { uint p = (uint)Part; V.Add(new() { Pos = a, Normal = n, Color = col, Part = p }); V.Add(new() { Pos = b, Normal = n, Color = col, Part = p }); V.Add(new() { Pos = c, Normal = n, Color = col, Part = p }); }
    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, uint col) { Tri(a, b, c, n, col); Tri(a, c, d, n, col); }
    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, int rgb) => Quad(a, b, c, d, n, C(rgb));
    void Smooth(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, uint col)
    {
        uint p = (uint)Part;
        V.Add(new() { Pos = a, Normal = na, Color = col, Part = p }); V.Add(new() { Pos = b, Normal = nb, Color = col, Part = p }); V.Add(new() { Pos = c, Normal = nc, Color = col, Part = p });
        V.Add(new() { Pos = a, Normal = na, Color = col, Part = p }); V.Add(new() { Pos = c, Normal = nc, Color = col, Part = p }); V.Add(new() { Pos = d, Normal = nd, Color = col, Part = p });
    }

    // Where along its row of light colours a glowing point is: in its green.
    static uint At(float u) => 0xff0000ffu | (uint)Math.Clamp(u * 255, 0, 255) << 8;
    /// <summary>The glowing triangles from here on take only a part of their row: a second ring, a wheel.</summary>
    public void Between(int from, float u0, float u1) { var v = CollectionsMarshal.AsSpan(V)[from..]; for (int i = 0; i < v.Length; i++) if (v[i].Color >> 24 == 255) v[i].Color = At(float.Lerp(u0, u1, (v[i].Color >> 8 & 255) / 255f)); }
    /// <summary>The glowing triangles from here on show their colours once around: a ring facing the glass, or lying flat.</summary>
    public void Round(int from, Vector3 middle, bool flat = false)
    {
        var v = CollectionsMarshal.AsSpan(V); Span<float> u = stackalloc float[3];
        for (int i = from; i + 2 < v.Length; i += 3)
        {
            if (v[i].Color >> 24 != 255) continue;
            for (int k = 0; k < 3; k++) { var d = v[i + k].Pos - middle; u[k] = (MathF.Atan2(flat ? d.Z : d.Y, d.X) / MathF.Tau + 1) % 1; if (u[k] > .9999f) u[k] = 0; }
            float most = Math.Max(u[0], Math.Max(u[1], u[2])); for (int k = 0; k < 3; k++) v[i + k].Color = At(most - u[k] > .5f ? u[k] + 1 : u[k]); // across the seam
        }
    }
    /// <summary>Moves what was added from here on.</summary>
    public void Turn(int from, Matrix4x4 by) { var v = CollectionsMarshal.AsSpan(V)[from..]; for (int i = 0; i < v.Length; i++) { v[i].Pos = Vector3.Transform(v[i].Pos, by); v[i].Normal = Vector3.Normalize(Vector3.TransformNormal(v[i].Normal, by)); } }

    /// <summary>A rounded body on the floor along z (t 0 at the back to 1 in front): how wide and high it is there, its colour by t and by how far around from the right to the left (0 to 1).</summary>
    public void Loft(float length, float width, float height, Func<float, float> w, Func<float, float> h, Func<float, float, int> color, int along = 30, int around = 32, bool glow = false)
    {
        Vector3 P(float t, float a)
        {
            t = Math.Clamp(t, 0, 1); float round = MathF.Pow(1 - MathF.Pow(MathF.Abs(t * 2 - 1), 5), .4f), c = MathF.Cos(a * MathF.PI), s = MathF.Sin(a * MathF.PI);
            return new(MathF.CopySign(MathF.Pow(MathF.Abs(c), .75f), c) * width / 2 * w(t) * float.Lerp(.55f, 1, round), -MathF.Pow(Math.Max(0, s), .62f) * height * h(t) * round, (t - .5f) * length);
        }
        Vector3 N(float t, float a) { t = Math.Clamp(t, .02f, .98f); a = Math.Clamp(a, .02f, .98f); var n = Vector3.Cross(P(t + .01f, a) - P(t - .01f, a), P(t, a + .01f) - P(t, a - .01f)); return Vector3.Normalize(n.Y > 0 && a is > .1f and < .9f ? -n : n); }
        for (int i = 0; i < along; i++) for (int j = 0; j < around; j++)
        {
            float t0 = i / (float)along, t1 = (i + 1f) / along, a0 = j / (float)around, a1 = (j + 1f) / around;
            Smooth(P(t0, a0), P(t1, a0), P(t1, a1), P(t0, a1), N(t0, a0), N(t1, a0), N(t1, a1), N(t0, a1), C(color((t0 + t1) / 2, (a0 + a1) / 2), glow));
        }
    }

    /// <summary>Any smooth surface over u and v, 0 to 1 each: a cushion, a strap, an earbud.</summary>
    public void Surface(Func<float, float, Vector3> p, int nu, int nv, int rgb, bool glow = false, Func<float, float, int>? color = null)
    {
        Vector3 N(float u, float v)
        {
            const float e = .004f; u = Math.Clamp(u, .012f, .988f); v = Math.Clamp(v, .012f, .988f);
            var n = Vector3.Cross(p(u + e, v) - p(u - e, v), p(u, v + e) - p(u, v - e)); return n.LengthSquared() < 1e-12f ? Vector3.UnitZ : Vector3.Normalize(n);
        }
        var at = new Vector3[(nu + 1) * (nv + 1)]; var nor = new Vector3[at.Length];
        for (int i = 0; i <= nu; i++) for (int j = 0; j <= nv; j++) { at[i * (nv + 1) + j] = p(i / (float)nu, j / (float)nv); nor[i * (nv + 1) + j] = N(i / (float)nu, j / (float)nv); }
        for (int i = 0; i < nu; i++) for (int j = 0; j < nv; j++)
        {
            int a = i * (nv + 1) + j, b = a + nv + 1;
            Smooth(at[a], at[b], at[b + 1], at[a + 1], nor[a], nor[b], nor[b + 1], nor[a + 1], C(color?.Invoke((i + .5f) / nu, (j + .5f) / nv) ?? rgb, glow));
        }
    }

    /// <summary>A strap along a path, side to side and thick across it, rounded at its edges and ends.</summary>
    public void Band(Func<float, Vector3> path, Vector3 side, float wide, float thick, int rgb, int n = 40, Func<float, float>? shape = null, bool glow = false)
    {
        static float P(float x) => MathF.CopySign(MathF.Pow(MathF.Abs(x), .55f), x);
        Surface((u, v) =>
        {
            var t = Vector3.Normalize(path(Math.Min(1, u + .004f)) - path(Math.Max(0, u - .004f))); var s = Vector3.Normalize(side - t * Vector3.Dot(side, t)); var up = Vector3.Cross(t, s);
            float a = v * MathF.Tau, end = MathF.Pow(Math.Clamp(Math.Min(u, 1 - u) / .025f, 0, 1), .4f), k = (shape?.Invoke(u) ?? 1) * wide / 2;
            return path(u) + s * (P(MathF.Cos(a)) * k * (.75f + .25f * end)) + up * (P(MathF.Sin(a)) * thick / 2 * end);
        }, n, 20, rgb, glow);
    }

    public static Vector2[] Oval(float a, float b, int n = 44, float square = 1) => [.. Enumerable.Range(0, n).Select(i => MathF.SinCos(i * MathF.Tau / n)).Select(q => new Vector2(MathF.CopySign(MathF.Pow(MathF.Abs(q.Cos), square), q.Cos) * a, MathF.CopySign(MathF.Pow(MathF.Abs(q.Sin), square), q.Sin) * b))];
    public static Vector2[] Rounded(float w, float d, float r, int n = 5)
    {
        r = Math.Min(r, Math.Min(w, d) / 2 - .01f);
        return [.. Enumerable.Range(0, 4).SelectMany(k => Enumerable.Range(0, n + 1).Select(i => { var (s, c) = MathF.SinCos((k + i / (float)n) * MathF.PI / 2); return new Vector2((k is 0 or 3 ? 1 : -1) * (w / 2 - r) + c * r, (k < 2 ? 1 : -1) * (d / 2 - r) + s * r); }))];
    }

    /// <summary>An outline built up along z: for each step how far it's drawn in, and its height. Closed at the top, and at the bottom if asked.</summary>
    /// <param name="hollow">How much the top looks dished, 0 to 1.</param>
    public void Form(Vector2[] outline, (float In, float Z)[] steps, int rgb, bool glow = false, bool bottom = false, float hollow = 0, bool top = true)
    {
        int n = outline.Length, k = steps.Length; var col = C(rgb, glow); var side = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 E(int a) { var d = outline[(a + 1) % n] - outline[(a + n) % n]; return d.LengthSquared() < 1e-9f ? default : Vector2.Normalize(new(d.Y, -d.X)); }
            var s = E((i + n - 1) % n) + E(i); side[i] = s.LengthSquared() < 1e-6f ? Vector2.Normalize(outline[i]) : Vector2.Normalize(s);
        }
        var slope = new Vector2[k - 1]; for (int s = 0; s + 1 < k; s++) slope[s] = Vector2.Normalize(new Vector2(steps[s + 1].Z - steps[s].Z, steps[s + 1].In - steps[s].In) + new Vector2(1e-6f, 0));
        Vector2 Soft(int s, int at) { int o = at == s ? s - 1 : s + 1; return o < 0 || o >= k - 1 || Vector2.Dot(slope[s], slope[o]) < .7f ? slope[s] : Vector2.Normalize(slope[s] + slope[o]); }
        Vector3 P(int i, int s) => new(outline[i] - side[i] * steps[s].In, steps[s].Z); Vector3 Q(int i, Vector2 q) => new(side[i] * q.X, q.Y);
        for (int s = 0; s + 1 < k; s++) { Vector2 lo = Soft(s, s), hi = Soft(s, s + 1); for (int i = 0; i < n; i++) { int j = (i + 1) % n; Smooth(P(i, s), P(j, s), P(j, s + 1), P(i, s + 1), Q(i, lo), Q(j, lo), Q(j, hi), Q(i, hi), col); } }
        var mid = outline.Aggregate(Vector2.Zero, (a, b) => a + b) / n; uint part = (uint)Part;
        void Cap(int s, float z)
        {
            var c = new Vector3(mid, steps[s].Z); Vector3 up = new(0, 0, z); Vector3 Lean(int i) => Vector3.Normalize(up - new Vector3(side[i].X, 0, 0) * hollow);
            for (int i = 0; i < n; i++) { int j = (i + 1) % n; V.Add(new() { Pos = c, Normal = up, Color = col, Part = part }); V.Add(new() { Pos = P(i, s), Normal = Lean(i), Color = col, Part = part }); V.Add(new() { Pos = P(j, s), Normal = Lean(j), Color = col, Part = part }); }
        }
        if (top) Cap(k - 1, 1); if (bottom) Cap(0, -1);
    }
    /// <summary>What was built up along z since then stands on p instead, its y towards you.</summary>
    public void Stand(int from, Vector3 p) => Turn(from, Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(p));

    // ---- a keyboard's own: its light comes from one place in its row, and dims away; what's printed; its screen
    /// <summary>Light coming out from under a key: bright at the cap, gone at the neighbour's.</summary>
    public void Spill(float w, float d, float out_, float z, int column)
    {
        uint L(float dim) => 0xff0000ffu | (uint)MathF.Round(column / 31f * 255) << 8 | (uint)(dim * 255) << 16; uint near = L(.25f), far = L(.93f), p = (uint)Part; w /= 2; d /= 2;
        Vector3 I(int k) => new(k is 0 or 3 ? -w + 1 : w - 1, k < 2 ? -d + 1 : d - 1, z); Vector3 O(int k) => new(k is 0 or 3 ? -w - out_ : w + out_, k < 2 ? -d - out_ : d + out_, z);
        for (int k = 0; k < 4; k++) { int j = (k + 1) % 4; foreach (var (at, c) in ((Vector3, uint)[])[(I(k), near), (O(k), far), (O(j), far), (I(k), near), (O(j), far), (I(j), near)]) V.Add(new() { Pos = at, Normal = Vector3.UnitZ, Color = c, Part = p }); }
    }
    /// <summary>What's printed on a key, lit from below; lies flat at z, its top towards -y.</summary>
    public void Legend(string text, float size, float z, int column)
    {
        var (u, v) = Legends.Cell(text); size /= 2; uint C(int x, int y) => 160u << 24 | (uint)MathF.Round(column / 31f * 255) << 16 | (uint)(v + y * Legends.Step) << 8 | (uint)(u + x * Legends.Step);
        foreach (var (x, y) in ((int, int)[])[(0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1)]) V.Add(new() { Pos = new((x * 2 - 1) * size, (y * 2 - 1) * size, z), Normal = Vector3.UnitZ, Color = C(x, y), Part = (uint)Part });
    }
    /// <summary>A small screen, 128 by 40 dots, that shows <see cref="Renderer.Screen"/>.</summary>
    public void Display(float w, float h, float z)
    {
        foreach (var (x, y) in ((int, int)[])[(0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1)]) V.Add(new() { Pos = new((x - .5f) * w, (y - .5f) * h, z), Normal = Vector3.UnitZ, Color = 200u << 24 | (uint)(y * 255) << 8 | (uint)(x * 255), Part = (uint)Part });
    }

    /// <summary>The upper half of a ball.</summary>
    public void Dome(Vector3 p, float r, int rgb, bool glow = false)
    {
        const int N = 32, K = 10; var col = C(rgb, glow);
        Vector3 D(int i, int k) { float a = i * MathF.Tau / N, b = k * MathF.PI / 2 / K; return new(MathF.Cos(a) * MathF.Cos(b), -MathF.Sin(b), MathF.Sin(a) * MathF.Cos(b)); }
        for (int i = 0; i < N; i++) for (int k = 0; k < K; k++) { Vector3 a = D(i, k), b = D(i + 1, k), c = D(i + 1, k + 1), d = D(i, k + 1); Smooth(p + a * r, p + b * r, p + c * r, p + d * r, a, b, c, d, col); }
    }

    /// <summary>A box with chamfered edges, so edges catch the light.</summary>
    public void Box(float x, float y, float z, float w, float h, float d, int rgb, float bevel = 1.5f, bool glow = false)
    {
        var c = new Vector3(x, y, z); var half = new Vector3(w, h, d) / 2; var col = C(rgb, glow); int from = V.Count;
        bevel = Math.Min(bevel, Math.Min(half.X, Math.Min(half.Y, half.Z)) * .8f);
        Vector3 Corner(int axis, Vector3 s) { var e = half - new Vector3(bevel); e[axis] = half[axis]; return c + e * s; }
        for (int a = 0; a < 3; a++)
        {
            int b = (a + 1) % 3, q = (a + 2) % 3;
            foreach (var sa in (float[])[-1, 1])
            {
                Vector3 S(float sb, float sq) { var s = Vector3.One; s[a] = sa; s[b] = sb; s[q] = sq; return s; }
                var n = Vector3.Zero; n[a] = sa;
                Quad(Corner(a, S(-1, -1)), Corner(a, S(1, -1)), Corner(a, S(1, 1)), Corner(a, S(-1, 1)), n, col);
                foreach (var sb in (float[])[-1, 1])
                {
                    var m = Vector3.Zero; m[a] = sa; m[b] = sb; // the edge between faces a and b
                    Quad(Corner(a, S(sb, -1)), Corner(a, S(sb, 1)), Corner(b, S(sb, 1)), Corner(b, S(sb, -1)), Vector3.Normalize(m), col);
                    if (a == 0) foreach (var sq in (float[])[-1, 1]) { var s = S(sb, sq); Tri(Corner(0, s), Corner(1, s), Corner(2, s), Vector3.Normalize(s), col); }
                }
            }
        }
        if (!glow) return;
        int o = half.X >= half.Y && half.X >= half.Z ? 0 : half.Y >= half.Z ? 1 : 2; // its colours run along its length
        foreach (ref var v in CollectionsMarshal.AsSpan(V)[from..]) v.Color = At((v.Pos[o] - c[o]) / half[o] / 2 + .5f);
    }

    public void Disc(Vector3 p, float r, int rgb)
    {
        for (int i = 0; i < 40; i++)
        {
            float a = i * MathF.Tau / 40, b = (i + 1) * MathF.Tau / 40;
            Tri(p, p + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * r, p + new Vector3(MathF.Cos(b), 0, MathF.Sin(b)) * r, Vector3.UnitY, C(rgb));
        }
    }

    /// <summary>A low round cap facing the glass: a screw, a capacitor.</summary>
    public void Knob(Vector3 p, float r, float depth, int rgb, bool glow = false, int N = 14)
    {
        var z = new Vector3(0, 0, depth); var col = C(rgb, glow);
        for (int i = 0; i < N; i++)
        {
            Vector3 D(int k) => new(MathF.Cos(k * MathF.Tau / N), MathF.Sin(k * MathF.Tau / N), 0); var d0 = D(i); var d1 = D(i + 1);
            Smooth(p + d0 * r, p + d1 * r, p + d1 * r + z, p + d0 * r + z, d0, d1, d1, d0, col); Tri(p + z, p + z + d0 * r, p + z + d1 * r, Vector3.UnitZ, col);
        }
    }

    /// <summary>A pump's round cap facing the glass, with a lit ring.</summary>
    public void Pump(Vector3 p, float r, float depth)
    {
        const int N = 56; var z = new Vector3(0, 0, depth); int from = V.Count;
        for (int i = 0; i < N; i++)
        {
            Vector3 D(int k) => new(MathF.Cos(k * MathF.Tau / N), MathF.Sin(k * MathF.Tau / N), 0); var d0 = D(i); var d1 = D(i + 1);
            Smooth(p + d0 * r, p + d1 * r, p + d1 * r + z, p + d0 * r + z, d0, d1, d1, d0, C(0x3a3d41));
            Quad(p + z + d0 * r, p + z + d1 * r, p + z + d1 * (r * .88f), p + z + d0 * (r * .88f), Vector3.UnitZ, C(0x4a4e52));
            Quad(p + z + d0 * (r * .88f), p + z + d1 * (r * .88f), p + z + d1 * (r * .78f), p + z + d0 * (r * .78f), Vector3.UnitZ, C(0xffffff, true));
            Tri(p + z, p + z + d0 * (r * .78f), p + z + d1 * (r * .78f), Vector3.UnitZ, C(0x202224));
        }
        Round(from, p);
    }

    public void Tube(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float r, int rgb, int N = 28, int S = 12)
    {
        var col = C(rgb); var up = Vector3.Normalize(new Vector3(.31f, .17f, .94f));
        (Vector3 p, Vector3 u, Vector3 v) Ring(int i)
        {
            float t = i / (float)N, q = 1 - t;
            var p = a * (q * q * q) + b * (3 * q * q * t) + c * (3 * q * t * t) + d * (t * t * t);
            var dir = Vector3.Normalize((b - a) * (q * q) + (c - b) * (2 * q * t) + (d - c) * (t * t));
            var u = Vector3.Normalize(Vector3.Cross(dir, up)); return (p, u, Vector3.Cross(dir, u));
        }
        for (int i = 0; i < N; i++)
        {
            var (p, u, v) = Ring(i); var (p2, u2, v2) = Ring(i + 1);
            for (int j = 0; j < S; j++)
            {
                float t0 = j * MathF.Tau / S, t1 = (j + 1) * MathF.Tau / S;
                Vector3 n0 = u * MathF.Cos(t0) + v * MathF.Sin(t0), n1 = u * MathF.Cos(t1) + v * MathF.Sin(t1), n2 = u2 * MathF.Cos(t1) + v2 * MathF.Sin(t1), n3 = u2 * MathF.Cos(t0) + v2 * MathF.Sin(t0);
                Smooth(p + n0 * r, p + n1 * r, p2 + n2 * r, p2 + n3 * r, n0, n1, n2, n3, col);
            }
        }
    }

    /// <summary>A fan's frame for a radius of 1, its body from z 0 to .24.</summary>
    public static Mesh Frame()
    {
        const int N = 72; const float t = .24f, inner = .955f; var m = new Mesh(); Vector3 n = Vector3.UnitZ, top = n * t;
        uint face = C(0x33363a | Gloss), side = C(0x26282b), wall = C(0x1b1d1f), lit = C(0xffffff, true);
        for (int i = 0; i < N; i++)
        {
            Vector3 D(int k) => new(MathF.Cos(k * MathF.Tau / N), MathF.Sin(k * MathF.Tau / N), 0);
            float O(int k) { var d = D(k); return Math.Min(1 / Math.Max(MathF.Abs(d.X), MathF.Abs(d.Y)), 1.32f); }
            Vector3 d0 = D(i), d1 = D(i + 1), o0 = d0 * O(i), o1 = d1 * O(i + 1), i0 = d0 * inner, i1 = d1 * inner, mid = n * (t * .5f);
            m.Quad(o0 + top, o1 + top, i1 + top, i0 + top, n, face); m.Quad(o0, o1, i1, i0, -n, face);
            m.Quad(o0, o1, o1 + top, o0 + top, Vector3.Normalize(Vector3.Cross(o1 - o0, n)), side);
            m.Smooth(i0, i1, i1 + top, i0 + top, -d0, -d1, -d1, -d0, wall);
            m.Quad(mid + d0 * .89f, mid + d1 * .89f, mid + d1 * .95f, mid + d0 * .95f, n, lit); // visible from both sides
        }
        foreach (var sx in (float[])[-1, 1]) foreach (var sy in (float[])[-1, 1]) // a screw in each corner, on a soft pad
            foreach (var z in (float[])[t + .004f, -.004f])
                for (int i = 0; i < 12; i++)
                {
                    Vector3 c = new(sx * .87f, sy * .87f, z), a = new(MathF.Cos(i * MathF.Tau / 12), MathF.Sin(i * MathF.Tau / 12), 0), b = new(MathF.Cos((i + 1) * MathF.Tau / 12), MathF.Sin((i + 1) * MathF.Tau / 12), 0); var up = z > 0 ? n : -n;
                    m.Tri(c, c + a * .045f, c + b * .045f, up, C(0xb4b9bc | Metal)); m.Quad(c + a * .045f, c + b * .045f, c + b * .075f, c + a * .075f, up, C(0x111213));
                }
        for (int k = 0; k < 4; k++) // the light shows along the edges too, so a fan seen from the side is still one
        {
            float a = k * MathF.Tau / 4; Vector3 o = new(MathF.Cos(a), MathF.Sin(a), 0), s = Vector3.Cross(n, o) * .6f, e = o * 1.004f;
            m.Quad(e - s + n * .095f, e + s + n * .095f, e + s + n * .15f, e - s + n * .15f, o, lit);
        }
        m.Round(0, Vector3.Zero);
        for (int k = 0; k < 4; k++) // four thin struts hold the motor, on the intake side
        {
            var a = k * MathF.Tau / 4 + .6f; var d = new Vector3(MathF.Cos(a), MathF.Sin(a), 0); var p = Vector3.Cross(n, d) * .025f; var b = n * (t * .06f);
            m.Quad(b + d * .2f - p, b + d * inner - p, b + d * inner + p, b + d * .2f + p, -n, wall);
        }
        return m;
    }

    /// <summary>Nine swept, pitched blades and a hub; radius 1 in the XY plane, Z along the axis.</summary>
    public static Mesh Rotor()
    {
        var m = new Mesh(); const int NR = 7, NA = 4; uint blade = C(0x73787d | Gloss), hub = C(0x2f3235 | Gloss), dot = C(0x9a9992);
        static Vector3 P(int b, float s, float v)
        {
            float r = float.Lerp(.28f, .85f, s), a = b / 9f * MathF.Tau + .5f * s * (.5f + .5f * s) + .42f * v * (1 + .1f * s);
            return new(r * MathF.Cos(a), r * MathF.Sin(a), (v - .5f) * float.Lerp(.17f, .10f, s) + .03f * MathF.Sin(v * MathF.PI));
        }
        static Vector3 N(int b, float s, float v) => Vector3.Normalize(Vector3.Cross(P(b, s + .01f, v) - P(b, s - .01f, v), P(b, s, v + .01f) - P(b, s, v - .01f)));
        for (int b = 0; b < 9; b++) for (int i = 0; i < NR; i++) for (int j = 0; j < NA; j++)
        {
            float s0 = i / (float)NR, s1 = (i + 1f) / NR, v0 = j / (float)NA, v1 = (j + 1f) / NA;
            m.Smooth(P(b, s0, v0), P(b, s1, v0), P(b, s1, v1), P(b, s0, v1), N(b, s0, v0), N(b, s1, v0), N(b, s1, v1), N(b, s0, v1), blade);
        }
        for (int i = 0; i < 32; i++)
        {
            Vector3 d0 = new(MathF.Cos(i * MathF.Tau / 32), MathF.Sin(i * MathF.Tau / 32), 0), d1 = new(MathF.Cos((i + 1) * MathF.Tau / 32), MathF.Sin((i + 1) * MathF.Tau / 32), 0), z = new(0, 0, .11f);
            m.Smooth(d0 * .3f - z, d1 * .3f - z, d1 * .3f + z, d0 * .3f + z, d0, d1, d1, d0, hub);
            m.Tri(z, d0 * .3f + z, d1 * .3f + z, Vector3.UnitZ, hub); m.Tri(-z, d0 * .3f - z, d1 * .3f - z, -Vector3.UnitZ, hub);
            var c = new Vector3(0, .17f, .112f); m.Tri(c, c + d0 * .035f, c + d1 * .035f, Vector3.UnitZ, dot);
        }
        return m;
    }
}
