using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RigControl.Core;
using RigControl.Scene;

namespace RigControl.Pages;

/// <summary>
/// Your PC: the case's shape, the cooler, and which fan is where. A fan is chosen in the list and put on a place by
/// clicking it on the PC, or dragged there. Two fans change places when one is put where the other is. Everything starts from a suggestion and nothing is saved before Save.
/// </summary>
public sealed partial class SetupPage : Page
{
    static App AppI => App.Instance!;
    static Stage? View => App.Instance!.Stage;

    /// <summary>What has been chosen so far: only the fans whose place was set by hand (or was saved); the rest are suggested.</summary>
    PcLayout _chosen = new();
    PcLayout _shown = new(); HashSet<string> _suggested = []; string? _wanted;
    List<FanVm> _fans = [];
    bool _showing;
    readonly DispatcherTimer _spun = new() { Interval = TimeSpan.FromSeconds(SpinSeconds) };
    const int SpinSeconds = 6;
    static readonly (string text, int fans)[] Sizes = [("120 mm", 1), ("240 mm", 2), ("360 mm", 3)];

    public SetupPage()
    {
        InitializeComponent();
        Chosen.Read = () => (_shown, _suggested); Chosen.Edit = edit => { edit(_chosen, _shown); Show(); };
        _spun.Tick += (_, _) => { _spun.Stop(); ShowFans(); };
        Loaded += (_, _) =>
        {
            Live.Instance.Attach();
            _fans = [.. Live.Instance.Fans.Where(f => !f.Channel.Card && (View?.Here(f.Id) ?? f.Present))]; // a graphics card's fans are on the card
            Start(AppI.Config.Pc is { Skipped: false } saved ? saved : null);
            CancelButton.Content = AppI.Config.Pc is null ? "Skip" : "Cancel";
            if (AppI.Config.Pc is null) ToolTipService.SetToolTip(CancelButton, "Keeps the suggestions. You can set this up later from the Overview.");
            if (View is { } v) { v.Band = false; v.Arranged += Place; }
            Show();
            Motion.Enter(Panel, x: -30);
        };
        Unloaded += (_, _) =>
        {
            _spun.Stop();
            if (View is { } v) v.Arranged -= Place;
            Live.Instance.Detach();
        };
    }

    /// <summary>What this page did to the PC ends before the next page arranges it (a page is unloaded only after the next has loaded).</summary>
    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e) { if (View is { } v) { v.Arranged -= Place; v.Trying = null; v.Lit = null; v.Band = true; } }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e) { _wanted = e.Parameter as string; _listed = _wanted is not null; }

    void Start(PcLayout? from) => _chosen = from is null ? new() { Skipped = true, RingsShowLighting = AppI.Config.Pc?.RingsShowLighting ?? false } : Copy(from);
    static PcLayout Copy(PcLayout l) => System.Text.Json.JsonSerializer.Deserialize<PcLayout>(System.Text.Json.JsonSerializer.Serialize(l))!;

    /// <summary>Works out the PC from what's chosen, and shows it everywhere on the page.</summary>
    void Show()
    {
        if (View is not { } v) return;
        _shown = v.Resolve(_chosen, out _suggested);
        _showing = true; bool liquid = _shown.Cooler == PcCooler.Liquid;
        foreach (RadioButton b in Cases.Children) b.IsChecked = (string)b.Tag == _shown.Case.ToString();
        foreach (RadioButton b in Coolers.Children) b.IsChecked = (string)b.Tag == (liquid ? "Liquid" : _shown.Stock ? "Stock" : _shown.DualTower ? "Twin" : "Air");
        CoolerNote.Text = _chosen is { Skipped: false, CoolerChosen: true, Stock: true } && !_shown.Stock ? "You chose a small cooler, but two fans are on the CPU, and those only fit on a tower. So a tower is shown."
            : _shown.CoolerChosen || _shown.Cooler == PcCooler.Liquid || _shown.DualTower ? "" : _shown.Stock ? "No fan has the CPU as its place, so a small cooler is shown. Pick one to keep it." : "Follows the fans on the CPU. Pick one to keep it.";
        CoolerNote.Visibility = CoolerNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowCard();
        CaseColor.SelectedIndex = (int)_shown.Color; Memory.SelectedIndex = _shown.Memory - 1; Card.SelectedIndex = _shown.NoCard ? 0 : _shown.ShortCard ? 1 : 2;
        GlassFront.IsChecked = _shown.GlassFront; GlassFront.Visibility = _shown.Case == PcCase.Showcase ? Visibility.Collapsed : Visibility.Visible;
        RadiatorRow.Visibility = liquid ? Visibility.Visible : Visibility.Collapsed;
        var places = PcLayout.RadiatorPlaces(_shown.Case);
        RadiatorAt.ItemsSource = places.Keys.Select(p => p.ToString()).ToList(); RadiatorAt.SelectedItem = _shown.Radiator.ToString();
        RadiatorSize.ItemsSource = Sizes.Where(s => s.fans <= places[_shown.Radiator]).Select(s => s.text).ToList(); RadiatorSize.SelectedIndex = _shown.RadiatorFans - 1;
        _showing = false;
        v.Trying = Copy(_shown); // Place runs from its Arranged
        ShowFans(); Place(); Chosen.Fan = Selected?.Id;
    }

    void Shape_Changed(object sender, object e)
    {
        if (_showing || !IsLoaded) return;
        _chosen.KeepShape(_shown);
        if (sender is RadioButton { GroupName: "Case", Tag: string c }) _chosen.Case = Enum.Parse<PcCase>(c);
        else if (sender is RadioButton { Tag: string k }) (_chosen.Cooler, _chosen.DualTower, _chosen.Stock, _chosen.CoolerChosen) = (k == "Liquid" ? PcCooler.Liquid : PcCooler.Air, k == "Twin", k == "Stock", true);
        else if (ReferenceEquals(sender, CardFans) && CardFans.SelectedItem is int n) (_chosen.CardFans, _chosen.CardFanOf) = (n, []);
        else if (ReferenceEquals(sender, RadiatorAt) && RadiatorAt.SelectedItem is string at) _chosen.Radiator = Enum.Parse<PcPlace>(at);
        else if (ReferenceEquals(sender, RadiatorSize) && RadiatorSize.SelectedIndex >= 0) _chosen.RadiatorFans = RadiatorSize.SelectedIndex + 1;
        else if (ReferenceEquals(sender, CaseColor)) _chosen.Color = (PcColor)Math.Max(0, CaseColor.SelectedIndex);
        else if (ReferenceEquals(sender, Memory)) _chosen.Memory = Memory.SelectedIndex + 1;
        else if (ReferenceEquals(sender, Card)) (_chosen.NoCard, _chosen.ShortCard) = (Card.SelectedIndex == 0, Card.SelectedIndex == 1);
        else if (ReferenceEquals(sender, GlassFront)) _chosen.GlassFront = GlassFront.IsChecked == true;
        else return;
        DispatcherQueue.TryEnqueue(Show); // not from within the box's own event
    }

    /// <summary>How many fans the graphics card has, and, where it reports fewer, which of them share a channel.</summary>
    void ShowCard()
    {
        List<FanVm> channels = [.. Live.Instance.Fans.Where(f => f.Channel.Card)]; int fans = _shown.CardFans;
        CardFansRow.Visibility = _shown.NoCard ? Visibility.Collapsed : Visibility.Visible;
        CardFans.ItemsSource = Enumerable.Range(1, 3).Where(n => n >= Math.Min(3, channels.Count)).ToList(); CardFans.SelectedItem = fans;
        CardChannels.Children.Clear(); bool shared = channels.Count > 1 && fans > channels.Count;
        for (int i = 0; shared && i < fans; i++)
        {
            int at = i; var box = new ComboBox { Header = i == 0 ? "Back" : i == fans - 1 ? "Front" : "Middle", MinWidth = 72, ItemsSource = channels.Select((_, k) => k + 1).ToList(), SelectedIndex = channels.FindIndex(c => c.Id == _shown.CardFanOf[i]) };
            AutomationProperties.SetName(box, $"{box.Header} fan of the graphics card, group");
            box.SelectionChanged += (_, _) => { if (_showing || box.SelectedIndex < 0) return; _chosen.KeepShape(_shown); _chosen.CardFans = _shown.CardFans; _chosen.CardFanOf = [.. _shown.CardFanOf]; _chosen.CardFanOf[at] = channels[box.SelectedIndex].Id; DispatcherQueue.TryEnqueue(Show); };
            CardChannels.Children.Add(box);
        }
        CardNote.Text = channels.Count == 0 || fans <= channels.Count ? "" : $"The card reports {fans} fans as {(channels.Count == 1 ? "one: they share one speed" : $"{channels.Count} groups: {string.Join(", ", channels.Select((c, i) => $"{i + 1} is {c.Name}"))}")}."
            + (_shown.CardSuggested && shared ? " Which fan is in which group is a guess, as no card says it. Fans of one group start together." : "");
        CardNote.Visibility = CardNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---- the fans

    FanVm? Selected => FanList.SelectedIndex >= 0 && FanList.SelectedIndex < _fans.Count ? _fans[FanList.SelectedIndex] : null;

    string Say(string spot) => Controls.FanPlace.Say(_shown, spot);

    void ShowFans()
    {
        int keep = FanList.SelectedIndex < 0 && _fans.Count > 0 ? Math.Max(0, _fans.FindIndex(f => f.Id == _wanted)) : FanList.SelectedIndex;
        FansHint.Text = _fans.Count == 0 ? "No fans found yet. They appear here once RigControl sees them."
            : "Choose a fan here or on the PC, then click where it is, or drag it there. If another fan is there, the two change places.";
        _showing = true;
        FanList.Items.Clear();
        foreach (var f in _fans)
        {
            var at = _shown.Fans.GetValueOrDefault(f.Id) ?? [];
            var where = at.Count == 0 ? _suggested.Contains(f.Id) ? "No place left for it" : "Not shown" : string.Join(", ", at.Select(Say)) + (_suggested.Contains(f.Id) ? ", suggested" : "");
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

    void FanList_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (_showing) return; _from = null; _listed = true; Several.IsChecked = false; Chosen.Fan = Selected?.Id; Mark(); }

    // ---- the places on the PC

    readonly List<(string spot, Button button)> _buttons = [];

    void Place()
    {
        if (View is not { ActualWidth: > 1 } v || v.Trying is null) return;
        float w = (float)v.ActualWidth, h = (float)v.ActualHeight; bool beside = w >= 1200;
        if ((ChosenFan.Parent == Side) != beside) { ((Microsoft.UI.Xaml.Controls.Panel)ChosenFan.Parent).Children.Clear(); (beside ? Side : Under).Children.Add(ChosenFan); }
        float left = 450, right = w - (beside ? 310 : 24);
        var m = v.Model; v.Go(Shots.Setup(m, w, h, 78, h - 26, right - left, ((left + right) / 2 - w / 2) / w), [], leading: false, tilt: false);
        var spots = m.Spots.Select(s => (s.Id, At: s.At + s.Normal * s.Depth * .8f)).ToList();
        if (!spots.Select(s => s.Item1).SequenceEqual(_buttons.Select(b => b.spot)))
        {
            Spots.Children.Clear(); _buttons.Clear();
            foreach (var (id, _) in spots)
            {
                var b = new Button { Width = 38, Height = 38, CornerRadius = new(19), Padding = new(0), BorderThickness = new(2), FontSize = 15 };
                b.Click += (_, _) => { if (_dragged) _dragged = false; else Put(id); }; Drags(b, id); Spots.Children.Add(b); _buttons.Add((id, b));
            }
        }
        for (int i = 0; i < spots.Count; i++) { var p = v.Project(spots[i].Item2); if (spots[i].Item1 == "pump1") p += new System.Numerics.Vector2(-30, 26); // beside the CPU fan, not under it
            Canvas.SetLeft(_buttons[i].button, p.X - 19); Canvas.SetTop(_buttons[i].button, p.Y - 19); }
        Mark();
    }

    /// <summary>Each place says who's there: the fan's number in the list, filled in for the chosen fan.</summary>
    void Mark()
    {
        var fan = Selected; if (FanList.SelectedItem is ListViewItem { IsLoaded: true } row) row.StartBringIntoView(new() { VerticalAlignmentRatio = double.NaN }); ChosenName.Text = fan is null ? "" : $"{_fans.IndexOf(fan) + 1}  {fan.Name}"; ChosenFan.Visibility = fan is null ? Visibility.Collapsed : Visibility.Visible;
        if (View is { } v && IsLoaded) v.Lit = fan is not null && _shown.Fans.GetValueOrDefault(fan.Id)?.Any(s => PcLayout.PlaceOf(s) is not PcPlace.Pump and not PcPlace.Gpu) == true ? fan.Id : null;
        var res = Application.Current.Resources;
        foreach (var (spot, b) in _buttons)
        {
            var here = _fans.Where(f => _shown.Fans.GetValueOrDefault(f.Id)?.Contains(spot) == true).ToList(); bool mine = fan is not null && here.Contains(fan);
            b.Content = here.Count == 0 ? "+" : string.Join("·", here.Take(2).Select(f => _fans.IndexOf(f) + 1)) + (here.Count > 2 ? "…" : "");
            b.Background = (Brush)res[mine ? "Ink" : "Back"]; b.Foreground = (Brush)res[mine ? "OnInk" : "Ink"]; b.BorderBrush = (Brush)res[here.Count > 0 ? "Ink" : "Muted"]; b.Opacity = here.Count > 0 ? 1 : .8; b.BorderThickness = new(_from == spot ? 4 : 2);
            b.IsEnabled = fan is not null;
            var who = here.Count == 0 ? "no fan" : string.Join(", ", here.Select(f => f.Name));
            AutomationProperties.SetName(b, $"{Say(spot)}: {who}"); ToolTipService.SetToolTip(b, $"{Say(spot)}: {who}" + (fan is null ? "" : mine ? _listed || _from == spot ? $"\nClick to take {fan.Name} off" : $"\nClick to pick {fan.Name} up" : here.Count > 0 && !_listed && _from is null ? $"\nClick to pick {here[0].Name} up" : here.Count > 0 ? $"\nClick to swap it with {fan.Name}" : _listed || _from is not null ? $"\nClick to put {fan.Name} here" : "\nChoose a fan first"));
        }
    }

    string? _from; bool _listed, _dragged; // the place a fan was picked up from on the PC; or it was chosen in the list

    void Put(string spot)
    {
        var here = _fans.FirstOrDefault(f => _shown.Fans.GetValueOrDefault(f.Id)?.Contains(spot) == true); bool armed = _listed || _from is not null;
        if (Selected is not { } fan) return;
        bool mine = _shown.Fans.GetValueOrDefault(fan.Id)?.Contains(spot) == true;
        if (here is not null && !armed) { _showing = true; FanList.SelectedIndex = _fans.IndexOf(mine ? fan : here); _showing = false; _from = spot; Chosen.Fan = Selected?.Id; Mark(); return; }
        if (!armed) return; // an empty place, and no fan picked for it
        if (mine) _chosen.LeavePlace(fan.Id, spot, _shown); else _chosen.SetPlace(fan.Id, spot, _shown, _from, also: Several.IsChecked == true);
        _from = null; _listed = Several.IsChecked == true; Show();
    }

    /// <summary>A fan can be dragged from its place to another.</summary>
    void Drags(Button b, string spot)
    {
        Windows.Foundation.Point? from = null;
        b.AddHandler(PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) => { from = e.GetCurrentPoint(Spots).Position; _dragged = false; }), true);
        b.AddHandler(PointerMovedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) =>
        {
            var p = e.GetCurrentPoint(Spots); if (from is not { } o || !p.Properties.IsLeftButtonPressed || !_fans.Any(f => _shown.Fans.GetValueOrDefault(f.Id)?.Contains(spot) == true)) return;
            double x = p.Position.X - o.X, y = p.Position.Y - o.Y; if (!_dragged && x * x + y * y < 64) return;
            _dragged = true; Canvas.SetZIndex(b, 1); b.Translation = new((float)x, (float)y, 0);
        }), true);
        b.AddHandler(PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) =>
        {
            from = null; if (!_dragged) return;
            var p = e.GetCurrentPoint(Spots).Position; b.Translation = default; Canvas.SetZIndex(b, 0); DispatcherQueue.TryEnqueue(() => _dragged = false); // after its click, if there is one
            double Off(Button o) { double x = Canvas.GetLeft(o) + 19 - p.X, y = Canvas.GetTop(o) + 19 - p.Y; return x * x + y * y; }
            var (to, near) = _buttons.MinBy(o => Off(o.button)); if (Off(near) > 45 * 45 || to == spot) return;
            var fan = _fans.First(f => _shown.Fans.GetValueOrDefault(f.Id)?.Contains(spot) == true); _chosen.SetPlace(fan.Id, to, _shown, spot);
            _showing = true; FanList.SelectedIndex = _fans.IndexOf(fan); _showing = false; _from = null; _listed = false; Show();
        }), true);
        b.PointerCaptureLost += (_, _) => { if (from is null) return; from = null; b.Translation = default; Canvas.SetZIndex(b, 0); };
    }

    // ---- done

    void Save_Click(object sender, RoutedEventArgs e)
    {
        _chosen.Accept(_shown, _suggested); // what's shown is what's saved
        (_chosen.CardFans, _chosen.CardFanOf) = (_shown.CardFans, [.. _shown.CardFanOf]);
        AppI.Config.Pc = _chosen; AppI.ConfigChanged();
        AppI.OpenPage("Overview", null);
    }

    void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (AppI.Config.Pc is null) { AppI.Config.Pc = new() { Skipped = true }; AppI.ConfigChanged(); }
        AppI.OpenPage("Overview", null);
    }

    void Reset_Click(object sender, RoutedEventArgs e) { Start(null); Show(); }
}
