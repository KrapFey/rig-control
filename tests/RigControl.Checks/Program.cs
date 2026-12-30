using RigControl.Core;

if (args.Contains("--probe")) { Probe(); return 0; }
if (args.Contains("--razer-try"))
{
    // Changes settings on the Razer mice and microphones plugged in, one at a time: change, read back, put back, read again.
    // Only ones it can put back exactly: nothing that isn't set, and of the buttons only the two side ones.
    AppConfig.Log = m => Console.WriteLine($"      {m}");
    int bad = 0;
    foreach (var p in (IPeripheral[])[.. RazerMouse.FindAll(), .. RazerMicrophone.FindAll()])
    {
        var before = p.Read();
        Console.WriteLine($"{p.Key} {p.Name}");
        void Try(string what, PeripheralSettings change, PeripheralSettings restore, Func<PeripheralState, bool> changed)
        {
            bool took = false, back = false;
            try { p.Apply(change, p.Read()); took = changed(p.Read()); }
            catch (Exception e) { Console.WriteLine($"      {e.Message}"); }
            finally
            {
                // A busy moment (another program talking to the device) mustn't leave it changed.
                for (int i = 0; i < 5 && !back; i++)
                    try { if (i > 0) Thread.Sleep(100); p.Apply(restore, p.Read()); back = p.Read().SameAs(before); } catch { }
            }
            if (!took || !back) bad++;
            Console.WriteLine($"   {(took ? "ok  " : "FAIL")} {what}{(back ? ", put back" : "  -- NOT PUT BACK")}");
        }
        if (before is { Stages: { Count: > 1 } st, ActiveStage: int active, Dpi: int dpi })
        {
            int other = active == 1 ? 1 : 0; // a stage that isn't in use
            List<int> moved = [.. st];
            moved[other] += 100;
            Try($"DPI stage {other + 1}: {st[other]} -> {moved[other]}", new() { Stages = moved, ActiveStage = active, Dpi = dpi }, new() { Stages = st, ActiveStage = active, Dpi = dpi }, s => s.Stages?.SequenceEqual(moved) == true);
            Try($"DPI: {dpi} -> {dpi - 100}", new() { Dpi = dpi - 100 }, new() { Stages = st, ActiveStage = active, Dpi = dpi }, s => s.Dpi == dpi - 100);
        }
        if (before.PollRate is int hz && p.Caps.PollRates.FirstOrDefault(r => r != hz) is > 0 and var rate)
            Try($"polling: {hz} -> {rate} Hz", new() { PollRate = rate }, new() { PollRate = hz }, s => s.PollRate == rate);
        foreach (var x in p.Caps.Extras)
        {
            if (x.Live || before.Extras?.TryGetValue(x.Id, out var was) != true || was < 0) continue; // live ones (mute, sample rate) would disturb a call
            bool button = x.Id.StartsWith("button");
            if (button && (was == 0 || x.Id is not ("button4" or "button5" or "button4shift" or "button5shift"))) continue;
            int to = button ? Array.IndexOf(x.Choices, "Key: F24") : x.Choices.Length > 0 ? (was + 1) % x.Choices.Length : x.Max > x.Min ? (was < x.Max ? was + 1 : was - 1) : 1 - was;
            string Say(int v) => x.Choices.Length > 0 ? x.Choices[v] : x.Max > x.Min ? v + x.Unit : v == 1 ? "on" : "off";
            Try($"{x.Group}: {x.Label}: {Say(was)} -> {Say(to)}", new() { Extras = new() { [x.Id] = to } }, new() { Extras = new() { [x.Id] = was } }, s => s.Extras?.GetValueOrDefault(x.Id, -1) == to);
        }
        Console.WriteLine($"   everything as it was: {(p.Read().SameAs(before) ? "yes" : "NO")}");
        p.Dispose();
    }
    return bad;
}
if (args.Contains("--timing")) // what reading each piece of hardware costs, and what it's read for (read-only; as administrator for all of it)
{
    foreach (var reading in HardwareHub.Timing(20)) Console.WriteLine(reading);
    return 0;
}
if (args.Contains("--razer"))
{
    // Read-only: what each Razer device reports. Never writes a setting.
    foreach (var p in (IPeripheral[])[.. RazerMouse.FindAll(), .. RazerKeyboard.FindAll(), .. RazerLaptop.FindAll(), .. RazerHeadset.FindAll(), .. RazerMicrophone.FindAll(), .. RazerGamepad.FindAll(), .. RazerGear.FindAll(), .. RazerSerial.FindAll(), .. Webcam.FindAll(), .. DesktopMonitor.FindAll()])
    {
        var st = p.Read();
        if (args.Contains("--stages") && p is RazerMouse rm)
            Console.WriteLine(rm.ProbeStages() is { } probe ? $"   stage table (read-only probe, tid {probe.tid}): active {probe.active} of [{string.Join(", ", probe.stages)}]" : "   no stage table answered");
        Console.WriteLine($"{p.Key} {p.Name} | caps dpi<= {p.Caps.DpiMax} stages {p.Caps.MaxStages} poll [{string.Join(",", p.Caps.PollRates)}] sleep {p.Caps.SleepTimeout} battery {p.Caps.Battery}");
        Console.WriteLine($"   now: dpi {st.Dpi} stages [{string.Join(",", st.Stages ?? [])}] active {st.ActiveStage} poll {st.PollRate} sleep {st.SleepSeconds} lowbat {st.LowBatteryPercent} battery {st.BatteryPercent} charging {st.Charging}");
        foreach (var x in p.Caps.Extras.Where(x => st.Extras?.ContainsKey(x.Id) == true))
            Console.WriteLine($"   {x.Group}: {x.Label} = {(st.Extras![x.Id] is var v && x.Choices.Length > 0 ? v < 0 ? "not set" : x.Choices[v] : v + x.Unit)}");
        p.Dispose();
    }
    return 0;
}
if (args.Contains("--seiren"))
{
    // Lights the Seiren V3 Chroma's LEDs one at a time (white, the rest off), to see where each sits on the ring.
    // Only lighting is written; RigControl puts its own lighting back when it starts.
    if (System.Diagnostics.Process.GetProcessesByName("RigControl").Length > 0)
        Console.WriteLine("RigControl is running and will overwrite these frames: exit it first (tray icon -> Exit).");
    using var mic = SeirenV3.Open();
    if (mic is null) { Console.WriteLine("no Razer Seiren V3 Chroma found"); return 1; }
    mic.SetEffect(SeirenV3.Effect.Custom);
    mic.SetBrightness(255);
    for (int i = 0; i < SeirenV3.LedCount; i++)
    {
        var frame = new Rgb[SeirenV3.LedCount];
        frame[i] = new(255, 255, 255);
        mic.SetFrame(frame);
        Console.Write($"LED {i} is lit: note where it is on the ring (like a clock face: 12 = top), then press Enter ");
        if (Console.IsInputRedirected) { Thread.Sleep(3000); Console.WriteLine(); } else Console.ReadLine();
    }
    mic.SetFrame(new Rgb[SeirenV3.LedCount]);
    Console.WriteLine("done: all LEDs off. Start RigControl to get its lighting back.");
    return 0;
}
if (args.Contains("--logitech"))
{
    // Read-only: every HID++ 2.0 mouse or keyboard found and what it reports. Never writes a setting.
    var all = LogitechDevice.FindAll();
    if (all.Count == 0) Console.WriteLine("no Logitech HID++ 2.0 mouse or keyboard found");
    foreach (var p in all)
    {
        var st = p.Read();
        Console.WriteLine($"{p.Key} {p.Name} ({p.Kind}) | dpi {p.Caps.DpiMin}-{p.Caps.DpiMax} step {p.Caps.DpiStep} rates [{string.Join(",", p.Caps.PollRates)}] battery {p.Caps.Battery}");
        Console.WriteLine($"   now: dpi {st.Dpi} rate {st.PollRate} battery {st.BatteryPercent} charging {st.Charging}");
        p.Dispose();
    }
    return 0;
}
if (args.Contains("--apex")) // the Apex Pro plugged in: what it reads; with --try, temporary changes, each put back
{
    // Two programs asking at once get each other's answers (that once made RigControl forget its saved settings).
    if (System.Diagnostics.Process.GetProcessesByName("RigControl").Length > 0) { Console.WriteLine("RigControl is running and talks to the keyboard too: exit it first (tray icon -> Exit)."); return 1; }
    foreach (var kb in SteelSeriesKeyboard.FindAll())
    {
        var time = System.Diagnostics.Stopwatch.StartNew();
        var was = kb.Read();
        long first = time.ElapsedMilliseconds; time.Restart(); kb.Read();
        string Show(PeripheralState s) => $"{s.ActuationMm} mm, rapid trigger {s.RapidTrigger}, {string.Join(" ", s.Extras!.Where(e => kb.Caps.Extras.First(x => x.Id == e.Key).Key is null or 0x1A).Select(e => $"{e.Key}={e.Value}"))}";
        Console.WriteLine($"{kb.Name}: {Show(was)}\n  first reading {first} ms, next {time.ElapsedMilliseconds} ms");
        if (args.Contains("--try"))
        {
            void Try(string what, int value)
            {
                int old = was.Extras!.GetValueOrDefault(what, -99);
                kb.Apply(new() { Extras = new() { [what] = value } }, kb.Read());
                int got = kb.Read().Extras!.GetValueOrDefault(what, -99);
                if (old >= 0) kb.Apply(new() { Extras = new() { [what] = old } }, kb.Read());
                Console.WriteLine($"  {what}: {old} -> {value}, reads {got}, {(got == value ? "ok" : "NOT TAKEN")}; back to {kb.Read().Extras!.GetValueOrDefault(what, -99)}");
            }
            foreach (var (what, value) in new[] { ("rapidDistance", 4), ("rapidTap", 1), ("tap04", 7), ("tap14", 8), ("key39", 2), ("key47", 9), ("keyE3", 2), ("deep1A", 3), ("deep08", 3), ("depth1A", 2), ("rapid1A", was.Extras!["rapid1A"] == 1 ? 0 : 1), ("distance1A", 4), ("screen", 2) }) Try(what, value);
            // The config in use loaded again from the keyboard's flash is the surest way back.
            int config = was.Extras!["config"];
            Try("config", config == 1 ? 2 : 1);
            Console.WriteLine($"  now {Show(kb.Read())}\n  as before: {kb.Read().SameAs(was)}");
        }
        kb.Dispose();
    }
    return 0;
}
if (args.Contains("--via"))
{
    // Read-only: VIA keyboards found and their lighting. Never writes a setting.
    var all = ViaKeyboard.FindAll();
    if (all.Count == 0) Console.WriteLine("no VIA keyboard (protocol 12+) with lighting found");
    foreach (var p in all)
    {
        var st = p.Read();
        Console.WriteLine($"{p.Key} {p.Name} | {p.Source} | brightness {st.LightBrightness} effect {st.LightEffect} speed {st.LightSpeed} hue {st.LightHue} sat {st.LightSaturation}");
        p.Dispose();
    }
    return 0;
}
if (args.Contains("--rgb"))
{
    // Read-only: list what an OpenRGB server reports (default port 6742).
    var port = args.SkipWhile(a => a != "--port").Skip(1).Select(int.Parse).FirstOrDefault(6742);
    using var orgb = new OpenRgbClient();
    orgb.ConnectAsync("127.0.0.1", port, "RigControl checks").Wait();
    Console.WriteLine($"server protocol {orgb.ServerProtocol}");
    foreach (var d in orgb.GetDevicesAsync().Result)
    {
        Console.WriteLine($"[{d.Index}] {d.Type} | {d.Name} | {d.Vendor} | leds {d.Leds.Count} | active {d.Modes.ElementAtOrDefault(d.ActiveMode)?.Name} | direct #{d.DirectModeIndex} | serial '{d.Serial}' | location '{d.Location}'");
        Console.WriteLine($"     modes: {string.Join(", ", d.Modes.Select(m => m.Name))}");
        Console.WriteLine($"     zones: {string.Join(", ", d.Zones.Select(z => $"{z.Name}({z.LedsCount}{(z.Matrix is null ? "" : $" {z.MatrixWidth}x{z.MatrixHeight}")})"))}");
    }
    return 0;
}
if (args.Contains("--lqprobe"))
{
    // Read-only: would the liquidctl helper start on this PC with no driver overrides?
    var m = typeof(HardwareHub).Assembly.GetType("RigControl.Core.LiquidctlBridge")!.GetMethod("CandidatePresent", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    Console.WriteLine($"candidate present: {m.Invoke(null, [Hue2Device.Supported.ToHashSet()])}");
    return 0;
}
if (args.Contains("--hid")) { RawHid(); return 0; }
if (args.Contains("--lhm"))
{
    // Read-only (needs admin): what the motherboard chip itself reports for its PWM controls and fan speeds.
    var pc = new LibreHardwareMonitor.Hardware.Computer { IsMotherboardEnabled = true };
    pc.Open();
    var chips = pc.Hardware.SelectMany(h => h.SubHardware).ToList();
    int seconds = args.Contains("--long") ? 25 : 6;
    for (int t = 0; t < seconds; t++)
    {
        foreach (var chip in chips)
        {
            chip.Update();
            var ctl = chip.Sensors.Where(s => s.SensorType == LibreHardwareMonitor.Hardware.SensorType.Control).Select(s => $"{s.Index}:{s.Value:0}%({s.Control?.ControlMode})");
            var rpm = chip.Sensors.Where(s => s.SensorType == LibreHardwareMonitor.Hardware.SensorType.Fan).Select(s => $"{s.Index}:{s.Value:0}");
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} {chip.Name}  pwm {string.Join(" ", ctl)}  rpm {string.Join(" ", rpm)}");
        }
        Thread.Sleep(1000);
    }
    pc.Close(); // Close() only restores controls this instance changed: none
    return 0;
}
if (args.Contains("--watch"))
{
    // Read-only: duty/rpm of every HUE 2 controller once a second for 8 s.
    var streams = HidSharp.DeviceList.Local.GetHidDevices(0x1E71).Where(d => d.GetMaxInputReportLength() == 64)
        .Select(d => (tag: d.GetSerialNumber()[^4..], hs: d.Open())).ToList();
    for (int t = 0; t < 8; t++)
    {
        var row = new List<string>();
        foreach (var (tag, hs) in streams)
        {
            hs.ReadTimeout = 700;
            string v = "?";
            for (int k = 0; k < 6; k++)
            {
                try { var m = hs.Read(); if (m[0] == 0x67 && m[1] == 0x02) { v = $"{m[40]}/{m[41]}/{m[42]}% {m[24] | m[25] << 8}/{m[26] | m[27] << 8}/{m[28] | m[29] << 8}rpm"; break; } }
                catch (TimeoutException) { break; }
            }
            row.Add($"{tag} {v}");
        }
        Console.WriteLine($"{t}s  " + string.Join("   ", row));
        Thread.Sleep(300);
    }
    foreach (var (_, hs) in streams) hs.Dispose();
    return 0;
}

int failed = 0;
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) failed++; }
bool Near(double a, double b) => Math.Abs(a - b) < 0.01;

// --- curve math
List<CurvePoint> line = [new(35, 30), new(85, 100)];
Check(Near(CurveMath.Interpolate(line, 20), 30), "below first point -> first percent");
Check(Near(CurveMath.Interpolate(line, 60), 65), "midpoint interpolates");
Check(Near(CurveMath.Interpolate(line, 99), 100), "above last point -> last percent");
Check(Near(CurveMath.Interpolate([], 50), 100), "no points -> 100 (fail safe)");

// --- fan step logic
var s = new FanSettings { StepUp = 8, StepDown = 8, StartPercent = 16, StopPercent = 7, MinPercent = 0 };
Check(Near(CurveMath.NextDuty(100, 30, s), 38), "step up limited to +8");
Check(Near(CurveMath.NextDuty(0, 30, s), 22), "step down limited to -8");
Check(Near(CurveMath.NextDuty(5, null, s), 0), "below stop -> 0");
Check(Near(CurveMath.NextDuty(10, 0, s), 16), "spin-up from 0 kicks to start percent");
Check(Near(CurveMath.NextDuty(10, null, new FanSettings { MinPercent = 25 }), 25), "min percent clamps");

// A stopped fan: 0 rpm for 10 s at 30 %+, after it was seen spinning. Empty headers and slow spin-ups never alarm.
{
    var w = new StallWatch();
    Check(!w.Update(0, 80, 0) && !w.Update(0, 80, 60), "stall: a fan never seen spinning (empty header) never alarms");
    w.Update(900, 50, 61);
    Check(!w.Update(0, 50, 62) && !w.Update(0, 50, 71.9), "stall: not yet after under 10 s at 0 rpm");
    Check(w.Update(0, 50, 72), "stall: 0 rpm for 10 s at 50 % is a stopped fan");
    Check(!w.Update(0, 20, 73), "stall: below 30 % a 0 rpm fan may just be stopping on purpose");
    Check(!w.Update(0, 50, 74) && !w.Update(null, 50, 90), "stall: the clock restarts, and no reading (null) isn't 0 rpm");
    Check(!w.Update(800, 50, 95), "stall: spinning again clears it");
}
// Cooling profiles: the one in use is Curves + Fans; switching puts it away and takes another out. Names stay with fans.
{
    var cp = new AppConfig { Curves = [new CurveDef { Name = "Calm" }] };
    cp.Fans["f1"] = new FanSettings { Name = "Front", Enabled = true, Curve = "Calm" };
    Check(cp.CoolingProfileNames().SequenceEqual(["Default"]), "profiles: a fresh config has one, Default");
    cp.AddCooling("Gaming");
    Check(cp.ActiveCooling == "Gaming" && cp.Curves[0].Name == "Calm" && cp.Fans["f1"].Curve == "Calm" && cp.CoolingProfileNames().SequenceEqual(["Default", "Gaming"]),
          "profiles: a new one starts as a copy of the one in use");
    cp.Curves[0].Name = "Loud"; cp.Fans["f1"].Curve = "Loud"; cp.Fans["f1"].MinPercent = 40;
    cp.Fans["f1"].Name = "Front intake";
    cp.SwitchCooling("Default");
    Check(cp.ActiveCooling == "Default" && cp.Curves[0].Name == "Calm" && cp.Fans["f1"] is { Curve: "Calm", MinPercent: 0 },
          "profiles: switching brings back the other's curves and fan settings (the copy was separate)");
    Check(cp.Fans["f1"].Name == "Front intake", "profiles: a fan renamed in one profile keeps the name in the others");
    cp.SwitchCooling("Gaming");
    Check(cp.Curves[0].Name == "Loud" && cp.Fans["f1"] is { Curve: "Loud", MinPercent: 40 }, "profiles: ...and switching back restores those");
    cp.Fans["f9"] = new FanSettings();
    cp.MoveHue2Settings("S", toLiquidctl: false); // nothing to move, just must not throw
    cp.CoolingProfiles[0].Fans["nzxt-hue2/S/fan/1"] = new FanSettings { Curve = "Calm" };
    cp.MoveHue2Settings("S", toLiquidctl: true);
    Check(cp.CoolingProfiles[0].Fans.ContainsKey("liquidctl/S/fan1"), "profiles: a driver switch moves the fan's settings in profiles not in use too");
    var rt = AppConfig.Load(WriteTemp(cp));
    Check(rt.ActiveCooling == "Gaming" && rt.CoolingProfiles.Single().Name == "Default" && rt.CoolingProfiles[0].Curves[0].Name == "Calm", "profiles: saved and loaded");
    cp.DeleteCooling();
    Check(cp.ActiveCooling == "Default" && cp.CoolingProfiles.Count == 0 && cp.Curves[0].Name == "Calm" && cp.Fans["f1"].Name == "Front intake",
          "profiles: deleting the one in use switches to another");
    cp.DeleteCooling();
    Check(cp.ActiveCooling == "Default", "profiles: the last one can't be deleted");
}
static string WriteTemp(AppConfig c) { var p = Path.Combine(Path.GetTempPath(), $"rigcontrol-profiles-{Guid.NewGuid():N}.json"); c.Save(p); return p; }

// Cooling presets: valid shapes that always end at 100 %, the right shape for each sensor, mix and flat untouched.
{
    bool allValid = true;
    foreach (var kind in Enum.GetValues<SensorKind>())
        foreach (var preset in CoolingPresets.All)
        {
            var shape = CoolingPresets.Shape(kind, preset);
            allValid &= shape.Count >= 2 && shape[^1].Percent == 100 && shape.Zip(shape.Skip(1)).All(p => p.First.Temp < p.Second.Temp && p.First.Percent <= p.Second.Percent)
                        && shape.All(p => p.Temp is >= 20 and <= 100 && p.Percent is >= 0 and <= 100);
        }
    Check(allValid, "presets: every shape rises, stays on the graph and ends at 100 %");
    Check(CoolingPresets.All.All(p => CurveMath.Interpolate(CoolingPresets.Shape(SensorKind.Cpu, p), 90) == 100)
          && CoolingPresets.All.All(p => CurveMath.Interpolate(CoolingPresets.Shape(SensorKind.Liquid, p), 45) == 100),
          "presets: full speed by 90 °C on a CPU and 45 °C coolant, even Silent");
    Check(CurveMath.Interpolate(CoolingPresets.Shape(SensorKind.Cpu, CoolingPreset.Silent), 60) < CurveMath.Interpolate(CoolingPresets.Shape(SensorKind.Cpu, CoolingPreset.Balanced), 60)
          && CurveMath.Interpolate(CoolingPresets.Shape(SensorKind.Cpu, CoolingPreset.Balanced), 60) < CurveMath.Interpolate(CoolingPresets.Shape(SensorKind.Cpu, CoolingPreset.Performance), 60),
          "presets: at 60 °C, Silent < Balanced < Performance");
    Check(CoolingPresets.KindOf("/intelcpu/0/temperature/0", "CPU Package") == SensorKind.Cpu
          && CoolingPresets.KindOf("/gpu-nvidia/0/temperature/0", "GPU Core") == SensorKind.Gpu
          && CoolingPresets.KindOf("liquidctl/abc/temp/Liquid temperature", "Liquid temperature") == SensorKind.Liquid
          && CoolingPresets.KindOf("/lpc/it8689e/temperature/2", "VRM MOS") == SensorKind.Other
          && CoolingPresets.KindOf(null, null) == SensorKind.Other,
          "presets: CPU, GPU, coolant and other sensors told apart");
    var g = new CurveDef { Name = "G", Source = "/gpu-nvidia/0/temperature/0", Points = [new(30, 30), new(80, 100)] };
    var mixCurve = new CurveDef { Name = "M", Kind = CurveKind.Mix, Inputs = ["G"] };
    var flat = new CurveDef { Name = "F", Kind = CurveKind.Flat, Percent = 55 };
    int n = CoolingPresets.ApplyAll([g, mixCurve, flat], CoolingPreset.Silent, id => id.Contains("gpu") ? "GPU Core" : null);
    Check(n == 1 && g.Points.SequenceEqual(CoolingPresets.Shape(SensorKind.Gpu, CoolingPreset.Silent)) && g is { Deadband: 3, ResponseSeconds: 4 }
          && mixCurve.Points.Count == 0 && flat.Percent == 55, "presets: a graph curve reshaped for its sensor; mix and flat left alone");
}

// Starter setup: curves for what this PC has, fans guessed from where they're connected, pumps left alone.
{
    StarterFan F(string id, string name, string device) => new(id, name, device);
    var fans = new[]
    {
        F("/lpc/it8689e/control/0", "CPU Fan", "Motherboard"),
        F("liquidctl/k/pump", "Pump", "NZXT Kraken · 1A2B"),
        F("liquidctl/k/fan1", "Fan 1", "NZXT Kraken · 1A2B"),
        F("/gpu-nvidia/0/control/0", "GPU Fan", "RTX 4070"),
        F("/lpc/it8689e/control/1", "System Fan #1", "Motherboard"),
    };
    string? Name(string id) => id.Contains("Liquid") ? "Liquid temperature" : null;
    var plan = StarterSetup.Plan("/intelcpu/0/temperature/0", "/gpu-nvidia/0/temperature/0", ("liquidctl/k/temp/Liquid", "NZXT Kraken · 1A2B"),
        fans, CoolingPreset.Balanced, Name);
    string? Follows(string id) => plan.Fans.Single(c => c.Fan.Id == id).Curve;
    Check(plan.Curves.Select(c => c.Name).SequenceEqual(["CPU", "GPU", "Liquid", "Case"])
          && plan.Curves.Single(c => c.Name == "Case") is { Kind: CurveKind.Mix, Mix: MixFunction.Max } cs && cs.Inputs.SequenceEqual(["CPU", "GPU"]),
          "starter: CPU, GPU and Liquid curves, and Case = the higher of CPU and GPU");
    Check(plan.Curves[0].Points.SequenceEqual(CoolingPresets.Shape(SensorKind.Cpu, CoolingPreset.Balanced))
          && plan.Curves[2].Points.SequenceEqual(CoolingPresets.Shape(SensorKind.Liquid, CoolingPreset.Balanced)), "starter: each curve shaped for its sensor");
    Check(Follows("/lpc/it8689e/control/0") == "CPU" && Follows("liquidctl/k/fan1") == "Liquid" && Follows("/gpu-nvidia/0/control/0") is null
          && Follows("/lpc/it8689e/control/1") == "Case" && Follows("liquidctl/k/pump") is null,
          "starter: CPU header -> CPU, radiator -> Liquid, others -> Case, pump and graphics card left alone");
    var bare = StarterSetup.Plan("/amdcpu/0/temperature/0", null, null, fans, CoolingPreset.Silent, Name);
    Check(bare.Curves.Select(c => c.Name).SequenceEqual(["CPU", "Case"]) && bare.Fans.Single(c => c.Fan.Id == "/gpu-nvidia/0/control/0").Curve is null
          && bare.Fans.Single(c => c.Fan.Id == "liquidctl/k/fan1").Curve == "Case",
          "starter: no GPU or coolant sensor -> no such curves, those fans follow Case");
    var cfgS = new AppConfig();
    cfgS.Fans["liquidctl/k/pump"] = new FanSettings { Manual = 70, Enabled = true };
    StarterSetup.Apply(plan, cfgS);
    Check(cfgS.Curves.Count == 4 && cfgS.Fans["/lpc/it8689e/control/1"] is { Enabled: true, Curve: "Case", Manual: null }
          && cfgS.Fans["liquidctl/k/pump"] is { Manual: 70 }, "starter: applied, the pump's own setting kept");
}

// The fan loop on the demo hardware: graph curves follow their sensor, fans follow their curve, and a swapped
// config is used from the next pass on (its lookups are kept between passes, so they must notice).
{
    Demo.On = true;
    try
    {
        var hub = new HardwareHub();
        hub.Open();
        var demoCfg = Demo.Config();
        foreach (var c in demoCfg.Curves) { c.Deadband = 0; c.ResponseSeconds = 0; }
        foreach (var f in demoCfg.Fans.Values) { f.StepUp = 0; f.StepDown = 0; f.StartPercent = 0; }
        using var engine = new FanEngine(hub, demoCfg);
        bool curvesRight = true, fansRight = true, sawRenamed = false;
        int passes = 0;
        using var done = new ManualResetEventSlim();
        engine.Updated += () => // on the loop's thread, before the next pass reads the sensors again
        {
            var used = engine.Config;
            foreach (var c in used.Curves.Where(c => c.Kind == CurveKind.Graph))
            {
                var t = hub.Temps.First(s => s.Id == c.Source).Value!.Value;
                // The engine ignores moves under 0.0001° even with no deadband, so the input it used is "about" t.
                curvesRight &= engine.CurveInputs.TryGetValue(c.Name, out var input) && Math.Abs(input - t) < 0.001
                    && engine.CurveOutputs.TryGetValue(c.Name, out var o) && Math.Abs(o - CurveMath.Interpolate(c.Points, input)) < 1e-9;
            }
            foreach (var (id, s) in used.Fans.Where(f => f.Value.Enabled && f.Value.Curve is not null && f.Value.Manual is null))
                if (engine.CurveOutputs.TryGetValue(s.Curve!, out var o))
                    fansRight &= engine.Status[id].Target == CurveMath.NextDuty(o, null, s);
            sawRenamed |= engine.CurveOutputs.ContainsKey("Renamed");
            if (++passes == 2)
            {
                var next = used.Clone();
                var g = next.Curves.First(c => c.Kind == CurveKind.Graph);
                foreach (var f in next.Fans.Values.Where(f => f.Curve == g.Name)) f.Curve = "Renamed";
                foreach (var m in next.Curves) m.Inputs = [.. m.Inputs.Select(i => i == g.Name ? "Renamed" : i)];
                g.Name = "Renamed";
                engine.Apply(next);
            }
            if (passes == 4) done.Set();
        };
        engine.Start();
        Check(done.Wait(TimeSpan.FromSeconds(15)), "fan loop: runs passes on the demo hardware");
        Check(curvesRight, "fan loop: each graph curve gives its points' value at its sensor's temperature");
        Check(fansRight, "fan loop: each fan on a curve runs at that curve's output");
        Check(sawRenamed, "fan loop: a swapped config (a curve renamed) is used from the next pass");
    }
    finally { Demo.On = false; }
}

// A graphics card's fans: the card's own until you switch them over, and its own again whenever something is wrong.
{
    const string A = "/gpu-nvidia/0/control/1", B = "/gpu-nvidia/0/control/2";
    var hub = new HardwareHub(); TestCard a = new(A), b = new(B); var temp = new TempSensor("/gpu-nvidia/0/temperature/0", "GPU Core", "Card") { Value = 50 };
    hub.Fans.AddRange([a, b]); hub.Temps.Add(temp);
    AppConfig Cfg(double? manual, params string[] on)
    {
        var c = new AppConfig { CardControl = [.. on] }; c.Curves.Add(new() { Name = "GPU", Source = temp.Id, Points = [new(40, 10), new(60, 50), new(90, 70)] });
        foreach (var id in (string[])[A, B]) c.Fans[id] = new() { Enabled = true, Manual = manual, Curve = "GPU", StepUp = 0, StepDown = 0 };
        return c;
    }
    double now = 0; FanEngine e = new(hub, Cfg(60)); void Run(AppConfig c, double seconds = 1) { for (double end = now + seconds; now < end; now++) { a.Tick(); b.Tick(); e.Tick(c, now); } }
    var one = Cfg(60, A);
    Run(Cfg(60), 5); Check(a.Told is null && b.Told is null && a.Sets + b.Sets + a.Releases + b.Releases == 0 && e.Status[A].Error is null, "card fans: with settings and Enabled, but not switched over, the card is never touched");
    e.Identify(A); e.Hold(A, 100, 5); Run(Cfg(60), 2); Check(a.Sets == 0, "card fans: identify and spin-up don't take one over either");
    Run(one, 3); Check(a.Told == 60 && b.Sets == 0, "card fans: switched over, one runs at its fixed speed and the other stays the card's");
    Run(Cfg(60)); Check(a.Told is null && a.Releases == 1, "card fans: Automatic hands it back in the same pass");
    Run(Cfg(10, A)); Check(a.Told == 30, "card fans: never told less than the card's minimum");
    a.Most = 90; Run(Cfg(100, A)); Check(a.Told == 90, "card fans: nor more than its maximum"); a.Most = 100;
    var stops = Cfg(null, A); stops.Fans[A].LetCardStop = true; temp.Value = 44; Run(stops); Check(a.Told is null && e.Status[A] is { Target: null, Error: null }, "card fans: below the minimum the card takes over, if you chose that");
    temp.Value = 56; Run(stops, 3); bool waits = a.Told is null; Run(stops, 9); Check(waits && a.Told == 42, "card fans: back above it, only after ten seconds");
    temp.Value = 80; Run(Cfg(30, A)); bool warm = a.Told == 60; temp.Value = 88; Run(Cfg(30, A)); Check(warm && a.Told == 100, "card fans: hot, it runs at the floor or faster, not at what was set");
    temp.Value = null; Run(one); bool handed = a.Told is null && e.Status[A].Error!.Contains("temperature"); temp.Value = 50; Run(one); Check(handed && a.Told == 60 && e.Status[A].Error is null, "card fans: handed back while the temperature can't be read, and taken again after");
    e.Sleep(); Run(one, 3); bool slept = a.Told is null; e.Woke(); Run(one); Check(slept && a.Told == 60, "card fans: handed back before sleep, taken again after");
    // a card that ignores what it's told
    a.Refuses = true; Run(Cfg(30, A), 5); a.Refuses = false; Run(one, 5); Check(a.Told == 60, "card fans: slow to follow isn't refusing");
    a.Refuses = true; Run(Cfg(90, A), 30); int sets = a.Sets; Run(Cfg(90, A), 60); Check(a.Told is null && a.Sets == sets && e.Status[A].Error!.Contains("90%"), "card fans: one that doesn't follow for 20 s is handed back, says so, and isn't tried again by itself");
    a.Refuses = false; Run(Cfg(90)); Run(Cfg(90, A)); Check(a.Told == 90 && e.Status[A].Error is null, "card fans: switched off and on, it's tried again");
    a.Throws = true; Run(Cfg(80, A)); Check(a.Told is null && e.Status[A].Error!.Contains("80%"), "card fans: an error while setting hands it back");
    a.Throws = false; Run(Cfg(90)); Run(one); a.Stuck = true; Run(Cfg(60)); bool stuck = e.Status[A].Error is not null; a.Stuck = false; Run(Cfg(60)); Check(stuck && a.Told is null && e.Status[A].Error is null, "card fans: handing back is tried until it works");
    a.Stands = true; Run(one, 30); Check(a.Told is null && e.Status[A].Error!.Contains("stands still"), "card fans: one that doesn't turn at the speed it was told is handed back"); a.Stands = false;
    Run(Cfg(60)); Run(Cfg(60, A, B), 2); bool both = a.Told == 60 && b.Told == 60; e.ReleaseDriven(); Check(both && a.Told is null && b.Told is null, "card fans: a crash or an exit hands back all of them");
    a.Told = 70; e = new(hub, one); temp.Value = null; now = 0; Run(one); Check(a.Told is null, "card fans: what a crashed run left at a fixed speed is handed back at the next start"); temp.Value = 50;
    e.Paused = true; Run(one); Check(a.Told is null, "card fans: another fan app running, they're the card's");

    // never by itself
    var mine = Cfg(60); var other = Cfg(60, A, B); other.CardControlAgreed = true; other.KeepCards(mine); Check(other.CardControl.Count == 0 && !other.CardControlAgreed, "card fans: a backup or an undo takes none over");
    var p = Cfg(60); p.AddCooling("Loud"); p.SwitchCooling("Default"); StarterSetup.Apply(StarterSetup.Plan(null, temp.Id, null, [new(A, "GPU Fan 1", "Card")], CoolingPreset.Performance, _ => null), p); Check(!p.Drives(A) && p.Fans[A].Enabled, "card fans: nor a profile or the starter setup");
    p.CardControl = [A]; Check(AppConfig.FromSnapshot(p.Snapshot()).Drives(A), "card fans: your switch is saved");
}

// The watchdog: bring RigControl back after it died without exiting, up to 3 times in 10 minutes, then give the
// fans to the hardware; never when it exited cleanly (no mark, or another process's) or Windows is ending.
Check(CrashGuard.Decide(10, 10, 0, false) == CrashGuard.Action.Restart, "watchdog: died without exiting -> start it again");
Check(CrashGuard.Decide(10, 10, CrashGuard.MaxRestarts, false) == CrashGuard.Action.ReleaseFans, "watchdog: keeps crashing -> fans back to the hardware");
Check(CrashGuard.Decide(10, null, 0, false) == CrashGuard.Action.None && CrashGuard.Decide(10, 11, 0, false) == CrashGuard.Action.None,
      "watchdog: a clean exit (no mark, or a newer run's mark) -> nothing");
Check(CrashGuard.Decide(10, 10, 0, true) == CrashGuard.Action.None, "watchdog: Windows ending the session -> nothing");
{
    var keepFolder = AppConfig.Folder;
    AppConfig.Folder = Path.Combine(Path.GetTempPath(), $"rigcontrol-check-{Guid.NewGuid():N}");
    try
    {
        var boot = DateTime.Now.AddHours(-1);
        Check(CrashGuard.Begin(100, boot) is null && CrashGuard.MarkedPid() == 100, "session: first start, marked");
        Check(CrashGuard.Begin(200, boot) is not null && CrashGuard.MarkedPid() == 200, "session: a start after a run that didn't exit says so");
        CrashGuard.End(999);
        Check(CrashGuard.MarkedPid() == 200, "session: another process's exit doesn't clear this run's mark");
        CrashGuard.End(200);
        Check(CrashGuard.MarkedPid() is null && CrashGuard.Begin(300, boot) is null, "session: a clean exit, then a quiet start");
        CrashGuard.End(300);
        CrashGuard.Begin(400, boot);
        Check(CrashGuard.Begin(500, DateTime.Now.AddMinutes(1)) is null, "session: a mark from before Windows started isn't reported (power cut, forced shutdown)");
        var now = DateTime.Now;
        CrashGuard.NoteRestart(now.AddMinutes(-20));
        CrashGuard.NoteRestart(now.AddMinutes(-2));
        CrashGuard.NoteRestart(now.AddMinutes(-1));
        Check(CrashGuard.RecentRestarts(now) == 2, "watchdog: restarts counted within the last 10 minutes only");
    }
    finally
    {
        try { Directory.Delete(AppConfig.Folder, true); } catch { }
        AppConfig.Folder = keepFolder;
    }
}
Check(FanEngine.IsPump(new TestFan("AIO Pump"), null) && FanEngine.IsPump(new TestFan("Fan #2"), new FanSettings { Name = "Loop pump" })
      && !FanEngine.IsPump(new TestFan("Fan #2"), new FanSettings { Name = "Rear" }), "identify: pumps found by hardware name or your name");

// --- hysteresis: 3 degree deadband, 2 s response
var h = new Hysteresis();
Check(Near(h.Apply(50, 0, 3, 2, 85), 50), "first reading is used");
Check(Near(h.Apply(52, 1, 3, 2, 85), 50), "inside deadband ignored");
Check(Near(h.Apply(54, 2, 3, 2, 85), 50), "outside deadband waits for response time");
Check(Near(h.Apply(54, 4.1, 3, 2, 85), 54), "...then applies");
Check(Near(h.Apply(90, 4.2, 3, 2, 85), 90), "at/above curve top applies at once");

// --- FanControl import
var hw = new HardwareCatalog(
    [("/intelcpu/0/temperature/18", "CPU Package", "Intel Core i9"), ("/gpu-nvidia/0/temperature/0", "GPU Core", "RTX")],
    [
        ("/lpc/it8689e/0/control/0", "Fan #1", "ITE IT8689E"), // LHM 0.9.6 id format; FanControl wrote /lpc/it8689e/control/0
        ("/gpu-nvidia/0/control/1", "GPU Fan 1", "RTX"),
        ("nzxt-hue2/AAAA/fan/1", "Fan 1", "NZXT RGB & Fan Controller (3+6 channels) · AAAA"),
        ("nzxt-hue2/AAAA/fan/2", "Fan 2", "NZXT RGB & Fan Controller (3+6 channels) · AAAA"),
        ("nzxt-hue2/BBBB/fan/1", "Fan 1", "NZXT RGB & Fan Controller (3+6 channels) · BBBB"),
    ]);
var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fancontrol-sample.json"));
var (cfg, notes) = FanControlImport.Import(json, hw);
foreach (var n in notes) Console.WriteLine($"     note: {n}");

var cpu = cfg.Curves.Single(c => c.Name == "CPU");
Check(cpu.Kind == CurveKind.Graph && cpu.Source == "/intelcpu/0/temperature/18", "linear curve -> graph on same LHM sensor");
Check(cpu.Points.SequenceEqual([new(35, 30), new(85, 100)]) && cpu.Deadband == 3 && cpu.ResponseSeconds == 2, "linear curve points, deadband, response");
Check(cfg.Curves.Single(c => c.Name == "GPU").Source == "/gpu-nvidia/0/temperature/0", "NVApiWrapper sensor -> LHM GPU Core");
var mix = cfg.Curves.Single(c => c.Name == "Case");
Check(mix.Kind == CurveKind.Mix && mix.Inputs.SequenceEqual(["CPU", "GPU"]) && mix.Mix == MixFunction.Max, "mix curve");
Check(cfg.Curves.Single(c => c.Name == "Pts").Points.Count == 3, "graph curve points parsed");

Check(cfg.Fans["/lpc/it8689e/0/control/0"] is { Name: "CPU Front", Curve: "CPU", Enabled: true, StartPercent: 16 }, "LHM fan carried over");
Check(cfg.Fans["nzxt-hue2/AAAA/fan/2"] is { Name: "Front Mid", Curve: "Case" }, "liquidctl device #1 -> first NZXT controller");
Check(cfg.Fans["nzxt-hue2/BBBB/fan/1"] is { Name: "Bottom Front", Curve: "GPU" }, "liquidctl device #2 -> second NZXT controller");
Check(cfg.Fans["/gpu-nvidia/0/control/1"] is { Enabled: false }, "disabled control stays disabled");
Check(notes.Any(n => n.Contains("identical")), "ambiguous controllers are flagged");
Check(!cfg.Fans.ContainsKey("liquidctl/Missing#1/Fan1duty") && notes.Any(n => n.Contains("Ghost")), "unknown fan skipped with a note");

// --- FanControl.Liquidctl stable ids (made-up serials/paths, ids computed with the plugin's formula; HidSharp gives the path lower-case)
const string Hue = "NZXT RGB & Fan Controller (3+6 channels)";
Check(Hue2Device.LiquidctlStableId(Hue, "0123456789ABCDEF0123456789ABCDEF",
    @"\\?\hid#vid_1e71&pid_2020#7&1a2b3c4d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}") == 1660399584, "liquidctl id, controller A");
Check(Hue2Device.LiquidctlStableId(Hue, "FEDCBA9876543210FEDCBA98",
    @"\\?\hid#vid_1e71&pid_2011#8&5e6f7a8b&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}") == 1655589662, "liquidctl id, controller B");

// a HUE 2 that can't report its serial gets one from its path: CRC-32 (standard check value), never a per-run hash
Check(Hue2Device.PathSerial("123456789") == "cbf43926", "HUE 2 stand-in serial is stable across runs");
Check(LiquidctlBridge.IsCandidate(0x1B1C, 0x0C1C, new HashSet<(int, int)>()) && !LiquidctlBridge.IsCandidate(0x1E71, 0x2001, new HashSet<(int, int)>())
      && !LiquidctlBridge.IsCandidate(0x1E71, 0x2020, Hue2Device.Supported.ToHashSet()), "fan controller watch: liquidctl vendors yes, lighting-only and native no");

// aliases beat order-matching for identical controllers
var exact = FanControlImport.Import(json, hw with
{
    Aliases = new Dictionary<string, string>
    {
        ["liquidctl/NZXTRGB&FanController(3+6channels)#1660399584/Fan2duty"] = "nzxt-hue2/BBBB/fan/1",
        ["liquidctl/NZXTRGB&FanController(3+6channels)#1700000001/Fan1duty"] = "nzxt-hue2/AAAA/fan/2",
    },
});
Check(exact.Config.Fans["nzxt-hue2/BBBB/fan/1"].Name == "Front Mid" && exact.Config.Fans["nzxt-hue2/AAAA/fan/2"].Name == "Bottom Front", "liquidctl alias maps exactly");

// --- switching a HUE 2 controller between drivers keeps its fan settings
var sw = new AppConfig();
sw.Fans["nzxt-hue2/SER/fan/2"] = new FanSettings { Name = "Top Front", Curve = "Case" };
sw.Fans["/lpc/x/control/0"] = new FanSettings { Name = "CPU" };
sw.MoveHue2Settings("SER", toLiquidctl: true);
Check(sw.Fans.ContainsKey("liquidctl/SER/fan2") && !sw.Fans.ContainsKey("nzxt-hue2/SER/fan/2") && sw.Fans["liquidctl/SER/fan2"].Name == "Top Front", "HUE 2 settings move to liquidctl ids");
sw.MoveHue2Settings("SER", toLiquidctl: false);
Check(sw.Fans["nzxt-hue2/SER/fan/2"].Curve == "Case" && sw.Fans.Count == 2, "...and back, other fans untouched");

// --- the liquidctl helper's own self-test, when the runtime has been built (tools\fetch-liquidctl.ps1)
var runtime = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "build", "liquidctl"));
if (File.Exists(Path.Combine(runtime, "bridge.py")))
{
    // the runtime's Python, the source bridge.py (the one the app ships, see RigControl.csproj)
    var bridgeSrc = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "RigControl.Core", "liquidctl", "bridge.py"));
    var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(runtime, "python", "python.exe"), ["-I", "-B", bridgeSrc, "--selftest"])
        { RedirectStandardOutput = true, RedirectStandardError = true };
    using var py = System.Diagnostics.Process.Start(psi)!;
    var outText = py.StandardOutput.ReadToEnd() + py.StandardError.ReadToEnd();
    py.WaitForExit();
    Check(py.ExitCode == 0, "liquidctl bridge selftest" + (py.ExitCode == 0 ? "" : $": {outText.Trim()}"));
}
else Console.WriteLine("skip liquidctl bridge selftest (runtime not built)");

// --- lighting effects
Check(EffectMath.Gradient([new(0, 0, 0), new(200, 100, 50)], 0.5) == new Rgb(100, 50, 25), "gradient midpoint");
// Layouts: per fan, each 8-LED fan runs 0..1 on its own; per zone, each channel does; auto picks per fan when fans are known.
{
    var hub = Demo.RgbDevices().First(d => d.Key == "demo/rgb/hub");
    var fan = EffectMath.LayoutX(hub, EffectLayout.Fan);
    Check(fan[0] == 0 && fan[7] == 1 && fan[8] == 0 && fan[39] == 1 && Math.Abs(fan[3] - 3 / 7f) < 1e-6, "layout: x restarts on every fan");
    var zone = EffectMath.LayoutX(hub, EffectLayout.Zone);
    Check(zone[0] == 0 && zone[23] == 1 && zone[24] == 0 && zone[39] == 1, "layout: x restarts on every zone");
    Check(EffectMath.LayoutX(hub, EffectLayout.Auto).SequenceEqual(fan), "layout: automatic = per fan when the controller lists fans");
    var gpu = Demo.RgbDevices().First(d => d.Key == "demo/rgb/gpu");
    Check(ReferenceEquals(EffectMath.LayoutX(gpu, EffectLayout.Auto), gpu.LedX), "layout: automatic = whole device otherwise");
}
// Frame pacing: an animated effect reaches each device at its own steady rate (30 and 10 fps here), without bunching.
{
    var fast = new PacedTarget("fast", 30); var slow = new PacedTarget("slow", 10);
    using var lights = new LightingEngine(_ => null);
    lights.SetTargets([fast, slow]);
    lights.Apply(new LightingConfig());
    Thread.Sleep(2300);
    foreach (var (tg, want) in new[] { (fast, 30.0), (slow, 10.0) })
    {
        var gaps = tg.Gaps();
        double avg = gaps.Average(), worst = gaps.Max();
        Console.WriteLine($"     {tg.Key}: {1000 / avg:0.0} fps, gaps {gaps.Min():0}..{worst:0} ms");
        // One late frame is Windows being busy (a build just finished); bunching would show in many gaps.
        Check(1000 / avg > want * 0.93 && gaps.Count(g => g >= 1000 / want * 1.5) <= 1, $"lighting: {want:0} fps device gets steady frames");
    }
    int modes = fast.Modes;
    lights.Apply(new LightingConfig());
    Thread.Sleep(300);
    Check(fast.Modes == modes, "lighting: a settings change doesn't re-initialise devices");

    var later = new PacedTarget("later", 30);
    lights.SetTargets([fast, slow, later]);
    Thread.Sleep(300);
    Check(fast.Modes == modes && later.Modes == 1, "lighting: a device found later leaves the others undisturbed");
    var replugged = new PacedTarget("fast", 30);
    lights.SetTargets([replugged, slow]);
    Thread.Sleep(300);
    Check(replugged.Modes == 1, "lighting: the same device through another link is set up afresh");

    // A device that takes 300 ms per send: changing settings (the UI thread) must not wait for it.
    var sluggish = new PacedTarget("sluggish", 30) { SendMs = 300 };
    lights.SetTargets([sluggish]);
    Thread.Sleep(450); // mid-send
    var applyTime = System.Diagnostics.Stopwatch.StartNew();
    lights.Apply(new LightingConfig());
    _ = lights.Targets;
    Check(applyTime.ElapsedMilliseconds < 50, $"lighting: settings change doesn't wait for a slow device ({applyTime.ElapsedMilliseconds} ms)");
}
Check(Math.Abs(EffectMath.Period(0) - 10) < 1e-9 && Math.Abs(EffectMath.Period(100) - 1) < 1e-9, "speed 0..100 -> 10 s..1 s per cycle");
var px = new Rgb[3];
EffectMath.Render(new EffectSettings { Kind = EffectKind.Static, Colors = ["#FF0000", "#0000FF"], Brightness = 50 }, 0, [0f, 0.5f, 1f], null, px);
Check(px[0] == new Rgb(127, 0, 0) && px[2] == new Rgb(0, 0, 127), "static gradient across LEDs, scaled by brightness");
var heat = new EffectSettings { Kind = EffectKind.Temperature, Colors = ["#0000FF", "#FF0000"], ColdTemp = 40, HotTemp = 80 };
EffectMath.Render(heat, 0, [0f], 40, px.AsSpan(0, 1)); var cold = px[0];
EffectMath.Render(heat, 0, [0f], 80, px.AsSpan(0, 1)); var hot = px[0];
EffectMath.Render(heat, 0, [0f], null, px.AsSpan(0, 1));
Check(cold == new Rgb(0, 0, 255) && hot == new Rgb(255, 0, 0) && px[0] == hot, "temperature: cold/hot ends, missing sensor shows hot");
EffectMath.Render(new EffectSettings { Kind = EffectKind.Rainbow }, 0, [0f, 0.5f], null, px.AsSpan(0, 2));
Check(px[0] != px[1], "rainbow wave varies along the LEDs");
Check(EffectMath.Animated(new EffectSettings { Kind = EffectKind.Rainbow }) && !EffectMath.Animated(new EffectSettings { Kind = EffectKind.Static }), "only moving effects stream frames");

// --- Razer device table (generated from openrazer)
var da2 = RazerMouse.Describe(0x0084);
Check(da2 is { name: "Razer DeathAdder V2", dpiMax: 20000 } && da2.Value.features.Contains("dpi_write") && da2.Value.features.Contains("poll_read"), "Razer table: DeathAdder V2 with DPI and polling");
Check(RazerMouse.Describe(0x056F) is null, "Razer table: the Seiren (a mic) isn't treated as a mouse");
{
    // 8 kHz polling: the mouse (0x00), then its receiver (0x01), each with the transaction id openrazer uses.
    List<string> PollWrites(int pid, int hz)
    {
        var sent = new List<string>();
        var m = new RazerMouse(pid, RazerMouse.Lookup(pid)!, (tid, cls, id, size, args) =>
        {
            if ((cls, id) == (0x00, 0x40)) sent.Add($"{tid:x2} {args[0]:x2} {args[1]:x2}");
            return new byte[80];
        });
        m.Apply(new PeripheralSettings { PollRate = hz }, new PeripheralState());
        return sent;
    }
    Check(PollWrites(0x00C1, 8000).SequenceEqual(["1f 00 01", "1f 01 01"]), "Razer mouse: Viper V3 Pro set to 8000 Hz, mouse then receiver");
    Check(PollWrites(0x0091, 2000).SequenceEqual(["1f 00 04", "ff 01 04"]), "Razer mouse: Viper 8KHz 2000 Hz, receiver write with tid 0xff");
    // Basilisk V3 scroll wheel: read back, and only what changed is written (class 0x02, tid 0x1f, variable storage).
    var wheel = new List<string>();
    var bv3 = new RazerMouse(0x0099, RazerMouse.Lookup(0x0099)!, (tid, cls, id, size, args) =>
    {
        var r = new byte[80];
        if (cls != 0x02) return r;
        if (id < 0x80) wheel.Add($"{tid:x2} {id:x2} {args[0]:x2} {args[1]:x2}");
        else r[1] = (byte)(id == 0x97 ? 1 : 0); // tactile, no acceleration, Smart Reel on
        return r;
    });
    var bv3s = bv3.Read();
    Check(bv3.Caps is { ScrollFreeSpin: true, SmartReel: true, ScrollAcceleration: true } && bv3s is { ScrollFreeSpin: false, SmartReel: true, ScrollAcceleration: false },
        "Razer mouse: Basilisk V3 scroll wheel offered and read (tactile, Smart Reel on, no acceleration)");
    bv3.Apply(new PeripheralSettings { ScrollFreeSpin = true, SmartReel = true, ScrollAcceleration = true }, bv3s);
    Check(wheel.SequenceEqual(["1f 14 01 01", "1f 16 01 01"]), "Razer mouse: free spin and acceleration written, Smart Reel left as it was");
    Check(!new RazerMouse(0x0084, RazerMouse.Lookup(0x0084)!, (_, _, _, _, _) => null).Caps.ScrollFreeSpin, "Razer mouse: no scroll wheel settings on the DeathAdder V2");
    var pc2 = new RazerMouse(0x00D0, RazerMouse.Lookup(0x00D0)!, (_, _, _, _, _) => null);
    Check(pc2.Caps.PollRates.SequenceEqual([125, 500, 1000]), "Razer mouse: Pro Click V2 isn't offered 250 Hz, which its polling command can't set");
}

// --- headsets, against HeadsetControl's simulated device (when build\headsetcontrol exists)
var hsExe = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "build", "headsetcontrol", "headsetcontrol.exe"));
if (File.Exists(hsExe))
{
    HeadsetControlDevice.ExeOverride = hsExe;
    HeadsetControlDevice.UseTestDevice = true;
    var heads = HeadsetControlDevice.FindAll();
    var head = heads.FirstOrDefault();
    Check(heads.Count == 1 && head is { Kind: "Headset" } && head.Caps is { Sidetone: true, Battery: true, InactiveMaxMinutes: 90, EqPresets.Length: 4 }, "headset: test device found with its capabilities");
    var hs = head?.Read();
    Check(hs is { BatteryPercent: 42, Connected: true, Sidetone: 85, Chatmix: 64 }, "headset: battery, sidetone and chat-mix read");
    head?.Apply(new PeripheralSettings { Sidetone = 40, InactiveMinutes = 30, EqPreset = 1, Lights = false }, hs!);
    Check(true, "headset: settings applied without error");
    HeadsetControlDevice.UseTestDevice = false;
}
else Console.WriteLine("skip headset checks (HeadsetControl not fetched)");

// --- Logitech HID++ 2.0, against a simulated mouse
Check(LogitechDevice.ParseDpiList([0x00, 0x64, 0xE0, 0x32, 0x01, 0x2C, 0x00, 0x00]).SequenceEqual([100, 150, 200, 250, 300]), "HID++ DPI list: step ranges expand");
Check(LogitechDevice.ParseDpiList([0x01, 0x90, 0x03, 0x20, 0x06, 0x40, 0x00, 0x00, 0x12, 0x34]).SequenceEqual([400, 800, 1600]), "HID++ DPI list: plain values, stops at 0");
{
    const string simName = "Simulated Wireless Gaming Mouse"; // longer than one 16-byte name chunk
    int simDpi = 800, simMs = 1, deviceType = 3;
    var writes = new List<string>();
    ushort[] simFeatures = [0x0000, 0x0005, 0x1004, 0x2201, 0x8060];
    LogitechDevice.Transport sim = req =>
    {
        if (req[1] != 0xFF) return null; // nothing paired elsewhere
        var rep = new byte[20];
        Array.Copy(req, rep, 4);
        var p = rep.AsSpan(4);
        int fn = req[3] >> 4;
        switch (simFeatures.ElementAtOrDefault(req[2]))
        {
            case 0x0000 when fn == 1: p[0] = 4; p[1] = 2; p[2] = req[6]; break; // protocol 4.2, ping echoed
            case 0x0000: p[0] = (byte)Math.Max(0, Array.IndexOf(simFeatures, (ushort)(req[4] << 8 | req[5]))); break;
            case 0x0005 when fn == 0: p[0] = (byte)simName.Length; break;
            case 0x0005 when fn == 1: System.Text.Encoding.ASCII.GetBytes(simName[req[4]..][..Math.Min(16, simName.Length - req[4])]).CopyTo(p); break;
            case 0x0005: p[0] = (byte)deviceType; break;
            case 0x1004 when fn == 1: p[0] = 63; p[2] = 1; break; // 63 %, charging
            case 0x2201 when fn == 1: new byte[] { 0, 0x00, 0x64, 0xE0, 0x32, 0x64, 0x00, 0, 0 }.CopyTo(p); break; // 100..25600 step 50
            case 0x2201 when fn == 2: p[1] = (byte)(simDpi >> 8); p[2] = (byte)simDpi; break;
            case 0x2201 when fn == 3: simDpi = req[5] << 8 | req[6]; writes.Add($"dpi {simDpi}"); break;
            case 0x8060 when fn == 0: p[0] = 0b1011; break; // 1, 2 and 4 ms
            case 0x8060 when fn == 1: p[0] = (byte)simMs; break;
            case 0x8060 when fn == 2: simMs = req[4]; writes.Add($"rate {simMs}ms"); break;
            default: rep[2] = 0xFF; rep[3] = req[2]; rep[4] = req[3]; rep[5] = 0x02; break; // ERR_INVALID_ARGUMENT
        }
        return rep;
    };
    var lg = LogitechDevice.Open(sim, 0xFF);
    Check(lg is { Name: simName, Kind: "Mouse", Key: "logitech/simulated-wireless-gaming-mouse" }, "Logitech: name over several chunks, kind, stable key");
    Check(lg?.Caps is { DpiMin: 100, DpiMax: 25600, DpiStep: 50, Battery: true } && lg.Caps.PollRates.SequenceEqual([250, 500, 1000]), "Logitech: DPI range, step and report rates from the device");
    var ls = lg?.Read();
    Check(ls is { Dpi: 800, PollRate: 1000, BatteryPercent: 63, Charging: true }, "Logitech: DPI, report rate and battery read");
    lg?.Apply(new PeripheralSettings { Dpi = 1234, PollRate = 500 }, ls!);
    Check(writes.SequenceEqual(["dpi 1250", "rate 2ms"]), "Logitech: DPI snapped to the sensor's list, rate written as ms");
    lg?.Apply(new PeripheralSettings { Dpi = 1250, PollRate = 500 }, lg.Read());
    Check(writes.Count == 2, "Logitech: nothing re-sent when the device already matches");
    Check(LogitechDevice.Open(sim, 1) is null, "Logitech: empty receiver slot -> no device");
    deviceType = 8;
    Check(LogitechDevice.Open(sim, 0xFF) is null, "Logitech: headsets are left to HeadsetControl");
}

// --- SteelSeries Apex Pro keyboards, against simulated boards
{
    // Gen 3: per-key reads answer {hid, …}; 0x31 writes {hid, press, release}. ISO/JIS-only keys report "no magnet".
    var points = new Dictionary<byte, (byte press, byte release)>();
    int writes = 0;
    byte[] notFitted = [0x89, 0x64, 0x32, 0x87, 0x88, 0x8A, 0x8B];
    SteelSeriesKeyboard.Transport gen3 = (req, valid) =>
    {
        req = [.. req, .. new byte[65]]; // sent padded
        int cmd = req[1], n = req[2];
        if (cmd == 0x31) { for (int i = 0; i < n; i++) points[req[3 + i * 3]] = (req[4 + i * 3], req[5 + i * 3]); writes++; return null; }
        int stride = cmd == 0xDA ? 5 : 3;
        var reply = new byte[64];
        for (int i = 0; i < n; i++)
        {
            byte hid = req[3 + i * stride];
            reply[i * stride] = hid;
            if (cmd == 0xDA)
            {
                (int top, int rest) = notFitted.Contains(hid) ? (2900, 928) : (3000, 1200);
                reply[i * stride + 1] = (byte)top; reply[i * stride + 2] = (byte)(top >> 8);
                reply[i * stride + 3] = (byte)rest; reply[i * stride + 4] = (byte)(rest >> 8);
            }
            else { var (press, release) = points.TryGetValue(hid, out var p) ? p : ((byte)50, (byte)46); reply[i * stride + 1] = press; reply[i * stride + 2] = release; }
        }
        return valid is null || valid(reply) ? reply : null;
    };
    var g3 = new SteelSeriesKeyboard(Array.Find(SteelSeriesKeyboard.Models, m => m.Pid == 0x1640)!, gen3);
    Check(g3.Caps.ActuationMm.Length == 20 && g3.Caps.RapidTrigger, "Apex Pro Gen 3: 20 firmware actuation levels and rapid trigger");
    Check(g3.Read().ActuationMm == 1.8, "Apex Pro Gen 3: actuation read back as the nearest firmware level (raw 50 -> 1.8 mm)");
    Check(g3.Level(0.1) == (5, 5) && g3.Level(4.0) == (215, 210) && g3.Level(1.0) == (23, 21),
        "Apex Pro Gen 3: mm -> press/release points match apex-analog's table");
    g3.Apply(new PeripheralSettings { ActuationMm = 1.0 }, g3.Read());
    Check(writes == 3 && points.Count == 60 && points.Values.All(p => p == (23, 21)) && !points.ContainsKey(0xE3) && notFitted.All(h => !points.ContainsKey(h)),
        "Apex Pro Gen 3: every fitted key set (20 per report), LGUI and missing keys untouched");
    Check(g3.Read().ActuationMm == 1.0, "Apex Pro Gen 3: the new depth reads back");
    g3.Apply(new PeripheralSettings { ActuationMm = 1.0 }, g3.Read());
    Check(writes == 3, "Apex Pro Gen 3: nothing re-sent when it already matches");

    // TKL (2023): write-only feature frames.
    var frames = new List<byte[]>();
    var tkl = new SteelSeriesKeyboard(Array.Find(SteelSeriesKeyboard.Models, m => m.Pid == 0x1628)!, (req, _) => { frames.Add(req); return null; });
    tkl.Apply(new PeripheralSettings { ActuationMm = 0.5, RapidTrigger = true }, tkl.Read());
    Check(frames.Count == 2, "Apex Pro TKL 2023: one actuation frame and one rapid-trigger frame");
    var f = frames[0];
    Check(f[0] == 0 && f[1] == 0x38 && f[2] == 0x61 && f[3] == 68 && f[4] == 0 && f[5] == 0x35 && f[6] == 10 && f[7] == 8 && f.Length == 5 + 68 * 3,
        "Apex Pro TKL 2023: 00 38 61 44 00 {hid, 10, 8}×68 for 0.5 mm");
    Check(frames[1][1] == 0x38 && frames[1][2] == 0x62 && frames[1][3] == 68 && frames[1][5] == 2 && frames[1].Length == 4 + 68 * 2, "Apex Pro TKL 2023: rapid trigger as release mode 2 on all 68 keys");

    // The original Apex Pro: the frames that worked on a real one, on a board that keeps what it's sent, with a second config.
    {
        var sent = new List<string>();
        byte config = 1;
        var bound = new Dictionary<(byte, byte), byte[]>();
        byte[] tap = [0], pairs = new byte[60], deep = [255, 255];
        byte distance = 2;
        var apex = new SteelSeriesKeyboard(SteelSeriesKeyboard.Models[0], (req, valid) =>
        {
            var r = new byte[64];
            if (valid is null) sent.Add(Convert.ToHexString(req.AsSpan(1)));
            req = [.. req, .. new byte[65]]; // sent padded
            byte cmd = req[1];
            switch (cmd)
            {
                case 0x1A: tap = [req[2]]; break;
                case 0x1B: Array.Clear(pairs); req.AsSpan(3, 60).CopyTo(pairs); break;
                case 0x34: distance = req[4]; break;
                case 0x33: deep = req[5..7]; break;
                case 0x63: bound[(req[2], req[4])] = req[5..10]; break;
                case 0x89: config = req[2]; bound.Clear(); break;
                case 0xE2: r[0] = config; break;
                case 0x9A: r[0] = tap[0]; break;
                case 0x9B: r[0] = 0x9B; r[2] = 10; pairs.CopyTo(r, 3); break;
                case 0xE3: for (int i = 0; i < req[3]; i++) { byte h = req[4 + i * 6]; r[i * 6] = h; (bound.TryGetValue((req[2], h), out var b) ? b : [0x51, h, 0, 0, 0]).CopyTo(r, i * 6 + 1); } break;
                case 0xB3: for (int i = 0; i < req[3]; i++) { r[i * 3] = req[4 + i * 3]; (req[4 + i * 3] == 0x1A ? deep : [255, 255]).CopyTo(r, i * 3 + 1); } break;
                default:
                    int stride = cmd == 0xDA ? 5 : cmd == 0xB1 ? 3 : 2;
                    for (int i = 0; i < req[2]; i++) { r[i * stride] = req[3 + i * stride]; r[i * stride + 1] = cmd switch { 0xB1 => 50, 0xB4 => distance, _ => 0 }; }
                    break;
            }
            return valid is null || valid(r) ? r : null;
        });
        void Set(string id, int v) { sent.Clear(); apex.Apply(new() { Extras = new() { [id] = v } }, apex.Read()); }
        int Now(string id) => apex.Read().Extras!.GetValueOrDefault(id, -99);
        Check(apex.Read() is { ActuationMm: 1.8, RapidTrigger: false } && Now("rapidDistance") == 1 && Now("config") == 0 && Now("key39") == 1 && Now("deep1A") == 1 && Now("tap04") == 0 && Now("depth1A") == 9 && Now("depth29") == -99, "Apex Pro: depth, distance, config and keys read");
        Set("tap04", 7); Set("tap1A", 0x16); Set("rapidTapMode", 1); Set("rapidTap", 1); Set("rapidDistance", 4);
        Check(Now("tap04") == 7 && Now("tap1A") == 0x16 && Now("tap07") == 0 && Now("rapidTapMode") == 1 && Now("rapidTap") == 1 && Now("rapidDistance") == 4 && Convert.ToHexString(pairs).StartsWith("000407010000011A1601"), "Apex Pro: rapid tap's keys, winner and distance set and read back");
        int escape = Array.IndexOf(apex.Caps.Extras.First(e => e.Id == "key39").Choices, "Key: Esc"), copy = Array.IndexOf(apex.Caps.Extras.First(e => e.Id == "key39").Choices, "Key: Ctrl + C");
        Set("key39", escape);
        Check(sent is ["630001395129000000"] && Now("key39") == escape, "Apex Pro: Caps Lock sends Esc, as steelmc writes it");
        Set("tap07", 9);
        Check(Now("tap04") == 0 && Now("tap07") == 9 && Now("tap1A") == 0x16, "Apex Pro: a key paired anew leaves its old pair, the others stay");
        Set("key47", copy); Set("deep1A", 3);
        Check(bound[(0, 0x47)] is [0x51, 0xE0, 6, 0, 0] && bound[(2, 0x1A)] is [0x51, 0xE1, 0, 0, 0] && deep is [201, 180] && Now("deep1A") == 3, "Apex Pro: a key combination, and Shift on a deep W");
        Set("key39", 0);
        Check(sent.Count == 0, "Apex Pro: \"kept\" writes nothing");
        Set("saveConfig", 4);
        Check(sent is ["0905"] && Now("saveConfig") == -1, "Apex Pro: saving is one command, sent only when picked");
        Set("config", 1);
        Check(sent[0] == "8902" && Now("config") == 1 && Now("key39") == 1, "Apex Pro: another config, and its keys read again");
    }
    // Single keys with settings of their own, on the Gen 3 board from above.
    {
        void Set(double? all, params (string id, int v)[] own) => g3.Apply(new() { ActuationMm = all, Extras = own.ToDictionary(o => o.id, o => o.v) }, g3.Read());
        writes = 0;
        Set(1.0, ("depth1A", 2));
        Check(writes == 1 && points[0x1A] == g3.Level(0.4) && points[0x04] == (23, 21), "single keys: only the one with a depth of its own is written");
        Set(2.0, ("depth1A", 2));
        Check(points[0x1A] == g3.Level(0.4) && points[0x04] == g3.Level(2.0) && g3.Read() is { ActuationMm: 2.0 } both && both.Extras!["depth1A"] == 2 && both.Extras["depth04"] == 10, "single keys: the depth for all keys leaves it alone, and both read back");
        Set(2.0);
        Check(points[0x1A] == g3.Level(2.0), "single keys: without its own it follows the others again");
        writes = 0; Set(null, ("depth1A", 99), ("depth29", 3));
        Check(writes == 0, "single keys: a depth out of range, or for a key without a sensor, isn't sent");
        // the write-only ones take a whole table, so nothing goes out until every key's value is known
        frames.Clear(); tkl = new SteelSeriesKeyboard(Array.Find(SteelSeriesKeyboard.Models, m => m.Pid == 0x1628)!, (req, _) => { frames.Add(req); return null; });
        tkl.Apply(new() { Extras = new() { ["depth35"] = 1 } }, tkl.Read());
        int blind = frames.Count;
        tkl.Apply(new() { ActuationMm = 0.5, Extras = new() { ["depth35"] = 1 } }, tkl.Read());
        Check(blind == 0 && frames is [[0, 0x38, 0x61, 68, 0, 0x35, 5, 4, 0x1E, 10, 8, ..]] && tkl.Read().Extras!["depth35"] == 1, "single keys: on the TKL (2023) one key differs in a whole table");
        foreach (var m in SteelSeriesKeyboard.Models)
        {
            var caps = new SteelSeriesKeyboard(m, (_, _) => null).Caps;
            foreach (bool iso in new[] { false, true })
            {
                var keys = caps.Keys.Where(k => k.Iso is null || k.Iso == iso).ToList();
                Check(keys.Select(k => k.Hid).Distinct().Count() == keys.Count
                    && !keys.SelectMany(k => keys, (a, b) => (a, b)).Any(p => p.a != p.b && p.a.X < p.b.X + p.b.W && p.b.X < p.a.X + p.a.W && p.a.Y < p.b.Y + p.b.H && p.b.Y < p.a.Y + p.a.H),
                    $"{m.Name} drawing, {(iso ? "European" : "American")}: {keys.Count} keys, none twice or on top of another");
            }
            Check(caps.Extras.Select(e => e.Id).Distinct().Count() == caps.Extras.Length && caps.Extras.All(e => e.Key is null || caps.Keys.Any(k => k.Hid == e.Key)), $"{m.Name}: every key setting has its key");
        }
    }
    // What the screen shows: dots for greys, an animation's frames, long titles and a track's time.
    Check(ScreenFrames.Dots([.. Enumerable.Repeat((byte)0, 16), .. Enumerable.Repeat((byte)255, 16)], 4).Count(d => d) == 16 && ScreenFrames.Dots([.. Enumerable.Repeat((byte)128, 64)], 8).Count(d => d) == 32, "keyboard screen: black and white stay, half grey is half the dots");
    Check(new long[] { 0, 99, 100, 349, 350, 449, 450 }.Select(ms => ScreenFrames.FrameAt([100, 250, 100], ms)).SequenceEqual([0, 0, 1, 1, 2, 2, 0]) && ScreenFrames.FrameAt([100], 12345) == 0, "keyboard screen: a GIF's frames by their own times, over and over");
    Check(ScreenFrames.Scrolled(100, 128, 9999) == 0 && ScreenFrames.Scrolled(170, 128, 1999) == 0 && ScreenFrames.Scrolled(170, 128, 3000) == 30 && ScreenFrames.Scrolled(170, 128, 2000 + 200 * 1000 / 30) == 0, "keyboard screen: only a title too long moves, and starts over after a gap");
    {
        var t0 = DateTimeOffset.UnixEpoch.AddYears(50); TimeSpan S(double s) => TimeSpan.FromSeconds(s);
        Check(ScreenFrames.Position(S(10), t0, t0 + S(5), true, 1, S(200)) == S(15) && ScreenFrames.Position(S(10), t0, t0 + S(5), false, 1, S(200)) == S(10)
            && ScreenFrames.Position(S(199), t0, t0 + S(5), true, 1, S(200)) == S(200) && ScreenFrames.Position(S(10), default, t0, true, 1, S(200)) == S(10), "keyboard screen: a track's time runs on while it plays, and never past its end");
    }
    // The Mini's and TKL Gen 3's frames.
    {
        var sent = new List<byte[]>();
        var mini = new SteelSeriesKeyboard(SteelSeriesKeyboard.Models.Single(m => m.Pid == 0x161E), (req, v) => { if (v is null) sent.Add(req[1..]); return null; });
        mini.Apply(new() { ActuationMm = 1.8, Extras = new() { ["rapidTap"] = 1, ["config"] = 0 } }, mini.Read());
        Check(sent[0] is [0x38, 0x61, 68, 0, 0x29, 50, 46, ..] && sent[1] is [0x38, 0x66, 1] && sent[2] is [0xB2, 0] && sent[3] is [0x34] && mini.Caps.Extras.All(e => e.Id is not ("screen" or "saveConfig")), "Apex Pro Mini: depth, rapid tap and config frames as websteel sends them");
        sent.Clear();
        foreach (int pid in new[] { 0x1660, 0x1662, 0x1648 })
        {
            var k = new SteelSeriesKeyboard(SteelSeriesKeyboard.Models.Single(m => m.Pid == pid), (req, v) => { if (v is null) sent.Add(req[1..]); return null; });
            k.Apply(new() { ActuationMm = 1.8, RapidTrigger = true }, k.Read());
            Check(k.Caps.ActuationMm.Length == 40 && k.Level(0.2).release == k.Level(0.1).press - 1, $"{k.Name}: 40 depths");
        }
        Check(sent is [[0x38, 0x61, 68, 0, 0x35, 53, 48, ..], [0x38, 0x62, 68, 0x35, 2, ..], [0x38, 0x61, 68, 0, 0x35, 52, 47, ..], _, [0x38, 0x61, 68, 0, 0x29, 46, 42, ..], _], "Apex Pro TKL Cyber, Steel and Mini Gen 3: the wired frames with each one's own depths");
        byte[] table = [];
        var g3tkl = new SteelSeriesKeyboard(SteelSeriesKeyboard.Models.Single(m => m.Pid == 0x1642), (req, v) =>
        {
            int stride = req[2] == 0x61 ? 3 : 2, head = req[2] == 0x61 ? 5 : 4;
            if (v is null) { if (req[2] == 0x61) table = req[5..]; return null; }
            var r = new byte[644];
            (r[0], r[2], r[3]) = (0xB8, req[2], 68);
            for (int i = 0; i < 68; i++) { r[head + i * stride] = SteelSeriesKeyboard.TklKeys[i]; r[head + i * stride + 1] = req[2] switch { 0x61 => table.Length > 0 ? table[i * 3 + 1] : (byte)40, 0x62 => 2, _ => 2 }; }
            return v(r) ? r : null;
        });
        var before = g3tkl.Read();
        g3tkl.Apply(new() { ActuationMm = 0.6 }, before);
        Check(before is { ActuationMm: 1.8, RapidTrigger: true } && before.Extras!["rapidDistance"] == 1 && g3tkl.Read().ActuationMm == 0.6, "Apex Pro TKL Gen 3: depth, rapid trigger and distance read back");
    }
    // The wireless ones: a TKL Gen 3 behind its receiver, with OpenGG's frames, that ignores commands while it's lit, and gets switched off.
    {
        var sent = new List<byte[]>();
        bool on = true, lit = false;
        int released = 0;
        byte status = 0;
        void Count() => released++;
        SteelSeriesKeyboard.LightingReleased += Count;
        SteelSeriesKeyboard Make(int pid) => new(SteelSeriesKeyboard.Models.Single(m => m.Pid == pid), (req, v) =>
        {
            if (v is null) { if (req[1] is 0x62 or 0x22) lit = false; return null; }
            var r = new byte[64];
            r[0] = req[1];
            if (req[1] == 0xBC) r[1] = (byte)(on ? 1 : 0);
            else if ((req[1] & 0xBF) == 0x92) r[1] = 0x80 | 17;
            else if (lit) return null;
            else { sent.Add(req[1..]); r[1] = status; }
            return v(r) ? r : null;
        });
        var air = Make(0x1644);
        Check(air.Read() is { Connected: true, BatteryPercent: 80, Charging: true, ActuationMm: null }, "Apex Pro TKL Wireless: on, with its battery");
        air.Apply(new() { ActuationMm = 1.5, RapidTrigger = true, Extras = new() { ["rapidDistance"] = 4, ["rapidTap"] = 1, ["tap04"] = 7, ["config"] = 1, ["depth1A"] = 39 } }, air.Read());
        Check(sent[0] is [0x6F, 0, 68, 0x35, 31, 28, ..] && sent[0].Length == 3 + 68 * 3 && sent[0].AsSpan(3 + 16 * 3, 3).SequenceEqual(new byte[] { 0x1A, 216, 210 }) && sent[1] is [0x76, 68, 0x35, 1, ..] && sent[2] is [0x77, 68, 0x35, 5, ..]
            && sent.Any(s => s is [0x57, 1]) && sent.Any(s => s is [0x58, 10, 0, 4, 7, 0, 0, 0, 1, 0, ..] && s.Length == 62) && sent.Any(s => s is [0x53, 1]) && sent.Any(s => s is [0x68, 0]), "Apex Pro TKL Wireless: depth, rapid trigger, rapid tap and config as OpenGG sends them");
        sent.Clear(); lit = true;
        air.Apply(new() { ActuationMm = 0.2 }, air.Read());
        Check(sent is [[0x6F, 0, 68, 0x35, 4, 3, ..]] && released == 1, "Apex Pro TKL Wireless: lit, so its lighting is released first and sent again after");
        status = 5; air.Apply(new() { ActuationMm = 3.0 }, air.Read()); status = 0;
        Check(air.Read().Extras!["depth04"] == 1, "Apex Pro TKL Wireless: a refused depth isn't taken for set");
        on = false; sent.Clear();
        air.Apply(new() { ActuationMm = 1.0 }, air.Read());
        Check(air.Read() is { Connected: false, BatteryPercent: null } && sent.Count == 0, "Apex Pro TKL Wireless: off, so nothing is sent");
        on = true;
        Check(!air.Read().Extras!.ContainsKey("depth04"), "Apex Pro TKL Wireless: back on, what was set isn't assumed");
        sent.Clear();
        var cable = Make(0x1626);
        cable.Apply(new() { ActuationMm = 4.0, RapidTrigger = false }, cable.Read());
        Check(sent is [[0x2F, 0, 68, 0x29, 217, 212, ..], [0x36, 68, 0x29, 0, ..]] && cable.Caps.Keys.Any(k => k.Hid == 0x29), "Apex Pro Mini Wireless on its cable: the same commands without 40, from Esc on");
        var older = Make(0x1630);
        Check(older.Level(1.8) == (47, 42) && air.Level(1.8) == (41, 38) && cable.Level(1.8) == (50, 46), "wireless Apex Pros: each its own depths");
        SteelSeriesKeyboard.LightingReleased -= Count;
    }
    Check(SteelSeriesKeyboard.FirmwareOf((_, v) => { var r = new byte[64]; "X"u8.CopyTo(r); r[0] = 0x90; r[1] = 0; "4.16.8"u8.CopyTo(r.AsSpan(2)); return v!(r) ? r : null; }) == "4.16.8"
        && SteelSeriesKeyboard.FirmwareOf((_, v) => { var r = new byte[64]; "4.16.8"u8.CopyTo(r); return v!(r) ? r : null; }) == "4.16.8", "Apex Pro: firmware version in both forms");
    var dot = new bool[128 * 40]; dot[9 * 128 + 10] = true;
    Check(SteelSeriesKeyboard.Pack(dot, false)[9 * 16 + 1] == 0x20 && SteelSeriesKeyboard.Pack(dot, true)[128 + 10] == 2, "Apex Pro: screen packed in rows or columns");
}

// --- SteelSeries headsets and microphones, against simulated ones
{
    var sent = new List<string>();
    var replies = new Dictionary<byte, byte[]>();
    byte[]? Answer(byte[] r, bool answered)
    {
        if (!answered) { sent.Add(Convert.ToHexString(r)); return null; }
        var full = new byte[64];
        if (!replies.TryGetValue(r[1], out var known)) return null;
        known.CopyTo(full, 0);
        return full;
    }
    void Set(ExtrasDevice d, string id, int v) { sent.Clear(); d.Apply(new() { Extras = new() { [id] = v } }, d.Read()); }

    replies[0xB0] = [0xB0, 3, 3, 1];
    var nova4 = SteelSeriesGear.Create(0x12F6, Answer);
    Check(nova4.Read() is { Connected: true, BatteryPercent: 75, Charging: true } && nova4.Read().Extras!["micLevel"] == -1, "Arctis Nova 4X: on, battery and charging; a level it can't tell isn't made up");
    Set(nova4, "muteLight", 2); var light = sent.ToList(); Set(nova4, "autoOff", 5);
    Check(light is ["00AE020114"] && sent is ["00A31E"] && nova4.Read().Extras!["autoOff"] == 5, "Arctis Nova 4X: mute light and auto-off frames");
    Set(nova4, "autoOff", 5);
    Check(sent.Count == 0, "Arctis Nova 4X: nothing sent again when it's already set");
    replies[0xB0] = [0xB0, 2, 3, 1];
    nova4 = SteelSeriesGear.Create(0x12F6, Answer);
    Set(nova4, "sidetone", 1);
    Check(nova4.Read() is { Connected: false, BatteryPercent: null } && sent.Count == 0, "Arctis Nova 4X: off, so nothing is sent to it");

    replies[0xB0] = [0xB0, 0, 0, 3, 2, 80, 10, 5, 2, 1, 0, 30];
    var buds = SteelSeriesGear.Create(0x2317, Answer).Read();
    Check(buds is { BatteryPercent: 80 } && buds.Extras is { } b && b["anc"] == 1 && b["autoOff"] == 5 && b["ancLevel"] == 2, "GameBuds X: the battery of the bud that's out of the case, noise cancelling and auto-off read");

    replies[0xB0] = [1, 0xB0, 1, 0, 0, 0, 55, 90, 4, 0, 2, 7, 5, 0, 8, 8, 3];
    replies[0x80] = [1, 0x80, 2, 6];
    var elite = SteelSeriesGear.Create(0x2244, Answer);
    var es = elite.Read();
    Set(elite, "sidetone", 0); var quiet = sent.ToList(); Set(elite, "sidetone", 7);
    Check(es is { Connected: true, BatteryPercent: 55, Charging: false } && es.Extras!["anc"] == 2 && es.Extras["ancLevel"] == 2 && es.Extras["screenLight"] == 6 && es.Extras["autoOff"] == 5
        && quiet is ["01380001"] && sent is ["01380107"], "Arctis Nova Elite: status, screen and its two-part sidetone");

    replies[0xB0] = [6, 0xB0, 1, 0, 0, 0, 4, 8, 3, 0, 1, 10, 3, 1, 0, 8]; replies[0x20] = [6, 0x20, 0, 0, 2, .. new byte[12], 9, 2];
    var pro = SteelSeriesGear.Create(0x225D, Answer);
    var ps = pro.Read();
    Set(pro, "gain", 0);
    Check(ps is { BatteryPercent: 50 } && ps.Extras!["gain"] == 1 && ps.Extras["micLevel"] == 9 && ps.Extras["sidetone"] == 2 && sent is ["062701"], "Arctis Nova Pro Wireless X: battery in eighths, gain, microphone and sidetone");

    var alias = SteelSeriesGear.Create(0x1B04, Answer);
    Set(alias, "monitorLevel", 4);
    Check(sent is ["003304"] && alias.Caps.InputMeter == (0x1038, 0x1B04) && alias.Read().Connected is null, "Alias microphone: monitoring level, as AliasMic sends it");
}

// --- Another config picked in the keyboard: what was saved for the last one isn't put over it
{
    Demo.On = true;
    var saved = new Dictionary<string, PeripheralSettings> { ["demo/keyboard"] = new() { ActuationMm = 3.0 } };
    string? switched = null;
    using (var hub = new PeripheralHub(() => saved))
    {
        hub.ConfigSwitched += key => { switched = key; saved = []; };
        double? Depth() => hub.States.TryGetValue("demo/keyboard", out var s) ? s.ActuationMm : null;
        SpinWait.SpinUntil(() => Depth() == 3.0, 5000);
        Check(Depth() == 3.0 && switched is null, "device configs: saved settings applied, no switch seen at the start");
        hub.Watch(true); // reads every second
        Demo.Misread = 3;
        SpinWait.SpinUntil(() => Demo.Misread is null, 5000);
        Thread.Sleep(1500);
        Check(Demo.Misread is null && switched is null && saved.Count == 1 && hub.States["demo/keyboard"].Extras!["config"] == 0, "device configs: one wrong answer isn't taken for a switch");
        hub.SetOnce("demo/keyboard", "config", 2);
        SpinWait.SpinUntil(() => switched is not null, 5000);
        Check(switched == "demo/keyboard", "device configs: picking another one tells the app to forget the last one's settings");
    }
    Demo.On = false;
}

// --- VIA keyboards, against a simulated QMK board
{
    int protocol = 12;
    byte[] channels = [3]; // the board has RGB matrix only
    var values = new Dictionary<int, byte[]> { [1] = [200], [2] = [5], [3] = [128], [4] = [10, 255] };
    var sets = new List<string>();
    ViaKeyboard.Transport via = msg =>
    {
        var r = (byte[])msg.Clone();
        switch (msg[0])
        {
            case 0x01: r[1] = (byte)(protocol >> 8); r[2] = (byte)protocol; break;
            case 0x08 when channels.Contains(msg[1]): values[msg[2]].CopyTo(r, 3); break;
            case 0x07 when channels.Contains(msg[1]): values[msg[2]] = msg[3..5]; sets.Add($"{msg[2]}:{msg[3]}"); break;
            default: r[0] = 0xFF; break; // unhandled
        }
        return r;
    };
    var vk = ViaKeyboard.Open(via, "via/AAAA0001", "Test Board");
    Check(vk?.Caps is { Lighting: "RGB matrix", LightingEffects: true, LightingColor: true } && vk.Kind == "Keyboard", "VIA: lighting channel found by asking the board");
    var vs = vk?.Read();
    Check(vs is { LightBrightness: 200, LightEffect: 5, LightSpeed: 128, LightHue: 10, LightSaturation: 255 }, "VIA: brightness, effect, speed and colour read");
    vk?.Apply(new PeripheralSettings { LightBrightness = 100, LightHue = 170 }, vs!);
    Check(sets.SequenceEqual(["1:100", "4:170"]) && values[4][1] == 255, "VIA: only changed values sent; saturation kept when only the hue changes");
    channels = [1];
    Check(ViaKeyboard.Open(via, "k", "n")?.Caps is { Lighting: "Backlight", LightingEffects: false, LightingColor: false }, "VIA: backlight-only board gets brightness only");
    channels = [];
    Check(ViaKeyboard.Open(via, "k", "n") is null, "VIA: board without lighting isn't listed");
    channels = [3]; protocol = 11;
    Check(ViaKeyboard.Open(via, "k", "n") is null, "VIA: protocol before 12 (different lighting commands) left alone");
}

// --- SteelSeries mice through rivalcfg: C# mapping against a stand-in helper
{
    var calls = new List<string[]>();
    SteelSeriesMouse.RunOverride = args =>
    {
        calls.Add(args);
        return args[0] switch
        {
            "list" => """[{"vid": 4152, "pid": 6180, "name": "SteelSeries Rival 3", "stages": 5, "presets": "list", "dpi": [200, 8500, 100], "poll": [125, 250, 500, 1000], "sleep": null, "battery": false, "buttons": [["button4", "button4"], ["button6", "dpi"]], "actions": ["mouse", "disabled", "keys"]}, {"vid": 4152, "pid": 6266, "name": "SteelSeries Aerox 3 Wireless (wired mode)", "stages": 5, "presets": "list", "dpi": [100, 18000, 100], "poll": [125, 1000], "sleep": [0, 20], "battery": true}]""",
            "battery" => """{"level": 77, "charging": true}""",
            _ => """{"ok": true, "errors": {}}""",
        };
    };
    var ss = SteelSeriesMouse.FindAll();
    var rival = ss.FirstOrDefault(); var aerox = ss.LastOrDefault();
    Check(ss.Count == 2 && rival is { Key: "steelseries/1824", Kind: "Mouse" } && rival.Caps is { DpiMin: 200, DpiMax: 8500, MaxStages: 5, Battery: false }, "SteelSeries mouse: caps from rivalcfg's profile");
    Check(aerox?.Caps is { SleepTimeout: true, SleepMaxSeconds: 1200, Battery: true } && aerox.Read() is { BatteryPercent: 77, Charging: true }, "SteelSeries mouse: sleep timer and battery on the wireless model");
    rival?.Apply(new PeripheralSettings { Stages = [400, 9999], ActiveStage = 2, PollRate = 500 }, rival.Read());
    var applied = calls.Last();
    Check(applied[0] == "apply" && applied[2] == "6180" && applied[3] == """{"stages":[400,8500],"active":2,"poll":500}""", "SteelSeries mouse: presets clamped to the sensor, active preset and polling sent");
    calls.Clear();
    int f13 = Array.IndexOf(rival!.Caps.Extras[0].Choices, "Key: F13");
    rival.Apply(new() { Extras = new() { ["button4"] = f13 } }, rival.Read());
    Check(rival.Caps.Extras is [{ Label: "Side button, back" }, { Label: "DPI button" }] && !rival.Caps.Extras[0].Choices.Contains("Mute") && rival.Read().Extras!["button4"] == -1
        && calls.Single()[3] == """{"buttons":{"button4":"f13"}}""", "SteelSeries mouse: a side button made F13; media keys not offered where the mouse hasn't got them");
    SteelSeriesMouse.RunOverride = null;
}
// ... and the real rivalcfg in the bundled Python, in its dry-run mode (fake device, nothing sent)
var rivalPy = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "build", "liquidctl"));
if (File.Exists(Path.Combine(rivalPy, "rival.py")))
{
    string RivalDry(string profile, params string[] a)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(rivalPy, "python", "python.exe")) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        psi.Environment["RIVALCFG_DRY"] = "1";
        psi.Environment["RIVALCFG_PROFILE"] = profile;
        foreach (var x in new[] { "-I", "-B", Path.Combine(rivalPy, "rival.py") }.Concat(a)) psi.ArgumentList.Add(x);
        using var p = System.Diagnostics.Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEnd(); p.WaitForExit();
        return o.Trim();
    }
    const string want = """{"stages":[400,800,1600],"active":2,"poll":500,"sleep":10}""";
    Check(RivalDry("1038:1824", "list").Contains("\"presets\": \"list\"") && RivalDry("1038:1824", "apply", "4152", "6180", want) == """{"ok": true, "errors": {}}""", "rivalcfg (dry run): Rival 3 takes five presets and polling");
    Check(RivalDry("1038:1729", "list").Contains("\"presets\": \"pair\"") && RivalDry("1038:1729", "apply", "4152", "5929", want) == """{"ok": true, "errors": {}}""", "rivalcfg (dry run): Rival 110 takes its two presets one by one");
    Check(RivalDry("1038:187a", "list").Contains("\"sleep\": [0, 20]") && RivalDry("1038:187a", "apply", "4152", "6266", want) == """{"ok": true, "errors": {}}""", "rivalcfg (dry run): Aerox 3 Wireless takes the sleep timer");
    Check(RivalDry("1038:1702", "list").Contains("\"dpi\": [250, 4000, 50]") && RivalDry("1038:1702", "apply", "4152", "5890", want) == """{"ok": true, "errors": {}}""", "rivalcfg (dry run): Rival 100 is listed, and takes the nearest of its few DPIs");
    Check(RivalDry("1038:1824", "apply", "4152", "6180", """{"buttons":{"button4":"playpause","button5":"f13","scrollup":"volumeup"}}""") == """{"ok": true, "errors": {}}""", "rivalcfg (dry run): Rival 3's buttons remapped");
    Check(RivalDry("1038:185a", "list").Contains("[\"side12\", \"=\"]"), "rivalcfg (dry run): the Aerox 9's twelve side keys are offered");
}
else Console.WriteLine("skip rivalcfg checks (liquidctl runtime not fetched)");

// --- ASUS mice (libratbag's protocol), against a simulated mouse
{
    (AsusMouse mouse, List<string> log, int[] raw) Sim(int pid, int presets, int[] startRaw, int rate, int active)
    {
        var raw = (int[])startRaw.Clone();
        var log = new List<string>();
        AsusMouse.Transport io = req =>
        {
            var r = new byte[64];
            int cmd = req[0] | req[1] << 8;
            r[0] = req[0]; r[1] = req[1];
            switch (cmd)
            {
                case 0x0012: r[11] = (byte)active; break;
                case 0x0412:
                    for (int i = 0; i < presets; i++) { r[4 + 2 * i] = (byte)raw[i]; r[5 + 2 * i] = (byte)(raw[i] >> 8); }
                    r[4 + 2 * presets] = (byte)rate; break;
                case 0x3151:
                    int field = req[2], v = req[4] | req[5] << 8;
                    if (field < presets) raw[field] = v; else rate = v;
                    log.Add($"set {field}={v}"); break;
                case 0x0350: log.Add("save"); break;
                default: r[0] = 0xff; r[1] = 0xaa; break;
            }
            return r;
        };
        return (new AsusMouse(AsusMouse.Lookup(0x0B05, pid)!, pid, io), log, raw);
    }

    // ROG Chakram: 4 presets, DOUBLE_DPI. Raw 7 -> (7*50+50)*2 = 800 DPI.
    var (chakram, clog, craw) = Sim(0x18e3, 4, [7, 15, 31, 63], 3, 2);
    var cs = chakram.Read();
    Check(chakram is { Name: "ASUS ROG Chakram", Key: "asus/18E3" } && chakram.Caps is { MaxStages: 4, DpiMax: 16000, StageSelectable: false }, "ASUS: model from libratbag's data, presets switch only on the mouse");
    Check(cs.Stages!.SequenceEqual([800, 1600, 3200, 6400]) && cs.ActiveStage == 2 && cs.Dpi == 1600 && cs.PollRate == 1000, "ASUS: doubled-DPI presets, active preset and polling rate read");
    chakram.Apply(new PeripheralSettings { Stages = [800, 2000, 3200, 6400], ActiveStage = 2, PollRate = 500 }, cs);
    Check(clog.SequenceEqual(["set 1=19", "set 4=2", "save"]) && craw[1] == 19, "ASUS: only the changed preset and the rate are sent, then saved (2000 DPI doubled -> raw 19)");
    chakram.Apply(new PeripheralSettings { Stages = [800, 2000, 3200, 6400], PollRate = 500 }, chakram.Read());
    Check(clog.Count == 3, "ASUS: nothing sent (and no save) when the mouse already matches");

    // ROG Gladius II: 2 presets, plain DPI. Raw 15 -> 800 DPI.
    var (gladius, glog, _) = Sim(0x1845, 2, [15, 31], 3, 1);
    var gs = gladius.Read();
    Check(gs.Stages!.SequenceEqual([800, 1600]) && gs.Dpi == 800, "ASUS: two-preset model read");
    gladius.Apply(new PeripheralSettings { Dpi = 1200 }, gs);
    Check(glog.SequenceEqual(["set 0=23", "save"]), "ASUS: a DPI change goes to the active preset");
    Check(AsusMouse.Lookup(0x0B05, 0x1ad7) is null, "ASUS: mice behind the Omni receiver are left out");
}

// --- older Logitech mice (HID++ 1.0, libratbag's protocol), against simulated mice
{
    (LogitechHidpp10Mouse mouse, List<string> sent) Sim(int pid, byte startRaw)
    {
        byte raw = startRaw;
        var sent = new List<string>();
        LogitechHidpp10Mouse.Transport io = (req, replyReport) =>
        {
            var r = new byte[replyReport == 0x11 ? 20 : 7];
            r[0] = replyReport; r[1] = req[1]; r[2] = req[2]; r[3] = req[3];
            if (req[3] != 0x63) { r[2] = 0x8F; return r; }
            if (req[2] is 0x81 or 0x83) r[4] = raw;
            else { raw = req[4]; sent.Add($"{req[0]:X2} {req[2]:X2} {req[4]} {req[6]}"); }
            return r;
        };
        return (new LogitechHidpp10Mouse(LogitechHidpp10Mouse.Lookup(pid)!, io), sent);
    }
    // G500: DPI range 0..5700 in 23.53 steps, rounded to 25 (raw 34 = 800 DPI). Long register, X and Y.
    var (g500, g500sent) = Sim(0xc068, 34);
    var g5s = g500.Read();
    Check(g500 is { Name: "Logitech G500", Key: "logitech/C068" } && g5s is { Dpi: 800, Connected: true } && g500.Caps.DpiMax == 5700, "HID++ 1.0: G500 current DPI read through the long register");
    g500.Apply(new PeripheralSettings { Dpi = 1600 }, g5s);
    Check(g500sent.SequenceEqual(["11 82 68 68"]) && g500.Read().Dpi == 1600, "HID++ 1.0: G500 DPI set as X and Y raw values (1600 -> 68)");
    // G9: a DPI list, raws from 0x80, one-byte short register.
    var (g9, g9sent) = Sim(0xc048, 0x83);
    Check(g9.Read().Dpi == 800, "HID++ 1.0: G9 current DPI read from its list (raw 0x83 = 800)");
    g9.Apply(new PeripheralSettings { Dpi = 3150 }, g9.Read());
    Check(g9sent.SequenceEqual(["10 80 143 0"]), "HID++ 1.0: G9 snaps to the nearest DPI it has (3150 -> 3200, raw 0x8F) on the short register");
    Check(LogitechHidpp10Mouse.Lookup(0x1028) is null, "HID++ 1.0: mice without DPI data (M570) aren't listed");
}

// --- per-zone lighting
{
    var frame = Enumerable.Repeat(new Rgb(10, 20, 30), 10).ToArray();
    RgbZone[] zones = [new() { Name = "Logo", StartLed = 0, LedsCount = 2 }, new() { Name = "Ring", StartLed = 2, LedsCount = 6 }, new() { Name = "Strip", StartLed = 8, LedsCount = 5 }];
    EffectMath.ApplyZones(frame, zones, new Dictionary<string, ZoneLighting> { ["Ring"] = new() { Source = ZoneSource.Color, Color = "#FF0000" }, ["Strip"] = new() { Source = ZoneSource.Off } });
    Check(frame[..2].All(c => c == new Rgb(10, 20, 30)) && frame[2..8].All(c => c == new Rgb(255, 0, 0)) && frame[8..].All(c => c == default(Rgb)),
        "zones: unlisted zones keep the effect, a colour zone and an off zone paint only their LEDs (an overlong zone is clipped)");
    var leds = Enumerable.Repeat(new Rgb(10, 20, 30), 6).ToArray();
    EffectMath.ApplyZones(leds, [new RgbZone { Name = "Ring", StartLed = 1, LedsCount = 4 }],
        new Dictionary<string, ZoneLighting> { ["Ring"] = new() { Source = ZoneSource.Leds, Color = "#0000FF", Leds = ["#FF0000", "#00FF00"] } });
    Check(leds[0] == new Rgb(10, 20, 30) && leds[1] == new Rgb(255, 0, 0) && leds[2] == new Rgb(0, 255, 0) && leds[3] == new Rgb(0, 0, 255) && leds[4] == new Rgb(0, 0, 255) && leds[5] == new Rgb(10, 20, 30),
        "zones: each LED gets its own colour, unpainted ones the zone colour, LEDs outside the zone untouched");
}

// --- Razer Blade laptops (razer-laptop-control data), against a simulated laptop
{
    RazerLaptop.OnBattery = () => false;
    (RazerLaptop l, List<string> sent) Sim(int pid, byte mode, byte manual, byte care = 0x50)
    {
        var sent = new List<string>();
        RazerKeyboard.Transport io = (tid, cls, id, size, args) =>
        {
            var r = new byte[80];
            args.CopyTo(r, 0);
            switch ((cls, id))
            {
                case (0x0D, 0x82): r[2] = mode; r[3] = manual; break;
                case (0x0D, 0x81): r[2] = 35; break;
                case (0x0D, 0x87): r[2] = 1; break;
                case (0x07, 0x92): r[0] = care; break;
                case (0x0D, 0x83): (r[6], r[8], r[10]) = (22, 38, 54); break;
                default: sent.Add($"{cls:x2}{id:x2} " + string.Join(" ", args.Select(a => a.ToString("x2")))); break;
            }
            return r;
        };
        return (new RazerLaptop(pid, RazerLaptop.Lookup(pid)!, io), sent);
    }
    var (b14, fixedSent) = Sim(0x029D, 0, 0);
    var b14s = b14.Read();
    Check(b14 is { Name: "Razer Blade 2023 14", Kind: "Laptop" } && b14.Caps is { FanRpmMin: 2200, FanRpmMax: 5000, BatteryCare: true } && b14.Caps.CpuBoostLevels.Length == 4
        && b14s is { Performance: 0, FanRpm: 0, BatteryCare: false }, "Razer laptop: Blade 14 (2023) read as Balanced, fans automatic, battery care off");
    b14.Apply(new PeripheralSettings { FanRpm = 3040, BatteryCare = true }, b14s);
    Check(fixedSent.SequenceEqual(["0712 d0", "0d02 00 01 00 01", "0d01 00 01 1e", "0d02 00 02 00 01", "0d01 00 02 1e"]),
        "Razer laptop: battery care at 80 %, then both fan zones fixed at 3000 RPM (rounded to 100)");
    fixedSent.Clear();
    b14.Dispose();
    Check(fixedSent.SequenceEqual(["0d02 00 01 00 00", "0d02 00 02 00 00"]), "Razer laptop: closing it hands both fan zones back to the laptop");
    var (spare, spareSent) = Sim(0x029D, 0, 1);
    spare.Dispose();
    Check(spareSent.Count == 0, "Razer laptop: a copy that never set the fans sends nothing when closed (discovery opens and closes one per scan)");

    var (b15, customSent) = Sim(0x028A, 0, 0);
    b15.Apply(new PeripheralSettings { Performance = 1, CpuBoost = 2, GpuBoost = 0 }, b15.Read());
    Check(customSent.SequenceEqual(["0d02 00 01 04 00", "0d07 00 01 02", "0d07 00 02 00", "0d02 00 02 04 00"]),
        "Razer laptop: Custom with CPU boost High and GPU boost Low, in Synapse's order");
    var (odd, oddSent) = Sim(0x029D, 9, 0);
    var os = odd.Read();
    odd.Apply(new PeripheralSettings { FanRpm = 3000 }, os);
    Check(os.Performance is null && oddSent.Count == 0, "Razer laptop: a mode RigControl doesn't know is shown as none and left alone");
    var (b16, silentSent) = Sim(0x029D, 0, 0);
    int silentMode = Array.IndexOf(b16.Caps.PerformanceModes, "Silent (plugged in)");
    b16.Apply(new PeripheralSettings { Performance = silentMode, FanRpm = 3000 }, b16.Read());
    Check(silentSent.SequenceEqual(["0d02 00 01 05 00", "0d02 00 02 05 00"]) && Sim(0x029D, 5, 0).l.Read().Performance == silentMode, "Razer laptop: Silent is mode 5, sets its own fans, and reads back");
    RazerLaptop.OnBattery = () => true;
    silentSent.Clear();
    b16.Apply(new PeripheralSettings { Performance = silentMode }, b16.Read());
    Check(silentSent.Count == 0 && Sim(0x029D, 6, 0).l.Read().Performance == 0, "Razer laptop: a plugged-in mode isn't sent on battery, where Balanced reads as 6");
    RazerLaptop.OnBattery = () => false;
    var (b17, limited) = Sim(0x028B, 0, 0);
    b17.Apply(new PeripheralSettings { FanRpm = 5000 }, b17.Read());
    Check(b17.Caps is { FanRpmMin: 3500, FanRpmMax: 3800 } && limited.Contains("0d01 00 01 26"), "Razer laptop: the Blade 17 (2022) stays within the speeds both sources accept (3800 RPM at most)");
    Check(RazerLaptop.Lookup(0x0084) is null && !Sim(0x0224, 0, 0).l.Caps.BatteryCare, "Razer laptop: mice aren't laptops; the 2016 Blade has no battery care");
}

// --- Razer mice: profile, lift-off and buttons, against a mouse answering as a real DeathAdder V2 did
{
    var writes = new List<string>();
    byte profile = 1, lift = 0, liftArg = 0, stuck = 0, lastLayer = 1;
    var binding = new Dictionary<(byte, byte, byte), byte[]>();
    byte[] Bound(byte p, byte b, byte l) => binding.GetValueOrDefault((p, b, l), [1, 1, b, 0, 0, 0, 0]);
    byte[]? Io(byte tid, byte cls, byte id, byte size, byte[] a)
    {
        var r = new byte[80];
        a.CopyTo(r, 0);
        if (id < 0x80) writes.Add($"{cls:x2}{id:x2} {Convert.ToHexString(a)}");
        switch ((cls, id))
        {
            case (4, 0x85): (r[1], r[2]) = (0x13, 0x88); break;
            case (4, 0x86): Convert.FromHexString("05050103E803E800000207D007D00000030BB80BB80000040FA00FA0000005138813880000").CopyTo(r, 1); break;
            case (0, 0x85): r[0] = 1; break;
            case (5, 0x84): r[0] = profile; break;
            case (0x0B, 0x80): (r[0], r[1]) = (1, 4); break;
            case (0x0B, 0x8B): (r[2], r[3]) = (lift, liftArg); break;
            case (0x0B, 0x0B): (lift, liftArg) = (a[2], a[3]); break;
            case (2, 0x84): Convert.FromHexString("0A01020304050B0C0E090A").CopyTo(r, 0); break;
            case (2, 0x8C): Bound(a[0], a[1], a[2]).CopyTo(r, 3); r[2] = lastLayer; break; // the real one gives the last written layer
            case (2, 0x0C): lastLayer = a[2]; if (a[1] != stuck) binding[(a[0], a[1], a[2])] = a[3..10]; break;
        }
        return r;
    }
    var da2m = new RazerMouse(0x0084, RazerMouse.Lookup(0x0084)!, Io);
    int Action(string label) => da2m.Caps.Extras.Single(x => x.Id == "button4").Choices.ToList().IndexOf(label);
    var st = da2m.Read();
    Check(st is { Dpi: 5000, ActiveStage: 5, PollRate: 1000 } && st.Stages!.SequenceEqual([1000, 2000, 3000, 4000, 5000]), "Razer mouse: DPI stages of the DeathAdder V2 are read (its table lists them now)");
    Check(st.Extras!["liftOff"] == -1 && st.Extras["button4"] == Action("Back") && !st.Extras.ContainsKey("button1") && !st.Extras.ContainsKey("button52") && st.Extras.ContainsKey("button5shift"),
        "Razer mouse: lift-off not set yet; the mouse's own buttons are listed, but never the left one");
    da2m.Apply(new PeripheralSettings { Extras = new() { ["liftOff"] = 2, ["button4"] = Action("Key: Ctrl + C"), ["button1"] = 5, ["rotation"] = 10 } }, st);
    var after = da2m.Read();
    Check(writes.SequenceEqual(["0b03 000400", "0b0b 00040102", "020c 01040002020106000000"]) && after.Extras!["liftOff"] == 2 && after.Extras["button4"] == Action("Key: Ctrl + C"),
        "Razer mouse: high lift-off and a side button on Ctrl + C are written and read back; nothing it doesn't have is");
    stuck = 5;
    da2m.Apply(new PeripheralSettings { Extras = new() { ["button5"] = Action("Off") } }, after);
    Check(writes[^1] == "020c 01050001010500000000" && da2m.Read().Extras!["button5"] == Action("Forward"), "Razer mouse: a button the mouse doesn't take gets its old job back");
    profile = 3; writes.Clear();
    var third = da2m.Read();
    da2m.Apply(new PeripheralSettings { Dpi = 800, Extras = new() { ["button4"] = Action("Mute") } }, third);
    Check(writes.SequenceEqual(["0405 03032003200000", "020c 030400" + "0A0200E2000000"]) && third.Extras!["button4"] == Action("Back"), "Razer mouse: settings go to the profile in use, and its buttons are read afresh");

    var v4 = new RazerMouse(0x00E3, RazerMouse.Lookup(0x00E3)!, (_, cls, id, _, a) =>
    {
        var r = new byte[80]; a.CopyTo(r, 0);
        if (id < 0x80) writes.Add($"{cls:x2}{id:x2} {Convert.ToHexString(a)}");
        else if ((cls, id) == (2, 0xB0)) r[1] = 2;
        else if ((cls, id) == (0x0B, 0x80)) (r[0], r[1]) = (1, 4);
        else if ((cls, id) == (0x0B, 0x8B)) r[2] = 4;
        else if ((cls, id) == (0x0B, 0x85)) (r[2], r[3], r[4]) = (1, 12, 11);
        else if ((cls, id) == (0x0B, 0x94)) (r[1], r[2]) = (1, unchecked((byte)-5));
        return r;
    });
    writes.Clear();
    var vs = v4.Read();
    Check(vs is { ScrollFreeSpin: false } && vs.BatteryPercent is null && vs.Extras!["liftOff"] == 3 && vs.Extras["liftAt"] == 13 && vs.Extras["landAt"] == 12 && vs.Extras["rotation"] == -5,
        "Razer mouse: Basilisk V4 Pro's wheel, separate lift-off and rotation are read; a battery of 0 from its receiver is no reading");
    v4.Apply(new PeripheralSettings { ScrollFreeSpin = true, Extras = new() { ["liftAt"] = 10, ["rotation"] = 0 } }, vs);
    Check(writes.SequenceEqual(["0230 0101", "0b03 000401", "0b0b 00040400", "0b05 00040908", "0b14 010000"]), "Razer mouse: landing stays below lifting off; rotation 0 switches it off");
    Check(RazerMouse.Lookup(0x00B7)!.DpiMax == 30000 && RazerMouse.Lookup(0xB005)!.Name == "Razer Viper V4 HyperSpeed", "Razer mouse: the DeathAdder V3 Pro ends at 30000 DPI; newer mice are in the table");
}

// --- Razer Seiren settings, against a microphone answering as a real V3 Chroma did
{
    var on = new Dictionary<string, byte> { ["0896"] = 0, ["089601"] = 1, ["0894"] = 1, ["0f9200"] = 1, ["0f9201"] = 1, ["0f9203"] = 1 };
    var writes = new List<string>();
    string K(byte cls, byte id, byte[] a) => $"{cls:x2}{id | 0x80:x2}" + (a.Length > 1 && id is 0x96 or 0x92 or 0x16 or 0x12 ? a[1].ToString("x2") : "");
    var mic = new RazerMicrophone(0x056F, (tid, cls, id, size, a) =>
    {
        var r = new byte[80]; a.CopyTo(r, 0);
        bool indexed = id is 0x96 or 0x92 or 0x16 or 0x12;
        if (id < 0x80) { writes.Add($"{tid:x2} {cls:x2}{id:x2} {size} {Convert.ToHexString(a)}"); on[K(cls, id, a)] = a[^1]; }
        else r[indexed ? 2 : 1] = on.GetValueOrDefault(K(cls, id, a));
        return r;
    });
    var ms = mic.Read();
    Check(mic.Kind == "Microphone" && ms.Extras is { Count: 6 } x && x["gain"] == 2 && !x.ContainsKey("gate") && x["dial"] == 0 && x["peak"] == 1 && x["dialMic"] == 1, "Razer Seiren: automatic gain, no noise gate (it doesn't keep it), dial on the microphone, indicators on");
    mic.Apply(new PeripheralSettings { Extras = new() { ["gain"] = 1, ["gate"] = 1, ["peak"] = 1 } }, ms);
    Check(writes.SequenceEqual(["1f 0816 3 010100", "1f 0816 3 010001"]) && mic.Read().Extras!["gain"] == 1, "Razer Seiren: one gain processor goes off before the other comes on; what's the same, or not offered, isn't sent");
    // The shortened report: bytes and checksum as the real microphone takes them, and another program's reply passed over.
    byte[]? sent = null; int asks = 0;
    var short64 = RazerExtra.NumberedTransport(b => sent = b, r => { asks++; r[1] = 2; r[2] = 0x1F; r[7] = 8; r[8] = (byte)(asks == 1 ? 0x03 : 0x96); r[9] = 7; }, 0x07, 64, 1, 63, 0);
    var answer = short64(0x1F, 8, 0x96, 3, [1, 2]);
    byte sum = 0; foreach (var b in sent![1..]) sum ^= b;
    Check(answer?[0] == 7 && asks == 2 && sent is { Length: 64 } && Convert.ToHexString(sent, 0, 11) == "07001F0000000308960102" && sum == 0, "Razer Seiren: the 64-byte report and its checksum; a lighting reply in between is passed over");
}

// --- Razer headsets, against simulated ones speaking each of the four protocols
{
    byte[]? last = null;
    var regs = new Dictionary<int, byte> { [32] = 1, [33] = 77, [42] = 0, [24] = 0, [25] = 15, [44] = 30 };
    RazerHeadset H(int pid, RazerHeadset.ILink link) => new(pid, RazerHeadset.Lookup(pid)!, link);
    byte Xor(byte[] b, int from) { byte v = 0; for (int i = from; i < 62; i++) v ^= b[i]; return v; }
    void Test(string name, RazerHeadset h, bool battery)
    {
        foreach (var (k, v) in new[] { (32, 1), (33, 77), (42, 0), (24, 0), (25, 15), (44, 30) }) regs[k] = (byte)v;
        var s = h.Read();
        Check(s is { Connected: true, Sidetone: 0, InactiveMinutes: 30 } && s.BatteryPercent == (battery ? 77 : null), $"Razer headset: {name}: read (sidetone off, 30 minutes{(battery ? ", 77 %" : "")})");
        h.Apply(new PeripheralSettings { Sidetone = 43, InactiveMinutes = 44 }, s);
        Check(regs[25] == 5 && regs[24] == 1 && regs[44] == 45 && h.Read() is { Sidetone: 43, InactiveMinutes: 45 }, $"Razer headset: {name}: sidetone at a third, then on; auto-off at the nearest time it takes");
        regs[32] = 0;
        h.Apply(new PeripheralSettings { Sidetone = 128 }, h.Read());
        Check(regs[25] == 5, $"Razer headset: {name}: nothing is sent to one that's switched off");
    }
    var audio = new FakeReports(b =>
    {
        if (b[62] != Xor(b, 0) || b[0] != 2 || (b[2] & 0xE0) != 0x60) return null;
        int cmd = b[10] & 0x7F;
        if ((cmd == 32) == (b[9] == 0x80)) return null; // the receiver answers for the link, the headset for the rest
        if (b[10] >= 0x80) regs[cmd] = b[13];
        var r = new byte[64]; (r[0], r[1], r[2], r[6], r[9], r[10], r[11], r[12], r[13]) = (2, 2, b[2], 5, b[9], b[10], 1, 1, b[10] >= 0x80 ? (byte)0 : regs[cmd]);
        r[62] = Xor(r, 0); last = b; return r;
    });
    Test("BlackShark V2 HyperSpeed", H(0x0565, new RazerHeadset.AudioLink(audio, true, true)), true);
    var v4h = new FakeReports(b =>
    {
        if (b[62] != Xor(b, 3)) return null;
        var r = new byte[64]; (r[0], r[1], r[2], r[7], r[8]) = (2, 2, b[2], b[7], b[8]);
        byte[] d;
        switch ((b[7], b[8]))
        {
            case (0x18, 0x9A): d = [regs[32], 0]; break;
            case (7, 0x80): d = [0, regs[33]]; break;
            case (7, 0x84): d = [0, regs[42]]; break;
            case (0x18, 0x83): d = [1, 3, regs[25]]; break;
            case (0x18, 0x84): d = [1, 3, regs[24]]; break;
            case (7, 0x83): d = [(byte)(regs[44] * 60 >> 8), (byte)(regs[44] * 60)]; break;
            case (0x18, 0x03): regs[25] = b[11]; d = []; break;
            case (0x18, 0x04): regs[24] = b[11]; d = []; break;
            case (7, 0x03): regs[44] = (byte)((b[9] << 8 | b[10]) / 60); d = []; break;
            default: return null;
        }
        r[6] = (byte)d.Length; d.CopyTo(r, 9); r[62] = Xor(r, 3); return r;
    });
    Test("Barracuda V2 Pro", H(0x0592, new RazerHeadset.V4Link(v4h, true)), true);
    foreach (byte report in new byte[] { 1, 2 })
    {
        byte remote = 0;
        var mxic = new FakeReports(b =>
        {
            int at = report == 1 ? 3 : 5, n = b[at + 4], cmd = b[at + 5], start = report == 1 ? 3 : 2;
            if (b[0] != report || b[at] != 'P' || b[at + 1] != 'A' || b[2] != n + 5) return null;
            if (cmd == 225) { remote = b[at + 6]; return null; }
            byte[] d;
            if (cmd == 224) d = [224, remote];
            else if (remote == 0) return null; // only passed on in remote mode
            else { if (cmd >= 0x80) regs[cmd & 0x7F] = b[at + 4 + n]; d = [(byte)cmd, 1, 1, cmd >= 0x80 ? (byte)0 : regs[cmd]]; }
            var r = new byte[64]; r[0] = report; r[start - 1] = (byte)(10 + d.Length);
            (r[start], r[start + 1], r[start + 2], r[start + 8]) = ((byte)'P', (byte)'I', (byte)(cmd == 224 ? 14 : 8), (byte)d.Length);
            d.CopyTo(r, start + 10); return r;
        });
        Test(report == 1 ? "Barracuda" : "BlackShark V2 Pro (2023)", H(report == 1 ? 0x053B : 0x0555, new RazerHeadset.MxicLink(mxic, report)), false);
        Check(remote == 0, "Razer headset: the receiver is left answering for itself");
    }
    byte eq = 0, level = 0; ushort idle = 900;
    var t3 = H(0x057D, new RazerHeadset.T3Link((_, cls, id, _, a) =>
    {
        var r = new byte[80]; a.CopyTo(r, 0);
        switch ((cls, id))
        {
            case (0, 0xB8): r[0] = 1; break;
            case (7, 0x80): r[1] = 64; break;
            case (7, 0x84): r[1] = 4; break;
            case (0x18, 0x83): (r[1], r[79]) = (level, 2); break; // the short answer: no channel
            case (7, 0x83): (r[0], r[1]) = ((byte)(idle >> 8), (byte)idle); break;
            case (0x18, 0x80): r[3] = eq; break;
            case (0x18, 0x03): level = a[2]; break;
            case (0x18, 0x00): eq = a[3]; break;
            case (7, 0x03): idle = (ushort)(a[0] << 8 | a[1]); break;
        }
        return r;
    }, true, false));
    var t = t3.Read();
    t3.Apply(new PeripheralSettings { Sidetone = 128, InactiveMinutes = 60, EqPreset = 2 }, t);
    Check(t is { BatteryPercent: 64, Charging: true, Sidetone: 0, InactiveMinutes: 15, EqPreset: 0 } && level == 15 && idle == 3600 && eq == 2 && t3.Caps.EqPresets[2] == "music", "Razer headset: BlackShark V3 X HyperSpeed: battery, sidetone, auto-off and the music preset");
}

// --- Devices that are only a list of settings: every value of each is set on a simulated device and read back
{
    // Remembers what's written by class, command and the bytes given; a read finds the latest that starts with what it asks for.
    List<(byte cls, byte cmd, byte[] args)> Memory(params string[] start) => [.. start.Select(st => Convert.FromHexString(st.Replace(" ", ""))).Select(b => (b[0], b[1], b[2..]))];
    byte[]? Recall(List<(byte cls, byte cmd, byte[] args)> m, List<string> log, byte cls, byte id, byte size, byte[] a)
    {
        var r = new byte[80];
        if (id < 0x80)
        {
            log.Add($"{cls:x2}{id:x2} {Convert.ToHexString(a).ToLowerInvariant()}");
            if (a.Length != size) return null;
            m.Add((cls, id, a));
            return r;
        }
        if (m.FindLastIndex(x => x.cls == cls && x.cmd == (id & 0x7F) && x.args.AsSpan().StartsWith(a)) is >= 0 and var i) { m[i].args.CopyTo(r, 0); return r; }
        return null;
    }
    // What came back different, or nothing
    string RoundTrip(IPeripheral p, int step = 1, params string[] skip)
    {
        var wrong = new List<string>();
        foreach (var x in p.Caps.Extras.Where(x => !skip.Contains(x.Id)))
        {
            int last = x.Choices.Length > 0 ? x.Choices.Length - 1 : x.Max > x.Min ? x.Max : 1;
            for (int v = x.Min; v <= last; v += last > 20 ? 7 * step : 1)
            {
                var st = p.Read();
                if (st.Extras?.ContainsKey(x.Id) != true) break; // not in this mode
                p.Apply(new() { Extras = new() { [x.Id] = v } }, st);
                if (p.Read().Extras?.GetValueOrDefault(x.Id, -9) != v) wrong.Add($"{x.Id}={v}");
            }
        }
        if (wrong.Count > 0) Console.WriteLine($"     {p.Name}: {string.Join(" ", wrong.Take(12))}");
        return string.Join(" ", wrong);
    }

    // Gamepads: profile 2 is the active one
    var log = new List<string>();
    foreach (int pid in RazerGamepad.Models.Keys)
    {
        var m = Memory("05 04 02", "07 00 00 c8", "07 04 00 05", "00 40 02 08", "00 0e 02 01", "00 40 01 08", "0c 1b 02 00", "0c 1b 01 00", "0c 1c 01 00", "0c 17 02 00", "0c 05 02 01 00 05 64 11 22 33 01", "0c 05 02 02 00 00 64 11 22 33 00",
            "0c 02 02 01 1e", "0c 02 02 02 00", "0c 12 02 01 00", "0c 12 02 02 01", "0c 15 02 01 00", "0c 15 02 02 01", "0c 13 02 01 05 50", "0c 13 02 02 05 50", "0c 16 02 01 1e 00", "0c 16 02 02 1e 01",
            "0c 06 02 05 64", "0c 06 02 06 64", "0c 06 02 07 32", "0c 06 02 08 00", "07 03 03 84");
        var seen = new List<byte>();
        var pad = RazerGamepad.Create(pid, (tid, cls, id, size, a) => { seen.Add(tid); return Recall(m, log, cls, id, size, a); });
        var st = pad.Read();
        bool kitsune = pid == 0x1013;
        Check(st.Extras!.Count >= (kitsune ? 2 : 5) && st.PollRate == (pid is 0x0A45 or 0x0A4C ? 1000 : kitsune ? 1000 : pid is 0x1027 or 0x1032 ? null : 1000) && (pad.Caps.Battery ? st is { BatteryPercent: 78, Charging: true } : st.BatteryPercent is null) && RoundTrip(pad) == "" && seen.All(t => t <= 30),
            $"Gamepad: {pad.Name} ({pid:X4}): {st.Extras.Count} settings, each value kept");
        if (pid != 0x0A74) continue;
        m.AddRange(Memory("0c 05 02 01 00 05 64 11 22 33 01", "0c 13 02 01 05 50", "0c 15 02 01 00"));
        log.Clear();
        pad.Apply(new() { PollRate = 4000, Extras = new() { ["deadzone1"] = 4, ["triggerStart1"] = 90 } }, pad.Read());
        Check(log.SequenceEqual(["0040 0202", "0c05 02010009641122330" + "1", "0c13 02015a5b"]), "Gamepad: 4000 Hz is code 2; a deadzone leaves the settings beside it alone; a trigger's end moves out of its start's way");
    }

    // Speakers and chairs
    foreach (int pid in RazerGear.Numbered.Keys)
    {
        var m = Memory("08 07 00 03", "08 07 01 03", "08 02 00 03", "08 11 01 00", "08 10 00 02", "08 12 00 01", "08 0a 00 04", "16 25 01 03", "16 08 00 00 00 00 32", "16 09 00 01 54 00 64", "16 09 00 01 45 00 64", "16 09 00 00 e2 00 64", "16 09 00 00 7e 00 64",
            "07 08 00 01", "07 03 07 08", "00 3f 01 01", "07 00 00 80", "07 04 00 01");
        if (pid == 0x0F66 || pid is 0x0570 or 0x05A2) m.AddRange(Memory("07 08 00 01 00"));
        var d = RazerGear.Create(pid, (tid, cls, id, size, a) => tid != RazerGear.Numbered[pid].Tid ? null : Recall(m, [], cls, id, size, a));
        // (These write [0, on] with the size of three their firmware expects.)
        Check(d.Read().Extras!.Count == d.Caps.Extras.Length && RoundTrip(d, 1, pid is 0x0570 or 0x05A2 or 0x0F66 ? ["autoSleep"] : []) == "", $"{d.Kind}: {d.Name} ({pid:X4}): {d.Caps.Extras.Length} settings, each value kept");
    }
    var numbered = new byte[91];
    byte[]? wire = null;
    RazerExtra.NumberedTransport(b => wire = b, r => { wire!.CopyTo(r, 0); r[1] = 2; }, 10, 91, 3, 89, 0)(5, 0x0C, 0x97, 2, [1]);
    Check(Convert.ToHexString(wire!, 0, 10) == "0A000500000002" + "0C9701" && wire![89] == (2 ^ 0x0C ^ 0x97 ^ 1), "Gamepad: the report's number and transaction stay out of its checksum");

    // Earbuds
    {
        var m = Memory("18 1a 01 01", "18 05 01 00", "18 1e 01 01", "18 22 01 00", "18 10 01 ff 01", "18 06 01 50 07", "07 08 01 01", "07 03 07 08");
        byte[] sent = [], first = [];
        var buds = RazerGear.CreateEarbuds(0x0A61, b => { sent = b; if (first.Length == 0) first = b; }, r =>
        {
            byte x = 0; foreach (var b in sent[3..62]) x ^= b;
            if (x != sent[62]) return;
            sent.CopyTo(r, 0);
            var got = Recall(m, [], sent[7], sent[8], sent[8] < 0x80 ? sent[6] : (byte)0, sent[8] < 0x80 ? sent[9..(9 + sent[6])] : sent[7] == 7 && sent[8] == 0x83 ? [] : sent[8] == 0x90 ? sent[9..11] : sent[9..10]);
            r[1] = (byte)(got is null ? 3 : 2);
            got?[..53].CopyTo(r, 9);
            r[62] = 0; x = 0; foreach (var b in r[3..62]) x ^= b; r[62] = x;
        });
        var st = buds.Read();
        buds.Apply(new() { Extras = new() { ["anc"] = 1, ["gestures"] = 1, ["prompts"] = 0, ["sleep"] = 4 } }, st);
        Check(first[0] == 2 && first[2] == 1 && st is { Connected: true } && st.Extras!["anc"] == 2 && st.Extras["sleep"] == 2 && buds.Read().Extras is { } after && after["anc"] == 1 && after["gestures"] == 1 && after["prompts"] == 0 && after["sleep"] == 4
            && m.Last(x => x.cmd == 6).args is [1, 1, 7], "Earbuds: Hammerhead V3 HyperSpeed: settings kept, and the noise-cancelling strength with them");
    }

    // Nari and the first BlackShark V2 Pro
    {
        byte[] haptic = [1, 40, 0], power = [0, 0x84, 3], light = [128], sent = [];
        bool on = true;
        var nari = RazerGear.CreateAvnera(0x051A, b => { sent = b; if (b[3] != 0xFF) return; if (b[8] == 0x20) haptic = b[9..12]; if (b[8] == 0x71) light = [b[9]]; if (b[8] == 0x41) power = b[9..12]; }, r =>
        {
            byte[] a = Convert.ToHexString(sent, 3, 6) switch
            {
                "FD0400000581" => [0xFE, 0, 4, 0x0F, 5, 0x81, 0xAA, 0xC6, (byte)(on ? 1 : 0)], "FD0402F10320" => [0xFE, 2, 4, 0x1F, 6, 0x20, .. haptic],
                "FD0412F10271" => [0xFE, 0x12, 4, 0x1F, 3, 0x71, .. light], "FD0412F10241" => [0xFE, 0x12, 4, 0x1F, 5, 0x41, .. power], _ => [],
            };
            a.CopyTo(r, 3);
        });
        var st = nari.Read();
        nari.Apply(new() { Extras = new() { ["hapticLevel"] = 8, ["autoSleep"] = 1, ["sleep"] = 3, ["brightness"] = 100 } }, st);
        Check(st.Extras!["haptics"] == 1 && st.Extras["hapticLevel"] == 2 && st.Extras["sleep"] == 0 && st.Extras["brightness"] == 50 && haptic is [1, 100, 0] && power is [1, 0x10, 0x0E] && light[0] == 255, "Older headsets: Nari Ultimate: haptics, light and switching off, each beside what it's stored with");
        on = false;
        Check(nari.Read() is { Connected: false }, "Older headsets: a Nari that's off says so");
    }
    // Wired Krakens
    foreach (int pid in RazerGear.Kraken.Keys)
    {
        byte zone = RazerGear.Kraken[pid].Zone, light = 128, on = 1, level = 2;
        bool sums = true;
        var kraken = RazerGear.CreateKraken(pid, new FakeReports(b =>
        {
            var r = new byte[64];
            if (b[0] == 96) { byte sum = 0; foreach (var x in b[1..]) sum += x; sums &= sum == 0; }
            switch (b[0], b[1])
            {
                case (64, 2): light = zone == 0 ? b[3] : b[3] == zone ? b[4] : light; return null;
                case (64, 130): (r[0], r[1], r[3], r[4]) = (65, 130, zone == 0 ? light : zone, light); return r;
                case (96, 138): (on, level) = (b[3], b[4]); return null;
                case (96, 139): (r[0], r[1], r[4], r[5]) = (97, 139, on, level); return r;
            }
            return null;
        }));
        Check(kraken.Read().Extras!.Count == (pid == 0x0533 ? 3 : 1) && RoundTrip(kraken) == "" && sums, $"Older headsets: {kraken.Name}: every value kept");
    }

    // Serial: Kraken V3 Pro, with another event before each answer
    {
        var values = new Dictionary<(byte, byte), byte[]> { [(36, 0)] = [5, 0, 0, 71], [(37, 0)] = [1, 2], [(38, 0)] = [1, 0x84, 3], [(64, 139)] = [1, 3], [(64, 143)] = [51] };
        var link = new FakePort(b =>
        {
            byte[] noise = [4, 9, 2, 0, 0];
            if (b.Length == 4) return [.. noise, 4, 14, 5, 1, 0x9A, 0xFC, 0, 1];
            byte sum = 0; foreach (var x in b[7..]) sum += x;
            if (sum != 0 || b.Length != 28 || b[3] != 24) return noise;
            byte ext = b[6] == 64 ? b[7] : (byte)0;
            var key = (b[6], b[5] == 0x21 && ext != 0 ? (byte)(ext + 1) : ext);
            byte[] body = b[5] == 0x21 ? [] : values[key];
            if (b[5] == 0x21) values[key] = b[(ext == 142 ? 10 : ext != 0 ? 9 : 7)..][..values[key].Length];
            byte[] ack = ext == 0 ? [] : ext is 142 or 143 ? [ext, 1, 0, 0] : [ext, 1, 0];
            return [.. noise, 4, 14, (byte)(7 + ack.Length + body.Length), 1, 0xF3, 0xFF, 0, 2, b[5], b[6], .. ack, .. body];
        });
        var pro = RazerSerial.CreateHeadset(0x052C, () => link);
        var st = pro.Read();
        Check(st is { Connected: true, BatteryPercent: 71, Charging: true } && st.Extras!["sidetoneLevel"] == 2 && st.Extras["hapticLevel"] == 2 && st.Extras["sleep"] == 0 && st.Extras["brightness"] == 20 && RoundTrip(pro) == "", "Serial: Kraken V3 Pro: battery, and every value kept");
        Check(RazerSerial.CreateHeadset(0x052C, () => null).Read() is { Connected: false }, "Serial: a port in use elsewhere is a headset that's away, not an error");

        byte[] shown = [];
        var deck = RazerSerial.CreateController(0x0D06, () => new FakePort(b =>
        {
            if (b[0] == 'G') return [.. "HTTP/1.1 101 Switching Protocols\r\nSec-WebSocket-Accept: s3pPLMBiTxaQ9kYGzzhZRbK+xOo=\r\n\r\n"u8];
            if (b[0] != 0x82) return [];
            shown = b;
            return [0x82, 3, 3, 0, 0, 0x82, 3, 3, 9, 1];
        }));
        var before = deck.Read();
        deck.Apply(new() { Extras = new() { ["brightness"] = 6 } }, before);
        Check(before.Extras!["brightness"] == -1 && deck.Read().Extras!["brightness"] == 6 && Convert.ToHexString(shown) == "82840000000004090107", "Serial: Stream Controller: 70 % is step 7 in one masked frame");
    }

    // Webcams: a driver with brightness 0-255 in steps of 5, automatic focus and Razer's own unit
    {
        var p = new Dictionary<(byte set, int id), (int value, int flags, int can, int step, int min, int max)> { [(0x60, 0)] = (100, 2, 2, 5, 0, 255), [(0x70, 6)] = (30, 1, 3, 1, 0, 100), [(0x70, 19)] = (1, 2, 2, 0, 0, 0), [(0x60, 13)] = (1, 2, 2, 0, 0, 0) };
        byte[] unit = new Guid("23E49ED0-1178-4F31-AE52-D2FB8A8D3B48").ToByteArray(), special = new Guid("941C7AC0-C559-11D0-8A2B-00A0C9255AC1").ToByteArray(), command = [];
        byte[] noise = [1, 0];
        int Driver(byte[] ask, byte[] data)
        {
            int id = BitConverter.ToInt32(ask, 16), flags = BitConverter.ToInt32(ask, 20);
            if (ask[0] == 0xC0) { BitConverter.GetBytes(2).CopyTo(data, 4); special.CopyTo(data, 24); return 40; }
            if (ask[0] == 0xD0)
            {
                if (ask.Length != 32 || BitConverter.ToInt32(ask, 24) != 1 || (flags & 0x10000000) == 0) return -1;
                if (id == 0) { unit.CopyTo(data, 0); data[16] = 2; return 18; }
                if (id == 1) { command = [.. data]; if (data[0] == 0x28) noise = data[2..4]; return 8; }
                if (command[0] == 8) noise.CopyTo(data, 2);
                return 8;
            }
            if (!p.TryGetValue((ask[0], id), out var v) || ask.Length != 36) return -1;
            if ((flags & 0x200) != 0) { if (v.max == 0) return 40; foreach (var (at, n) in new[] { (40, 2), (44, 16), (48, 1), (56, v.step), (64, v.min), (68, v.max) }) BitConverter.GetBytes(n).CopyTo(data, at); return 72; }
            if (flags == 2) { p[(ask[0], id)] = v with { value = BitConverter.ToInt32(data, 24), flags = BitConverter.ToInt32(data, 28) }; return 36; }
            foreach (var (at, n) in new[] { (24, v.value), (28, v.flags), (32, v.can) }) BitConverter.GetBytes(n).CopyTo(data, at);
            return 36;
        }
        var cam = Webcam.Create("camera/x", "Razer Kiyo V2 X", 0x0E0C, Driver, () => new MemoryStream())!;
        var st = cam.Read();
        cam.Apply(new() { Extras = new() { ["picture0"] = 203, ["lens6"] = 55, ["lens6auto"] = 0, ["flicker"] = 2, ["kiyoNoise3"] = 1 } }, st);
        Check(st.Extras!["picture0"] == 100 && st.Extras["lens6auto"] == 1 && !st.Extras.ContainsKey("lens6") && st.Extras["lowLight"] == 1 && st.Extras["kiyoNoise2"] == 1, "Webcam: reads the picture, and hides the focus while it's automatic");
        Check(p[(0x60, 0)].value == 205 && p[(0x70, 6)] is { value: 55, flags: 2 } && p[(0x60, 13)].value == 2 && noise is [1, 1], "Webcam: values land on the camera's steps; focus is set in the same go as switching automatic off; one noise filter leaves the other");
        Check(Webcam.Create("camera/y", "Virtual", 0, (_, _) => -1, () => new MemoryStream()) is null, "Webcam: one with nothing to set isn't listed");
        foreach (int pid in new[] { 0x0E05, 0x0E08, 0x0E0A, 0x0E0B, 0x0E0C })
        {
            var packets = new List<string>();
            var list = Webcam.KiyoExtras(pid, q => { packets.Add(Convert.ToHexString(q)); return new byte[8]; });
            foreach (var x in list) { x.Read(); x.Write(1); }
            Check(list.Count == pid switch { 0x0E05 => 2, 0x0E08 => 11, 0x0E0A => 7, 0x0E0B => 10, _ => 5 } && packets.All(q => q.Length <= 16) && list.Select(x => x.Setting.Id).Distinct().Count() == list.Count, $"Webcam: Kiyo {pid:X4} has its {list.Count} own settings");
        }
    }

    // Monitors
    {
        var v = new Dictionary<byte, (int now, int max)> { [0x10] = (40, 80), [0x12] = (50, 100), [0xDC] = (11, 16), [0xEC] = (0, 1), [0xEB] = (1, 2), [0x72] = (4, 8), [0x14] = (5, 12), [0xEE] = (0, 4) };
        var raptor = DesktopMonitor.Create("monitor/x", "Razer Raptor", "RZR1401", () => new FakeVcp(v))!;
        var st = raptor.Read();
        Check(st.Extras!["brightness"] == 50 && !st.Extras.ContainsKey("gamma") && RoundTrip(raptor, 1, "brightness") == "" && raptor.Read().Extras!.ContainsKey("gamma"), "Monitor: brightness on the monitor's own scale; gamma and overdrive only in the custom mode");
        raptor.Apply(new() { Extras = new() { ["brightness"] = 100 } }, raptor.Read());
        v[0xEC] = (1, 1);
        raptor.Apply(new() { Extras = new() { ["gameMode"] = 0 } }, st with { Extras = new(st.Extras) { ["gameMode"] = 3 } });
        Check(v[0x10].now == 80 && v[0xDC].now == 16 && raptor.Caps.Extras.All(x => x.Live), "Monitor: nothing is sent to a picture that HDR has taken over");
        Check(DesktopMonitor.Create("monitor/y", "Laptop screen", "BOE1234", () => new FakeVcp([])) is null, "Monitor: one that doesn't answer isn't listed");
        var edid = new byte[128]; new byte[] { 0, 0, 0, 0xFC, 0 }.CopyTo(edid, 72); "27G2G4\n      "u8.CopyTo(edid.AsSpan(77));
        Check(DesktopMonitor.EdidName(edid) == "27G2G4", "Monitor: its name comes from its own description");
    }
}

// --- Philips Hue: pairing with a pretend bridge, and the lighting engine's own settings left alone
{
    using var web = new System.Net.HttpListener();
    string url = $"http://127.0.0.1:{Random.Shared.Next(20000, 60000)}";
    web.Prefixes.Add(url + "/");
    web.Start();
    int asked = 0;
    _ = Task.Run(async () =>
    {
        while (true)
        {
            var c = await web.GetContextAsync();
            string body = new StreamReader(c.Request.InputStream).ReadToEnd();
            string reply = c.Request.Url!.AbsolutePath == "/api/0/config" ? """{"name":"Hue","mac":"00:17:88:01:02:03"}"""
                : body.Contains("generateclientkey") && asked++ == 0 ? """[{"error":{"type":101,"description":"link button not pressed"}}]""" : """[{"success":{"username":"u-key","clientkey":"c-key"}}]""";
            c.Response.OutputStream.Write(System.Text.Encoding.UTF8.GetBytes(reply));
            c.Response.Close();
        }
    });
    string dir = Path.Combine(Path.GetTempPath(), $"rigcontrol-hue-{Environment.ProcessId}");
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "OpenRGB.json"), """{"Server":{"all_controllers":false}}""");
    var early = HueBridge.PairAsync(url, "192.168.1.20").GetAwaiter().GetResult();
    var paired = HueBridge.PairAsync(url, "192.168.1.20").GetAwaiter().GetResult();
    HueBridge.Save(dir, paired.bridge);
    var saved = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "OpenRGB.json")))!;
    var lamp = saved["PhilipsHueDevices"]?["bridges"]?[0];
    Check(early.bridge is null && early.problem!.Contains("button") && paired.problem is null && (string?)lamp?["username"] == "u-key" && (string?)lamp["clientkey"] == "c-key" && (string?)lamp["mac"] == "00:17:88:01:02:03"
        && saved["Server"] is not null && HueBridge.Paired(dir) == "192.168.1.20", "Hue: pairs once the button is pressed, and keeps the engine's other settings");
    HueBridge.Save(dir, null);
    Check(HueBridge.Paired(dir) is null && File.ReadAllText(Path.Combine(dir, "OpenRGB.json")).Contains("all_controllers"), "Hue: a forgotten bridge is gone, the other settings aren't");
    Check(new[] { "192.168.1.20", "10.0.0.5", "172.16.3.4" }.All(HueBridge.IsHome) && !new[] { "8.8.8.8", "172.32.0.1", "example.com", "192.168.1.20/x", "", "10.1" }.Any(HueBridge.IsHome), "Hue: only asks addresses inside a home network");
    Directory.Delete(dir, true);
}

// --- Razer analog keyboards: actuation and rapid trigger
{
    var rows = new Dictionary<(byte op, byte key), byte[]>();
    int packets = 0;
    var hv3 = new RazerKeyboard(0x02A7, RazerKeyboard.Lookup(0x02A7)!, (_, cls, id, size, a) =>
    {
        var r = new byte[80]; a.CopyTo(r, 0);
        if ((cls, id) == (5, 0x84)) r[0] = 2;
        if (cls != 2 || (id & 0x7F) is not (0x19 or 0x1A)) return r;
        int w = (id & 0x7F) == 0x19 ? 5 : 6;
        if (id < 0x80) { packets++; if (a[1] != 2 || size != a.Length || a.Length > 80) return null; }
        for (int i = 2; i < a.Length; i += w)
            if (id < 0x80) rows[(id, a[i])] = a[(i + 1)..(i + w)];
            else (rows.TryGetValue(((byte)(id & 0x7F), a[i]), out var v) ? v : w == 5 ? [0x59, 0x00, 0x5F, 0x68] : new byte[5]).CopyTo(r, i + 1);
        return r;
    });
    var k = hv3.Read();
    hv3.Apply(new PeripheralSettings { ActuationMm = 1.2, RapidTrigger = true }, k);
    int Press(byte key) => rows[(0x19, key)][2] << 8 | rows[(0x19, key)][3];
    Check(k is { ActuationMm: 1.5, RapidTrigger: false } && hv3.Caps.ActuationMm is [0.1, .., 4.0] && rows.Count == 2 * 82 && packets == 6 + 7 && Press(31) == 12 * 1638
        && (rows[(0x19, 31)][0] << 8 | rows[(0x19, 31)][1]) == 11 * 1638 && rows[(0x1A, 110)] is [1, 0x19, 0x98, 0x19, 0x98] && hv3.Read() is { ActuationMm: 1.2, RapidTrigger: true },
        "Razer keyboard: Huntsman V3 Pro TKL: every key at 1.2 mm with rapid trigger, in the profile in use");
    var old = new Dictionary<(byte, byte), byte[]>();
    var hv2a = new RazerKeyboard(0x0282, RazerKeyboard.Lookup(0x0282)!, (_, cls, id, _, a) =>
    {
        var r = new byte[80]; a.CopyTo(r, 0);
        if ((cls, id) == (2, 0x92)) (old.TryGetValue((a[1], a[2]), out var v) ? v : [0, 0, 2, 2, 0, a[1], 0]).CopyTo(r, 3);
        if ((cls, id) == (2, 0x12)) old[(a[1], a[2])] = a[3..10];
        return r;
    });
    hv2a.Apply(new PeripheralSettings { ActuationMm = 3.6 }, hv2a.Read());
    Check(old.Count == 59 * 2 && old[(31, 0)] is [255, 255, 2, 2, 0, 31, 0] && hv2a.Read().ActuationMm == 3.6 && !hv2a.Caps.RapidTrigger, "Razer keyboard: Huntsman Mini Analog: the depth changes inside each key's binding, and nothing else in it");
    var ergo = new RazerKeyboard(0x02C4, RazerKeyboard.Lookup(0x02C4)!, (_, _, id, _, a) => { if (id < 0x80) rows[(id, 0)] = a; var r = new byte[80]; (r[0], r[1]) = (0, 60); return r; });
    ergo.Apply(new PeripheralSettings { SleepSeconds = 420, FnSwap = false }, new PeripheralState { SleepSeconds = 60, FnSwap = true });
    Check(ergo.Caps is { SleepMinSeconds: 60, SleepMaxSeconds: 900, FnSwap: true } && rows[(3, 0)] is [1, 0x2C] && rows[(0x28, 0)] is [1], "Razer keyboard: Pro Type Ergo sleeps at a time it takes (5 minutes, not 7); F-keys first");
}

// --- Razer keyboards (openrazer data), against simulated keyboards
{
    (RazerKeyboard kb, List<string> sent) Sim(int pid, bool game, byte pollCode, byte keyswitch)
    {
        var sent = new List<string>();
        RazerKeyboard.Transport io = (tid, cls, id, size, args) =>
        {
            var r = new byte[80];
            switch ((cls, id))
            {
                case (0x03, 0x80): r[2] = (byte)(game ? 1 : 0); break;
                case (0x00, 0xC0): r[1] = pollCode; break;
                case (0x02, 0x82): r[1] = keyswitch; break;
                case (_, >= 0x80): break;
                default: sent.Add($"{tid:x2} {cls:x2}{id:x2} " + string.Join(" ", args.Select(a => a.ToString("x2")))); break;
            }
            return r;
        };
        return (new RazerKeyboard(pid, RazerKeyboard.Lookup(pid)!, io), sent);
    }
    var (hv2, hsent) = Sim(0x026C, false, 0x08, 0x14);
    var hs = hv2.Read();
    Check(hv2 is { Name: "Razer Huntsman V2", Kind: "Keyboard" } && hv2.Caps is { GameMode: true, KeyswitchOptimization: true } && hv2.Caps.PollRates.Contains(8000),
        "Razer keyboard: Huntsman V2 offers game mode, switch optimisation, 8000 Hz");
    Check(hs is { GameMode: false, PollRate: 1000, KeyswitchGaming: false }, "Razer keyboard: game mode, polling rate and typing optimisation read");
    hv2.Apply(new PeripheralSettings { GameMode = true, PollRate = 8000, KeyswitchGaming = true }, hs);
    Check(hsent.SequenceEqual(["1f 0300 00 08 01", "1f 0040 00 01", "1f 0202 ", "1f 0215 01"]),
        "Razer keyboard: game mode (no store, tid 0x1f), 8000 Hz (code 0x01), gaming optimisation in two commands");
    var (bw4, bsent) = Sim(0x0287, true, 0x08, 0);
    bw4.Apply(new PeripheralSettings { GameMode = false }, bw4.Read());
    Check(bsent.SequenceEqual(["ff 0300 01 08 00"]) && !bw4.Caps.KeyswitchOptimization, "Razer keyboard: BlackWidow V4 game mode off with variable storage, tid 0xff");
    Check(RazerKeyboard.Lookup(0x0084) is null, "Razer keyboard: mice aren't in the keyboard table");
    var (bw3, b3sent) = Sim(0x025C, false, 0x08, 0);
    bw3.Apply(new PeripheralSettings { LowBatteryPercent = 15 }, bw3.Read());
    Check(bw3 is { Name: "Razer BlackWidow V3 Pro 2.4 Ghz Wireless" } && bw3.Caps is { LowBatteryThreshold: true, Battery: true } && b3sent.Contains("ff 0701 26"),
        "Razer keyboard: BlackWidow V3 Pro wireless (a subclass in openrazer) has battery and a low-battery warning, 15 % sent as 0x26");
    Check(!hv2.Caps.LowBatteryThreshold, "Razer keyboard: no low-battery warning on the wired Huntsman V2");
}
// --- Logitech keyboards (HID++ 2.0, Solaar's feature details), against a simulated keyboard
{
    int fnSwap = 0, disabled = 0x01 /* caps lock already disabled */, bright = 50, on = 1;
    var writes = new List<string>();
    ushort[] feats = [0x0000, 0x0005, 0x40A2, 0x4521, 0x8040];
    LogitechDevice.Transport kbd = req =>
    {
        var rep = new byte[20];
        Array.Copy(req, rep, 4);
        var p = rep.AsSpan(4);
        int fn = req[3] >> 4;
        switch (feats.ElementAtOrDefault(req[2]))
        {
            case 0x0000 when fn == 1: p[0] = 4; p[2] = req[6]; break;
            case 0x0000: p[0] = (byte)Math.Max(0, Array.IndexOf(feats, (ushort)(req[4] << 8 | req[5]))); break;
            case 0x0005 when fn == 0: p[0] = 8; break;
            case 0x0005 when fn == 1: "Keys 915"u8.ToArray().CopyTo(p); break;
            case 0x0005: p[0] = 0; break; // keyboard
            case 0x40A2 when fn == 0: p[0] = (byte)fnSwap; break;
            case 0x40A2: fnSwap = req[4]; writes.Add($"fn {fnSwap}"); break;
            case 0x4521 when fn == 0: p[0] = 0x1F; break; // caps, num, scroll, insert, win
            case 0x4521 when fn == 1: p[0] = (byte)disabled; break;
            case 0x4521: disabled = req[4]; writes.Add($"keys {disabled:x2}"); break;
            case 0x8040 when fn == 0: p[1] = 100; p[3] = 0x04; p[5] = 10; break; // max 100, on/off, min 10
            case 0x8040 when fn == 1: p[1] = (byte)bright; break;
            case 0x8040 when fn == 2: bright = req[5]; writes.Add($"bright {bright}"); break;
            case 0x8040 when fn == 3: p[0] = (byte)on; break;
            case 0x8040 when fn == 4: on = req[4]; writes.Add($"on {on}"); break;
            default: rep[2] = 0xFF; break;
        }
        return rep;
    };
    var lk = LogitechDevice.Open(kbd, 0xFF);
    var ls2 = lk?.Read();
    Check(lk is { Kind: "Keyboard" } && lk.Caps is { FnSwap: true, GameMode: true, Backlight: true } && ls2 is { FnSwap: false, GameMode: false, Backlight: 50 },
        "Logitech keyboard: Fn swap, Windows-key lock and backlight found and read");
    lk!.Apply(new PeripheralSettings { FnSwap = true, GameMode = true, Backlight = 0 }, ls2!);
    Check(writes.SequenceEqual(["fn 1", "keys 11", "on 0"]), "Logitech keyboard: Fn swap on, Win key locked with Caps Lock kept disabled, backlight 0 % switches it off");
    lk.Apply(new PeripheralSettings { Backlight = 80 }, lk.Read());
    Check(writes.Skip(3).SequenceEqual(["on 1", "bright 80"]), "Logitech keyboard: backlight back on at 80 %");
}
// --- audio-reactive lighting: analysis and effects
{
    const int rate = 48000;
    float[] Tone(double hz, double seconds, double amp = 0.5) => [.. Enumerable.Range(0, (int)(rate * seconds)).Select(i => (float)(amp * Math.Sin(2 * Math.PI * hz * i / rate)))];
    int Loudest(AudioFrame f) => Array.IndexOf(f.Bands, f.Bands.Max());

    var a1 = new AudioAnalyzer(); a1.Feed(Tone(1000, 1), rate);
    var a2 = new AudioAnalyzer(); a2.Feed(Tone(60, 1), rate);
    Check(Loudest(a1.Current) == 8 && Loudest(a2.Current) == 1 && a1.Current.Level > 0.8, "audio: a 1 kHz tone lands in band 8, 60 Hz in band 1, loud tone reads near full level");
    a1.Feed(new float[rate * 2], rate);
    Check(a1.Current.Level < 0.05 && a1.Current.Bands.Max() < 0.1, "audio: silence fades the level and bands to zero");

    // A kick drum: 120 ms of 60 Hz every half second, for 6 seconds.
    var kicks = new AudioAnalyzer();
    var song = new float[rate * 6];
    for (int beat = 0; beat < 12; beat++)
        for (int i = 0; i < rate * 0.12; i++) song[beat * rate / 2 + i] = (float)(0.8 * Math.Sin(2 * Math.PI * 60 * i / rate));
    kicks.Feed(song, rate);
    Check(kicks.Current.Beats is >= 9 and <= 12, $"audio: a kick every half second is counted as beats ({kicks.Current.Beats} of 12; the first second learns the average)");

    var x = Enumerable.Range(0, 11).Select(i => i / 10f).ToArray();
    var leds = new Rgb[11];
    EffectMath.Render(new EffectSettings { Kind = EffectKind.AudioLevel }, 0, x, null, leds, new AudioFrame(0.5f, new float[16], 0, 0));
    Check(leds[..5].All(c => c != default) && leds[7..].All(c => c == default), "audio: the level meter lights the LEDs up to the level and leaves the rest dark");
    var bands = new float[16]; bands[15] = 1;
    EffectMath.Render(new EffectSettings { Kind = EffectKind.AudioSpectrum }, 0, x, null, leds, new AudioFrame(0.3f, bands, 0, 0));
    Check(leds[^1] != default && leds[0] == default, "audio: the spectrum puts treble at the far end and bass at the start");
    EffectMath.Render(new EffectSettings { Kind = EffectKind.AudioPulse, Colors = ["#FF0000", "#0000FF"] }, 0, x, null, leds, new AudioFrame(0, new float[16], 1, 1));
    Check(leds.All(c => c == new Rgb(0, 0, 255)), "audio: a beat flashes the whole device in the next colour");
}
// --- supported-devices list and its fuzzy search
Check(SupportedDevices.List.Count > 2000 && SupportedDevices.List.Any(d => d.Kind == "Mouse") && SupportedDevices.List.Any(d => d.Kind == "Headset"), "supported list: loaded, every kind present");
Check(SupportedDevices.Search("deathadder v2").FirstOrDefault()?.Name == "Razer DeathAdder V2", "search: exact words find the device first");
Check(SupportedDevices.Search("dthaddr v2").Any(d => d.Name == "Razer DeathAdder V2"), "search: letters in order still match (typos with dropped letters)");
Check(SupportedDevices.Search("kraken", "Fans & cooling").All(d => d.Kind.Contains("Fans & cooling")) && SupportedDevices.Search("kraken", "Fans & cooling").Count > 0, "search: kind filter");
Check(SupportedDevices.Search("zzqqxx").Count == 0, "search: nonsense finds nothing");
Check(SupportedDevices.Search("kraken x").TakeWhile(d => !d.Name.Contains("Kraken M")).Any(d => d.Name == "NZXT Kraken X2"), "search: a word that starts a later word beats the same letters inside an earlier one");
Check(SupportedDevices.List.Single(d => d.Name == "Razer DeathAdder V2").Kind == "Mouse · Lighting", "supported list: one row per device, settings and lighting merged");

// --- games: known programs and library folders, minus what only runs beside a game
{
    var exes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"D:\Games\Solo\solo.exe" };
    string[] folders = [@"E:\SteamLibrary\steamapps\common\"];
    Check(GameDetector.IsGame(@"d:\games\solo\SOLO.exe", exes, folders), "games: a program Windows lists, whatever the case");
    Check(GameDetector.IsGame(@"E:\SteamLibrary\steamapps\common\Hades\x64\Hades.exe", exes, folders), "games: anything in a library folder");
    Check(!GameDetector.IsGame(@"E:\SteamLibrary\steamapps\common\Hades\UnityCrashHandler64.exe", exes, folders)
          && !GameDetector.IsGame(@"E:\SteamLibrary\steamapps\common\wallpaper_engine\wallpaper32.exe", exes, folders)
          && !GameDetector.IsGame(@"C:\Windows\explorer.exe", exes, folders), "games: not crash handlers, Wallpaper Engine or other programs");
    Check(GameDetector.SteamLibraries("\"0\"\n{\n\t\"path\"\t\t\"E:\\\\SteamLibrary\"\n}").SequenceEqual([@"E:\SteamLibrary"]), "games: Steam's library list");
}

// --- config round trip
var path = Path.Combine(Path.GetTempPath(), $"rigcontrol-{Guid.NewGuid():N}.json");
cfg.Save(path);
var back = AppConfig.Load(path);
File.Delete(path);
Check(back.Curves.Count == cfg.Curves.Count && back.Fans["/lpc/it8689e/0/control/0"].Curve == "CPU" && back.Curves[0].Points.Count == cfg.Curves[0].Points.Count, "config round trip");

// --- modes: profiles and device settings switched together, and undo's way back for a device
{
    var c = new AppConfig();
    c.Lighting.Profiles.Add(new() { Name = "Dark" });
    var before = new Dictionary<string, PeripheralState> { ["m"] = new() { Dpi = 800, Stages = [400, 800], Extras = new() { ["lift"] = 2, ["odd"] = -1 } } };
    c.AddMode("Gaming");
    c.AddCooling("Performance"); c.Lighting.Active = "Dark";
    c.Peripherals["m"] = new() { Dpi = 1600, Lights = true, Extras = new() { ["lift"] = 0, ["odd"] = 1 } };
    c.KeepInOtherModes(before);
    c.SwitchMode("Default");
    Check((c.ActiveMode, c.ActiveCooling, c.Lighting.Active) == ("Default", "Default", "Default"), "modes: each brings its own profiles back");
    Check(c.Peripherals["m"] is { Dpi: 800, Stages: null, Lights: true } d && d.Extras!["lift"] == 2 && d.Extras["odd"] == 1, "modes: a setting first changed in one mode goes back to what the device had in the others");
    c.SwitchMode("Gaming");
    Check((c.ActiveCooling, c.Lighting.Active, c.Peripherals["m"].Dpi) == ("Performance", "Dark", 1600), "modes: and the other one's settings come in again");
    c.SwitchMode("Default", "Default", null);
    Check(c.Modes.First(m => m.Name == "Gaming").Cooling == "Default", "modes: a profile an app brought in isn't taken for the mode's own");
    c.ProfileRenamed(false, "Dark", "Night");
    Check(c.Modes.First(m => m.Name == "Gaming").Lighting == "Night", "modes: a renamed profile is followed");
    var two = AppConfig.FromSnapshot(c.Snapshot());
    two.SwitchMode("Gaming"); two.DeleteMode();
    Check(two is { ActiveMode: "Default", Modes.Count: 1 } && two.Peripherals["m"].Dpi == 800, "modes: saved with the settings; deleting one goes to another");
}

// --- backups: what's about to be overwritten is kept, at most one an hour by itself
{
    var dir = Directory.CreateTempSubdirectory("rigcontrol-backups").FullName;
    var file = Path.Combine(dir, "config.json");
    var c = new AppConfig { HotAlert = 1 };
    c.Save(file); c.HotAlert = 2; c.Save(file); c.HotAlert = 3; c.Save(file);
    var kept = AppConfig.Backups(file);
    Check(kept.Count == 1 && AppConfig.Load(kept[0].Path).HotAlert == 1, "backups: the settings before the first change are kept, not every save");
    c.BackUp(file); c.BackUp(file);
    kept = AppConfig.Backups(file);
    Check(kept.Count == 2 && AppConfig.Load(kept[0].Path).HotAlert == 3, "backups: asked for, once per state, newest first");
    for (int i = 10; i < 50; i++) { c.HotAlert = i; c.BackUp(file); Thread.Sleep(2); }
    kept = AppConfig.Backups(file);
    Check(kept.Count == 30 && AppConfig.Load(kept[0].Path).HotAlert == 49, "backups: only the newest 30 stay");
    Directory.Delete(dir, true);
}

// --- the overview's hour of history: gaps stay gaps, nothing is made up
{
    var hist = new SensorHistory();
    Check(hist.Last == -1 && hist.Range(0, 180) is null && float.IsNaN(hist.At(0, 5)), "history: empty at first");
    for (int t = 1000; t < 1010; t++) hist.Add(t, t - 960, 50, null, 30);
    hist.Add(1015, 60, null, null, 30); // five seconds missed
    Check(hist.At(0, 1009) == 49 && float.IsNaN(hist.At(0, 1012)) && hist.At(0, 1015) == 60, "history: seconds that were skipped are a gap");
    Check(float.IsNaN(hist.At(2, 1005)) && hist.Range(2, 3600) is null && float.IsNaN(hist.At(1, 1015)), "history: a sensor without a reading is a gap");
    Check(hist.Range(0, 3600) == (40f, 60f) && hist.Range(0, 1) == (60f, 60f), "history: lowest and highest of the seconds asked for");
    var c = new float[3]; hist.Columns(0, 1008, 4, c);
    Check(c[0] == 48.5f && c[1] == 60 && float.IsNaN(c[2]), "history: columns average what's there and stay empty where nothing is");
    hist.Add(900, 99); hist.Add(1015, 61);
    Check(hist.Last == 1015 && hist.At(0, 1015) == 61 && float.IsNaN(hist.At(0, 900)), "history: time never goes back; the same second again replaces it");
    hist.Add(1015 + 20 * 3600, 42); // a long sleep
    Check(hist.Range(0, 3600) == (42f, 42f) && float.IsNaN(hist.At(0, 1015)) && hist.First == 1000, "history: after a long sleep only the new reading is left");
    for (long t = 100_000; t < 110_000; t++) hist.Add(t, t % 100);
    Check(hist.At(0, 109_999 - 3599) == (109_999 - 3599) % 100 && float.IsNaN(hist.At(0, 109_999 - 3700)), "history: a full hour is kept, and no more");
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (long t = 110_000; t < 120_000; t++) hist.Add(t, 1, 2, 3, 4);
    Check(GC.GetAllocatedBytesForCurrentThread() - before < 1000, "history: recording takes no new memory");
}

// --- low mode: with a game by itself, always, never
{
    bool Low(LowMode m, bool game) => new AppConfig { LowMode = m }.DrawsLow(game);
    Check(new AppConfig().LowMode == LowMode.Automatic && Low(LowMode.Automatic, true) && !Low(LowMode.Automatic, false), "low mode: automatic follows a game");
    Check(Low(LowMode.On, false) && !Low(LowMode.Off, true), "low mode: on and off don't");
}

// --- frame pacing: whole refreshes, 48 to 90 frames a second when nothing is touched
{
    double Fps(double hz, bool touched = false, bool focused = true) => hz / FramePacing.Refreshes(hz, touched, focused);
    Check(Fps(165) == 55 && Fps(144) == 48 && Fps(120) == 60 && Fps(240) == 60 && Fps(360) == 60 && Fps(60) == 60 && Fps(75) == 75, "pacing: 48 to 75 when nothing is touched");
    Check(Fps(90) == 90 && Fps(100) == 50 && Fps(59.94) == 59.94, "pacing: never far below 60 on a screen in between");
    Check(new[] { 60d, 144, 165, 360 }.All(hz => Fps(hz, touched: true) == hz), "pacing: every refresh while touched");
    Check(Fps(165, focused: false) is > 25 and < 31 && Fps(60, true, false) == 30 && Fps(0) == 0, "pacing: about 30 behind another window");
}

// --- labels beside the PC: near their parts, apart from each other, no lines crossing
{
    var at = LabelColumn.Spread([100, 110, 400], [50, 50, 50], 0, 500);
    Check(at is [80, 130, 400], "labels: two that want the same place share it, one alone gets its own");
    at = LabelColumn.Spread([450, 460, 470], [50, 50, 50], 0, 500);
    Check(at is [350, 400, 450] && LabelColumn.Spread([-40, 0], [50, 50], 10, 500) is [10, 60], "labels: they stay between top and bottom");
    var random = new Random(5); bool crossed = false;
    for (int t = 0; t < 300; t++)
    {
        var parts = Enumerable.Range(0, 6).Select(_ => new System.Numerics.Vector2(random.Next(150, 400), random.Next(0, 600))).ToArray(); double[] tall = [.. parts.Select(_ => 80.0)];
        var order = LabelColumn.Order(parts, tall, 100, 0, 600); var y = LabelColumn.Spread([.. order.Select(i => parts[i].Y - 15.0)], tall, 0, 600);
        for (int i = 0; i < 6; i++) for (int j = 0; j < i; j++) crossed |= LabelColumn.Cross(new(100, (float)y[i] + 15), parts[order[i]], new(100, (float)y[j] + 15), parts[order[j]]);
    }
    Check(!crossed, "labels: no two lines cross");
    var pointless = Demo.Peripherals().SelectMany(p => p.Caps.Extras).Select(x => x.Group).Distinct().Where(g => g != "" && !g.StartsWith("Config", StringComparison.OrdinalIgnoreCase) && DevicePart.Of(g) == "").ToList();
    Check(pointless.Count == 0, "device parts: every group of settings has one to point at" + string.Concat(pointless.Select(g => ", not " + g)));
    Check(DevicePart.Of("Left trigger") == "left trigger" && DevicePart.Of("Buttons · kept in the mouse") == "side" && DevicePart.Of("Something new") == "", "device parts: names with more words, and unknown ones");
}

// --- how devices are drawn: which keys, and which LED lights each
{
    var pro = DeviceLook.Of(RgbDeviceType.Keyboard, "SteelSeries Apex Pro", KeyCap.Layout(false, true));
    Check(pro is { Size: KeySize.Full, Screen: true, Wheel: true, Rest: true, Iso: false } && pro.Keys.Count == 104, "looks: a full-size Apex Pro with its screen, wheel and rest");
    int[] counts = [.. new[] { "Apex Pro TKL", "Keyboard 75%", "Keyboard 65%", "Apex Pro Mini" }.Select(n => DeviceLook.Of(RgbDeviceType.Keyboard, n).Keys.Count)];
    Check(counts is [87, > 80 and < 87, > 64 and < 72, 61] && DeviceLook.Of(RgbDeviceType.Keyboard, "Apex Pro Mini") is { Screen: false }, "looks: smaller keyboards have fewer keys: " + string.Join(", ", counts));
    foreach (var size in Enum.GetValues<KeySize>()) foreach (bool iso in new[] { false, true })
    {
        var keys = new DeviceLook(RgbDeviceType.Keyboard, size, iso).Keys;
        Check(keys.Select(k => k.Cap.Hid).Distinct().Count() == keys.Count && keys.Max(k => k.Row) < DeviceLook.Rows && keys.Max(k => k.Column) < 32, $"looks: {size}, tall Enter {iso}: every key once, within the rows");
        var caps = keys.Select(k => k.Cap).ToList(); var seen = new HashSet<KeyCap> { caps[0] }; var next = new Queue<KeyCap>(seen);
        while (next.TryDequeue(out var at)) foreach (var to in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) if (KeyCap.Beside(caps, at, to) is { } k && seen.Add(k)) next.Enqueue(k);
        Check(seen.Count == caps.Count, $"looks: {size}, tall Enter {iso}: the arrow keys reach every key" + string.Concat(caps.Except(seen).Select(k => ", not " + k.Label)));
    }
    Check(KeyCap.HidOf("Key: A", out _) == 4 && KeyCap.HidOf("Logo", out _) is null, "looks: LEDs by name");
    var leds = pro.KeyLeds(["Key: A", .. pro.Keys.Skip(1).Select(_ => "Logo")], []); Check(leds.Length == DeviceLook.Rows && leds.Sum(r => r.Count(l => l == 0)) == 1, "looks: a key's LED lights that key only");
    Check(DeviceLook.Of(RgbDeviceType.Headset, "Razer Hammerhead").Type == RgbDeviceType.Earbuds && DeviceLook.Of(RgbDeviceType.Headset, "Arctis 7") is { Type: RgbDeviceType.Headset, Strap: true }, "looks: earbuds aren't a headset");
}

// --- your PC: guesses by name, the saved layout as it is, and room made on a spot
{
    List<StarterFan> fans = [new("/lpc/0", "CPU fan", "Board"), new("/x/1", "Pump", "AIO"), new("/x/2", "Fan 1", "AIO"), new("/x/3", "Fan 2", "AIO"),
        new("/h/4", "Front 1", "Hub"), new("/h/5", "Front 2", "Hub"), new("/lpc/7", "Rear exhaust", "Board"), new("/gpu-nvidia/0/1", "GPU Fan 1", "Card"), new("/lpc/8", "Fan #5", "Board")];
    var g = PcLayout.Resolve(null, fans, "AIO", out var guessed);
    string At(string id) => string.Join(",", g.Fans[id]);
    Check(g is { Cooler: PcCooler.Liquid, Radiator: PcPlace.Top, RadiatorFans: 2 } && At("/x/1") == "pump1" && At("/x/2") == "top2" && At("/x/3") == "top3", "your PC: the cooler's fans go on the radiator, its pump on the CPU");
    Check(At("/lpc/0") == "cpu1" && At("/h/4") == "front1" && At("/h/5") == "front2" && At("/lpc/7") == "rear1" && At("/gpu-nvidia/0/1") == "gpu1" && At("/lpc/8") == "front3", "your PC: names say where a fan is; the rest fill free spots");
    Check(guessed.SetEquals(fans.Select(f => f.Id).Where(id => !id.Contains("gpu"))), "your PC: with nothing set, every place is a suggestion, but the graphics card's own fans");
    g = PcLayout.Resolve(null, [new("/lpc/0", "CPU Fan", "Board"), new("/lpc/1", "AIO Pump", "Board")], null, out _);
    Check(g.Cooler == PcCooler.Liquid && At("/lpc/0") == "top2,top3", "your PC: with a pump and no other fan for the radiator, the CPU header drives it");
    g = PcLayout.Resolve(null, [new("/lpc/0", "CPU Fan", "Board"), .. Enumerable.Range(1, 20).Select(i => new StarterFan($"/lpc/{i}", $"Fan #{i}", "Board"))], null, out _);
    var used = g.Fans.Values.SelectMany(a => a).Where(a => !PcLayout.Shared(a)).ToList();
    Check(g.Cooler == PcCooler.Air && used.Count == used.Distinct().Count() && g.Fans.Count == 21 && g.Fans["/lpc/20"].Count == 0, "your PC: no spot is given twice, and fans beyond the spots stay out of the picture");

    // twelve fans, air: every one of them has a place, the cooler's own two each their own
    List<StarterFan> twelve = [new("a", "CPU fan", "B"), new("b", "CPU OPT", "B"), new("c", "Rear", "B"), new("d", "Top", "B"), new("e", "Front 1", "B"), new("f", "Front 2", "B"), new("g", "Front 3", "B"), new("h", "Bottom", "B"), .. Enumerable.Range(1, 4).Select(i => new StarterFan($"u{i}", $"Fan #{i}", "B"))];
    g = PcLayout.Resolve(null, twelve, null, out _);
    Check(g.Cooler == PcCooler.Air && At("a") == "cpu1" && At("b") == "cpu2" && g.Fans.Values.All(a => a.Count == 1) && g.Fans.Values.SelectMany(a => a).Distinct().Count() == 12, "your PC: twelve fans each get a place of their own");
    g = PcLayout.Resolve(new PcLayout { Fans = new() { ["a"] = ["cpu1"], ["b"] = ["cpu1"], ["c"] = ["front1"], ["e"] = [] } }, twelve, null, out guessed);
    Check(At("a") == "cpu1" && At("b") == "cpu2" && At("c") == "front1" && At("e") != "front1" && !guessed.Contains("c") && guessed.IsSupersetOf(["b", "e"]), "your PC: a setting beats a name; two on one spot by hand, and one with no spot, are suggested anew");

    // the cooler follows the fans until you pick one. A layout as the first redesign build saved it: Air, though nobody chose that.
    static List<StarterFan> Cpu(params string[] names) => [.. names.Select((n, i) => new StarterFan($"c{i}", n, "B"))];
    const string M = "/lpc/it8689e/0/control/";
    List<StarterFan> rig = [new(M + "0", "CPU Front", "Board"), new(M + "1", "Exhaust fan", "Board"), new(M + "4", "CPU Back", "Board"),
        .. new (string id, string name)[] {("n1/fan/1", "Bottom Front"), ("n1/fan/2", "Bottom Mid"), ("n1/fan/3", "Bottom Back"), ("n2/fan/1", "Top Back"), ("n2/fan/2", "Top Front"), ("n2/fan/3", "Top Mid"), ("n3/fan/1", "Front Top"), ("n3/fan/2", "Front Mid"), ("n3/fan/3", "Front Bottom") }.Select(f => new StarterFan(f.id, f.name, "Hub")),
        new("/gpu-nvidia/0/control/1", "GPU Fan 1", "Card"), new("/gpu-nvidia/0/control/2", "GPU Fan 2", "Card")];
    var first = AppConfig.FromSnapshot($$$"""
        {"Pc":{"Case":"Showcase","Cooler":"Air","Radiator":"Top","RadiatorFans":2,"Skipped":false,"RingsShowLighting":true,"Fans":{
        "n1/fan/1":["bottom3"],"n1/fan/2":["bottom2"],"n1/fan/3":["bottom1"],"n2/fan/1":["top1"],"n2/fan/2":["top3"],"n2/fan/3":["top2"],
        "{{{M}}}0":["cpu1"],"{{{M}}}1":["rear1"],"{{{M}}}4":["cpu1"],"n3/fan/1":["side1"],"n3/fan/2":["side2"],"n3/fan/3":["side3"] } } }
        """).Pc!;
    g = PcLayout.Resolve(first, rig, null, out guessed);
    Check(g is { Cooler: PcCooler.Air, Stock: false, DualTower: false, Case: PcCase.Showcase, RingsShowLighting: true } && At(M + "0") == "cpu1" && At(M + "4") == "cpu2" && At("n1/fan/1") == "bottom3" && g.Fans.Count == 14, "cooler: two CPU fans are a tower with one on each side, also from the first build's file");
    PcLayout Cool(PcLayout? from, params string[] names) => g = PcLayout.Resolve(from, Cpu(names), null, out guessed);
    Check(Cool(null, "CPU Fan", "Rear") is { Cooler: PcCooler.Air, Stock: false } && At("c0") == "cpu1", "cooler: one CPU fan is a tower with one fan");
    Check(Cool(null, "Rear", "Front 1").Stock && Cool(new() { Cooler = PcCooler.Air }, "Rear").Stock, "cooler: no CPU fan is a small one");
    Check(Cool(new(), "CPU Fan", "Radiator 1", "Radiator 2").Cooler == PcCooler.Liquid && Cool(new(), "CPU Fan", "Pump").Cooler == PcCooler.Liquid, "cooler: a pump or a radiator is liquid, whatever Air was saved without a choice");
    Check(!Cool(new() { Stock = true, CoolerChosen = true }, "CPU Front", "CPU Back").Stock && Cool(new() { Stock = true, CoolerChosen = true }, "CPU Fan").Stock, "cooler: a small one you chose stays, except with two fans on the CPU");
    Check(!Cool(new() { CoolerChosen = true }, "Rear").Stock && Cool(new() { Cooler = PcCooler.Liquid }, "Rear").Cooler == PcCooler.Liquid && Cool(new() { DualTower = true }, "Rear").DualTower, "cooler: one you chose stays");

    // the graphics card's fans: as many as it has, on as many channels as it reports
    const string G1 = "/gpu-nvidia/0/control/1", G2 = "/gpu-nvidia/0/control/2"; List<StarterFan> two = [new(G1, "GPU Fan 1", "Card"), new(G2, "GPU Fan 2", "Card")];
    PcLayout Cards(PcLayout? from, List<StarterFan> of) => g = PcLayout.Resolve(from, of, null, out guessed);
    Check(Cards(null, two) is { CardFans: 3, CardSuggested: true } && g.CardFanOf.SequenceEqual([G1, G2, G1]) && guessed.Count == 0, "card: three fans on two channels, the outer two suggested together");
    Check(Cards(new() { CardFanOf = [G2, G1, G1], CardFans = 3 }, two) is { CardSuggested: false } && g.CardFanOf.SequenceEqual([G2, G1, G1]), "card: which fans share one can be set");
    Check(Cards(new() { ShortCard = true }, two) is { CardFans: 2, CardSuggested: false } && Cards(new() { CardFans = 1 }, two).CardFans == 2 && Cards(null, []) is { CardFans: 3, CardSuggested: false }, "card: two on a short one, never fewer than it reports");
    Check(Cards(new() { Fans = new() { [G1] = ["front1"], [G2] = [PcLayout.Off] } }, two).Fans.Values.All(a => a is ["gpu1"]), "card: its fans are always on it");

    // settings: location and airflow of a fan
    var set = new PcLayout { Skipped = true }; PcLayout Now(List<StarterFan>? of = null) => g = PcLayout.Resolve(set, of ?? twelve, null, out guessed);
    set.SetPlace("c", "front1", Now()); Now();
    Check(!set.Skipped && At("c") == "front1" && At("e") == "rear1" && !guessed.Contains("c") && !guessed.Contains("e") && guessed.Contains("f") && set.Fans.Count == 2, "location: onto a taken place they change places, and both are settings then");
    Check(g.AirOf("c", "front1") == PcAir.In && g.AirOf("e", "rear1") == PcAir.Out && g.AirOf("h", At("h")) == PcAir.In && g.AirOf("d", At("d")) == PcAir.Out && g.AirOf("a", "cpu1") == PcAir.Out, "airflow: a side's usual one to begin with");
    set.SetAirflow("e", PcAir.In, g); Now(); Check(g.AirOf("e", At("e")) == PcAir.In, "airflow: set the other way, it stays");
    set.SetPlace("e", "rear2", g); Now(); Check(At("e") == "rear2" && g.AirOf("e", "rear2") == PcAir.In, "airflow: another position on the same side keeps it");
    set.SetPlace("e", "side1", g); Now(); Check(At("e") == "side1" && g.AirOf("e", "side1") == PcAir.In && set.Airflow.Count == 0, "airflow: another side starts with its usual one");
    set.SetAirflow("d", PcAir.In, g); Now(); Check(!guessed.Contains("d") && At("d") == "top1" && g.AirOf("d", "top1") == PcAir.In, "airflow: setting it settles the place too");
    var renamed = twelve.Select(f => f.Id switch { "c" => f with { Name = "Bottom front" }, "e" => f with { Name = "Rear exhaust" }, _ => f }).Reverse().ToList(); Now(renamed);
    Check(At("c") == "front1" && At("e") == "side1" && g.AirOf("e", "side1") == PcAir.In, "location: another name or another order moves nothing that was set");
    Now([.. twelve.Where(f => f.Id != "c")]); bool taken = g.Fans.Any(f => f.Value.Contains("front1")); Now(); Check(At("c") == "front1" && set.Fans.ContainsKey("c"), $"location: a fan that was away comes back to its place{(taken ? ", though another was suggested there meanwhile" : "")}");
    set.SetPlace("c", null, g); Now(); Check(At("c") == "" && !guessed.Contains("c") && set.Fans["c"] is [PcLayout.Off], "location: not shown is a setting too");
    set.SetPlace("c", "front2", g); Now(); Check(At("c") == "front2" && g.Fans.Count(f => f.Value.Contains("front2")) == 1, "location: one that wasn't shown takes a place; the one there gets another");
    set.SetPlace("c", "top3", g, also: true); Now(); Check(At("c") == "front2,top3", "location: one channel can have two fans");
    set.LeavePlace("c", "front2", g); Now(); Check(At("c") == "top3", "location: and lose one of them");
    set.Accept(g, guessed); Now(); Check(guessed.Count == 0 && set.Fans.Count == 12 && g.Fans.Values.SelectMany(a => a).Distinct().Count() == 12, "location: Use these makes settings of all suggestions");

    // any PC: what's found decides, and nothing is lost
    static List<StarterFan> Named(params string[] names) => [.. names.Select((n, i) => new StarterFan(n.StartsWith("GPU") ? $"/gpu/{i}" : $"f{i}", n, "B"))];
    g = PcLayout.Resolve(null, [], null, out guessed, card: false);
    Check(g.Fans.Count == 0 && guessed.Count == 0 && g.NoCard, "your PC: no fans and no graphics card is a PC too");
    g = PcLayout.Resolve(null, Named("Fan #1"), null, out guessed);
    Check(At("f0") != "" && guessed.Count == 1 && !g.NoCard, "your PC: a single fan has a place");
    g = PcLayout.Resolve(null, Named("Front 1", "Front 2", "Rear", "CPU"), null, out guessed);
    Check(At("f0") == "front1" && At("f1") == "front2" && At("f2") == "rear1" && At("f3") == "cpu1" && !g.DualTower, "your PC: two at the front, one at the back, one on the cooler");
    g = PcLayout.Resolve(null, Named("CPU Front", "CPU Mid", "CPU Back"), null, out guessed);
    Check(g.DualTower && At("f0") == "cpu1" && At("f1") == "cpu3" && At("f2") == "cpu2", "your PC: three on the cooler make it a twin tower");
    g = PcLayout.Resolve(null, Named("Pump", "Radiator 1", "Radiator 2", "Radiator 3", "Front 1", "Rear"), null, out guessed);
    Check(g is { Cooler: PcCooler.Liquid, RadiatorFans: 3 } && At("f1") == "top1" && At("f3") == "top3" && At("f4") == "front1", "your PC: a radiator with three fans at the top");
    g = PcLayout.Resolve(new PcLayout { Cooler = PcCooler.Liquid, Radiator = PcPlace.Front, RadiatorFans = 2 }, Named("Pump", "Radiator 1", "Radiator 2", "Top"), null, out guessed);
    Check(At("f1").StartsWith("front") && At("f2").StartsWith("front") && At("f1") != At("f2") && At("f3").StartsWith("top"), "your PC: a radiator with two fans at the front");
    foreach (var kind in Enum.GetValues<PcCase>())
        for (int n = 0; n <= 24; n++)
        {
            g = PcLayout.Resolve(new PcLayout { Case = kind }, Named([.. Enumerable.Range(1, n).Select(i => $"Fan #{i}")]), null, out guessed);
            var on = g.Fans.Values.SelectMany(a => a).ToList(); int most = PcLayout.Spots(kind, PcCooler.Air).Count(s => !PcLayout.Shared(s));
            if (on.Count != on.Distinct().Count() || on.Count != Math.Min(n, most) || g.Fans.Count != n) Check(false, $"your PC: {n} fans in a {kind}: {on.Count} of {most} places used");
        }
    g = PcLayout.Resolve(null, Named("Top intake front", "Top intake back", "Front 1", "Bottom exhaust mid"), null, out _);
    Check(g.AirOf("f0", At("f0")) == PcAir.In && g.AirOf("f2", At("f2")) == PcAir.In && g.AirOf("f3", At("f3")) == PcAir.Out, "airflow: a name suggests it as well");
    var before = PcLayout.Resolve(null, Named("Front 1", "Fan #1", "Rear"), null, out _); var after = PcLayout.Resolve(null, Named("Front 1", "Fan #1", "Rear", "Top front", "Bottom mid"), null, out _);
    Check(before.Fans.All(f => after.Fans[f.Key].SequenceEqual(f.Value)), "your PC: more fans don't move the ones that were there");

    // names that say the place
    foreach (var (name, spot) in ((string, string)[])[("CPU Front", "cpu1"), ("CPU Back", "cpu2"), ("Bottom Front", "bottom3"), ("Bottom Mid", "bottom2"), ("Bottom Back", "bottom1"), ("Exhaust fan", "rear1"),
        ("Front Top", "front1"), ("Front Mid", "front2"), ("Front Bottom", "front3"), ("Top Back", "top1"), ("Top Front", "top3"), ("Top Mid", "top2"),
        ("front top fan", "front1"), ("FRONT MIDDLE", "front2"), ("FrontBottomFan", "front3"), ("Front - lower", "front3"), ("Upper front", "front1"), ("Middle front fan", "front2"), ("Lower Front Intake", "front3"), ("Front intake 2", "front2"), ("Front_3", "front3"),
        ("Top Rear", "top1"), ("top exhaust (center)", "top2"), ("Mid top", "top2"), ("Top fan front", "top3"), ("Bottom intake rear", "bottom1"), ("Bottom centre", "bottom2"), ("Rear", "rear1"), ("Rear exhaust", "rear1"), ("Exhaust", "rear1"), ("back fan", "rear1"), ("Rear 2", "rear2"),
        ("CPU", "cpu1"), ("CPU fan 2", "cpu2"), ("cpu rear fan", "cpu2"), ("CPU_OPT", "cpu2"), ("CPU Fan Front", "cpu1"), ("Side Top", "side1"), ("Side 3", "side3")])
    {
        g = PcLayout.Resolve(null, [new("x", name, "B", "Pump Fan")], null, out guessed);
        if (g.Cooler != PcCooler.Air || At("x") != spot) Check(false, $"your PC: \"{name}\" is at {spot}, not {At("x")}");
    }
    foreach (var (name, place) in ((string, string)[])[("Front", "front"), ("Intake", "front"), ("Intake 2", "front"), ("Rear top", "rear"), ("Intake top", "top"), ("Fan #4", ""), ("System fan", ""), ("Fan 7", "")])
    {
        g = PcLayout.Resolve(null, [new("x", name, "B")], null, out guessed);
        if (!At("x").StartsWith(place) || At("x") == "" || guessed.Count != 1) Check(false, $"your PC: \"{name}\" should be a guess at the {place}, not {At("x")}");
    }
    string[] his = ["CPU Front", "CPU Back", "Bottom Front", "Bottom Mid", "Bottom Back", "Exhaust fan", "Front Top", "Front Mid", "Front Bottom", "Top Back", "Top Front", "Top Mid"];
    string[] spotsOf = ["cpu1", "cpu2", "bottom3", "bottom2", "bottom1", "rear1", "front1", "front2", "front3", "top1", "top3", "top2"];
    foreach (var order in (int[][])[[.. Enumerable.Range(0, 12)], [.. Enumerable.Range(0, 12).Reverse()]])
    {
        g = PcLayout.Resolve(null, [.. order.Select(i => new StarterFan($"{i}", his[i], "B", $"Fan #{i}")), new("n", "Fan #3", "B")], null, out guessed);
        Check(g is { Cooler: PcCooler.Air, Case: PcCase.Tower } && order.All(i => At($"{i}") == spotsOf[i]), "your PC: twelve named fans are suggested where their names say");
    }
    g = PcLayout.Resolve(null, [new("a", "Front top", "B"), new("b", "Upper front", "B"), new("c", "Top front", "B")], null, out guessed);
    Check(At("a") == "front1" && At("b") == "front2" && At("c") == "top3", "your PC: two names for one place get two");

    var mine = new PcLayout { Case = PcCase.Showcase, Cooler = PcCooler.Liquid, Radiator = PcPlace.Side, RadiatorFans = 3, Fans = new() { ["/h/4"] = ["bottom1", "bottom2"], ["/h/5"] = [], ["gone"] = ["rear1"] } };
    g = PcLayout.Resolve(mine, fans, "AIO", out guessed);
    Check(g is { Case: PcCase.Showcase, Radiator: PcPlace.Side } && At("/h/4") == "bottom1,bottom2" && !guessed.Contains("/h/4") && guessed.Contains("/lpc/7") && At("/lpc/7") == "rear1" && guessed.Contains("/lpc/8"),
        "your PC: what was set stays, and the others are suggested around it");
    Check(mine.Fans.Count == 3, "your PC: showing it doesn't change the saved layout");
    mine.Fans["/h/4"] = ["bottom2"]; mine.Airflow["/h/4"] = PcAir.Out;
    foreach (var kind in Enum.GetValues<PcCase>())
        foreach (var (place, most) in PcLayout.RadiatorPlaces(kind))
            for (int n = 1; n <= most; n++)
                if (new PcLayout { Case = kind, Cooler = PcCooler.Liquid, Radiator = place, RadiatorFans = n }.RadiatorSpots().Count != n) Check(false, $"your PC: a radiator of {n} at the {place} of a {kind}");
    Check(PcLayout.Resolve(new PcLayout { Case = PcCase.Showcase, Cooler = PcCooler.Liquid, Radiator = PcPlace.Front, RadiatorFans = 9 }, fans, null, out _) is { Radiator: PcPlace.Top, RadiatorFans: 3 }, "your PC: a radiator where the case has no room goes to the top");

    // An older config has no Pc; an older version leaves out what it doesn't know (as this one does here).
    Check(AppConfig.FromSnapshot("""{ "Curves": [ { "Name": "CPU" } ], "HotAlert": 90 }""") is { Pc: null, HotAlert: 90, Curves.Count: 1 }, "config: one from before Your PC loads as it was");
    Check(!new AppConfig().Snapshot().Contains("\"Pc\""), "config: nothing about it is written until it's set up");
    var c = new AppConfig { Pc = mine, HotAlert = 88 };
    var again = AppConfig.Load(WriteTemp(c));
    Check(again.Pc is { Case: PcCase.Showcase, Radiator: PcPlace.Side, RadiatorFans: 3 } && again.Pc.Fans["/h/4"].SequenceEqual(["bottom2"]) && again.Snapshot() == c.Snapshot(), "config: Your PC is saved and loaded");
    {
        // the version before this one loads the settings, changes something and saves them without Your PC
        var file = Path.Combine(Path.GetTempPath(), $"rigcontrol-pc-{Guid.NewGuid():N}", "config.json"); c.Save(file);
        var old = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject(); old.Remove("Pc"); old["HotAlert"] = 77; File.WriteAllText(file, old.ToJsonString());
        var now = AppConfig.Load(file);
        Check(now is { HotAlert: 77, Pc: not null } && now.Pc.Fans["/h/4"] is ["bottom2"] && now.Pc.Airflow["/h/4"] == PcAir.Out, "config: locations and airflow survive a version that doesn't know them");
        now.Pc = null; now.Save(file); Check(AppConfig.Load(file).Pc is null, "config: undone, they don't come back");
        File.WriteAllText(Path.ChangeExtension(file, ".pc.json"), "{ broken"); Check(AppConfig.Load(file) is { Pc: null, HotAlert: 77 }, "config: a damaged file beside the settings does no harm");
        Directory.Delete(Path.GetDirectoryName(file)!, true);
    }
    Check(AppConfig.FromSnapshot("""{ "Pc": { "Case": "Showcase", "Fans": { "x": ["cpu1"] } } }""") is { Pc: { Case: PcCase.Showcase, Color: PcColor.Black, Memory: 2, ShortCard: false, GlassFront: false } }, "config: a layout from before the case's colour, memory and card size loads");
    Check(AppConfig.FromSnapshot(c.Snapshot().Replace("\"Pc\"", "\"FromANewerVersion\"")) is { Pc: null, HotAlert: 88 }, "config: a version that doesn't know a setting loads the rest");
}

{
    // devices with one name are told apart
    Lamp L(string key, string name, string tag = "") => new(key, RgbDeviceType.Dram) { Name = name, Tag = tag };
    var names = LightMap.Names([L("m2", "RAM"), L("m1", "RAM"), L("g", "GPU"), L("s1", "Hub", "A1"), L("s2", "Hub", "B2"), L("t1", "Fan", "X"), L("t2", "Fan", "X")]);
    Check(names["m1"] == "RAM 1" && names["m2"] == "RAM 2" && names["g"] == "GPU" && names["s1"] == "Hub · A1" && names["s2"] == "Hub · B2" && names["t1"] == "Fan 1" && names["t2"] == "Fan 2", "lights: devices with one name are told apart");
}

{
    // which part each light is on
    var pc = PcLayout.Resolve(null, [new("a", "Front top", "B"), new("b", "Front mid", "B"), new("c", "Rear", "B"), new("d", "CPU", "B")], null, out _);
    var lights = LightMap.Pieces([new Lamp("ram1", RgbDeviceType.Dram, ("LEDs", 8, 0)), new Lamp("ram2", RgbDeviceType.Dram, ("LEDs", 8, 0)), new Lamp("gpu", RgbDeviceType.Gpu, ("LEDs", 4, 0)),
        new Lamp("board", RgbDeviceType.Motherboard, ("Back panel", 4, 0)), new Lamp("hub", RgbDeviceType.LedStrip, ("Channel 1", 24, 3), ("Channel 2", 10, 0)), new Lamp("rear", RgbDeviceType.Cooler, ("Rear fan", 8, 0)),
        new Lamp("kb", RgbDeviceType.Keyboard, ("Keys", 104, 0)), new Lamp("ssd", RgbDeviceType.Storage, ("LEDs", 3, 0)), new Lamp("empty", RgbDeviceType.LedStrip, ("Header", 0, 0))]);
    Check(lights.Count == 11 && lights.Single(p => p.Id == "hub|Channel 1|2") is { Start: 16, Count: 8 }, "lights: a channel's fans are told apart, an empty header isn't one");
    var on = LightMap.Resolve(pc, lights, out var hints);
    Check(on["ram1|LEDs|0"] == "ram1" && on["ram2|LEDs|0"] == "ram2" && on["gpu|LEDs|0"] == "gpu" && on["board|Back panel|0"] == "board" && on["kb|Keys|0"] == LightMap.Desk && on["ssd|LEDs|0"] == LightMap.None && on["hub|Channel 2|0"] == "strip1", "lights: each kind on its part");
    Check(on["rear|Rear fan|0"] == "rear1" && on["hub|Channel 1|0"] == "front1" && on["hub|Channel 1|1"] == "front2" && on["hub|Channel 1|2"] == "cpu1", "lights: a name that says where goes first, the others in order");
    Check(!hints.Contains("kb|Keys|0") && hints.Contains("ram1|LEDs|0"), "lights: only what can be somewhere else is a suggestion");
    pc.Lights = new() { ["hub|Channel 1|0"] = "rear1", ["ram1|LEDs|0"] = "ram2", ["gpu|LEDs|0"] = LightMap.None, ["hub|Channel 2|0"] = "side3" };
    on = LightMap.Resolve(pc, lights, out hints);
    Check(on["hub|Channel 1|0"] == "rear1" && on["ram1|LEDs|0"] == "ram2" && on["gpu|LEDs|0"] == LightMap.None && on["rear|Rear fan|0"] != "rear1" && !hints.Contains("hub|Channel 1|0"), "lights: a place that was set wins");
    Check(on["hub|Channel 2|0"] == "strip1" && hints.Contains("hub|Channel 2|0"), "lights: a place this PC doesn't have is a suggestion again");
    Check(PcLayout.Resolve(pc, [], null, out _).Lights.Count == 4, "lights: their places stay with the layout");
    pc = PcLayout.Resolve(null, [], null, out _, card: false); on = LightMap.Resolve(pc, lights, out _);
    Check(on["gpu|LEDs|0"] == LightMap.None && on["hub|Channel 1|0"] == LightMap.None, "lights: no card and no fans, no place");
    Span<Rgb> cols = new Rgb[9]; LightMap.Along([new(0, 0, 0), new(200, 0, 0)], cols, ring: false); Check(cols[0].R == 0 && cols[4].R == 100 && cols[8].R == 200, "lights: along a strip, end to end");
    LightMap.Along([new(0, 0, 0), new(200, 0, 0)], cols, ring: true); Check(cols[0].R == 0 && cols[4].R == 200 && cols[8].R == 0, "lights: around a ring, back to the first");
    LightMap.Along([], cols, ring: true); Check(cols[4] == default, "lights: none is dark");
    var there = new Rgb[4]; var reversed = new Rgb[4]; float[] xs = [0, .25f, .5f, .75f];
    EffectMath.Render(new() { Kind = EffectKind.Rainbow }, .5, xs, null, there); EffectMath.Render(new() { Kind = EffectKind.Rainbow, Reverse = true }, -.5, xs, null, reversed);
    Check(there.SequenceEqual(reversed) && !there.SequenceEqual(new Rgb[4]), "effects: a wave the other way");
}

Console.WriteLine(failed == 0 ? "\nall checks passed" : $"\n{failed} check(s) FAILED");
return failed == 0 ? 0 : 1;

// Read-only: dumps the first input reports of each NZXT device (no writes).
static void RawHid()
{
    foreach (var d in HidSharp.DeviceList.Local.GetHidDevices(0x1E71))
    {
        Console.WriteLine($"{d.ProductID:X4} in={d.GetMaxInputReportLength()} {d.GetSerialNumber()}");
        if (!d.TryOpen(out HidSharp.HidStream s)) { Console.WriteLine("  open failed"); continue; }
        using (s)
        {
            s.ReadTimeout = 1500;
            var until = DateTime.Now.AddSeconds(3);
            while (DateTime.Now < until)
            {
                try { var b = s.Read(); Console.WriteLine($"  {b.Length}: {Convert.ToHexString(b, 0, Math.Min(48, b.Length))}"); }
                catch (Exception e) { Console.WriteLine($"  {e.GetType().Name}: {e.Message}"); }
            }
        }
    }
}

// Read-only: lists what the hub finds. Never sets a fan, never releases one.
static void Probe()
{
    using var hub = new HardwareHub();
    hub.Open();
    Thread.Sleep(1500); // let Hue2 status reports arrive
    hub.Update();
    foreach (var p in hub.Problems) Console.WriteLine($"problem: {p}");
    Console.WriteLine($"\n{hub.Temps.Count} temperatures");
    foreach (var t in hub.Temps) Console.WriteLine($"  {t.Value,6:0.0} °C  {t.Name,-28} {t.Device,-32} {t.Id}");
    Console.WriteLine($"\n{hub.Fans.Count} fan channels");
    foreach (var f in hub.Fans) Console.WriteLine($"  {f.Rpm,6:0} rpm {f.Duty,5:0}%  {f.Name,-14} {f.Device,-48} {f.Id}");
}

/// <summary>A headset's USB reports: the answer to one, if it's a question the headset takes.</summary>
sealed class FakeReports(Func<byte[], byte[]?> answer) : RazerHeadset.IReportIo
{
    public byte[]? Exchange(byte[] report, Func<byte[], bool>? accept, int ms) => answer(report) is { } r && accept?.Invoke(r) == true ? r : null;
    public void Dispose() { }
}

/// <summary>A serial port with a device on it: what it says to each thing written.</summary>
sealed class FakePort(Func<byte[], byte[]> answer) : MemoryStream
{
    readonly Queue<byte> _in = new();
    public override void Write(ReadOnlySpan<byte> b) { foreach (var x in answer(b.ToArray())) _in.Enqueue(x); }
    public override void Write(byte[] b, int offset, int count) => Write(b.AsSpan(offset, count));
    public override int Read(Span<byte> b) { int n = 0; while (n < b.Length && _in.Count > 0) b[n++] = _in.Dequeue(); return n; }
    public override int ReadByte() => _in.Count > 0 ? _in.Dequeue() : -1;
    protected override void Dispose(bool disposing) { } // opened again for the next round
}

/// <summary>A monitor's numbered values.</summary>
sealed class FakeVcp(Dictionary<byte, (int now, int max)> values) : DesktopMonitor.IVcp
{
    public (int now, int max)? Get(byte code) => values.TryGetValue(code, out var v) ? v : null;
    public void Set(byte code, int value) => values[code] = (value, values[code].max);
    public void Dispose() { }
}

/// <summary>A pretend RGB device that notes when each frame arrives.</summary>
sealed class TestCard(string id) : FanChannel(id, id, "Card")
{
    public double? Told; public int Sets, Releases; public bool Refuses, Throws, Stuck, Stands; public double Most = 100; double _at;
    public override double Min => 30;
    public override double Max => Most;
    public override void Set(float percent) { Sets++; if (Throws) throw new InvalidOperationException("no."); Told = Math.Round(percent, 1); }
    public override void Release() { Releases++; if (Stuck) throw new InvalidOperationException("busy."); Told = null; }
    public void Tick() { if (!Refuses) _at = Told ?? 0; (Duty, Rpm) = ((float)_at, Stands ? 0 : (float)_at * 32); }
}

sealed class TestFan(string name) : FanChannel($"test/{name}", name, "test")
{
    public override void Set(float percent) { }
    public override void Release() { }
}

sealed class PacedTarget(string key, int fps) : IRgbTarget
{
    readonly List<double> _at = [];
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    public int Modes;
    public string Key => key;
    public string Name => key;
    public string Tag => "";
    public RgbDeviceType Type => RgbDeviceType.LedStrip;
    public IReadOnlyList<RgbMode> Modes_ => [];
    IReadOnlyList<RgbMode> IRgbTarget.Modes => Modes_;
    public IReadOnlyList<RgbZone> Zones => [];
    public int LedCount => 8;
    public float[] LedX { get; } = [0, 1 / 7f, 2 / 7f, 3 / 7f, 4 / 7f, 5 / 7f, 6 / 7f, 1];
    public int MaxFps => fps;
    public void EnterDirect() => Modes++;
    /// <summary>How long each send takes (a slow USB device).</summary>
    public int SendMs;
    public void SetLeds(Rgb[] colors) { if (SendMs > 0) Thread.Sleep(SendMs); lock (_at) _at.Add(_clock.Elapsed.TotalMilliseconds); }
    public void ApplyMode(int index, RgbMode mode) { }
    /// <summary>Milliseconds between frames, skipping the first few while the engine starts.</summary>
    public double[] Gaps() { lock (_at) return [.. _at.Skip(4).Zip(_at.Skip(5), (a, b) => b - a)]; }
}

/// <summary>A device with lights that does nothing: its zones as (name, lights, fans).</summary>
sealed class Lamp(string key, RgbDeviceType type, params (string Name, int Leds, int Fans)[] zones) : IRgbTarget
{
    public string Key => key; public string Name { get; init; } = key; public string Tag { get; init; } = ""; public RgbDeviceType Type => type; public IReadOnlyList<RgbMode> Modes => [];
    public IReadOnlyList<RgbZone> Zones { get; } = [.. zones.Select((z, i) =>
    {
        var zone = new RgbZone { Name = z.Name, LedsCount = (uint)z.Leds, LedsMin = (uint)z.Leds, LedsMax = (uint)z.Leds, StartLed = zones.Take(i).Sum(p => p.Leds) };
        for (uint s = 0; s < z.Fans; s++) zone.Segments.Add(new RgbSegment { Name = $"Fan {s + 1}", StartIndex = s * (uint)(z.Leds / z.Fans), LedsCount = (uint)(z.Leds / z.Fans) });
        return zone;
    })];
    public int LedCount => zones.Sum(z => z.Leds); public float[] LedX => new float[LedCount]; public int MaxFps => 30;
    public void EnterDirect() { } public void SetLeds(Rgb[] colors) { } public void ApplyMode(int index, RgbMode mode) { }
}
