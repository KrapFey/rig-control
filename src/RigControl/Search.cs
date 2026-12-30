using RigControl.Core;
using RigControl.Pages;

namespace RigControl;

/// <summary>Something the search box can open: what it is, where it is, and what <see cref="MainWindow.Open"/> needs to get there.</summary>
public sealed record Found(string Title, string Where, string Page, string? Parameter = null, string Words = "")
{
    public override string ToString() => Title; // what screen readers announce
}

static class Search
{
    /// <summary>The cards on the Settings page by their titles (the page scrolls to them), with other words for them.</summary>
    internal static readonly (string Title, string Words)[] Settings =
    [
        ("Start with Windows", "autostart boot logon startup"), ("Tray icon shows", "taskbar temperature notification area"), ("Low mode", "game gaming performance gpu fps animation 3d still"), ("Dark while Windows is locked", "lights off lock"),
        ("Low battery", "notification alert warning"), ("CPU or graphics card hot", "temperature notification alert warning"), ("Switch profiles while a game or program runs", "app rules games automatic mode"),
        ("Update interval", "polling seconds refresh"), ("Fan controller drivers", "liquidctl nzxt"), ("Import from FanControl", "migrate"), ("Settings backups", "restore undo history export"),
        ("Updates", "version new release"), ("Settings folder", "log config files"),
    ];

    static IEnumerable<Found> All()
    {
        var app = App.Instance!;
        foreach (var page in new[] { "Overview", "Cooling", "Lighting", "Devices", "Settings" }) yield return new(page, "Page", page);
        yield return new("Modes", "Overview", "Overview", null, "profile gaming quiet switch shortcut hotkey keys");
        yield return new("Your PC", "Overview · the 3D PC", "Setup", null, "case fans places radiator cooler setup 3d");
        yield return new("Cooling profiles", "Cooling", "Cooling", null, "silent balanced performance preset");
        yield return new("Temperature sensors", "Cooling", "Cooling", "sensors", "rename");
        foreach (var c in app.Config.Curves) yield return new(c.Name, "Cooling · curve", "Cooling", "curve:" + c.Name);
        foreach (var f in Live.Instance.Fans) yield return new(f.Name, $"Cooling · fan · {f.Channel.Device}", "Cooling", f.Id, "speed rpm");
        foreach (var t in app.Hub.Temps) yield return new(app.SensorLabel(t), $"Cooling · sensor · {t.Device}", "Cooling", "sensors", "temperature " + t.Name);
        yield return new("Synced effect", "Lighting", "Lighting", null, "rgb colour color rainbow breathing static audio temperature");
        yield return new("Lighting profiles", "Lighting", "Lighting", null, "rgb");
        yield return new("Philips Hue", "Lighting", "Lighting", null, "bridge lamps");
        var states = app.Peripherals.States;
        foreach (var d in app.Peripherals.Devices)
        {
            yield return new(d.Name, $"Devices · {d.Kind}", "Devices", d.Key);
            foreach (var (label, tab) in new PeripheralCard(d, states.GetValueOrDefault(d.Key)).Findable()) yield return new(label, $"Devices · {d.Name}", "Devices", $"{d.Key}|{tab}");
        }
        foreach (var l in LightingPage.Cards(app.Lighting.Targets)) yield return new(l.Name, "Lighting · device", "Lighting", l.Key, "rgb leds colour color");
        foreach (var (title, words) in Settings) yield return new(title, "Settings", "Settings", title, words);
    }

    /// <summary>Everything that has all the words typed, those with them in the title first.</summary>
    public static List<Found> Find(string typed)
    {
        var words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        bool Has(string text) => words.All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase));
        return [.. All().Where(f => Has($"{f.Title} {f.Where} {f.Words}"))
            .OrderByDescending(f => f.Title.StartsWith(typed.Trim(), StringComparison.CurrentCultureIgnoreCase)).ThenByDescending(f => Has(f.Title)).Take(12)];
    }
}
