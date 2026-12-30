using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RigControl.Controls;
using RigControl.Core;
using RigControl.Scene;

namespace RigControl.Pages;

/// <summary>
/// Everything at a glance: the PC in the middle with its temperatures and fans around it, each with a line to its
/// part, the last hour under it, and cooling, lighting and devices along the foot. The PC and the history are drawn by
/// <see cref="Stage"/>; this page puts the words over them.
/// </summary>
public sealed partial class OverviewPage : Page
{
    readonly Live _live = Live.Instance;
    readonly List<(CurveDef def, TextBlock detail, TextBlock value, ScaleTransform bar)> _curveRows = [];
    readonly List<(string key, TextBlock battery, FontIcon glyph)> _deviceRows = [];
    HashSet<string> _stalled = [];
    bool _loading;

    static App AppI => App.Instance!;
    static Stage? View => App.Instance!.Stage;

    public OverviewPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        _live.Attach();
        ModeText.Text = AppI.Config.ActiveMode;
        BuildCurveRows();
        BuildNotices(); NoticeBox.SizeChanged += (_, _) => DispatcherQueue.TryEnqueue(Arrange); // the PC moves down for them
        AppI.UpdateFound += BuildNotices;
        AppI.NotesChanged += BuildNotices;
        AppI.LightingStateChanged += OnRefreshed;
        _live.Refreshed += OnRefreshed;
        if (View is { } v)
        {
            v.Arranged += Arrange;
            v.Band = true;
            v.Lit = null;
            ((RadioButton)Spans.Children[v.Span]).IsChecked = true;
        }
        ShowParts();
        Arrange();
        Motion.Enter(Hud, y: 14); Motion.Enter(FanPane, x: -30); Motion.Enter(MorePane, x: 30);
        Motion.Enter(Foot, y: 24);
        Motion.Enter(History, y: 24);
    }

    /// <summary>What this page did to the PC ends before the next page arranges it (a page is unloaded only after the next has loaded).</summary>
    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e) { if (View is { } v) { v.Arranged -= Arrange; v.Lit = null; } }

    void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (View is { } v) v.Arranged -= Arrange;
        _live.Refreshed -= OnRefreshed;
        AppI.UpdateFound -= BuildNotices;
        AppI.NotesChanged -= BuildNotices;
        AppI.LightingStateChanged -= OnRefreshed;
        _live.Detach();
    }

    // ---- the readings around the PC

    /// <summary>One label: its button, what it reads, and the place on the PC its line goes to.</summary>
    sealed class Reading(string name, bool big, bool left, Vector3? anchor, List<FanVm>? fans)
    {
        public string Name = name; public bool Big = big, Left = left; public Vector3? Anchor = anchor; public List<FanVm>? Fans = fans; public bool Tight;
        public required Button Box; public required TextBlock Title, Value; public TextBlock? Detail;
    }
    readonly List<Reading> _readings = [];
    readonly List<FanVm> _more = []; // the fans whose group found no room

    static string NameOf(PcPlace place, bool several, bool? into) => place switch
    {
        PcPlace.Cpu => several ? "CPU fans" : "CPU fan", PcPlace.Pump => "Pump", PcPlace.Gpu => several ? "Graphics fans" : "Graphics fan",
        _ => (place == PcPlace.Rear ? into == false ? "Rear" : "Back" : place.ToString()) + (into switch { true => " intake", false => " exhaust", _ => " fans" }),
    };

    /// <summary>Builds the labels for this PC and places them in two columns beside it; what doesn't fit goes under "more fans".</summary>
    void Arrange()
    {
        if (View is not { ActualWidth: > 1 } v) return;
        double w = v.ActualWidth, h = v.ActualHeight, band = v.BandHeight, foot = v.FooterHeight;
        Foot.Height = foot; History.Height = band; History.Margin = new Thickness(0, 0, 0, foot);
        // a narrow window: the legend's names take the lines' colours, and the lines go
        bool narrow = w < 1160; Legend.Spacing = narrow ? 14 : 24;
        foreach (var key in Legend.Children.OfType<StackPanel>())
        {
            var line = (Microsoft.UI.Xaml.Shapes.Rectangle)key.Children[0]; line.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            ((TextBlock)key.Children[1]).Foreground = narrow ? line.Fill : (Brush)Application.Current.Resources["Muted"];
        }
        NoticeBox.MaxWidth = Math.Min(FanPane.Visibility == Visibility.Visible || MorePane.Visibility == Visibility.Visible ? w - 640 : w - 68, 1100); NoticeScroll.MaxHeight = Math.Max(120, h - band - foot - 130);
        var m = v.Model; var hidden = AppI.Config.OverviewHidden; bool numbers = !hidden.Contains("readings"), groups = !hidden.Contains("fans");
        var kept = _readings.ToDictionary(r => r.Name); _readings.Clear(); _more.Clear(); var stay = new HashSet<UIElement>(); double before = _scale; bool glide = _size == (w, h) && Hud.Children.Count > 0; _size = (w, h); _scale = Math.Clamp(Math.Min(h / 980, w / 1700), 1, 1.35);
        var shown = v.Shown; var radiator = m.Layout.RadiatorSpots(); bool air = m.Layout.Cooler == PcCooler.Air;
        double note = Notices.Children.Count > 0 ? Math.Min(NoticeBox.ActualHeight + 14, 170) : 0, top = 66 + note, room = h - band - foot - top - 8, wide = 176 * _scale, beside = 30 * _scale;

        // the PC as large as it goes with a column of labels on each side; what's left beyond them is for the lists
        var overview = Shots.Overview(m, (float)w, (float)h, 56 + (float)note, (float)(h - band - foot - 12), (float)Math.Max(240, w - 2 * (34 + wide + beside)));
        var (lo, hi) = Shots.Bounds(overview, m, (float)w, (float)h); var view = overview.Matrix((float)w, (float)h, out _);
        double leftAt = Math.Max(34, lo.X - beside - wide), rightAt = Math.Min(w - 34 - wide, hi.X + beside);
        Vector2 See(Vector3 p) => Shot.Project(view, p, (float)w, (float)h);

        if (numbers)
        {
            if (shown[0]) Add(new("CPU", true, true, air ? new(-100, -196, 90) : new(-128, -150, -78), null) { Box = null!, Title = null!, Value = null! });
            if (shown[1]) Add(new("GPU", true, true, new(-236, 71, 72), null) { Box = null!, Title = null!, Value = null! });
            if (shown[2]) Add(new("Liquid", true, false, radiator.Count > 0 ? Block(m.Spots.First(s => s.Id == radiator[^1])) : new(-70, -130, -70), null) { Box = null!, Title = null!, Value = null! });
        }
        if (groups)
        {
            var fans = _live.Fans.Where(f => v.Here(f.Id)).ToList(); var placed = new HashSet<FanVm>();
            void Group(string name, bool left, Vector3? anchor, List<FanVm> of) { of.RemoveAll(placed.Contains); if (of.Count == 0) return; placed.UnionWith(of); Add(new(name, false, left, anchor, of) { Box = null!, Title = null!, Value = null! }); }
            List<FanVm> On(Func<string, bool> spot) => [.. fans.Where(f => m.Layout.Fans.TryGetValue(f.Id, out var at) && at.Any(spot))];
            // the fan of a group whose edge is nearest to the label's side
            Vector3? At(Func<string, bool> spot, bool left) => m.Spots.Where(s => spot(s.Id) && m.Layout.Fans.Values.Any(a => a.Contains(s.Id))).Select(s => Edge(s, left)).OrderBy(p => left ? See(p).X : -See(p).X).Select(p => (Vector3?)p).FirstOrDefault();
            if (radiator.Count > 0) Group("Radiator", false, At(radiator.Contains, false), On(radiator.Contains));
            foreach (var place in (PcPlace[])[PcPlace.Rear, PcPlace.Cpu, PcPlace.Gpu, PcPlace.Front, PcPlace.Side, PcPlace.Top, PcPlace.Bottom, PcPlace.Pump])
            {
                bool Here(string s) => PcLayout.PlaceOf(s) == place && !radiator.Contains(s);
                var on = On(Here); bool left = place is PcPlace.Rear or PcPlace.Cpu or PcPlace.Gpu or PcPlace.Pump;
                var ways = m.Fans.Select((f, i) => (f, i)).Where(x => x.f.Place == place && !radiator.Contains(x.f.Id)).Select(x => m.In[x.i]).Distinct().ToList();
                Group(NameOf(place, on.Count > 1, ways.Count == 1 ? ways[0] : null), left, place == PcPlace.Gpu ? m.Fans.Where(f => f.Place == PcPlace.Gpu).Select(f => (Vector3?)f.At).FirstOrDefault() + new Vector3(-20, 0, 62) : place == PcPlace.Pump ? new(-78, -104, -76) : At(Here, left), on);
            }
            List<FanVm> waiting = [.. fans.Where(f => v.Waiting.Contains(f.Id))];
            Group("No place yet", false, waiting.Count > 0 ? m.Fans.First(f => f.Id == "wait") is var first ? first.At + new Vector3(first.Size * .42f, -first.Size * .4f, first.Depth) : null : null, waiting);
            Group("Not on the PC", false, null, [.. fans]);
            if (fans.Count == 0 && AppI.Hub.Temps.Count > 0) Add(new("No fans found", false, false, null, []) { Box = null!, Title = null!, Value = null! });
        }

        // each label beside its part, in an order in which no lines cross
        var leaders = new List<Leader>(); double Tall(Reading r, bool tight) => (r.Big ? tight ? 72 : 122 : tight ? 56 : 82) * _scale;
        foreach (var side in _readings.GroupBy(r => r.Left).OrderByDescending(g => g.Key).ToList())
        {
            var list = side.ToList(); bool tight = room < 420 || list.Sum(r => Tall(r, false)) > room; double free() => room - (_more.Count > 0 && !side.Key ? 36 : 0);
            while (list.Sum(r => Tall(r, tight)) > free() && list.OrderBy(r => r.Anchor is null ? 0 : r.Fans?.Count).FirstOrDefault(r => !r.Big) is { } last) { list.Remove(last); _readings.Remove(last); _more.AddRange(last.Fans!); }
            double x = side.Key ? leftAt : rightAt, from = side.Key ? x + wide : x, bottom = top + free();
            var parts = list.Select(r => r.Anchor is { } a ? See(a) : new((float)from, (float)bottom)).ToArray(); double[] tall = [.. list.Select(r => Tall(r, tight))];
            var order = LabelColumn.Order(parts, tall, from, top, bottom); var at = LabelColumn.Spread([.. order.Select(i => parts[i].Y - 15.0)], [.. order.Select(i => tall[i])], top, bottom);
            for (int i = 0; i < order.Length; i++)
            {
                var r = list[order[i]]; double y = at[i];
                // the same label goes on from where it is
                if (kept.GetValueOrDefault(r.Name) is { } was && was.Tight == tight && before == _scale) { (was.Anchor, was.Left, was.Fans) = (r.Anchor, r.Left, r.Fans); _readings[_readings.IndexOf(r)] = r = was; }
                else { Make(r, tight); r.Tight = tight; Hud.Children.Add(r.Box); r.Box.Translation = new((float)x, (float)y, 0); if (glide) Motion.Enter(r.Box.Content as UIElement ?? r.Box, y: 10); }
                stay.Add(r.Box); r.Box.Width = wide; r.Box.TranslationTransition = glide && Motion.On ? new() { Duration = TimeSpan.FromMilliseconds(350) } : null; r.Box.Translation = new((float)x, (float)y, 0);
                r.Title.Measure(new(400, 100)); float line = (float)y + 4 + (float)r.Title.DesiredSize.Height / 2 + 1, x0 = (float)(side.Key ? x + 10 + r.Title.DesiredSize.Width + 10 : x + 2);
                if (r.Anchor is { } a) leaders.Add(new(a, x0, side.Key ? (float)Math.Max(x0 + 6, x + wide) : x0 - 14, line, r.Name));
            }
        }
        foreach (var gone in Hud.Children.Where(c => !stay.Contains(c)).ToList()) Hud.Children.Remove(gone);
        if (_more.Count > 0)
        {
            var b = new Button { Style = (Style)Application.Current.Resources["Plain"], Content = $"{_more.Count} more fan{(_more.Count == 1 ? "" : "s")}", Width = wide, Foreground = (Brush)Application.Current.Resources["Muted"] };
            b.Click += (_, _) => ListFans(b, "More fans", _more);
            Canvas.SetLeft(b, rightAt); Canvas.SetTop(b, h - band - foot - 40); Hud.Children.Add(b);
        }
        v.Go(overview, [.. leaders], leading: true, glide: glide, bottom: h - band - foot);

        double spare = Math.Min(leftAt, w - rightAt - wide) - 34 - 44 * _scale; _paneWide = spare >= 240 ? Math.Min(spare, 350 * _scale) : 0;
        FanPane.Width = MorePane.Width = Math.Max(1, _paneWide); FanPane.MaxHeight = MorePane.MaxHeight = Math.Max(1, room);
        OnRefreshed();
        BuildNotices(); // the view's own trouble is one

        void Add(Reading r) => _readings.Add(r);
        // the radiator itself, behind its fan
        static Vector3 Block(Spot s) => s.At - s.Normal * 23 + (s.Place == PcPlace.Side ? new Vector3(-s.Size * .45f, s.Size * .3f, 0) : s.Place is PcPlace.Top or PcPlace.Bottom ? new(s.Size * .4f, 0, 118) : new(0, -s.Size * .4f, 118));
        // the light along the fan's edge, on the side you see
        static Vector3 Edge(Spot s, bool left) => s.Place == PcPlace.Side || s.Place == PcPlace.Cpu && s.Normal.Z > .5f ? s.At + new Vector3(s.Size * (left ? -.45f : .45f), 0, s.Depth)
            : s.At + s.Normal * s.Depth * .5f + new Vector3(0, 0, s.Size * .5f) + (MathF.Abs(s.Normal.Y) > .5f ? new Vector3(s.Size * (left ? -.28f : .28f), 0, 0) : new Vector3(0, s.Size * (s.Place == PcPlace.Cpu ? .26f : 0), 0));
    }
    double _scale = 1, _paneWide; (double, double) _size;

    void Make(Reading r, bool tight)
    {
        var res = Application.Current.Resources;
        r.Title = new TextBlock { Text = r.Name, FontSize = 15 * _scale, HorizontalAlignment = HorizontalAlignment.Left };
        double size = (r.Big ? tight ? 48 : 72 : tight ? 22 : 27) * _scale;
        r.Value = new TextBlock { Style = (Style)res["Figure"], FontSize = size, LineHeight = r.Big ? size : size + 4, CharacterSpacing = r.Big ? -45 : -20, Margin = new(r.Big ? -4 : 0, 0, 0, 0) };
        var stack = new StackPanel { Children = { r.Title, r.Value } };
        if (!tight) stack.Children.Add(r.Detail = new TextBlock { Style = (Style)res["Caption"], FontSize = 13 * _scale, TextTrimming = TextTrimming.CharacterEllipsis });
        r.Box = new Button { Style = (Style)res["Plain"], Padding = new(10, 4, 10, 4), Content = stack };
        if (r.Fans is null) { r.Box.Click += (_, _) => AppI.OpenPage("Cooling", "sensors"); return; }
        if (r.Name is "No place yet" or "No fans found") r.Value.FontSize = r.Value.LineHeight = 19 * _scale;
        Picks(r.Box, () => string.Join('|', r.Fans!.Select(f => f.Id)));
        r.Box.Click += (_, _) =>
        {
            if (r.Name == "No place yet") Leave("Setup", r.Fans![0].Id);
            else if (r.Fans!.Count < 2) AppI.OpenPage("Cooling", r.Fans.FirstOrDefault()?.Id); else ListFans(r.Box, r.Name, r.Fans);
        };
    }

    /// <summary>Under the pointer or the keyboard's focus, it picks its fans out on the PC.</summary>
    void Picks(Button b, Func<string> ids)
    {
        b.PointerEntered += (_, _) => Pick(ids()); b.PointerExited += (_, _) => Pick(null);
        b.GotFocus += (_, _) => { if (b.FocusState == FocusState.Keyboard) Pick(ids()); }; b.LostFocus += (_, _) => Pick(null);
    }
    void Pick(string? ids)
    {
        if (View is { } v) v.Lit = ids is "" ? null : ids;
        foreach (var row in _fanRows) row.Row.Background = (Brush)Application.Current.Resources[ids == row.Fan.Id ? "Hover" : "Clear"];
    }
    void Hud_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, Hud) || View is not { } v) return;
        var on = v.FanAt(e.GetCurrentPoint(v).Position); if (on != v.Lit) Pick(on);
    }
    void Hud_PointerExited(object sender, PointerRoutedEventArgs e) => Pick(null);
    void Hud_Tapped(object sender, TappedRoutedEventArgs e) { if (ReferenceEquals(e.OriginalSource, Hud) && View?.FanAt(e.GetPosition(View)) is { } id) AppI.OpenPage("Cooling", id); }

    void ReadNow()
    {
        var hub = AppI.Hub;
        foreach (var r in _readings)
        {
            if (r.Fans is { } fans)
            {
                if (fans.Count == 0) { Set(r.Value, "Look again"); if (r.Detail is not null) Set(r.Detail, "Rescan is on Cooling"); AutomationProperties.SetName(r.Box, "No fans found. Open Cooling to look again"); continue; }
                if (r.Name == "No place yet")
                {
                    Set(r.Value, $"Place {fans.Count} fan{(fans.Count == 1 ? "" : "s")}"); if (r.Detail is not null) Set(r.Detail, string.Join(", ", fans.Select(f => f.Name)));
                    AutomationProperties.SetName(r.Box, $"{r.Value.Text} on the PC: {string.Join(", ", fans.Select(f => f.Name))}"); continue;
                }
                var turning = fans.Where(f => f.Channel.Rpm is not null).ToList();
                bool card = fans.All(f => f.Channel.Card); int count = card && View is { } pc ? Math.Max(fans.Count, pc.Model.Layout.CardFans) : fans.Count;
                Set(r.Value, card && turning.Count > 0 && turning.All(f => f.Channel.Rpm < 1) ? "Stopped" : turning.Count > 0 ? $"{turning.Where(f => !card || f.Channel.Rpm >= 1).Average(f => f.Channel.Rpm!.Value):N0} rpm" : fans.Any(f => f.DutyKnown) ? $"{fans.Where(f => f.DutyKnown).Average(f => f.Duty.Target):0}%" : "\u2013");
                var known = fans.Where(f => f.DutyKnown).ToList(); var modes = fans.Select(f => f.Mode.StartsWith("Manual") ? "fixed" : f.Mode).Distinct().ToList();
                bool guess = View is { } v && fans.Any(f => v.Guessed.Contains(f.Id));
                var detail = string.Join(", ", new[] { count > 1 ? $"{count} fans" : null, known.Count > 0 ? $"{known.Average(f => f.Duty.Target):0}%" : null, guess ? "suggested" : modes.Count == 1 ? modes[0] : null }.OfType<string>());
                if (r.Detail is not null) Set(r.Detail, detail);
                r.Box.Tag ??= Tip(r.Box); ((TextBlock)r.Box.Tag).Text = string.Join("\n", fans.Select(f => $"{f.Name}: {f.Speed}" + (f.Channel.Card && f.Count > 1 ? $", drives {f.Count} fans" : ""))) + (guess ? fans.Count > 1 ? "\nSome of their places are only suggested. Set them under Your PC, or in the fan's settings." : "\nIts place is only suggested. Set it under Your PC, or in the fan's settings." : "");
                AutomationProperties.SetName(r.Box, $"{r.Name}, {r.Value.Text}, {detail}");
                bool bad = fans.Any(f => f.Error is not null); r.Title.Foreground = (Brush)Application.Current.Resources[bad ? "SystemFillColorCriticalBrush" : "Ink"];
                continue;
            }
            var sensor = r.Name switch { "CPU" => Live.CpuSensor(hub.Temps), "GPU" => Live.GpuSensor(hub.Temps), _ => Live.LiquidSensor(hub.Temps) };
            Set(r.Value, sensor?.Value is float t ? $"{t:0}°" : "\u2013"); if (r.Detail is not null) Set(r.Detail, Short(sensor?.Device) is var part && part == r.Name ? sensor!.Name : part); // not the same word twice
            r.Box.Tag ??= Tip(r.Box); ((TextBlock)r.Box.Tag).Text = sensor is null ? "No sensor found" : $"{AppI.SensorLabel(sensor)}, {sensor.Device}\nOpens every temperature sensor";
            AutomationProperties.SetName(r.Box, $"{r.Name} temperature, {r.Value.Text}");
        }
        static TextBlock Tip(Button on) { var t = new TextBlock(); ToolTipService.SetToolTip(on, t); return t; }
    }

    /// <summary>A part's name without its maker's, so the part that differs fits.</summary>
    static string Short(string? device) => System.Text.RegularExpressions.Regex.Replace(device ?? "", @"\b(AMD|Intel|NVIDIA|GeForce|Radeon|Core|\(R\)|\(TM\))\s*", "").Trim();

    static void Set(TextBlock t, string s) { if (t.Text != s) t.Text = s; }

    /// <summary>The fans of one group, each with its speed; a click opens its settings.</summary>
    void ListFans(FrameworkElement at, string title, List<FanVm> fans)
    {
        var rows = new StackPanel { MinWidth = 330, Spacing = 2, Children = { new TextBlock { Text = title, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new(6, 0, 0, 6) } } };
        var flyout = new Flyout { Content = new ScrollViewer { Content = rows, MaxHeight = 460 } };
        foreach (var f in fans)
        {
            var g = new Grid { Padding = new Thickness(6), ColumnSpacing = 14 };
            g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new() { Width = new(44) });
            var names = new StackPanel { Children = { new TextBlock { Text = f.Name, TextTrimming = TextTrimming.CharacterEllipsis }, new TextBlock { Text = f.Caption, Style = (Style)Application.Current.Resources["Caption"], TextTrimming = TextTrimming.CharacterEllipsis } } };
            var rpm = new TextBlock { VerticalAlignment = VerticalAlignment.Center }; var duty = new TextBlock { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            void Now() { rpm.Text = f.Speed; duty.Text = Fmt.Duty(f.Duty.Target, f.DutyKnown); }
            Now(); _live.Refreshed += Now; flyout.Closed += (_, _) => _live.Refreshed -= Now;
            Grid.SetColumn(rpm, 1); Grid.SetColumn(duty, 2); g.Children.Add(names); g.Children.Add(rpm); g.Children.Add(duty);
            var row = Row(g, $"{f.Name}, {rpm.Text}, {duty.Text}", () => { flyout.Hide(); AppI.OpenPage("Cooling", f.Id); });
            row.PointerEntered += (_, _) => { if (View is { } v) v.Lit = f.Id; }; row.PointerExited += (_, _) => { if (View is { } v) v.Lit = null; };
            rows.Children.Add(row);
        }
        flyout.ShowAt(at, new() { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Auto });
    }

    // ---- the lists beside the PC, where the window has room for them

    sealed record FanRow(FanVm Fan, Button Row, TextBlock Rpm, TextBlock Duty);
    readonly List<FanRow> _fanRows = []; readonly List<(CurveDef Def, TextBlock Now)> _groups = []; readonly List<(Func<string> Text, TextBlock At)> _facts = []; readonly List<(string Key, Border At)> _lights = [];
    string _panes = "";

    /// <summary>The curve a fan follows; null: its own speed, or the hardware's.</summary>
    static CurveDef? CurveOf(FanVm f) => AppI.Config.Fans.TryGetValue(f.Id, out var s) && AppI.Config.Drives(f.Id) && s.Manual is null ? AppI.Config.Curves.FirstOrDefault(c => c.Name == s.Curve) : null;

    /// <summary>Little room for the lists: the names before the units.</summary>
    bool Slim => _paneWide < 300 * _scale;
    void ShowPanes()
    {
        FanPane.Visibility = _paneWide > 0 && !AppI.Config.OverviewHidden.Contains("fans") ? Visibility.Visible : Visibility.Collapsed; MorePane.Visibility = _paneWide > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_paneWide <= 0) { if (_panes != "") { _panes = ""; FanList.Children.Clear(); MoreList.Children.Clear(); _fanRows.Clear(); _groups.Clear(); _facts.Clear(); _lights.Clear(); } return; }
        var app = AppI; var fans = _live.Fans.Where(f => View?.Here(f.Id) ?? f.Present).ToList(); var hidden = app.Config.OverviewHidden;
        var main = new[] { Live.CpuSensor(app.Hub.Temps), Live.GpuSensor(app.Hub.Temps), Live.LiquidSensor(app.Hub.Temps) };
        var temps = app.Hub.Temps.Where(t => !main.Contains(t) && t.Value is not null).Take(9).ToList();
        var key = Slim + string.Join('|', fans.Select(f => f.Id + f.Name + f.Count + (CurveOf(f)?.Name ?? f.Mode))) + string.Join('|', temps.Select(t => t.Id + app.SensorLabel(t))) + string.Join('|', app.Lighting.Targets.Select(t => t.Key)) + string.Join('|', app.Peripherals.Devices.Select(d => d.Key)) + string.Join('|', hidden) + _scale;
        if (key != _panes) { _panes = key; BuildPanes(fans, temps); }

        foreach (var r in _fanRows)
        {
            Set(r.Rpm, !Slim ? r.Fan.Speed : r.Fan.Channel.Rpm is float x ? $"{x:N0}" : "\u2013"); Set(r.Duty, Fmt.Duty(r.Fan.Duty.Target, r.Fan.DutyKnown));
            AutomationProperties.SetName(r.Row, $"{r.Fan.Name}, {r.Fan.Speed}, {r.Duty.Text}");
        }
        foreach (var (def, now) in _groups)
            Set(now, (app.Engine.CurveInputs.TryGetValue(def.Name, out var i) && def.Kind == CurveKind.Graph ? $"{i:0}°   " : "") + (app.Engine.CurveOutputs.TryGetValue(def.Name, out var o) ? $"{o:0}%" : "\u2013"));
        foreach (var (text, at) in _facts) Set(at, text());
        var frames = app.Lighting.Frames;
        foreach (var (device, at) in _lights) at.Background = Leds(app.Config.Lighting.Enabled ? frames.GetValueOrDefault(device) : null);
    }

    void BuildPanes(List<FanVm> fans, List<TempSensor> temps)
    {
        var app = AppI; var res = Application.Current.Resources; double k = _scale;
        FanList.Children.Clear(); MoreList.Children.Clear(); _fanRows.Clear(); _groups.Clear(); _facts.Clear(); _lights.Clear();
        TextBlock Say(string text, bool strong = false, bool muted = false) => new() { Text = text, FontSize = 15 * k, FontWeight = strong ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal, Foreground = (Brush)res[muted ? "Muted" : "Ink"], TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        // a line of its own: words on the left, one or two figures on the right
        (Button Row, TextBlock[] Figures) Line(StackPanel to, FrameworkElement name, double[] widths, string said, Action open, bool head = false)
        {
            var g = new Grid { Padding = new(10, (head ? 6 : 3) * k, 10, 3 * k), ColumnSpacing = 10 }; g.ColumnDefinitions.Add(new()); g.Children.Add(name); var figures = new TextBlock[widths.Length];
            for (int i = 0; i < widths.Length; i++) { g.ColumnDefinitions.Add(new() { Width = widths[i] > 0 ? new(widths[i] * k) : GridLength.Auto }); figures[i] = Say("", strong: head, muted: !head && i < widths.Length - 1); figures[i].HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(figures[i], i + 1); g.Children.Add(figures[i]); }
            var row = Row(g, said, open); if (head && to.Children.Count > 0) row.Margin = new(0, 14 * k, 0, 0); to.Children.Add(row); return (row, figures);
        }

        void Fan(FanVm f)
        {
            var (row, figures) = Line(FanList, Say(f.Name + (f.Channel.Card && f.Count > 1 ? Slim ? $" ×{f.Count}" : $", drives {f.Count} fans" : "")), Slim ? [46, 38] : [92, 44], f.Name, () => app.OpenPage("Cooling", f.Id)); Picks(row, () => f.Id);
            ToolTipService.SetToolTip(row, f.Channel.Card && f.Count > 1 ? $"{f.Device}\nIt drives {f.Count} of the card's fans, so they share one speed" : f.Device); _fanRows.Add(new(f, row, figures[0], figures[1]));
        }
        foreach (var def in app.Config.Curves)
        {
            var on = fans.Where(f => CurveOf(f) == def && !f.Channel.Card).ToList(); if (on.Count == 0) continue;
            var source = def.Kind == CurveKind.Mix ? $"{def.Mix} of {def.Inputs.Count} curves" : def.Kind == CurveKind.Graph && app.Hub.Temps.FirstOrDefault(t => t.Id == def.Source) is { } t ? app.SensorLabel(t) : "";
            var name = Say(def.Name, strong: true); if (source.Length > 0) name.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = $"   {source}", FontSize = 13 * k, FontWeight = Microsoft.UI.Text.FontWeights.Normal, Foreground = (Brush)res["Muted"] });
            var (_, figures) = Line(FanList, name, [0], $"Curve {def.Name}", () => app.OpenPage("Cooling", "curve:" + def.Name), head: true); _groups.Add((def, figures[0]));
            foreach (var f in on) Fan(f);
        }
        var own = fans.Where(f => CurveOf(f) is null && !f.Channel.Card).ToList(); var cards = fans.Where(f => f.Channel.Card).ToList();
        if (own.Count > 0) { Line(FanList, Say("On no curve", strong: true), [], "Fans on no curve", () => app.OpenPage("Cooling", null), head: true); foreach (var f in own) Fan(f); }
        if (cards.Count > 0) { Line(FanList, Say("Graphics card", strong: true), [], "The graphics card's fans", () => app.OpenPage("Cooling", cards[0].Id), head: true); foreach (var f in cards) Fan(f); }

        var hidden = app.Config.OverviewHidden;
        if (temps.Count > 0 && !hidden.Contains("readings"))
        {
            Line(MoreList, Say("Other temperatures", strong: true), [], "Every temperature sensor", () => app.OpenPage("Cooling", "sensors"), head: true);
            foreach (var t in temps) { var (row, figures) = Line(MoreList, Say(app.SensorLabel(t)), [48], app.SensorLabel(t), () => app.OpenPage("Cooling", "sensors")); ToolTipService.SetToolTip(row, t.Device); _facts.Add((() => t.Value is float v ? $"{v:0}°" : "\u2013", figures[0])); }
        }
        if (!hidden.Contains("lighting"))
        {
            var (_, state) = Line(MoreList, Say("Lighting", strong: true), [0], "Open lighting", () => app.OpenPage("Lighting", null), head: true); _facts.Add((() => LightingShort.Text, state[0]));
            var names = LightMap.Names(app.Lighting.Targets);
            foreach (var t in app.Lighting.Targets.Take(8))
            {
                var g = new Grid { Padding = new(10, 3 * k, 10, 3 * k), ColumnSpacing = 14 }; g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = new((Slim ? 60 : 96) * k) });
                var bar = new Border { Height = 8 * k, CornerRadius = new(4 * k), VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(bar, 1); g.Children.Add(Say(names[t.Key])); g.Children.Add(bar);
                MoreList.Children.Add(Row(g, $"{names[t.Key]}, lighting", () => app.OpenPage("Lighting", null))); _lights.Add((t.Key, bar));
            }
        }
        if (!hidden.Contains("devices") && app.Peripherals.Devices.Count > 0)
        {
            Line(MoreList, Say("Devices", strong: true), [], "Open devices", () => app.OpenPage("Devices", null), head: true);
            foreach (var d in app.Peripherals.Devices)
            {
                var (_, figures) = Line(MoreList, Say(d.Name), [0], d.Name, () => app.OpenPage("Devices", d.Key));
                _facts.Add((() => app.Peripherals.States.GetValueOrDefault(d.Key) is { BatteryPercent: { } p } s ? $"{p}%{(s.Charging == true ? ", charging" : "")}" : "", figures[0]));
            }
        }
    }

    // ---- the history

    static readonly string[] SpanNames = ["Last 3 minutes", "Last 15 minutes", "Last hour"], Series = ["CPU", "GPU", "Liquid", "Airflow"];
    double _ago = -1; // what the crosshair is on, seconds ago

    void Span_Checked(object sender, RoutedEventArgs e)
    {
        if (View is { } v) v.Span = Spans.Children.IndexOf((UIElement)sender);
        _ago = -1; ShowHistory();
    }

    void Chart_PointerMoved(object sender, PointerRoutedEventArgs e) => Cross((float)e.GetCurrentPoint(View).Position.X);
    void Chart_PointerExited(object sender, PointerRoutedEventArgs e) { _ago = -1; ShowHistory(); }
    void Cross(float x) { if (View is not { } v) return; _ago = Band.AgoAt(x, (float)v.ActualWidth, v.Span); ShowHistory(); }

    /// <summary>The arrow keys move the crosshair, as the pointer does: a hundredth of the width at a time.</summary>
    void Chart_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (View is not { } v || e.Key is not (Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Right or Windows.System.VirtualKey.Escape)) return;
        e.Handled = true; float left = 84, right = (float)v.ActualWidth - 148;
        if (e.Key == Windows.System.VirtualKey.Escape) { v.PointerAt(null); _ago = -1; ShowHistory(); return; }
        float at = _ago < 0 ? right : right - (float)((_ago - Band.Lag) / Band.Spans[v.Span]) * (right - left);
        at = Math.Clamp(at + (e.Key == Windows.System.VirtualKey.Left ? -1 : 1) * (right - left) / 100, left, right);
        v.PointerAt(new(at, v.ActualHeight - v.FooterHeight - 60)); Cross(at);
        if (Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(When) is { } peer) peer.RaiseAutomationEvent(Microsoft.UI.Xaml.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }
    void Chart_LostFocus(object sender, RoutedEventArgs e) { if (_ago >= 0 && Chart.FocusState == FocusState.Unfocused) { View?.PointerAt(null); _ago = -1; ShowHistory(); } }

    /// <summary>The words over the chart: each line's lowest and highest, or its value under the crosshair.</summary>
    void ShowHistory()
    {
        if (View is not { } v) return;
        var h = AppI.History; int span = Band.Spans[v.Span], ago = (int)Math.Round(_ago); bool on = _ago >= 0; var shown = v.Shown;
        Set(When, !on ? SpanNames[v.Span] : ago < 60 ? $"{ago} s ago" : $"{ago / 60} min {(ago % 60 > 0 ? ago % 60 + " s " : "")}ago");
        TextBlock[] at = [CpuKey, GpuKey, LiquidKey, AirKey]; StackPanel[] keys = [CpuLegend, GpuLegend, LiquidLegend, AirLegend]; var said = new List<string>();
        for (int k = 0; k < 4; k++)
        {
            keys[k].Visibility = shown[k] ? Visibility.Visible : Visibility.Collapsed; if (!shown[k]) continue;
            var u = k == 3 ? "%" : "°"; string text;
            if (on) text = Band.Value(h, k, SensorHistory.Now - _ago, span / 360) is var x && float.IsNaN(x) ? "no reading" : $"{x:0}{u}";
            else text = h.Range(k, span) is not { } r ? "no reading" : $"{r.Lo:0}" == $"{r.Hi:0}" ? $"{r.Lo:0}{u}" : $"{r.Lo:0} to {r.Hi:0}{u}";
            Set(at[k], text); said.Add($"{Series[k]} {text}");
        }
        AutomationProperties.SetName(When, $"{When.Text}: {string.Join(", ", said)}");
        AutomationProperties.SetName(Chart, $"History, {When.Text.ToLower()}: {string.Join(", ", said)}. The left and right arrow keys move through it.");
    }

    // ---- what's on the page

    static readonly (string id, string name)[] Parts = [("readings", "Temperatures"), ("fans", "Fans"), ("cooling", "Cooling, at the bottom"), ("lighting", "Lighting, at the bottom"), ("devices", "Devices, at the bottom")];

    void ShowParts()
    {
        var hidden = AppI.Config.OverviewHidden;
        foreach (var (id, part) in ((string, UIElement)[])[("cooling", CoolingButton), ("lighting", LightingButton), ("devices", DevicesButton)]) part.Visibility = hidden.Contains(id) ? Visibility.Collapsed : Visibility.Visible;
        PcHint.Text = AppI.Config.Pc is { Skipped: false } ? "Your PC" : "Set up your PC";
        ShowSuggested();
    }

    /// <summary>Along the foot: how many fans have only a suggested place, and one click to keep them all.</summary>
    void ShowSuggested()
    {
        int n = View is { } v ? v.Guessed.Count(id => v.Here(id) && v.Model.Layout.Fans.GetValueOrDefault(id)?.Count > 0) : 0;
        SuggestedButton.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed; PcButton.Visibility = n > 0 && ActualWidth < 1200 ? Visibility.Collapsed : Visibility.Visible; // no room for both; Change opens the same page
        Set(SuggestedText, $"{n} fan place{(n == 1 ? "" : "s")} suggested");
    }
    void WhatsShown_Click(object sender, RoutedEventArgs e) { SuggestedButton.Flyout.Hide(); PcButton.Flyout.ShowAt(SuggestedButton); }
    void UseSuggested_Click(object sender, RoutedEventArgs e) { SuggestedButton.Flyout.Hide(); AppI.EditPc((pc, shown) => pc.Accept(shown, View!.Guessed)); ShowParts(); Arrange(); }

    void Customise_Opening(object sender, object e)
    {
        var cfg = AppI.Config; PartChoices.Children.Clear();
        PartChoices.Children.Add(new TextBlock { Text = "On this page", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        foreach (var (id, name) in Parts)
        {
            var show = new CheckBox { Content = name, IsChecked = !cfg.OverviewHidden.Contains(id) };
            show.Click += (_, _) =>
            {
                cfg.OverviewHidden.Remove(id);
                if (show.IsChecked != true) cfg.OverviewHidden.Add(id);
                AppI.ConfigChanged(); ShowParts(); Arrange();
            };
            PartChoices.Children.Add(show);
        }
        var rings = new CheckBox { Content = "Rings show the lighting's colours", IsChecked = cfg.Pc?.RingsShowLighting == true };
        ToolTipService.SetToolTip(rings, "Otherwise each ring has the colour of the temperature its fan goes by");
        rings.Click += (_, _) => { (cfg.Pc ??= new() { Skipped = true }).RingsShowLighting = rings.IsChecked == true; AppI.ConfigChanged(); _live.Refresh(); };
        PartChoices.Children.Add(rings);
    }

    void OpenSetup_Click(object sender, RoutedEventArgs e) => Leave("Setup", null);

    /// <summary>Closes the open panel, then goes: it would stay over the next page.</summary>
    void Leave(string page, string? parameter)
    {
        foreach (var b in (Button[])[CoolingButton, LightingButton, DevicesButton, PcButton, SuggestedButton]) b.Flyout?.Hide();
        AppI.OpenPage(page, parameter);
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
        Add("New mode (copy of this one)…", "\uE710", async () =>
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
            Add("Delete…", "\uE74D", async () =>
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
        Summary.Text = $"{app.Hub.Temps.Count} sensors, {_live.Fans.Count} fan channels, updated every {app.Config.IntervalSeconds:0.#} s";
        ReadNow();
        ShowHistory();
        UpdateCurveRows();
        UpdateLighting();
        UpdateDevices();
        ShowPanes(); ShowSuggested();
        Set(CoolingText, $"{app.Config.ActiveCooling}{(Live.Airflow(app.Hub.Fans) is double air ? $", airflow {air:0}%" : "")}");

        AutomationProperties.SetName(ModeButton, $"Mode: {ModeText.Text}");
        AutomationProperties.SetName(CoolingButton, $"Cooling: {CoolingText.Text}");
        AutomationProperties.SetName(LightingButton, $"Lighting: {LightingShort.Text}");

        var stalled = app.Engine.Status.Where(s => s.Value.Stalled).Select(s => s.Key).ToHashSet();
        if (!stalled.SetEquals(_stalled)) { _stalled = stalled; BuildNotices(); }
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
            var detail = new TextBlock { Style = (Style)Application.Current.Resources["Caption"], TextTrimming = TextTrimming.CharacterEllipsis };
            var names = new StackPanel { Children = { new TextBlock { Text = def.Name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, detail } };
            Grid.SetColumnSpan(names, 2);
            grid.Children.Add(names);
            var bar = new ScaleTransform();
            var track = new Grid { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, Background = (Brush)Application.Current.Resources["Rule"] };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = (Brush)Application.Current.Resources["AccentBrush"], RenderTransform = bar });
            Grid.SetColumn(track, 2);
            grid.Children.Add(track);
            var value = new TextBlock { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(value, 3);
            grid.Children.Add(value);
            CurveRows.Children.Add(Row(grid, def.Name, () => Leave("Cooling", "curve:" + def.Name)));
            _curveRows.Add((def, detail, value, bar));
        }
    }

    void UpdateCurveRows()
    {
        var app = AppI;
        var fans = app.Config.Fans;
        foreach (var (def, detail, value, bar) in _curveRows)
        {
            int n = fans.Count(f => app.Config.Drives(f.Key) && f.Value.Manual is null && f.Value.Curve == def.Name);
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
            .Where(f => f.Channel.Card ? app.Config.Drives(f.Id) : f.Present || app.Config.Drives(f.Id))
            .Where(f => !(app.Config.Drives(f.Id) && fans[f.Id] is { Manual: null, Curve: not null }))
            .Select(f => app.Config.Drives(f.Id) && fans[f.Id].Manual is double m ? $"{f.Name} (fixed {m:0}%)" : f.Name)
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

        Set(LightingShort, app.LightingNotice is not null ? "Not running" : !cfg.Enabled ? "Off" : targets.Count == 0 ? "No lights found" : cfg.Profiles.Count > 1 ? cfg.Current.Name : EffectEditor.LabelOf(cfg.Current.Sync.Kind));
        FootSwatches.Visibility = targets.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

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
        while (FootSwatches.Children.Count > Math.Min(6, shown.Count)) FootSwatches.Children.RemoveAt(FootSwatches.Children.Count - 1);
        while (FootSwatches.Children.Count < Math.Min(6, shown.Count)) FootSwatches.Children.Add(new Border { Width = 26, Height = 6, CornerRadius = new CornerRadius(3) });
        var frames = app.Lighting.Frames; var called = LightMap.Names(targets);
        for (int i = 0; i < shown.Count; i++)
        {
            var leds = cfg.Enabled && frames.TryGetValue(shown[i].Key, out var f) && f.Length > 0 ? f : null;
            var brush = Leds(leds);
            ((Border)Swatches.Children[i]).Background = brush;
            if (i < FootSwatches.Children.Count) ((Border)FootSwatches.Children[i]).Background = brush;
            ToolTipService.SetToolTip(Swatches.Children[i], called[shown[i].Key]);
        }
    }

    const int SwatchStops = 8;

    /// <summary>A few of a device's lights from left to right. A new brush each time: changing a gradient's stops in place doesn't redraw it reliably.</summary>
    static LinearGradientBrush Leds(Rgb[]? leds)
    {
        var brush = new LinearGradientBrush { StartPoint = new(0, 0.5), EndPoint = new(1, 0.5) };
        for (int k = 0; k < SwatchStops; k++)
            brush.GradientStops.Add(new GradientStop { Offset = k / (double)(SwatchStops - 1), Color = leds is { Length: > 0 } && leds[k * (leds.Length - 1) / (SwatchStops - 1)] is var c ? Windows.UI.Color.FromArgb(255, c.R, c.G, c.B) : Windows.UI.Color.FromArgb(0x26, 255, 255, 255) });
        return brush;
    }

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
                var open = Row(grid, d.Name, () => Leave("Devices", d.Key));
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
        ShowBatteries(devices, states);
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

    /// <summary>In the footer: each battery at a glance.</summary>
    void ShowBatteries(IReadOnlyList<IPeripheral> devices, IReadOnlyDictionary<string, PeripheralState> states)
    {
        var with = devices.Where(d => states.GetValueOrDefault(d.Key)?.BatteryPercent is not null).ToList(); int low = AppI.Config.LowBatteryAlert;
        while (Batteries.Children.Count > with.Count) Batteries.Children.RemoveAt(Batteries.Children.Count - 1);
        while (Batteries.Children.Count < with.Count) Batteries.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new FontIcon { FontSize = 15 }, new TextBlock() } });
        for (int i = 0; i < with.Count; i++)
        {
            var s = states[with[i].Key]; var row = (StackPanel)Batteries.Children[i]; var text = (TextBlock)row.Children[1];
            ((FontIcon)row.Children[0]).Glyph = PeripheralCard.GlyphFor(with[i].Kind); Set(text, $"{s.BatteryPercent}%{(s.Charging == true ? " charging" : "")}");
            text.Foreground = (Brush)Application.Current.Resources[s.BatteryPercent <= low && s.Charging != true ? "SystemFillColorCriticalBrush" : "Ink"];
        }
        Batteries.Visibility = with.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DevicesText.Visibility = with.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        Set(DevicesText, devices.Count == 0 ? "None found" : devices.Count == 1 ? devices[0].Name : $"{devices.Count} devices");
        var said = string.Join(", ", with.Select(d => $"{d.Name} {states[d.Key].BatteryPercent}%"));
        AutomationProperties.SetName(DevicesButton, said.Length > 0 ? $"Devices: {said}" : "Devices"); ToolTipService.SetToolTip(DevicesButton, said.Length > 0 ? said : null);
    }

    // ---- rows and links

    /// <summary>A clickable row (a real button: Tab, Enter, screen readers) with a soft highlight on hover.</summary>
    static Button Row(Grid content, string name, Action open)
    {
        var b = new Button { Style = (Style)Application.Current.Resources["Plain"], Padding = new(0), CornerRadius = new(6), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = content };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => open();
        return b;
    }

    void OpenCooling_Click(object sender, RoutedEventArgs e) => Leave("Cooling", null);
    void OpenLighting_Click(object sender, RoutedEventArgs e) => Leave("Lighting", null);
    void OpenDevices_Click(object sender, RoutedEventArgs e) => Leave("Devices", null);

    // ---- notices

    void BuildNotices()
    {
        Notices.Children.Clear();
        if (View?.Problem is { } why)
            Notices.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Title = "The 3D view and the history can't be drawn", Message = $"Everything else works, and it's tried again every minute. Reason: {why}" });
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
        ShowNotices();
    }

    bool _allNotices;

    /// <summary>One at a time over the PC, the most urgent first; the rest on request.</summary>
    void ShowNotices()
    {
        int n = Notices.Children.Count;
        for (int i = 0; i < n; i++) Notices.Children[i].Visibility = i == 0 || _allNotices ? Visibility.Visible : Visibility.Collapsed;
        MoreNotices.Visibility = n > 1 ? Visibility.Visible : Visibility.Collapsed;
        MoreNotices.Content = _allNotices ? "Show one" : n == 2 ? "1 more notice" : $"{n - 1} more notices";
    }

    void MoreNotices_Click(object sender, RoutedEventArgs e) { _allNotices = !_allNotices; ShowNotices(); }
}
