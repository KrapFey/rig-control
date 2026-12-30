using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using RigControl.Core;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace RigControl.Scene;

/// <summary>What's printed on keys, in one texture: 11 by 11 fields, so that a corner is an exact step of 1/255.</summary>
static class Legends
{
    const int Side = 1020, Across = 11, Field = Step * 4; public const int Step = 23;
    static readonly Dictionary<string, string> Above = new()
    {
        ["1"] = "!", ["2"] = "@", ["3"] = "#", ["4"] = "$", ["5"] = "%", ["6"] = "^", ["7"] = "&", ["8"] = "*", ["9"] = "(", ["0"] = ")", ["-"] = "_", ["="] = "+", ["["] = "{", ["]"] = "}", ["\\"] = "|", [";"] = ":", ["'"] = "\"", [","] = "<", ["."] = ">", ["/"] = "?", ["`"] = "~",
    };
    /// <summary>Numpad keys have no second character; they're the same labels with a space before.</summary>
    public static string Of(KeyCap k) => k.Hid is >= 0x54 and <= 0x63 && k.Label.Length == 1 ? " " + k.Label : k.Label == "Space" ? "" : k.Label;

    static readonly string[] All = [.. Enum.GetValues<KeySize>().SelectMany(KeyCap.Layout).Select(Of).Where(t => t != "").Distinct().Take(Across * Across)];
    public static (int U, int V) Cell(string text) { int i = Math.Max(0, Array.IndexOf(All, text)); return (i % Across * Step, i / Across * Step); }

    public static ID3D11ShaderResourceView Build(ID3D11Device dev)
    {
        using var b = new Bitmap(Side, Side, PixelFormat.Format32bppArgb); using (var g = Graphics.FromImage(b))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAlias; using var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip };
            for (int i = 0; i < All.Length; i++)
            {
                var text = All[i].TrimStart(); float x = i % Across * Field + Field / 2f, y = i / Across * Field;
                void Say(string t, float px, float at)
                {
                    using var f = new Font("Segoe UI Semibold", px, GraphicsUnit.Pixel); float w = g.MeasureString(t, f, 1000, fmt).Width;
                    using var fits = new Font("Segoe UI Semibold", px * Math.Min(1, (Field - 8) / w), GraphicsUnit.Pixel); g.DrawString(t, fits, Brushes.White, new PointF(x, y + at), fmt);
                }
                if (Above.TryGetValue(All[i], out var over)) { Say(over, 34, 24); Say(text, 34, 64); }
                else if (text.Length == 1) Say(text, text[0] is >= '←' and <= '↓' ? 50 : 44, 36); else Say(text, 28, 36);
            }
        }
        var data = b.LockBits(new(0, 0, Side, Side), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb); var argb = new int[Side * Side]; Marshal.Copy(data.Scan0, argb, 0, argb.Length); b.UnlockBits(data);
        var level = Array.ConvertAll(argb, c => (byte)(c >>> 24)); var levels = new List<(byte[] Bytes, int W)>();
        for (int w = Side; ; w /= 2)
        {
            levels.Add((level, w)); if (w < 100) break; // smaller ones would mix the fields
            int n = w / 2; var half = new byte[n * n]; for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) half[y * n + x] = (byte)((level[y * 2 * w + x * 2] + level[y * 2 * w + x * 2 + 1] + level[(y * 2 + 1) * w + x * 2] + level[(y * 2 + 1) * w + x * 2 + 1]) / 4);
            level = half;
        }
        var pins = levels.Select(l => GCHandle.Alloc(l.Bytes, GCHandleType.Pinned)).ToArray();
        try
        {
            using var tex = dev.CreateTexture2D(new Texture2DDescription(Format.R8_UNorm, Side, Side, 1, (uint)levels.Count, BindFlags.ShaderResource, ResourceUsage.Immutable), [.. levels.Select((l, i) => new SubresourceData(pins[i].AddrOfPinnedObject(), (uint)l.W))]);
            return dev.CreateShaderResourceView(tex);
        }
        finally { foreach (var p in pins) p.Free(); }
    }
}
