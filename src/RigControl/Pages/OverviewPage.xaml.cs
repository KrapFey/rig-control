using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RigControl.Controls;
using RigControl.Core;

namespace RigControl.Pages;

/// <summary>
/// Everything at a glance: alerts, the main temperatures and airflow with their last 3 minutes, cooling curve by
/// curve, lighting, and device batteries. Each part opens its own page.
/// </summary>
public sealed partial class OverviewPage : Page
{
    readonly Live _live = Live.Instance;
    readonly List<(CurveDef def, TextBlock detail, TextBlock value, ScaleTransform bar)> _curveRows = [];
    readonly List<(string key, TextBlock battery, FontIcon glyph)> _deviceRows = [];
    HashSet<string> _stalled = [];
    bool _loading;

    static App AppI => App.Instance!;

    public OverviewPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        _live.Attach();
        var fans = _live.Fans.Where(f => f.Present).ToList();
        FanTiles.ItemsSource = fans;
        _hasFans = fans.Count > 0;
        LayoutStats();
        ModeButton.Content = $"Mode: {AppI.Config.ActiveMode}";
        BuildCurveRows();
        BuildNotices();
        AppI.UpdateFound += BuildNotices;
        AppI.NotesChanged += BuildNotices;
        AppI.LightingStateChanged += OnRefreshed;
        _live.Refreshed += OnRefreshed;
        OnRefreshed();
        LayoutCards(); // once they're filled: it goes by their height
    }

    void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _live.Refreshed -= OnRefreshed;
        AppI.UpdateFound -= BuildNotices;
        AppI.NotesChanged -= BuildNotices;
        AppI.LightingStateChanged -= OnRefreshed;
        _live.Detach();
    }

    /// <summary>One tile per reading this PC has: the liquid tile only with an AIO or loop that reports its coolant.</summary>
    void LayoutStats()
    {
        var tiles = new List<FrameworkElement> { CpuTile, GpuTile };
        if (Live.LiquidSensor(AppI.Hub.Temps) is not null) tiles.Add(LiquidTile); else LiquidTile.Visibility = Visibility.Collapsed;
        tiles.Add(AirTile);
        Stats.ColumnDefinitions.Clear();
        for (int i = 0; i < tiles.Count; i++)
        {
            Stats.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(tiles[i], i);
        }
    }

    // ---- which cards, in what order (AppConfig.OverviewOrder and OverviewHidden)

    bool _hasFans;
    int _columns;

    (string id, string name, FrameworkElement card)[] AllCards() =>
        [("readings", "Temperatures and airflow", StatsCard), ("cooling", "Cooling", CoolingCard), ("lighting", "Lighting", LightingCard), ("fans", "Fans", FansCard), ("devices", "Devices", DevicesCard)];

    /// <summary>In the order chosen; a card that isn't in it (new in an update) comes after them.</summary>
    List<(string id, string name, FrameworkElement card)> OrderedCards()
    {
        var order = AppI.Config.OverviewOrder;
        return [.. AllCards().OrderBy(c => order.IndexOf(c.id) is >= 0 and var i ? i : int.MaxValue)];
    }

    void Cards_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if ((ActualWidth >= 1500 ? 3 : 2) != _columns) LayoutCards();
    }

    /// <summary>The cards from left to right, then down: each in the shortest column so far, of two (three in a wide window). The readings always go across the top.</summary>
    void LayoutCards()
    {
        _columns = ActualWidth >= 1500 ? 3 : 2;
        var hidden = AppI.Config.OverviewHidden;
        var shown = OrderedCards().Where(c => !hidden.Contains(c.id) && (c.card != FansCard || _hasFans)).ToList();
        StatsCard.Visibility = shown.Any(c => c.card == StatsCard) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var column in Columns.Children.OfType<StackPanel>()) column.Children.Clear();
        Unplaced.Children.Clear();
        Columns.Children.Clear();
        Columns.ColumnDefinitions.Clear();
        shown.RemoveAll(c => c.card == StatsCard);
        for (int i = 0; i < Math.Min(_columns, shown.Count); i++)
        {
            Columns.ColumnDefinitions.Add(new ColumnDefinition());
            var column = new StackPanel { Spacing = 14 };
            Grid.SetColumn(column, i);
            Columns.Children.Add(column);
        }
        foreach (var c in shown)
        {
            Columns.Children.OfType<StackPanel>().MinBy(p => p.Children.Sum(x => x.ActualSize.Y))!.Children.Add(c.card);
            Columns.UpdateLayout();
        }
    }

    // Buttons rather than dragging: Windows' own drag and drop doesn't start in a program run as administrator.
    void Customise_Opening(object sender, object e) => ShowCardChoices();

    void ShowCardChoices()
    {
        var cfg = AppI.Config;
        CardChoices.Children.Clear();
        CardChoices.Children.Add(new TextBlock { Text = "Cards on this page", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var cards = OrderedCards();
        foreach (var (id, name, card) in cards)
        {
            var row = new Grid { ColumnSpacing = 4 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var show = new CheckBox { Content = name, IsChecked = !cfg.OverviewHidden.Contains(id) };
            show.Click += (_, _) =>
            {
                cfg.OverviewHidden.Remove(id);
                if (show.IsChecked != true) cfg.OverviewHidden.Add(id);
                AppI.ConfigChanged();
                LayoutCards();
            };
            row.Children.Add(show);
            if (card != StatsCard) // always across the top
                foreach (var (by, glyph, what) in new[] { (-1, "\uE70E", "up"), (1, "\uE70D", "down") })
                {
                    int to = cards.FindIndex(c => c.id == id) + by;
                    var move = new Button { Content = new FontIcon { Glyph = glyph, FontSize = 11 }, Padding = new Thickness(8, 6, 8, 6), IsEnabled = to >= 0 && to < cards.Count && cards[to].card != StatsCard };
                    AutomationProperties.SetName(move, $"Move {name} {what}");
                    Grid.SetColumn(move, by < 0 ? 1 : 2);
                    move.Click += (_, _) =>
                    {
                        var ids = cards.Select(c => c.id).ToList();
                        ids.Remove(id);
                        ids.Insert(to, id);
                        cfg.OverviewOrder = ids;
                        AppI.ConfigChanged();
                        LayoutCards();
                        ShowCardChoices();
                    };
                    row.Children.Add(move);
                }
            CardChoices.Children.Add(row);
        }
    }

    // ---- modes

    void Modes_Opening(object sender, object e)
    {
        var menu = (MenuFlyout)sender;
        var cfg = AppI.Config;
        menu.Items.Clear();
        void Add(string text, string glyph, Action run)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        for (int i = 0; i < cfg.Modes.Count; i++)
        {
            var name = cfg.Modes[i].Name;
            var item = new RadioMenuFlyoutItem { Text = name, GroupName = "modes", IsChecked = name == cfg.ActiveMode, KeyboardAcceleratorTextOverride = cfg.ModeKeys && i < 9 ? $"Ctrl+Alt+Shift+{i + 1}" : "" };
            item.Click += (_, _) => AppI.SwitchMode(name);
            menu.Items.Add(item);
        }
        if (cfg.Modes.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        string Unique(string name) => Dialogs.Unique(name, cfg.Modes.Select(m => m.Name).Append(cfg.ActiveMode));
        Add("New mode (copy of this one)", "\uE710", async () =>
        {
            if (await Dialogs.AskName(XamlRoot, "New mode", Unique("Gaming"), "It starts as a copy of how things are now. While it's on, the cooling profile, lighting profile and device settings you choose belong to it, and switching modes brings each one's back.") is not { } name) return;
            cfg.AddMode(Unique(name));
            AppI.ModesChanged();
        });
        if (cfg.Modes.Count == 0) return;
        Add("Rename…", "\uE8AC", async () =>
        {
            if (await Dialogs.AskName(XamlRoot, "Rename mode", cfg.ActiveMode) is not { } name || name == cfg.ActiveMode) return;
            var (old, now) = (cfg.ActiveMode, Unique(name));
            cfg.Modes.First(m => m.Name == old).Name = cfg.ActiveMode = now;
            foreach (var r in cfg.AppRules.Where(r => r.Mode == old)) r.Mode = now;
            if (cfg.GameMode == old) cfg.GameMode = now;
            AppI.ModesChanged();
        });
        if (cfg.Modes.Count > 1)
            Add("Delete", "\uE74D", async () =>
            {
                var ask = new ContentDialog
                {
                    XamlRoot = XamlRoot, Title = $"Delete the mode \"{cfg.ActiveMode}\"?", Content = new TextBlock { Text = "Its device settings go with it; its cooling and lighting profiles stay.", TextWrapping = TextWrapping.Wrap },
                    PrimaryButtonText = "Delete", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close,
                };
                if (await ask.ShowAsync() != ContentDialogResult.Primary) return;
                foreach (var r in cfg.AppRules.Where(r => r.Mode == cfg.ActiveMode)) r.Mode = null;
                if (cfg.GameMode == cfg.ActiveMode) cfg.GameMode = null;
                cfg.DeleteMode();
                AppI.ModesChanged();
            });
        var keys = new ToggleMenuFlyoutItem { Text = "Switch with Ctrl+Alt+Shift+1 to 9", IsChecked = cfg.ModeKeys };
        keys.Click += (_, _) => { cfg.ModeKeys = keys.IsChecked; AppI.ConfigChanged(); };
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(keys);
    }

    void OnRefreshed()
    {
        var app = AppI;
        var hub = app.Hub;
        Summary.Text = app.Engine.Paused
            ? "FanControl is running, so RigControl is only watching. Exit FanControl to take over."
            : $"{hub.Temps.Count} sensors · {_live.Fans.Count} fan channels · updated every {app.Config.IntervalSeconds:0.#} s";

        Stat(Live.CpuSensor(hub.Temps), CpuValue, CpuName, CpuLine, CpuRange, "cpu");
        Stat(Live.GpuSensor(hub.Temps), GpuValue, GpuName, GpuLine, GpuRange, "gpu");
        Stat(Live.LiquidSensor(hub.Temps), LiquidValue, LiquidName, LiquidLine, LiquidRange, "liquid");
        var air = Live.Airflow(hub.Fans);
        AirValue.Text = air is double a ? $"{a:0}%" : "–";
        AirText.Text = $"{_live.Fans.Count(f => f.Present)} fans · {_live.Fans.Count(f => f.Active)} driven";
        AirLine.SetValues(app.History.Of("air"), app.History.Added("air"));
        AirRange.Text = Range(app.History.Of("air"), "%");

        UpdateCurveRows();
        UpdateLighting();
        UpdateDevices();

        var stalled = app.Engine.Status.Where(s => s.Value.Stalled).Select(s => s.Key).ToHashSet();
        if (!stalled.SetEquals(_stalled)) { _stalled = stalled; BuildNotices(); }
    }

    /// <summary>"41–63°": the lowest and highest of a tile's line, so the line has a scale.</summary>
    static string Range(IReadOnlyList<double> values, string unit) =>
        values.Count < 2 ? "" : $"{values.Min():0}–{values.Max():0}{unit}";

    void Stat(TempSensor? sensor, TextBlock value, TextBlock name, Sparkline line, TextBlock range, string key)
    {
        range.Text = Range(AppI.History.Of(key), "°");
        value.Text = sensor?.Value is float v ? $"{v:0}°" : "–";
        name.Text = sensor is null ? "no sensor found" : $"{AppI.SensorLabel(sensor)} · {sensor.Device}";
        line.SetValues(AppI.History.Of(key), AppI.History.Added(key));
    }

    // ---- cooling

    /// <summary>A row per curve: its sensor and temperature, how many fans follow it, and its output now.</summary>
    void BuildCurveRows()
    {
        var cfg = AppI.Config;
        _loading = true;
        CoolingProfileBox.ItemsSource = cfg.CoolingProfileNames();
        CoolingProfileBox.SelectedItem = cfg.ActiveCooling;
        CoolingProfileBox.Visibility = cfg.CoolingProfiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed; // with one profile there's nothing to switch
        _loading = false;
        CurveRows.Children.Clear();
        _curveRows.Clear();
        foreach (var def in AppI.Config.Curves)
        {
            var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(6, 6, 6, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            grid.Children.Add(new FontIcon { Glyph = new CurveGroup(def).Glyph, FontSize = 16, Foreground = (Brush)Application.Current.Resources["AccentGradient"] });
            var detail = new TextBlock { Style = (Style)Application.Current.Resources["Caption"], TextTrimming = TextTrimming.CharacterEllipsis };
            var names = new StackPanel { Children = { new TextBlock { Text = def.Name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, detail } };
            Grid.SetColumn(names, 1);
            grid.Children.Add(names);
            var bar = new ScaleTransform();
            var track = new Grid { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x1A, 255, 255, 255)) };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = (Brush)Application.Current.Resources["AccentGradient"], RenderTransform = bar });
            Grid.SetColumn(track, 2);
            grid.Children.Add(track);
            var value = new TextBlock { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(value, 3);
            grid.Children.Add(value);
            CurveRows.Children.Add(Row(grid, def.Name, () => AppI.OpenPage("Cooling", "curve:" + def.Name)));
            _curveRows.Add((def, detail, value, bar));
        }
    }

    void UpdateCurveRows()
    {
        var app = AppI;
        var fans = app.Config.Fans;
        foreach (var (def, detail, value, bar) in _curveRows)
        {
            int n = fans.Values.Count(f => f is { Enabled: true, Manual: null } && f.Curve == def.Name);
            var input = def.Kind switch
            {
                CurveKind.Mix => $"{def.Mix} of {def.Inputs.Count}",
                CurveKind.Flat => "Fixed",
                _ => (app.Hub.Temps.FirstOrDefault(t => t.Id == def.Source) is { } t ? app.SensorLabel(t) : "No sensor")
                     + (app.Engine.CurveInputs.TryGetValue(def.Name, out var i) ? $" {i:0}°" : ""),
            };
            detail.Text = $"{input} · {(n == 0 ? "no fans" : n == 1 ? "1 fan" : $"{n} fans")}";
            var output = app.Engine.CurveOutputs.TryGetValue(def.Name, out var o) ? o : (double?)null;
            value.Text = output is double v ? $"{v:0}%" : "–";
            bar.ScaleX = Math.Clamp((output ?? 0) / 100, 0, 1);
        }

        // Fans on no curve, by name, so nothing is out of sight.
        var loose = _live.Fans
            .Where(f => f.Present || fans.TryGetValue(f.Id, out var s) && s.Enabled)
            .Where(f => !(fans.TryGetValue(f.Id, out var s) && s is { Enabled: true, Manual: null, Curve: not null }))
            .Select(f => fans.TryGetValue(f.Id, out var s) && s is { Enabled: true, Manual: double m } ? $"{f.Name} (fixed {m:0}%)" : f.Name)
            .ToList();
        CoolingNote.Text = _curveRows.Count == 0 ? "No curves yet. Open Cooling to make one, or import your FanControl setup."
            : loose.Count == 0 ? "" : $"Not on a curve: {string.Join(", ", loose)}";
        CoolingNote.Visibility = CoolingNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void CoolingProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CoolingProfileBox.SelectedItem is not string name || name == AppI.Config.ActiveCooling) return;
        AppI.Config.SwitchCooling(name);
        AppI.CoolingProfileChanged(); // builds this page again
    }

    void Fan_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is FanVm fan) AppI.OpenPage("Cooling", fan.Id);
    }

    // ---- lighting

    void UpdateLighting()
    {
        var app = AppI;
        var cfg = app.Config.Lighting;
        _loading = true;
        LightingSwitch.IsOn = cfg.Enabled;
        var names = cfg.Profiles.Select(p => p.Name).ToList();
        if (LightingProfileBox.ItemsSource is not List<string> listed || !listed.SequenceEqual(names)) LightingProfileBox.ItemsSource = names;
        LightingProfileBox.SelectedItem = cfg.Current.Name;
        LightingProfileBox.Visibility = names.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
        var targets = app.Lighting.Targets;
        LightingText.Text = app.LightingNotice is { } notice ? notice
            : !cfg.Enabled ? "Off"
            : targets.Count == 0 ? "No lighting devices found."
            : $"{EffectEditor.LabelOf(cfg.Current.Sync.Kind)} · {targets.Count} device{(targets.Count == 1 ? "" : "s")}";

        // A swatch per device showing its LEDs now (a few of them, left to right), so a rainbow looks like one.
        var shown = targets.Take(16).ToList();
        if (Swatches.Children.Count != shown.Count)
        {
            Swatches.Children.Clear();
            Swatches.ColumnDefinitions.Clear();
            for (int i = 0; i < shown.Count; i++)
            {
                Swatches.ColumnDefinitions.Add(new ColumnDefinition());
                var b = new Border { CornerRadius = new CornerRadius(6) };
                Grid.SetColumn(b, i);
                Swatches.Children.Add(b);
            }
        }
        var frames = app.Lighting.Frames;
        var off = Windows.UI.Color.FromArgb(0x26, 255, 255, 255);
        for (int i = 0; i < shown.Count; i++)
        {
            var leds = cfg.Enabled && frames.TryGetValue(shown[i].Key, out var f) && f.Length > 0 ? f : null;
            // A new brush each time: changing a gradient's stops in place doesn't redraw it reliably.
            var brush = new LinearGradientBrush { StartPoint = new(0, 0.5), EndPoint = new(1, 0.5) };
            for (int k = 0; k < SwatchStops; k++)
            {
                var c = leds?[k * (leds.Length - 1) / (SwatchStops - 1)];
                brush.GradientStops.Add(new GradientStop { Offset = k / (double)(SwatchStops - 1), Color = c is { } led ? Windows.UI.Color.FromArgb(255, led.R, led.G, led.B) : off });
            }
            ((Border)Swatches.Children[i]).Background = brush;
            ToolTipService.SetToolTip(Swatches.Children[i], shown[i].Name);
        }
    }

    const int SwatchStops = 8;

    void LightingProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LightingProfileBox.SelectedItem is not string name || name == AppI.Config.Lighting.Active) return;
        AppI.Config.Lighting.Active = name;
        AppI.ConfigChanged();
        UpdateLighting();
    }

    void LightingSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppI.Config.Lighting.Enabled = LightingSwitch.IsOn;
        AppI.ConfigChanged();
        UpdateLighting();
    }

    // ---- devices

    void UpdateDevices()
    {
        var devices = AppI.Peripherals.Devices;
        var states = AppI.Peripherals.States;
        if (!devices.Select(d => d.Key).SequenceEqual(_deviceRows.Select(r => r.key)))
        {
            DeviceRows.Children.Clear();
            _deviceRows.Clear();
            _dpi.Clear();
            foreach (var d in devices)
            {
                var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(6) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.Children.Add(new FontIcon { Glyph = PeripheralCard.GlyphFor(d.Kind), FontSize = 16 });
                var name = new TextBlock { Text = d.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(name, 1);
                grid.Children.Add(name);
                var glyph = new FontIcon { FontSize = 14 };
                var battery = new TextBlock { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { glyph, battery } };
                Grid.SetColumn(right, 2);
                grid.Children.Add(right);
                var open = Row(grid, d.Name, () => AppI.OpenPage("Devices", d.Key));
                if (d.Caps.Dpi) DeviceRows.Children.Add(WithDpi(open, d)); else DeviceRows.Children.Add(open);
                _deviceRows.Add((d.Key, battery, glyph));
            }
            if (devices.Count == 0)
                DeviceRows.Children.Add(new TextBlock { Text = "No mice, keyboards or headsets found.", Style = (Style)Application.Current.Resources["Caption"], Margin = new Thickness(2, 0, 0, 4) });
        }
        UpdateDpi(states);
        foreach (var (key, battery, glyph) in _deviceRows)
        {
            var s = states.GetValueOrDefault(key);
            bool hasBattery = s?.BatteryPercent is not null;
            battery.Text = hasBattery ? $"{s!.BatteryPercent}%" : "";
            glyph.Glyph = hasBattery ? PeripheralCard.BatteryGlyphFor(s!) : "";
            glyph.Visibility = hasBattery ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    readonly List<(IPeripheral device, ComboBox box)> _dpi = [];

    /// <summary>A mouse's row with its DPI beside it, to change without leaving the page: its stages, or the usual values.</summary>
    Grid WithDpi(Button open, IPeripheral d)
    {
        var box = new ComboBox { MinWidth = 104, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, $"{d.Name} DPI");
        box.SelectionChanged += (_, _) =>
        {
            if (_loading || box.SelectedItem is not DpiChoice c) return;
            var card = new PeripheralCard(d, AppI.Peripherals.States.GetValueOrDefault(d.Key));
            if (c.Stage > 0) card.ActiveStage = c.Stage; else card.Dpi = c.Dpi;
        };
        _dpi.Add((d, box));
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(open);
        Grid.SetColumn(box, 1);
        row.Children.Add(box);
        return row;
    }

    sealed record DpiChoice(int Dpi, int Stage)
    {
        public override string ToString() => $"{Dpi} DPI";
    }

    void UpdateDpi(IReadOnlyDictionary<string, PeripheralState> states)
    {
        foreach (var (d, box) in _dpi)
        {
            if (box.IsDropDownOpen) continue;
            var card = new PeripheralCard(d, states.GetValueOrDefault(d.Key));
            int now = (int)card.Dpi;
            List<DpiChoice> choices = card.Stages.Count > 0 && card.StagesSelectable
                ? [.. Enumerable.Range(1, card.Stages.Count).Select(i => new DpiChoice((int)card.StageValue(i - 1), i)).Where(c => c.Dpi > 0)]
                : [.. card.Presets.Select(p => p.Value).Append(now).Distinct().Order().Select(v => new DpiChoice(v, 0))];
            _loading = true;
            if (box.ItemsSource is not List<DpiChoice> listed || !listed.SequenceEqual(choices)) box.ItemsSource = choices;
            box.SelectedItem = choices.FirstOrDefault(c => c.Stage > 0 ? c.Stage == card.ActiveStage : c.Dpi == now);
            _loading = false;
        }
    }

    // ---- rows and links

    /// <summary>A clickable row (a real button: Tab, Enter, screen readers) with a soft highlight on hover.</summary>
    static Button Row(Grid content, string name, Action open)
    {
        content.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        content.CornerRadius = new CornerRadius(6);
        var b = new Button { Style = (Style)Application.Current.Resources["TileButton"], Content = content };
        AutomationProperties.SetName(b, name);
        b.PointerEntered += (_, _) => content.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x10, 255, 255, 255));
        b.PointerExited += (_, _) => content.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        b.Click += (_, _) => open();
        return b;
    }

    void OpenCooling_Click(object sender, RoutedEventArgs e) => AppI.OpenPage("Cooling", null);
    /// <summary>A temperature tile: every sensor, to see them all or rename one.</summary>
    void Sensors_Click(object sender, RoutedEventArgs e) => AppI.OpenPage("Cooling", "sensors");
    void OpenLighting_Click(object sender, RoutedEventArgs e) => AppI.OpenPage("Lighting", null);
    void OpenDevices_Click(object sender, RoutedEventArgs e) => AppI.OpenPage("Devices", null);

    // ---- notices

    void BuildNotices()
    {
        Notices.Children.Clear();
        var app = AppI;

        // A fan that stopped comes first: it's the one thing here that can't wait.
        foreach (var id in _stalled)
        {
            if (_live.Fans.FirstOrDefault(f => f.Id == id) is not { } fan) continue;
            var target = app.Engine.Status.TryGetValue(id, out var st) ? st.Target : null;
            var bar = new InfoBar
            {
                IsOpen = true,
                IsClosable = false,
                Severity = InfoBarSeverity.Error,
                Title = $"{fan.Name} isn't spinning",
                Message = $"It reads 0 rpm at {target:0}%. Check the fan and its cable.",
            };
            var open = new Button { Content = "Open" };
            open.Click += (_, _) => app.OpenPage("Cooling", id);
            bar.ActionButton = open;
            Notices.Children.Add(bar);
        }

        foreach (var note in app.StartupNotes.ToList())
        {
            var bar = new InfoBar { IsOpen = true, Severity = InfoBarSeverity.Warning, Message = note };
            bar.Closed += (_, _) => app.DismissNote(note); // closed stays closed, not back at the next rebuild
            var log = System.IO.Path.Combine(AppConfig.Folder, "rigcontrol.log");
            if (note.Contains("rigcontrol.log") && File.Exists(log))
            {
                var open = new Button { Content = "Open log" };
                open.Click += (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(log) { UseShellExecute = true });
                bar.ActionButton = open;
            }
            Notices.Children.Add(bar);
        }
        foreach (var problem in app.Hub.Problems)
            Notices.Children.Add(new InfoBar { IsOpen = true, Severity = InfoBarSeverity.Warning, Message = problem });

        if (app.Update is { } update)
        {
            var bar = new InfoBar { IsOpen = true, Severity = InfoBarSeverity.Success, Title = $"RigControl {update.Version} is available", Message = $"You have {Updates.Current}." };
            var button = new Button { Content = update.SetupUrl is null ? "Open release page" : "Update", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
            button.Click += (_, _) => _ = SettingsPage.InstallUpdateAsync(XamlRoot);
            bar.ActionButton = button;
            Notices.Children.Add(bar);
        }

        if (app.Config.Curves.Count == 0)
        {
            var bar = new InfoBar
            {
                IsOpen = true,
                Severity = InfoBarSeverity.Informational,
                Title = "Set up cooling in one step",
                Message = "RigControl makes curves for your CPU, GPU and cooler and suggests which fan follows which. You see it all before anything changes.",
            };
            var button = new Button { Content = "Set up cooling…", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
            button.Click += async (_, _) => await StarterSetupDialog.RunAsync(XamlRoot);
            bar.ActionButton = button;
            Notices.Children.Add(bar);
        }

        if (app.Config.Curves.Count == 0 && !app.Config.Fans.Values.Any(f => f.Enabled) && File.Exists(FanControlImport.DefaultPath))
        {
            var bar = new InfoBar
            {
                IsOpen = true,
                Severity = InfoBarSeverity.Informational,
                Title = "Coming from FanControl?",
                Message = "Bring over your curves, fan names and settings in one go.",
            };
            var button = new Button { Content = "Import FanControl setup", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
            button.Click += async (_, _) =>
            {
                if (await SettingsPage.ImportFanControl(XamlRoot)) { bar.IsOpen = false; _live.Refresh(); BuildCurveRows(); }
            };
            bar.ActionButton = button;
            Notices.Children.Add(bar);
        }
    }
}
