using System.Numerics;
using RigControl.Core;

namespace RigControl.Scene;

/// <summary>Devices beside the PC as simple shapes of their kind, never a replica: what they look like and where their parts are. They stand on y 0 (up is negative), their front towards +z.</summary>
static class Desk
{
    /// <summary>Width, height, depth.</summary>
    public static Vector3 Size(DeviceLook of) => of.Type switch
    {
        RgbDeviceType.Keyboard => Keyboard.Size(of), RgbDeviceType.Keypad => new(168, 64, 104), RgbDeviceType.Mouse => new(80, 48, 144), RgbDeviceType.Mousemat => of.Extended ? new(520, 6, 190) : new(250, 6, 210),
        RgbDeviceType.Headset => new(224, 236, 150), RgbDeviceType.HeadsetStand => new(224, 306, 150), RgbDeviceType.Microphone => new(92, 212, 92), RgbDeviceType.Gamepad => new(192, 56, 122), RgbDeviceType.Light => new(112, 130, 112),
        RgbDeviceType.Speaker => new(104, 180, 110), RgbDeviceType.Monitor => new(400, 288, 112), RgbDeviceType.Laptop => new(330, 214, 240), RgbDeviceType.Webcam => new(112, 126, 80), RgbDeviceType.Earbuds => new(132, 78, 132), RgbDeviceType.Chair => new(190, 330, 190), _ => new(110, 40, 90),
    };

    /// <summary>Flat things lie in front of the case, tall ones stand beside it.</summary>
    static bool Tall(DeviceLook t) => Size(t).Y > 60;

    /// <summary>Where each device stands, on the floor at height y: the mouse on its pad, no two in one place.</summary>
    public static Vector3[] Arrange(IReadOnlyList<DeviceLook> of, float left, float right, float y)
    {
        var at = new Vector3[of.Count]; const float Gap = 26, Front = 352;
        int pad = of.ToList().FindIndex(l => l.Type == RgbDeviceType.Mousemat), mouse = pad < 0 ? -1 : of.ToList().FindIndex(l => l.Type == RgbDeviceType.Mouse);
        static int Order(RgbDeviceType t) => t switch { RgbDeviceType.Gamepad => 0, RgbDeviceType.Keyboard => 1, RgbDeviceType.Keypad => 2, RgbDeviceType.Mousemat => 3, RgbDeviceType.Mouse => 4, _ => 5 };
        var low = Enumerable.Range(0, of.Count).Where(i => !Tall(of[i]) && i != mouse).OrderBy(i => Order(of[i].Type)).ToList();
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
    public static IReadOnlyDictionary<string, Vector3> Parts(DeviceLook of) => of.Type switch
    {
        RgbDeviceType.Mouse => new Dictionary<string, Vector3> { ["left"] = new(-20, -36, -46), ["right"] = new(20, -36, -46), ["wheel"] = new(0, -46, -36), ["dpi"] = new(0, -49, -6), ["side"] = new(-39, -24, -4), ["sensor"] = new(0, 0, -4), ["light"] = new(-34, -6, 44), ["power"] = new(10, -44, 34), ["cable"] = new(0, -20, -68) },
        RgbDeviceType.Keyboard => Keyboard.Parts(of),
        RgbDeviceType.Keypad => new Dictionary<string, Vector3> { ["keys"] = new(-24, -24, 4), ["screen"] = new(24, -26, -40), ["light"] = new(-40, -20, 60), ["power"] = new(30, -16, -82), ["cable"] = new(12, -16, -84) },
        RgbDeviceType.Headset or RgbDeviceType.HeadsetStand => Headphones.Parts(of.Type == RgbDeviceType.HeadsetStand),
        RgbDeviceType.Microphone => new Dictionary<string, Vector3> { ["mic"] = new(0, -176, 26), ["dial"] = new(0, -96, 36), ["sound"] = new(18, -78, 20), ["light"] = new(20, -124, 20), ["power"] = new(0, -14, 30) },
        RgbDeviceType.Laptop => new Dictionary<string, Vector3> { ["screen"] = new(0, -140, -86), ["keys"] = new(0, -14, 0), ["light"] = new(-90, -14, 10), ["power"] = new(150, -8, 60), ["cpu"] = new(-40, -17, -36), ["fans"] = new(-158, -8, -60) },
        RgbDeviceType.Gamepad => new Dictionary<string, Vector3> { ["sticks"] = new(34, -50, 16), ["keys"] = new(62, -41, -18), ["side"] = new(62, -41, -18), ["left trigger"] = new(-62, -24, -52), ["right trigger"] = new(62, -24, -52), ["dpad"] = new(-62, -42, -18), ["cable"] = new(0, -26, -56), ["motor"] = new(-66, -14, 40), ["light"] = new(0, -41, -22), ["power"] = new(0, -34, 34) },
        RgbDeviceType.Monitor => new Dictionary<string, Vector3> { ["screen"] = new(-60, -190, 10), ["sound"] = new(120, -70, 9), ["light"] = new(0, -60, 10), ["power"] = new(150, -62, 9) },
        RgbDeviceType.Speaker => new Dictionary<string, Vector3> { ["sound"] = new(0, -62, 56), ["light"] = new(0, -138, 56), ["power"] = new(40, -8, 52) },
        RgbDeviceType.Webcam => new Dictionary<string, Vector3> { ["screen"] = new(0, -104, 32), ["mic"] = new(38, -104, 22), ["light"] = new(-38, -104, 22), ["power"] = new(0, -8, 30) },
        RgbDeviceType.Earbuds => new Dictionary<string, Vector3> { ["sound"] = new(-34, -46, 40), ["mic"] = new(34, -4, 46), ["light"] = new(0, -20, 18), ["power"] = new(44, -18, 2) },
        RgbDeviceType.Chair => new Dictionary<string, Vector3> { ["motor"] = new(0, -210, -40), ["sound"] = new(44, -290, -48), ["light"] = new(-60, -180, -34), ["power"] = new(70, -100, 40) },
        _ => new Dictionary<string, Vector3> { ["body"] = new(0, -34, 0), ["light"] = new(0, -Size(of).Y * .6f, Size(of).Z * .4f), ["power"] = new(0, -Size(of).Y * .3f, Size(of).Z * .4f) },
    };

    /// <summary>Lights the device throws on what's around it: along its row of colours, from where, how strong.</summary>
    public static IEnumerable<(float U, Vector3 At, float Strength)> Lamps(DeviceLook of)
    {
        var s = Size(of); var t = of.Type;
        if (t is RgbDeviceType.Keyboard or RgbDeviceType.Laptop) foreach (float u in (float[])[.12f, .5f, .88f]) yield return (u, new((u - .5f) * s.X, -34, 34), .5f);
        else if (t is RgbDeviceType.Mousemat) { yield return (.0f, new(s.X * .5f, -14, 0), .32f); yield return (.5f, new(-s.X * .5f, -14, 0), .32f); }
        else if (Tall(of)) yield return (.5f, new(0, -s.Y * .5f, s.Z * .7f), .6f);
        else yield return (.5f, new(0, -s.Y - 12, s.Z * .3f), .42f);
    }

    public static void Build(Mesh m, DeviceLook of, Vector3 at, int part, bool keyRows)
    {
        int from = m.V.Count; m.Part = part; var s = Size(of);
        switch (of.Type)
        {
            case RgbDeviceType.Keyboard: Keyboard.Build(m, of, keyRows); break;
            case RgbDeviceType.Keypad: Gear.Keypad(m, s); break;
            case RgbDeviceType.Mouse: Gear.Mouse(m); break;
            case RgbDeviceType.Mousemat: Gear.Mat(m, s); break;
            case RgbDeviceType.Headset or RgbDeviceType.HeadsetStand: Headphones.Build(m, of); break;
            case RgbDeviceType.Earbuds: Headphones.Buds(m); break;
            case RgbDeviceType.Microphone: Gear.Mic(m); break;
            case RgbDeviceType.Gamepad: Gear.Gamepad(m); break;
            case RgbDeviceType.Light: Gear.Lamp(m); break;
            case RgbDeviceType.Speaker: Gear.Speaker(m); break;
            case RgbDeviceType.Monitor: Gear.Monitor(m); break;
            case RgbDeviceType.Laptop: Gear.Laptop(m); break;
            case RgbDeviceType.Webcam: Gear.Webcam(m); break;
            case RgbDeviceType.Chair: Gear.Chair(m); break;
            default: Gear.Hub(m); break;
        }
        m.Turn(from, Matrix4x4.CreateTranslation(at)); m.Part = 0;
    }
}
