using System.IO.Ports;
using System.Text;
using System.Text.RegularExpressions;

namespace RigControl.Core;

/// <summary>
/// Razer devices that talk over a USB serial port: the Kraken V3 Pro headset and the Stream Controllers (made by
/// Loupedeck). The port is only open while something is read or set, so their own software can use it too. Protocols
/// from UnSynapsed (MIT), which only simulated them.
/// </summary>
static class RazerSerial
{
    internal static readonly Dictionary<int, string> Names = new()
    {
        [0x052C] = "Razer Kraken V3 Pro (Receiver)", [0x052D] = "Razer Kraken V3 Pro", [0x0D06] = "Razer Stream Controller", [0x0D09] = "Razer Stream Controller X",
    };

    public static List<IPeripheral> FindAll()
    {
        var found = new List<IPeripheral>();
        foreach (var path in DeviceInterfaces.List(DeviceInterfaces.SerialPort))
        {
            if (Regex.Match(path, "vid_1532&pid_([0-9a-f]{4})", RegexOptions.IgnoreCase) is not { Success: true } m) continue;
            int pid = Convert.ToInt32(m.Groups[1].Value, 16);
            if (!Names.ContainsKey(pid) || found.Any(f => f.Key == $"razer/{pid:X4}")) continue;
            using var info = DeviceInterfaces.Info(path);
            using var parameters = info?.OpenSubKey("Device Parameters");
            if (parameters?.GetValue("PortName") is not string port) continue;
            Stream? Open(StopBits stop)
            {
                var p = new SerialPort(port, 115200, Parity.None, 8, stop) { DtrEnable = true, RtsEnable = true };
                try { p.Open(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { p.Dispose(); return null; } // in use by its own software
                p.BaseStream.ReadTimeout = 2000;
                p.BaseStream.WriteTimeout = 500;
                return p.BaseStream; // closing it closes the port
            }
            found.Add(pid < 0x0D00 ? CreateHeadset(pid, () => Open(StopBits.One)) : CreateController(pid, () => Open(StopBits.Two)));
        }
        return found;
    }

    // ---- Kraken V3 Pro: commands and events like Bluetooth's own ----

    internal static ExtrasDevice CreateHeadset(int pid, Func<Stream?> open)
    {
        Stream? port = null;
        // Events are [4, code, length, …]; others come in between.
        byte[]? Wait(Func<byte[], bool> ours)
        {
            try
            {
                for (int i = 0; i < 16; i++)
                {
                    var head = new byte[3];
                    port!.ReadExactly(head);
                    if (head[0] != 4) return null;
                    var e = new byte[260];
                    head.CopyTo(e, 0);
                    port.ReadExactly(e, 3, head[2]);
                    if (ours(e)) return e;
                }
            }
            catch (Exception e) when (e is TimeoutException or IOException) { }
            return null;
        }
        // What follows the acknowledgement, or null. Ext: a second command number, for the ones that go to its other chip.
        byte[]? Ask(bool set, byte op, byte ext, int offset, params byte[] value)
        {
            var o = new byte[28];
            new byte[] { 1, 0xF3, 0xFF, 24, 2, (byte)(set ? 0x21 : 0x20), op, ext }.CopyTo(o, 0);
            value.CopyTo(o, offset - (ext != 0 ? 4 : 3));
            for (int i = 7; i < 27; i++) o[27] -= o[i];
            port!.Write(o);
            var r = Wait(e => e[4] == 0xF3 && e[5] == 0xFF && e[7] == 2 && e[8] == o[5] && e[9] == op && (ext == 0 || e[10] == ext));
            return r is null || r[6] != 0 || (ext != 0 && r[11] == 0) ? null : r[offset..];
        }
        // Two values that are read and written together: a switch and how strong or long
        byte[]? Pair(byte op, byte ext, int offset, int min, int max) => Ask(false, op, ext, offset) is { } r && r[0] <= 1 && r[1] >= min && r[1] <= max ? r[..2] : null;
        byte[]? Monitor() => Pair(37, 0, 10, 0, 4);
        byte[]? Haptic() => Pair(64, 139, 13, 1, 3);
        byte[]? Idle() => Ask(false, 38, 0, 10) is { } r && r[0] <= 1 ? r[..3] : null;
        int[] minutes = [15, 30, 45, 60];
        RazerExtra[] extras =
        [
            new(new() { Id = "sidetoneOn", Group = "Microphone", Label = "Hear yourself (sidetone)" }, () => Monitor()?[0], v => { if (Monitor() is { } m) Ask(true, 37, 0, 10, (byte)v, m[1]); }),
            new(new() { Id = "sidetoneLevel", Group = "Microphone", Label = "Sidetone level", Choices = ["20 %", "40 %", "60 %", "80 %", "100 %"] },
                () => Monitor()?[1], v => { if (Monitor() is { } m) Ask(true, 37, 0, 10, m[0], (byte)v); }),
            new(new() { Id = "haptics", Group = "Haptics", Label = "HyperSense haptics" }, () => Haptic()?[0], v => { if (Haptic() is { } h) Ask(true, 64, 138, 13, (byte)v, h[1]); }),
            new(new() { Id = "hapticLevel", Group = "Haptics", Label = "Strength", Choices = ["Low", "Medium", "High"] }, () => Haptic() is { } h ? h[1] - 1 : null, v => { if (Haptic() is { } h) Ask(true, 64, 138, 13, h[0], (byte)(v + 1)); }),
            new(new() { Id = "brightness", Group = "Lighting", Label = "Brightness", Max = 100, Unit = " %" }, () => Ask(false, 64, 143, 14) is { } r ? (int)Math.Round(r[0] / 2.55) : null, v => Ask(true, 64, 142, 14, (byte)Math.Round(v * 2.55))),
            new(new() { Id = "autoSleep", Group = "Power", Label = "Switch off when nothing plays" }, () => Idle()?[0], v => { if (Idle() is { } p) Ask(true, 38, 0, 10, (byte)v, p[1], p[2]); }),
            new(new() { Id = "sleep", Group = "Power", Label = "Switch off after", Choices = [.. minutes.Select(m => $"{m} minutes")] }, () => Idle() is { } p ? Array.IndexOf(minutes, (p[1] | p[2] << 8) / 60) : null,
                v => { if (Idle() is { } p) Ask(true, 38, 0, 10, p[0], (byte)(minutes[v] * 60), (byte)(minutes[v] * 60 >> 8)); }),
        ];
        byte[]? battery = null;
        return new($"razer/{pid:X4}", Names[pid], "Headset", "Razer protocol · data from UnSynapsed", extras)
        {
            Session = () => port = open(),
            Online = () =>
            {
                port!.Write([1, 0x9A, 0xFC, 0]);
                return Wait(e => e[4] == 0x9A && e[5] == 0xFC) is { } r && r[6] == 0 && r[7] is 1 or 2;
            },
            Battery = () => (battery = Ask(false, 36, 0, 10)) is { } b && b[0] is >= 1 and <= 6 && b[3] <= 100 ? b[3] : null,
            Charging = () => battery is null ? null : battery[0] == 5,
            Fresh = 25,
        };
    }

    // ---- Stream Controllers: a WebSocket over the serial port ----

    internal static ExtrasDevice CreateController(int pid, Func<Stream?> open)
    {
        int? last = null;
        // It can't be asked for its brightness: "not set" until it's set here.
        var brightness = new RazerExtra(new() { Id = "brightness", Group = "Screen", Label = "Brightness", Choices = [.. Enumerable.Range(1, 10).Select(n => $"{n * 10} %")] }, () => last ?? -1, v =>
        {
            using var port = open();
            if (port is null) return;
            port.Write("GET /index.html HTTP/1.1\r\nConnection: Upgrade\r\nUpgrade: websocket\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n\r\n"u8);
            var answer = new StringBuilder();
            while (answer.Length < 1024 && !answer.ToString().EndsWith("\r\n\r\n")) { int b = port.ReadByte(); if (b < 0) return; answer.Append((char)b); }
            if (!answer.ToString().Contains(" 101 ") || !answer.ToString().Contains("s3pPLMBiTxaQ9kYGzzhZRbK+xOo=")) return; // the answer to exactly that key
            port.Write([0x82, 0x84, 0, 0, 0, 0, 4, 9, 1, (byte)(v + 1)]); // one masked frame (mask 0): length, opcode, number, value
            for (int i = 0; i < 16; i++)
            {
                var head = new byte[2];
                port.ReadExactly(head);
                var body = new byte[head[1] & 0x7F];
                port.ReadExactly(body);
                if (head[0] == 0x82 && body.Length >= 3 && body[1] == 9 && body[2] == 1) { last = v; break; }
            }
            port.Write([0x88, 0x80, 0, 0, 0, 0]); // goodbye
        });
        return new($"razer/{pid:X4}", Names[pid], "Stream controller", "Loupedeck protocol · data from UnSynapsed", [brightness]);
    }
}
