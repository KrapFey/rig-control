using System.Numerics;
using RigControl.Core;

namespace RigControl.Scene;

/// <summary>The shapes of the devices that aren't keyboards or headphones: simple ones of their kind, not replicas.</summary>
static class Gear
{
    const int Metal = Mesh.Metal, Gloss = Mesh.Gloss, Soft = Mesh.Soft;
    const int Body = 0x2e3134 | Gloss, Trim = 0x565c60 | Metal, Rubber = 0x1c1d1f | Soft, Dark = 0x0e0f10;

    static float Pow(float x, float e) => MathF.CopySign(MathF.Pow(MathF.Abs(x), e), x);
    static float Step(float a, float b, float x) { x = Math.Clamp((x - a) / (b - a), 0, 1); return x * x * (3 - 2 * x); }
    static float Hill(float x, float at, float wide) => MathF.Exp(-(x - at) * (x - at) / (wide * wide));
    /// <summary>Round things built up along z, standing on y 0 or higher.</summary>
    static void Turned(Mesh m, float y, float r, (float In, float Z)[] steps, int rgb, bool bottom = false, int n = 56) { int g = m.V.Count; m.Form(Mesh.Oval(r, r, n), steps, rgb, bottom: bottom); m.Stand(g, new(0, y, 0)); }
    /// <summary>A ring of light around something standing, its colours from u0 to u1 once around.</summary>
    static void Ring(Mesh m, Vector3 at, float r, float h, float u0 = 0, float u1 = 1)
    {
        int g = m.V.Count; m.Surface((u, v) => { var (s, c) = MathF.SinCos(u * MathF.Tau); return at + new Vector3(c * r, -v * h, s * r); }, 64, 1, 0xffffff, true); m.Round(g, at, flat: true); m.Between(g, u0, u1);
    }

    // ---- mouse: one body, and shells on it with gaps between, for the buttons, the palm and the thumb
    static Vector3 Shape(float t, float a, float up)
    {
        float x = t * 2 - 1, round = MathF.Pow(Math.Max(0, 1 - MathF.Pow(MathF.Abs(x), t < .5f ? 5.5f : 3.8f)), t < .5f ? .36f : .5f); // blunt in front, rounder at the palm
        float wide = (34.5f - 3.4f * Hill(t, .42f, .2f) + 2.2f * Hill(t, .78f, .2f) + 1.2f * Hill(t, .06f, .14f)) * round + up * round, high = (24 + 22 * MathF.Pow(MathF.Sin(Math.Clamp(t * .8f + .13f, 0, 1) * MathF.PI), 1.15f)) * MathF.Pow(round, .75f) + up * round;
        var (s, c) = MathF.SinCos(a * MathF.PI); float full = Step(.55f, 1, t), side = Pow(c, .72f + .28f * full), top = Pow(Math.Max(0, s), .74f + .26f * full); // round all the way at the back
        float waist = 1 - .1f * MathF.Pow(1 - top, 2); // it draws in towards the desk
        return new(side * wide * waist + 1.2f * top, -2 - top * high, (t - .5f) * (146 + up));
    }
    static void Shell(Mesh m, float t0, float t1, float a0, float a1, float up, int rgb, int nt = 24, int na = 18) => m.Surface((u, v) =>
    {
        if (t1 > .95f) u = 1 - (1 - u) * (1 - u); // finer towards the end, which is round
        float edge = MathF.Pow(Math.Clamp(Math.Min(Math.Min(u, 1 - u) * (t1 - t0) * 146, Math.Min(v, 1 - v) * (a1 - a0) * 105) / 2.2f, 0, 1), .5f);
        return Shape(float.Lerp(t0, t1, u), float.Lerp(a0, a1, v), up * edge - .6f * (1 - edge));
    }, nt, na, rgb);

    public static void Mouse(Mesh m)
    {
        m.Surface((u, v) => Shape(.5f - .5f * MathF.Cos(u * MathF.PI), v, 0), 64, 40, 0, color: (u, a) => u > .83f ? a is > .16f and < .84f ? 0x2a2d30 | Gloss : Rubber : Dark | Soft); m.Box(0, -1.4f, -2, 40, 2, 96, Rubber, .8f);
        Shell(m, .012f, .47f, .17f, .468f, 1.7f, 0x2c2f32 | Gloss); Shell(m, .012f, .47f, .532f, .83f, 1.7f, 0x2c2f32 | Gloss); // the buttons
        Shell(m, .485f, .998f, .17f, .83f, 1.7f, 0x2a2d30 | Gloss, 30, 30); Shell(m, .03f, .992f, .0f, .158f, 1.2f, Rubber, 40, 8); Shell(m, .03f, .992f, .842f, 1, 1.2f, Rubber, 40, 8);
        Shell(m, .3f, .455f, .775f, .86f, 3.2f, 0x43484c | Gloss, 14, 8); Shell(m, .468f, .635f, .775f, .86f, 3.2f, 0x43484c | Gloss, 14, 8); // two for the thumb
        int g = m.V.Count; // the wheel, with light in its rims
        m.Form([.. Enumerable.Range(0, 72).Select(i => MathF.SinCos(i * MathF.Tau / 72) is var (s, c) ? new Vector2(c, s) * (i % 2 == 0 ? 13 : 12.2f) : default)], [(1.4f, -4.4f), (0, -3.4f), (0, 3.4f), (1.4f, 4.4f)], Rubber, bottom: true);
        foreach (int k in (int[])[-1, 1]) { int r = m.V.Count; m.Surface((u, v) => { var (s, c) = MathF.SinCos(u * MathF.Tau); return new(c * 12.5f, s * 12.5f, k * (3.6f + v * 1.4f)); }, 40, 1, 0xffffff, true); m.Between(r, 0, 0); }
        var at = Shape(.235f, .5f, 0); m.Turn(g, Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(at + new Vector3(0, 6.5f, 0)));
        foreach (float t in (float[])[.375f, .44f]) { var p = Shape(t, .5f, 0); m.Box(p.X, p.Y - .8f, p.Z, 5.4f, 3, 7, 0x6d7377 | Metal, 1.2f); }
        g = m.V.Count; m.Surface((u, v) => { var (s, c) = MathF.SinCos(u * MathF.Tau); float r = .84f + .16f * v; return Shape(.775f + s * .062f * r, .5f + c * .078f * r, 2.05f); }, 48, 2, 0xffffff, true); m.Between(g, 1, 1); // and light on its back
        m.Tube(new(0, -9, -70), new(0, -9, -92), new(6, -3, -96), new(14, -3, -140), 2.2f, 0x17181a | Soft); m.Box(0, -9, -73, 7, 6, 10, Rubber, 2);
    }

    public static void Mat(Mesh m, Vector3 s)
    {
        int g = m.V.Count; m.Form(Mesh.Rounded(s.X, s.Z, 13, 8), [(.6f, 0), (0, .6f), (0, 2.4f), (1.4f, 3.2f)], 0xffffff, true); m.Stand(g, default); m.Round(g, Vector3.Zero, flat: true);
        g = m.V.Count; m.Form(Mesh.Rounded(s.X - 5, s.Z - 5, 11, 8), [(0, 1), (0, 3.6f), (.8f, 4.4f), (2.2f, 4.4f), (2.8f, 3.9f)], 0x232528 | Soft); m.Stand(g, default); // the cloth and its stitched edge
        m.Box(-s.X * .32f, -4, -s.Z / 2 + 4, 46, 6, 13, Body, 2.5f); m.Tube(new(-s.X * .32f, -4, -s.Z / 2), new(-s.X * .32f, -4, -s.Z / 2 - 16), new(-s.X * .32f - 8, -2, -s.Z / 2 - 20), new(-s.X * .32f - 20, -2, -s.Z / 2 - 50), 2, 0x17181a | Soft);
    }

    public static void Mic(Mesh m)
    {
        Turned(m, 0, 46, [(1, 0), (0, 1.2f), (0, 7), (1.4f, 9.4f), (5, 10.8f), (30, 13), (36, 16)], 0x232628 | Gloss, true); Turned(m, -14, 8, [(0, 0), (0, 16)], Trim); Turned(m, -28, 27, [(17, 0), (8, 2), (2.6f, 7), (.6f, 12), (0, 18), (0, 44)], 0x2b2e31 | Gloss, true);
        Ring(m, new(0, -72, 0), 27.2f, 6, 0, .55f); // its lights: one around the middle, one under the top
        const int cells = 96; // the grille: a fine mesh over the capsule
        m.Surface((u, v) => { var (s, c) = MathF.SinCos(u * MathF.Tau); return new(c * 26.6f, -78 - v * 84, s * 26.6f); }, cells, 42, 0, color: (u, v) => ((int)(u * cells) + (int)(v * 42)) % 2 == 0 ? 0x0c0d0e : 0x5c6266 | Metal);
        foreach (float y in (float[])[-78, -161]) Turned(m, y, 27.4f, [(0, 0), (0, 3), (.8f, 3.6f)], 0x2b2e31 | Gloss);
        Ring(m, new(0, -164.6f, 0), 27.2f, 5, .6f, 1);
        Turned(m, -169.6f, 27.4f, [(0, 0), (0, 13), (1.2f, 20), (4.4f, 26.5f), (9, 30.5f), (14, 32.2f), (17, 32.4f)], 0x2b2e31 | Gloss); Turned(m, -202, 10.4f, [(0, -.6f), (0, .5f), (1, 1)], 0x45494d | Soft); // tap to mute
        int g = m.V.Count; m.Form([.. Enumerable.Range(0, 48).Select(i => MathF.SinCos(i * MathF.Tau / 48) is var (s, c) ? new Vector2(c, s) * (i % 2 == 0 ? 10 : 9.4f) : default)], [(0, 0), (0, 8), (1.2f, 9.2f)], Trim, hollow: .2f); m.Turn(g, Matrix4x4.CreateTranslation(0, -53, 25.5f));
        m.Box(0, -60.5f, 34.9f, 1.4f, 3.4f, .8f, 0xe8eaeb, .3f); m.Tube(new(0, -36, -24), new(0, -34, -52), new(4, -4, -50), new(14, -3, -100), 2.4f, 0x17181a | Soft);
    }

    // ---- gamepad: slices along x, thick in the middle, reaching towards you at the grips
    static (float Back, float Front, float Mid, float Half) Slice(float x)
    {
        float q = Math.Clamp(MathF.Abs(x) / 96, 0, 1), end = MathF.Sqrt(MathF.Max(0, 1 - MathF.Pow(q, 7)));
        float back = -40 + 34 * MathF.Pow(q, 5), front = 30 + 42 * Step(.34f, .74f, q) - 4 * q, mid = (back + front) / 2; return (mid + (back - mid) * end, mid + (front - mid) * end, -26 + 3 * Step(.4f, 1, q), (17.5f - 2.5f * q) * (.15f + .85f * end) * (end > 0 ? 1 : 0));
    }
    static Vector3 Pad(float x, float v)
    {
        var (back, front, mid, half) = Slice(x); var (s, c) = MathF.SinCos(v * MathF.Tau); float z = (back + front) / 2 + Pow(c, .8f) * (front - back) / 2, droop = 13 * Step(14, 74, z) * Step(.4f, .7f, MathF.Abs(x) / 96); // the grips slope down
        return new(x, mid - Pow(s, .62f) * half * (1 - .22f * Step(20, 72, z)) + droop, z);
    }
    /// <summary>How high the top is there.</summary>
    static Vector3 OnPad(float x, float z) { var (back, front, _, _) = Slice(x); float c = Math.Clamp((z - (back + front) / 2) / ((front - back) / 2), -1, 1); return Pad(x, MathF.Acos(MathF.CopySign(MathF.Pow(MathF.Abs(c), 1 / .8f), c)) / MathF.Tau); }

    public static void Gamepad(Mesh m)
    {
        m.Surface((u, v) => Pad(-MathF.Cos(u * MathF.PI) * 95.9f, v), 72, 44, 0, color: (u, v) => v is > .5f and < 1 ? 0x202224 | Soft : Body);
        foreach (int k in (int[])[-1, 1])
        {
            if (k < 0) Stick(-56, -10); else Stick(28, 13);
            int g = m.V.Count; // a trigger behind each shoulder button
            m.Surface((u, v) => { var (s, c) = MathF.SinCos(v * MathF.Tau); float e = MathF.Pow(Math.Clamp(Math.Min(u, 1 - u) / .16f, 0, 1), .5f); return new((44 + u * 34) , -21 + c * 10 * e + 3, -34 + u * u * 9 + s * 10 * e - 4); }, 20, 20, 0x3a3e42 | Gloss);
            m.Surface((u, v) => { var (s, c) = MathF.SinCos(v * MathF.Tau); float e = MathF.Pow(Math.Clamp(Math.Min(u, 1 - u) / .1f, 0, 1), .5f); return new((38 + u * 44), -36 + u * u * 3 + c * 4.5f * e, -37 + u * u * u * 14 + Pow(s, .8f) * 7 * e); }, 24, 18, 0x43484c | Gloss);
            if (k < 0) m.Turn(g, Matrix4x4.CreateScale(-1, 1, 1));
        }
        void Stick(float x, float z)
        {
            var p = OnPad(x, z); int g = m.V.Count; m.Form(Mesh.Oval(16.5f, 16.5f, 48), [(0, -3), (0, .8f), (1.4f, 1.6f), (3, .8f), (5, -.4f)], 0x3a3e42 | Gloss); m.Form(Mesh.Oval(6, 6, 24), [(0, -1), (1.5f, 9)], Dark); m.Form(Mesh.Oval(13, 13, 48), [(2, 8.4f), (0, 9.6f), (0, 11.8f), (1.2f, 13), (3, 13), (6, 11.8f)], Rubber, bottom: true); m.Stand(g, p with { Y = p.Y + 1 });
        }
        // the four keys across from the left stick, the cross below it
        for (int i = 0; i < 4; i++) { var (n, c) = MathF.SinCos(i * MathF.PI / 2); var q = OnPad(56 + c * 12.5f, -10 + n * 12.5f); int g = m.V.Count; m.Form(Mesh.Oval(6, 6, 28), [(0, -4), (0, 3), (1, 4.2f), (2.4f, 4.8f)], 0x4a4f53 | Gloss, hollow: .1f); m.Stand(g, q); }
        {
            int g = m.V.Count; m.Form(Mesh.Oval(17, 17, 48), [(0, -3), (0, .9f), (2, 1.7f)], 0x3a3e42 | Gloss); m.Form([new(4.6f, 4.6f), new(4.6f, 13.5f), new(-4.6f, 13.5f), new(-4.6f, 4.6f), new(-13.5f, 4.6f), new(-13.5f, -4.6f), new(-4.6f, -4.6f), new(-4.6f, -13.5f), new(4.6f, -13.5f), new(4.6f, -4.6f), new(13.5f, -4.6f), new(13.5f, 4.6f)], [(0, 1), (0, 4.6f), (.9f, 5.4f)], 0x1e2022 | Gloss, hollow: .1f); m.Stand(g, OnPad(-28, 13));
        }
        foreach (int k in (int[])[-1, 1]) { var p = OnPad(k * 17, -14); int g = m.V.Count; m.Form(Mesh.Oval(4.4f, 3, 24), [(0, -2), (0, 1.4f), (.7f, 2)], 0x4a4f53 | Gloss); m.Stand(g, p); }
        m.Box(0, OnPad(0, -25).Y - .2f, -25, 46, 2.6f, 3.4f, 0xffffff, 1, true);
    }

    /// <summary>A flat screen with a thin frame, its middle at 0 and its face at z 0.</summary>
    static void Panel(Mesh m, float w, float h, float deep, float frame, float chin)
    {
        m.Form(Mesh.Rounded(w, h, 4), [(1.2f, -deep), (0, -deep + 1.2f), (0, -1), (1, 0)], 0x1c1e20 | Gloss, bottom: true); int g = m.V.Count;
        m.Form(Mesh.Rounded(w - frame * 2, h - frame - chin, 1.5f), [(0, .05f), (0, .35f)], 0x07080a | Gloss); m.Turn(g, Matrix4x4.CreateTranslation(0, (frame - chin) / 2, 0));
    }

    public static void Monitor(Mesh m)
    {
        const float mid = -170; int g = m.V.Count; Panel(m, 400, 232, 9, 3, 9);
        int back = m.V.Count; m.Form(Mesh.Rounded(330, 170, 30, 8), [(0, 0), (6, 6), (18, 13), (40, 17)], 0x26292b | Soft); m.Form(Mesh.Oval(50, 50, 56), [(0, 15), (0, 19), (2, 20)], 0x3a3e42 | Gloss);
        int ring = m.V.Count; m.Form(Mesh.Oval(58, 58, 64), [(0, 14), (0, 17.6f), (5, 17.6f)], 0xffffff, true, top: false); m.Round(ring, Vector3.Zero); m.Turn(back, Matrix4x4.CreateRotationY(MathF.PI) * Matrix4x4.CreateTranslation(0, 0, -9));
        for (int i = 0; i < 9; i++) m.Box(0, 62 + i * 3.4f, -22.4f + i * .9f, 150, 1.4f, 3, Dark, .4f); // vents
        m.Turn(g, Matrix4x4.CreateRotationX(-.05f) * Matrix4x4.CreateTranslation(0, mid, 14)); m.Box(0, -58.4f, 21.4f, 120, 1.8f, 1.2f, 0xffffff, .5f, true);
        m.Band(u => new(0, -4 - u * 186, -34 - 4 * u), Vector3.UnitX, 34, 15, 0x4b5054 | Metal, 16); m.Box(0, mid - 2, -26, 46, 46, 20, 0x34383b | Gloss, 5); m.Box(0, -66, -26.6f, 12, 22, 1, Dark, 3); // the post, with a hole for cables
        foreach (int k in (int[])[-1, 1]) m.Band(u => new(k * u * 122, -5 + u * 1.5f, -36 + MathF.Pow(u, 1.15f) * 96), Vector3.UnitX, 26, 7, 0x4b5054 | Metal, 20, u => 1 - .45f * Math.Clamp(u, 0, 1)); // on two legs
        g = m.V.Count; m.Form(Mesh.Oval(26, 24, 40), [(0, 0), (0, 7), (2, 9)], 0x4b5054 | Metal, bottom: true); m.Stand(g, new(0, 0, -34));
    }

    public static void Laptop(Mesh m)
    {
        int g = m.V.Count; m.Form(Mesh.Rounded(330, 224, 12, 8), [(5, 0), (1.4f, 1.6f), (0, 4), (0, 10), (1, 11.4f), (2, 11.8f)], 0x464b4f | Metal, bottom: true); m.Stand(g, new(0, 0, 8)); const float deck = -11.8f, key = 19.2f;
        g = m.V.Count; m.Form(Mesh.Rounded(296, 104, 5), [(0, 11.8f), (.4f, 11.9f)], 0x17181a); m.Stand(g, new(0, 0, -28)); m.Box(0, deck + .1f, -28, 288, .8f, 97, 0xffffff, .2f, true);
        foreach (var c in KeyCap.Layout(KeySize.Percent60).Where(k => k.Iso != true))
        {
            float w = (float)c.W * key - 2.2f, x = (float)(c.X + c.W / 2) * key - 7.5f * key, z = (float)c.Y * key - 28 - 2 * key + 10; g = m.V.Count;
            m.Form(Mesh.Rounded(w, key - 2.2f, 1.6f, 2), [(0, .2f), (0, 1.8f), (.5f, 2.3f)], 0x1f2123, hollow: .1f); m.Stand(g, new(x, deck, z - 10 + .5f * 0));
        }
        g = m.V.Count; m.Form(Mesh.Rounded(116, 66, 4), [(0, 11.4f), (0, 11.9f), (.6f, 11.95f)], 0x5b6064 | Metal); m.Stand(g, new(0, 0, 76));
        foreach (int k in (int[])[-1, 1]) for (int i = 0; i < 9; i++) m.Box(k * 157, deck - .1f, -66 + i * 9, 5, .6f, 5, Dark, .2f); // speakers
        for (int i = 0; i < 22; i++) if (i is < 8 or > 13) m.Box(-126 + i * 12, -6, -103.4f, 8, 5, 3, Dark, .5f); m.Box(0, -11, -98, 250, 9, 10, 0x34383b | Metal, 4); // vents and hinge
        g = m.V.Count; Panel(m, 330, 208, 6, 5, 13); m.Turn(g, Matrix4x4.CreateTranslation(0, -106, 3) * Matrix4x4.CreateRotationX(.22f) * Matrix4x4.CreateTranslation(0, -9, -98));
    }

    /// <summary>A speaker's cone in its frame, facing you.</summary>
    static void Cone(Mesh m, Vector3 at, float r)
    {
        int g = m.V.Count; m.Form(Mesh.Oval(r, r, 56), [(0, -2), (0, 1.6f), (1.4f, 2.6f), (r * .1f, 2.2f)], 0x43484c | Metal, top: false);
        m.Surface((u, v) => { var (s, c) = MathF.SinCos(u * MathF.Tau); float q = v * .92f, z = q > .72f ? 1.2f + 3 * MathF.Sin((q - .72f) / .2f * MathF.PI) : q > .3f ? 1.2f - (.72f - q) / .42f * r * .16f : 1.2f - r * .16f + r * .1f * MathF.Sqrt(1 - q / .3f * (q / .3f)); return new(c * r * q, s * r * q, z); }, 56, 28, 0, color: (u, v) => v * .92f > .72f ? 0x141517 | Soft : v * .92f > .3f ? 0x26292b | Soft : 0x34383b | Gloss);
        m.Turn(g, Matrix4x4.CreateTranslation(at + new Vector3(0, 0, r * .16f)));
    }

    public static void Speaker(Mesh m)
    {
        int g = m.V.Count; m.Form(Mesh.Rounded(108, 172, 16, 8), [(6, -52), (1.5f, -50), (0, -44), (0, 44), (1.4f, 49), (5, 52)], 0x26292c | Gloss, bottom: true); m.Turn(g, Matrix4x4.CreateRotationX(-.05f) * Matrix4x4.CreateTranslation(0, -96, 0));
        g = m.V.Count; Cone(m, new(0, 30, 52), 41); Cone(m, new(0, -46, 52), 21); int ring = m.V.Count; m.Form(Mesh.Oval(45, 45, 64), [(0, 51), (0, 53), (.8f, 53.6f), (3.4f, 53.6f)], 0xffffff, true, top: false); m.Turn(ring, Matrix4x4.CreateTranslation(0, 30, 0)); m.Round(ring, new(0, 30, 0)); m.Turn(g, Matrix4x4.CreateRotationX(-.05f) * Matrix4x4.CreateTranslation(0, -96, 0));
        foreach (int x in (int[])[-1, 1]) foreach (int z in (int[])[-1, 1]) m.Box(x * 36, -5, z * 34, 18, 11, 18, Rubber, 3);
    }

    public static void Webcam(Mesh m)
    {
        // a camera on its clip, which stands folded on the desk
        int g = m.V.Count; m.Form(Mesh.Rounded(112, 38, 19, 12), [(9, -20), (3, -18.4f), (.6f, -14), (0, -9), (0, 9), (.8f, 13), (3, 15.4f), (8, 17)], 0x26292c | Gloss, bottom: true); m.Form(Mesh.Oval(16, 16, 48), [(0, 14), (0, 20.5f), (1, 21.6f), (3, 21.6f), (5.4f, 18)], 0x3e4347 | Metal, top: false);
        m.Surface((u, v) => { var (s, c) = MathF.SinCos(u * MathF.Tau); return new(c * 11 * v, s * 11 * v, 18 + 3.4f * MathF.Sqrt(Math.Max(0, 1 - v * v * .9f))); }, 40, 10, 0, color: (_, v) => v > .8f ? 0x07080a | Gloss : v > .45f ? 0x10161c | Gloss : 0x1a2632 | Gloss);
        foreach (int k in (int[])[-1, 1]) for (int i = 0; i < 5; i++) m.Box(k * (30 + i * 3.4f), 0, 17, 1.3f, 9, .8f, Dark, .3f); int led = m.V.Count; m.Box(-25.5f, -9, 16.9f, 4, 4, 1.4f, 0xffffff, .6f, true); m.Between(led, .5f, .5f); m.Turn(g, Matrix4x4.CreateRotationX(-.06f) * Matrix4x4.CreateTranslation(0, -106, 0));
        m.Box(0, -83, -4, 18, 12, 12, 0x34383b | Gloss, 4); m.Band(u => new(0, -78 + u * 66, -4 - 20 * MathF.Sin(u * MathF.PI * .5f)), Vector3.UnitX, 44, 7, 0x2b2e31 | Gloss, 18); m.Band(u => new(0, -5, -26 + u * 66), Vector3.UnitX, 52, 8, 0x2b2e31 | Gloss, 14); m.Box(0, -9.4f, 24, 34, 1.4f, 14, Rubber, .5f);
    }

    /// <summary>Fifteen square keys, each lit, leaning towards you.</summary>
    public static void Keypad(Mesh m, Vector3 s)
    {
        int g = m.V.Count; m.Form(Mesh.Rounded(s.X, 104, 13, 8), [(2, 0), (0, 2), (0, 15), (1, 18), (4, 20)], 0x232628 | Gloss, bottom: true);
        for (int r = 0; r < 3; r++) for (int c = 0; c < 5; c++)
        {
            int k = m.V.Count; m.Form(Mesh.Rounded(26, 26, 4.5f), [(0, 19), (0, 20.3f)], 0xffffff, true); m.Between(k, (r * 5 + c) / 14f, (r * 5 + c) / 14f); m.Form(Mesh.Rounded(23.6f, 23.6f, 3.8f), [(0, 19), (0, 22), (1, 23), (2.6f, 23.2f)], 0x101214 | Gloss, hollow: .15f);
            m.Turn(k, Matrix4x4.CreateTranslation((c - 2) * 29.4f, (r - 1) * 29.4f, 0));
        }
        m.Turn(g, Matrix4x4.CreateRotationX(MathF.PI / 2 - .5f) * Matrix4x4.CreateTranslation(0, -26, -6)); m.Band(u => new(0, -2 - u * 42, -30 - 10 * u), Vector3.UnitX, s.X - 34, 6, 0x1b1d1f | Soft, 10); m.Band(u => new(0, -3, -34 + u * 74), Vector3.UnitX, s.X - 34, 6, 0x1b1d1f | Soft, 10);
    }

    public static void Lamp(Mesh m)
    {
        Turned(m, 0, 36, [(1, 0), (0, 1), (0, 8), (1.4f, 10), (5, 11)], 0x2b2e31 | Gloss, true); Turned(m, -10, 20, [(0, 0), (1, 9), (2, 10)], Trim);
        int g = m.V.Count; m.Surface((u, v) => { var (s, c) = MathF.SinCos(u * MathF.Tau); float a = -.42f * MathF.PI + v * .92f * MathF.PI; return new(MathF.Cos(a) * 56 * c, -73 - MathF.Sin(a) * 56, MathF.Cos(a) * 56 * s); }, 56, 30, 0xffffff, true); m.Round(g, new(0, -73, 0), flat: true);
    }

    public static void Chair(Mesh m)
    {
        for (int k = 0; k < 5; k++)
        {
            int g = m.V.Count; m.Band(u => new(0, -30 + 12 * u, 8 + u * 80), Vector3.UnitX, 18, 10, Trim, 16, u => 1 - .4f * Math.Clamp(u, 0, 1)); foreach (int q in (int[])[-1, 1]) { int w = m.V.Count; m.Form(Mesh.Oval(9, 9, 28), [(1.4f, -3), (0, -2), (0, 2), (1.4f, 3)], Rubber, bottom: true); m.Turn(w, Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(q * 5, -9, 84)); }
            m.Turn(g, Matrix4x4.CreateRotationY((k + .5f) * MathF.Tau / 5));
        }
        Turned(m, -22, 14, [(0, 0), (0, 14), (3, 18)], 0x2b2e31 | Gloss); Turned(m, -36, 9, [(0, 0), (0, 34)], 0x17181a | Gloss); Turned(m, -66, 6, [(0, 0), (0, 22)], Trim); m.Box(0, -90, 0, 70, 8, 60, Trim, 3);
        static float P(float x, float e) => MathF.CopySign(MathF.Pow(MathF.Abs(x), e), x);
        // the seat, raised at its sides, and the back with its wings, drawn as cushions
        int s0 = m.V.Count; m.Surface((u, v) => { var (s, c) = MathF.SinCos(u * MathF.Tau); var (t, q) = MathF.SinCos((v - .5f) * MathF.PI); float x = P(q, .35f) * P(c, .55f) * 66, z = P(q, .35f) * P(s, .55f) * 64; return new(x, -106 - P(t, .7f) * 12 - 9 * MathF.Pow(MathF.Abs(x) / 66, 3) + 4 * Step(40, 64, z), z + 8); }, 56, 28, 0x232528 | Soft);
        int b0 = m.V.Count; m.Surface((u, v) =>
        {
            var (s, c) = MathF.SinCos(u * MathF.Tau); var (t, q) = MathF.SinCos((v - .5f) * MathF.PI); float y = P(q, .3f) * P(s, .6f), h = (1 - y) / 2, wide = 50 + 9 * Hill(h, .2f, .16f) + 13 * Hill(h, .66f, .13f) - 10 * Step(.8f, 1, h), x = P(q, .3f) * P(c, .55f) * wide;
            return new(x, -h * 208, P(t, .7f) * 12 + 15 * MathF.Pow(MathF.Abs(x) / 62, 2.4f) + 6 * Hill(h, .25f, .2f));
        }, 64, 28, 0x232528 | Soft);
        m.Surface((u, v) => { var (s, c) = MathF.SinCos(u * MathF.Tau); var (t, q) = MathF.SinCos((v - .5f) * MathF.PI); return new(P(q, .5f) * P(c, .6f) * 29, -176 - P(q, .5f) * P(s, .7f) * 14, 18 + P(t, .8f) * 8); }, 32, 14, 0x3a3e42 | Soft); // the head's cushion
        foreach (int k in (int[])[-1, 1]) m.Band(u => new(k * (37 - 3 * Hill(u, .5f, .3f)), -18 - u * 130, 20), Vector3.UnitX, 4, 3, 0xffffff, 24, glow: true); // piping that can be lit
        m.Turn(b0, Matrix4x4.CreateRotationX(.17f) * Matrix4x4.CreateTranslation(0, -112, -50));
        foreach (int k in (int[])[-1, 1]) { m.Band(u => new(k * (62 + 16 * MathF.Min(1, u * 2)), -92 - 62 * u, 0), Vector3.UnitZ, 20, 8, Trim, 14); m.Band(u => new(k * 78, -160, -30 + u * 78), Vector3.UnitX, 24, 11, Rubber, 16); }
        _ = s0;
    }

    /// <summary>For anything with lights that's none of these: a small box with a strip of light.</summary>
    public static void Hub(Mesh m)
    {
        int g = m.V.Count; m.Form(Mesh.Rounded(112, 84, 14, 8), [(2, 0), (0, 2), (0, 22), (1.6f, 26), (5, 28)], Body, bottom: true); m.Stand(g, default); g = m.V.Count; m.Form(Mesh.Rounded(112.6f, 84.6f, 14, 8), [(0, 11), (0, 14)], 0xffffff, true, top: false); m.Round(g, Vector3.Zero); m.Stand(g, default);
    }
}
