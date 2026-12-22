using System.Runtime.InteropServices;
using System.Text;

namespace RigControl.Core;

/// <summary>
/// Brightness and contrast of any monitor that takes commands over its video cable (DDC/CI), and the picture settings of
/// a Razer Raptor 27 (from UnSynapsed, MIT, which only simulated it). All are also on the monitor's own buttons, and kept there.
/// </summary>
static class DesktopMonitor
{
    /// <summary>One value of the monitor's, by its number in the VESA list: now and highest, or null when it hasn't got it.</summary>
    internal interface IVcp : IDisposable
    {
        (int now, int max)? Get(byte code);
        void Set(byte code, int value);
    }

    public static List<IPeripheral> FindAll()
    {
        var found = new List<IPeripheral>();
        foreach (var path in Attached().Select(a => a.path).Distinct())
        {
            var part = path.Split('#'); // \\?\DISPLAY#AOC2702#5&1234#{…}
            if (part.Length < 3) continue;
            string name = part[1];
            using (var info = DeviceInterfaces.Info(path))
            using (var parameters = info?.OpenSubKey("Device Parameters"))
                if (parameters?.GetValue("EDID") is byte[] edid && EdidName(edid) is { Length: > 0 } n) name = n;
            if (Create($"monitor/{part[1]}/{part[2]}", name, part[1], () => Open(path)) is { } m) found.Add(m);
        }
        return found;
    }

    /// <summary>The model name in the monitor's own description of itself.</summary>
    internal static string? EdidName(byte[] edid)
    {
        for (int at = 54; at + 18 <= Math.Min(edid.Length, 126); at += 18)
            if (edid[at] == 0 && edid[at + 1] == 0 && edid[at + 3] == 0xFC) return Encoding.ASCII.GetString(edid, at + 5, 13).Split('\n')[0].Trim();
        return null;
    }

    /// <summary>Null when it doesn't answer (laptop screens, or DDC/CI switched off in its menu).</summary>
    internal static ExtrasDevice? Create(string key, string name, string model, Func<IVcp?> open)
    {
        IVcp? vcp = null;
        var extras = new List<RazerExtra>();
        RazerExtra Percent(string id, string label, byte code) => new(new() { Id = id, Group = "Picture", Label = label, Max = 100, Unit = " %", Live = true },
            () => vcp!.Get(code) is { max: > 0 } r ? Math.Clamp((int)Math.Round(r.now * 100.0 / r.max), 0, 100) : null,
            v => { if (vcp!.Get(code) is { max: > 0 } r) vcp.Set(code, (int)Math.Round(v * r.max / 100.0)); });
        RazerExtra Pick(string id, string group, string label, byte code, string[] names, int[] codes, Func<bool>? when = null) => new(new() { Id = id, Group = group, Label = label, Choices = names, Live = true },
            () => (when is null || when()) && vcp!.Get(code) is { } r ? Array.IndexOf(codes, r.now) : null, v => { if (when is null || when()) vcp!.Set(code, codes[v]); });
        using (vcp = open())
        {
            if (vcp is null) return null;
            if (vcp.Get(0x10) is { max: > 0 }) extras.Add(Percent("brightness", "Brightness", 0x10));
            if (vcp.Get(0x12) is { max: > 0 }) extras.Add(Percent("contrast", "Contrast", 0x12));
        }
        if (extras.Count == 0) return null;
        bool raptor = model is "RZR1400" or "RZR1401" or "RZR1402", raptorFast = model is "RZR1405" or "RZR1406" or "RZR1407";
        if (raptor || raptorFast)
        {
            // HDR and THX take over the picture; these then do nothing, and mustn't be sent.
            bool Free() => vcp!.Get(0xEC)?.now == 0 && (!raptorFast || vcp.Get(0xDD)?.now == 0);
            bool Custom() => Free() && vcp!.Get(0xDC)?.now == 16;
            extras.Add(Pick("gameMode", "Picture", "Game mode", 0xDC, ["Default", "FPS", "MMO", "Racing", "Streaming", "Custom"], [11, 12, 14, 13, 15, 16], Free));
            extras.Add(Pick("overdrive", "Picture", "Overdrive (custom mode)", 0xEB, ["Off", "Normal", "Fast"], [0, 1, 2], Custom));
            extras.Add(Pick("gamma", "Picture", "Gamma (custom mode)", 0x72, ["1.4", "1.8", "2.2"], [8, 4, 0], Custom));
            extras.Add(Pick("colour", "Picture", "Colour", 0x14, ["Normal", "Low blue light", "Warm", "Cool", "sRGB", "Custom"], [5, 12, 4, 8, 1, 11],
                () => Free() && (vcp!.Get(0xDC)?.now != 16 || !raptorFast || vcp.Get(0x5F)?.now == 2)));
            extras.Add(Pick("counter", "On the screen", "Refresh rate counter", 0xEE, ["Off", "Top left", "Top right", "Bottom left", "Bottom right"], [0, 1, 2, 3, 4]));
        }
        // ponytail: asked every ten minutes only, as it takes a while and some monitors stutter; a change with its own buttons shows late.
        return new(key, name, "Monitor", "DDC/CI (the video cable)", [.. extras]) { Session = () => vcp = open(), Fresh = 600 };
    }

    sealed class Vcp(IntPtr monitor) : IVcp
    {
        public (int now, int max)? Get(byte code) => GetVCPFeatureAndVCPFeatureReply(monitor, code, IntPtr.Zero, out uint now, out uint max) ? ((int)now, (int)max) : null;
        public void Set(byte code, int value)
        {
            SetVCPFeature(monitor, code, (uint)value);
            Thread.Sleep(70); // what the standard gives it to take the value in
        }
        public void Dispose() => DestroyPhysicalMonitor(monitor);
    }

    static IVcp? Open(string path)
    {
        var screens = Attached().Where(a => a.path == path).ToList();
        if (screens is not [var (_, screen)] || !GetNumberOfPhysicalMonitorsFromHMONITOR(screen, out uint n) || n != 1) return null; // mirrored: no telling which is which
        var one = new PhysicalMonitor[1];
        return GetPhysicalMonitorsFromHMONITOR(screen, 1, one) ? new Vcp(one[0].Handle) : null;
    }

    static List<(string path, IntPtr screen)> Attached()
    {
        var list = new List<(string, IntPtr)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (screen, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(screen, ref info)) return true;
            var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            for (uint i = 0; EnumDisplayDevices(info.Device, i, ref device, 1 /* interface paths */); i++)
                if ((device.State & 1) != 0) list.Add((device.Id, screen)); // active
            return true;
        }, IntPtr.Zero);
        return list;
    }

    delegate bool MonitorEnum(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    struct MonitorInfo { public int Size; public long Left, Right, WorkLeft, WorkRight; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
        public int State;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    struct PhysicalMonitor { public IntPtr Handle; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text; }

    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnum each, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice found, uint flags);
    [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);
    [DllImport("dxva2.dll", CharSet = CharSet.Unicode)] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] PhysicalMonitor[] found);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitor(IntPtr monitor);
    [DllImport("dxva2.dll")] static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr monitor, byte code, IntPtr type, out uint now, out uint max);
    [DllImport("dxva2.dll")] static extern bool SetVCPFeature(IntPtr monitor, byte code, uint value);
}
