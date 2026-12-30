using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RigControl.Core;
using RigControl.Scene;

namespace RigControl.Pages;

/// <summary>
/// Your PC: the case's shape, the cooler, and which fan is where. A fan is chosen in the list and put on a place by
/// clicking it on the PC. Everything starts from a guess and nothing is saved before Save.
/// </summary>
public sealed partial class SetupPage : Page
{
    static App AppI => App.Instance!;
    static Stage? View => App.Instance!.Stage;

    /// <summary>What has been chosen so far: only the fans whose place was set by hand (or was saved); the rest are guessed.</summary>
    PcLayout _chosen = new();
    PcLayout _shown = new(); HashSet<string> _guessed = [];
    List<FanVm> _fans = [];
    bool _showing;
    readonly DispatcherTimer _spun = new() { Interval = TimeSpan.FromSeconds(SpinSeconds) };
    const int SpinSeconds = 6;
    static readonly (string text, int fans)[] Sizes = [("120 mm", 1), ("240 mm", 2), ("360 mm", 3)];

    public SetupPage()
    {
        InitializeComponent();
        _spun.Tick += (_, _) => { _spun.Stop(); ShowFans(); };
        Loaded += (_, _) =>
        {
            Live.Instance.Attach();
            _fans = [.. Live.Instance.Fans.Where(f => f.Present)];
            Start(AppI.Config.Pc is { Skipped: false } saved ? saved : null);
            CancelButton.Content = AppI.Config.Pc is null ? "Skip" : "Cancel";
            if (AppI.Config.Pc is null) ToolTipService.SetToolTip(CancelButton, "Keeps the guesses. You can set this up later from the Overview.");
            if (View is { } v) { v.Band = false; v.Arranged += Place; }
            Show();
            Motion.Enter(Panel, x: -30);
        };
        Unloaded += (_, _) =>
        {
            _spun.Stop();
            if (View is { } v) { v.Arranged -= Place; v.Trying = null; v.Lit = null; v.Band = true; }
            Live.Instance.Detach();
        };
    }

    void Start(PcLayout? from)
    {
        var first = PcLayout.Resolve(from, Stage.PresentFans(), Live.LiquidSensor(AppI.Hub.Temps)?.Device, out _);
        _chosen = new() { Case = first.Case, Cooler = first.Cooler, Radiator = first.Radiator, RadiatorFans = first.RadiatorFans, RingsShowLighting = AppI.Config.Pc?.RingsShowLighting ?? false };
        if (from is not null) foreach (var (id, at) in from.Fans) _chosen.Fans[id] = [.. at];
    }

    /// <summary>Works out the PC from what's chosen, and shows it everywhere on the page.</summary>
    void Show()
    {
        _shown = PcLayout.Resolve(_chosen, Stage.PresentFans(), Live.LiquidSensor(AppI.Hub.Temps)?.Device, out _guessed);
        _showing = true;
        foreach (RadioButton b in Cases.Children) b.IsChecked = (string)b.Tag == _shown.Case.ToString();
        foreach (RadioButton b in Coolers.Children) b.IsChecked = (string)b.Tag == _shown.Cooler.ToString();
        RadiatorRow.Visibility = _shown.Cooler == PcCooler.Liquid ? Visibility.Visible : Visibility.Collapsed;
        var places = PcLayout.RadiatorPlaces(_shown.Case);
        RadiatorAt.ItemsSource = places.Keys.Select(p => p.ToString()).ToList(); RadiatorAt.SelectedItem = _shown.Radiator.ToString();
        RadiatorSize.ItemsSource = Sizes.Where(s => s.fans <= places[_shown.Radiator]).Select(s => s.text).ToList(); RadiatorSize.SelectedIndex = _shown.RadiatorFans - 1;
        _showing = false;
        if (View is { } v) v.Trying = Copy(_shown); // Place runs from its Arranged
        ShowFans(); Place();
    }
    static PcLayout Copy(PcLayout l) => new() { Case = l.Case, Cooler = l.Cooler, Radiator = l.Radiator, RadiatorFans = l.RadiatorFans, RingsShowLighting = l.RingsShowLighting, Fans = l.Fans.ToDictionary(f => f.Key, f => f.Value.ToList()) };

    void Shape_Changed(object sender, object e)
    {
        if (_showing || !IsLoaded) return;
        if (sender is RadioButton { GroupName: "Case", Tag: string c }) _chosen.Case = Enum.Parse<PcCase>(c);
        else if (sender is RadioButton { Tag: string k }) _chosen.Cooler = Enum.Parse<PcCooler>(k);
        else if (ReferenceEquals(sender, RadiatorAt) && RadiatorAt.SelectedItem is string at) _chosen.Radiator = Enum.Parse<PcPlace>(at);
        else if (ReferenceEquals(sender, RadiatorSize) && RadiatorSize.SelectedIndex >= 0) _chosen.RadiatorFans = RadiatorSize.SelectedIndex + 1;
        else return;
        DispatcherQueue.TryEnqueue(Show); // not from within the box's own event
    }

    // ---- the fans

    FanVm? Selected => FanList.SelectedIndex >= 0 && FanList.SelectedIndex < _fans.Count ? _fans[FanList.SelectedIndex] : null;

    static string Say(string spot)
    {
        var p = PcLayout.PlaceOf(spot);
        return p switch { PcPlace.Cpu => "CPU cooler", PcPlace.Pump => "Pump", PcPlace.Gpu => "Graphics card", _ => $"{p} {spot[^1]}" };
    }

    void ShowFans()
    {
        int keep = FanList.SelectedIndex < 0 && _fans.Count > 0 ? 0 : FanList.SelectedIndex;
        FansHint.Text = _fans.Count == 0 ? "No fans found yet. They appear here once RigControl sees them."
            : "Choose a fan, then click its places on the PC. One channel can drive several fans.";
        _showing = true;
        FanList.Items.Clear();
        foreach (var f in _fans)
        {
            var at = _shown.Fans.GetValueOrDefault(f.Id) ?? [];
            var where = (at.Count == 0 ? "Not on the PC" : string.Join(", ", at.Select(Say))) + (_guessed.Contains(f.Id) ? ", a guess" : "");
            var g = new Grid { ColumnSpacing = 10, Padding = new(0, 6, 0, 6) };
            g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            g.Children.Add(new StackPanel { Children = { new TextBlock { Text = $"{_fans.IndexOf(f) + 1}  {f.Name}", TextTrimming = TextTrimming.CharacterEllipsis }, new TextBlock { Text = where, Style = (Style)Application.Current.Resources["Caption"], TextWrapping = TextWrapping.Wrap } } });
            // Faster only, and never a pump: it's found by its name. The engine puts the fan back on its own when the time is up.
            bool pump = FanEngine.IsPump(f.Channel, AppI.Config.Fans.GetValueOrDefault(f.Id)) || at.Contains("pump1");
            if (!pump)
            {
                var spin = new Button { Content = _spun.IsEnabled && _spinning == f.Id ? "Spinning up" : "Spin up", VerticalAlignment = VerticalAlignment.Center, IsEnabled = !_spun.IsEnabled && !AppI.Engine.Paused && AppI.Engine.Running };
                AutomationProperties.SetName(spin, $"Spin up {f.Name}"); ToolTipService.SetToolTip(spin, $"Runs this fan at full speed for {SpinSeconds} seconds, so you can see or hear which it is. Then it goes back to what it was doing.");
                spin.Click += (_, _) => { FanList.SelectedIndex = _fans.IndexOf(f); _spinning = f.Id; AppI.Engine.Hold(f.Id, 100, SpinSeconds); App.Log($"your PC: {f.Id} spun up for {SpinSeconds} s"); _spun.Start(); ShowFans(); };
                Grid.SetColumn(spin, 1); g.Children.Add(spin);
            }
            var item = new ListViewItem { Content = g, HorizontalContentAlignment = HorizontalAlignment.Stretch }; AutomationProperties.SetName(item, $"{f.Name}: {where}");
            FanList.Items.Add(item);
        }
        FanList.SelectedIndex = keep;
        _showing = false;
        Mark();
    }
    string? _spinning;

    void FanList_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_showing) Mark(); }

    // ---- the places on the PC

    readonly List<(string spot, Button button)> _buttons = [];

    void Place()
    {
        if (View is not { ActualWidth: > 1 } v || v.Trying is null) return;
        var m = v.Model; v.Go(Shots.Setup(m), [], leading: false, tilt: false);
        var spots = m.Spots.Select(s => (s.Id, At: s.At + s.Normal * s.Depth * .8f)).Append(("gpu1", new System.Numerics.Vector3(-70, 72, 45))).ToList();
        if (!spots.Select(s => s.Item1).SequenceEqual(_buttons.Select(b => b.spot)))
        {
            Spots.Children.Clear(); _buttons.Clear();
            foreach (var (id, _) in spots)
            {
                var b = new Button { Width = 38, Height = 38, CornerRadius = new(19), Padding = new(0), BorderThickness = new(2), FontSize = 15 };
                b.Click += (_, _) => Put(id); Spots.Children.Add(b); _buttons.Add((id, b));
            }
        }
        for (int i = 0; i < spots.Count; i++) { var p = v.Project(spots[i].Item2); if (spots[i].Item1 == "pump1") p += new System.Numerics.Vector2(-30, 26); // beside the CPU fan, not under it
            Canvas.SetLeft(_buttons[i].button, p.X - 19); Canvas.SetTop(_buttons[i].button, p.Y - 19); }
        Mark();
    }

    /// <summary>Each place says who's there: the fan's number in the list, filled in for the chosen fan.</summary>
    void Mark()
    {
        var fan = Selected; if (View is { } v && IsLoaded) v.Lit = fan is not null && _shown.Fans.GetValueOrDefault(fan.Id)?.Any(s => PcLayout.PlaceOf(s) is not PcPlace.Pump and not PcPlace.Gpu) == true ? fan.Id : null;
        var res = Application.Current.Resources;
        foreach (var (spot, b) in _buttons)
        {
            var here = _fans.Where(f => _shown.Fans.GetValueOrDefault(f.Id)?.Contains(spot) == true).ToList(); bool mine = fan is not null && here.Contains(fan);
            b.Content = here.Count == 0 ? "+" : string.Join("·", here.Take(2).Select(f => _fans.IndexOf(f) + 1)) + (here.Count > 2 ? "…" : "");
            b.Background = (Brush)res[mine ? "Ink" : "Back"]; b.Foreground = (Brush)res[mine ? "OnInk" : "Ink"]; b.BorderBrush = (Brush)res[here.Count > 0 ? "Ink" : "Muted"]; b.Opacity = here.Count > 0 ? 1 : .8;
            b.IsEnabled = fan is not null;
            var who = here.Count == 0 ? "no fan" : string.Join(", ", here.Select(f => f.Name));
            AutomationProperties.SetName(b, $"{Say(spot)}: {who}"); ToolTipService.SetToolTip(b, $"{Say(spot)}: {who}" + (fan is null ? "" : mine ? $"\nClick to take {fan.Name} off" : $"\nClick to put {fan.Name} here"));
        }
    }

    void Put(string spot)
    {
        if (Selected is not { } fan) return;
        _chosen.Fans[fan.Id] = [.. _shown.Fans.GetValueOrDefault(fan.Id) ?? []];
        // the first click moves a guess; from then on clicks add and take away
        if (_guessed.Contains(fan.Id) && !_chosen.Fans[fan.Id].Contains(spot)) _chosen.Fans[fan.Id].Clear();
        _chosen.Toggle(fan.Id, spot);
        Show();
    }

    // ---- done

    void Save_Click(object sender, RoutedEventArgs e)
    {
        var pc = Copy(_shown);
        foreach (var (id, at) in _chosen.Fans) pc.Fans.TryAdd(id, at); // fans that aren't plugged in now keep their place
        AppI.Config.Pc = pc; AppI.ConfigChanged();
        AppI.OpenPage("Overview", null);
    }

    void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (AppI.Config.Pc is null) { AppI.Config.Pc = new() { Skipped = true }; AppI.ConfigChanged(); }
        AppI.OpenPage("Overview", null);
    }

    void Reset_Click(object sender, RoutedEventArgs e) { Start(null); Show(); }
}
