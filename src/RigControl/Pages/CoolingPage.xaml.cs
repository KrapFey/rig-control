using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using RigControl.Core;
using RigControl.Scene;

namespace RigControl.Pages;

/// <summary>A curve in the row of tabs: its name, what it asks for now, and what it goes by.</summary>
public sealed class CurveTab(CurveDef def) : Observable
{
    public CurveDef Def { get; } = def;
    public string Title => Def.Name;
    string _detail = "", _output = "";
    public string Detail { get => _detail; set => Set(ref _detail, value); }
    public string Output { get => _output; set => Set(ref _output, value); }
    public void Renamed() => Raise(nameof(Title));
}

public sealed record TempOption(string Id, string Label);

/// <summary>Two-way view of one fan's settings; every change goes straight to the engine and is saved.</summary>
public sealed class FanEdit(FanVm live, List<string> curveNames) : Observable
{
    public FanVm Live { get; } = live;
    public List<string> CurveNames { get; } = curveNames;

    static readonly FanSettings Defaults = new();

    /// <summary>Read side: the saved settings or defaults; nothing is written until a value actually changes.</summary>
    FanSettings S => App.Instance!.Config.Fans.TryGetValue(Live.Id, out var s) ? s : Defaults;

    /// <summary>Write side: creates the entry on first change.</summary>
    FanSettings W
    {
        get
        {
            var fans = App.Instance!.Config.Fans;
            if (!fans.TryGetValue(Live.Id, out var s)) fans[Live.Id] = s = new FanSettings();
            return s;
        }
    }

    void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (Card && Together)
            foreach (var f in Siblings)
            {
                var name1 = Cfg.Fans.GetValueOrDefault(f.Id)?.Name;
                Cfg.Fans[f.Id] = new() { Name = name1, Curve = S.Curve, Manual = S.Manual, MinPercent = S.MinPercent, StepUp = S.StepUp, StepDown = S.StepDown, LetCardStop = S.LetCardStop };
                if (Enabled) Cfg.CardControl.Add(f.Id); else Cfg.CardControl.Remove(f.Id);
            }
        Raise(name);
        App.Instance!.ConfigChanged();
        Live.Name = string.IsNullOrWhiteSpace(S.Name) ? Live.Channel.Name : S.Name!;
    }

    public string Name { get => S.Name ?? ""; set { var v = string.IsNullOrWhiteSpace(value) ? null : value; if (v == S.Name) return; W.Name = v; Changed(); } }
    // ---- a graphics card's fan: the card runs it until you switch it over

    static AppConfig Cfg => App.Instance!.Config;
    public bool Card => Live.Channel.Card;
    public bool NotCard => !Card;
    public string? ReadOnly => Live.Channel.ReadOnly;
    public bool CanSwitch => Card && ReadOnly is null;
    IEnumerable<FanVm> Siblings => RigControl.Live.Instance.Fans.Where(f => f != Live && f.Channel.Card && f.Channel.ReadOnly is null && f.Device == Live.Device);
    public bool HasSiblings => CanSwitch && Siblings.Any();
    /// <summary>All the card's fans are switched and set as one; switching this on gives the others this one's settings.</summary>
    public bool Together { get => Cfg.CardTogether; set { if (value == Together) return; Cfg.CardTogether = value; Changed(); } }
    public string[] BelowMin => [$"Run at {Live.Channel.Min:0}%, the card's minimum", "Let the card take over, so the fan can stop"];
    public int BelowMinAt { get => S.LetCardStop ? 1 : 0; set { if (value < 0 || value == 1 == S.LetCardStop) return; W.LetCardStop = value == 1; Changed(); } }
    public string BelowMinTitle => $"When less than {Live.Channel.Min:0}% is asked for";
    public bool HasMin => CanSwitch && Live.Channel.Min > 0;

    /// <summary>Only from the user's own switch. With nothing chosen before, it follows the card's temperature, or runs at half speed.</summary>
    public void Drive(bool on)
    {
        if (!CanSwitch) return;
        if (on)
        {
            if (S is { Manual: null, Curve: null })
                if (Cfg.Curves.FirstOrDefault(c => c.Kind == CurveKind.Graph && c.Source is { } id && FanChannel.OnCard(id)) is { } own) W.Curve = own.Name; else W.Manual = Math.Max(Live.Channel.Min, 50);
            else _ = W;
            Cfg.CardControl.Add(Live.Id);
        }
        else Cfg.CardControl.Remove(Live.Id);
        App.Log($"graphics card fan {Live.Id}: {(on ? "switched to RigControl" : "back to Automatic")}{(Together ? ", with the card's others" : "")}");
        Changed(string.Empty);
    }

    public bool Enabled { get => Card ? Cfg.Drives(Live.Id) : S.Enabled; set { if (Card) return; if (value == S.Enabled) return; W.Enabled = value; Changed(); } }
    public string? Curve
    {
        get => S.Curve;
        set { if (value is null || value == S.Curve) return; W.Curve = value; Changed(); } // ComboBox briefly pushes null while re-templating
    }
    public bool ManualOn
    {
        get => S.Manual is not null;
        set { if (value == ManualOn) return; W.Manual = value ? Math.Round(Live.Duty.Target) : null; Changed(); Raise(nameof(ManualValue)); }
    }
    public double ManualValue
    {
        get => S.Manual ?? Live.Duty.Target;
        set { if (S.Manual is null || Math.Round(value) == S.Manual) return; W.Manual = Math.Round(value); Changed(); }
    }
    public double Min { get => S.MinPercent; set { if (Clean(value) == S.MinPercent) return; W.MinPercent = Clean(value); Changed(); } }
    public double Start { get => S.StartPercent; set { if (Clean(value) == S.StartPercent) return; W.StartPercent = Clean(value); Changed(); } }
    public double Stop { get => S.StopPercent; set { if (Clean(value) == S.StopPercent) return; W.StopPercent = Clean(value); Changed(); } }
    public double StepUp { get => S.StepUp; set { if (Clean(value) == S.StepUp) return; W.StepUp = Clean(value); Changed(); } }
    public double StepDown { get => S.StepDown; set { if (Clean(value) == S.StepDown) return; W.StepDown = Clean(value); Changed(); } }

    static double Clean(double v) => double.IsNaN(v) ? 0 : Math.Clamp(v, 0, 100);

    /// <summary>The tray: follow a curve, or run at a fixed speed; either takes the fan over from the hardware.</summary>
    public void Follow(string curve) { if (Card) { if (Enabled) { (W.Manual, W.Curve) = (null, curve); Changed(string.Empty); } return; } (W.Enabled, W.Manual, W.Curve) = (true, null, curve); Changed(string.Empty); }
    public void Fix(double percent) { if (Card) { if (Enabled) { W.Manual = Math.Clamp(percent, 0, 100); Changed(string.Empty); } return; } (W.Enabled, W.Manual) = (true, Math.Clamp(percent, 0, 100)); Changed(string.Empty); }

    public void Identify() => App.Instance!.Engine.Identify(Live.Id);

    /// <summary>Re-read everything after the settings were changed underneath (a swap, a drag onto a curve).</summary>
    public void Reload()
    {
        Raise(string.Empty);
        Live.Name = string.IsNullOrWhiteSpace(S.Name) ? Live.Channel.Name : S.Name!;
    }
}

/// <summary>One of a strip's buttons: the curve it makes the fan follow.</summary>
public sealed class CurveKey(FanStrip strip, string curve) : Observable
{
    public string Curve { get; } = curve;
    public string Group => "keys " + strip.Live.Id;
    public string Spoken => $"{strip.Live.Name} follows {Curve}";
    public bool On => strip.Follows == Curve;
    public void Press() { if (!On) strip.Edit.Follow(Curve); }
    public void Changed() => Raise(nameof(On));
}

/// <summary>
/// A fan in the tray. Its fader stands where the fan runs; moving it fixes the speed there, and a curve's button hands
/// the fan back to that curve.
/// </summary>
public sealed class FanStrip : Observable
{
    public FanEdit Edit { get; }
    public FanVm Live => Edit.Live;
    public List<CurveKey> Keys { get; }
    public List<string> Curves => Edit.CurveNames;
    /// <summary>More curves than fit as buttons: a list instead.</summary>
    public bool ShowKeys => Keys.Count is > 0 and <= 4;
    public bool ShowList => Keys.Count > 4;
    public HorizontalAlignment FaderSide => ShowList ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
    /// <summary>A pump's fader stops here; less can still be set, on purpose, in the fan's settings.</summary>
    const double PumpFloor = 50;
    readonly bool _pump;
    /// <summary>The slowest a fader goes: a pump's floor, or a graphics card's minimum unless the card takes over below it.</summary>
    double Least => _pump ? PumpFloor : Edit.Card && Edit.BelowMinAt == 0 ? Live.Channel.Min : 0;

    // a graphics card's fan
    public bool CanSwitch => Edit.CanSwitch;
    public bool JustRead => Edit.ReadOnly is not null;
    public bool Auto => Edit.Card && !Edit.Enabled;
    public bool Driven => Edit.Card && Edit.Enabled;
    /// <summary>Its fader and buttons work.</summary>
    public bool Open => !Auto;
    public string CardGroup => "card " + Live.Id;

    public FanStrip(FanEdit edit)
    {
        Edit = edit; Keys = [.. edit.CurveNames.Select(c => new CurveKey(this, c))];
        _pump = FanEngine.IsPump(edit.Live.Channel, App.Instance!.Config.Fans.GetValueOrDefault(edit.Live.Id));
    }

    /// <summary>The curve it follows now, if any.</summary>
    public string? Follows => Edit is { Enabled: true, ManualOn: false } ? Edit.Curve : null;
    public string? Choice { get => Follows; set { if (value is not null && value != Follows) Edit.Follow(value); } }
    public string ChoiceHint => Edit is { Enabled: true, ManualOn: true } ? "Fixed speed" : "Its own control";

    public double Fader
    {
        get => Math.Round(Edit is { Enabled: true, ManualOn: true } ? Math.Max(Edit.ManualValue, Least) : Live.Duty.Target);
        set
        {
            var v = Math.Round(Math.Max(value, Least));
            if (v != Fader) Edit.Fix(v);
            if (v != value) Raise(nameof(Fader)); // back up to where it may be
        }
    }
    /// <summary>Full strength while the speed is set by hand; fainter while a curve or the hardware moves the fader.</summary>
    public double FaderOpacity => Edit is { Enabled: true, ManualOn: true } ? 1 : Follows is null ? .4 : .75;
    public string Caption => Live.Speed + (Live.Channel.Card && Live.Count > 1 ? $", {Live.Count} fans" : Live.Speed == "Stopped" ? "" : Live.DutyKnown ? $", {Live.Duty.Target:0}%" : "");
    public string FaderName => $"{Live.Name}, speed in percent";
    public string State => Follows is { } c ? $"follows {c}" : Edit is { Enabled: true, ManualOn: true } ? "fixed speed" : Edit.Card ? "Automatic, the card decides" : "runs by its own control";
    public string Spoken => $"{Live.Name}, {Caption}, {State}. Opens its settings.";

    string _was = "";
    /// <summary>New readings, or new settings.</summary>
    public void Tick()
    {
        var now = $"{Caption}|{Fader}|{State}|{Live.Name}";
        if (now != _was) { _was = now; Show(); }
    }
    public void Show()
    {
        foreach (var p in (string[])[nameof(Caption), nameof(Fader), nameof(FaderOpacity), nameof(Choice), nameof(ChoiceHint), nameof(FaderName), nameof(Spoken), nameof(Auto), nameof(Driven), nameof(Open)]) Raise(p);
        foreach (var k in Keys) k.Changed();
    }
}

/// <summary>
/// Everything about cooling: a tab per curve with its editor, the part it cools beside it, and every fan as a strip
/// along the foot, with a fader for a fixed speed and a button per curve to follow.
/// </summary>
public sealed partial class CoolingPage : Page, IKeepsPlace
{
    public string? Place => _sensors ? "sensors" : _fan?.Live.Id ?? (_sel?.Def is { } d ? "curve:" + d.Name : null);

    List<CurveTab> _curves = [];
    List<FanStrip> _strips = [];
    List<TempOption> _temps = [];
    CurveTab? _sel;
    FanEdit? _fan;
    string? _openFan, _openCurve; // asked for when navigating here (from the overview)
    bool _openSensors;
    bool _loading;
    readonly DispatcherTimer _covered = new() { Interval = TimeSpan.FromMilliseconds(600) };

    static AppConfig Cfg => App.Instance!.Config;
    static Stage? View => App.Instance!.Stage;

    public CoolingPage()
    {
        InitializeComponent();
        var back = ((SolidColorBrush)Application.Current.Resources["Back"]).Color; var clear = back; clear.A = 0;
        Shade.Fill = new LinearGradientBrush { EndPoint = new(1, 0), GradientStops = { new() { Color = back, Offset = .82 }, new() { Color = clear, Offset = 1 } } };
        Editor.PointsChanged += pts =>
        {
            if (_sel?.Def is null) return;
            _sel.Def.Points = pts;
            App.Instance!.ConfigChanged();
            if (!RowsMatch()) BuildPointRows(); // a drag, an undo, or typed values that got sorted or kept in range
        };
        _covered.Tick += (_, _) => { _covered.Stop(); if (View is { } v) v.Band = false; }; // the tray is up: nothing to draw under it
        SizeChanged += (_, _) => LayoutPanels();
        Loaded += (_, _) =>
        {
            _temps = [.. App.Instance!.Hub.Temps.OrderBy(t => t.Device).ThenBy(t => t.Name).Select(t => new TempOption(t.Id, $"{App.Instance.SensorLabel(t)} · {t.Device}"))];
            Live.Instance.Attach();
            BuildCurves();
            ShowProfiles();
            var fan = Live.Instance.Fans.FirstOrDefault(f => f.Id == _openFan);
            Select(_curves.FirstOrDefault(c => c.Def.Name == _openCurve)
                   ?? (fan is not null ? _curves.FirstOrDefault(c => c.Def.Name == CurveOf(fan)) : null)
                   ?? _curves.FirstOrDefault());
            if (fan is not null) ShowFan(fan);
            Live.Instance.Refreshed += OnLive;
            if (View is { } v) v.Arranged += LayoutPanels;
            LayoutPanels();
            (_openSensors ? SensorsView : CurvesView).IsChecked = true;
            Motion.Enter(CurvesColumn, x: -30);
            Motion.Enter(Tray, y: 120, seconds: .55);
            _covered.Start();
        };
        Unloaded += (_, _) =>
        {
            _covered.Stop(); _calibration?.Cancel();
            if (View is { } v) v.Arranged -= LayoutPanels;
            Live.Instance.Refreshed -= OnLive; Live.Instance.Detach();
        };
    }

    /// <summary>"curve:Name" selects that curve; a fan id opens that fan's settings; "sensors" opens the Sensors view.</summary>
    /// <summary>What this page did to the PC ends before the next page arranges it (a page is unloaded only after the next has loaded).</summary>
    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e) { if (View is { } v) { v.Arranged -= LayoutPanels; v.Lit = null; } }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is not string p) return;
        if (p == "sensors") _openSensors = true;
        else if (p.StartsWith("curve:", StringComparison.Ordinal)) _openCurve = p["curve:".Length..];
        else _openFan = p;
    }

    // ---- the curves

    /// <summary>The fans worth listing: those plugged in, and any RigControl controls.</summary>
    static IEnumerable<FanVm> ListedFans() =>
        Live.Instance.Fans.Where(f => f.Present || Cfg.Drives(f.Id)).OrderBy(f => f.Channel.Card); // the graphics card's at the end, together

    /// <summary>The curve a fan follows now, if any.</summary>
    static string? CurveOf(FanVm fan) =>
        Cfg.Drives(fan.Id) && Cfg.Fans[fan.Id] is { Manual: null } s ? s.Curve : null;

    void BuildCurves()
    {
        _curves = [.. Cfg.Curves.Select(c => new CurveTab(c))];
        Tabs.ItemsSource = _curves;
        BuildStrips();
    }

    /// <summary>The tray: a strip per fan (again when the curves or their names change).</summary>
    void BuildStrips()
    {
        List<string> names = [.. Cfg.Curves.Select(c => c.Name)];
        _strips = [.. ListedFans().Select(f => new FanStrip(new FanEdit(f, names)))];
        foreach (var s in _strips) { s.Edit.PropertyChanged += StripChanged; s.Tick(); }
        Strips.ItemsSource = _strips;
        NoFans.Visibility = _strips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LayoutPanels();
        OnLive();
    }

    void StripChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        var strip = _strips.FirstOrDefault(s => s.Edit == sender); strip?.Tick();
        if (_fan is { } f && f.Live == strip?.Live) f.Reload(); // the open panel shows the same fan
    }

    void OnLive()
    {
        var engine = App.Instance!.Engine;
        // Fans came or went (a rescan, a controller plugged in): their strips too.
        if (!_strips.Select(s => s.Live).SequenceEqual(ListedFans())) { BuildStrips(); return; }
        foreach (var c in _curves)
        {
            var d = c.Def;
            c.Output = engine.CurveOutputs.TryGetValue(d.Name, out var v) ? $"{v:0}%" : "\u2013";
            c.Detail = d.Kind switch
            {
                CurveKind.Mix => $"{d.Mix} of {d.Inputs.Count} curve{(d.Inputs.Count == 1 ? "" : "s")}",
                CurveKind.Flat => "Fixed speed",
                _ => (engine.CurveInputs.TryGetValue(d.Name, out var i) ? $"{i:0}° " : "") + (App.Instance.Hub.Temps.FirstOrDefault(t => t.Id == d.Source) is { } t ? App.Instance.SensorLabel(t) : "No sensor"),
            };
        }
        foreach (var s in _strips) s.Tick();
        if (_sel?.Def?.Kind == CurveKind.Graph)
        {
            double? input = engine.CurveInputs.TryGetValue(_sel.Def.Name, out var i) ? i : null;
            double? output = engine.CurveOutputs.TryGetValue(_sel.Def.Name, out var o) ? o : null;
            Editor.SetLive(input, output);
        }
    }

    void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CurveTab c && c != _sel) Select(c);
    }
    /// <summary>The tabs are made after their list is set: the chosen one is marked as it appears.</summary>
    void Tab_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { DataContext: CurveTab c } b && c == _sel) { b.IsChecked = true; b.StartBringIntoView(); }
    }

    void Select(CurveTab? c)
    {
        _sel = c;
        if (c is not null && Tabs.ContainerFromItem(c) is ContentPresenter p && VisualTreeHelper.GetChildrenCount(p) > 0 && VisualTreeHelper.GetChild(p, 0) is RadioButton b) { b.IsChecked = true; b.StartBringIntoView(); }
        ShowEditor();
        LookAt(c);
        OnLive();
    }

    /// <summary>The camera goes to the part that the curve's temperature comes from and the curve's fans, which are lit; or to the open fan.</summary>
    void LookAt(CurveTab? c)
    {
        if (View is not { } v || ActualWidth < 1) return;
        var kind = c?.Def is { Kind: CurveKind.Graph, Source: { } id } ? CoolingPresets.KindOf(id, SensorName(id)) : SensorKind.Other;
        PcPlace? part = kind switch { SensorKind.Cpu => PcPlace.Cpu, SensorKind.Gpu => PcPlace.Gpu, SensorKind.Liquid => v.Model.Layout.Cooler == PcCooler.Air ? PcPlace.Cpu : v.Model.Layout.Radiator, _ => null };
        List<string> fans = [.. v.Model.FanIds.Where(f => f.Length > 0 && Cfg.Drives(f) && Cfg.Fans[f].Curve == c?.Title)];
        if (_fan is { } open && !_sensors) (part, fans) = (null, [open.Live.Id]);
        _lit = _sensors || fans.Count == 0 ? null : string.Join('|', fans); v.Lit = _lit;
        double right = ActualWidth - (FanCard.Visibility == Visibility.Visible ? FanPanelWidth + 14 : 26), left = Math.Min(44 + CurvesColumn.Width + 40, right - 260), foot = v.FooterHeight + TrayRow.Height.Value;
        v.Go(Shots.About(v.Model, part, fans, (float)ActualWidth, (float)ActualHeight, new((float)left, 66, (float)right, (float)(ActualHeight - foot - 14))), [], leading: false, bottom: ActualHeight - foot + 16);
    }
    string? _lit;

    // ---- the strips

    void Strip_Click(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.DataContext is FanStrip s) ShowFan(s.Live); }
    void Strip_Entered(object sender, PointerRoutedEventArgs e) { if (View is { } v && (sender as FrameworkElement)?.DataContext is FanStrip s) v.Lit = s.Live.Id; }
    void Strip_Exited(object sender, PointerRoutedEventArgs e) { if (View is { } v) v.Lit = _lit; }
    // ---- a graphics card's fans: Automatic, or RigControl

    void Auto_Checked(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.DataContext is FanStrip { Driven: true } s) _ = SwitchCard(s.Edit, false); }
    void Drive_Checked(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.DataContext is FanStrip { Auto: true } s) _ = SwitchCard(s.Edit, true); }
    void Drive_Toggled(object sender, RoutedEventArgs e) { if (sender is ToggleSwitch t && _fan is { CanSwitch: true } f && t.IsOn != f.Enabled) _ = SwitchCard(f, t.IsOn); }

    /// <summary>The first time, it says what changes and asks.</summary>
    async Task SwitchCard(FanEdit fan, bool on)
    {
        if (on && !Cfg.CardControlAgreed)
        {
            var c = fan.Live.Channel;
            var ask = new ContentDialog
            {
                XamlRoot = XamlRoot, Title = "Let RigControl run the graphics card's fan?",
                Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = $"Now the card runs its fans itself, and stops them while it's cool. RigControl would set the speed instead, between {c.Min:0} and {c.Max:0}%.\n\nThe card gets its fan back when you switch to Automatic, when RigControl closes or crashes, before the PC sleeps, when the card's temperature can't be read and when the card doesn't take a speed. From {FanEngine.CardHot:0}° on the fan runs at {FanEngine.CardFloor(FanEngine.CardHot):0}% or more, whatever its curve says." },
                PrimaryButtonText = "Let RigControl run it", CloseButtonText = "Keep Automatic", DefaultButton = ContentDialogButton.Close,
            };
            if (await ask.ShowAsync() != ContentDialogResult.Primary) { ShowCards(); return; }
            Cfg.CardControlAgreed = true;
        }
        fan.Drive(on);
        ShowCards();
    }
    /// <summary>Both the strips and the open panel show what's really set.</summary>
    void ShowCards() { foreach (var s in _strips) s.Show(); _fan?.Reload(); }

    void Key_Checked(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.DataContext is CurveKey k) k.Press(); }

    // ---- the selected fan

    void ShowFan(FanVm fan)
    {
        _calibration?.Cancel(); // its button goes with the old panel
        if (_fan is not null) _fan.PropertyChanged -= FanChanged;
        bool opens = _fan is null;
        _fan = new FanEdit(fan, [.. Cfg.Curves.Select(c => c.Name)]);
        _fan.PropertyChanged += FanChanged;
        FanHost.Content = _fan;
        LayoutPanels();
        if (opens) Motion.Enter(FanCard, x: 40, seconds: .4);
        var at = _strips.FindIndex(s => s.Live == fan); // its strip may be out of view
        if (at >= 0) DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => (Strips.ContainerFromIndex(at) as UIElement)?.StartBringIntoView());
    }

    /// <summary>The panel changed the fan: its strip shows it.</summary>
    void FanChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        foreach (var s in _strips) if (s.Live == _fan?.Live || s.Edit.Card) s.Tick(); // a card's fans can be set together
    }

    void CloseFan_Click(object sender, RoutedEventArgs e)
    {
        _calibration?.Cancel();
        if (_fan is not null) _fan.PropertyChanged -= FanChanged;
        _fan = null;
        FanHost.Content = null;
        LayoutPanels();
    }

    CancellationTokenSource? _calibration;

    /// <summary>
    /// Finds a fan's limits by trying: slower and slower until it stops, then faster until it starts again. Minimum
    /// becomes the slowest speed it kept spinning at and Start the speed that got it going, so a curve never asks it
    /// for a speed it stalls at. Each speed is held for a few seconds only (FanEngine.Hold), so walking away, a
    /// closed panel or a crash leaves the fan on its curve.
    /// </summary>
    async void Calibrate_Click(object sender, RoutedEventArgs e)
    {
        if (_fan is not { } fan || _calibration is not null) return;
        var app = App.Instance!;
        var channel = fan.Live.Channel;
        var name = fan.Live.Name;
        async Task Tell(string title, string text) =>
            await new ContentDialog { XamlRoot = XamlRoot, Title = title, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, CloseButtonText = "OK" }.ShowAsync();

        if (FanEngine.IsPump(channel, Cfg.Fans.GetValueOrDefault(channel.Id)))
        {
            await Tell("Pumps aren't calibrated", "Calibrating stops the fan to find where it stalls, and a pump must never stop.");
            return;
        }
        if (app.Engine.Paused)
        {
            await Tell("RigControl is paused", "Another fan app is running, so RigControl isn't touching the fans. Exit it first.");
            return;
        }
        var ask = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Calibrate {name}?",
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "RigControl slows this fan down until it stops, then speeds it up until it starts again. That takes about a minute, and the fan is stopped for part of it, so do it while the PC is idle.\n\nMinimum and Start are then set so the fan never stalls." },
            PrimaryButtonText = "Calibrate",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await ask.ShowAsync() != ContentDialogResult.Primary) return;

        const double TooHot = 85;
        var button = (Button)sender;
        var label = button.Content;
        var cancel = _calibration = new CancellationTokenSource();
        button.IsEnabled = false;
        double? lowest = null, start = null;
        string? problem = null;
        try
        {
            // Holds a speed for 5 s (the fan settles, the reading follows) and says whether the fan still turns.
            async Task<bool> Spins(double duty)
            {
                button.Content = $"Trying {duty:0}%…";
                for (int i = 0; i < 5; i++)
                {
                    app.Engine.Hold(channel.Id, duty, 3);
                    await Task.Delay(1000, cancel.Token);
                    if (Live.CpuSensor(app.Hub.Temps)?.Value > TooHot || Live.GpuSensor(app.Hub.Temps)?.Value > TooHot)
                        throw new InvalidOperationException($"Stopped: the CPU or graphics card passed {TooHot:0} °C. Try again while the PC is idle.");
                }
                return channel.Rpm >= 1;
            }

            if (!await Spins(100)) problem = "This fan reports no speed, so RigControl can't tell when it stops.";
            else
            {
                double stalled = -1;
                foreach (double duty in new[] { 50, 40, 30, 25, 20, 15, 10, 5, 0 })
                {
                    if (!await Spins(duty)) { stalled = duty; break; }
                    lowest = duty;
                }
                if (stalled < 0) start = 0; // it turns even at 0%: the hardware won't let it stop
                else
                    for (double duty = stalled + 5; duty <= 100 && start is null; duty += 5)
                        if (await Spins(duty)) start = duty;
                if (start is null) problem = "The fan stopped and didn't start again at any speed. Check it.";
            }
        }
        catch (OperationCanceledException) { return; }
        catch (InvalidOperationException ex) { problem = ex.Message; }
        finally
        {
            _calibration = null;
            button.Content = label;
            button.IsEnabled = true;
        }

        if (problem is not null) { await Tell($"{name} wasn't calibrated", problem); return; }
        App.Log($"calibrated {channel.Id} ({name}): spins down to {lowest}%, starts at {start}%");
        if (start == 0)
        {
            await Tell($"{name} never stops", "It keeps turning even at 0%, so there's nothing to set: its limits stay as they were.");
            return;
        }
        fan.Min = lowest ?? start!.Value;
        fan.Start = start!.Value;
        await Tell($"{name} is calibrated", $"It keeps spinning down to {fan.Min:0}% and needs {fan.Start:0}% to start. Minimum and Start are set to that.");
    }

    // Built when opened, so it lists the current names.
    void SwapMenu_Opening(object sender, object e)
    {
        var menu = (MenuFlyout)sender;
        menu.Items.Clear();
        if (_fan is not { } fan) return;
        foreach (var other in ListedFans().Where(f => f != fan.Live && !f.Channel.Card))
        {
            var item = new MenuFlyoutItem { Text = $"{other.Name}  ·  {other.Short}" };
            item.Click += (_, _) => Swap(fan, other);
            menu.Items.Add(item);
        }
    }

    /// <summary>Exchanges two fans' names, curves, settings and places (fixes mixed-up identical controllers).</summary>
    void Swap(FanEdit a, FanVm b)
    {
        var fans = Cfg.Fans;
        fans.TryGetValue(a.Live.Id, out var sa);
        fans.TryGetValue(b.Id, out var sb);
        fans.Remove(a.Live.Id);
        fans.Remove(b.Id);
        if (sb is not null) fans[a.Live.Id] = sb;
        if (sa is not null) fans[b.Id] = sa;
        if (Cfg.Pc is { } pc) { Trade(pc.Fans); Trade(pc.Airflow); }
        void Trade<T>(Dictionary<string, T> of) { bool hasA = of.Remove(a.Live.Id, out var va), hasB = of.Remove(b.Id, out var vb); if (hasB) of[a.Live.Id] = vb!; if (hasA) of[b.Id] = va!; }
        App.Instance!.ConfigChanged();
        a.Reload();
        new FanEdit(b, a.CurveNames).Reload(); // its name on its row
        OnLive();
    }

    void Rescan_Click(object sender, RoutedEventArgs e) => _ = App.Instance!.RescanFansAsync();

    // ---- cooling profiles (each its own curves and fan settings; the page is rebuilt on a change)

    bool _showingProfiles;

    void ShowProfiles()
    {
        _showingProfiles = true;
        ProfileBox.ItemsSource = Cfg.CoolingProfileNames();
        ProfileBox.SelectedItem = Cfg.ActiveCooling;
        DeleteProfileItem.IsEnabled = Cfg.CoolingProfiles.Count > 0;
        _showingProfiles = false;
    }

    void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_showingProfiles || ProfileBox.SelectedItem is not string name || name == Cfg.ActiveCooling) return;
        Cfg.SwitchCooling(name);
        App.Instance!.CoolingProfileChanged();
    }

    // ---- presets: ready-made curve shapes for each kind of sensor (CoolingPresets)

    static string? SensorName(string id) => App.Instance!.Hub.Temps.FirstOrDefault(t => t.Id == id)?.Name;

    /// <summary>A new profile: a copy of the one in use with every graph curve shaped like the preset.</summary>
    async void PresetProfile_Click(object sender, RoutedEventArgs e)
    {
        var preset = Enum.Parse<CoolingPreset>((string)((FrameworkElement)sender).Tag);
        if (!Cfg.Curves.Any(c => c.Kind == CurveKind.Graph))
        {
            await new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "No curves to shape yet",
                Content = "A preset reshapes your temperature curves and keeps which fan follows which. Make a curve first (New curve), or import your FanControl setup.",
                CloseButtonText = "OK",
            }.ShowAsync();
            return;
        }
        if (await Dialogs.AskName(XamlRoot, $"New {preset} profile", Dialogs.Unique(preset.ToString(), Cfg.CoolingProfileNames())) is not { } name) return;
        Cfg.AddCooling(Dialogs.Unique(name, Cfg.CoolingProfileNames()));
        int n = CoolingPresets.ApplyAll(Cfg.Curves, preset, SensorName);
        App.Log($"cooling profile \"{Cfg.ActiveCooling}\" made from the {preset} preset ({n} curves reshaped)");
        App.Instance!.CoolingProfileChanged();
    }

    /// <summary>This curve only, shaped like the preset for its sensor; Undo takes it all back (points, deadband, response).</summary>
    void ShapeCurve_Click(object sender, RoutedEventArgs e)
    {
        if (_sel?.Def is not { Kind: CurveKind.Graph } d) return;
        var preset = Enum.Parse<CoolingPreset>((string)((FrameworkElement)sender).Tag);
        (DeadbandBox.Value, ResponseBox.Value) = CoolingPresets.Tuning(preset); // saved through their own change handler
        Editor.SetTypedPoints(CoolingPresets.Shape(CoolingPresets.KindOf(d.Source, d.Source is null ? null : SensorName(d.Source)), preset));
    }

    async void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        if (await Dialogs.AskName(XamlRoot, "New cooling profile", Dialogs.Unique($"{Cfg.ActiveCooling} copy", Cfg.CoolingProfileNames())) is not { } name) return;
        Cfg.AddCooling(Dialogs.Unique(name, Cfg.CoolingProfileNames()));
        App.Instance!.CoolingProfileChanged();
    }

    async void RenameProfile_Click(object sender, RoutedEventArgs e)
    {
        if (await Dialogs.AskName(XamlRoot, "Rename cooling profile", Cfg.ActiveCooling) is not { } name || name == Cfg.ActiveCooling) return;
        var old = Cfg.ActiveCooling;
        Cfg.ActiveCooling = Dialogs.Unique(name, Cfg.CoolingProfileNames());
        Cfg.ProfileRenamed(cooling: true, old, Cfg.ActiveCooling);
        App.Instance!.CoolingProfileChanged();
    }

    async void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (Cfg.CoolingProfiles.Count == 0) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Delete \"{Cfg.ActiveCooling}\"?",
            Content = $"Its curves and fan settings go with it. RigControl switches to \"{Cfg.CoolingProfiles[0].Name}\".",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        Cfg.ProfileRenamed(cooling: true, Cfg.ActiveCooling, null);
        Cfg.DeleteCooling();
        App.Instance!.CoolingProfileChanged();
    }

    // ---- the parts of the page

    /// <summary>Curves (with their fans) or Sensors (every temperature, to rename).</summary>
    void View_Checked(object sender, RoutedEventArgs e) => ShowView(sender == (object)SensorsView);

    bool _sensors;
    const double FanPanelWidth = 330, StripWidth = 150;

    /// <summary>The curve on the left, the PC beside it, an open fan's settings over the PC, and the strips as wide as they can be.</summary>
    void LayoutPanels()
    {
        if (View is not { ActualHeight: > 1 } v || ActualWidth < 1) return;
        double w = ActualWidth, foot = v.FooterHeight, tray = Math.Max(v.BandHeight, 222);
        FootRow.Height = new(foot); TrayRow.Height = new(_sensors ? 0 : tray);
        bool fan = !_sensors && _fan is not null;
        CurvesColumn.Width = Math.Min(Math.Max(w * .56, 540), w - 34 - (fan ? FanPanelWidth + 20 : 34));
        Shade.Width = Math.Min(w, 44 + CurvesColumn.Width + 150); SourceBox.MaxWidth = Math.Max(200, CurvesColumn.Width - 360);
        FanCard.Width = FanPanelWidth;
        FanCard.Visibility = fan ? Visibility.Visible : Visibility.Collapsed;
        double strip = _strips.Count == 0 ? StripWidth : Math.Clamp((w - 60) / _strips.Count, StripWidth, 210);
        Strips.Width = strip * _strips.Count; // an even share each; past that they scroll
        LookAt(_sel);
    }

    void ShowView(bool sensors)
    {
        if (sensors && SensorsFrame.Content is null) SensorsFrame.Navigate(typeof(SensorsPage));
        _sensors = sensors;
        SensorsHost.Visibility = sensors ? Visibility.Visible : Visibility.Collapsed;
        CurvesColumn.Visibility = Tray.Visibility = sensors ? Visibility.Collapsed : Visibility.Visible;
        if (View is { } v) v.Uncovered = !sensors;
        LayoutPanels();
        ShowHint();
    }

    void ShowHint() => Hint.Text = _sensors ? "A new name is used on every page."
        : _sel?.Def.Kind == CurveKind.Graph ? "Drag a point. Double-click to add one, right-click to remove it." : "";

    // ---- the curve's points as numbers

    readonly List<(NumberBox temp, NumberBox percent)> _pointRows = [];
    bool _buildingRows;

    /// <summary>A row per point: temperature and fan speed, typed exactly; a point can be removed while two remain.</summary>
    void BuildPointRows()
    {
        _buildingRows = true;
        PointRows.Children.Clear();
        _pointRows.Clear();
        var points = Editor.Points;
        for (int i = 0; i < points.Count; i++)
        {
            var temp = new NumberBox { Value = points[i].Temp, Minimum = Editor.TMin, Maximum = Editor.TMax, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, Width = 112 };
            var percent = new NumberBox { Value = points[i].Percent, Minimum = 0, Maximum = 100, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, Width = 112 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(temp, $"Point {i + 1} temperature, °C");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(percent, $"Point {i + 1} fan speed, %");
            temp.ValueChanged += (_, _) => ApplyTypedPoints();
            percent.ValueChanged += (_, _) => ApplyTypedPoints();
            int index = i;
            var remove = new Button { Content = new FontIcon { Glyph = "", FontSize = 11 }, IsEnabled = points.Count > 2, Padding = new Thickness(8, 6, 8, 6) };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, $"Remove point {i + 1}");
            ToolTipService.SetToolTip(remove, "Remove this point");
            remove.Click += (_, _) => Editor.SetTypedPoints(Editor.Points.Where((_, k) => k != index));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(temp);
            row.Children.Add(new TextBlock { Text = "°C  →", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 });
            row.Children.Add(percent);
            row.Children.Add(new TextBlock { Text = "%", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 });
            row.Children.Add(remove);
            PointRows.Children.Add(row);
            _pointRows.Add((temp, percent));
        }
        _buildingRows = false;
    }

    IEnumerable<CurvePoint> TypedPoints() =>
        _pointRows.Where(r => !double.IsNaN(r.temp.Value) && !double.IsNaN(r.percent.Value)).Select(r => new CurvePoint(r.temp.Value, r.percent.Value));

    /// <summary>The rows show exactly the curve's points (then they needn't be rebuilt, and focus stays where it is).</summary>
    bool RowsMatch() => TypedPoints().SequenceEqual(Editor.Points);

    void ApplyTypedPoints()
    {
        if (_buildingRows || _sel?.Def?.Kind != CurveKind.Graph) return;
        Editor.SetTypedPoints(TypedPoints());
    }

    /// <summary>A new point in the middle of the widest gap between two points.</summary>
    void AddPoint_Click(object sender, RoutedEventArgs e)
    {
        var p = Editor.Points;
        int gap = Enumerable.Range(1, p.Count - 1).MaxBy(i => p[i].Temp - p[i - 1].Temp);
        var mid = new CurvePoint(Math.Round((p[gap].Temp + p[gap - 1].Temp) / 2), Math.Round((p[gap].Percent + p[gap - 1].Percent) / 2));
        if (p.Any(x => x.Temp == mid.Temp)) return; // the points are a degree apart everywhere: no room
        Editor.SetTypedPoints(p.Append(mid));
    }

    void ShowEditor()
    {
        _loading = true;
        var d = _sel?.Def;
        Empty.Visibility = d is null ? Visibility.Visible : Visibility.Collapsed;
        ImportButton.Visibility = File.Exists(FanControlImport.DefaultPath) ? Visibility.Visible : Visibility.Collapsed;
        bool graph = d?.Kind == CurveKind.Graph, mix = d?.Kind == CurveKind.Mix, flat = d?.Kind == CurveKind.Flat;
        CurveMenu.Visibility = d is null ? Visibility.Collapsed : Visibility.Visible;
        Editor.Visibility = SourceBox.Visibility = TuningButton.Visibility = PointsButton.Visibility = ShapeButton.Visibility = graph ? Visibility.Visible : Visibility.Collapsed;
        MixPanel.Visibility = MixBox.Visibility = mix ? Visibility.Visible : Visibility.Collapsed;
        FlatPanel.Visibility = flat ? Visibility.Visible : Visibility.Collapsed;
        if (d is null) { _loading = false; ShowHint(); return; }

        if (graph)
        {
            var opts = _temps.ToList();
            if (d.Source is not null && opts.All(o => o.Id != d.Source)) opts.Insert(0, new(d.Source, $"Missing sensor ({d.Source})"));
            SourceBox.ItemsSource = opts;
            SourceBox.SelectedItem = opts.FirstOrDefault(o => o.Id == d.Source);
            DeadbandBox.Value = d.Deadband;
            ResponseBox.Value = d.ResponseSeconds;
            FitRange(d);
            Editor.SetPoints(d.Points);
            BuildPointRows();
        }
        if (mix)
        {
            MixBox.SelectedIndex = (int)d.Mix;
            MixInputs.Items.Clear();
            foreach (var other in Cfg.Curves.Where(c => c != d))
            {
                var cb = new CheckBox { Content = other.Name, IsChecked = d.Inputs.Contains(other.Name), MinWidth = 150 };
                cb.Checked += (_, _) => { if (!d.Inputs.Contains(other.Name)) d.Inputs.Add(other.Name); App.Instance!.ConfigChanged(); };
                cb.Unchecked += (_, _) => { d.Inputs.Remove(other.Name); App.Instance!.ConfigChanged(); };
                MixInputs.Items.Add(cb);
            }
        }
        if (flat)
        {
            FlatSlider.Value = d.Percent;
            FlatText.Text = $"{d.Percent:0}%";
        }
        _loading = false;
        ShowHint();
    }

    /// <summary>What lists the curves by name does so again: the strips' buttons and the open fan's panel.</summary>
    void RefreshFanPanel()
    {
        if (_fan is { } f) ShowFan(f.Live);
    }

    async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (_sel is not { } tab) return;
        var d = tab.Def; var old = d.Name;
        if (await Dialogs.AskName(XamlRoot, "Rename curve", old) is not { } name || (name = name.Trim()).Length == 0 || name == old) return;
        name = Unique(name);
        // Keep everything that pointed at the old name pointing at the curve.
        foreach (var f in Cfg.Fans.Values.Where(f => f.Curve == old)) f.Curve = name;
        foreach (var c in Cfg.Curves) c.Inputs = [.. c.Inputs.Select(i => i == old ? name : i)];
        d.Name = name;
        tab.Renamed();
        App.Instance!.ConfigChanged();
        BuildStrips();
        RefreshFanPanel();
    }

    void SourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _sel?.Def is null || SourceBox.SelectedItem is not TempOption o) return;
        _sel.Def.Source = o.Id;
        App.Instance!.ConfigChanged();
        FitRange(_sel.Def);
        LookAt(_sel);
        BuildPointRows(); // their limits follow the range
    }

    /// <summary>
    /// A coolant curve lives between about 25 and 45 °C, a fifth of a 20–100 graph: its graph spans 20–60 instead
    /// (further when its points go further).
    /// </summary>
    void FitRange(CurveDef d)
    {
        bool liquid = CoolingPresets.KindOf(d.Source, d.Source is null ? null : SensorName(d.Source)) == SensorKind.Liquid;
        double top = Math.Max(liquid ? 60 : 100, d.Points.Count == 0 ? 0 : Math.Ceiling(d.Points.Max(p => p.Temp) / 10) * 10);
        Editor.SetRange(20, Math.Min(top, 100));
    }

    void Tuning_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || _sel?.Def is null || double.IsNaN(args.NewValue)) return;
        if (sender == DeadbandBox) _sel.Def.Deadband = args.NewValue; else _sel.Def.ResponseSeconds = args.NewValue;
        App.Instance!.ConfigChanged();
    }

    void MixBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _sel?.Def is null || MixBox.SelectedIndex < 0) return;
        _sel.Def.Mix = (MixFunction)MixBox.SelectedIndex;
        App.Instance!.ConfigChanged();
    }

    void FlatSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        FlatText.Text = $"{e.NewValue:0}%";
        if (_loading || _sel?.Def is null) return;
        _sel.Def.Percent = e.NewValue;
        App.Instance!.ConfigChanged();
    }

    void New_Click(object sender, RoutedEventArgs e)
    {
        var kind = Enum.Parse<CurveKind>((string)((FrameworkElement)sender).Tag);
        var def = new CurveDef { Name = Unique(kind == CurveKind.Graph ? "New curve" : $"New {kind.ToString().ToLower()}"), Kind = kind };
        if (kind == CurveKind.Graph)
        {
            def.Source = Live.Instance.Cpu?.Id ?? _temps.FirstOrDefault()?.Id;
            def.Points = [new(35, 30), new(60, 50), new(85, 100)];
            def.Deadband = 2;
            def.ResponseSeconds = 2;
        }
        if (kind == CurveKind.Flat) def.Percent = 50;
        Cfg.Curves.Add(def);
        App.Instance!.ConfigChanged();
        BuildCurves();
        Select(_curves.First(c => c.Def == def));
        RefreshFanPanel();
    }

    async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_sel?.Def is not { } d) return;
        var name = d.Name;
        var users = Cfg.Fans.Values.Count(f => f.Curve == name);
        var message = users == 0 ? "No fan uses it." : users == 1 ? "One fan uses it; it goes back to the hardware's own control." : $"{users} fans use it; they go back to the hardware's own control.";
        // A mix of only this curve is left with nothing to mix, and an empty mix runs its fans at 100% (fail-safe).
        var emptied = Cfg.Curves.Where(c => c.Kind == CurveKind.Mix && c.Inputs.Count > 0 && c.Inputs.All(i => i == name)).Select(c => $"\"{c.Name}\"").ToList();
        if (emptied.Count > 0)
            message += $"\n\nThe mix curve{(emptied.Count > 1 ? "s" : "")} {string.Join(", ", emptied)} use{(emptied.Count > 1 ? "" : "s")} only this one: with nothing left to mix, fans on {(emptied.Count > 1 ? "them" : "it")} run at 100%.";
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Delete \"{name}\"?",
            Content = message,
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        foreach (var f in Cfg.Fans.Values.Where(f => f.Curve == name)) f.Curve = null;
        foreach (var c in Cfg.Curves) c.Inputs.Remove(name);
        Cfg.Curves.Remove(d);
        App.Instance!.ConfigChanged();
        BuildCurves();
        Select(_curves.FirstOrDefault());
        RefreshFanPanel();
    }

    /// <summary>The starter setup: curves for this PC and a guess at which fan follows which, confirmed first.</summary>
    async void Setup_Click(object sender, RoutedEventArgs e) => await StarterSetupDialog.RunAsync(XamlRoot);

    async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (!await SettingsPage.ImportFanControl(XamlRoot)) return;
        Live.Instance.Refresh(); // imported names
        BuildCurves();
        Select(_curves.FirstOrDefault());
    }

    static string Unique(string name)
    {
        var taken = Cfg.Curves.Select(c => c.Name).ToHashSet();
        if (!taken.Contains(name)) return name;
        for (int i = 2; ; i++) if (!taken.Contains($"{name} {i}")) return $"{name} {i}";
    }
}

/// <summary>Side by side, all equally wide.</summary>
public sealed partial class EvenRow : Panel
{
    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size room)
    {
        if (double.IsInfinity(room.Width)) room.Width = 150 * Children.Count; // asked before the page has said how wide
        double each = room.Width / Math.Max(1, Children.Count);
        foreach (var c in Children) c.Measure(new(each, room.Height));
        return new(room.Width, Children.Count == 0 ? 0 : double.IsInfinity(room.Height) ? Children.Max(c => c.DesiredSize.Height) : room.Height);
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size room)
    {
        double each = room.Width / Math.Max(1, Children.Count), x = 0;
        foreach (var c in Children) { c.Arrange(new(x, 0, each, room.Height)); x += each; }
        return room;
    }
}
