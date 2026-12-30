using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using RigControl.Core;
using RigControl.Scene;
using Windows.UI;

namespace RigControl.Pages;

/// <summary>One lighting device in the current profile: what it shows, and the settings of its built-in effects.</summary>
public sealed class DeviceCard
{
    readonly IRgbTarget _target;

    public DeviceCard(IRgbTarget target, bool showTag = false)
    {
        _target = target;
        Name = showTag && target.Tag.Length > 0 ? $"{target.Name} · {target.Tag}" : target.Name;
    }

    internal IRgbTarget Target => _target;
    public string Key => _target.Key;
    public string Name { get; }
    public string Detail => $"{Label(_target.Type)} · {_target.LedCount} LED{(_target.LedCount == 1 ? "" : "s")}{LayoutNote}";
    public bool HasFans => _target.Zones.Any(z => z.Segments.Count > 1);
    /// <summary>Says so when the effect repeats on each fan or zone.</summary>
    string LayoutNote => Settings.Layout switch
    {
        EffectLayout.Fan or EffectLayout.Auto when HasFans => ", per fan",
        EffectLayout.Zone => ", per zone",
        _ => "",
    };

    static string Label(RgbDeviceType t) => t switch
    {
        RgbDeviceType.Dram => "Memory",
        RgbDeviceType.Gpu => "Graphics card",
        RgbDeviceType.LedStrip => "LED controller",
        RgbDeviceType.Mousemat => "Mousepad",
        RgbDeviceType.HeadsetStand => "Headset stand",
        _ => t.ToString(),
    };

    static LightingProfile Profile => App.Instance!.Config.Lighting.Current;
    /// <summary>Read side: what's saved, or that it follows the synced effect.</summary>
    internal DeviceLighting Settings => Profile.Devices.TryGetValue(Key, out var d) ? d : new DeviceLighting();
    /// <summary>Write side: makes the entry on the first change.</summary>
    internal DeviceLighting Edit()
    {
        if (!Profile.Devices.TryGetValue(Key, out var d)) Profile.Devices[Key] = d = new DeviceLighting();
        return d;
    }

    public bool Follows => Settings.Source == LightingSource.Sync;
    internal IEnumerable<RgbMode> BuiltIn => _target.Modes.Where(m => !m.Name.Equals("Direct", StringComparison.OrdinalIgnoreCase) && !m.Name.Equals("Off", StringComparison.OrdinalIgnoreCase));
    internal RgbMode? HardwareMode => Settings is { Source: LightingSource.Hardware, Mode: string n } ? _target.Modes.FirstOrDefault(m => m.Name == n) : null;

    internal void Show(LightingSource source, EffectKind? kind = null, RgbMode? mode = null)
    {
        var d = Edit(); d.Source = source; d.Mode = mode?.Name;
        if (source == LightingSource.Effect) { d.Effect ??= EffectEditor.Copy(Profile.Sync); if (kind is { } k) d.Effect.Become(k); } // starts from the synced one
        if (mode is not null) { d.Colors = [.. mode.Colors.Select(c => c.ToString())]; d.Speed = d.Brightness = d.Direction = null; }
    }

    /// <summary>One line: what the device shows, and whether any zone does something else.</summary>
    public string Shows
    {
        get
        {
            var s = Settings;
            var what = s.Source switch
            {
                LightingSource.Effect => EffectEditor.LabelOf(s.Effect?.Kind ?? EffectKind.Static),
                LightingSource.Hardware => $"{s.Mode}, built in",
                LightingSource.Off => "Off",
                _ => "Synced",
            };
            int custom = HasZones ? _target.Zones.Count(z => s.Zones.TryGetValue(z.Name, out var zl) && zl.Source != ZoneSource.Sync) : 0;
            return custom == 0 ? what : $"{what} + {custom} zone{(custom == 1 ? "" : "s")}";
        }
    }

    /// <summary>Its zones can be set one by one while it shows an effect of RigControl's.</summary>
    public bool HasZones => (_target.LedCount > 1 || _target.Zones.Any(z => z.Resizable)) && Settings.Source is LightingSource.Sync or LightingSource.Effect;
}

public sealed record SensorOption(string Id, string Label);

/// <summary>A strip of colours that's stretched to the size it's shown at.</summary>
sealed class Strip(int columns = 40)
{
    readonly byte[] _bytes = new byte[columns * 4], _last = new byte[columns * 4];
    public WriteableBitmap Bitmap { get; } = new(columns, 1);
    public Rgb[] Colors { get; } = new Rgb[columns];
    public Image Image() => new() { Source = Bitmap, Stretch = Stretch.Fill };
    public void Draw()
    {
        for (int i = 0; i < Colors.Length; i++) (_bytes[i * 4], _bytes[i * 4 + 1], _bytes[i * 4 + 2], _bytes[i * 4 + 3]) = (Colors[i].B, Colors[i].G, Colors[i].R, 255);
        if (_bytes.AsSpan().SequenceEqual(_last)) return;
        _bytes.CopyTo(_last, 0); _bytes.CopyTo(0, Bitmap.PixelBuffer, 0, _bytes.Length); Bitmap.Invalidate();
    }
}

/// <summary>
/// Every light, on the PC and in front of it, in the colours it has now. Clicking one, or its name in the list, picks it out
/// and opens its effects in the tray.
/// </summary>
public sealed partial class LightingPage : Page, IKeepsPlace
{
    /// <summary>In front of a device's key: only that device, inside its page under Devices.</summary>
    public const string Only = "only:";
    public string? Place => _key is null ? null : _zone is null ? _key : $"{_key}\n{_zone}";

    /// <summary>One line in the list: the synced effect (no key), a device, or a zone of one.</summary>
    sealed record Row(string? Key, string? Zone, RadioButton Button, TextBlock State, Strip Strip);

    readonly List<DeviceCard> _cards = [];
    readonly List<Row> _rows = [];
    readonly List<(Strip Strip, Action<Rgb[], double> Draw, bool Fixed)> _tiles = [];
    readonly DispatcherTimer _draw = new() { Interval = TimeSpan.FromMilliseconds(50) }, _covered = new() { Interval = TimeSpan.FromMilliseconds(600) };
    string? _key, _zone; // what's open; no key: the synced effect
    TextBlock? _reading; // of the temperature that's followed
    bool _loading, _only;

    static App AppI => App.Instance!;
    static LightingConfig Cfg => AppI.Config.Lighting;
    Stage? View => _only ? null : AppI.Stage;
    DeviceCard? Card => _cards.FirstOrDefault(c => c.Key == _key);
    RgbZone? Zone => _zone is null ? null : Card?.Target.Zones.FirstOrDefault(z => z.Name == _zone);
    static Style Res(string key) => (Style)Application.Current.Resources[key];

    /// <summary>A device's key opens that device, or one of its zones.</summary>
    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        if (e.Parameter is not string key) return;
        _only = key.StartsWith(Only, StringComparison.Ordinal);
        var at = (_only ? key[Only.Length..] : key).Split('\n'); (_key, _zone) = (at[0], at.ElementAtOrDefault(1));
        if (!_only) return;
        Foot.Visibility = Hud.Visibility = Visibility.Collapsed; FootRow.Height = new(0); ListScroll.Margin = new(0); ListScroll.Width = double.NaN; ListScroll.HorizontalAlignment = HorizontalAlignment.Stretch;
        // beside the device it's narrow: the settings go under each other
        Controls.Orientation = Orientation.Vertical; Controls.Spacing = 18; AboutColumn.Width = new(0); TrayRow.Height = GridLength.Auto; Root.RowDefinitions[0].Height = GridLength.Auto; Grid.SetColumnSpan(About, 2); Grid.SetRowSpan(About, 1); Grid.SetRowSpan(Settings, 1); Grid.SetRow(Settings, 1); Settings.Margin = new(0, 16, 0, 0); Grid.SetColumn(Settings, 0); Grid.SetColumnSpan(Settings, 2);
        Tray.Background = null; Tray.Padding = new(0, 18, 0, 0);
    }

    /// <summary>What this page did to the PC ends before the next page arranges it.</summary>
    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        if (View is { } v) { v.Arranged -= Arrange; (v.LightsOn, v.Picked) = (false, null); }
    }

    public LightingPage()
    {
        InitializeComponent();
        _draw.Tick += (_, _) => { if (Frames.Visible) Draw(); _draw.Interval = TimeSpan.FromMilliseconds(Motion.On ? 50 : 1000); };
        _covered.Tick += (_, _) => { _covered.Stop(); if (View is { } v) v.Band = false; }; // the tray is up: nothing to draw under it
        SizeChanged += (_, _) => Arrange();
        Loaded += (_, _) =>
        {
            AppI.LightingStateChanged += Rebuild; Live.Instance.Attach(); Live.Instance.Refreshed += Tick;
            if (View is { } v) { v.LightsOn = true; v.Arranged += Arrange; _covered.Start(); Motion.Enter(ListScroll, x: -30); Motion.Enter(Tray, y: 120, seconds: .55); }
            Rebuild(); _draw.Start();
        };
        Unloaded += (_, _) =>
        {
            _draw.Stop(); _covered.Stop(); AppI.LightingStateChanged -= Rebuild; Live.Instance.Refreshed -= Tick; Live.Instance.Detach();
            if (View is { } v) v.Arranged -= Arrange;
        };
    }

    /// <summary>A card per device; identical names get their tag so they can be told apart.</summary>
    public static IEnumerable<DeviceCard> Cards(IReadOnlyList<IRgbTarget> targets)
    {
        var dupes = targets.GroupBy(t => t.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        return targets.Select(t => new DeviceCard(t, dupes.Contains(t.Name)));
    }

    // ---- the list

    void Rebuild()
    {
        _loading = true;
        ProfileBox.ItemsSource = Cfg.Profiles.Select(p => p.Name).ToList();
        ProfileBox.SelectedItem = Cfg.Current.Name;
        DeleteProfileItem.IsEnabled = Cfg.Profiles.Count > 1;
        EnabledSwitch.IsOn = Cfg.Enabled;

        Notice.IsOpen = !_only && (AppI.LightingNotice is not null || (AppI.Rgb is null && AppI.Lighting.Targets.Count == 0));
        Notice.Message = AppI.LightingNotice ?? "Finding your RGB devices…";
        Notice.Severity = AppI.LightingNotice is null ? InfoBarSeverity.Informational : InfoBarSeverity.Warning;

        _cards.Clear(); _cards.AddRange(Cards(AppI.Lighting.Targets).Where(c => !_only || c.Key == _key));
        View?.Remodel();
        // The same device stays open across a rebuild (a resized header, a rescan, another profile).
        if (!_only && Card is null) _key = _zone = null;
        if (Zone is null) _zone = null;
        List.Children.Clear(); _rows.Clear();
        if (!_only) AddRow(List, null, null, "Synced effect");
        foreach (var c in _cards)
        {
            AddRow(List, c.Key, null, c.Name);
            var zones = new StackPanel { Margin = new(18, 0, 0, 0), Spacing = 2 }; List.Children.Add(zones);
            foreach (var z in c.Target.Zones) AddRow(zones, c.Key, z.Name, LightMap.ZoneName(z));
        }
        if (!_only && _cards.Count == 0) List.Children.Add(new TextBlock { Text = Notice.IsOpen ? "" : "No lights found. Rescan looks again.", Style = Res("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new(14, 8, 0, 0) });
        _loading = false;
        Open(_key, _zone);
    }

    void AddRow(StackPanel to, string? key, string? zone, string name)
    {
        var state = new TextBlock { Style = Res("Caption"), TextTrimming = TextTrimming.CharacterEllipsis };
        var strip = new Strip(); var image = strip.Image(); image.Height = zone is null ? 6 : 4; bool small = zone is not null;
        var line = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new(), new() { Width = GridLength.Auto } } };
        line.Children.Add(new TextBlock { Text = name, FontSize = small ? 13 : 15, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom }); state.VerticalAlignment = VerticalAlignment.Bottom; state.MaxWidth = 104; line.Children.Add(state);
        if (key is null) { Grid.SetColumnSpan((FrameworkElement)line.Children[0], 2); Grid.SetRow(state, 1); Grid.SetColumnSpan(state, 2); line.RowDefinitions.Add(new()); line.RowDefinitions.Add(new()); state.MaxWidth = double.PositiveInfinity; } else Grid.SetColumn(state, 1);
        var content = new StackPanel { Spacing = small ? 3 : 5, Children = { line } };
        content.Children.Add(new Border { CornerRadius = new(image.Height / 2), Height = image.Height, Child = image });
        var b = new RadioButton { Style = Res("ListRow"), GroupName = _only ? "OnlyLights" : "Lights", Padding = small ? new(12, 4, 10, 6) : new(14, 5, 10, 8), Content = content };
        b.Checked += (_, _) => { if (!_loading) Open(key, zone); };
        to.Children.Add(b); _rows.Add(new(key, zone, b, state, strip));
    }

    /// <summary>Opens a device, a zone of it, or the synced effect: its line in the list, its place on the PC and its effects.</summary>
    void Open(string? key, string? zone)
    {
        (_key, _zone) = (key, zone); _loading = true;
        foreach (var r in _rows) if (r.Key == _key && r.Zone == _zone) { r.Button.IsChecked = true; if (r.Button.FocusState == FocusState.Unfocused) r.Button.StartBringIntoView(new() { TargetRect = new(0, -40, 10, 140) }); }
        _loading = false;
        States(); Fill(); UpdateLayout(); Arrange(); // the lines start at the row, which may only just be listed
    }

    /// <summary>What each line says, and whose zones are listed.</summary>
    void States()
    {
        foreach (var r in _rows)
        {
            var card = _cards.FirstOrDefault(c => c.Key == r.Key);
            r.State.Text = card is null ? $"{EffectEditor.LabelOf(Cfg.Current.Sync.Kind)} · {Followers}"
                : r.Zone is null ? card.Shows
                : card.Settings.Zones.GetValueOrDefault(r.Zone)?.Source switch { ZoneSource.Color => "One colour", ZoneSource.Leds => "Each LED", ZoneSource.Off => "Off", _ => "" };
            AutomationProperties.SetName(r.Button, $"{(card is null ? "Synced effect" : r.Zone is null ? card.Name : $"{card.Name}, {r.Zone}")}{(r.State.Text.Length > 0 ? ", " + r.State.Text : "")}");
            if (r.Zone is not null) ((StackPanel)r.Button.Parent).Visibility = card!.Key == _key && card.HasZones ? Visibility.Visible : Visibility.Collapsed;
        }
    }
    string Followers => _cards.Count == 0 ? "no devices" : $"{_cards.Count(c => c.Follows)} of {_cards.Count} devices";

    // ---- the PC

    /// <summary>Where the open device or zone is: spots on the PC, or itself in front of it.</summary>
    List<string> Places(Stage v) => [.. v.Pieces.Where(p => p.Key == _key && (_zone is null || p.Zone == _zone)).Select(p => v.LightAt.GetValueOrDefault(p.Id) switch { LightMap.Desk => "desk:" + p.Key, var at => at ?? "" }).Where(p => p.Length > 0).Distinct()];

    void Arrange()
    {
        if (View is not { ActualHeight: > 1 } v || ActualWidth < 1) return;
        TrayRow.Height = new(Math.Max(v.BandHeight, 222)); FootRow.Height = new(v.FooterHeight);
        double w = ActualWidth, h = ActualHeight, foot = v.FooterHeight + TrayRow.Height.Value, left = 34 + ListScroll.Width + 24; Hud.Width = w;
        var places = _key is null ? null : Places(v); v.Picked = places?.ToHashSet();
        v.Go(Shots.Lights(v.Model, (float)w, (float)h, new((float)left, 62, (float)w - 30, (float)(h - foot - 10))), Lines(v, places), leading: true, tilt: false, bottom: h - foot + 16, glide: _size == (w, h));
        _size = (w, h); ShowHint();
    }
    (double, double) _size;

    /// <summary>From the open line in the list to its lights.</summary>
    Leader[] Lines(Stage v, List<string>? places)
    {
        if (places is null || _rows.FirstOrDefault(r => r.Key == _key && r.Zone == _zone) is not { Button.ActualHeight: > 0 } row) return [];
        var at = row.Button.TransformToVisual(Root).TransformPoint(new(row.Button.ActualWidth, row.Button.ActualHeight / 2));
        if (at.Y < 60 || at.Y > ActualHeight - v.FooterHeight - TrayRow.Height.Value - 6) return []; // scrolled away
        return [.. places.Take(4).Select((p, i) => v.Middle(p) is { } a ? new Leader(a, (float)at.X + 4, (float)at.X + 26, (float)at.Y, "light" + i) : default).Where(l => l.Id is { Length: > 0 })];
    }
    void List_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) { if (!e.IsIntermediate) Arrange(); }

    /// <summary>The light under the pointer: its device, and its zone if it has several.</summary>
    static bool ByZone(DeviceCard? card, LightPiece? piece, Stage? v) => card is { HasZones: true, Target.Zones.Count: > 1 } && v?.LightAt.GetValueOrDefault(piece!.Id) != LightMap.Desk; // on the desk it's one thing
    LightPiece? PieceAt(Windows.Foundation.Point p) => View is { } v && v.PartAt(p) is { } part ? v.Pieces.FirstOrDefault(x => v.LightAt.GetValueOrDefault(x.Id) == part || part == "desk:" + x.Key) : null;

    void Hud_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(Hud).Position; View?.PointerAt(p); var piece = PieceAt(p);
        ProtectedCursor = piece is null ? null : InputSystemCursor.Create(InputSystemCursorShape.Hand);
        Under.Visibility = piece is null ? Visibility.Collapsed : Visibility.Visible; if (piece is null) return;
        var card = _cards.FirstOrDefault(c => c.Key == piece.Key); UnderText.Text = ByZone(card, piece, View) ? $"{card!.Name}: {piece.Name}" : card?.Name ?? piece.Device;
        Canvas.SetLeft(Under, Math.Min(p.X + 16, ActualWidth - 260)); Canvas.SetTop(Under, p.Y + 18);
    }
    void Hud_PointerExited(object sender, PointerRoutedEventArgs e) { View?.PointerAt(null); Under.Visibility = Visibility.Collapsed; }
    void Hud_Tapped(object sender, TappedRoutedEventArgs e)
    {
        var piece = PieceAt(e.GetPosition(Hud)); var card = _cards.FirstOrDefault(c => c.Key == piece?.Key);
        Open(card?.Key, ByZone(card, piece, View) ? piece!.Zone : null);
    }

    void ShowHint() => Hint.Text = !Cfg.Enabled ? "Lighting is off: RigControl doesn't touch any light."
        : _key is not null && View is { } v && Places(v).Count == 0 ? "Its place on the PC isn't known. Set it under Where it is."
        : _cards.Count == 0 ? "" : "Click a light to choose it.";

    // ---- the tray: the effects, then the settings that the chosen one has

    /// <summary>Saved, and on its way to the lights.</summary>
    void Changed(bool again = false) { AppI.ConfigChanged(); States(); if (again) Fill(); }

    void Fill()
    {
        _loading = true; Tiles.Children.Clear(); Controls.Children.Clear(); Actions.Children.Clear(); _tiles.Clear(); _reading = null;
        var card = Card; var zone = Zone;
        if (card is null && !_only) FillSync(); else if (zone is not null) FillZone(card!, zone); else if (card is not null) FillDevice(card);
        _loading = false; Draw(all: true);
        if (Tiles.Children.OfType<RadioButton>().FirstOrDefault(t => t.IsChecked == true) is { } chosen) DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => chosen.StartBringIntoView(new() { AnimationDesired = false })); // once it has a place
    }

    void FillSync()
    {
        var s = Cfg.Current.Sync; Title.Text = "Synced effect"; Detail.Text = _cards.Count == 0 ? "For every device that has no effect of its own." : $"{Followers} follow{(_cards.Count(c => c.Follows) == 1 ? "s" : "")} it. A device can have its own instead.";
        foreach (var (kind, label, says) in EffectEditor.Effects) EffectTile(label, says, s, kind, s.Kind == kind, () => { s.Become(kind); Changed(true); });
        EffectControls(s, synced: true);
    }

    void FillDevice(DeviceCard card)
    {
        var s = card.Settings; Title.Text = card.Name; Detail.Text = card.Detail;
        Action("\uE7B3", "Identify", "Pulses this device white for 4 seconds", () => AppI.Lighting.Identify(card.Key));
        if (!_only && AppI.Peripherals.Devices.FirstOrDefault(d => LightingEngine.SameDevice(card.Target, d))?.Key is { } page) Action("\uE713", "Device settings", "What else this device can do (Devices)", () => AppI.OpenPage("Devices", page));
        if (!card.HasZones) WhereButton(card, null);

        void Pick(LightingSource source, EffectKind? kind = null, RgbMode? mode = null) { card.Show(source, kind, mode); Changed(true); Arrange(); }
        var sync = Cfg.Current.Sync; var own = s.Effect ?? sync;
        EffectTile("Synced", "The synced effect, with every other device set to it", sync, sync.Kind, s.Source == LightingSource.Sync, () => Pick(LightingSource.Sync));
        foreach (var (kind, label, says) in EffectEditor.Effects.Where(e => e.Kind != EffectKind.Off)) EffectTile(label, says + ", on this device only", own, kind, s.Source == LightingSource.Effect && own.Kind == kind, () => Pick(LightingSource.Effect, kind));
        Tile("Off", "Dark", s.Source == LightingSource.Off || s.Source == LightingSource.Effect && own.Kind == EffectKind.Off, () => Pick(LightingSource.Off), (to, _) => Array.Clear(to));
        if (card.BuiltIn.Any()) Tiles.Children.Add(new TextBlock { Text = "Built into\nthe device", Style = Res("Caption"), Margin = new(14, 3, 4, 0) });
        foreach (var m in card.BuiltIn)
        {
            var colors = m.Flags.HasFlag(ModeFlags.HasModeSpecificColor) && m.Colors.Count > 0 ? m.Colors.ToArray() : null; bool on = s.Source == LightingSource.Hardware && s.Mode == m.Name;
            Tile(m.Name, "Built in: the device runs it by itself, with the settings it offers. RigControl can't show how it looks.", on, () => Pick(LightingSource.Hardware, mode: m), colors is null ? null : (to, _) => Fade(colors, to), glyph: "\uE950", spoken: m.Name + ", built in");
        }

        if (s.Source == LightingSource.Effect) EffectControls(own, synced: false);
        else if (card.HardwareMode is { } mode) ModeControls(card, mode);
        if (card.HasZones) LayoutBox(card);
    }

    static void Fade(Rgb[] colors, Rgb[] to) { for (int i = 0; i < to.Length; i++) to[i] = EffectMath.Gradient(colors, i / (to.Length - 1.0)); }

    /// <summary>How the effect lies on the device: once across everything, or starting over per zone or per fan.</summary>
    void LayoutBox(DeviceCard card)
    {
        var layouts = new List<(string Label, EffectLayout Layout)> { (card.HasFans ? "Automatic (each fan)" : "Automatic (whole device)", EffectLayout.Auto), ("Across the whole device", EffectLayout.Device) };
        if (card.Target.Zones.Count > 1) layouts.Add(("Each zone separately", EffectLayout.Zone));
        if (card.HasFans) layouts.Add(("Each fan separately", EffectLayout.Fan));
        if (layouts.Count < 3) return;
        var box = new ComboBox { Header = "Effect runs", ItemsSource = layouts.Select(l => l.Label).ToList(), Width = 214, VerticalAlignment = VerticalAlignment.Top, SelectedIndex = Math.Max(0, layouts.FindIndex(l => l.Layout == card.Settings.Layout)) };
        ToolTipService.SetToolTip(box, "Whether a wave or gradient runs once over the whole device, or plays on each zone or fan by itself");
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) { card.Edit().Layout = layouts[box.SelectedIndex].Layout; Detail.Text = card.Detail; Changed(); } };
        Controls.Children.Add(box);
    }

    void FillZone(DeviceCard card, RgbZone zone)
    {
        var name = LightMap.ZoneName(zone); int count = (int)zone.LedsCount; Title.Text = name;
        Detail.Text = $"{card.Name} · {(zone.Segments.Count > 1 ? $"{zone.Segments.Count} fans, " : "")}{count} LED{(count == 1 ? "" : "s")}";
        WhereButton(card, zone);
        ZoneLighting? now = card.Settings.Zones.GetValueOrDefault(zone.Name); var source = now?.Source ?? ZoneSource.Sync;
        void Pick(ZoneSource to)
        {
            var d = card.Edit(); if (to == ZoneSource.Sync) d.Zones.Remove(zone.Name); else d.Zones[zone.Name] = new() { Source = to, Color = now?.Color ?? "#FFFFFF", Leds = now?.Leds ?? [] };
            Changed(true);
        }
        var s = card.Settings; var effect = s.Source == LightingSource.Effect ? s.Effect ?? Cfg.Current.Sync : Cfg.Current.Sync;
        EffectTile("Like the device", "Shows what the rest of the device shows", effect, effect.Kind, source == ZoneSource.Sync, () => Pick(ZoneSource.Sync));
        Tile("One colour", "This zone in a colour of its own", source == ZoneSource.Color, () => Pick(ZoneSource.Color), (to, _) => Array.Fill(to, Rgb.Parse(card.Settings.Zones.GetValueOrDefault(zone.Name)?.Color ?? "#FFFFFF")));
        Tile("Each LED", "A colour for every LED", source == ZoneSource.Leds, () => Pick(ZoneSource.Leds), (to, _) =>
        {
            if (card.Settings.Zones.GetValueOrDefault(zone.Name)?.Leds is { Count: > 0 } leds) for (int i = 0; i < to.Length; i++) to[i] = Rgb.Parse(leds[i * leds.Count / to.Length]);
            else for (int i = 0; i < to.Length; i++) to[i] = Rgb.Hsv(i * 8 / to.Length * 45);
        });
        Tile("Off", "This zone stays dark", source == ZoneSource.Off, () => Pick(ZoneSource.Off), (to, _) => Array.Clear(to));

        if (source == ZoneSource.Color) Labelled("Colour", Swatch(Rgb.Parse(now!.Color), "Colour", c => { now.Color = c.ToString(); Changed(); }));
        if (source == ZoneSource.Leds) Painter(now!, count);
        if (!zone.Resizable) return;
        // An addressable header: the board can't tell how long the strip or fan chain is, so you say.
        var box = new NumberBox { Header = "LEDs connected", Value = count, Minimum = zone.LedsMin, Maximum = zone.LedsMax, SmallChange = 1, LargeChange = 10, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, Width = 130, VerticalAlignment = VerticalAlignment.Top };
        ToolTipService.SetToolTip(box, $"How many LEDs are connected to this header ({zone.LedsMin}–{zone.LedsMax}). The board can't tell.");
        box.ValueChanged += (_, e) => { if (!double.IsNaN(e.NewValue) && (int)e.NewValue != count) AppI.SetZoneSize(card.Key, zone.Name, (int)Math.Clamp(e.NewValue, zone.LedsMin, zone.LedsMax)); }; // the device comes back with its new count, and the page with it
        Controls.Children.Insert(0, box);
    }

    /// <summary>One dot per LED, in three lines: pick a brush colour, then click or drag over the dots.</summary>
    void Painter(ZoneLighting zl, int count)
    {
        while (zl.Leds.Count < count) zl.Leds.Add(zl.Color);
        var brush = Rgb.Parse(zl.Color); const int Dot = 26; int columns = (count + 2) / 3;
        var tools = new StackPanel { Spacing = 6 }; tools.Children.Add(Swatch(brush, "Brush colour", c => { brush = c; zl.Color = c.ToString(); Changed(); }));
        var fill = new Button { Content = "Fill all", Style = Res("Plain"), Margin = new(-10, 0, 0, 0) }; tools.Children.Add(fill); Labelled("Brush", tools);
        var grid = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), VerticalAlignment = VerticalAlignment.Top }; var dots = new Button[count];
        for (int c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new() { Width = new(Dot) });
        for (int r = 0; r < 3; r++) grid.RowDefinitions.Add(new() { Height = new(Dot) });
        void Paint(int i) { if (zl.Leds[i] == brush.ToString()) return; zl.Leds[i] = brush.ToString(); Show(i); Changed(); }
        void Show(int i) { dots[i].Background = Solid(Rgb.Parse(zl.Leds[i])); AutomationProperties.SetName(dots[i], $"LED {i + 1}, {zl.Leds[i]}"); }
        for (int i = 0; i < count; i++)
        {
            int at = i; dots[i] = new Button { Style = (Style)Resources["Dot"], Margin = new(2) }; ToolTipService.SetToolTip(dots[i], $"LED {i + 1}"); Show(i);
            dots[i].Click += (_, _) => Paint(at); Grid.SetRow(dots[i], i / columns); Grid.SetColumn(dots[i], i % columns); grid.Children.Add(dots[i]);
        }
        void Brush(object sender, PointerRoutedEventArgs e) // the dot that was pressed keeps the pointer, so the place says which one it's over
        {
            var p = e.GetCurrentPoint(grid); int c = (int)Math.Floor(p.Position.X / Dot), r = (int)Math.Floor(p.Position.Y / Dot), i = r * columns + c;
            if (p.Properties.IsLeftButtonPressed && c >= 0 && c < columns && r is >= 0 and < 3 && i < count) Paint(i);
        }
        grid.AddHandler(PointerPressedEvent, new PointerEventHandler(Brush), true); grid.AddHandler(PointerMovedEvent, new PointerEventHandler(Brush), true);
        fill.Click += (_, _) => { for (int i = 0; i < count; i++) Paint(i); };
        Labelled("Click or drag over the LEDs", grid);
    }

    // ---- where the lights are on the PC

    void WhereButton(DeviceCard card, RgbZone? zone)
    {
        if (View is not { } v) return;
        List<LightPiece> pieces = [.. v.Pieces.Where(p => p.Key == card.Key && (zone is null || p.Zone == zone.Name) && v.LightAt.GetValueOrDefault(p.Id) != LightMap.Desk)];
        if (pieces.Count == 0) return;
        var list = new StackPanel { Spacing = 10, Width = 260 }; list.Children.Add(new TextBlock { Text = "The devices don't tell where their lights are, so say it here.", Style = Res("Caption"), TextWrapping = TextWrapping.Wrap });
        var places = LightMap.Places(v.Model.Layout);
        foreach (var p in pieces)
        {
            bool guess = v.LightGuessed.Contains(p.Id); var at = v.LightAt.GetValueOrDefault(p.Id) ?? LightMap.None;
            List<(string Label, string? At)> options = [(guess ? $"Suggested: {PlaceName(at)}" : "As suggested", null), .. places.Select(x => (PlaceName(x), (string?)x)), (PlaceName(LightMap.None), LightMap.None)];
            var box = new ComboBox { Header = p.Name, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = options.Select(o => o.Label).ToList(), SelectedIndex = guess ? 0 : Math.Max(0, options.FindIndex(o => o.At == at)) };
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedIndex < 0) return;
                var pc = AppI.Config.Pc ??= new() { Skipped = true };
                if (options[box.SelectedIndex].At is { } to) pc.Lights[p.Id] = to; else pc.Lights.Remove(p.Id);
                AppI.ConfigChanged(); v.Remodel(); Arrange();
            };
            list.Children.Add(box);
        }
        var b = Action("\uE707", "Where it is", "Which part of the PC these lights are on", null);
        b.Flyout = new Flyout { Content = new ScrollViewer { Content = list, MaxHeight = 420, Padding = new(0, 0, 12, 0) }, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedLeft };
    }

    static string PlaceName(string at) => at switch
    {
        "gpu" => "Graphics card", "pump" => "Pump", "board" => "Motherboard", "strip1" => "Strip at the top", "strip2" => "Strip at the bottom", LightMap.None => "Not shown",
        _ when at.StartsWith("ram") => $"Memory {at[3..]}",
        _ => PcLayout.PlaceOf(at) is { } p ? $"{(p == PcPlace.Cpu ? "CPU" : p.ToString())} fan {at[^1]}" : at,
    };

    // ---- building blocks

    Button Action(string glyph, string text, string tip, Action? click)
    {
        var b = new Button { Style = Res("Plain"), Padding = new(10, 4, 10, 4), Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new FontIcon { Glyph = glyph, FontSize = 14 }, new TextBlock { Text = text } } } };
        AutomationProperties.SetName(b, text); ToolTipService.SetToolTip(b, tip); if (click is not null) b.Click += (_, _) => click(); Actions.Children.Add(b); return b;
    }

    /// <summary>A tile with the effect itself, drawn by the code that lights the devices and on its clock.</summary>
    void EffectTile(string label, string says, EffectSettings of, EffectKind kind, bool on, Action pick)
    {
        var shown = on ? of : EffectEditor.Copy(of); if (!on) { shown.Become(kind); shown.Brightness = 100; }
        Tile(label, says, on, pick, (to, t) =>
        {
            if (shown.Kind == EffectKind.Temperature) { Fade(shown.Colors.Count > 1 ? [.. shown.Colors.Select(Rgb.Parse)] : [new(0, 212, 255), new(255, 40, 70)], to); return; } // its whole scale
            var sound = AppI.Lighting.CurrentAudio; EffectMath.Render(shown, t, Across, null, to, on || sound.Level > .02f ? sound : Tune(t));
        }, still: kind is EffectKind.Static or EffectKind.Off or EffectKind.Temperature && !on);
    }
    static readonly float[] Across = [.. Enumerable.Range(0, 40).Select(i => i / 39f)];

    /// <summary>Something to show an audio effect with while nothing is listened to: two beats a second.</summary>
    static AudioFrame Tune(double t)
    {
        double beat = Math.Exp(-(t * 2 % 1) * 4); var bands = new float[AudioAnalyzer.BandCount];
        for (int i = 0; i < bands.Length; i++) bands[i] = (float)Math.Clamp(.45 + .35 * Math.Sin(t * (2.1 + i * .37) + i * 1.7) + (i < 4 ? beat * .4 : 0), .05, 1);
        return new((float)(.35 + .5 * beat), bands, (float)beat, (int)(t * 2));
    }

    void Tile(string label, string says, bool on, Action pick, Action<Rgb[], double>? draw, bool still = false, string? glyph = null, string? spoken = null)
    {
        var strip = new Strip(); var b = new RadioButton { Style = (Style)Resources["Tile"], GroupName = _only ? "OnlyEffects" : "Effects", Tag = label, IsChecked = on };
        b.Content = draw is null ? new FontIcon { Glyph = glyph, FontSize = 16, Foreground = (Brush)Application.Current.Resources["Muted"] } : strip.Image();
        AutomationProperties.SetName(b, spoken ?? label); AutomationProperties.SetHelpText(b, says); ToolTipService.SetToolTip(b, says);
        b.Checked += (_, _) => { if (!_loading) pick(); };
        Tiles.Children.Add(b); if (draw is not null) _tiles.Add((strip, draw, still));
    }

    void Labelled(string label, FrameworkElement what)
    {
        what.HorizontalAlignment = HorizontalAlignment.Left; Controls.Children.Add(new StackPanel { Spacing = 6, Children = { new TextBlock { Text = label, FontSize = 14 }, what } });
    }

    static SolidColorBrush Solid(Rgb c) => new(Color.FromArgb(255, c.R, c.G, c.B));
    Button Swatch(Rgb c, string name, Action<Rgb> changed)
    {
        var b = new Button { Style = (Style)Resources["Dot"], Width = 44, Height = 32, CornerRadius = new(8), Background = Solid(c) };
        void Name() { AutomationProperties.SetName(b, $"{name}, {c}"); ToolTipService.SetToolTip(b, c.ToString()); }
        Name(); b.Click += (_, _) => EffectEditor.ShowColorPicker(b, c, to => { c = to; b.Background = Solid(c); Name(); changed(c); }); return b;
    }

    void Slide(string name, double value, Action<double> set, string? tip = null)
    {
        var s = new Slider { Header = name, Minimum = 0, Maximum = 100, Value = value, Width = 150, VerticalAlignment = VerticalAlignment.Top }; if (tip is not null) ToolTipService.SetToolTip(s, tip);
        s.ValueChanged += (_, e) => { set(e.NewValue); Changed(); }; Controls.Children.Add(s);
    }

    /// <summary>Two or more keys of which one is down.</summary>
    void Ways(string label, int now, Action<int> set, params (string Glyph, string Name)[] of)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new(-6, -2, 0, 0) };
        for (int i = 0; i < of.Length; i++)
        {
            int at = i; var b = new RadioButton { Style = Res("Seg"), GroupName = label + (_only ? "Only" : ""), Content = new FontIcon { Glyph = of[i].Glyph, FontSize = 14 }, IsChecked = i == now }; AutomationProperties.SetName(b, of[i].Name); ToolTipService.SetToolTip(b, of[i].Name);
            b.Checked += (_, _) => { if (!_loading) { set(at); Changed(); } }; row.Children.Add(b);
        }
        Labelled(label, row);
    }
    const string ToLeft = "\uE72B", ToRight = "\uE72A", Up = "\uE74A", Down = "\uE74B";

    /// <summary>The settings of an effect of RigControl's: only those that this one uses.</summary>
    void EffectControls(EffectSettings s, bool synced)
    {
        bool heat = s.Kind == EffectKind.Temperature; if (s.Kind == EffectKind.Off) return;
        if (s.IsAudio || heat || s.Kind is EffectKind.Static or EffectKind.Breathing)
            Colors(heat ? "Colours, cold to hot" : s.Kind switch
            {
                EffectKind.Static => "Colours (several make a gradient)", EffectKind.AudioPulse => "Colours (a beat, the next)", EffectKind.AudioLevel => s.Colors.Count > 1 ? "Colours, quiet to loud" : "Colours (one: green to red)",
                EffectKind.AudioSpectrum => s.Colors.Count > 1 ? "Colours, bass to treble" : "Colours (one: a rainbow)", _ => "Colours",
            }, s);
        if (heat)
        {
            s.Sensor ??= Live.Instance.Cpu?.Id;
            var sensors = AppI.Hub.Temps.OrderBy(t => t.Device).ThenBy(t => t.Name).Select(t => new SensorOption(t.Id, $"{AppI.SensorLabel(t)} · {t.Device}")).ToList();
            var box = new ComboBox { Header = "Follows", ItemsSource = sensors, DisplayMemberPath = "Label", SelectedItem = sensors.FirstOrDefault(o => o.Id == s.Sensor), Width = 230 };
            box.SelectionChanged += (_, _) => { if (box.SelectedItem is SensorOption o) { s.Sensor = o.Id; Changed(); Tick(); } };
            _reading = new() { Style = Res("Caption"), Tag = s }; Controls.Children.Add(new StackPanel { Spacing = 4, Children = { box, _reading } });
            void Limit(string name, double value, Action<double> set)
            {
                var n = new NumberBox { Header = name, Value = value, Minimum = 0, Maximum = 120, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, Width = 104, VerticalAlignment = VerticalAlignment.Top };
                n.ValueChanged += (_, e) => { if (!double.IsNaN(e.NewValue)) { set(e.NewValue); Changed(); } }; Controls.Children.Add(n);
            }
            Limit("Cold at °C", s.ColdTemp, v => s.ColdTemp = v); Limit("Hot at °C", s.HotTemp, v => s.HotTemp = v); Tick();
        }
        if (s.Kind is EffectKind.Rainbow or EffectKind.ColorCycle or EffectKind.Breathing) Slide("Speed", s.Speed, v => s.Speed = v);
        Slide("Brightness", s.Brightness, v => s.Brightness = v);
        if (s.Kind == EffectKind.Rainbow) Ways("Direction", s.Reverse ? 0 : 1, i => s.Reverse = i == 0, (ToLeft, "To the left"), (ToRight, "To the right"));
        if (s.IsAudio) Sound(s);
    }

    void Colors(string label, EffectSettings s)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        for (int i = 0; i < s.Colors.Count; i++)
        {
            int at = i; var b = Swatch(Rgb.Parse(s.Colors[i]), $"Colour {i + 1}", c => { s.Colors[at] = c.ToString(); Changed(); }); row.Children.Add(b);
            if (s.Colors.Count < 2) continue;
            var menu = new MenuFlyout(); var drop = new MenuFlyoutItem { Text = "Remove this colour" }; drop.Click += (_, _) => { s.Colors.RemoveAt(at); Changed(true); }; menu.Items.Add(drop); b.ContextFlyout = menu; // right click, or the menu key
        }
        if (s.Colors.Count < 6)
        {
            var add = new Button { Style = Res("Plain"), Width = 32, Height = 32, Padding = new(0), HorizontalContentAlignment = HorizontalAlignment.Center, Content = new FontIcon { Glyph = "\uE710", FontSize = 12 } }; AutomationProperties.SetName(add, "Add a colour"); ToolTipService.SetToolTip(add, "Add a colour. Right-click one to remove it.");
            add.Click += (_, _) => { s.Colors.Add(Rgb.Hsv(Random.Shared.Next(360)).ToString()); Changed(true); }; row.Children.Add(add);
        }
        Labelled(label, row);
    }

    sealed record Listener(string? Id, string Label);

    /// <summary>What an audio effect listens to.</summary>
    void Sound(EffectSettings s)
    {
        Slide("Sensitivity", s.Sensitivity, v => s.Sensitivity = v);
        var from = new ComboBox { Header = "Listens to", ItemsSource = (string[])["What the PC plays", "A microphone"], SelectedIndex = s.AudioInput ? 1 : 0, Width = 180 };
        from.SelectionChanged += (_, _) => { s.AudioInput = from.SelectedIndex == 1; s.AudioDevice = null; Changed(true); }; // the other kind's device doesn't apply
        List<Listener> of = [new(null, s.AudioInput ? "Windows default microphone" : "Windows default output"), .. AudioListener.Devices(s.AudioInput).Select(d => new Listener(d.id, d.name))];
        var device = new ComboBox { Header = "Device", ItemsSource = of.Select(d => d.Label).ToList(), SelectedIndex = Math.Max(0, of.FindIndex(d => d.Id == s.AudioDevice)), Width = 230 };
        device.SelectionChanged += (_, _) => { if (device.SelectedIndex >= 0) { s.AudioDevice = of[device.SelectedIndex].Id; Changed(); } };
        Controls.Children.Add(new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { from, device } },
                new TextBlock { Style = Res("Caption"), Text = "Only loudness and pitch are measured; nothing is recorded, saved or sent." + (s.AudioInput ? "\nWindows shows its microphone icon while this is on." : "") },
            },
        });
    }

    /// <summary>A built-in effect: what the device offers for it. Ranges vary (and some run backwards); the sliders are always 0 to 100.</summary>
    void ModeControls(DeviceCard card, RgbMode m)
    {
        var s = card.Settings; bool Has(ModeFlags f) => m.Flags.HasFlag(f);
        static double Percent(uint v, uint min, uint max) => min == max ? 100 : Math.Clamp((v - (double)min) / ((double)max - min) * 100, 0, 100);
        static uint Value(double p, uint min, uint max) => (uint)Math.Round(min + ((double)max - min) * p / 100);
        if (Has(ModeFlags.HasModeSpecificColor)) Labelled("Colour", Swatch(s.Colors.Count > 0 ? Rgb.Parse(s.Colors[0]) : m.Colors.Count > 0 ? m.Colors[0] : new(255, 255, 255), "Colour", c => { card.Edit().Colors = [c.ToString()]; Changed(); }));
        if (Has(ModeFlags.HasSpeed)) Slide("Speed", Percent(s.Speed ?? m.Speed, m.SpeedMin, m.SpeedMax), v => card.Edit().Speed = Value(v, m.SpeedMin, m.SpeedMax));
        if (Has(ModeFlags.HasBrightness)) Slide("Brightness", Percent(s.Brightness ?? m.Brightness, m.BrightnessMin, m.BrightnessMax), v => card.Edit().Brightness = Value(v, m.BrightnessMin, m.BrightnessMax));
        List<(uint Value, string Glyph, string Name)> ways = [.. Has(ModeFlags.HasDirectionLR) ? [(0u, ToLeft, "To the left"), (1u, ToRight, "To the right")] : (List<(uint, string, string)>)[],
            .. Has(ModeFlags.HasDirectionUD) ? [(2u, Up, "Up"), (3u, Down, "Down")] : (List<(uint, string, string)>)[], .. Has(ModeFlags.HasDirectionHV) ? [(4u, "\uE76F", "Horizontal"), (5u, "\uE784", "Vertical")] : (List<(uint, string, string)>)[]];
        if (ways.Count > 0) Ways("Direction", ways.FindIndex(x => x.Value == (s.Direction ?? m.Direction)), i => card.Edit().Direction = ways[i].Value, [.. ways.Select(x => (x.Glyph, x.Name))]);
    }

    // ---- what moves

    /// <summary>Twenty times a second while the window is seen: the strips in the list and the effects' tiles.</summary>
    void Draw(bool all = false)
    {
        double t = AppI.Lighting.Now; var frames = AppI.Lighting.Frames; bool calm = !Motion.On && !all;
        foreach (var r in _rows)
        {
            var to = r.Strip.Colors; if (r.Zone is not null && r.Button.Parent is StackPanel { Visibility: Visibility.Collapsed }) continue;
            if (r.Key is null) { if (!calm) EffectMath.Render(Cfg.Current.Sync, t, Across, AppI.Lighting.CurrentTemperature, to, AppI.Lighting.CurrentAudio); }
            else if (Cfg.Enabled && frames.GetValueOrDefault(r.Key) is { Length: > 0 } leds)
            {
                var z = r.Zone is null ? null : _cards.First(c => c.Key == r.Key).Target.Zones.First(z => z.Name == r.Zone); int from = Math.Clamp(z?.StartLed ?? 0, 0, leds.Length), n = Math.Clamp(z is null ? leds.Length : (int)z.LedsCount, 0, leds.Length - from);
                if (!calm) LightMap.Along(leds.AsSpan(from, n), to, false);
            }
            else Array.Clear(to);
            r.Strip.Draw();
        }
        foreach (var (strip, draw, still) in _tiles) if (all || !calm && !still) { draw(strip.Colors, t); strip.Draw(); }
    }

    /// <summary>Once a second: the temperature that an effect follows.</summary>
    void Tick()
    {
        if (_reading is not { Tag: EffectSettings s } text) return;
        text.Text = AppI.Hub.Temps.FirstOrDefault(t => t.Id == s.Sensor) is not { } sensor ? "Pick a sensor" : sensor.Value is { } now ? $"Now {now:0} °C" : "No reading now";
    }

    // ---- the footer

    /// <summary>Looks for devices again; the button stays busy until detection has settled.</summary>
    async void Rescan_Click(object sender, RoutedEventArgs e)
    {
        RescanButton.IsEnabled = false;
        RescanText.Text = "Scanning…";
        await App.Instance!.RescanLightingAsync(); // the cards rebuild as devices are found
        RescanButton.IsEnabled = true;
        RescanText.Text = "Rescan";
    }

    /// <summary>Pairs a Hue bridge, or forgets it. Nothing is asked on the network until a button is chosen.</summary>
    async void Hue_Click(object sender, RoutedEventArgs e)
    {
        string? paired = HueBridge.Paired(App.OpenRgbFolder);
        var address = new TextBox { Header = "Address of the bridge", PlaceholderText = "192.168.1.20", Text = paired ?? "" };
        var find = new Button { Content = "Find it" };
        ToolTipService.SetToolTip(find, "Asks Philips (discovery.meethue.com) which bridge is on your network");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = paired is null ? "1. Find the bridge, or type its address.\n2. Press the round button on the bridge.\n3. Choose Pair within 30 seconds." : $"Paired with the bridge at {paired}. Its colour lamps are among the devices." };
        find.Click += async (_, _) =>
        {
            find.IsEnabled = false;
            if (await HueBridge.FindAsync() is { } found) address.Text = found;
            else status.Text = "Philips knows of no bridge on this network. The Hue app shows its address, under Settings, My Hue System.";
            find.IsEnabled = true;
        };
        System.Text.Json.Nodes.JsonObject? bridge = null;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Philips Hue", Content = new StackPanel { Spacing = 12, Children = { address, find, status } },
            PrimaryButtonText = "Pair", SecondaryButtonText = paired is null ? "" : "Forget this bridge", CloseButtonText = "Close", DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var wait = args.GetDeferral();
            (bridge, var problem) = await HueBridge.PairAsync(address.Text.Trim());
            if (problem is not null) { status.Text = problem; args.Cancel = true; }
            wait.Complete();
        };
        var choice = await dialog.ShowAsync();
        if (choice == ContentDialogResult.None) return;
        RescanButton.IsEnabled = false;
        RescanText.Text = "Scanning…";
        await AppI.RescanLightingAsync(() => HueBridge.Save(App.OpenRgbFolder, choice == ContentDialogResult.Primary ? bridge : null));
        RescanButton.IsEnabled = true;
        RescanText.Text = "Rescan";
    }

    void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ProfileBox.SelectedItem is not string name || name == Cfg.Active) return;
        Cfg.Active = name;
        AppI.ConfigChanged();
        Rebuild();
    }

    void EnabledSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Cfg.Enabled = EnabledSwitch.IsOn;
        AppI.ConfigChanged();
        ShowHint();
    }

    async void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        var name = await AskName("New profile", Unique($"{Cfg.Current.Name} copy"));
        if (name is null) return;
        var copy = System.Text.Json.JsonSerializer.Deserialize<LightingProfile>(System.Text.Json.JsonSerializer.Serialize(Cfg.Current))!;
        copy.Name = Unique(name);
        Cfg.Profiles.Add(copy);
        Cfg.Active = copy.Name;
        AppI.ConfigChanged();
        Rebuild();
    }

    async void RenameProfile_Click(object sender, RoutedEventArgs e)
    {
        var name = await AskName("Rename profile", Cfg.Current.Name);
        if (name is null || name == Cfg.Current.Name) return;
        var (profile, old) = (Cfg.Current, Cfg.Current.Name);
        Cfg.Active = profile.Name = Unique(name);
        AppI.Config.ProfileRenamed(cooling: false, old, profile.Name);
        AppI.ConfigChanged();
        Rebuild();
    }

    async void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (Cfg.Profiles.Count < 2) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Delete \"{Cfg.Current.Name}\"?",
            Content = "Its synced effect and device settings go with it.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        AppI.Config.ProfileRenamed(cooling: false, Cfg.Current.Name, null);
        Cfg.Profiles.Remove(Cfg.Current);
        Cfg.Active = Cfg.Profiles[0].Name;
        AppI.ConfigChanged();
        Rebuild();
    }

    Task<string?> AskName(string title, string initial) => Dialogs.AskName(XamlRoot, title, initial);

    static string Unique(string name) => Dialogs.Unique(name, Cfg.Profiles.Select(p => p.Name));
}
