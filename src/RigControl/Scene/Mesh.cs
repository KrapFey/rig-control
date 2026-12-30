using System.Numerics;
using System.Runtime.InteropServices;
using RigControl.Core;

namespace RigControl.Scene;

[StructLayout(LayoutKind.Sequential)]
public struct Vertex { public Vector3 Pos, Normal; public uint Color; }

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
    /// <summary>Built when first asked for, on the view's own thread.</summary>
    public Mesh Case => field ??= Build();
    public Vector3 Center { get; }

    const float Left = -330, Top = -330;
    readonly float _right, _bottom;

    public PcModel(PcLayout layout)
    {
        Layout = layout;
        (_right, _bottom) = layout.Case == PcCase.Compact ? (250, 215) : (330, 330);
        Center = new((Left + _right) / 2, (Top + _bottom) / 2, 0);
        var radiator = layout.RadiatorSpots();
        Spots = [.. PcLayout.Spots(layout.Case, layout.Cooler).Where(s => s != "gpu1").Select(s => Place(s, radiator.Contains(s)))];
        var used = Spots.Select(s => (s, id: layout.Fans.FirstOrDefault(f => f.Value.Contains(s.Id)).Key)).Where(x => x.id is not null).ToList();
        var card = layout.Fans.FirstOrDefault(f => f.Value.Contains("gpu1")).Key ?? "";
        Spot[] own = [new("gpu1", PcPlace.Gpu, 124, new(-206, 99, -40), Vector3.UnitY, false), new("gpu1", PcPlace.Gpu, 124, new(-70, 99, -40), Vector3.UnitY, false), new("gpu1", PcPlace.Gpu, 124, new(66, 99, -40), Vector3.UnitY, false)];
        Fans = [.. used.Where(x => x.s.Place != PcPlace.Pump).Select(x => x.s), .. own];
        FanIds = [.. used.Where(x => x.s.Place != PcPlace.Pump).Select(x => x.id), card, card, card];
    }

    Spot Place(string id, bool onRadiator)
    {
        int n = id[^1] - '1'; float off = onRadiator ? 46 : 0, cx = Center.X; bool compact = Layout.Case == PcCase.Compact;
        return PcLayout.PlaceOf(id) switch
        {
            PcPlace.Front => new(id, PcPlace.Front, 200, new(_right - 4 - off, compact ? -161 + n * 206 : (n - 1) * 212, 0), -Vector3.UnitX),
            PcPlace.Top => new(id, PcPlace.Top, 186, new(compact ? cx - 95 + n * 190 : (n - 1) * 190, Top + 3 + off, 0), Vector3.UnitY),
            // a tower's go on the power supply's cover, the others' on the floor
            PcPlace.Bottom => new(id, PcPlace.Bottom, 186, Layout.Case == PcCase.Tower ? new(-210 + n * 190, 217 - off, 0) : new(compact ? cx - 95 + n * 190 : (n - 1) * 190, _bottom - 3 - off, 0), -Vector3.UnitY),
            PcPlace.Side => new(id, PcPlace.Side, 194, new(230, (n - 1) * 206, -137 + off), Vector3.UnitZ),
            PcPlace.Rear => new(id, PcPlace.Rear, 176, new(Left + off, -198, 0), Vector3.UnitX),
            PcPlace.Pump => new(id, PcPlace.Pump, 92, new(-100, -130, -84), Vector3.UnitZ),
            _ => new(id, PcPlace.Cpu, Layout.Cooler == PcCooler.Air ? 128 : 92, new(-100, -130, -52), Vector3.UnitZ),
        };
    }

    /// <summary>The middle of a place, for the camera: its own spots, or the case's middle when it has none.</summary>
    public Vector3 Middle(PcPlace place, bool radiatorOnly = false)
    {
        if (place == PcPlace.Gpu) return new(-40, 80, 0);
        if (place is PcPlace.Cpu or PcPlace.Pump) return new(-100, -130, -60);
        var at = Spots.Where(s => s.Place == place && (!radiatorOnly || Layout.RadiatorSpots().Contains(s.Id))).ToList();
        return at.Count == 0 ? Center : at.Aggregate(Vector3.Zero, (a, s) => a + s.At) / at.Count;
    }

    Mesh Build()
    {
        var m = new Mesh(); float R = _right, B = _bottom, w = R - Left, h = B - Top, cx = Center.X, cy = Center.Y;
        // shell: back wall, front side, top and floor
        m.Quad(new(Left, Top, -140), new(R, Top, -140), new(R, B, -140), new(Left, B, -140), Vector3.UnitZ, 0x303337);
        m.Quad(new(R, Top, -140), new(R, B, -140), new(R, B, 140), new(R, Top, 140), -Vector3.UnitX, 0x2a2d30);
        m.Quad(new(Left, Top, -140), new(R, Top, -140), new(R, Top, 140), new(Left, Top, 140), Vector3.UnitY, 0x2b2d30);
        m.Quad(new(Left, B + 1, -140), new(R, B + 1, -140), new(R, B + 1, 140), new(Left, B + 1, 140), -Vector3.UnitY, 0x232528);
        // aluminium frame; the showcase's front corner stays open
        foreach (var z in (float[])[142, -142])
        {
            m.Box(cx, Top - 4, z, w + 16, 8, 8, 0x9a9fa4); m.Box(cx, B + 4, z, w + 16, 8, 8, 0x8a8f94);
            m.Box(Left - 4, cy, z, 8, h, 8, 0xa2a7ac); if (z < 0 || Layout.Case != PcCase.Showcase) m.Box(R + 4, cy, z, 8, h, 8, 0x8a8f94);
        }
        foreach (var x in (float[])[Left - 4, R + 4]) foreach (var y in (float[])[Top - 4, B + 4]) m.Box(x, y, 0, 8, 8, 276, 0x8a8f94);
        // motherboard, its heatsinks, slots and traces
        m.Box(-80, -60, -136, 420, 400, 7, 0x3f484c, 1);
        m.Box(-262, -170, -112, 36, 180, 44, 0x565b5f, 3); m.Box(-150, -246, -112, 150, 30, 44, 0x565b5f, 3);
        for (int i = 0; i < 7; i++) m.Box(-262, -245 + i * 25, -89, 30, 3, 3, 0x3a3e41, .5f);
        foreach (var (x, y, bw, bh) in ((float, float, float, float)[])[(-261, 95, 14, 50), (-261, -99, 14, 62), (-65, 70.5f, 230, 9), (-65, 120.5f, 230, 9), (60, 30, 60, 60), (-200, 20, 26, 26), (95, -40, 20, 12)])
            m.Box(x, y, -129, bw, bh, 8, 0x5a6064, 1);
        foreach (var (x, y, bw, bh) in ((float, float, float, float)[])[(-225, 0, 90, 2), (-222, 14, 96, 2), (-219, 28, 102, 2), (-185, 130, 150, 2), (110, 30, 2, 80), (103, 34, 2, 88), (96, 40, 2, 96)])
            m.Box(x, y, -132, bw, bh, 1.5f, 0x5b6367, .2f);
        // CPU cooler: a block with its pump, or a fin stack
        m.Box(-100, -130, -124, 78, 78, 16, 0x6b6257);
        if (Layout.Cooler == PcCooler.Liquid) m.Pump(new(-100, -130, -116), 44, 34);
        else
        {
            for (int i = 0; i < 17; i++) m.Box(-100, -190 + i * 7.5f, -86, 126, 4, 64, 0x4f5559, .8f);
            m.Box(-165, -130, -86, 5, 126, 64, 0x34373a); m.Box(-35, -130, -86, 5, 126, 64, 0x34373a);
        }
        // memory with lit edges
        for (int i = 0; i < 4; i++) { m.Box(12 + i * 24, -130, -110, 11, 170, 44, 0x60656a, 2); m.Box(12 + i * 24, -130, -86, 9, 150, 5, 0xffffff, 2, true); }
        // graphics card: backplate, body, light strip, power plug
        m.Box(-70, 43.5f, -40, 430, 4, 170, 0x4a4e52, 1); m.Box(-70, 72, -40, 430, 52, 168, 0x7b8085, 5);
        m.Box(-70, 58, 45.5f, 400, 10, 3, 0x55595d, 1); m.Box(-80, 84, 45, 300, 4, 5, 0xffffff, 1, true); m.Box(100, 41, 10, 44, 10, 24, 0x17181a, 2);
        foreach (var x in (float[])[-206, -70, 66]) m.Disc(new(x, 98.4f, -40), 61, 0x17181a);
        // a tower hides its power supply under a cover with a vent
        if (Layout.Case == PcCase.Tower)
        {
            m.Box(-57, 275, 0, 546, 110, 278, 0x43474b, 3);
            for (int i = 0; i < 14; i++) m.Box(-290 + i * 9, 275, 139.5f, 4, 70, 2, 0x202224, .3f);
        }
        Radiator(m);
        return m;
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

/// <summary>Plain triangles. Alpha 255 = glows.</summary>
public sealed class Mesh
{
    public readonly List<Vertex> V = [];

    static uint C(int rgb, bool glow = false) => (uint)((rgb >> 16 & 255) | (rgb & 0xff00) | (rgb & 255) << 16) | (glow ? 0xff000000u : 0);
    void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 n, uint col) { V.Add(new() { Pos = a, Normal = n, Color = col }); V.Add(new() { Pos = b, Normal = n, Color = col }); V.Add(new() { Pos = c, Normal = n, Color = col }); }
    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, uint col) { Tri(a, b, c, n, col); Tri(a, c, d, n, col); }
    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, int rgb) => Quad(a, b, c, d, n, C(rgb));
    void Smooth(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, uint col)
    {
        V.Add(new() { Pos = a, Normal = na, Color = col }); V.Add(new() { Pos = b, Normal = nb, Color = col }); V.Add(new() { Pos = c, Normal = nc, Color = col });
        V.Add(new() { Pos = a, Normal = na, Color = col }); V.Add(new() { Pos = c, Normal = nc, Color = col }); V.Add(new() { Pos = d, Normal = nd, Color = col });
    }

    /// <summary>A box with chamfered edges, so edges catch the light.</summary>
    public void Box(float x, float y, float z, float w, float h, float d, int rgb, float bevel = 1.5f, bool glow = false)
    {
        var c = new Vector3(x, y, z); var half = new Vector3(w, h, d) / 2; var col = C(rgb, glow);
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
    }

    public void Disc(Vector3 p, float r, int rgb)
    {
        for (int i = 0; i < 40; i++)
        {
            float a = i * MathF.Tau / 40, b = (i + 1) * MathF.Tau / 40;
            Tri(p, p + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * r, p + new Vector3(MathF.Cos(b), 0, MathF.Sin(b)) * r, Vector3.UnitY, C(rgb));
        }
    }

    /// <summary>A pump's round cap facing the glass, with a lit ring.</summary>
    public void Pump(Vector3 p, float r, float depth)
    {
        const int N = 56; var z = new Vector3(0, 0, depth);
        for (int i = 0; i < N; i++)
        {
            Vector3 D(int k) => new(MathF.Cos(k * MathF.Tau / N), MathF.Sin(k * MathF.Tau / N), 0); var d0 = D(i); var d1 = D(i + 1);
            Smooth(p + d0 * r, p + d1 * r, p + d1 * r + z, p + d0 * r + z, d0, d1, d1, d0, C(0x3a3d41));
            Quad(p + z + d0 * r, p + z + d1 * r, p + z + d1 * (r * .88f), p + z + d0 * (r * .88f), Vector3.UnitZ, C(0x4a4e52));
            Quad(p + z + d0 * (r * .88f), p + z + d1 * (r * .88f), p + z + d1 * (r * .78f), p + z + d0 * (r * .78f), Vector3.UnitZ, C(0xffffff, true));
            Tri(p + z, p + z + d0 * (r * .78f), p + z + d1 * (r * .78f), Vector3.UnitZ, C(0x202224));
        }
    }

    public void Tube(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float r, int rgb)
    {
        const int N = 28, S = 12; var col = C(rgb); var up = Vector3.Normalize(new Vector3(.31f, .17f, .94f));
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
        uint face = C(0x33363a), side = C(0x26282b), wall = C(0x1b1d1f), lit = C(0xffffff, true);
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
        var m = new Mesh(); const int NR = 7, NA = 4; uint blade = C(0x73787d), hub = C(0x2f3235), dot = C(0x9a9992);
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
