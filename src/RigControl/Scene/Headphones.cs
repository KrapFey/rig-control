using System.Numerics;
using RigControl.Core;

namespace RigControl.Scene;

/// <summary>Headsets and earbuds.</summary>
static class Headphones
{
    const int Metal = Mesh.Metal, Gloss = Mesh.Gloss, Soft = Mesh.Soft;
    const float Ear = 84, Middle = -58, Lift = 70; // how far out a cup is, how high its middle, and how much higher all of it hangs on a stand

    public static Dictionary<string, Vector3> Parts(bool stand)
    {
        var up = new Vector3(0, stand ? -Lift : 0, 0);
        return new() { ["sound"] = up + new Vector3(Ear + 22, Middle, 0), ["mic"] = up + new Vector3(-58, -24, 84), ["power"] = up + new Vector3(Ear + 10, Middle + 40, -20), ["light"] = up + new Vector3(-Ear - 24, Middle, 0), ["body"] = up + new Vector3(0, -230, 0) };
    }

    static float Pow(float x, float e) => MathF.CopySign(MathF.Pow(MathF.Abs(x), e), x);
    /// <summary>0 at both ends, 1 in the middle.</summary>
    static float Rise(float u, float e) => MathF.Pow(Math.Max(0, MathF.Sin(u * MathF.PI)), e);
    /// <summary>An arch from ear to ear, u 0 to 1: how far out and how high above the cups' middles.</summary>
    static Vector3 Arch(float u, float wide, float foot, float high) { var (s, c) = MathF.SinCos(u * MathF.PI); return new(-Pow(c, .82f) * wide, Middle - foot - Pow(Math.Max(0, s), .86f) * high, 0); }

    public static void Build(Mesh m, DeviceLook of)
    {
        int from = m.V.Count;
        m.Band(u => Arch(u, Ear + 5, 62, 110), Vector3.UnitZ, 30, 6, 0x34383b | Gloss, 64, u => .62f + .38f * Rise(u, .6f)); // the headband
        if (of.Strap) m.Band(u => Arch(u, Ear - 3, 58, 78), Vector3.UnitZ, 38, 3.2f, 0x42464a | Soft, 56, u => .5f + .5f * Rise(u, .5f)); // an elastic strap hangs under it
        else m.Band(u => Arch(.2f + u * .6f, Ear - 4, 62, 101), Vector3.UnitZ, 33, 14, 0x1f2123 | Soft, 48, u => .8f + .2f * Rise(u, .5f)); // or a pad
        foreach (int k in (int[])[-1, 1])
        {
            int g = m.V.Count;
            // the cup, built facing outwards: shell, a lit ring, its cover
            m.Form(Mesh.Oval(39, 49, 56), [(1.5f, 0), (0, 2), (0, 9), (1.4f, 14), (4.5f, 18.5f), (9, 21.5f), (14, 23)], 0x2b2e31, bottom: true);
            int ring = m.V.Count; m.Form(Mesh.Oval(26.5f, 36.5f, 56), [(0, 20), (0, 23.4f), (1.2f, 24.4f), (3, 24.4f)], 0xffffff, true); m.Round(ring, Vector3.Zero);
            m.Form(Mesh.Oval(23.2f, 33.2f, 56), [(0, 22), (0, 25), (1, 26), (4, 26.8f), (10, 27.4f)], 0x1d1f21 | Gloss, hollow: .12f);
            // the cushion, with cloth inside
            m.Surface((u, v) => { var (s, c) = MathF.SinCos(u * MathF.Tau); var (t, q) = MathF.SinCos(v * MathF.Tau); return new((29 + Pow(q, .8f) * 10.5f) * c, (39 + Pow(q, .8f) * 10.5f) * s, -9 + Pow(t, .8f) * 10); }, 56, 20, 0x191a1c | Soft);
            m.Form(Mesh.Oval(24, 34, 40), [(0, -6), (0, -5)], 0x26282b | Soft, bottom: true);
            // the fork that holds it: half around, over its middle, on two pivots
            m.Band(u => { var (s, c) = MathF.SinCos(float.Lerp(-1.72f, 1.72f, u)); return new(s * 44.5f, -c * 55.5f, 8); }, Vector3.UnitZ, 11, 5, 0x565c60 | Metal, 44);
            foreach (int q in (int[])[-1, 1]) { int p = m.V.Count; m.Form(Mesh.Oval(6, 6, 24), [(0, -3), (0, 2.2f), (1, 3.2f)], 0x7d8387 | Metal); m.Turn(p, Matrix4x4.CreateRotationY(q * MathF.PI / 2) * Matrix4x4.CreateTranslation(q * 43, 0, 8)); }
            m.Turn(g, Matrix4x4.CreateRotationX(.06f) * Matrix4x4.CreateRotationY(k * (MathF.PI / 2 - .1f)) * Matrix4x4.CreateTranslation(k * (Ear - 6), Middle, 0));
            // the arm that slides out of the headband
            m.Band(u => new(k * (Ear + 2 + 3 * u), Middle - 52 - 34 * u, 0), Vector3.UnitZ, 15, 3.4f, 0x8b9195 | Metal, 8); m.Band(u => new(k * (Ear + 5), Middle - 62 - 22 * u, 0), Vector3.UnitZ, 22, 8.5f, 0x232527 | Gloss, 12);
        }
        // the microphone's arm, from the left cup towards the mouth
        Vector3 a = new(-Ear - 12, Middle + 18, 30), b = new(-Ear - 14, Middle + 40, 66), c2 = new(-Ear + 4, Middle + 42, 92), d = new(-46, Middle + 36, 92);
        int foot = m.V.Count; m.Form(Mesh.Oval(7, 7, 28), [(0, -4), (0, 4), (1.2f, 5.2f)], 0x3a3e41 | Gloss, bottom: true); m.Turn(foot, Matrix4x4.CreateRotationY(-MathF.PI / 2) * Matrix4x4.CreateTranslation(a + new Vector3(4, 0, -2)));
        m.Tube(a, b, c2, d, 2.3f, 0x1a1b1d | Soft, 36, 10);
        Ball(m, d + new Vector3(6, 0, 0), new(12, 6.4f, 6.4f), 0x101112 | Soft); { int r = m.V.Count; m.Form(Mesh.Oval(4.4f, 4.4f, 24), [(0, 0), (0, 2.4f)], 0x565c60 | Metal, bottom: true); m.Turn(r, Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(d + new Vector3(-8, 0, 0))); }
        if (of.Type != RgbDeviceType.HeadsetStand) return;
        m.Turn(from, Matrix4x4.CreateTranslation(0, -Lift, 0)); float top = Middle - 156 - Lift; // the pad the headband lies on
        int s0 = m.V.Count; m.Form(Mesh.Oval(58, 58, 64), [(1, 0), (0, 1), (0, 8), (1.5f, 10), (5, 11)], 0x26282b | Metal); m.Stand(s0, default); s0 = m.V.Count; m.Form(Mesh.Oval(58.6f, 58.6f, 64), [(0, 3), (0, 6)], 0xffffff, true, top: false); m.Round(s0, Vector3.Zero); m.Stand(s0, default);
        m.Band(u => new(0, float.Lerp(-8, top + 14, u), -4), Vector3.UnitX, 16, 9, 0x565c60 | Metal, 8); m.Band(u => new(float.Lerp(-34, 34, u), top + 7 + 7 * MathF.Pow(u * 2 - 1, 2), 0), Vector3.UnitZ, 36, 9, 0x232527 | Soft, 24);
    }

    static void Ball(Mesh m, Vector3 at, Vector3 r, int rgb, float square = 1) =>
        m.Surface((u, v) => { var (s, c) = MathF.SinCos(u * MathF.Tau); var (t, q) = MathF.SinCos((v - .5f) * MathF.PI); return at + new Vector3(Pow(t, square), Pow(q, square) * Pow(s, square), Pow(q, square) * Pow(c, square)) * r; }, 32, 16, rgb);

    /// <summary>A pair of buds with soft tips, standing in front of their open case.</summary>
    public static void Buds(Mesh m)
    {
        int g = m.V.Count; var pebble = Mesh.Rounded(108, 58, 27, 14);
        m.Form(pebble, [(9, 0), (3, 1.5f), (.6f, 5), (0, 11), (0, 24), (.8f, 25.4f), (3, 26)], 0x2e3134 | Gloss, bottom: true, top: false); // the case
        m.Form(Mesh.Rounded(102, 52, 24, 14), [(0, 26), (1.6f, 24.6f), (3, 24.4f)], 0x17181a | Soft);
        foreach (int k in (int[])[-1, 1]) { int w = m.V.Count; m.Form(Mesh.Oval(13, 13, 36), [(0, 24.5f), (0, 25.4f), (1.5f, 25.4f)], 0x34383b | Gloss, top: false); m.Form(Mesh.Oval(11, 11, 36), [(0, 24.6f), (0, 24.8f)], 0x050506); m.Turn(w, Matrix4x4.CreateTranslation(k * 24, 0, 0)); m.Box(k * 24 - 2, 4, 25, 1.4f, 3, .8f, 0xc7a55a | Metal, .3f); m.Box(k * 24 + 2, 4, 25, 1.4f, 3, .8f, 0xc7a55a | Metal, .3f); }
        m.Stand(g, new(0, 0, -24)); m.Box(0, -13, 5.4f, 11, 2.6f, 1.6f, 0xffffff, .5f, true);
        g = m.V.Count; m.Form(pebble, [(3, 0), (.8f, .6f), (0, 2), (0, 9), (1.6f, 14), (6, 18), (14, 20)], 0x2e3134 | Gloss, top: true); m.Form(Mesh.Rounded(100, 50, 23, 14), [(0, 0), (0, .1f)], 0x1d1e20 | Soft, bottom: true); // its lid, hinged at the back
        m.Turn(g, Matrix4x4.CreateTranslation(0, 27, 0) * Matrix4x4.CreateRotationX(MathF.PI / 2 + 1.82f) * Matrix4x4.CreateTranslation(0, -26, -52));
        m.Box(0, -26, -52.5f, 40, 5, 6, 0x565c60 | Metal, 2);
        foreach (int k in (int[])[-1, 1])
        {
            g = m.V.Count;
            Ball(m, default, new(10.5f, 12, 11), 0x34383b | Gloss, .92f);
            m.Surface((u, v) => { var (s, c) = MathF.SinCos(v * MathF.Tau); float r = 5.2f * MathF.Pow(Math.Clamp(Math.Min(u, 1 - u) / .09f, 0, 1), .45f); return new(5 + c * r * .8f, 2 + u * 31, 1 + s * r); }, 26, 20, 0x34383b | Gloss); // the stem
            m.Form(Mesh.Oval(3.2f, 3.6f, 20), [(0, 32.4f), (0, 33.6f)], 0x8b9195 | Metal); m.Turn(m.V.Count - 20 * 9, Matrix4x4.CreateRotationX(-MathF.PI / 2) * Matrix4x4.CreateTranslation(5, 0, 1));
            m.Box(9.4f, 12, 1, 1, 12, 3, 0xffffff, .4f, true); // its light
            int tip = m.V.Count; m.Form(Mesh.Oval(5, 5, 28), [(0, 0), (.6f, 12)], 0x232527 | Gloss);
            m.Surface((u, v) => { var (s, c) = MathF.SinCos(v * MathF.Tau); float r = u < .12f ? 6.6f + u * 15 : 8.6f * MathF.Pow(MathF.Cos((u - .12f) / .88f * 1.2f), .75f); return new(c * r, s * r, 9 + u * 10); }, 18, 28, 0x55595d | Soft); // the soft tip
            m.Form(Mesh.Oval(3, 3, 20), [(0, 18.6f), (0, 19.2f)], 0x0c0d0e);
            m.Turn(tip, Matrix4x4.CreateRotationY(-MathF.PI / 2 + .5f) * Matrix4x4.CreateRotationZ(-.25f) * Matrix4x4.CreateTranslation(-3, -2, 1));
            if (k < 0) m.Turn(g, Matrix4x4.CreateScale(-1, 1, 1));
            m.Turn(g, Matrix4x4.CreateRotationZ(k * .1f) * Matrix4x4.CreateRotationY(k * -.35f) * Matrix4x4.CreateTranslation(k * 36, -34.5f, 40));
        }
    }
}
