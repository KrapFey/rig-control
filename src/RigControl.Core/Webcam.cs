using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace RigControl.Core;

/// <summary>
/// Any webcam: picture and lens settings through Windows' camera driver, without starting the camera. A Razer Kiyo also
/// has its own (HDR, field of view, noise reduction…) in packets known from UnSynapsed (MIT), which only simulated them.
/// </summary>
static class Webcam
{
    /// <summary>One request to the camera driver: what's asked, and a buffer it's answered in (or that's set). The bytes used, or -1.</summary>
    internal delegate int Request(byte[] ask, byte[] data);

    static readonly Guid Picture = new("C6E13360-30AC-11D0-A18C-00A0C9118956"), Lens = new("C6E13370-30AC-11D0-A18C-00A0C9118956"),
        Topology = new("720D4AC0-7533-11D0-A5D6-28DB04C10000"), Special = new("941C7AC0-C559-11D0-8A2B-00A0C9255AC1"), Kiyo = new("23E49ED0-1178-4F31-AE52-D2FB8A8D3B48");
    const int GetIt = 1, SetIt = 2, Supported = 0x200, Node = 0x10000000;

    public static List<IPeripheral> FindAll()
    {
        var found = new List<IPeripheral>();
        foreach (var path in DeviceInterfaces.List(DeviceInterfaces.Camera))
            try
            {
                string name = "Webcam";
                using (var info = DeviceInterfaces.Info(path))
                    if ((info?.GetValue("FriendlyName") ?? info?.GetValue("DeviceDesc")) is string s) name = s[(s.LastIndexOf(';') + 1)..];
                var ids = Regex.Match(path, "vid_1532&pid_([0-9a-f]{4})", RegexOptions.IgnoreCase);
                SafeFileHandle? handle = null;
                IDisposable? Open() => (handle = DeviceInterfaces.Open(path, false)).IsInvalid ? null : handle;
                int Ask(byte[] ask, byte[] data) => handle is { IsClosed: false } h && DeviceIoControl(h, 0x2F0003 /* IOCTL_KS_PROPERTY */, ask, ask.Length, data, data.Length, out int n, IntPtr.Zero) ? n : -1;
                var camera = Create(string.Join('/', ["camera", .. path.Split('#')[1..3]]), name, ids.Success ? Convert.ToInt32(ids.Groups[1].Value, 16) : 0, Ask, Open);
                if (camera is not null) found.Add(camera);
            }
            catch (Exception e) { AppConfig.Log?.Invoke($"webcam: {e.Message}"); }
        return found;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputLength, byte[] output, int outputLength, out int returned, IntPtr overlapped);

    static byte[] Property(Guid set, int id, int flags, int length)
    {
        var b = new byte[length];
        set.TryWriteBytes(b);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16), id);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(20), flags);
        return b;
    }
    static int Int(byte[] b, int at) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at));

    /// <summary>Null when the camera has nothing to set (virtual ones, mostly).</summary>
    internal static ExtrasDevice? Create(string key, string name, int razerPid, Request ask, Func<IDisposable?> open)
    {
        var extras = new List<RazerExtra>();
        using (var first = open())
        {
            if (first is null) return null;
            foreach (var (set, id, group, label, auto) in new[]
            {
                (Picture, 0, "Picture", "Brightness", ""), (Picture, 1, "Picture", "Contrast", ""), (Picture, 3, "Picture", "Saturation", ""), (Picture, 2, "Picture", "Hue", ""),
                (Picture, 4, "Picture", "Sharpness", ""), (Picture, 5, "Picture", "Gamma", ""), (Picture, 7, "Picture", "White balance", "Automatic white balance"),
                (Picture, 8, "Exposure", "Backlight compensation", ""), (Lens, 4, "Exposure", "Exposure", "Automatic exposure"), (Picture, 9, "Exposure", "Gain", ""),
                (Lens, 6, "Lens", "Focus", "Automatic focus"), (Lens, 3, "Lens", "Zoom", ""), (Lens, 0, "Lens", "Pan", ""), (Lens, 1, "Lens", "Tilt", ""),
            }) extras.AddRange(Standard(ask, set, id, group, label, auto));
            if (Get(ask, Lens, 19) is not null)
                extras.Add(new(new() { Id = "lowLight", Group = "Exposure", Label = "Slow down in low light (brighter, fewer frames)" }, () => Get(ask, Lens, 19) is { value: 0 or 1 } r ? r.value : null, v => Set(ask, Lens, 19, v, 2)));
            if (Get(ask, Picture, 13) is not null)
                extras.Add(new(new() { Id = "flicker", Group = "Exposure", Label = "Against flickering lamps", Choices = ["Off", "50 Hz", "60 Hz", "Automatic"] },
                    () => Get(ask, Picture, 13) is { } r ? r.value is >= 0 and <= 3 ? r.value : -1 : null, v => Set(ask, Picture, 13, v, 2)));
            if (KiyoNode(ask) is int node) extras.AddRange(KiyoExtras(razerPid, p => KiyoSend(ask, node, p)));
        }
        return extras.Count == 0 ? null : new(key, name, "Webcam", razerPid != 0 ? "Windows camera controls · data from UnSynapsed" : "Windows camera controls", [.. extras]) { Session = open, Fresh = 10 };
    }

    // KSPROPERTY (24 bytes), value, flags (1 automatic, 2 set by hand), which of the two it can.
    static (int value, int flags, int can)? Get(Request ask, Guid set, int id)
    {
        var data = new byte[36];
        return ask(Property(set, id, GetIt, 36), data) >= 36 ? (Int(data, 24), Int(data, 28), Int(data, 32)) : null;
    }

    static void Set(Request ask, Guid set, int id, int value, int flags)
    {
        var data = Property(set, id, SetIt, 36);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(24), value);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(28), flags);
        ask(data, [.. data]);
    }

    /// <summary>A slider with the range the camera gives, and before it a switch to let the camera decide, if it can.</summary>
    static IEnumerable<RazerExtra> Standard(Request ask, Guid set, int id, string group, string label, string auto)
    {
        // A description (40 bytes), a list's heading (16), then step, reserved, lowest and highest.
        var range = new byte[256];
        if (Get(ask, set, id) is not { } now || ask(Property(set, id, Supported, 36), range) < 72 || Int(range, 40) != 2) yield break;
        int step = Math.Max(1, Int(range, 56)), min = Int(range, 64), max = Int(range, 68);
        if (max <= min) yield break;
        string key = (set == Lens ? "lens" : "picture") + id;
        bool canAuto = auto != "" && (now.can & 3) == 3;
        if (canAuto)
            yield return new(new() { Id = key + "auto", Group = group, Label = auto }, () => Get(ask, set, id) is { } r ? r.flags & 1 : null,
                v => { if (Get(ask, set, id) is { } r) Set(ask, set, id, r.value, v == 1 ? 1 : 2); });
        yield return new(new() { Id = key, Group = group, Label = label, Min = min, Max = max }, () => Get(ask, set, id) is { } r && !(canAuto && (r.flags & 1) != 0) ? r.value : null,
            v => Set(ask, set, id, Math.Min(max, min + (v - min + step / 2) / step * step), 2));
    }

    // ---- Razer Kiyo: 8-byte packets through its extension unit ----

    static byte[] NodeProperty(Guid set, int id, int flags, int node)
    {
        var b = Property(set, id, flags | Node, 32);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(24), node);
        return b;
    }

    /// <summary>The place of Razer's unit among the camera's parts, or null.</summary>
    static int? KiyoNode(Request ask)
    {
        var parts = new byte[8 + 16 * 128];
        if (ask(Property(Topology, 1, GetIt, 24), parts) < 8) return null;
        for (int i = 0; i < Math.Min(128, Int(parts, 4)); i++)
        {
            var info = new byte[128];
            if (new Guid(parts.AsSpan(8 + i * 16, 16)) == Special && ask(NodeProperty(Kiyo, 0, GetIt, i), info) >= 18 && new Guid(info.AsSpan(0, 16)) == Kiyo) return i;
        }
        return null;
    }

    static byte[]? KiyoSend(Request ask, int node, byte[] packet)
    {
        var data = new byte[8];
        packet.CopyTo(data, 0);
        if (ask(NodeProperty(Kiyo, 1, SetIt, node), data) < 0) return null;
        Thread.Sleep(10);
        var reply = new byte[8];
        return ask(NodeProperty(Kiyo, 2, GetIt, node), reply) == 8 && reply[0] == 0 ? reply : null;
    }

    internal static List<RazerExtra> KiyoExtras(int pid, Func<byte[], byte[]?> send)
    {
        const int Pro = 0x0E05, Ultra = 0x0E08, V2Pro = 0x0E0A, V2 = 0x0E0B, V2X = 0x0E0C;
        var list = new List<RazerExtra>();
        // Codes: what the camera calls each choice. Its answer to `query` has it at `at`; `write` gets the code and that whole answer.
        void Add(string id, string group, string label, string[] names, byte[] codes, byte[] query, int at, Func<byte, byte[], byte[]> write) =>
            list.Add(new(new() { Id = "kiyo" + id, Group = group, Label = label, Choices = names }, () => send(query) is { } r ? Array.IndexOf(codes, r[at]) : null,
                v => { if (send(query) is { } r) send(write(codes[v], r)); }));
        byte[] onOff = [0, 1], settings = [0xC0, 3, 0x11];

        if (pid is Pro or Ultra or V2Pro or V2)
            Add("Hdr", "Picture", "HDR", [], onOff, settings, 3, (v, _) => pid == V2Pro ? [0xA0, 1, v] : [0xFF, 2, v]);
        if (pid is Ultra or V2Pro or V2)
        {
            Add("HdrMode", "Picture", "HDR for", ["Dark rooms", "Bright rooms"], onOff, settings, 4, (v, _) => pid == V2Pro ? [0xA0, 0x15, 1, v] : [0xFF, 7, v]);
            Add("Tracking", "Lens", "Autofocus", ["Responsive", "Passive"], onOff, settings, 5, (v, _) => pid == V2Pro ? [0xA0, 0x18, v] : [0xFF, 6, v]);
        }
        if (pid == Ultra) Add("Lens", "Lens", "Straighten lens distortion", [], onOff, settings, 2, (v, _) => [0xFF, 1, v, 3]);
        if (pid == Pro) // it answers 1 for both narrower ones
            list.Add(new(new() { Id = "kiyoView", Group = "Lens", Label = "Field of view", Choices = ["Wide", "Medium", "Narrow"] }, () => send(settings) is { } r ? r[2] == 0 ? 0 : -1 : null,
                v => { send([0xFF, 1, 0, 3, (byte)v]); if (v != 0) send([0xFF, 1, 1, 3, (byte)v]); }));
        if (pid is Ultra or V2)
        {
            Add("FocusMode", "Lens", "Focus on", ["Anything", "Faces"], onOff, [0xC0, 10], 2, (v, r) => [0xC0, 10, 1, v, 0, 0, 0, r[7]]);
            Add("FocusLight", "Lens", "Focus for lighting that's", ["Ordinary", "Stylized"], onOff, [0xC0, 10], 7, (v, r) => [0xC0, 10, 1, r[2], 0, 0, 0, v]);
        }
        if (pid == V2X)
        {
            Add("FocusMode", "Lens", "Focus on", ["Anything", "Faces"], [1, 0], [14], 2, (v, _) => [0x2E, 0, v]);
            Add("Mirror", "Picture", "Mirror", [], onOff, [9], 2, (v, _) => [0x29, 0, v]);
            Add("Noise2", "Picture", "2D noise reduction", [], onOff, [8], 2, (v, r) => [0x28, 0, v, r[3]]);
            Add("Noise3", "Picture", "3D noise reduction", [], onOff, [8], 3, (v, r) => [0x28, 0, r[2], v]);
            Add("Meter", "Exposure", "Measure light", ["On average", "In the centre", "On the face"], [2, 1, 3], [5], 2, (v, _) => [0x25, 0, v]);
        }
        if (pid is Ultra or V2 or V2Pro)
        {
            byte[] Query(byte id, byte mode) => pid == V2Pro ? [0xA0, id, mode] : [0xC0, 14, id, mode];
            byte[] Write(byte id, byte v) => pid == V2Pro ? [0xA0, id, v] : [0xC0, 14, id, v];
            void One(string name, string group, string label, string[] names, byte[] codes, byte id, byte mode) => Add(name, group, label, names, codes, Query(id, mode), 3, (v, _) => Write(id, v));
            One("Mirror", "Picture", "Mirror", [], onOff, (byte)(pid == V2Pro ? 7 : 3), 2);
            if (pid != V2Pro) One("Noise2", "Picture", "2D noise reduction", [], onOff, 2, 2);
            One("Noise3", "Picture", "3D noise reduction", [], onOff, (byte)(pid == V2Pro ? 6 : 1), 2);
            One("Meter", "Exposure", "Measure light", ["On average", "In the centre", "On the face"], [0, 1, 5], (byte)(pid == V2Pro ? 8 : 4), (byte)(pid == V2Pro ? 15 : 16));
            // Thirds of a stop on the V2 Pro, brightest first; tenths, 30 being none, on the others.
            int[] stops = pid == V2Pro ? [30, 27, 23, 20, 17, 13, 10, 7, 3, 0, -3, -7, -10, -13, -17, -20, -23, -27, -30] : [.. Enumerable.Range(pid == Ultra ? -10 : -30, pid == Ultra ? 41 : 61).Reverse()];
            Add("Compensation", "Exposure", "Exposure compensation", [.. stops.Select(s => FormattableString.Invariant($"{s / 10.0:+0.0;-0.0;0} EV"))],
                [.. stops.Select((s, i) => (byte)(pid == V2Pro ? i : s + 30))], pid == V2Pro ? [0xA0, 0x14, 0] : [0xC0, 14, 6, 0], 3, (v, _) => pid == V2Pro ? [0xA0, 0x14, 1, v] : [0xC0, 14, 5, v]);
        }
        return list;
    }
}
