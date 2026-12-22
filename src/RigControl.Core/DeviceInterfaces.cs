using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace RigControl.Core;

/// <summary>Devices that aren't HID, found by their Windows interface class: cameras, monitors and serial ports.</summary>
static class DeviceInterfaces
{
    public static readonly Guid Camera = new("E5323777-F976-4F5B-9B55-B94699C46E44"), Monitor = new("E6F07B5F-EE97-4A90-B076-33F57BF4EAA7"),
        SerialPort = new("86E0D1E0-8089-11D0-9CE4-08003E301F73");

    /// <summary>Paths of the ones plugged in now, like \\?\usb#vid_1532&amp;pid_0e03&amp;mi_00#…#{class}\global.</summary>
    public static string[] List(Guid cls)
    {
        for (int attempt = 0; attempt < 3; attempt++) // one plugged in between the two calls makes the list longer
        {
            if (CM_Get_Device_Interface_List_Size(out int length, ref cls, null, 0) != 0 || length <= 1) return [];
            var buffer = new char[length];
            if (CM_Get_Device_Interface_List(ref cls, null, buffer, length, 0) == 0)
                return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }
        return [];
    }

    /// <summary>Everything of those kinds, to notice one being plugged in or out.</summary>
    public static string Snapshot() => string.Join('\n', [.. List(Camera), .. List(Monitor), .. List(SerialPort)]);

    /// <summary>The registry key with what Windows knows about the device behind a path.</summary>
    public static RegistryKey? Info(string path) =>
        path.Split('#') is [_, var bus, var id, ..] ? Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{path[4..path.IndexOf('#')]}\{bus}\{id}") : null;

    public static SafeFileHandle Open(string path, bool exclusive) =>
        CreateFile(path, 0xC0000000 /* read|write */, exclusive ? 0u : 3, IntPtr.Zero, 3 /* open existing */, 0, IntPtr.Zero);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_Size(out int length, ref Guid cls, string? device, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List(ref Guid cls, string? device, [Out] char[] buffer, int length, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
}
