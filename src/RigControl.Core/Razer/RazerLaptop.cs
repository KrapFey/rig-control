using System.Text.Json;
using HidSharp;

namespace RigControl.Core;

/// <summary>
/// Razer Blade laptops: performance mode (Balanced, or Custom with CPU and GPU boost), a fixed fan speed, and battery
/// care (stop charging at 80 %), over the same 90-byte reports as the mice and keyboards, on the built-in keyboard's
/// control interface. The commands are the ones razer-laptop-control and razer-ctl both send; the laptops and their
/// fan ranges come from razer-laptops.json (tools\gen-razer-laptops.py). Modes the two disagree on (Silent, Gaming,
/// Creator) are left out: a wrong mode value would go to the laptop's embedded controller.
/// </summary>
public sealed class RazerLaptop : IPeripheral
{
    const byte Tid = 0xff;
    const byte Balanced = 0, Custom = 4; // the laptop's own mode values
    const byte BatteryCareOn = 0x80, ChargeLimit = 80;
    static readonly byte[] Zones = [1, 2];

    internal sealed record Entry(string Name, int FanMin, int FanMax, bool CpuBoost, bool BatteryCare);

    static readonly Lazy<Dictionary<int, Entry>> Table = new(() =>
    {
        using var s = typeof(RazerLaptop).Assembly.GetManifestResourceStream("RigControl.Core.Razer.razer-laptops.json")!;
        using var doc = JsonDocument.Parse(s);
        return doc.RootElement.GetProperty("devices").EnumerateObject().ToDictionary(
            d => Convert.ToInt32(d.Name, 16),
            d => new Entry(d.Value.GetProperty("name").GetString()!, d.Value.GetProperty("fanMin").GetInt32(), d.Value.GetProperty("fanMax").GetInt32(),
                d.Value.GetProperty("cpuBoost").GetBoolean(), d.Value.GetProperty("batteryCare").GetBoolean()));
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
    public string Source => "Razer protocol · laptop data from razer-laptop-control";
    public PeripheralCaps Caps { get; }

    internal RazerLaptop(int pid, Entry entry, RazerKeyboard.Transport io, IDisposable? owner = null)
    {
        _entry = entry;
        _io = io;
        _owner = owner;
        Key = $"razer/{pid:X4}";
        Caps = new PeripheralCaps
        {
            PerformanceModes = ["Balanced", "Custom"],
            BoostMode = 1,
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

    public PeripheralState Read()
    {
        // Zone 1 speaks for both: RigControl always sets them together.
        var mode = Send(0x0D, 0x82, 0, 1, 0, 0);
        int? perf = mode?[2] switch { Balanced => 0, Custom => 1, _ => null }; // another mode (set by Synapse): none shown
        int? rpm = mode is null ? null : mode[3] == 0 ? 0 : Send(0x0D, 0x81, 0, 1, 0) is { } f ? f[2] * 100 : null;
        int? cpu = perf == 1 && Send(0x0D, 0x87, 0, 1, 0) is { } c ? c[2] : null;
        int? gpu = perf == 1 && Send(0x0D, 0x87, 0, 2, 0) is { } g ? g[2] : null;
        bool? care = Caps.BatteryCare && Send(0x07, 0x92, 0) is { } b ? (b[0] & BatteryCareOn) != 0 : null;
        return new PeripheralState { Performance = perf, FanRpm = rpm, CpuBoost = cpu, GpuBoost = gpu, BatteryCare = care };
    }

    public void Apply(PeripheralSettings want, PeripheralState now)
    {
        if (want.BatteryCare is bool care && Caps.BatteryCare && care != now.BatteryCare)
            Send(0x07, 0x12, (byte)(ChargeLimit | (care ? BatteryCareOn : 0)));

        // Nothing chosen yet, and the laptop is in a mode RigControl doesn't offer: leave it alone.
        if ((want.Performance ?? now.Performance) is not int perf) return;
        if (perf == 1)
        {
            _fanFixed = false; // Custom: the laptop sets its fans itself
            int cpu = Math.Clamp(want.CpuBoost ?? now.CpuBoost ?? 1, 0, Caps.CpuBoostLevels.Length - 1);
            int gpu = Math.Clamp(want.GpuBoost ?? now.GpuBoost ?? 1, 0, Caps.GpuBoostLevels.Length - 1);
            if (now.Performance == 1 && cpu == now.CpuBoost && gpu == now.GpuBoost) return;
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
            int rpm = want.FanRpm ?? now.FanRpm ?? 0;
            if (rpm != 0) rpm = Math.Clamp((int)Math.Round(rpm / 100.0) * 100, Caps.FanRpmMin, Caps.FanRpmMax);
            _fanFixed = rpm != 0; // also when it's already set (RigControl started again): it's RigControl's to hand back
            if (now.Performance == 0 && rpm == now.FanRpm) return;
            SetBalanced(rpm);
        }
    }

    /// <summary>Balanced, with the fans at a fixed speed or (0) left to the laptop.</summary>
    void SetBalanced(int rpm)
    {
        foreach (var zone in Zones)
        {
            Send(0x0D, 0x82, 0, zone, 0, 0);
            Send(0x0D, 0x02, 0, zone, Balanced, (byte)(rpm == 0 ? 0 : 1));
            if (rpm != 0) Send(0x0D, 0x01, 0, zone, (byte)(rpm / 100));
        }
        _fanFixed = rpm != 0;
    }

    public void Dispose()
    {
        // RigControl's rule for every fan: when it stops, the hardware takes its fans back.
        if (_fanFixed) try { SetBalanced(0); } catch { /* unplugged or going away: nothing to hand back */ }
        _owner?.Dispose();
    }
}
