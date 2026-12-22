using System.Diagnostics;
using HidSharp;

namespace RigControl.Core;

/// <summary>
/// SteelSeries headsets HeadsetControl doesn't have yet, and the Alias microphones. One command is a number and a value or
/// two; the headsets answer a status request (is it on, the battery) and most tell some of their settings. The headsets'
/// commands are from Arctis Sound Manager (GPL-3), the Alias's from AliasMic, the Alias Pro's from steelmc (MIT).
/// Nothing is saved in the device: what's set is sent again when it's back.
/// </summary>
static class SteelSeriesGear
{
    /// <summary>Sends one report (its number first) and, with a command to wait for, returns the reply that starts with the same bytes.</summary>
    internal delegate byte[]? Io(byte[] report, bool answered);

    /// <summary>
    /// A setting: the command, what each choice sends (or a slider's own value), and where it's read (0: it can't be; what was
    /// last set is shown). <paramref name="Bytes"/>: what follows the command, when it's more than the value.
    /// </summary>
    internal sealed record Setting(ExtraSetting Shown, byte Command, byte[]? Values = null, byte ReadCommand = 0, int ReadAt = 0, Func<byte, byte[]>? Bytes = null);

    /// <summary>
    /// One family. <paramref name="Report"/>: the number its reports carry; replies are counted from it (with 0: from the command).
    /// </summary>
    internal sealed record Model(string Name, string Kind, int Interface, byte Report, Setting[] Settings)
    {
        /// <summary>Is it on, from the reply to B0 (null: always).</summary>
        public Func<byte[], bool>? Online { get; init; }
        public Func<byte[], int?>? Battery { get; init; }
        public Func<byte[], bool>? Charging { get; init; }
        public string Source { get; init; } = "SteelSeries protocol · from Arctis Sound Manager";
    }

    static Setting Pick(string id, string group, string label, byte command, (string, byte)[] choices, byte read = 0, int at = 0, Func<byte, byte[]>? bytes = null) =>
        new(new() { Id = id, Group = group, Label = label, Choices = [.. choices.Select(c => c.Item1)] }, command, [.. choices.Select(c => c.Item2)], read, at, bytes);
    static Setting Slide(string id, string group, string label, byte command, int min, int max, byte read = 0, int at = 0, Func<byte, byte[]>? bytes = null) =>
        new(new() { Id = id, Group = group, Label = label, Min = min, Max = max }, command, null, read, at, bytes);
    static Setting Switch(string id, string group, string label, byte command, byte read = 0, int at = 0) =>
        new(new() { Id = id, Group = group, Label = label }, command, [0, 1], read, at);

    const string Mic = "Microphone", Sound = "Sound", Power = "Power", Bluetooth = "Bluetooth", Lights = "Lights", Station = "Base station";
    static readonly (string, byte)[] OffLowMidHigh = [("Off", 0), ("Low", 1), ("Medium", 2), ("High", 3)];
    static readonly (string, byte)[] Noise = [("Off", 0), ("Transparent", 1), ("On", 2)];
    /// <summary>Auto-off in minutes, as the smaller headsets take it, and as a place in a list, as the base stations do.</summary>
    static (string, byte)[] Minutes(int max) => [("Never", 0), .. new byte[] { 1, 5, 10, 15, 30, 45, 60, 75, 90 }.Where(m => m <= max).Select(m => ($"{m} min", m))];
    static readonly (string, byte)[] Steps = [("Never", 0), ("1 min", 1), ("5 min", 2), ("10 min", 3), ("15 min", 4), ("30 min", 5), ("60 min", 6)];

    static readonly Model Nova4 = new("SteelSeries Arctis Nova 4", "Headset", 3, 0,
    [
        Slide("micLevel", Mic, "Microphone level", 0x37, 0, 7), Pick("sidetone", Mic, "Hear yourself", 0x39, OffLowMidHigh),
        Pick("muteLight", Mic, "Light when muted", 0xAE, OffLowMidHigh, bytes: v => [v, 1, 0x14]), Switch("limiter", Sound, "Volume limiter", 0x3A), Pick("autoOff", Power, "Turn off when idle", 0xA3, Minutes(60)),
    ]) { Online = r => r[1] == 3, Battery = r => Math.Min(r[2], (byte)4) * 25, Charging = r => r[3] == 1 };

    static readonly Model Nova5 = new("SteelSeries Arctis Nova 5X", "Headset", 3, 0,
    [
        Slide("micLevel", Mic, "Microphone level", 0x37, 0, 15, 0x20, 0x3D), Slide("sidetone", Mic, "Hear yourself", 0x39, 0, 10, 0x20, 0x3E),
        Pick("muteLight", Mic, "Light when muted", 0xAE, [("Off", 0), ("Low", 1), ("Medium", 4), ("High", 10)], 0xA0, 2),
        Switch("limiter", Sound, "Volume limiter", 0x27, 0x20, 0x3F), Pick("wireless", Power, "Wireless", 0x35, [("Range", 0), ("Speed", 1)]), Pick("autoOff", Power, "Turn off when idle", 0xA3, Minutes(90), 0xA0, 1),
    ]) { Online = r => r[1] == 3, Battery = r => r[3], Charging = r => r[4] == 1 };

    static readonly Model GameBuds = new("SteelSeries Arctis GameBuds X", "Earbuds", 3, 0,
    [
        Slide("micLevel", Mic, "Microphone level", 0x37, 0, 10), Pick("sidetone", Mic, "Hear yourself", 0x39, [("Off", 0), ("Low", 3), ("Medium", 6), ("High", 10)]),
        Pick("anc", Sound, "Noise cancelling", 0xBD, Noise, 0xB0, 9), Slide("ancLevel", Sound, "Noise cancelling strength", 0xB8, 1, 3, 0xB0, 8), Slide("transparent", Sound, "Transparency", 0xB9, 0, 10, 0xB0, 7),
        Switch("limiter", Sound, "Volume limiter", 0x27), Pick("autoOff", Power, "Turn off when idle", 0xC1, Minutes(90), 0xB0, 11),
    ])
    {
        Online = r => r[3] == 3 || r[4] == 3,
        Battery = r => new[] { (on: r[3], level: r[5]), (on: r[4], level: r[6]) }.Where(b => b.on == 3).Select(b => (int?)b.level).Min(), // the emptier one; one in the case doesn't say
    };

    static readonly Model Elite = new("SteelSeries Arctis Nova Elite", "Headset", 3, 1,
    [
        Slide("micLevel", Mic, "Microphone level", 0x37, 1, 10), Slide("sidetone", Mic, "Hear yourself", 0x38, 0, 10, bytes: v => [(byte)Math.Min(v, (byte)1), Math.Max(v, (byte)1)]),
        Slide("muteLight", Mic, "Light when muted", 0xBF, 1, 10, 0xB0, 0x0B), Pick("gain", Sound, "Output gain", 0x27, [("Low", 1), ("High", 0)]),
        Pick("anc", Sound, "Noise cancelling", 0xBD, Noise, 0xB0, 0x0A), Pick("ancLevel", Sound, "Noise cancelling strength", 0xB8, [("Low", 1), ("Medium", 2), ("High", 3)], 0xB0, 0x10),
        Slide("transparent", Sound, "Transparency", 0xB9, 1, 10, 0xB0, 8), Pick("eq", Sound, "Equalizer", 0x2D, [("Flat", 0), ("Bass boost", 1), ("Focus", 2), ("Smiley", 3), ("Custom", 4)]),
        Switch("btStart", Bluetooth, "Bluetooth on when it's turned on", 0xB2, 0xB0, 2), Pick("btCall", Bluetooth, "Game sound during a call", 0xB3, [("As it is", 0), ("Quieter", 1), ("Muted", 2)], 0xB0, 3),
        Slide("screenLight", Station, "Screen brightness", 0x85, 1, 10, 0x80, 3), Pick("screenOff", Station, "Screen saver after", 0x83, Steps, 0x80, 2),
        Pick("autoOff", Power, "Turn off when idle", 0xC1, Steps, 0xB0, 0x0C),
    ]) { Online = r => r[0x0E] == 8, Battery = r => r[6], Charging = r => r[0x0F] == 2 };

    static readonly Model ProWireless = new("SteelSeries Arctis Nova Pro Wireless X", "Headset", 4, 6,
    [
        Slide("micLevel", Mic, "Microphone level", 0x37, 1, 10, 0x20, 0x11), Pick("sidetone", Mic, "Hear yourself", 0x39, OffLowMidHigh, 0x20, 0x12),
        Slide("muteLight", Mic, "Light when muted", 0xBF, 1, 10, 0xB0, 0x0B), Pick("gain", Sound, "Output gain", 0x27, [("Low", 1), ("High", 2)], 0x20, 4),
        Pick("anc", Sound, "Noise cancelling", 0xBD, Noise, 0xB0, 0x0A), Slide("transparent", Sound, "Transparency", 0xB9, 1, 10, 0xB0, 8),
        Switch("btStart", Bluetooth, "Bluetooth on when it's turned on", 0xB2, 0xB0, 2), Pick("btCall", Bluetooth, "Game sound during a call", 0xB3, [("As it is", 0), ("Quieter", 1), ("Muted", 2)], 0xB0, 3),
        Pick("wireless", Power, "Wireless", 0xC3, [("Speed", 0), ("Range", 1)], 0xB0, 0x0D), Pick("autoOff", Power, "Turn off when idle", 0xC1, Steps, 0xB0, 0x0C),
    ]) { Online = r => r[0x0F] == 8, Battery = r => Math.Min(r[6], (byte)8) * 100 / 8 };

    static readonly Model ProWired = new("SteelSeries Arctis Nova Pro", "Headset", 4, 6,
    [
        Slide("micLevel", Mic, "Microphone level", 0x37, 1, 10), Pick("sidetone", Mic, "Hear yourself", 0x39, OffLowMidHigh), Pick("gain", Sound, "Output gain", 0x27, [("Low", 1), ("High", 2)]),
        Pick("lineOut", Station, "Line out", 0x43, [("Speakers", 1), ("Stream", 2)]), Pick("screenOff", Station, "Screen saver after", 0x83, Steps),
    ]);

    static readonly Model Alias = new("SteelSeries Alias", "Microphone", 3, 0,
    [
        Switch("monitor", Sound, "Hear yourself in the headphones", 0x27), Slide("monitorLevel", Sound, "Your voice in the headphones", 0x33, 0, 10),
        Slide("muteLight", Lights, "Mute light", 0xAB, 1, 10), Switch("ambient", Lights, "Ambient light", 0xAD), Switch("gainLights", Lights, "Gain lights", 0xAF),
    ]) { Source = "SteelSeries protocol · from AliasMic" };

    // ponytail: the outputs' levels and 48 V phantom power are known too; add them once someone with one has tried these.
    static readonly Model AliasPro = new("SteelSeries Alias Pro", "Microphone", 3, 0,
    [
        Slide("monitorLevel", Sound, "Your voice in the headphones", 0x33, 0, 10),
        Slide("muteLight", Lights, "Gain knob light", 0xAB, 1, 10), Switch("ambient", Lights, "Ambient light", 0xAD), Switch("gainLights", Lights, "Lights around the gain knob", 0xAF),
    ]) { Source = "SteelSeries protocol · from steelmc" };

    internal static readonly Dictionary<int, Model> Models = new()
    {
        [0x12F2] = Nova4, [0x12F6] = Nova4 with { Name = "SteelSeries Arctis Nova 4X" }, [0x2255] = Nova5, [0x2264] = Nova5, [0x2317] = GameBuds,
        [0x2244] = Elite, [0x2246] = Elite, [0x2249] = Elite, [0x2270] = Elite, [0x225D] = ProWireless,
        [0x12CB] = ProWired, [0x12CD] = ProWired with { Name = "SteelSeries Arctis Nova Pro for Xbox" }, [0x12FA] = ProWired,
        [0x1B04] = Alias, [0x1B06] = AliasPro,
    };

    public static List<IPeripheral> FindAll()
    {
        var found = new List<IPeripheral>();
        foreach (var dev in DeviceList.Local.GetHidDevices(0x1038))
        {
            if (!Models.TryGetValue(dev.ProductID, out var m) || found.Any(f => f.Key == $"steelseries/{dev.ProductID:X4}")) continue;
            try
            {
                // Commands go to the maker's own collection that takes reports; events come from another one.
                if (!RazerExtra.OnInterface(dev, m.Interface) || RazerExtra.UsagePage(dev) < 0xFF00 || dev.GetReportDescriptor().OutputReports.All(r => r.ReportID != m.Report) || !dev.TryOpen(out HidStream s)) continue;
                found.Add(Create(dev.ProductID, Transport(s, dev.GetMaxOutputReportLength(), m.Report), s));
            }
            catch (Exception e) { AppConfig.Log?.Invoke($"steelseries: {e.Message}"); }
        }
        return found;
    }

    static Io Transport(HidStream s, int length, byte report)
    {
        s.ReadTimeout = 300;
        return (command, answered) =>
        {
            var buf = new byte[length];
            command.CopyTo(buf, 0);
            s.Write(buf);
            if (!answered) { Thread.Sleep(50); return null; } // the base stations take one command every 50 ms
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 300)
                try
                {
                    // News the headset sends by itself comes the same way: pass it over.
                    if (s.Read() is { Length: > 2 } r && r[0] == report && r[1] == command[1]) return report == 0 ? r[1..] : r;
                }
                catch (TimeoutException) { break; }
            return null;
        };
    }

    internal static ExtrasDevice Create(int pid, Io io, IDisposable? owner = null)
    {
        var m = Models[pid];
        var set = new Dictionary<string, int>(); // what was last set, for what can't be read; forgotten when the headset goes off
        var replies = new Dictionary<byte, byte[]?>(); // one round's answers: several settings are in each
        byte[]? Ask(byte command)
        {
            if (!replies.TryGetValue(command, out var r)) replies[command] = r = io([m.Report, command], true);
            return r;
        }
        bool Online()
        {
            replies.Clear();
            if (m.Online is null) return true;
            if (Ask(0xB0) is { Length: > 0x10 } r && m.Online(r)) return true;
            set.Clear();
            return false;
        }
        var extras = m.Settings.Select(s => new RazerExtra(s.Shown, () =>
        {
            if (s.ReadCommand == 0) return set.GetValueOrDefault(s.Shown.Id, -1);
            if (Ask(s.ReadCommand) is not { } r || r.Length <= s.ReadAt) return null;
            return s.Values is null ? r[s.ReadAt] : Array.IndexOf(s.Values, r[s.ReadAt]);
        }, v =>
        {
            byte value = s.Values is null ? (byte)v : s.Values[v];
            io([m.Report, s.Command, .. s.Bytes?.Invoke(value) ?? [value]], false);
            set[s.Shown.Id] = v;
        })).ToArray();
        bool mic = m.Kind == "Microphone";
        // The levels, mute and sample rate are Windows' own; hearing yourself is the microphone's.
        if (mic) extras = [.. extras, .. UsbAudio.Extras(0x1038, pid, [44100, 48000]).Where(e => !e.Setting.Id.StartsWith("monitor"))];
        return new ExtrasDevice($"steelseries/{pid:X4}", m.Name, m.Kind, m.Source, extras, owner)
        {
            Online = m.Online is null ? null : Online,
            Battery = m.Battery is { } level ? () => Ask(0xB0) is { } r ? level(r) : null : null,
            Charging = m.Charging is { } charging ? () => Ask(0xB0) is { } r ? charging(r) : null : null,
            InputMeter = mic ? (0x1038, pid) : null,
        };
    }
}
