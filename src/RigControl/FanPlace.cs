using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using RigControl.Core;

namespace RigControl.Controls;

/// <summary>A fan's location and which way it blows, in three lists. In the fan's panel they are saved as they are chosen; in Your PC, with the rest.</summary>
public sealed class FanPlace : StackPanel
{
    /// <summary>The layout as shown, and the fans in it whose place is a suggestion. Edit: a change to the settings behind it.</summary>
    public Func<(PcLayout Shown, HashSet<string> Suggested)> Read { get; set; } = () => (App.Instance!.Stage!.Resolve(App.Instance.Config.Pc, out var s), s);
    public Action<Action<PcLayout, PcLayout>> Edit { get; set; } = App.Instance!.EditPc;
    public string? Fan { get; set { field = value; Show(); } }

    readonly ComboBox _side = new() { Header = "Location", HorizontalAlignment = HorizontalAlignment.Stretch }, _at = new() { Header = "Position", HorizontalAlignment = HorizontalAlignment.Stretch }, _air = new() { Header = "Airflow", HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap }, _airNote = new() { TextWrapping = TextWrapping.Wrap, Text = "How the fan is mounted, for the picture and its air. RigControl can't turn a fan's direction round." };
    readonly Button _use = new() { Content = "Use this place" };
    bool _showing; PcLayout _shown = new(); List<(string Text, string? Spot)> _spots = [];
    const string Radiator = "Radiator", NotShown = "Not shown";

    public FanPlace()
    {
        Spacing = 10; var caption = (Style)Application.Current.Resources["Caption"]; _note.Style = _airNote.Style = caption;
        foreach (UIElement e in (UIElement[])[_side, _at, _note, _use, _air, _airNote]) Children.Add(e);
        _side.SelectionChanged += (_, _) => { if (!_showing && _side.SelectedItem is string side) Later(() => Go(side)); };
        _at.SelectionChanged += (_, _) => { if (!_showing && _at.SelectedIndex >= 0 && _spots[_at.SelectedIndex].Spot is { } spot) Later(() => Edit((pc, shown) => pc.SetPlace(Fan!, spot, shown))); };
        _air.SelectionChanged += (_, _) => { if (!_showing && _air.SelectedIndex >= 0) { var air = _air.SelectedIndex == 0 ? PcAir.In : PcAir.Out; Later(() => Edit((pc, shown) => pc.SetAirflow(Fan!, air, shown))); } };
        _use.Click += (_, _) => Later(() => Edit((pc, shown) => pc.Accept(shown, [Fan!])));
        Loaded += (_, _) => Show();
    }
    void Later(Action change) => DispatcherQueue.TryEnqueue(() => { if (Fan is null) return; change(); Show(); }); // not from within a list's own event

    static string SideOf(PcLayout l, string spot) => l.RadiatorSpots().Contains(spot) ? Radiator : NameOf(PcLayout.PlaceOf(spot));
    static string NameOf(PcPlace? p) => p switch { PcPlace.Rear => "Back", PcPlace.Cpu => "CPU cooler", PcPlace.Gpu => "Graphics card", { } x => x.ToString(), _ => NotShown };
    /// <summary>A spot in words: "Front, upper".</summary>
    public static string Say(PcLayout l, string spot) => PcLayout.SayAt(spot, On(l, SideOf(l, spot)).Count) is { Length: > 0 } at ? $"{SideOf(l, spot)}, {at.ToLower()}" : SideOf(l, spot);
    static List<string> On(PcLayout l, string side) => [.. l.AllSpots().Where(s => SideOf(l, s) == side)];

    void Go(string side)
    {
        if (side == NotShown) { Edit((pc, shown) => pc.SetPlace(Fan!, null, shown)); return; }
        // a radiator or a pump means a liquid cooler
        if (side is Radiator or "Pump" && _shown.Cooler == PcCooler.Air) { Edit((pc, shown) => { pc.KeepShape(shown); pc.Cooler = PcCooler.Liquid; }); _shown = Read().Shown; }
        var on = On(_shown, side); var spot = on.FirstOrDefault(s => !_shown.Fans.Any(f => f.Key != Fan && f.Value.Contains(s))) ?? on.FirstOrDefault();
        if (spot is not null) Edit((pc, shown) => pc.SetPlace(Fan!, spot, shown));
    }

    public void Show()
    {
        if (Fan is null || App.Instance?.Stage is null) return;
        (_shown, var suggested) = Read(); _showing = true;
        var mine = _shown.Fans.GetValueOrDefault(Fan) ?? [];
        if (FanChannel.OnCard(Fan))
        {
            foreach (var c in Children) c.Visibility = c == _note ? Visibility.Visible : Visibility.Collapsed;
            int groups = _shown.Fans.Keys.Count(FanChannel.OnCard), at = _shown.CardFanOf.Count(f => f == Fan);
            _note.Text = "On the graphics card." + (groups >= _shown.CardFans ? "" : $" The card reports its {_shown.CardFans} fans as {(groups == 1 ? "one" : groups)}, so this speed is for {(at == _shown.CardFans ? "all of them" : at == 1 ? "one of them" : $"{at} of them")}."
                + (_shown.CardSuggested ? " Which ones is a guess, since no card says it. Set it under Your PC." : ""));
            _showing = false; return;
        }
        _side.Visibility = Visibility.Visible;
        List<string> sides = [.. _shown.AllSpots().Select(s => SideOf(_shown, s)).Distinct().Where(s => s != "Graphics card")];
        foreach (var more in (string[])[Radiator, "Pump"]) if (!sides.Contains(more)) sides.Add(more);
        sides.Add(NotShown); _side.ItemsSource = sides;
        var side = mine.Count == 0 ? NotShown : SideOf(_shown, mine[0]); _side.SelectedItem = side;
        var on = side == NotShown ? [] : On(_shown, side);
        _spots = [.. on.Select(s => { var who = Who(s); return (PcLayout.SayAt(s, on.Count) + (who.Length > 0 ? $" ({who})" : ""), (string?)s); })];
        _at.ItemsSource = _spots.Select(s => s.Text).ToList(); _at.SelectedIndex = mine.Count == 0 ? -1 : on.IndexOf(mine[0]); _at.Visibility = on.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(_at, "Choosing a place that's taken makes the two fans change places");
        bool blows = mine.Count > 0 && side is not ("Pump" or "Graphics card"); _air.Visibility = _airNote.Visibility = blows ? Visibility.Visible : Visibility.Collapsed;
        if (blows)
        {
            _air.ItemsSource = side == "CPU cooler" ? new[] { "Towards the front", "Towards the back" } : new[] { "Intake, into the case", "Exhaust, out of the case" };
            _air.SelectedIndex = _shown.AirOf(Fan, mine[0]) == PcAir.In ? 0 : 1;
        }
        bool hint = suggested.Contains(Fan); _use.Visibility = hint && mine.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _note.Text = hint ? mine.Count > 0 ? "Suggested, not set. It can change with the fan's name until you use it." : "No place is left for it in this case." : mine.Count > 1 ? $"Also at: {string.Join("; ", mine.Skip(1).Select(s => Say(_shown, s)))}" : "";
        _note.Visibility = _note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _showing = false;
        string Who(string spot) => string.Join(", ", _shown.Fans.Where(f => f.Key != Fan && f.Value.Contains(spot)).Select(f => Live.Instance.Fans.FirstOrDefault(v => v.Id == f.Key)?.Name).OfType<string>());
    }
}
