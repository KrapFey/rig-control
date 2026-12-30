using System.Numerics;
using RigControl.Core;

namespace RigControl.Scene;

/// <summary>A keyboard with the keys it really has: their sizes and rows, caps that are higher and lean more towards the back, light under and through each.</summary>
static class Keyboard
{
    const int Metal = Mesh.Metal, Gloss = Mesh.Gloss, Soft = Mesh.Soft, Cap = 0x1b1c1e; // Cap: the shader's too
    /// <summary>One key's width, 19 mm.</summary>
    public const float Unit = 21.8f;
    const float Side = 8, Front = 8, Back = 10, Lean = .062f, Plate = 11, RestDeep = 82;

    static (float W, float H) Keys(DeviceLook k) => ((float)k.Keys.Max(x => x.Cap.X + x.Cap.W) * Unit, (float)k.Keys.Max(x => x.Cap.Y + x.Cap.H) * Unit);
    static float Deep(DeviceLook k) => Keys(k).H + Front + Back;
    public static Vector3 Size(DeviceLook k) => new(Keys(k).W + Side * 2, 32, Deep(k) + (k.Rest ? RestDeep : 0));
    /// <summary>The middle of the keyboard itself, from the middle of it with its rest.</summary>
    static float Z0(DeviceLook k) => k.Rest ? -RestDeep / 2 : 0;
    static Matrix4x4 Tilt(DeviceLook k) => Matrix4x4.CreateRotationX(Lean) * Matrix4x4.CreateTranslation(0, -Deep(k) / 2 * MathF.Sin(Lean) - 1, Z0(k));

    // how high a row's caps are and how they lean, from the back: the function keys, then the rows of the letters
    static (float High, float Lean) Row(DeviceLook k, int row) => (row + (k.Size is KeySize.Percent60 or KeySize.Percent65 ? 1 : 0)) switch { 0 => (12.4f, .13f), 1 => (12.2f, .11f), 2 => (10.8f, .05f), 3 => (10.2f, 0), 4 => (10.4f, -.07f), _ => (10.8f, -.1f) };

    /// <summary>The four corners of a key's top, on the desk.</summary>
    public static Vector3[] Top(DeviceLook k, DeviceLook.Placed key)
    {
        var (w, h) = Keys(k); var c = key.Cap; var turn = Tilt(k); float z = Row(k, key.Row).High + Plate, x0 = (float)c.X * Unit - w / 2 + 1, x1 = x0 + (float)c.W * Unit - 2, y0 = (float)c.Y * Unit - Deep(k) / 2 + Back + 1, y1 = y0 + (float)c.H * Unit - 2;
        return new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1) }.Select(p => Vector3.Transform(new(p.Item1, -z + 2, p.Item2), turn)).ToArray();
    }
    /// <summary>Where the screen and the wheel are, right of the function keys.</summary>
    static Vector3 Corner(DeviceLook k, float x) => Vector3.Transform(new(x, -Plate - 4, -Deep(k) / 2 + Back + Unit / 2), Tilt(k));
    static float Right(DeviceLook k) => Keys(k).W / 2;

    public static Dictionary<string, Vector3> Parts(DeviceLook k)
    {
        var s = Size(k); Vector3 At(byte hid) { var key = k.Keys.FirstOrDefault(x => x.Cap.Hid == hid); return key.Cap is null ? new(0, -24, 0) : Top(k, key).Aggregate((a, b) => a + b) / 4; }
        return new() { ["keys"] = At(0x07), ["screen"] = Corner(k, Right(k) - (k.Screen ? 58 : 20)), ["wheel"] = Corner(k, Right(k) - 9), ["light"] = At(0x06), ["power"] = new(s.X * .3f, -20, -s.Z / 2), ["cable"] = new(-s.X * .2f, -16, -s.Z / 2) };
    }

    /// <param name="rows">Its keys have rows of lights of their own; else they take theirs from its one row, by where they are.</param>
    public static void Build(Mesh m, DeviceLook k, bool rows)
    {
        int all = m.V.Count, own = m.Part; var (w, h) = Keys(k); float deep = Deep(k), wide = w + Side * 2;
        // the tray, and the plate the keys stand on
        int g = m.V.Count; m.Form(Mesh.Rounded(wide, deep, 7), [(4, 0), (1, 1.5f), (0, 4), (0, 8)], 0x17181a, top: false, bottom: true); m.Form(Mesh.Rounded(wide, deep, 7), [(0, 8), (0, 9.8f), (.5f, 10.7f), (1.4f, Plate)], 0x3a3e42 | Metal); m.Stand(g, default);
        foreach (var key in k.Keys)
        {
            var c = key.Cap; float kw = (float)c.W * Unit - 1.7f, kh = (float)c.H * Unit - 1.7f; var (high, lean) = Row(k, key.Row); g = m.V.Count;
            m.Part = rows ? PcModel.KeyRow + key.Row : own; int light = rows ? key.Column : (int)MathF.Round((float)((c.X + c.W / 2) * Unit) / w * 31);
            m.Spill(kw, kh, .8f, Plate + .15f, light); int cap = m.V.Count;
            m.Form(Mesh.Rounded(kw, kh, 2.2f, 3), [(0, 1.6f), (.35f, 3), (2.4f, high - 2), (3, high - .7f), (4, high)], Cap, hollow: c.Hid == 0x2C ? 0 : .22f);
            if (Legends.Of(c) is { Length: > 0 } text) m.Legend(text, 12.2f, high + .06f, light);
            m.Turn(cap, Matrix4x4.CreateRotationX(lean) * Matrix4x4.CreateTranslation(0, 0, Plate));
            m.Stand(g, new((float)(c.X + c.W / 2) * Unit - w / 2, 0, (float)(c.Y + c.H / 2) * Unit - deep / 2 + Back));
        }
        m.Part = own; float back = -deep / 2 + Back + Unit / 2, right = w / 2;
        if (k.Screen)
        {
            float x = k.Size == KeySize.Full ? right - 57 : right - 30, sw = k.Size == KeySize.Full ? 54 : 34; if (k.Size != KeySize.Full) x = right - 38;
            g = m.V.Count; m.Form(Mesh.Rounded(sw, 20, 2.5f), [(0, Plate - 1), (0, Plate + 2.4f), (.8f, Plate + 3.2f)], 0x0b0c0d | Gloss); m.Display(sw - 6, (sw - 6) * 40 / 128, Plate + 3.3f); m.Stand(g, new(x, 0, back));
        }
        if (k.Wheel)
        {
            // a ribbed metal roller, half sunk, and the key for playing and pausing beside it
            float x = right - 7; g = m.V.Count; m.Form(Mesh.Rounded(15, 20, 3), [(0, Plate - 1), (0, Plate + .5f)], 0x0d0e0f); m.Stand(g, new(x, 0, back));
            g = m.V.Count; m.Form([.. Enumerable.Range(0, 48).Select(i => new Vector2(MathF.Cos(i * MathF.Tau / 48), MathF.Sin(i * MathF.Tau / 48)) * (i % 2 == 0 ? 7.6f : 7))], [(1, -5.5f), (0, -4.7f), (0, 4.7f), (1, 5.5f)], 0x9aa0a4 | Metal, bottom: true);
            m.Turn(g, Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(x, -Plate - .5f, back));
            if (k.Size == KeySize.Full) { g = m.V.Count; m.Form(Mesh.Oval(5, 5, 28), [(0, Plate), (0, Plate + 2.6f), (.8f, Plate + 3.4f)], 0x2a2c2f | Gloss, hollow: .2f); m.Stand(g, new(x - 15, 0, back)); }
        }
        m.Turn(all, Tilt(k));
        // feet, cable, and the rest for the wrists
        foreach (int q in (int[])[-1, 1]) m.Box(q * (wide / 2 - 44), -4, Z0(k) - deep / 2 + 16, 34, 8, 9, 0x101112 | Soft, 1.5f);
        float away = Z0(k) - deep / 2; m.Box(-wide * .2f, -13, away - 2, 14, 7, 10, 0x141517 | Soft, 2); m.Tube(new(-wide * .2f, -13, away), new(-wide * .2f, -12, away - 34), new(-wide * .2f - 16, -3, away - 40), new(-wide * .2f - 30, -3, away - 96), 2.6f, 0x17181a | Soft);
        if (k.Rest)
        {
            g = m.V.Count; m.Form(Mesh.Rounded(wide, RestDeep - 4, 9), [(2, 0), (0, 2), (0, 9), (1.5f, 12), (5, 14), (12, 15)], 0x1d1e20 | Soft); m.Stand(g, new(0, 0, Z0(k) + deep / 2 + RestDeep / 2 + 1));
        }
    }
}
