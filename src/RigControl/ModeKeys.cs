using System.Runtime.InteropServices;

namespace RigControl;

/// <summary>Ctrl + Alt + Shift + 1…9 from any program. (Without Shift they'd be AltGr + a digit, which types on many keyboards.)</summary>
static class ModeKeys
{
    static int _count;
    static uint _thread;
    static Thread? _loop;

    /// <summary>Takes the first <paramref name="count"/> keys (0: none); <paramref name="pressed"/> gets which, from 0, on a thread of its own.</summary>
    public static void Set(int count, Action<int> pressed)
    {
        if (count == _count) return;
        _count = count;
        if (_thread != 0) { PostThreadMessage(_thread, 0x12 /* WM_QUIT */, 0, 0); _loop!.Join(1000); } // frees its keys first
        _thread = 0;
        if (count == 0) return;
        using var ready = new ManualResetEventSlim();
        _loop = new Thread(() =>
        {
            _thread = GetCurrentThreadId();
            for (int i = 0; i < count; i++)
                if (!RegisterHotKey(0, i, 0x4007 /* Ctrl, Alt, Shift, no repeat */, (uint)('1' + i))) App.Log($"keys: Ctrl+Alt+Shift+{i + 1} belongs to another program");
            ready.Set();
            while (GetMessage(out var m, 0, 0, 0) > 0) if (m.Message == 0x312 /* WM_HOTKEY */) pressed((int)m.WParam);
            for (int i = 0; i < count; i++) UnregisterHotKey(0, i);
        }) { IsBackground = true, Name = "Mode keys" };
        _loop.Start();
        ready.Wait();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Msg { public nint Hwnd; public uint Message; public nint WParam, LParam; public uint Time; public int X, Y; }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll")] static extern int GetMessage(out Msg message, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint message, nint w, nint l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
