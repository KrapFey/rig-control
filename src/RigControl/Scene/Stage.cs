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
    public static bool On => Ui.AnimationsEnabled && Environment.GetEnvironmentVariable("RIGCONTROL_CALM") != "1"; // the tests don't change Windows' setting
#else
    public static bool On => Ui.AnimationsEnabled;
#endif
    public static bool Contrast => _theme?.HighContrast == true;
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
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(500) }, _rings = new() { Interval = TimeSpan.FromMilliseconds(250) }, _cover = new() { Interval = TimeSpan.FromMilliseconds(300) };
    bool _uncovered = true, _seen = true; int _looks;
    string _modelIs = "";

    /// <summary>The PC as drawn now, and which fans' places are only guessed.</summary>
    public PcModel Model { get; private set; } = new(new PcLayout());
    public HashSet<string> Guessed { get; private set; } = [];
    /// <summary>Another PC, or another size: whoever put something at a place on it does so again.</summary>
    public event Action? Arranged;
    /// <summary>A layout being tried out (Your PC), in place of the saved one.</summary>
    public PcLayout? Trying { get; set { field = value; Remodel(); } }

    public Shot Shot { get; private set; } = Shots.Overview(new(new()), -126);
    /// <summary>How far the middle of the free part, between the title bar and the history, is above the window's.</summary>
    public float Lift => (float)(60 - BandHeight - FooterHeight) / 2;
    /// <summary>The view's size and the band's place at its foot; a low window gets lower ones.</summary>
    public double FooterHeight => ActualHeight < 760 ? 56 : 72;
    public double BandHeight => Math.Clamp(ActualHeight * .28, 176, 240);

    /// <summary>0, 1, 2: 3 minutes, 15 minutes, an hour.</summary>
    public int Span { get; set { field = value; ShowBand(); _view?.Touch(); } }
    public bool Band { get; set { if (field == value) return; field = value; ShowBand(); _view?.Touch(); } } = true;
    /// <summary>The fan to pick out: the others fade back.</summary>
    public string? Lit { get; set { if (field == value) return; field = value; Push(); } }

    public Stage()
    {
        Loaded += (_, _) => Begin();
        SizeChanged += (_, _) => Fit();
        CompositionScaleChanged += (_, _) => Fit();
        _watch.Tick += (_, _) => Look();
        _rings.Tick += (_, _) => { if (_view is { Paused: false }) Push(); };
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
        _seen = !Native.Hidden(_hwnd); Frames.Visible = _seen; Pause();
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
        _view = new Renderer(Show, Model, (float)ActualWidth, (float)ActualHeight, DrawScale) { Refresh = Native.RefreshRate(_hwnd), Shot = Shot, Leaders = _leaders, Focused = true };
        _view.Failed += why => DispatcherQueue.TryEnqueue(() => { Problem = why; Arranged?.Invoke(); });
        Dress(); ShowBand(); Push(); Pause(); _view.Start();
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
        _watch.Stop(); _rings.Stop(); _cover.Stop(); _window = null;
        if (_view is null) return;
        Live.Instance.Refreshed -= OnLive; Live.Instance.Detach();
        try { Native.SetSwapChain(this, 0); } catch (Exception e) { App.Log($"3D view: {e.Message}"); } // the panel would keep the graphics device
        _view.Stop(); _view = null;
    }

    void Fit()
    {
        if (_view is null) { Begin(); return; }
        if (ActualWidth < 1 || ActualHeight < 1) return;
        _view.Scale = DrawScale; _view.Width = (float)ActualWidth; _view.Height = (float)ActualHeight; _view.Touch();
        ShowBand(); Arranged?.Invoke();
    }

    /// <summary>Animations off: still pictures. High contrast: the colours chosen in Windows.</summary>
    void Dress()
    {
        if (_view is null) return;
        static int Rgb(string key) => Application.Current.Resources[key] is SolidColorBrush { Color: var c } ? c.R << 16 | c.G << 8 | c.B : 0;
        _view.Palette = Motion.Contrast ? new(Rgb("Back"), Rgb("Ink"), Rgb("Muted"), Rgb("Band"), Rgb("Rule"), Rgb("Rule"), [Rgb("CpuBrush"), Rgb("GpuBrush"), Rgb("LiquidBrush"), Rgb("AirBrush")]) : Palette.Normal;
        _view.Calm = !Motion.On;
    }

    public void PointerAt(Point? p) { if (_view is null) return; _view.MouseX = p is { } a ? (float)a.X : -1; _view.MouseY = p is { } b ? (float)b.Y : -1; _view.Touch(); }

    /// <summary>Moves the camera.</summary>
    /// <param name="tilt">The PC turns a little with the pointer; off where buttons sit on it.</param>
    public void Go(Shot shot, Leader[] leaders, bool leading, bool tilt = true)
    {
        Shot = shot; _leaders = leaders.Length > 0 || leading ? leaders : _leaders; // lines that go away fade where they are
        if (_view is null) return;
        _view.Leaders = _leaders; _view.Leading = leading; _view.Tilt = tilt; _view.Shot = shot;
    }
    Leader[] _leaders = [];

    /// <summary>Where a spot on the PC is in the window, once the camera has arrived.</summary>
    public Vector2 Project(Vector3 p) => Shot.Project(Shot.Matrix((float)ActualWidth, (float)ActualHeight, out _), p, (float)ActualWidth, (float)ActualHeight);

    // ---- what it shows

    void OnLive()
    {
        Remodel(); Push(); ShowBand();
        bool lights = App.Instance!.Config.Pc?.RingsShowLighting == true; if (lights != _rings.IsEnabled) { if (lights) _rings.Start(); else _rings.Stop(); }
    }

    /// <summary>The fans that are plugged in, as the setup and its guesses see them.</summary>
    public static List<StarterFan> PresentFans() =>
        [.. Live.Instance.Fans.Where(f => f.Present).Select(f => new StarterFan(f.Id, f.Name == f.Channel.Name ? f.Name : $"{f.Name} {f.Channel.Name}", f.Device))];

    void Remodel()
    {
        var saved = Trying ?? App.Instance!.Config.Pc; var fans = PresentFans(); var liquid = Live.LiquidSensor(App.Instance!.Hub.Temps)?.Device;
        var key = JsonSerializer.Serialize((object?)saved) + string.Join('|', fans) + liquid;
        if (key == _modelIs) return;
        _modelIs = key; Model = new(PcLayout.Resolve(saved, fans, liquid, out var guessed)); Guessed = guessed;
        if (_view != null) _view.Model = Model;
        Push(); Arranged?.Invoke();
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
        var ids = Model.FanIds; var rpm = new float[ids.Length]; var color = new Vector3[ids.Length]; var lights = app.Config.Pc?.RingsShowLighting == true ? LightsNow() : null;
        for (int i = 0; i < ids.Length; i++)
        {
            var fan = Live.Instance.Fans.FirstOrDefault(f => f.Id == ids[i]);
            // a fan that reports no speed turns with what it's told
            rpm[i] = fan is null ? float.NaN : fan.Channel.Rpm is float r ? r : fan.DutyKnown ? (float)fan.Duty.Target * 14 : float.NaN;
            if (lights is not null) { var led = lights[i * (lights.Length - 1) / Math.Max(1, ids.Length - 1)]; color[i] = new Vector3(led.R, led.G, led.B) / 255; continue; }
            app.Config.Fans.TryGetValue(ids[i], out var s);
            color[i] = Renderer.HeatOf((float)(Model.Fans[i].Place == PcPlace.Gpu ? gpu ?? hot : (s is { Enabled: true, Manual: null } ? Input(s.Curve) : null) ?? hot));
        }
        _view.Live = new(rpm, color, (float)hot, (float)Math.Clamp((Live.Airflow(app.Hub.Fans) ?? 0) / 100, 0, 1), Lit);
    }

    // ponytail: which light is in which fan isn't known, so the case's lights are spread over the rings from left to right
    static Rgb[]? LightsNow()
    {
        var app = App.Instance!; if (!app.Config.Lighting.Enabled) return null;
        var frames = app.Lighting.Frames; var leds = app.Lighting.Targets.Where(t => t.Type is RgbDeviceType.Cooler or RgbDeviceType.LedStrip or RgbDeviceType.Motherboard).SelectMany(t => frames.GetValueOrDefault(t.Key) ?? []).ToArray();
        return leds.Length > 0 ? leds : null;
    }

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

/// <summary>Where the camera stands for what's looked at. Lift: how far the free part of the window is from its middle.</summary>
static class Shots
{
    public static Shot Overview(PcModel m, float lift) => new(8, 31, .012f, lift, -1270, m.Center);
    public static Shot Setup(PcModel m) => new(9, 27, .17f, 20, -760, m.Center);
    public static Shot Cpu(PcModel m, float lift) => new(5, 15, .30f, lift - 14, 330, m.Middle(PcPlace.Cpu) + new Vector3(30, -10, 0));
    public static Shot Gpu(PcModel m, float lift) => new(30, 20, .30f, lift, 90, m.Middle(PcPlace.Gpu));
    public static Shot Case(PcModel m, float lift) => new(6, 50, .30f, lift, -900, m.Center + new Vector3(30, 0, 0));
    /// <summary>The radiator, from the side its fans can be seen from; with an air cooler the CPU's.</summary>
    public static Shot Liquid(PcModel m, float lift)
    {
        if (m.Layout.Cooler == PcCooler.Air) return Cpu(m, lift);
        var at = m.Middle(m.Layout.Radiator, radiatorOnly: true);
        return m.Layout.Radiator switch
        {
            PcPlace.Top => new(40, 12, .30f, lift - 25, 10, at + new Vector3(0, 60, 0)),
            PcPlace.Bottom => new(-32, 14, .30f, lift, -60, at),
            PcPlace.Side => new(6, 12, .29f, lift, -220, at),
            PcPlace.Rear => new(8, -34, .30f, lift, 60, at),
            _ => new(6, 48, .30f, lift, -260, at),
        };
    }
}
