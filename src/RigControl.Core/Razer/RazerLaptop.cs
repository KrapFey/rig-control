using System.Runtime.InteropServices;
using System.Text.Json;
using HidSharp;

namespace RigControl.Core;

/// <summary>
/// Razer Blade laptops: performance mode (Balanced, Custom with CPU and GPU boost, and the others the model has), a fixed
/// fan speed, and battery care (stop charging at 80 %), over the same 90-byte reports as the mice and keyboards, on the
/// built-in keyboard's control interface. The commands are the ones razer-laptop-control and razer-ctl both send; the
/// laptops, their modes and fan ranges come from razer-laptops.json (tools\gen-razer-laptops.py from razer-laptop-control,
/// then tools\gen-razer-unsynapsed.py). A fixed speed also has to be within what the laptop itself says it accepts.
/// </summary>
public sealed class RazerLaptop : IPeripheral
{
    const byte Tid = 0xff;
    const byte Custom = 4, BalancedOnBattery = 6; // the laptop's own mode values
    const byte BatteryCareOn = 0x80, ChargeLimit = 80;
    static readonly byte[] Zones = [1, 2];

    internal sealed record Entry(string Name, int FanMin, int FanMax, bool CpuBoost, bool BatteryCare, Mode[] Modes);

    /// <summary>A performance mode and the power it's for: "both", "ac" (plugged in), "dc" (on battery), or "dc6" (both, with another value on battery).</summary>
    internal sealed record Mode(string Name, byte Code, string Power);
    static readonly Mode[] Common = [new("Balanced", 0, "both"), new("Custom", Custom, "both")];

    static readonly Lazy<Dictionary<int, Entry>> Table = new(() =>
    {
        using var s = typeof(RazerLaptop).Assembly.GetManifestResourceStream("RigControl.Core.Razer.razer-laptops.json")!;
        using var doc = JsonDocument.Parse(s);
        return doc.RootElement.GetProperty("devices").EnumerateObject().ToDictionary(
            d => Convert.ToInt32(d.Name, 16),
            d => new Entry(d.Value.GetProperty("name").GetString()!, d.Value.GetProperty("fanMin").GetInt32(), d.Value.GetProperty("fanMax").GetInt32(),
                d.Value.GetProperty("cpuBoost").GetBoolean(), d.Value.GetProperty("batteryCare").GetBoolean(),
                d.Value.TryGetProperty("modes", out var m)
                    ? [.. m.EnumerateArray().Select(x => new Mode(x.GetProperty("name").GetString()!, x.GetProperty("code").GetByte(), x.GetProperty("power").GetString()!))] : Common));
    });

    readonly Entry _entry;
    readonly RazerKeyboard.Transport _io;
    readonly IDisposable? _owner;
    // Set once this instance has given the fans a fixed speed: closing it hands them back to the laptop. Discovery
    // opens a second instance of every device on each scan and closes it unused, which must send nothing.
    bool _fanFixed;

    public string Key { get; }
    public string Name => _entry.Name;
    public string Kind => "Laptop";
    public string Source => "Razer protocol · data from razer-laptop-control and UnSynapsed";
    public PeripheralCaps Caps { get; }

    internal RazerLaptop(int pid, Entry entry, RazerKeyboard.Transport io, IDisposable? owner = null)
    {
        _entry = entry;
        _io = io;
        _owner = owner;
        Key = $"razer/{pid:X4}";
        Caps = new PeripheralCaps
        {
            PerformanceModes = [.. entry.Modes.Select(m => m.Power switch { "ac" => $"{m.Name} (plugged in)", "dc" => $"{m.Name} (on battery)", _ => m.Name })],
            BoostMode = Array.FindIndex(entry.Modes, m => m.Code == Custom),
            CpuBoostLevels = entry.CpuBoost ? ["Low", "Medium", "High", "Boost"] : ["Low", "Medium", "High"],
            GpuBoostLevels = ["Low", "Medium", "High"],
            FanRpmMin = entry.FanMin,
            FanRpmMax = entry.FanMax,
            FixedFanMode = 0,
            BatteryCare = entry.BatteryCare,
        };
    }

    internal static Entry? Lookup(int pid) => Table.Value.GetValueOrDefault(pid);

    public static List<IPeripheral> FindAll()
    {
        var found = new List<IPeripheral>();
        foreach (var dev in DeviceList.Local.GetHidDevices(0x1532))
        {
            if (found.Any(f => f.Key == $"razer/{dev.ProductID:X4}") || Lookup(dev.ProductID) is not { } entry) continue;
            try
            {
                // The keyboard's control interface takes the 90-byte report; Windows holds it, so open it feature-only.
                if (dev.GetMaxFeatureReportLength() < 91 || FeatureHandle.Open(dev.DevicePath) is not { } h) continue;
                found.Add(new RazerLaptop(dev.ProductID, entry, RazerKeyboard.HidTransport(h), h));
            }
            catch { /* another collection of the same keyboard */ }
        }
        return found;
    }

    byte[]? Send(byte cls, byte id, params byte[] args) => _io(Tid, cls, id, (byte)args.Length, args);
    byte[]? Ask(byte cls, byte id, byte size, params byte[] args) => _io(Tid, cls, id, size, args);

    public PeripheralState Read()
    {
        // Zone 1 speaks for both: RigControl always sets them together.
        var mode = Send(0x0D, 0x82, 0, 1, 0, 0);
        // A mode RigControl doesn't know (set by Synapse): none shown.
        int? perf = mode is null ? null : Array.FindIndex(_entry.Modes, m => m.Code == mode[2] || (mode[2] == BalancedOnBattery && m.Power == "dc6")) is >= 0 and var known ? known : null;
        int? rpm = mode is null ? null : mode[3] != 1 ? 0 : Send(0x0D, 0x81, 0, 1, 0) is { } f ? f[2] * 100 : null;
        int? cpu = perf == Caps.BoostMode && Send(0x0D, 0x87, 0, 1, 0) is { } c ? c[2] : null;
        int? gpu = perf == Caps.BoostMode && Send(0x0D, 0x87, 0, 2, 0) is { } g ? g[2] : null;
        bool? care = Caps.BatteryCare && Send(0x07, 0x92, 0) is { } b ? (b[0] & BatteryCareOn) != 0 : null;
        return new PeripheralState { Performance = perf, FanRpm = rpm, CpuBoost = cpu, GpuBoost = gpu, BatteryCare = care };
    }

    public void Apply(PeripheralSettings want, PeripheralState now)
    {
        if (want.BatteryCare is bool care && Caps.BatteryCare && care != now.BatteryCare)
            Send(0x07, 0x12, (byte)(ChargeLimit | (care ? BatteryCareOn : 0)));

        // Nothing chosen yet, and the laptop is in a mode RigControl doesn't offer: leave it alone.
        if ((want.Performance ?? now.Performance) is not int perf) return;
        if (perf < 0 || perf >= _entry.Modes.Length) return;
        var target = _entry.Modes[perf];
        // Plugged-in modes are refused on battery and the other way round: the app applies this again when the power changes.
        if (target.Power == (OnBattery() ? "ac" : "dc")) return;
        if (target.Code == Custom)
        {
            _fanFixed = false; // Custom: the laptop sets its fans itself
            int cpu = Math.Clamp(want.CpuBoost ?? now.CpuBoost ?? 1, 0, Caps.CpuBoostLevels.Length - 1);
            int gpu = Math.Clamp(want.GpuBoost ?? now.GpuBoost ?? 1, 0, Caps.GpuBoostLevels.Length - 1);
            if (now.Performance == perf && cpu == now.CpuBoost && gpu == now.GpuBoost) return;
            // As Synapse does it: each zone's mode is read before it's set, and the boosts between the two zones.
            Send(0x0D, 0x82, 0, 1, 0, 0);
            Send(0x0D, 0x02, 0, 1, Custom, 0);
            Send(0x0D, 0x87, 0, 1, 0);
            Send(0x0D, 0x07, 0, 1, (byte)cpu);
            Send(0x0D, 0x87, 0, 2, 0);
            Send(0x0D, 0x07, 0, 2, (byte)gpu);
            Send(0x0D, 0x82, 0, 2, 0, 0);
            Send(0x0D, 0x02, 0, 2, Custom, 0);
        }
        else
        {
            // A fixed speed belongs to Balanced; every other mode sets its own.
            int rpm = target.Code == 0 ? want.FanRpm ?? now.FanRpm ?? 0 : 0;
            if (rpm != 0)
            {
                rpm = Math.Clamp((int)Math.Round(rpm / 100.0) * 100, Caps.FanRpmMin, Caps.FanRpmMax);
                // What the laptop says it accepts in the mode it's in (100 RPM each); one that doesn't say has only the table.
                if (now.Performance == perf && Ask(0x0D, 0x83, 12, 0) is { } l && l[6] > 0 && l[6] < l[10] && l[10] < 255)
                    rpm = Math.Clamp(rpm, l[6] * 100, l[10] * 100);
            }
            _fanFixed = rpm != 0; // also when it's already set (RigControl started again): it's RigControl's to hand back
            if (now.Performance == perf && rpm == now.FanRpm) return;
            SetMode(target.Power == "dc6" && OnBattery() ? BalancedOnBattery : target.Code, rpm);
        }
    }

    /// <summary>A mode, with the fans at a fixed speed or (0) left to the laptop.</summary>
    void SetMode(byte code, int rpm)
    {
        foreach (var zone in Zones)
        {
            Send(0x0D, 0x82, 0, zone, 0, 0);
            Send(0x0D, 0x02, 0, zone, code, (byte)(rpm == 0 ? 0 : 1));
            if (rpm != 0) Send(0x0D, 0x01, 0, zone, (byte)(rpm / 100));
        }
        _fanFixed = rpm != 0;
    }

    /// <summary>For checks: whether the laptop runs on its battery.</summary>
    internal static Func<bool> OnBattery { get; set; } = () => GetSystemPowerStatus(out var s) && s.AcLine == 0;

    [StructLayout(LayoutKind.Sequential)] struct PowerStatus { public byte AcLine, Flag, Percent, Saver; public int Left, Full; }
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out PowerStatus status);

    public void Dispose()
    {
        // RigControl's rule for every fan: when it stops, the hardware takes its fans back.
        if (_fanFixed) try { SetMode(OnBattery() && _entry.Modes[0].Power == "dc6" ? BalancedOnBattery : (byte)0, 0); } catch { /* unplugged or going away: nothing to hand back */ }
        _owner?.Dispose();
    }
}
