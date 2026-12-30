using System.Diagnostics;
using LibreHardwareMonitor.Hardware;

namespace RigControl.Core;

/// <summary>A temperature reading. Id is stable across runs (LHM identifier or our own).</summary>
public sealed class TempSensor(string id, string name, string device)
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Device { get; } = device;
    public float? Value { get; internal set; }
}

/// <summary>A controllable fan channel, with its paired speed reading when the hardware has one.</summary>
public abstract class FanChannel(string id, string name, string device)
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Device { get; } = device;
    public float? Rpm { get; protected internal set; }
    /// <summary>Duty the hardware reports (or the last one we set when it reports none).</summary>
    public float? Duty { get; protected internal set; }
    /// <summary>Whether something is plugged in, when the hardware can tell (null = unknown).</summary>
    public bool? Connected { get; protected internal set; }
    /// <summary>One of a graphics card's own fans. The card runs them itself unless you switch them over (<see cref="AppConfig.CardControl"/>).</summary>
    public static bool OnCard(string id) => id.Contains("gpu", StringComparison.OrdinalIgnoreCase);
    public bool Card => OnCard(Id);
    /// <summary>The slowest and fastest speed the hardware takes, in percent.</summary>
    public virtual double Min => 0;
    public virtual double Max => 100;
    /// <summary>Why its speed can only be read, or null when it can be set.</summary>
    public virtual string? ReadOnly => null;
    public abstract void Set(float percent);
    /// <summary>Give the channel back to the hardware's own control (BIOS / firmware / safe duty).</summary>
    public abstract void Release();
}

/// <summary>
/// Owns every hardware backend. Not thread-safe: call Update/Set from one thread (the engine's).
/// </summary>
public sealed class HardwareHub : IDisposable
{
    readonly Computer _lhm = new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMotherboardEnabled = true,
        IsControllerEnabled = true,
        IsStorageEnabled = true,
    };
    readonly List<IHardware> _lhmHardware = [];
    readonly List<(ISensor sensor, TempSensor temp)> _lhmTemps = [];
    readonly List<LhmFan> _lhmFans = [];
    readonly List<Hue2Device> _hue2 = [];
    LiquidctlBridge? _liquidctl;

    public List<TempSensor> Temps { get; } = [];
    public List<FanChannel> Fans { get; } = [];
    public List<string> Problems { get; } = [];
    internal IReadOnlyList<Hue2Device> Hue2 => _hue2;

    /// <summary>Devices that can run on either driver: key -> (label, current driver).</summary>
    public List<DriverChoice> DriverChoices { get; } = [];

    /// <param name="drivers">Per-device driver overrides (<see cref="AppConfig.Drivers"/>).</param>
    public void Open(IReadOnlyDictionary<string, string>? drivers = null)
    {
        drivers ??= new Dictionary<string, string>();
        if (Demo.On) { Demo.Fill(this); return; }
        try
        {
            _lhm.Open();
            foreach (var hw in _lhm.Hardware) Collect(hw);
        }
        catch (Exception e) { Problems.Add($"LibreHardwareMonitor: {e.Message}"); }

        // NZXT HUE 2: native driver unless the device was switched to liquidctl.
        var toLiquidctl = new HashSet<string>();
        var nativePaths = new List<string>();
        foreach (var (serial, product, path) in Hue2Device.Present())
        {
            var key = Hue2Device.DriverKey(serial);
            var useLiquidctl = drivers.TryGetValue(key, out var d) && d == DriverChoice.Liquidctl && LiquidctlBridge.Available;
            if (useLiquidctl) toLiquidctl.Add(serial); else nativePaths.Add(path);
            DriverChoices.Add(new DriverChoice(key, $"{product} · {(serial.Length > 4 ? serial[^4..] : serial)}",
                useLiquidctl ? DriverChoice.Liquidctl : DriverChoice.Native, LiquidctlBridge.Available));
        }
        foreach (var dev in Hue2Device.FindAll(Problems, toLiquidctl))
        {
            _hue2.Add(dev);
            Fans.AddRange(dev.Channels);
        }

        // Everything else liquidctl knows (Corsair, Kraken, Asetek, ...), never the devices handled natively above.
        _liquidctl = LiquidctlBridge.StartIfUseful(nativePaths, Hue2Device.Supported.ToHashSet(), toLiquidctl.Count > 0, Problems);
        foreach (var dev in _liquidctl?.Devices ?? [])
        {
            Fans.AddRange(dev.Fans);
            Temps.AddRange(dev.Temps);
        }
        Update();
    }

    /// <summary>
    /// The fan controllers plugged in now (HUE 2, and other liquidctl vendors' HID devices), as one string that changes
    /// when one is plugged in or out. USB controllers often appear seconds after logon, after the first scan.
    /// </summary>
    public static string FanControllersPresent()
    {
        if (Demo.On) return "";
        var native = Hue2Device.Supported.ToHashSet();
        // ponytail: HID only; a liquidctl device on plain USB (libusb) needs the Rescan button
        return string.Join("|", HidSharp.DeviceList.Local.GetHidDevices()
            .Where(d => native.Contains((d.VendorID, d.ProductID)) || LiquidctlBridge.IsCandidate(d.VendorID, d.ProductID, native))
            .Select(d => d.DevicePath).Order());
    }

    void Collect(IHardware hw)
    {
        _lhmHardware.Add(hw);
        hw.Update();
        var speeds = hw.Sensors.Where(s => s.SensorType == SensorType.Fan).ToList();
        foreach (var s in hw.Sensors)
        {
            if (s.SensorType == SensorType.Temperature)
            {
                var t = new TempSensor(s.Identifier.ToString(), s.Name, hw.Name);
                _lhmTemps.Add((s, t));
                Temps.Add(t);
            }
            else if (s.SensorType == SensorType.Control && s.Control != null)
            {
                // LHM numbers a chip's controls and speed readings the same way: control/N <-> fan/N.
                var rpm = speeds.FirstOrDefault(f => f.Index == s.Index);
                var fan = new LhmFan(s, rpm, hw.Name);
                _lhmFans.Add(fan);
                Fans.Add(fan);
            }
        }
        // A graphics card whose fans the driver only lets us read (Intel): shown all the same.
        if (hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            foreach (var s in speeds.Where(s => !hw.Sensors.Any(c => c.SensorType == SensorType.Control && c.Control != null && c.Index == s.Index)))
            {
                var fan = new LhmFan(null, s, hw.Name);
                _lhmFans.Add(fan);
                Fans.Add(fan);
            }
        foreach (var sub in hw.SubHardware) Collect(sub);
    }

    /// <summary>
    /// Set while a graphics card's fan is driven: its temperature is then asked for a second time, from NVIDIA's own
    /// library, because LibreHardwareMonitor keeps showing the last value when the driver stops answering.
    /// </summary>
    public volatile bool CheckCards;
    bool _cardsDead;

    /// <summary>
    /// Reading an NVIDIA card takes 20 ms of processor time (nearly all of what the fan loop uses), so it's read every
    /// other second; a card doesn't heat up faster than that matters.
    /// </summary>
    static readonly TimeSpan GpuEvery = TimeSpan.FromSeconds(1.9);
    long _gpuRead;

    public void Update()
    {
        if (Demo.On) { Demo.Tick(); return; }
        bool gpus = _gpuRead == 0 || Stopwatch.GetElapsedTime(_gpuRead) >= GpuEvery;
        if (gpus) _gpuRead = Stopwatch.GetTimestamp();
        foreach (var hw in _lhmHardware)
        {
            if (!gpus && hw.HardwareType == HardwareType.GpuNvidia) continue;
            long start = Stopwatch.GetTimestamp();
            try { hw.Update(); } catch { /* one flaky chip must not stop the loop */ }
            NoteSlow(hw.Name, start);
        }
        if (!CheckCards) _cardsDead = false; else if (gpus) _cardsDead = !Nvml.Answers();
        foreach (var (s, t) in _lhmTemps) t.Value = _cardsDead && t.Id.StartsWith("/gpu-nvidia") ? null : s.Value;
        foreach (var f in _lhmFans) f.Refresh();
        foreach (var d in _hue2) d.Refresh();
        if (_liquidctl is not null)
        {
            long start = Stopwatch.GetTimestamp();
            _liquidctl.Update();
            NoteSlow("liquidctl helper", start);
        }
    }

    /// <summary>
    /// For the checks: how long each piece of hardware takes to read, in all and on the processor. Fan and lighting
    /// controllers are left out: a RigControl that's running talks to those.
    /// </summary>
    internal static IEnumerable<string> Timing(int times)
    {
        var pc = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true, IsStorageEnabled = true };
        pc.Open();
        try
        {
            foreach (var hw in pc.Hardware.SelectMany(h => h.SubHardware.Prepend(h)))
            {
                var before = Process.GetCurrentProcess().TotalProcessorTime;
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < times; i++) hw.Update();
                double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds / times;
                double cpu = (Process.GetCurrentProcess().TotalProcessorTime - before).TotalMilliseconds / times;
                yield return $"{ms,7:0.00} ms, {cpu,6:0.00} on the processor  {hw.Name} ({hw.HardwareType}, {hw.Sensors.Count(s => s.SensorType == SensorType.Temperature)} temperatures)";
            }
        }
        finally { pc.Close(); }
    }

    public const double SlowMs = 200;
    static readonly TimeSpan SlowLogEvery = TimeSpan.FromMinutes(10);
    readonly Dictionary<string, long> _slowLogged = [];

    /// <summary>
    /// Logs hardware that took over <see cref="SlowMs"/> to read: every reading waits for it, so it slows the fan
    /// loop (a drive waking up, a busy controller). At most once per device every 10 minutes.
    /// </summary>
    void NoteSlow(string what, long start)
    {
        var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (ms < SlowMs) return;
        long now = Stopwatch.GetTimestamp();
        if (_slowLogged.TryGetValue(what, out var last) && Stopwatch.GetElapsedTime(last, now) < SlowLogEvery) return;
        _slowLogged[what] = now;
        AppConfig.Log?.Invoke($"slow hardware: reading {what} took {ms:0} ms");
    }

    /// <summary>Sends the duties set since the last flush (devices that batch their commands).</summary>
    public void Flush()
    {
        foreach (var d in _hue2)
        {
            try { d.Flush(); } catch { }
        }
        _liquidctl?.Flush();
    }

    /// <summary>Closes devices without touching fans; whoever drove them releases them first.</summary>
    public void Dispose()
    {
        foreach (var d in _hue2) d.Dispose();
        _liquidctl?.Dispose();
        try { _lhm.Close(); } catch { }
    }
}

/// <summary>A device that can run on RigControl's own driver or on liquidctl.</summary>
public sealed record DriverChoice(string Key, string Label, string Current, bool LiquidctlAvailable)
{
    public const string Native = "native";
    public const string Liquidctl = "liquidctl";
}

sealed class LhmFan(ISensor? control, ISensor? rpm, string device)
    : FanChannel((control ?? rpm)!.Identifier.ToString(), (control ?? rpm)!.Name, device)
{
    public override double Min => Card ? control?.Control?.MinSoftwareValue ?? 0 : 0;
    public override double Max => Card && control?.Control?.MaxSoftwareValue is > 0 and var most ? most : 100;
    public override string? ReadOnly => control is null ? "The card's driver only reports this fan's speed. It can't be set from here." : null;
    public override void Set(float percent) => control!.Control!.SetSoftware(Math.Clamp(percent, 0, 100));
    // By the fan's own number. LibreHardwareMonitor's Close() counts from 0 instead, which misses a fan on cards that
    // number theirs from 1: every driven fan has to be released here before the drivers are closed.
    public override void Release() => control?.Control!.SetDefault();

    internal void Refresh()
    {
        Rpm = rpm?.Value;
        Duty = control?.Value;
    }
}

/// <summary>Whether NVIDIA's driver still answers. Only reads.</summary>
static class Nvml
{
    [System.Runtime.InteropServices.DllImport("nvml.dll")] static extern int nvmlInit_v2();
    [System.Runtime.InteropServices.DllImport("nvml.dll")] static extern int nvmlDeviceGetCount_v2(out uint count);
    [System.Runtime.InteropServices.DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr card);
    [System.Runtime.InteropServices.DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr card, int sensor, out uint celsius);
    static bool? _there;

    /// <summary>False when a card's temperature can't be read now. True where the library isn't installed: there's nothing to ask then.</summary>
    public static bool Answers()
    {
        try
        {
            if (_there == false) return true;
            if (_there is null) { if (nvmlInit_v2() != 0) { _there = false; return true; } _there = true; }
            if (nvmlDeviceGetCount_v2(out var n) != 0) return false;
            for (uint i = 0; i < n; i++) if (nvmlDeviceGetHandleByIndex_v2(i, out var card) != 0 || nvmlDeviceGetTemperature(card, 0, out _) != 0) return false;
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { _there = false; return true; }
    }
}
