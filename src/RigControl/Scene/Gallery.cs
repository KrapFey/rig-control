#if UITEST
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RigControl.Core;
using Windows.System;

namespace RigControl.Scene;

/// <summary>Every 3D model the app has, drawn as the app draws them, to turn and look at (--gallery, test build only). Reads your PC's layout and your devices' names, writes nothing of yours.</summary>
sealed class Gallery : Window
{
    sealed record Entry(string Group, string Name, Func<PcColor, PcModel> Make);
    readonly List<Entry> _all = []; readonly List<ListViewItem> _items = [];
    readonly Stage _stage = new() { Band = false }; readonly Grid _over = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Single, Width = 270 };
    readonly TextBlock _title = new() { FontSize = 26, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold }, _note = new() { FontSize = 13, Opacity = .75, TextWrapping = TextWrapping.Wrap };
    readonly DispatcherTimer _dots = new() { Interval = TimeSpan.FromMilliseconds(100) };
    PcColor _color; string _light = "Colours"; float _pitch = -24, _yaw = 28, _zoom = 1; Shot _fit; Vector3 _lo, _hi; Windows.Foundation.Point? _from; bool _glide;
    const double ListWide = 270;

    public Gallery()
    {
        Title = "RigControl 3D models"; AppWindow.Resize(new(1700, 1050)); Fill();
        var root = new Grid { Background = (Brush)Application.Current.Resources["Back"], RequestedTheme = ElementTheme.Dark };
        root.Children.Add(_stage); root.Children.Add(_over);
        var left = new Grid { Width = ListWide, HorizontalAlignment = HorizontalAlignment.Left, Background = (Brush)Application.Current.Resources["Band"], Children = { _list } }; root.Children.Add(left);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_list, "Models");
        root.Children.Add(new StackPanel { Margin = new(ListWide + 34, 26, 34, 0), Spacing = 4, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Children = { _title, _note } });
        var foot = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 26, Margin = new(ListWide + 24, 0, 24, 20), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center }; root.Children.Add(foot);
        foot.Children.Add(Choice("View", ["Three quarters", "Front", "Side", "Back", "Above"], v => Angle(v)));
        foot.Children.Add(Choice("Light", ["Colours", "White", "Red", "Blue", "Off"], v => { _light = v; }));
        foot.Children.Add(Choice("Case", ["Black", "White"], v => { _color = v == "White" ? PcColor.White : PcColor.Black; Open(keep: true); }));
        Content = root; _stage.Watch(this); Closed += (_, _) => { _dots.Stop(); _stage.Stop(); };

        string group = ""; foreach (var e in _all)
        {
            if (e.Group != group) _list.Items.Add(new ListViewItem { Content = new TextBlock { Text = group = e.Group, FontSize = 12, Opacity = .7, Margin = new(0, 12, 0, 0) }, IsEnabled = false, MinHeight = 28 });
            var item = new ListViewItem { Content = e.Name, Tag = e, MinHeight = 34 }; Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, e.Name); _list.Items.Add(item); _items.Add(item);
        }
        _list.SelectionChanged += (_, _) => Open(); _stage.Arranged += () => { if (_stage.ActualWidth > 1) Look(true); };
        root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) => { int by = e.Key switch { VirtualKey.Right => 1, VirtualKey.Left => -1, _ => 0 }; if (by != 0 && e.OriginalSource is not RadioButton) { Step(by); e.Handled = true; } }), true);
        _over.PointerPressed += (_, e) => { _from = e.GetCurrentPoint(_over).Position; _over.CapturePointer(e.Pointer); };
        _over.PointerMoved += (_, e) =>
        {
            if (_from is not { } was) return; var p = e.GetCurrentPoint(_over).Position; _from = p;
            _yaw += (float)(p.X - was.X) * .4f; _pitch = Math.Clamp(_pitch - (float)(p.Y - was.Y) * .3f, -88, 34); Look(false);
        };
        _over.PointerReleased += (_, _) => _from = null; _over.PointerCaptureLost += (_, _) => _from = null;
        _over.PointerWheelChanged += (_, e) => { _zoom = Math.Clamp(_zoom * MathF.Pow(1.0013f, e.GetCurrentPoint(_over).Properties.MouseWheelDelta), .5f, 5); Look(false); };
        _dots.Tick += (_, _) => { if (_stage.Model.Keyboard >= 0) _stage.KeyboardShows = KeyboardScreen.Text(DateTime.Now.ToShortTimeString(), DateTime.Now.ToString("ddd d MMM")); }; _dots.Start();
        _list.Loaded += (_, _) => { _list.SelectedItem = _items[0]; _items[0].Focus(FocusState.Programmatic); };
    }

    static StackPanel Choice(string name, string[] of, Action<string> picked)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = name, Opacity = .7, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 6, 0) } } };
        foreach (var o in of)
        {
            var b = new RadioButton { Content = o, GroupName = name, Style = (Style)Application.Current.Resources["Seg"], IsChecked = o == of[0] }; Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, $"{name}: {o}");
            b.Click += (_, _) => picked(o); row.Children.Add(b);
        }
        return row;
    }

    void Step(int by) { int i = _list.SelectedItem is ListViewItem at ? _items.IndexOf(at) : 0; var to = _items[(i + by + _items.Count) % _items.Count]; _list.SelectedItem = to; _list.ScrollIntoView(to); to.Focus(FocusState.Programmatic); }

    string _view = "Three quarters";
    void Angle(string to) { Set(_view = to); _zoom = 1; Look(true); }
    void Set(string to) => (_pitch, _yaw) = to switch { "Front" => (-6, 0), "Side" => (-8, 90), "Back" => (-16, 205), "Above" => (-80, 0), _ => _title.Text.StartsWith("Graphics card") ? (24f, 28f) /* its fans face down */ : (_hi.Y - _lo.Y < (_hi.Z - _lo.Z) * .5f ? -42f : -20f, 28f) };

    void Open(bool keep = false)
    {
        if (_list.SelectedItem is not ListViewItem { Tag: Entry e }) return;
        var m = e.Make(_color); var v = m.Case.V; _lo = new(float.MaxValue); _hi = new(float.MinValue); int n = m.Case.Floor;
        for (int i = 0; i < n; i++) { _lo = Vector3.Min(_lo, v[i].Pos); _hi = Vector3.Max(_hi, v[i].Pos); }
        foreach (var f in m.Fans) { var half = (Vector3.Abs(f.X) + Vector3.Abs(f.Y)) * f.Size / 2 + Vector3.Abs(f.Normal) * f.Depth; _lo = Vector3.Min(_lo, f.At - half); _hi = Vector3.Max(_hi, f.At + half); }
        _title.Text = e.Name; _note.Text = $"{e.Group} · {_items.FindIndex(i => ReferenceEquals(i.Tag, e)) + 1} of {_items.Count}. Drag to turn, wheel to zoom, left and right arrow keys for the next one.";
        if (!keep) { _zoom = 1; _glide = false; if (_view == "Three quarters") Set(_view); }
        int[] all = [.. Enumerable.Range(0, 32)]; var x = all.Select(i => i / 31f).ToArray();
        List<LitRow> rows = [.. Enumerable.Range(1, PcModel.KeyRow - 1).Select(r => new LitRow(r, "all", all, r >= PcModel.FanRow || r is 6))];
        if (m.Keyboard >= 0) rows.AddRange(m.Desk[m.Keyboard].Look.KeyLeds([], x).Select((leds, i) => new LitRow(PcModel.KeyRow + i, "all", leds, false)));
        _stage.Fixed = (m, new([.. rows], Now));
    }

    IReadOnlyDictionary<string, Rgb[]>? Now()
    {
        double t = Environment.TickCount64 / 9000.0; Rgb C(int i) => _light switch { "White" => new(255, 244, 230), "Red" => new(255, 36, 24), "Blue" => new(30, 90, 255), "Off" => new(0, 0, 0), _ => Hue(i / 32.0 + t) };
        return new Dictionary<string, Rgb[]> { ["all"] = [.. Enumerable.Range(0, 32).Select(C)] };
    }
    static Rgb Hue(double h) { byte P(double o) { double x = Math.Abs((h + o) % 1 * 6 - 3) - 1; return (byte)(Math.Clamp(x, 0, 1) * 255); } return new(P(0), P(2 / 3.0), P(1 / 3.0)); }

    void Look(bool fit)
    {
        float w = (float)_stage.ActualWidth, h = (float)_stage.ActualHeight; if (w < 1) return;
        if (fit) _fit = Shots.Free(_lo, _hi, _pitch, _yaw, w, h, new((float)ListWide + 60, 110, w - 60, h - 100));
        _stage.Go(_fit with { Pitch = _pitch, Yaw = _yaw, Z = 1100 - (1100 - _fit.Z) / _zoom }, [], false, tilt: false, glide: _glide); _glide = true;
    }

    // ---- what there is

    void Fill()
    {
        void Add(string group, string name, Func<PcColor, PcModel> make) => _all.Add(new(group, name, make));
        void Device(string group, string name, DeviceLook look) => Add(group, name, _ => new("x", look));
        static PcLayout Pc(Action<PcLayout> set, params string[] fans) { var l = new PcLayout { NoCard = true }; set(l); foreach (var f in fans) l.Fans[f] = [f]; return l; }

        var (mine, names) = Yours();
        if (mine is not null) Add("Yours", "Your PC", c => { mine.Color = c; return new(mine); });
        foreach (var (name, type) in names) Device("Yours", name, DeviceLook.Of(type, name));

        string[] tower = ["front1", "front2", "front3", "rear1", "top1", "top2", "cpu1"];
        Add("Cases", "Tower", c => new(Pc(l => { l.Color = c; l.NoCard = false; }, tower)));
        Add("Cases", "Tower, fans on every side", c => new(Pc(l => { l.Color = c; l.NoCard = false; l.GlassFront = true; }, ["side1", "side2", "side3", "rear1", "top1", "top2", "top3", "bottom1", "bottom2", "bottom3", "cpu1", "cpu2"])));
        Add("Cases", "Compact", c => new(Pc(l => { l.Color = c; l.Case = PcCase.Compact; l.NoCard = false; l.ShortCard = true; }, "front1", "front2", "rear1", "top1", "cpu1")));
        Add("Cases", "Showcase", c => new(Pc(l => { l.Color = c; l.Case = PcCase.Showcase; l.NoCard = false; l.Cooler = PcCooler.Liquid; l.RadiatorFans = 3; }, "side1", "side2", "side3", "rear1", "top1", "top2", "top3", "bottom1", "bottom2", "bottom3")));
        Add("Cases", "Tower without a card and fans", c => new(Pc(l => { l.Color = c; l.Memory = 4; })));
        void Part(string group, string name, string only, PcLayout l) => Add(group, name, c => { l.Color = c; return new(l) { Only = only }; });
        Part("Coolers", "Air cooler, one fan", "cooler", Pc(_ => { }, "cpu1")); Part("Coolers", "Air cooler, two fans", "cooler", Pc(_ => { }, "cpu1", "cpu2"));
        Part("Coolers", "Twin tower, three fans", "cooler", Pc(l => l.DualTower = true, "cpu1", "cpu2", "cpu3")); Part("Coolers", "Small cooler", "cooler", Pc(l => l.Stock = true, "cpu1"));
        for (int i = 1; i <= 3; i++) { int n = i; Part("Coolers", $"Liquid cooler, {n * 120} mm", "cooler", Pc(l => { l.Cooler = PcCooler.Liquid; l.RadiatorFans = n; }, [.. new[] { "top1", "top2", "top3" }[^n..]])); }
        Part("Parts", "Graphics card, long, three fans", "card", Pc(l => l.NoCard = false)); Part("Parts", "Graphics card, short, two fans", "card", Pc(l => { l.NoCard = false; l.ShortCard = true; })); Part("Parts", "Graphics card, short, one fan", "card", Pc(l => { l.NoCard = false; l.ShortCard = true; l.CardFans = 1; }));
        Part("Parts", "Memory, two modules", "memory", Pc(l => l.Memory = 2)); Part("Parts", "Memory, four modules", "memory", Pc(l => l.Memory = 4)); Part("Parts", "Case fan", "fan", Pc(_ => { }, "rear1"));

        foreach (var (size, name) in ((KeySize, string)[])[(KeySize.Full, "full size"), (KeySize.Tenkeyless, "tenkeyless"), (KeySize.Percent75, "75 percent"), (KeySize.Percent65, "65 percent"), (KeySize.Percent60, "60 percent")]) Device("Keyboards", "Keyboard, " + name, new(RgbDeviceType.Keyboard, size));
        Device("Keyboards", "Keyboard, tall Enter (ISO)", new(RgbDeviceType.Keyboard, Iso: true)); Device("Keyboards", "Keyboard, screen, wheel and rest", new(RgbDeviceType.Keyboard, Screen: true, Wheel: true, Rest: true)); Device("Keyboards", "Tenkeyless, screen and wheel", new(RgbDeviceType.Keyboard, KeySize.Tenkeyless, Screen: true, Wheel: true));
        Device("Keyboards", "Keypad", new(RgbDeviceType.Keypad)); Device("Other devices", "Mouse mat, extended", new(RgbDeviceType.Mousemat, Extended: true));
        Device("Headsets", "Headset with a pad", new(RgbDeviceType.Headset)); Device("Headsets", "Headset with a strap", new(RgbDeviceType.Headset, Strap: true)); Device("Headsets", "Earbuds", new(RgbDeviceType.Earbuds)); Device("Headsets", "Headset stand", new(RgbDeviceType.HeadsetStand));
        foreach (var t in (RgbDeviceType[])[RgbDeviceType.Mouse, RgbDeviceType.Mousemat, RgbDeviceType.Microphone, RgbDeviceType.Monitor, RgbDeviceType.Gamepad, RgbDeviceType.Speaker, RgbDeviceType.Webcam, RgbDeviceType.Laptop, RgbDeviceType.Light, RgbDeviceType.Chair, RgbDeviceType.Unknown])
            Device("Other devices", t switch { RgbDeviceType.Mousemat => "Mouse mat", RgbDeviceType.Light => "Lamp", RgbDeviceType.Speaker => "Speaker", RgbDeviceType.Unknown => "Anything else", _ => t.ToString() }, new(t));
    }

    /// <summary>Your PC and your devices, from RigControl's own settings folder, which is only read. Empty when there's none.</summary>
    static (PcLayout?, List<(string, RgbDeviceType)>) Yours()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RigControl"); PcLayout? pc = null; var found = new List<(string, RgbDeviceType)>();
        try
        {
            pc = JsonSerializer.Deserialize<AppConfig>(Shared(Path.Combine(folder, "config.json")), AppConfig.Json)?.Pc;
            string peripherals = "", rgb = ""; foreach (var line in Shared(Path.Combine(folder, "rigcontrol.log")).Split('\n')) { if (line.Contains("] peripherals: ")) peripherals = line; else if (Regex.IsMatch(line, @"\] rgb: \d+ device")) rgb = line; }
            foreach (var name in (peripherals[(peripherals.IndexOf("peripherals: ") + 13)..] + ", " + rgb[(rgb.IndexOf("device(s): ") + 11)..]).Split(',', StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var kind = SupportedDevices.List.FirstOrDefault(d => d.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase))?.Kind.Split(" · ")[0] ?? "";
                var type = Regex.IsMatch(name, "goliathus|firefly|mousemat|qck", RegexOptions.IgnoreCase) ? RgbDeviceType.Mousemat : kind == "" && peripherals.Contains(name) ? RgbDeviceType.Monitor /* the only ones the list has no names for */ : Pages.PeripheralCard.TypeOf(kind);
                if (type != RgbDeviceType.Unknown) found.Add((name, type));
            }
        }
        catch (Exception e) { App.Log($"gallery: {e.Message}"); }
        return (pc, found);
    }
    static string Shared(string path) { using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var r = new StreamReader(s); return r.ReadToEnd(); }
}
#endif
