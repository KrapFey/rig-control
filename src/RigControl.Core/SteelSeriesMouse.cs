using System.Diagnostics;
using System.Text.Json;
using HidSharp;

namespace RigControl.Core;

/// <summary>
/// SteelSeries mice (Rival, Sensei, Aerox, Prime, Kana, Kinzu… about 80 models) through rivalcfg in the bundled
/// Python (liquidctl\rival.py): DPI presets, polling rate, sleep timer, battery and what the buttons do (the Aerox 9's from MouseForge). rivalcfg's commands are
/// write-only, so RigControl shows what it set. Settings are sent live, never saved to the mouse's flash, and sent
/// again whenever the mouse appears. Lighting stays with OpenRGB.
/// </summary>
public sealed class SteelSeriesMouse : IPeripheral
{
    readonly int _vid, _pid;
    readonly bool _pair; // older mice: two presets set one by one, the active one only by the mouse's button
    readonly (string name, string value)[] _actions; // what a button can do: shown, and as rivalcfg calls it
    readonly Dictionary<string, int>? _unknown; // the buttons can't be read
    PeripheralState _cache;
    double _cacheAt = double.NegativeInfinity;
    static readonly Stopwatch Clock = Stopwatch.StartNew();

    public string Key { get; }
    public string Name { get; }
    public string Kind => "Mouse";
    public string Source => "SteelSeries protocol · from rivalcfg";
    public PeripheralCaps Caps { get; }

    /// <summary>Checks replace the Python helper with this (arguments → JSON output).</summary>
    internal static Func<string[], string?>? RunOverride { get; set; }
    static string Helper => Path.Combine(LiquidctlBridge.RuntimeDir, "rival.py");
    static string Python => Path.Combine(LiquidctlBridge.RuntimeDir, "python", "python.exe");

    SteelSeriesMouse(JsonElement d)
    {
        _vid = d.GetProperty("vid").GetInt32();
        _pid = d.GetProperty("pid").GetInt32();
        Key = $"steelseries/{_pid:X4}";
        Name = d.GetProperty("name").GetString() ?? $"SteelSeries mouse {_pid:X4}";
        _pair = d.GetProperty("presets").GetString() == "pair";
        int[] dpi = d.GetProperty("dpi") is { ValueKind: JsonValueKind.Array } r ? [.. r.EnumerateArray().Select(x => x.GetInt32())] : [];
        bool sleep = d.GetProperty("sleep").ValueKind == JsonValueKind.Array;
        var kinds = d.TryGetProperty("actions", out var a) ? a.EnumerateArray().Select(x => x.GetString()!).ToHashSet() : [];
        _actions = [.. Actions.Where(x => x.kind is "" || kinds.Contains(x.kind)).Select(x => (x.name, x.value))];
        ExtraSetting[] buttons = kinds.Count == 0 ? [] : [.. d.GetProperty("buttons").EnumerateArray().Select(b => (id: b[0].GetString()!, own: b[1].GetString()!)).Select(b => new ExtraSetting
        {
            Id = b.id, Group = "Buttons · changing one sets the others to what's shown, or their own", Choices = [.. _actions.Select(x => x.name)],
            Label = b switch
            {
                (_, "dpi") => "DPI button", ("button2", _) => "Right button", ("button3", _) => "Wheel click", ("button4", _) => "Side button, back", ("button5", _) => "Side button, forward",
                ("scrollup", _) => "Wheel up", ("scrolldown", _) => "Wheel down", _ => b.id.StartsWith("side") ? $"Side key {b.id[4..]}" : $"Button {b.id[6..]}",
            },
        })];
        _unknown = buttons.Length == 0 ? null : buttons.ToDictionary(b => b.Id, _ => -1);
        _cache = new() { Extras = _unknown };
        Caps = new PeripheralCaps
        {
            // The current DPI is the active preset, as with Razer mice.
            DpiMin = dpi.Length == 3 ? dpi[0] : 100,
            DpiMax = dpi.Length == 3 ? dpi[1] : 0,
            DpiStep = dpi.Length == 3 ? dpi[2] : 50,
            MaxStages = d.GetProperty("stages").GetInt32(),
            PollRates = [.. d.GetProperty("poll").EnumerateArray().Select(x => x.GetInt32())],
            SleepTimeout = sleep,
            SleepMinSeconds = 60,
            SleepMaxSeconds = sleep ? d.GetProperty("sleep")[1].GetInt32() * 60 : 900,
            Battery = d.GetProperty("battery").GetBoolean(),
            Charging = d.GetProperty("battery").GetBoolean(),
            Extras = buttons,
        };
    }

    public static List<IPeripheral> FindAll()
    {
        if (RunOverride is null && (!File.Exists(Python) || !File.Exists(Helper))) return [];
        // Starting Python takes a moment: only when a SteelSeries device is plugged in at all.
        if (RunOverride is null && !DeviceList.Local.GetHidDevices(0x1038).Any()) return [];
        if (Run(["list"]) is not { } json) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
            return [.. doc.RootElement.EnumerateArray().Select(d => (IPeripheral)new SteelSeriesMouse(d.Clone()))];
        }
        catch (Exception e)
        {
            AppConfig.Log?.Invoke($"rivalcfg: {e.Message}");
            return [];
        }
    }

    public PeripheralState Read()
    {
        // Only the battery can be read; each read starts Python, so at most every 30 s.
        if (!Caps.Battery || Clock.Elapsed.TotalSeconds - _cacheAt < 30) return _cache;
        _cacheAt = Clock.Elapsed.TotalSeconds;
        if (Run(["battery", _vid.ToString(), _pid.ToString()]) is { } json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                _cache = new PeripheralState
                {
                    Extras = _unknown,
                    BatteryPercent = r.TryGetProperty("level", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : null,
                    Charging = r.TryGetProperty("charging", out var c) && c.ValueKind is JsonValueKind.True or JsonValueKind.False ? c.GetBoolean() : null,
                };
            }
            catch (Exception e) { AppConfig.Log?.Invoke($"rivalcfg {Name}: {e.Message}"); }
        }
        return _cache;
    }

    public void Apply(PeripheralSettings s, PeripheralState now)
    {
        var want = new Dictionary<string, object>();
        if (s.Stages is { Count: > 0 } stages && Caps.MaxStages > 0)
        {
            want["stages"] = stages.Take(Caps.MaxStages).Select(v => Math.Clamp(v, Caps.DpiMin, Caps.DpiMax)).ToList();
            if (!_pair && s.ActiveStage is int a) want["active"] = a;
        }
        else if (s.Dpi is int dpi && Caps.Dpi)
            want["stages"] = new List<int> { Math.Clamp(dpi, Caps.DpiMin, Caps.DpiMax) }; // one preset = that DPI
        if (s.PollRate is int hz && Caps.PollRates.Contains(hz)) want["poll"] = hz;
        if (s.SleepSeconds is int sec && Caps.SleepTimeout) want["sleep"] = Math.Clamp((int)Math.Round(sec / 60.0), 1, Caps.SleepMaxSeconds / 60);
        if (s.Extras is { } set && Caps.Extras.Where(e => set.TryGetValue(e.Id, out var i) && i >= 0 && i < _actions.Length).ToDictionary(e => e.Id, e => _actions[set[e.Id]].value) is { Count: > 0 } buttons)
            want["buttons"] = buttons;
        if (want.Count == 0) return;
        var result = Run(["apply", _vid.ToString(), _pid.ToString(), JsonSerializer.Serialize(want)]);
        if (result is null || !result.Contains("\"ok\": true")) AppConfig.Log?.Invoke($"rivalcfg {Name}: {result ?? "no answer"}");
    }

    /// <summary>What a button can do: the kind (which some mice haven't got), as shown, and as rivalcfg calls it. Saved by place in the list: add at the end.</summary>
    static readonly (string kind, string name, string value)[] Actions =
    [
        ("", "Its own", "default"), ("disabled", "Off", "disabled"), ("dpi", "Next DPI preset", "dpi"),
        ("mouse", "Left click", "button1"), ("mouse", "Right click", "button2"), ("mouse", "Middle click", "button3"), ("mouse", "Back", "button4"), ("mouse", "Forward", "button5"),
        ("scroll", "Scroll up", "scrollup"), ("scroll", "Scroll down", "scrolldown"),
        ("media", "Volume up", "volumeup"), ("media", "Volume down", "volumedown"), ("media", "Mute", "mute"), ("media", "Play or pause", "playpause"), ("media", "Next track", "next"), ("media", "Previous track", "previous"),
        .. new[]
        {
            ("Left Ctrl", "leftctrl"), ("Left Shift", "leftshift"), ("Left Alt", "leftalt"), ("Windows", "leftsuper"), ("Enter", "enter"), ("Esc", "escape"), ("Tab", "tab"), ("Space", "space"),
            ("Backspace", "backspace"), ("Delete", "delete"), ("Insert", "insert"), ("Home", "home"), ("End", "end"), ("Page up", "pageup"), ("Page down", "pagedown"),
            ("Up", "up"), ("Down", "down"), ("Left", "left"), ("Right", "right"), ("Print Screen", "printscreen"), ("-", "-"), ("=", "="),
        }.Concat(Enumerable.Range(0, 26).Select(i => $"{(char)('A' + i)}").Concat(Enumerable.Range(1, 10).Select(i => $"{i % 10}")).Concat(Enumerable.Range(1, 24).Select(i => $"F{i}")).Select(k => (k, k.ToLowerInvariant())))
        .Select(k => ("keys", $"Key: {k.Item1}", k.Item2)),
    ];

    static string? Run(string[] args)
    {
        if (RunOverride is { } o) return o(args);
        var psi = new ProcessStartInfo(Python) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add("-I"); // isolated: ignore PYTHON* env vars and user site-packages
        psi.ArgumentList.Add("-B"); // no __pycache__ beside the app
        psi.ArgumentList.Add(Helper);
        foreach (var a in args) psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(15_000)) { p.Kill(); return null; }
            return output.Result.Trim();
        }
        catch (Exception e)
        {
            AppConfig.Log?.Invoke($"rivalcfg: {e.Message}");
            return null;
        }
    }

    public void Dispose() { }
}
