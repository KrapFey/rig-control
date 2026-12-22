using HidSharp;

namespace RigControl.Core;

/// <summary>
/// The settings a Razer Seiren keeps itself: gain control, noise gate, front dial and indicator lights on the V3 Chroma,
/// mute on the V3 Mini. Its lighting is on the Lighting page (Seiren.cs). Commands from UnSynapsed (MIT); reading them
/// was checked on a V3 Chroma (firmware 1.0), which answers all but the radio voice EQ and, in the form expected, the
/// mute button's mode, so those two aren't offered.
/// </summary>
public sealed class RazerMicrophone : IPeripheral
{
    const int Chroma = 0x056F, Mini = 0x056A;
    const byte Tid = 0x1F, Profile = 1;

    readonly RazerKeyboard.Transport _io;
    readonly IDisposable? _owner;
    readonly RazerExtra[] _extras;

    public string Key { get; }
    public string Name { get; }
    public string Kind => "Microphone";
    public string Source => "Razer protocol · data from UnSynapsed";
    public PeripheralCaps Caps { get; }

    internal RazerMicrophone(int pid, RazerKeyboard.Transport io, IDisposable? owner = null)
    {
        _io = io;
        _owner = owner;
        Key = $"razer/{pid:X4}";
        Name = pid == Mini ? "Razer Seiren V3 Mini" : "Razer Seiren V3 Chroma";
        _extras = pid == Mini
            ? [new(new() { Id = "mute", Group = "Microphone", Label = "Mute" }, () => Flag(8, 0x88, 2, [Profile], 1), v => _io(Tid, 8, 0x08, 2, [Profile, (byte)v]))]
            :
            [
                new(new() { Id = "gain", Group = "Microphone", Label = "Gain control", Choices = ["Off", "Limiter", "Automatic gain"] }, ReadGain, WriteGain),
                Input("gate", "Noise gate", 2),
                new(new() { Id = "dial", Group = "Microphone", Label = "Front dial", Choices = ["Microphone volume", "Headphone volume"] },
                    () => Flag(8, 0x98, 2, [Profile], 1), v => _io(Tid, 8, 0x18, 2, [Profile, (byte)v])),
                new(new() { Id = "peak", Group = "Indicator lights", Label = "Light up when too loud" },
                    () => Flag(8, 0x94, 2, [Profile], 1), v => _io(Tid, 8, 0x14, 2, [Profile, (byte)v])),
                Indicator("muteLight", "Light up while muted", 3),
                Indicator("dialHeadphones", "Show headphone volume", 0),
                Indicator("dialMic", "Show microphone volume", 1),
            ];
        Caps = new PeripheralCaps { Extras = [.. _extras.Select(e => e.Setting)] };
    }

    RazerExtra Input(string id, string label, byte n) => new(new() { Id = id, Group = "Microphone", Label = label },
        () => Flag(8, 0x96, 3, [Profile, n], 2), v => _io(Tid, 8, 0x16, 3, [Profile, n, (byte)v]));

    RazerExtra Indicator(string id, string label, byte n) => new(new() { Id = id, Group = "Indicator lights", Label = label },
        () => Flag(0x0F, 0x92, 3, [Profile, n], 2), v => _io(Tid, 0x0F, 0x12, 3, [Profile, n, (byte)v]));

    /// <summary>A 0/1 byte at <paramref name="at"/>, after the selectors the reply has to repeat.</summary>
    int? Flag(byte cls, byte id, byte size, byte[] selector, int at) =>
        _io(Tid, cls, id, size, selector) is { } r && r.AsSpan(0, selector.Length).SequenceEqual(selector) && r[at] <= 1 ? r[at] : null;

    int? ReadGain() => (Flag(8, 0x96, 3, [Profile, 0], 2), Flag(8, 0x96, 3, [Profile, 1], 2)) switch
    {
        (0, 0) => 0, (1, 0) => 1, (0, 1) => 2, (null, _) or (_, null) => null, _ => -1,
    };

    /// <summary>The limiter and the automatic gain are two processors that must not run together: off first, then on.</summary>
    void WriteGain(int mode)
    {
        for (byte n = 0; n < 2; n++)
            if (mode != n + 1) _io(Tid, 8, 0x16, 3, [Profile, n, 0]);
        if (mode > 0 && Flag(8, 0x96, 3, [Profile, (byte)(2 - mode)], 2) == 0) _io(Tid, 8, 0x16, 3, [Profile, (byte)(mode - 1), 1]);
    }

    public static List<IPeripheral> FindAll()
    {
        var found = new List<IPeripheral>();
        foreach (var dev in DeviceList.Local.GetHidDevices(0x1532).Where(d => d.ProductID is Chroma or Mini))
        {
            if (found.Any(f => f.Key == $"razer/{dev.ProductID:X4}")) continue;
            try
            {
                if (dev.GetMaxFeatureReportLength() < 64 || (dev.ProductID == Chroma && RazerExtra.UsagePage(dev) != 0xFF53)) continue;
                if (FeatureHandle.Open(dev.DevicePath) is not { } h) continue;
                found.Add(new RazerMicrophone(dev.ProductID, RazerExtra.NumberedTransport(h.SetFeature, h.GetFeature, 0x07, 64, 1, 63, 15), h));
            }
            catch { /* another collection of the same microphone */ }
        }
        return found;
    }

    public PeripheralState Read() => new() { Extras = RazerExtra.ReadAll(_extras) };
    public void Apply(PeripheralSettings want, PeripheralState now) => RazerExtra.ApplyAll(_extras, want, now);
    public void Dispose() => _owner?.Dispose();
}
