using System.Numerics;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RigControl.Core;
using Windows.Foundation;

namespace RigControl.Scene;

/// <summary>Whether things move: Windows' "Animation effects", and the contrast theme.</summary>
static class Motion
{
    static readonly Windows.UI.ViewManagement.UISettings Ui = new(); // a field: collected, it stops telling
    static Microsoft.UI.System.ThemeSettings? _theme;
#if UITEST
    static bool Allowed => Ui.AnimationsEnabled && Environment.GetEnvironmentVariable("RIGCONTROL_CALM") != "1"; // the tests don't change Windows' setting
#else
    static bool Allowed => Ui.AnimationsEnabled;
#endif
    public static bool On => Allowed && !Low;
    /// <summary>Still pictures by Windows' setting: at once. The low mode comes to rest by itself.</summary>
    public static bool Calm => !Allowed;
    /// <summary>The low mode (Settings): the window draws about once a second.</summary>
    public static bool Low { get; set { if (field == value) return; field = value; AppConfig.Log?.Invoke($"low mode: {(value ? "on" : "off")}"); Changed?.Invoke(); } }
#if UITEST
    public static bool Contrast => _theme?.HighContrast == true || Environment.GetEnvironmentVariable("RIGCONTROL_CONTRAST") == "1";
#else
    public static bool Contrast => _theme?.HighContrast == true;
#endif
    /// <summary>One of them changed (on the UI thread).</summary>
    public static event Action? Changed;

    static Motion() => Ui.AnimationsEnabledChanged += (_, _) => App.Instance!.Ui.TryEnqueue(() => Changed?.Invoke());

    public static void Watch(Window window)
    {
        _theme = Microsoft.UI.System.ThemeSettings.CreateForWindowId(window.AppWindow.Id);
        _theme.Changed += OnTheme;
        window.Closed += (_, _) => { if (_theme is { } t) t.Changed -= OnTheme; _theme = null; }; // it would keep the closed window
    }

    static void OnTheme(Microsoft.UI.System.ThemeSettings sender, object args) => App.Instance!.Ui.TryEnqueue(() => Changed?.Invoke());

    /// <summary>A part of a page comes in from a little aside, fading in; it follows the camera.</summary>
    public static void Enter(UIElement e, float x = 0, float y = 0, double seconds = .5)
    {
        if (!On) return;
        var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(e); var c = visual.Compositor;
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(e, true);
        var ease = c.CreateCubicBezierEasingFunction(new(.16f, 1), new(.3f, 1));
        var move = c.CreateVector3KeyFrameAnimation(); move.InsertKeyFrame(0, new(x, y, 0)); move.InsertKeyFrame(1, Vector3.Zero, ease); move.Duration = TimeSpan.FromSeconds(seconds);
        var fade = c.CreateScalarKeyFrameAnimation(); fade.InsertKeyFrame(0, 0); fade.InsertKeyFrame(1, 1, ease); fade.Duration = TimeSpan.FromSeconds(seconds * .7);
        visual.StartAnimation("Translation", move); visual.StartAnimation("Opacity", fade);
    }
}

/// <summary>
/// The 3D PC and the history band, behind the pages. A page says where the camera goes and what the lines point at;
/// what the fans do comes from <see cref="Live"/>. Nothing is drawn while it can't be seen.
/// </summary>
public sealed class Stage : SwapChainPanel
{
    Renderer? _view;
    Window? _window; nint _hwnd;
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(500) }, _cover = new() { Interval = TimeSpan.FromMilliseconds(300) };
    bool _uncovered = true, _seen = true; int _looks;
    string _modelIs = "";

    /// <summary>The PC as drawn now, and which fans' places are only guessed.</summary>
    public PcModel Model { get; private set; } = new(new PcLayout());
    public HashSet<string> Guessed { get; private set; } = [];
    /// <summary>Fans that are plugged in and have no place on it, other than those taken off on purpose.</summary>
    public List<string> Waiting { get; private set; } = [];
    /// <summary>Another PC, or another size: whoever put something at a place on it does so again.</summary>
    public event Action? Arranged;
    /// <summary>A layout being tried out (Your PC), in place of the saved one.</summary>
    public PcLayout? Trying { get; set { field = value; Remodel(); } }

    public Shot Shot { get; private set; } = Shots.Overview(new(new()), 1360, 860, 60, 540, 900);
    /// <summary>The view's size and the band's place at its foot; a low window gets lower ones.</summary>
    public double FooterHeight => ActualHeight < 760 ? 56 : 72;
    public double BandHeight => Math.Clamp(ActualHeight * .28, 176, 240);

    /// <summary>0, 1, 2: 3 minutes, 15 minutes, an hour.</summary>
    public int Span { get; set { field = value; ShowBand(); _view?.Touch(); } }
    public bool Band { get; set { if (field == value) return; field = value; ShowBand(); _view?.Touch(); } } = true;
    /// <summary>The lights are what matters (Lighting): every part shows its own, the devices stand in front, and the room is darker.</summary>
    public bool LightsOn { get; set { if (field == value) return; field = value; if (_view != null) _view.Room = Daylight; Remodel(); } }
    /// <summary>The places to pick out while the lights are on; null = all.</summary>
    public IReadOnlySet<string>? Picked { get; set { field = value; if (_view != null) { _view.Picked = value; _view.Touch(); } } }
    /// <summary>The lights of this PC, where each is, and which of those are only guessed.</summary>
    internal List<LightPiece> Pieces { get; private set; } = [];
    internal Dictionary<string, string> LightAt { get; private set; } = [];
    internal HashSet<string> LightGuessed { get; private set; } = [];

    /// <summary>Lights matter most in a darker room; a dark device on its own needs more light than the PC.</summary>
    float Daylight => LightsOn ? .5f : Alone is null ? 1 : 1.8f;

    /// <summary>One device in place of the PC (Devices): its lighting's key or its own, and what it's drawn as.</summary>
    internal (string Key, DeviceLook Look)? Alone { get; set { if (field == value) return; field = value; if (_view != null) _view.Room = Daylight; Remodel(); } }

    /// <summary>The fan to pick out, or several with | between: the others fade back.</summary>
    public string? Lit { get; set { if (field == value) return; field = value; Push(); } }

    public Stage()
    {
        Loaded += (_, _) => Begin();
        SizeChanged += (_, _) => Fit();
        CompositionScaleChanged += (_, _) => Fit();
        _watch.Tick += (_, _) => Look(); _dots.Tick += (_, _) => Dots();
        _cover.Tick += (_, _) => { _cover.Stop(); Pause(); }; // once the page over it has faded in
        AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw); // what it shows is said by the labels over it
    }

    /// <summary>False while a page without the PC is open.</summary>
    public bool Uncovered { set { if (_uncovered == value) return; _uncovered = value; if (value) { _cover.Stop(); Pause(); } else _cover.Start(); } }

    // ---- the window: seen or not, its screen, its focus

    public void Watch(Window window)
    {
        _window = window; _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        Motion.Watch(window); Motion.Changed += Dress; window.Closed += (_, _) => Motion.Changed -= Dress;
        window.VisibilityChanged += (_, _) => Look();
        window.AppWindow.Changed += (_, e) => { Look(); if (e.DidPositionChange) Screen(); };
        window.Activated += (_, e) => { if (_view != null) _view.Focused = e.WindowActivationState != WindowActivationState.Deactivated || Keep; Look(); };
        _watch.Start(); Look();
    }
#if UITEST
    // pixels for another scaling than this screen's
    float DrawScale => float.TryParse(Environment.GetEnvironmentVariable("RIGCONTROL_SCALE"), System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : CompositionScaleX;
#else
    float DrawScale => CompositionScaleX;
#endif
    // the tests measure without taking the focus from whoever is working
#if UITEST
    static readonly bool Keep = Environment.GetEnvironmentVariable("RIGCONTROL_FOCUSED") == "1";
#else
    const bool Keep = false;
#endif

    void Look()
    {
        if (_window is null) return;
        _seen = !Native.Hidden(_hwnd);
#if UITEST
        _seen |= Environment.GetEnvironmentVariable("RIGCONTROL_SEEN") == "1"; // to measure while someone works in front of it
#endif
        Frames.Visible = _seen; Pause();
        // Minimized or hidden, Windows says when it's back; under other windows only looking can tell.
        bool gone = !_window.AppWindow.IsVisible || _window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized };
        if (gone) _watch.Stop(); else if (!_watch.IsEnabled) _watch.Start();
        if (++_looks % 10 == 0) Screen(); // the screen's rate can be changed in Windows
    }
    void Screen() { if (_view != null) _view.Refresh = Native.RefreshRate(_hwnd); }
    void Pause() { if (_view != null) _view.Paused = !_seen || !_uncovered && !_cover.IsEnabled; }

    // ---- the view

    void Begin()
    {
        if (_view != null || ActualWidth < 1) return;
        Live.Instance.Attach(); Live.Instance.Refreshed += OnLive;
        Remodel();
        _view = new Renderer(Show, Model, (float)ActualWidth, (float)ActualHeight, DrawScale) { Refresh = Native.RefreshRate(_hwnd), Shot = Shot, Leaders = _leaders, Focused = true, Room = Daylight, Picked = Picked, Bottom = _bottom };
        _view.Failed += why => DispatcherQueue.TryEnqueue(() => { Problem = why; Arranged?.Invoke(); });
        Dress(); ShowBand(); Push(); Screens(); Pause(); _view.Start();
    }
    /// <summary>Why nothing is drawn, when neither the graphics card nor Windows itself can; it's tried again every minute.</summary>
    public string? Problem { get; private set; }

    /// <summary>On the view's thread: the panel takes the new swap chain on its own.</summary>
    void Show(nint swapChain)
    {
        System.Runtime.InteropServices.Marshal.AddRef(swapChain);
        if (!DispatcherQueue.TryEnqueue(() =>
            {
                try { Native.SetSwapChain(this, swapChain); }
                catch (Exception e) { App.Log($"3D view: the window didn't take it: {e.Message}"); }
                System.Runtime.InteropServices.Marshal.Release(swapChain);
            })) System.Runtime.InteropServices.Marshal.Release(swapChain);
    }

    public void Stop()
    {
        _watch.Stop(); _cover.Stop(); _dots.Stop(); _window = null;
        if (_view is null) return;
        Live.Instance.Refreshed -= OnLive; Live.Instance.Detach();
        try { Native.SetSwapChain(this, 0); } catch (Exception e) { App.Log($"3D view: {e.Message}"); } // the panel would keep the graphics device
        _view.Stop(); _view = null;
    }

    void Fit()
    {
        if (_view is null) { Begin(); return; }
        if (ActualWidth < 1 || ActualHeight < 1) return;
        _view.Scale = DrawScale; _view.Width = (float)ActualWidth; _view.Height = (float)ActualHeight; _view.Touch(); _view.Snap = true;
        ShowBand(); Arranged?.Invoke();
    }

    /// <summary>Animations off: still pictures. High contrast: the colours chosen in Windows.</summary>
    void Dress()
    {
        if (_view is null) return;
        static int Rgb(string key) => Application.Current.Resources[key] is SolidColorBrush { Color: var c } ? c.R << 16 | c.G << 8 | c.B : 0;
        _view.Palette = Motion.Contrast ? new(Rgb("Back"), Rgb("Ink"), Rgb("Muted"), Rgb("Band"), Rgb("Rule"), Rgb("Rule"), [Rgb("CpuBrush"), Rgb("GpuBrush"), Rgb("LiquidBrush"), Rgb("AirBrush")]) : Palette.Normal;
        _view.Calm = Motion.Calm; _view.Low = Motion.Low;
    }

    public void PointerAt(Point? p) { if (_view is null) return; _view.MouseX = p is { } a ? (float)a.X : -1; _view.MouseY = p is { } b ? (float)b.Y : -1; _view.Touch(); }

    /// <summary>Moves the camera.</summary>
    /// <param name="glide">Lines go on from where they were; not while the window changes size.</param>
    /// <param name="tilt">The PC turns a little with the pointer; off where buttons sit on it.</param>
    /// <param name="bottom">Down to where the PC can be seen: nothing is drawn under what covers it further down.</param>
    public void Go(Shot shot, Leader[] leaders, bool leading, bool tilt = true, bool glide = true, double bottom = float.MaxValue)
    {
        _bottom = (float)bottom; if (_view != null) _view.Bottom = _bottom;
        Shot = shot; _leaders = leaders.Length > 0 || leading ? leaders : _leaders; // lines that go away fade where they are
        if (_view is null) return;
        _view.Snap = !glide; _view.Leaders = _leaders; _view.Leading = leading; _view.Tilt = tilt; _view.Shot = shot;
    }
    Leader[] _leaders = []; float _bottom = float.MaxValue;

    /// <summary>The fan at a point in the window, the nearest to you if there are several.</summary>
    public string? FanAt(Point p)
    {
        var at = new Vector2((float)p.X, (float)p.Y); string? found = null; float near = float.MinValue; float yaw = Shot.Yaw * MathF.PI / 180; Vector3 eye = new(-MathF.Sin(yaw), 0, MathF.Cos(yaw));
        for (int i = 0; i < Model.Fans.Length; i++)
        {
            var f = Model.Fans[i]; if (Model.FanIds[i].Length == 0) continue; var c = f.At + f.Normal * f.Depth; Vector3 x = f.X * f.Size * .5f, y = f.Y * f.Size * .5f;
            Vector2[] q = [Project(c - x - y), Project(c + x - y), Project(c + x + y), Project(c - x + y)]; float turn = 0, outside = float.MinValue;
            for (int k = 0; k < 4; k++) turn += q[k].X * q[(k + 1) % 4].Y - q[k].Y * q[(k + 1) % 4].X;
            for (int k = 0; k < 4; k++) { var e = Vector2.Normalize(q[(k + 1) % 4] - q[k] + new Vector2(1e-4f)); var d = at - q[k]; outside = Math.Max(outside, (e.Y * d.X - e.X * d.Y) * Math.Sign(turn)); }
            if (outside < 9 && Vector3.Dot(f.At, eye) > near) { near = Vector3.Dot(f.At, eye); found = Model.FanIds[i]; }
        }
        return found;
    }

    /// <summary>What's lit at a point in the window, the nearest to you: a fan's spot, "ram1", "gpu", "desk:" and a device's key.</summary>
    public string? PartAt(Point p)
    {
        float w = (float)ActualWidth, h = (float)ActualHeight; var vp = Shot.Matrix(w, h, out var view); Matrix4x4.Invert(vp, out var back); Matrix4x4.Invert(view, out var inv);
        var eye = Vector3.Transform(Shot.Eye, inv); var q = Vector4.Transform(new Vector4((float)p.X / w * 2 - 1, 1 - (float)p.Y / h * 2, .5f, 1), back); var ray = q.AsVector3() / q.W - eye;
        string? found = null; float near = float.MaxValue; var lit = LightAt.Values.ToHashSet();
        void Hit(string place, Vector3 lo, Vector3 hi)
        {
            if (!lit.Contains(place) && !place.StartsWith("desk:")) return; // what's behind it may have a light
            Vector3 a = (lo - eye) / ray, b = (hi - eye) / ray, from = Vector3.Min(a, b), to = Vector3.Max(a, b);
            float t0 = Math.Max(from.X, Math.Max(from.Y, from.Z)), t1 = Math.Min(to.X, Math.Min(to.Y, to.Z));
            if (t0 <= t1 && t1 > 0 && t0 < near) (near, found) = (t0, place);
        }
        foreach (var (place, lo, hi) in Model.Parts) Hit(place, lo - new Vector3(6), hi + new Vector3(6)); // thin ones are easier to hit
        foreach (var f in Model.Fans) if (f.Framed && f.Id != "wait") { var half = (Vector3.Abs(f.X) + Vector3.Abs(f.Y)) * f.Size / 2 + Vector3.Abs(f.Normal) * f.Depth; Hit(f.Id, f.At - half, f.At + half); }
        return found;
    }

    /// <summary>Where a line to a place ends: the middle of its part, or of its fan.</summary>
    public Vector3? Middle(string place) =>
        Model.Fans.FirstOrDefault(f => f.Id == place) is { Id: not null } fan ? fan.At + fan.Normal * fan.Depth * .5f + (fan.Normal.Z > .5f ? Vector3.Zero : new(0, 0, fan.Size * .45f))
        : Model.Parts.FirstOrDefault(x => x.Place == place) is { Place: not null } part ? new Vector3((part.Lo.X + part.Hi.X) / 2, (part.Lo.Y + part.Hi.Y) / 2, part.Hi.Z) : null;

    /// <summary>Where a spot on the PC is in the window, once the camera has arrived.</summary>
    public Vector2 Project(Vector3 p) => Shot.Project(Shot.Matrix((float)ActualWidth, (float)ActualHeight, out _), p, (float)ActualWidth, (float)ActualHeight);

    // ---- what it shows

    void OnLive()
    {
        Remodel(); Push(); ShowBand();
    }

    readonly Dictionary<string, (StarterFan Fan, long At)> _known = [];
    const int Blink = 10_000, Forget = 600_000; long _asked; // ms

    /// <summary>The fans of this PC, as the setup and the guesses see them. One that stops answering keeps its place for ten minutes; one that isn't found any more, for ten seconds.</summary>
    public List<StarterFan> KnownFans()
    {
        long now = _asked = Environment.TickCount64; var fans = Live.Instance.Fans;
        foreach (var f in fans.Where(f => f.Present)) _known[f.Id] = (new(f.Id, f.Name, f.Device, f.Name == f.Channel.Name ? null : f.Channel.Name), now);
        foreach (var id in _known.Where(k => now - k.Value.At > (fans.Any(f => f.Id == k.Key) ? Forget : Blink)).Select(k => k.Key).ToList()) _known.Remove(id);
        return [.. fans.Where(f => _known.ContainsKey(f.Id)).Select(f => _known[f.Id].Fan), .. _known.Values.Select(k => k.Fan).Where(k => fans.All(f => f.Id != k.Id))]; // in the hardware's order
    }
    /// <summary>Plugged in, or missing for less than ten seconds.</summary>
    public bool Here(string id) => _known.TryGetValue(id, out var k) && _asked - k.At < Blink; // as of the last look: nothing looks while the window is covered

    public PcLayout Resolve(PcLayout? saved, out HashSet<string> guessed)
    {
        var temps = App.Instance!.Hub.Temps; var fans = KnownFans();
        return PcLayout.Resolve(saved, fans, Live.LiquidSensor(temps)?.Device, out guessed, card: Live.GpuSensor(temps) is not null || fans.Any(f => FanChannel.OnCard(f.Id)));
    }

    // ---- what a drawn keyboard's own screen shows: what RigControl puts on the real one
    readonly DispatcherTimer _dots = new(); string? _screenOf;
    void Screens()
    {
        _screenOf = null; if (Model.Keyboard >= 0 && Model.Desk[Model.Keyboard] is { Look.Screen: true, Key: var key })
        {
            var app = App.Instance!; var lit = app.Lighting.Targets.FirstOrDefault(t => t.Key == key);
            _screenOf = app.Peripherals.Devices.FirstOrDefault(d => d.Key == key || lit is not null && LightingEngine.SameDevice(lit, d))?.Key;
            Dots(); _dots.Start();
        }
        else _dots.Stop();
    }
    void Dots()
    {
        if (_view is null || _view.Paused) return; var app = App.Instance!; int shows = 0;
        if (_screenOf is { } key) shows = app.Config.Peripherals.GetValueOrDefault(key)?.Extras?.TryGetValue("screen", out int set) == true ? set : app.Peripherals.States.GetValueOrDefault(key)?.Extras?.GetValueOrDefault("screen") ?? 0;
        _dots.Interval = TimeSpan.FromMilliseconds(shows > 2 && Motion.On ? 100 : 1000); // a title that moves along, a GIF
        _view.Screen = shows > 0 && SteelSeriesKeyboard.DrawScreen?.Invoke(shows) is { } on ? on : KeyboardScreen.Idle; if (!Motion.On) _view.Touch(); // still pictures wait to be told
    }

#if UITEST
    /// <summary>A model of the gallery's in place of the PC, and its lights.</summary>
    internal (PcModel Model, LitMap Map)? Fixed { get; set { field = value; Remodel(); } }
    internal bool[]? KeyboardShows { set { if (_view != null) _view.Screen = value; } }
#endif

    public void Remodel()
    {
#if UITEST
        if (Fixed is { } f0)
        {
            Model = f0.Model; if (_view != null) { _view.Room = Model.Alone ? 1.8f : 1; (_view.Model, _view.Map) = f0; _view.Live = new([.. Model.Fans.Select(_ => 700f)], [.. Model.Fans.Select(_ => Renderer.HeatOf(45))], 45, null); }
            Arranged?.Invoke(); return;
        }
#endif
        if (Alone is { } one)
        {
            var target = App.Instance!.Lighting.Targets.FirstOrDefault(t => t.Key == one.Key); var name = $"alone {one} {target?.LedCount}";
            if (name == _modelIs) return;
            _modelIs = name; Model = new(one.Key, one.Look);
            LitMap light = new(target is null ? [] : [Own(PcModel.DeskRow, target, Enumerable.Range(0, target.LedCount), true), .. KeyRows(target)], () => App.Instance!.Config.Lighting.Enabled ? App.Instance.Lighting.Frames : null);
            if (_view != null) (_view.Model, _view.Map) = (Model, light);
            Push(); Screens(); Arranged?.Invoke(); return;
        }
        var saved = Trying ?? App.Instance!.Config.Pc; var layout = Resolve(saved, out var guessed);
        foreach (var id in layout.Fans.Keys.Where(id => !Here(id)).ToList()) layout.Fans.Remove(id);
        List<string> waiting = [.. layout.Fans.Where(f => f.Value.Count == 0 && saved?.Fans.GetValueOrDefault(f.Key) is not [PcLayout.Off]).Select(f => f.Key)];
        bool lights = LightsOn || saved?.RingsShowLighting == true; (string, DeviceLook)[] desk = []; HashSet<string> extras = [];
        if (lights)
        {
            Pieces = LightMap.Pieces(App.Instance!.Lighting.Targets); LightAt = LightMap.Resolve(layout, Pieces, out var guess); LightGuessed = guess;
            extras = [.. LightAt.Values.Where(p => p is "board" or "strip1" or "strip2")];
            if (LightsOn) desk = [.. Pieces.Where(p => LightAt[p.Id] == LightMap.Desk).DistinctBy(p => p.Key).Select(p => (p.Key, LookOf(p.Key, p.Type)))];
        }
        var key = JsonSerializer.Serialize(layout) + lights + string.Join('|', extras.Order()) + string.Join('|', LightAt.Select(x => x.Key + x.Value)) + string.Join('|', Pieces.Select(p => p.Count)) + string.Join('|', desk) + LightsOn + string.Join('|', guessed.Order()) + string.Join('|', waiting) + (Trying is null);
        if (key == _modelIs) return;
        _modelIs = key; Guessed = guessed; Waiting = waiting; Model = new(layout, Trying is null && !LightsOn ? waiting : null, extras, desk); var map = lights ? Map() : null;
        foreach (var f in Live.Instance.Fans) f.Count = Math.Max(1, Model.FanIds.Count(id => id == f.Id));
        if (_view != null) (_view.Model, _view.Map) = (Model, map);
        Push(); Screens(); Arranged?.Invoke();
    }

    /// <summary>The temperature a curve goes by: its sensor's, or the hottest one that a mix is made of.</summary>
    static double? Input(string? curve, int depth = 0)
    {
        var app = App.Instance!;
        if (curve is null || depth > 8 || app.Config.Curves.FirstOrDefault(c => c.Name == curve) is not { } def) return null;
        return def.Kind == CurveKind.Mix ? def.Inputs.Select(i => Input(i, depth + 1)).Max() : def.Kind == CurveKind.Graph && app.Engine.CurveInputs.TryGetValue(curve, out var t) ? t : null;
    }

    void Push()
    {
        if (_view is null) return;
        var app = App.Instance!; var temps = app.Hub.Temps; double? cpu = Live.CpuSensor(temps)?.Value, gpu = Live.GpuSensor(temps)?.Value;
        double hot = Math.Max(cpu ?? 0, gpu ?? 0); if (hot <= 0) hot = 40;
        var ids = Model.FanIds; var rpm = new float[ids.Length]; var color = new Vector3[ids.Length];
        for (int i = 0; i < ids.Length; i++)
        {
            var fan = Live.Instance.Fans.FirstOrDefault(f => f.Id == ids[i]);
            // a fan that reports no speed turns with what it's told
            rpm[i] = fan is null ? float.NaN : fan.Channel.Rpm is float r ? r : fan.DutyKnown ? (float)fan.Duty.Target * 14 : float.NaN;
            app.Config.Fans.TryGetValue(ids[i], out var s);
            color[i] = Renderer.HeatOf((float)(Model.Fans[i].Place == PcPlace.Gpu ? gpu ?? hot : (app.Config.Drives(ids[i]) && s!.Manual is null ? Input(s.Curve) : null) ?? hot));
        }
        _view.Live = new(rpm, color, (float)hot, Lit?.Split('|'));
    }

    /// <summary>Which LEDs light which part.</summary>
    LitMap Map()
    {
        var app = App.Instance!; var targets = app.Lighting.Targets; var rows = new List<LitRow>();
        foreach (var at in Pieces.GroupBy(p => LightAt[p.Id] == LightMap.Desk ? "desk:" + p.Key : LightAt[p.Id]))
        {
            int desk = Array.FindIndex(Model.Desk, d => "desk:" + d.Key == at.Key), fan = Array.FindIndex(Model.Fans, f => f.Id == at.Key), row = desk >= 0 ? PcModel.DeskRow + desk : at.Key == "gpu" || fan < 0 ? PcModel.RowOf(at.Key) : PcModel.FanRow + fan;
            if (row == 0 || targets.FirstOrDefault(t => t.Key == at.First().Key) is not { } target) continue;
            rows.Add(Own(row, target, at.Where(p => p.Key == target.Key).SelectMany(p => Enumerable.Range(p.Start, p.Count)), desk >= 0 || row >= PcModel.FanRow || row == PcModel.RowOf("pump")));
        }
        if (Model.Keyboard >= 0 && targets.FirstOrDefault(t => t.Key == Model.Desk[Model.Keyboard].Key) is { } keys) rows.AddRange(KeyRows(keys));
        return new([.. rows], () => app.Config.Lighting.Enabled ? app.Lighting.Frames : null);
    }

    /// <summary>The LEDs of the drawn keyboard, a row for each of its rows of keys.</summary>
    IEnumerable<LitRow> KeyRows(IRgbTarget t) => Model.Keyboard < 0 ? [] : Model.Desk[Model.Keyboard].Look.KeyLeds(t.LedNames, t.LedX).Select((leds, row) => new LitRow(PcModel.KeyRow + row, t.Key, leds, false));

    /// <summary>What a device with lights is drawn as: its own driver knows its keys best, else its lights tell.</summary>
    static DeviceLook LookOf(string key, RgbDeviceType type)
    {
        var app = App.Instance!; var t = app.Lighting.Targets.FirstOrDefault(t => t.Key == key);
        return t is not null && app.Peripherals.Devices.FirstOrDefault(d => LightingEngine.SameDevice(t, d)) is { } d ? new Pages.PeripheralCard(d, app.Peripherals.States.GetValueOrDefault(d.Key)).Look : DeviceLook.Of(type, t?.Name ?? "", leds: t?.LedNames);
    }

    /// <summary>A part's LEDs: from left to right on something flat, else around it if it's round.</summary>
    static LitRow Own(int row, IRgbTarget t, IEnumerable<int> leds, bool round) =>
        new(row, t.Key, t.Type is RgbDeviceType.Keyboard or RgbDeviceType.Keypad or RgbDeviceType.Laptop ? [.. leds.OrderBy(i => t.LedX[i])] : [.. leds],
            round && t.Type is not (RgbDeviceType.Keyboard or RgbDeviceType.Keypad or RgbDeviceType.Laptop or RgbDeviceType.Monitor or RgbDeviceType.Gamepad));

    void ShowBand()
    {
        if (_view is null) return;
        float bottom = (float)(ActualHeight - FooterHeight);
        _view.Band = new(App.Instance!.History, bottom - (float)BandHeight, bottom, Span, Shown, Band);
    }

    /// <summary>Which of CPU, GPU, liquid and airflow this PC has.</summary>
    public bool[] Shown
    {
        get { var hub = App.Instance!.Hub; var t = hub.Temps; return [Live.CpuSensor(t) != null, Live.GpuSensor(t) != null, Live.LiquidSensor(t) != null, hub.Fans.Count > 0]; }
    }
}

/// <summary>Where the camera stands for what's looked at.</summary>
static class Shots
{
    /// <summary>The PC as large as the free part of the window lets it be: between two heights, and no wider than given.</summary>
    public static Shot Overview(PcModel m, float w, float h, float top, float bottom, float widest, float x = 0) => Fit(new(-2, 30, x, 0, 0, m.Center), m.Corners(), w, h, top, bottom, widest);

    /// <summary>Where in the window the PC is.</summary>
    public static (Vector2 Lo, Vector2 Hi) Bounds(Shot s, PcModel m, float w, float h) => Bounds(s, m.Corners(), w, h);
    static (Vector2 Lo, Vector2 Hi) Bounds(Shot s, IEnumerable<Vector3> of, float w, float h)
    {
        var vp = s.Matrix(w, h, out _); Vector2 lo = new(1e9f), hi = new(-1e9f);
        foreach (var c in of) { var p = Shot.Project(vp, c, w, h); lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p); }
        return (lo, hi);
    }

    /// <summary>The PC and the devices in front of it, from a little above, in the free part of the window (left, top, right, bottom).</summary>
    public static Shot Lights(PcModel m, float w, float h, Vector4 free)
    {
        var at = m.Corners().ToList(); foreach (var (place, lo, hi) in m.Parts) if (place.StartsWith("desk:")) foreach (var x in (float[])[lo.X, hi.X]) foreach (var y in (float[])[lo.Y, hi.Y]) foreach (var z in (float[])[lo.Z, hi.Z]) at.Add(new(x, y, z));
        return Fit(new(-11, 27, ((free.X + free.Z) / 2 - w / 2) / w, 0, 0, m.Center), at, w, h, free.Y, free.W, free.Z - free.X);
    }

    /// <summary>One device, turned towards the part that's being set.</summary>
    public static Shot Device(PcModel m, DeviceLook look, string? part, float w, float h, Vector4 free)
    {
        var (pitch, yaw) = (look.Type, part) switch
        {
            (RgbDeviceType.Mouse, "side") => (-22f, 66f), (RgbDeviceType.Mouse, "sensor") => (24f, 30f), (RgbDeviceType.Mouse, "wheel" or "dpi" or "cable") => (-52f, 14f), (RgbDeviceType.Mouse, "light") => (-13f, 48f), (RgbDeviceType.Mouse, "power") => (-34f, -30f), (RgbDeviceType.Mouse, _) => (-36f, 30f),
            (RgbDeviceType.Keyboard, "keys") => (-60f, 0f), (RgbDeviceType.Keypad, "keys") => (-56f, 6f), (RgbDeviceType.Keyboard, "screen") => (-44f, -30f), (RgbDeviceType.Keyboard, "light") => (-46f, 12f), (RgbDeviceType.Keyboard, _) => (-48f, 12f), (RgbDeviceType.Keypad, _) => (-36f, 20f),
            (RgbDeviceType.Headset, "sound") => (-5f, -52f), (RgbDeviceType.Headset, "mic") => (-6f, 44f), (RgbDeviceType.Headset, "power") => (-24f, 26f), (RgbDeviceType.Laptop, "screen") => (-8f, 12f), (RgbDeviceType.Laptop, _) => (-26f, 24f),
            (RgbDeviceType.Gamepad, "left trigger") => (-24f, 140f), (RgbDeviceType.Gamepad, "right trigger") => (-24f, 220f), (RgbDeviceType.Gamepad, _) => (-46f, 20f), (RgbDeviceType.Mousemat, _) => (-40f, 24f), (RgbDeviceType.Earbuds, _) => (-30f, 26f), (_, "screen" or "dial") => (-6f, 8f), _ => (-12f, 26f),
        };
        var s = Desk.Size(look); var at = new List<Vector3>(); foreach (int x in (int[])[-1, 1]) foreach (int y in (int[])[0, 1]) foreach (int z in (int[])[-1, 1]) at.Add(new(x * s.X / 2, -y * s.Y, z * s.Z / 2));
        if ((look.Type, part) is (RgbDeviceType.Keyboard, "keys")) { at.Clear(); foreach (var k in look.Keys) at.AddRange(Keyboard.Top(look, k)); } // without its rest: the keys need the room
        return Fit(new(pitch, yaw, ((free.X + free.Z) / 2 - w / 2) / w, 0, 0, m.Center), at, w, h, free.Y, free.W, free.Z - free.X, 1350);
    }

#if UITEST
    /// <summary>Anything, from any side.</summary>
    public static Shot Free(Vector3 lo, Vector3 hi, float pitch, float yaw, float w, float h, Vector4 free)
    {
        var at = new List<Vector3>(); foreach (var x in (float[])[lo.X, hi.X]) foreach (var y in (float[])[lo.Y, hi.Y]) foreach (var z in (float[])[lo.Z, hi.Z]) at.Add(new(x, y, z));
        return Fit(new(pitch, yaw, ((free.X + free.Z) / 2 - w / 2) / w, 0, 0, (lo + hi) / 2), at, w, h, free.Y, free.W, free.Z - free.X, 850);
    }
#endif

    static Shot Fit(Shot s, IEnumerable<Vector3> of, float w, float h, float top, float bottom, float widest, float nearest = 300)
    {
        of = [.. of]; float far = -4000, near = nearest;
        for (int i = 0; i < 24; i++) { float z = (far + near) / 2; var (lo, hi) = Bounds(s with { Z = z }, of, w, h); if (hi.Y - lo.Y > (bottom - top) || hi.X - lo.X > widest) near = z; else far = z; }
        s = s with { Z = far }; float middle = (s.X + .5f) * w;
        for (int i = 0; i < 3; i++) { var (lo, hi) = Bounds(s, of, w, h); s = s with { Y = s.Y + (top + bottom - lo.Y - hi.Y) / 2, X = s.X + (middle - (lo.X + hi.X) / 2) / w }; }
        return s;
    }
    public static Shot Setup(PcModel m, float w, float h, float top, float bottom, float widest, float x) => Fit(new(9, 27, x, 0, 0, m.Center), m.Corners(), w, h, top, bottom, widest);

    /// <summary>
    /// A part and its fans, as near as the free part of the window lets them be: the CPU's cooler, the graphics card or the
    /// radiator with every fan of the curve, wherever those are; without a part the fans alone, or the whole PC.
    /// </summary>
    /// <param name="free">Left, top, right, bottom of what nothing covers.</param>
    public static Shot About(PcModel m, PcPlace? part, IReadOnlyCollection<string> fans, float w, float h, Vector4 free)
    {
        var at = new List<Vector3>(); void Box(Vector3 mid, Vector3 half) { foreach (var x in (int[])[-1, 1]) foreach (var y in (int[])[-1, 1]) foreach (var z in (int[])[-1, 1]) at.Add(mid + half * new Vector3(x, y, z)); }
        void Fan(Spot f, float room) => Box(f.At, (f.X.Abs() + f.Y.Abs()) * f.Size * .5f + f.Normal.Abs() * f.Depth + new Vector3(room));
        if (part is PcPlace.Cpu) Box(m.Middle(PcPlace.Cpu), new(95, 85, 70)); else if (part is PcPlace.Gpu && !m.Layout.NoCard) Box(m.Middle(PcPlace.Gpu), new(m.Layout.ShortCard ? 130 : 200, 45, 75));
        else if (part is { } p) foreach (var f in m.Spots.Where(f => m.Layout.RadiatorSpots().Contains(f.Id))) Fan(f, 20);
        PcPlace? only = null; bool several = false;
        for (int i = 0; i < m.Fans.Length; i++) if (m.Fans[i].Id != "wait" && fans.Contains(m.FanIds[i])) { Fan(m.Fans[i], part is null && fans.Count == 1 ? 45 : 8); several |= only is { } o && o != m.Fans[i].Place; only = m.Fans[i].Place; }
        if (part is null && several) at.Clear(); // all over the PC: all of it
        if (at.Count == 0) at.AddRange(m.Corners());
        var side = part is null && !several && only is { } one ? one : part is PcPlace.Top or PcPlace.Bottom or PcPlace.Rear or PcPlace.Side or PcPlace.Front && !several ? part.Value : PcPlace.Cpu;
        var (pitch, yaw) = side switch { PcPlace.Top => (16f, 24f), PcPlace.Bottom => (-22f, 24f), PcPlace.Rear => (4f, 48f), PcPlace.Side => (3f, 16f), PcPlace.Front => (3f, 40f), PcPlace.Gpu => (30f, 20f) /* its fans face down */, _ => part is PcPlace.Gpu ? (-9f, 26f) : m.Layout.Cooler == PcCooler.Liquid ? (2f, 10f) : (-1f, 34f) };
        var mid = (at.Aggregate(Vector3.Min) + at.Aggregate(Vector3.Max)) / 2;
        return Fit(new(pitch, yaw, ((free.X + free.Z) / 2 - w / 2) / w, 0, 0, mid), at, w, h, free.Y, free.W, free.Z - free.X, 260);
    }
    static Vector3 Abs(this Vector3 v) => Vector3.Abs(v);
}
