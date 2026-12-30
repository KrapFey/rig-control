using System.Runtime.InteropServices;
using WinRT;

namespace RigControl.Scene;

/// <summary>What the 3D view needs from Windows itself.</summary>
static unsafe partial class Native
{
    public static void SetSwapChain(Microsoft.UI.Xaml.Controls.SwapChainPanel panel, nint swapChain)
    {
        var iid = new Guid("63aad0b8-7c24-40ff-85a8-640d944cc325"); // ISwapChainPanelNative of WinUI 3
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(((IWinRTObject)panel).NativeObject.ThisPtr, in iid, out var p));
        try { Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, int>)(*(void***)p)[3])(p, swapChain)); } finally { Marshal.Release(p); }
    }

    [LibraryImport("kernel32.dll")] public static partial nint CreateWaitableTimerExW(nint sec, nint name, uint flags, uint access);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetWaitableTimer(nint h, long* due, int period, nint cb, nint arg, int resume);
    [LibraryImport("kernel32.dll")] public static partial uint WaitForSingleObject(nint h, uint ms);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool CloseHandle(nint h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsIconic(nint h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowVisible(nint h);
    [LibraryImport("user32.dll")] private static partial nint GetWindow(nint h, uint cmd);
    [LibraryImport("user32.dll")] private static partial int GetWindowLongW(nint h, int i);
    [LibraryImport("user32.dll")] private static partial nint MonitorFromWindow(nint h, uint flags);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint h, uint attr, void* v, uint size);
    [LibraryImport("gdi32.dll")] private static partial nint CreateRectRgn(int l, int t, int r, int b);
    [LibraryImport("gdi32.dll")] private static partial int CombineRgn(nint dst, nint a, nint b, int mode);
    [LibraryImport("gdi32.dll")] private static partial int DeleteObject(nint h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(nint m, ref MONITORINFOEX i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string dev, int mode, byte* devmode);
    struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX { public int Size; public RECT Monitor, Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }

    /// <summary>How many times a second the window's screen refreshes.</summary>
    public static int RefreshRate(nint hwnd)
    {
        var mi = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfoW(MonitorFromWindow(hwnd, 2), ref mi)) return 60;
        var dm = stackalloc byte[220]; // DEVMODEW: dmSize at 68, frequency at 184
        new Span<byte>(dm, 220).Clear(); *(ushort*)(dm + 68) = 220;
        return EnumDisplaySettingsW(mi.Device, -1, dm) && *(int*)(dm + 184) is > 1 and var hz ? hz : 60; // 0 and 1 mean "the default"
    }

    /// <summary>True when minimised, hidden, on another virtual desktop, or when opaque windows above cover every pixel.</summary>
    public static bool Hidden(nint hwnd)
    {
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || Cloaked(hwnd)) return true;
        RECT r; if (DwmGetWindowAttribute(hwnd, 9, &r, 16) != 0) return false;
        nint left = CreateRectRgn(r.L, r.T, r.R, r.B); bool hidden = false;
        for (var w = GetWindow(hwnd, 3); w != 0 && !hidden; w = GetWindow(w, 3))
        {
            const int Layered = 0x80000, ClickThrough = 0x20; // these can be see-through, so they never count as covering
            if (!IsWindowVisible(w) || IsIconic(w) || (GetWindowLongW(w, -20) & (Layered | ClickThrough)) != 0 || Cloaked(w)) continue;
            RECT o; if (DwmGetWindowAttribute(w, 9, &o, 16) != 0) continue;
            nint over = CreateRectRgn(o.L, o.T, o.R, o.B); hidden = CombineRgn(left, left, over, 4 /* difference */) == 1 /* nothing left */; DeleteObject(over);
        }
        DeleteObject(left); return hidden;
    }
    static bool Cloaked(nint h) { int c = 0; return DwmGetWindowAttribute(h, 14, &c, 4) == 0 && c != 0; }
}
