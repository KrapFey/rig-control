using System.Text.Json;
using System.Text.Json.Serialization;

namespace RigControl.Core;

public enum CurveKind { Graph, Mix, Flat }
public enum MixFunction { Max, Min, Average }

/// <summary>What the tray icon shows.</summary>
public enum TrayShow { Logo, CpuTemp, GpuTemp, Airflow }

/// <summary>When the window draws as little as it can: while a game runs, always, never.</summary>
public enum LowMode { Automatic, Always, Off }

public sealed record CurvePoint(double Temp, double Percent);

/// <summary>A named set of curves and fan settings, kept while another is in use.</summary>
public sealed class CoolingProfile
{
    public string Name { get; set; } = "Default";
    public List<CurveDef> Curves { get; set; } = [];
    public Dictionary<string, FanSettings> Fans { get; set; } = [];
}

/// <summary>A cooling profile, a lighting profile and device settings that go together ("Gaming", "Quiet"), kept while another is in use.</summary>
public sealed class SetupMode
{
    public string Name { get; set; } = "Default";
    public string? Cooling { get; set; }
    public string? Lighting { get; set; }
    public Dictionary<string, PeripheralSettings> Devices { get; set; } = [];
}

/// <summary>While <see cref="Process"/> runs, these profiles are in use (null = leave that one alone).</summary>
public sealed class AppRule
{
    /// <summary>The program's file name, e.g. "game.exe" (".exe" is optional).</summary>
    public string Process { get; set; } = "";
    public string? Cooling { get; set; }
    public string? Lighting { get; set; }
    /// <summary>A whole mode instead of the two profiles.</summary>
    public string? Mode { get; set; }
}

/// <summary>The main window's restored bounds in screen pixels, and whether it was maximized.</summary>
public sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized);

public sealed class CurveDef
{
    public string Name { get; set; } = "Curve";
    public CurveKind Kind { get; set; } = CurveKind.Graph;

    /// <summary>Graph: temperature sensor id.</summary>
    public string? Source { get; set; }
    /// <summary>Graph: points sorted by temperature.</summary>
    public List<CurvePoint> Points { get; set; } = [];
    /// <summary>Only react once the temperature moved this many degrees from the one in use.</summary>
    public double Deadband { get; set; }
    /// <summary>...and stayed there this long.</summary>
    public double ResponseSeconds { get; set; }

    /// <summary>Mix: names of the curves to combine.</summary>
    public List<string> Inputs { get; set; } = [];
    public MixFunction Mix { get; set; } = MixFunction.Max;

    /// <summary>Flat: fixed percent.</summary>
    public double Percent { get; set; }
}

/// <summary>Per fan channel settings, keyed by the channel's device-qualified id.</summary>
public sealed class FanSettings
{
    public string? Name { get; set; }
    public bool Enabled { get; set; }
    public string? Curve { get; set; }
    /// <summary>When set, overrides the curve.</summary>
    public double? Manual { get; set; }
    public double MinPercent { get; set; }
    /// <summary>Kick to at least this when spinning up from 0.</summary>
    public double StartPercent { get; set; }
    /// <summary>Below this the fan is stopped (0 disables).</summary>
    public double StopPercent { get; set; }
    public double StepUp { get; set; } = 8;
    public double StepDown { get; set; } = 8;
    /// <summary>A graphics card's fan: below the card's minimum it's handed back to the card, so it can stop, instead of run at that minimum.</summary>
    public bool LetCardStop { get; set; }
}

public sealed class AppConfig
{
    public List<CurveDef> Curves { get; set; } = [];
    public Dictionary<string, FanSettings> Fans { get; set; } = [];
    /// <summary>
    /// The graphics card fans RigControl drives; the card itself runs all others, whatever their settings say. Only your
    /// own switch adds one: not in <see cref="FanSettings"/>, so no profile, import, preset, backup or undo brings it along.
    /// </summary>
    public HashSet<string> CardControl { get; set; } = [];
    /// <summary>What that means has been explained and agreed to once.</summary>
    public bool CardControlAgreed { get; set; }
    /// <summary>A card's fans are switched and set all together.</summary>
    public bool CardTogether { get; set; }
    /// <summary>Whether RigControl drives this fan.</summary>
    public bool Drives(string id) => Fans.TryGetValue(id, out var s) && (FanChannel.OnCard(id) ? CardControl.Contains(id) : s.Enabled);
    /// <summary>These settings take the place of <paramref name="before"/>: they can hand a card's fan back, never take one over.</summary>
    public void KeepCards(AppConfig before)
    {
        CardControl.IntersectWith(before.CardControl);
        CardControlAgreed = before.CardControlAgreed;
    }
    /// <summary>Friendly names for temperature sensors.</summary>
    public Dictionary<string, string> SensorNames { get; set; } = [];
    public double IntervalSeconds { get; set; } = 1;
    /// <summary>Ask GitHub for a newer release at start and once a day.</summary>
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>The tray icon shows this value live (or the logo).</summary>
    public TrayShow TrayShows { get; set; } = TrayShow.CpuTemp;
    public LowMode LowMode { get; set; }
    /// <summary>Whether the 3D view stands still now. Only what's drawn: fans, lights and warnings never ask.</summary>
    public bool DrawsLow(bool game) => LowMode == LowMode.Always || LowMode == LowMode.Automatic && game;
    /// <summary>A notification when a mouse's, keyboard's or headset's battery falls to this percent (0 = never).</summary>
    public int LowBatteryAlert { get; set; } = 15;
    /// <summary>A notification when the CPU or GPU stays at or above this many °C (0 = never).</summary>
    public int HotAlert { get; set; } = 95;
    /// <summary>Apps that bring their own cooling and lighting profiles while they run; the first one running wins.</summary>
    public List<AppRule> AppRules { get; set; } = [];
    /// <summary>The profiles in use while any game runs (see <see cref="GameDetector"/>); null = leave that one alone.</summary>
    public string? GameCooling { get; set; }
    public string? GameLighting { get; set; }
    public string? GameMode { get; set; }
    /// <summary>Ctrl + Alt + Shift + 1…9 switch to the first nine modes, from any program.</summary>
    public bool ModeKeys { get; set; }
    /// <summary>The overview's cards in order; one that isn't named comes after them.</summary>
    public List<string> OverviewOrder { get; set; } = [];
    public List<string> OverviewHidden { get; set; } = [];
    /// <summary>The 3D PC on the overview (Your PC); null = never set up, so it's a guess. Older versions leave this out.</summary>
    public PcLayout? Pc { get; set; }
    /// <summary>Where the main window was when it last closed; null = the default size.</summary>
    public WindowPlacement? Window { get; set; }
    /// <summary>Per-device driver: device key (e.g. "nzxt-hue2/&lt;serial&gt;") -> "liquidctl". Missing = built-in.</summary>
    public Dictionary<string, string> Drivers { get; set; } = [];
    public LightingConfig Lighting { get; set; } = new();
    /// <summary>Device settings (DPI, polling rate…) per peripheral key, e.g. "razer/0084".</summary>
    public Dictionary<string, PeripheralSettings> Peripherals { get; set; } = [];

    /// <summary>
    /// Moves a HUE 2 device's fan settings between its built-in ids ("nzxt-hue2/S/fan/N") and its liquidctl ids
    /// ("liquidctl/S/fanN"), so switching drivers keeps names, curves and limits, in every cooling profile.
    /// </summary>
    public void MoveHue2Settings(string serial, bool toLiquidctl)
    {
        foreach (var fans in CoolingProfiles.Select(p => p.Fans).Prepend(Fans))
            for (int n = 1; n <= 3; n++)
            {
                string native = $"nzxt-hue2/{serial}/fan/{n}", lq = $"liquidctl/{serial}/fan{n}";
                var (from, to) = toLiquidctl ? (native, lq) : (lq, native);
                if (fans.Remove(from, out var s)) fans[to] = s;
            }
    }

    // ---- cooling profiles: named sets of curves and fan settings (Quiet, Gaming…)

    /// <summary>The cooling profile in use. Its curves and fan settings are <see cref="Curves"/> and <see cref="Fans"/>.</summary>
    public string ActiveCooling { get; set; } = "Default";
    /// <summary>The other cooling profiles, kept as they were when last in use.</summary>
    public List<CoolingProfile> CoolingProfiles { get; set; } = [];

    /// <summary>Every cooling profile's name, in alphabetical order (the one in use among them).</summary>
    public List<string> CoolingProfileNames() =>
        [.. CoolingProfiles.Select(p => p.Name).Append(ActiveCooling).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Puts the profile in use away and takes out <paramref name="name"/>.</summary>
    public void SwitchCooling(string name)
    {
        if (name == ActiveCooling || CoolingProfiles.FirstOrDefault(p => p.Name == name) is not { } next) return;
        CoolingProfiles.Remove(next);
        Use(next);
    }

    /// <summary>A new profile, a copy of the one in use, which it becomes (change it from there).</summary>
    public void AddCooling(string name)
    {
        var copy = JsonSerializer.Deserialize<CoolingProfile>(JsonSerializer.Serialize(new CoolingProfile { Name = name, Curves = Curves, Fans = Fans }, Json), Json)!;
        Use(copy);
    }

    /// <summary>Removes the profile in use and switches to another; the last one stays.</summary>
    public void DeleteCooling()
    {
        if (CoolingProfiles.Count == 0) return;
        var next = CoolingProfiles[0];
        CoolingProfiles.RemoveAt(0);
        var names = FanNames();
        (Curves, Fans, ActiveCooling) = (next.Curves, next.Fans, next.Name);
        KeepNames(names);
    }

    void Use(CoolingProfile next)
    {
        var names = FanNames();
        CoolingProfiles.Add(new CoolingProfile { Name = ActiveCooling, Curves = Curves, Fans = Fans });
        (Curves, Fans, ActiveCooling) = (next.Curves, next.Fans, next.Name);
        KeepNames(names);
    }

    // ---- modes: a cooling profile, a lighting profile and device settings, switched together

    public string ActiveMode { get; set; } = "Default";
    /// <summary>Every mode, the one in use among them (its entry is brought up to date when another takes over). Empty: just the one.</summary>
    public List<SetupMode> Modes { get; set; } = [];

    /// <summary>A new mode, a copy of the one in use, which it becomes (change it from there).</summary>
    public void AddMode(string name)
    {
        if (Modes.Count == 0) Modes.Add(new() { Name = ActiveMode });
        Leave(null, null);
        Modes.Add(new() { Name = ActiveMode = name, Cooling = ActiveCooling, Lighting = Lighting.Active });
        Peripherals = Copy(Peripherals);
    }

    /// <summary>
    /// Puts the mode in use away and brings <paramref name="name"/> in; false if there's no such mode, or it's in use.
    /// <paramref name="cooling"/> and <paramref name="lighting"/>: the profiles that belong to the one in use, when an app has changed them for now.
    /// </summary>
    public bool SwitchMode(string name, string? cooling = null, string? lighting = null)
    {
        if (name == ActiveMode || Modes.FirstOrDefault(m => m.Name == name) is not { } next) return false;
        Leave(cooling, lighting);
        Enter(next);
        return true;
    }

    /// <summary>Removes the mode in use and switches to another; its profiles stay. The last one can't go.</summary>
    public void DeleteMode()
    {
        if (Modes.Count < 2) return;
        Modes.RemoveAll(m => m.Name == ActiveMode);
        Enter(Modes[0]);
    }

    void Leave(string? cooling, string? lighting)
    {
        if (Modes.FirstOrDefault(m => m.Name == ActiveMode) is not { } was) return;
        (was.Cooling, was.Lighting, was.Devices) = (cooling ?? ActiveCooling, lighting ?? Lighting.Active, Peripherals);
    }

    void Enter(SetupMode next)
    {
        if (next.Cooling is { } c) SwitchCooling(c);
        if (next.Lighting is { } l && Lighting.Profiles.Any(p => p.Name == l)) Lighting.Active = l;
        Peripherals = Copy(next.Devices);
        ActiveMode = next.Name;
    }

    /// <summary>A setting changed for the first time is saved in this mode only: the others get what it was, or it would stay changed in them.</summary>
    public void KeepInOtherModes(IReadOnlyDictionary<string, PeripheralState> before)
    {
        foreach (var m in Modes.Where(m => m.Name != ActiveMode)) PeripheralSettings.FillMissing(m.Devices, Peripherals, before);
    }

    /// <summary>A profile got another name (or, null, is gone): modes and app rules that name it follow.</summary>
    public void ProfileRenamed(bool cooling, string old, string? name)
    {
        foreach (var m in Modes) if (cooling && m.Cooling == old) m.Cooling = name; else if (!cooling && m.Lighting == old) m.Lighting = name;
        foreach (var r in AppRules) if (cooling && r.Cooling == old) r.Cooling = name; else if (!cooling && r.Lighting == old) r.Lighting = name;
        if (cooling && GameCooling == old) GameCooling = name; else if (!cooling && GameLighting == old) GameLighting = name;
    }

    static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Json), Json)!;

    // A fan's name is the fan's, not a profile's: it stays when the profile changes.
    Dictionary<string, string> FanNames() =>
        Fans.Where(f => !string.IsNullOrWhiteSpace(f.Value.Name)).ToDictionary(f => f.Key, f => f.Value.Name!);

    void KeepNames(Dictionary<string, string> names)
    {
        foreach (var (id, s) in Fans) s.Name = null;
        foreach (var (id, name) in names)
        {
            if (!Fans.TryGetValue(id, out var s)) Fans[id] = s = new FanSettings();
            s.Name = name;
        }
    }

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Settings folder; the UI-test build points this elsewhere so it never touches real settings.</summary>
    public static string Folder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RigControl");

    /// <summary>Optional diagnostics sink (the app writes it to rigcontrol.log).</summary>
    public static Action<string>? Log { get; set; }
    public static string FilePath => Path.Combine(Folder, "config.json");

    public static AppConfig Load(string? path = null)
    {
        path ??= FilePath;
        if (!File.Exists(path)) { Log?.Invoke($"config: {path} not found, starting empty"); return new AppConfig(); }
        var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), Json) ?? new AppConfig();
        // Versions before 0.24 leave out Your PC when they save; its own file beside the settings brings it back.
        try { if (cfg.Pc is null && File.Exists(PcFile(path))) cfg.Pc = JsonSerializer.Deserialize<PcLayout>(File.ReadAllText(PcFile(path)), Json); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { Log?.Invoke($"config: {PcFile(path)} can't be read: {e.Message}"); }
        Log?.Invoke($"config: loaded {path} ({cfg.Curves.Count} curves, {cfg.Fans.Count} fans, {cfg.Drivers.Count} driver overrides)");
        return cfg;
    }

    static string PcFile(string path) => Path.ChangeExtension(path, ".pc.json");

    public void Save(string? path = null)
    {
        path ??= FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path) && !(Backups(path).FirstOrDefault() is { } last && DateTime.Now - last.Made < TimeSpan.FromHours(1)))
            Keep(path, File.ReadAllText(path));
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true); // no half-written config if we die mid-save
        try
        {
            var pc = Pc is null ? null : JsonSerializer.Serialize(Pc, Json); var beside = PcFile(path);
            if (pc is null) File.Delete(beside); else if (!File.Exists(beside) || File.ReadAllText(beside) != pc) { File.WriteAllText(tmp, pc); File.Move(tmp, beside, overwrite: true); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log?.Invoke($"config: Your PC wasn't kept beside the settings: {e.Message}"); } // it's in the settings all the same
        Log?.Invoke($"config: saved {path} ({Fans.Count} fans, {Drivers.Count} driver overrides)");
    }

    // ---- backups: the settings as they were, at most one an hour while they change, and one before anything is forgotten or replaced

    const int BackupsKept = 30;

    /// <summary>The backups beside a settings file, newest first.</summary>
    public static List<(string Path, DateTime Made)> Backups(string? path = null)
    {
        var folder = Path.Combine(Path.GetDirectoryName(path ?? FilePath)!, "backups");
        var name = Path.GetFileNameWithoutExtension(path ?? FilePath) + "-";
        if (!Directory.Exists(folder)) return [];
        return [.. Directory.GetFiles(folder, name + "*.json")
            .Select(f => (f, DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f)[name.Length..], "yyyyMMdd-HHmmss-fff", null, 0, out var made) ? made : default))
            .Where(b => b.Item2 != default).OrderByDescending(b => b.Item2)];
    }

    /// <summary>Keeps a copy of these settings as they are now.</summary>
    public void BackUp(string? path = null) => Keep(path ?? FilePath, JsonSerializer.Serialize(this, Json));

    static void Keep(string path, string json)
    {
        try
        {
            var all = Backups(path);
            if (all.Count > 0 && File.ReadAllText(all[0].Path) == json) return;
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path)!, "backups")).FullName;
            File.WriteAllText(Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(path)}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json"), json);
            foreach (var old in all.Skip(BackupsKept - 1)) File.Delete(old.Path);
        }
        catch (Exception e) { Log?.Invoke($"config: backup failed: {e.Message}"); } // never a reason not to save
    }

    public AppConfig Clone() => Copy(this);

    /// <summary>Everything as text, to compare or go back to; without the window's place, which isn't a setting.</summary>
    public string Snapshot()
    {
        var window = Window;
        Window = null;
        try { return JsonSerializer.Serialize(this, Json); }
        finally { Window = window; }
    }
    public static AppConfig FromSnapshot(string text) => JsonSerializer.Deserialize<AppConfig>(text, Json)!;
}
