using System.Numerics;
using RigControl.Core;

namespace RigControl.Scene;

/// <summary>Devices beside the PC as simple shapes of their kind, never a replica: what they look like and where their parts are. They stand on y 0 (up is negative), their front towards +z.</summary>
static class Desk
{
    const int Metal = Mesh.Metal, Gloss = Mesh.Gloss, Soft = Mesh.Soft;
    const int Body = 0x2e3134 | Gloss, Trim = 0x4a4f53 | Metal, Cap = 0x3c4043, Dark = 0x141517;

    /// <summary>Width, height, depth.</summary>
    public static Vector3 Size(RgbDeviceType t) => t switch
    {
        RgbDeviceType.Keyboard => new(500, 30, 172), RgbDeviceType.Keypad => new(124, 30, 172), RgbDeviceType.Mouse => new(80, 48, 144), RgbDeviceType.Mousemat => new(250, 6, 200),
        RgbDeviceType.Headset or RgbDeviceType.HeadsetStand => new(190, 252, 110), RgbDeviceType.Microphone => new(92, 212, 92), RgbDeviceType.Gamepad => new(184, 44, 120), RgbDeviceType.Light => new(100, 150, 100),
        RgbDeviceType.Speaker => new(104, 180, 110), RgbDeviceType.Monitor => new(380, 262, 100), RgbDeviceType.Laptop => new(330, 214, 240), RgbDeviceType.Webcam => new(110, 130, 80), RgbDeviceType.Earbuds => new(104, 60, 100), RgbDeviceType.Chair => new(190, 330, 190), _ => new(110, 40, 90),
    };

    /// <summary>Flat things lie in front of the case, tall ones stand beside it.</summary>
    static bool Tall(RgbDeviceType t) => Size(t).Y > 60;

    /// <summary>Where each device stands, on the floor at height y: the mouse on its pad, no two in one place.</summary>
    public static Vector3[] Arrange(IReadOnlyList<RgbDeviceType> of, float left, float right, float y)
    {
        var at = new Vector3[of.Count]; const float Gap = 26, Front = 352;
        int pad = of.ToList().IndexOf(RgbDeviceType.Mousemat), mouse = pad < 0 ? -1 : of.ToList().IndexOf(RgbDeviceType.Mouse);
        static int Order(RgbDeviceType t) => t switch { RgbDeviceType.Gamepad => 0, RgbDeviceType.Keyboard => 1, RgbDeviceType.Keypad => 2, RgbDeviceType.Mousemat => 3, RgbDeviceType.Mouse => 4, _ => 5 };
        var low = Enumerable.Range(0, of.Count).Where(i => !Tall(of[i]) && i != mouse).OrderBy(i => Order(of[i])).ToList();
        float x = (left + right) / 2 - (low.Sum(i => Size(of[i]).X) + Gap * Math.Max(0, low.Count - 1)) / 2;
        foreach (int i in low) { float w = Size(of[i]).X; at[i] = new(x + w / 2, y, Front); x += w + Gap; }
        if (mouse >= 0) at[mouse] = at[pad] + new Vector3(20, -6, 4);
        float l = left - 40, r = right + 74; bool atRight = false;
        foreach (int i in Enumerable.Range(0, of.Count).Where(i => Tall(of[i])))
        {
            float w = Size(of[i]).X; at[i] = new(atRight ? r + w / 2 : l - w / 2, y, 70); if (atRight) r += w + Gap; else l -= w + Gap; atRight = !atRight;
        }
        return at;
    }

    /// <summary>The parts that settings are about, for the lines and the camera.</summary>
    public static IReadOnlyDictionary<string, Vector3> Parts(RgbDeviceType t) => t switch
    {
        RgbDeviceType.Mouse => new Dictionary<string, Vector3> { ["left"] = new(-20, -36, -46), ["right"] = new(20, -36, -46), ["wheel"] = new(0, -46, -36), ["dpi"] = new(0, -49, -6), ["side"] = new(-39, -24, -4), ["sensor"] = new(0, 0, -4), ["light"] = new(-34, -6, 44), ["power"] = new(10, -44, 34), ["cable"] = new(0, -20, -68) },
        RgbDeviceType.Keyboard or RgbDeviceType.Keypad => new Dictionary<string, Vector3> { ["keys"] = new(-Size(t).X * .2f, -24, 4), ["screen"] = new(Size(t).X * .5f - 38, -26, -66), ["light"] = new(-Size(t).X * .36f, -20, 60), ["power"] = new(Size(t).X * .3f, -16, -82), ["cable"] = new(Size(t).X * .12f, -16, -84) },
        RgbDeviceType.Headset or RgbDeviceType.HeadsetStand => new Dictionary<string, Vector3> { ["sound"] = new(86, -104, 0), ["mic"] = new(-58, -46, 52), ["power"] = new(0, -250, 0), ["light"] = new(-86, -104, 0) },
        RgbDeviceType.Microphone => new Dictionary<string, Vector3> { ["mic"] = new(0, -176, 26), ["dial"] = new(0, -96, 36), ["sound"] = new(18, -78, 20), ["light"] = new(20, -124, 20), ["power"] = new(0, -14, 30) },
        RgbDeviceType.Laptop => new Dictionary<string, Vector3> { ["screen"] = new(0, -140, -86), ["keys"] = new(0, -14, 0), ["light"] = new(-90, -14, 10), ["power"] = new(150, -8, 60), ["cpu"] = new(-40, -17, -36), ["fans"] = new(-158, -8, -60) },
        RgbDeviceType.Gamepad => new Dictionary<string, Vector3> { ["sticks"] = new(34, -50, 16), ["keys"] = new(62, -41, -18), ["side"] = new(62, -41, -18), ["left trigger"] = new(-62, -24, -52), ["right trigger"] = new(62, -24, -52), ["dpad"] = new(-62, -42, -18), ["cable"] = new(0, -26, -56), ["motor"] = new(-66, -14, 40), ["light"] = new(0, -41, -22), ["power"] = new(0, -34, 34) },
        RgbDeviceType.Monitor => new Dictionary<string, Vector3> { ["screen"] = new(-60, -190, 10), ["sound"] = new(120, -70, 9), ["light"] = new(0, -60, 10), ["power"] = new(150, -62, 9) },
        RgbDeviceType.Speaker => new Dictionary<string, Vector3> { ["sound"] = new(0, -62, 56), ["light"] = new(0, -138, 56), ["power"] = new(40, -8, 52) },
        RgbDeviceType.Webcam => new Dictionary<string, Vector3> { ["screen"] = new(0, -104, 32), ["mic"] = new(38, -104, 22), ["light"] = new(-38, -104, 22), ["power"] = new(0, -8, 30) },
        RgbDeviceType.Earbuds => new Dictionary<string, Vector3> { ["sound"] = new(-20, -48, 4), ["mic"] = new(20, -36, 16), ["light"] = new(0, -14, 40), ["power"] = new(34, -14, 32) },
        RgbDeviceType.Chair => new Dictionary<string, Vector3> { ["motor"] = new(0, -210, -40), ["sound"] = new(44, -290, -48), ["light"] = new(-60, -180, -34), ["power"] = new(70, -100, 40) },
        _ => new Dictionary<string, Vector3> { ["body"] = new(0, -34, 0), ["light"] = new(0, -Size(t).Y * .6f, Size(t).Z * .4f), ["power"] = new(0, -Size(t).Y * .3f, Size(t).Z * .4f) },
    };

    /// <summary>Lights the device throws on what's around it: along its row of colours, from where, how strong.</summary>
    public static IEnumerable<(float U, Vector3 At, float Strength)> Lamps(RgbDeviceType t)
    {
        var s = Size(t);
        if (t is RgbDeviceType.Keyboard or RgbDeviceType.Laptop) foreach (float u in (float[])[.12f, .5f, .88f]) yield return (u, new((u - .5f) * s.X, -34, 34), .5f);
        else if (t is RgbDeviceType.Mousemat) { yield return (.0f, new(s.X * .5f, -14, 0), .32f); yield return (.5f, new(-s.X * .5f, -14, 0), .32f); }
        else if (Tall(t)) yield return (.5f, new(0, -s.Y * .5f, s.Z * .7f), .6f);
        else yield return (.5f, new(0, -s.Y - 12, s.Z * .3f), .42f);
    }

    public static void Build(Mesh m, RgbDeviceType t, Vector3 at, int part)
    {
        int from = m.V.Count; m.Part = part; var s = Size(t);
        switch (t)
        {
            case RgbDeviceType.Keyboard: Keys(m, s.X, 15); break;
            case RgbDeviceType.Keypad: Keys(m, s.X, 4); break;
            case RgbDeviceType.Mouse: Mouse(m); break;
            case RgbDeviceType.Mousemat:
                { int g = m.V.Count; m.Box(0, -2, 0, s.X, 3, s.Z, 0xffffff, 1.2f, true); m.Round(g, Vector3.Zero, flat: true); m.Box(0, -3.4f, 0, s.X - 7, 4, s.Z - 7, 0x1d1f21 | Soft, 1.5f); break; }
            case RgbDeviceType.Headset or RgbDeviceType.HeadsetStand: Headset(m); break;
            case RgbDeviceType.Microphone: Mic(m); break;
            case RgbDeviceType.Gamepad:
                m.Loft(120, 184, 38, t => .72f + .28f * MathF.Sin(t * MathF.PI), t => .8f + .2f * MathF.Sin(t * MathF.PI), (_, _) => Body);
                foreach (int k in (int[])[-1, 1]) { Upright(m, new(k * 34, -36, 16), 15, 13, Cap); Upright(m, new(k * 34, -47, 16), 17, 3, Dark); }
                for (int k = 0; k < 4; k++) Upright(m, new(62 + MathF.Cos(k * MathF.PI / 2) * 13, -32, -18 + MathF.Sin(k * MathF.PI / 2) * 13), 6, 9, Cap);
                m.Box(-62, -36, -18, 30, 8, 9, Cap, 2); m.Box(-62, -36, -18, 9, 8, 30, Cap, 2); m.Box(0, -38, -22, 54, 5, 5, 0xffffff, 1, true); break;
            case RgbDeviceType.Light:
                Upright(m, default, 40, 12, Trim); Upright(m, new(0, -12, 0), 15, 26, Body);
                { int g = m.V.Count; for (int k = 0; k < 2; k++) { int h = m.V.Count; m.Dome(new(0, -92, 0), 48, 0xffffff, true); if (k == 1) m.Turn(h, Matrix4x4.CreateTranslation(0, 92, 0) * Matrix4x4.CreateScale(1, -1, 1) * Matrix4x4.CreateTranslation(0, -92, 0)); } m.Round(g, new(0, -92, 0), flat: true); } break;
            case RgbDeviceType.Speaker:
                m.Box(0, -90, 0, 104, 176, 104, Body, 6);
                foreach (var (y, r) in ((float, float)[])[(-62, 40), (-138, 22)]) m.Pump(new(0, y, 51), r, 5); break;
            case RgbDeviceType.Monitor:
                m.Box(0, -4, 0, 150, 7, 96, Trim, 3); m.Box(0, -60, -18, 34, 110, 12, Trim, 3); m.Box(0, -160, 0, 380, 204, 16, Body, 4); m.Box(0, -162, 8.6f, 366, 186, 1.5f, 0x0c0d0f | Gloss, .5f); m.Box(0, -60, 9, 300, 3, 3, 0xffffff, 1, true); break;
            case RgbDeviceType.Laptop:
                m.Box(0, -6, 10, 330, 11, 220, Trim, 4); m.Box(0, -12, -14, 296, 1.5f, 104, 0xffffff, .5f, true);
                for (int r = 0; r < 5; r++) for (int k = 0; k < 14; k++) m.Box(-136.5f + k * 21, -14, -57 + r * 21, 18, 5, 18, Cap, 1.5f);
                m.Box(0, -12.4f, 78, 110, 1.5f, 62, 0x5b6064 | Metal, 1);
                { int g = m.V.Count; m.Box(0, -100, 0, 330, 200, 8, Body, 4); m.Box(0, -101, 4.6f, 312, 180, 1, 0x0c0d0f | Gloss, .5f); m.Turn(g, Matrix4x4.CreateRotationX(.24f) * Matrix4x4.CreateTranslation(0, -8, -98)); } break;
            case RgbDeviceType.Webcam:
                Upright(m, default, 36, 7, Trim); Upright(m, new(0, -7, 0), 6, 74, Trim); m.Box(0, -104, 0, 106, 42, 40, Body, 9);
                m.Knob(new(0, -104, 20), 17, 8, Trim, false, 36); m.Knob(new(0, -104, 28), 13, 2, 0x0c0d0f | Gloss, false, 36); m.Box(-38, -104, 20.4f, 9, 3, 1.5f, 0xffffff, .5f, true); break;
            case RgbDeviceType.Earbuds: // in their open case
                { int g = m.V.Count; m.Loft(78, 100, 30, t => .8f + .2f * MathF.Sin(t * MathF.PI), _ => 1, (_, a) => a is > .3f and < .7f ? 0x212326 | Soft : Body); m.Turn(g, Matrix4x4.CreateTranslation(0, 0, 4)); }
                m.Box(0, -34, -40, 88, 50, 12, Body, 5); m.Box(0, -14, 42.5f, 12, 3, 2, 0xffffff, .5f, true);
                foreach (int k in (int[])[-1, 1]) { Upright(m, new(k * 21, -26, 4), 11, 10, Cap); m.Dome(new(k * 21, -36, 4), 11, Cap); m.Box(k * 21, -31, 18, 7, 7, 22, Trim, 2.5f); } break;
            case RgbDeviceType.Chair:
                for (int k = 0; k < 5; k++) { int g = m.V.Count; m.Box(0, -16, 44, 14, 9, 88, Trim, 3); m.Box(0, -7, 84, 12, 14, 16, Dark | Soft, 4); m.Turn(g, Matrix4x4.CreateRotationY(k * MathF.Tau / 5)); }
                Upright(m, new(0, -18, 0), 9, 66, Trim); m.Box(0, -94, 8, 128, 24, 124, Body | Soft, 9);
                foreach (int k in (int[])[-1, 1]) { m.Box(k * 76, -118, 4, 10, 52, 14, Trim, 3); m.Box(k * 76, -146, 10, 22, 9, 74, Cap | Soft, 4); }
                { int g = m.V.Count; m.Box(0, -100, 0, 112, 200, 20, Body | Soft, 9); m.Box(0, -196, 12, 62, 32, 10, Cap | Soft, 5); foreach (int k in (int[])[-1, 1]) m.Box(k * 40, -96, 11, 4, 150, 2, 0xffffff, .8f, true); m.Turn(g, Matrix4x4.CreateRotationX(.13f) * Matrix4x4.CreateTranslation(0, -106, -48)); } break;
            default:
                m.Box(0, -18, 0, 110, 32, 90, Body, 5); m.Box(0, -20, 45.6f, 84, 4, 2, 0xffffff, 1, true); break;
        }
        m.Turn(from, Matrix4x4.CreateTranslation(at)); m.Part = 0;
    }

    /// <summary>A round thing standing up from p.</summary>
    static void Upright(Mesh m, Vector3 p, float r, float h, int rgb, bool glow = false)
    {
        int g = m.V.Count; m.Knob(default, r, h, rgb, glow, 30); m.Turn(g, Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(p));
        if (glow) m.Round(g, p, flat: true);
    }

    static void Keys(Mesh m, float w, int columns)
    {
        int g = m.V.Count; m.Box(0, -8, 0, w, 14, 168, Body, 4); m.Box(0, -15.2f, 0, w - 14, 1.5f, 154, 0xffffff, .5f, true); // the light under the keys
        float step = (w - 18) / columns; (int Row, float From, float Wide)[] wide = columns < 8 ? [] : [(5, 3.75f, 5.5f)];
        for (int r = 0; r < 6; r++) for (float c = 0; c < columns - .1f;)
        {
            float k = wide.FirstOrDefault(x => x.Row == r && Math.Abs(x.From - c) < .3f).Wide is > 0 and var ww ? ww : r is > 1 and < 5 && c == 0 && columns > 8 ? 1.25f + (r - 2) * .25f : r == 5 && columns > 8 ? 1.25f : 1; k = Math.Min(k, columns - c);
            m.Box(-(w - 18) / 2 + (c + k / 2) * step, -20, -62.5f + r * 25, k * step - 4.4f, 10, 20.6f, Cap, 2.4f); c += k;
        }
        m.Turn(g, Matrix4x4.CreateRotationX(.045f)); // its back stands a little higher
        foreach (int k in (int[])[-1, 1]) m.Box(k * (w / 2 - 40), -3, -72, 30, 9, 8, 0x101112 | Soft, 1);
    }

    static void Mouse(Mesh m)
    {
        static float W(float t) => .8f + .2f * MathF.Pow(MathF.Abs(t * 2 - 1), 1.6f) - .55f * MathF.Pow(Math.Max(0, t - .72f) / .28f, 2.2f) - .3f * MathF.Pow(Math.Max(0, .1f - t) / .1f, 2);
        static float H(float t) => .52f + .48f * MathF.Sin(MathF.Pow(t, .86f) * MathF.PI * .86f + .16f) - .3f * MathF.Pow(Math.Max(0, t - .86f) / .14f, 2);
        int g = m.V.Count; m.Loft(143, 83, 5, W, H, (_, _) => 0xffffff, 40, 24, glow: true); m.Round(g, Vector3.Zero, flat: true); // light around its foot
        m.Loft(140, 78, 46, W, H, (t, a) =>
        {
            float across = MathF.Abs(a - .5f);
            if (t < .5f && across < .012f || MathF.Abs(t - .5f) < .008f && across is > .012f and < .3f) return Dark; // between the buttons
            if (a is > .855f and < .93f && t is > .3f and < .66f) return MathF.Abs(t - .48f) < .012f ? Dark : 0x5d6367 | Metal; // two at the thumb's side
            return t < .5f && across < .3f ? 0x34383b | Gloss : across > .36f ? 0x212326 | Soft : Body;
        }, 46, 56);
        g = m.V.Count; m.Knob(new(0, 0, -5), 12, 10, 0x181a1c | Soft, false, 30); m.Knob(new(0, 0, -1.2f), 12.4f, 2.4f, 0xffffff, true, 30); m.Turn(g, Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(0, -33, -36)); // the wheel
        m.Box(0, -45.4f, -6, 8, 3, 15, 0x6d7377 | Metal, 1.4f); // the DPI button
    }

    static void Headset(Mesh m)
    {
        Upright(m, default, 48, 7, Trim); m.Box(0, -118, 0, 12, 226, 12, Trim, 3); m.Box(0, -232, 0, 34, 8, 40, Trim, 3); // its stand
        m.Tube(new(-82, -128, 0), new(-86, -286, 0), new(86, -286, 0), new(82, -128, 0), 9, 0x26282b | Soft, 40, 12); m.Tube(new(-60, -196, 0), new(-46, -262, 0), new(46, -262, 0), new(60, -196, 0), 11, 0x1a1c1e | Soft, 30, 12);
        foreach (int k in (int[])[-1, 1])
        {
            int g = m.V.Count; m.Knob(new(0, 0, -20), 44, 20, 0x17181a | Soft, false, 40); m.Pump(new(0, 0, 0), 43, 16); // the cushion, and the cup with its ring
            m.Turn(g, Matrix4x4.CreateScale(1, 1.14f, 1) * Matrix4x4.CreateRotationY(k * (MathF.PI / 2 - .16f)) * Matrix4x4.CreateTranslation(k * 78, -104, 0));
            m.Box(k * 84, -146, 0, 9, 30, 22, Trim, 3);
        }
        m.Tube(new(-84, -78, 22), new(-84, -52, 50), new(-74, -44, 62), new(-52, -44, 62), 3.2f, 0x202225 | Soft, 18, 8); m.Box(-48, -44, 62, 20, 9, 9, 0x141517 | Soft, 3);
    }

    static void Mic(Mesh m)
    {
        Upright(m, default, 44, 9, Trim); Upright(m, new(0, -9, 0), 7, 62, Trim); Upright(m, new(0, -68, 0), 28, 52, Body);
        Upright(m, new(0, -120, 0), 28.4f, 7, 0xffffff, true); Upright(m, new(0, -127, 0), 28, 56, 0x565c60 | Metal); m.Dome(new(0, -183, 0), 28, 0x565c60 | Metal);
        for (int i = 0; i < 9; i++) Upright(m, new(0, -131 - i * 6, 0), 28.8f, 1.8f, 0x1d1f21); // its grille
        int g = m.V.Count; m.Knob(default, 9, 8, Trim, false, 24); m.Turn(g, Matrix4x4.CreateTranslation(0, -96, 27));
    }
}
