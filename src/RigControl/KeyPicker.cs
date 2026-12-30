using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using RigControl.Core;
using RigControl.Pages;
using RigControl.Scene;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace RigControl.Controls;

/// <summary>
/// The drawn keyboard's keys to pick from, laid over the 3D view: a click picks one, dragging picks all it passes, Ctrl or Shift
/// adds. The arrow keys go from key to key, Space picks. As in <see cref="KeyboardView"/>, which stands in where this can't be
/// used, a key fills as deep as it has to be pressed and a dot marks one that does something besides its own.
/// </summary>
public sealed class KeyPicker : UserControl
{
    static SolidColorBrush White(byte a) => new(Windows.UI.Color.FromArgb(a, 243, 242, 238));
    static readonly Brush Clear = new SolidColorBrush(Colors.Transparent), Depth = White(64), Hover = White(30), Edge = White(255), Soft = White(150);

    sealed record Key(KeyCap Cap, Polygon Face, Polygon Fill, TextBlock Mm, Ellipse Dot) { public Vector2[] At = []; }
    readonly Canvas _canvas = new(); readonly List<Key> _keys = [];
    PeripheralCard? _card; DeviceLook? _look; Key? _over, _at; bool _values, _typed;
    readonly HashSet<byte> _dragged = []; Key? _from; // from where the button went down on a key until it comes up

    /// <summary>Keys were picked here.</summary>
    internal event Action? Picked;

    public KeyPicker()
    {
        Content = _canvas; IsTabStop = true; UseSystemFocusVisuals = false; Background = Clear; _canvas.Background = Clear;
        PointerMoved += (_, e) => Over(e.GetCurrentPoint(this).Position);
        PointerPressed += (_, e) => { if (e.GetCurrentPoint(this) is { Properties.IsLeftButtonPressed: true } at && Press(at.Position)) { CapturePointer(e.Pointer); e.Handled = true; } };
        PointerReleased += (_, e) => { if (Release(Adds)) { ReleasePointerCapture(e.Pointer); e.Handled = true; } };
        PointerCaptureLost += (_, _) => { _from = null; _dragged.Clear(); Paint(); }; PointerExited += (_, _) => { if (_from is null) { _over = null; Paint(); } };
        GotFocus += (_, _) => { _at ??= _keys.FirstOrDefault(k => _card?.PickedKeys.Contains(k.Cap.Hid) == true) ?? _keys.FirstOrDefault(); Paint(); Say(); }; LostFocus += (_, _) => Paint();
        KeyDown += (_, e) => e.Handled = Typed(e.Key);
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    /// <summary>Where the 3D keyboard can't be picked from: a screen reader needs each key by itself, high contrast its own colours, and there may be no 3D view.</summary>
    internal static bool Plain(Stage? view) => view is null or { Problem: not null } || Motion.Contrast || SystemParametersInfo(0x46, 0, out var reader, 0) && reader != 0;
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SystemParametersInfo(uint action, uint size, out int value, uint flags); // SPI_GETSCREENREADER

    /// <summary>Lays the keys over the drawing. Null: there are none to pick.</summary>
    /// <param name="project">From the 3D view to the window.</param>
    /// <param name="values">How deep each is pressed, and what does more, shows on the keys.</param>
    /// <param name="moves">The camera is on its way: they show once it's there.</param>
    internal void Show(PeripheralCard? card, DeviceLook? look, Func<Vector3, Vector2>? project, bool values, bool moves)
    {
        if (card is null || look is null || project is null) { Visibility = Visibility.Collapsed; if (_card is not null) _card.PropertyChanged -= OnCard; (_card, _look) = (null, null); return; }
        if (_card != card) { if (_card is not null) _card.PropertyChanged -= OnCard; card.PropertyChanged += OnCard; _card = card; _at = null; }
        if (_look != look || _keys.Count == 0) { _look = look; Build(card, look); }
        _values = values; Visibility = Visibility.Visible;
        var by = look.Keys.ToDictionary(k => k.Cap.Hid);
        foreach (var k in _keys) k.At = by.TryGetValue(k.Cap.Hid, out var on) ? [.. Scene.Keyboard.Top(look, on).Select(project)] : [];
        Place(); Paint();
        if (moves && Motion.On)
        {
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_canvas); var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0, 0); fade.InsertKeyFrame(.7f, 0); fade.InsertKeyFrame(1, 1); fade.Duration = TimeSpan.FromSeconds(.9); visual.StartAnimation("Opacity", fade);
        }
    }
    void OnCard(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Paint();

    void Build(PeripheralCard card, DeviceLook look)
    {
        _canvas.Children.Clear(); _keys.Clear(); _over = null;
        foreach (var cap in card.KeyCaps.OrderBy(c => c.Y).ThenBy(c => c.X))
        {
            var k = new Key(cap, new() { Fill = Clear, StrokeLineJoin = PenLineJoin.Round }, new() { Fill = Depth, IsHitTestVisible = false }, new() { Foreground = Edge, IsHitTestVisible = false, TextAlignment = TextAlignment.Center, TextLineBounds = TextLineBounds.Tight }, new() { Fill = Edge, IsHitTestVisible = false });
            foreach (UIElement e in (UIElement[])[k.Fill, k.Face, k.Mm, k.Dot]) _canvas.Children.Add(e); _keys.Add(k);
        }
        _at = _keys.FirstOrDefault(k => k.Cap.Hid == _at?.Cap.Hid);
    }

    static Point P(Vector2 v) => new(v.X, v.Y);
    void Place()
    {
        foreach (var k in _keys)
        {
            k.Face.Points.Clear(); if (k.At.Length < 4) continue; foreach (var p in k.At) k.Face.Points.Add(P(p));
            float tall = Vector2.Distance(k.At[0], k.At[3]), dot = Math.Clamp(tall * .13f, 3, 7); k.Mm.FontSize = Math.Clamp(tall * .24f, 7, 13); k.Mm.Width = Vector2.Distance(k.At[3], k.At[2]);
            var low = Vector2.Lerp(k.At[3], k.At[0], .08f); Canvas.SetLeft(k.Mm, low.X); Canvas.SetTop(k.Mm, low.Y - k.Mm.FontSize * .75);
            k.Dot.Width = k.Dot.Height = dot; var top = Vector2.Lerp(k.At[1], k.At[3], .14f); Canvas.SetLeft(k.Dot, top.X - dot / 2); Canvas.SetTop(k.Dot, top.Y - dot / 2);
        }
    }

    void Paint()
    {
        if (_card is null) return; bool focus = FocusState == FocusState.Keyboard || _typed && FocusState != FocusState.Unfocused;
        foreach (var k in _keys)
        {
            bool picked = _dragged.Contains(k.Cap.Hid) || (_from is null || Adds) && _card.PickedKeys.Contains(k.Cap.Hid), here = k == _over || focus && k == _at;
            k.Face.Fill = here ? Hover : Clear; k.Face.Stroke = picked ? Edge : here ? Soft : Clear; k.Face.StrokeThickness = picked ? 2.2 : 1.4; k.Face.StrokeDashArray = focus && k == _at ? [2.2, 1.2] : null; if (focus && k == _at) k.Face.Stroke = Edge;
            var depth = _values ? _card.KeyDepth(k.Cap.Hid) : null; var does = _card.KeyDoes(k.Cap.Hid); bool room = k.At.Length == 4 && Vector2.Distance(k.At[0], k.At[1]) >= 21;
            k.Fill.Points.Clear(); if (depth is double d && k.At.Length == 4) { float up = (float)Math.Clamp(d / 4, 0, 1); foreach (var p in (Vector2[])[k.At[3], k.At[2], Vector2.Lerp(k.At[2], k.At[1], up), Vector2.Lerp(k.At[3], k.At[0], up)]) k.Fill.Points.Add(P(p)); }
            k.Mm.Text = depth is double v && room ? v.ToString("0.0") : ""; k.Dot.Visibility = _values && does.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            var about = About(k); if (ToolTipService.GetToolTip(k.Face) as string != about) ToolTipService.SetToolTip(k.Face, about);
        }
    }
    string About(Key k) => string.Join("\n", new[] { k.Cap.Label, _card!.KeyDepth(k.Cap.Hid) is double mm ? $"Actuation {mm:0.0} mm" : "" }.Concat(_card.KeyDoes(k.Cap.Hid)).Where(t => t != ""));
    void Say() => AutomationProperties.SetName(this, _at is null || _card is null ? "Keys" : About(_at).Replace("\n", ", ") + (_card.PickedKeys.Contains(_at.Cap.Hid) ? ", picked" : ""));

    // ---- the pointer

    static bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
    static bool Adds => Down(VirtualKey.Control) || Down(VirtualKey.Shift);

    Key? KeyAt(Point at)
    {
        var p = new Vector2((float)at.X, (float)at.Y);
        return _keys.FirstOrDefault(k => { if (k.At.Length < 4) return false; bool left = false, right = false; for (int i = 0; i < 4; i++) { Vector2 e = k.At[(i + 1) % 4] - k.At[i], d = p - k.At[i]; if (e.X * d.Y - e.Y * d.X < 0) left = true; else right = true; } return left != right; });
    }
    void Over(Point at)
    {
        var k = KeyAt(at); if (k == _over) return;
        _over = k; if (_from is not null && k is not null) _dragged.Add(k.Cap.Hid); Paint();
    }
    bool Press(Point at)
    {
        if (KeyAt(at) is not { } k) return false;
        _typed = false; _at = k; Focus(FocusState.Pointer); _from = k; _dragged.Clear(); _dragged.Add(k.Cap.Hid); Paint(); return true;
    }
    bool Release(bool adds)
    {
        if (_from is not { } k) return false; byte[] all = [.. _dragged]; _from = null; _dragged.Clear();
        if (all.Length == 1) Pick(k.Cap.Hid, adds); else _card!.PickKeys(adds ? _card.PickedKeys.Union(all) : all);
        Paint(); Say(); Picked?.Invoke(); return true;
    }
#if UITEST
    /// <summary>The same steps without the mouse, for a check while someone else is using it: "x,y>x,y +x,y" are a drag and a Ctrl + click, a letter an arrow (l r u d) or Space (s).</summary>
    internal void Act(string steps)
    {
        foreach (var step in steps.Split(' '))
        {
            if (step.Length == 1) { Typed(step[0] switch { 'l' => VirtualKey.Left, 'r' => VirtualKey.Right, 'u' => VirtualKey.Up, 'd' => VirtualKey.Down, _ => VirtualKey.Space }); AppConfig.Log?.Invoke($"keys: at {_at!.Cap.Label}"); continue; }
            Point[] way = [.. step.TrimStart('+').Split('>').Select(p => p.Split(',')).Select(p => new Point(double.Parse(p[0]), double.Parse(p[1])))];
            var top = VisualTreeHelper.FindElementsInHostCoordinates(TransformToVisual(null).TransformPoint(way[0]), XamlRoot.Content).FirstOrDefault(); bool mine = false; for (DependencyObject? at = top; at is not null; at = VisualTreeHelper.GetParent(at)) mine |= at == this;
            Press(way[0]); foreach (var p in way[1..]) Over(p); Release(step[0] == '+');
            AppConfig.Log?.Invoke($"keys: on top {mine}, picked {string.Join(" ", _keys.Where(k => _card!.PickedKeys.Contains(k.Cap.Hid)).Select(k => k.Cap.Label))}");
        }
    }
#endif
    void Pick(byte hid, bool add)
    {
        var picked = _card!.PickedKeys; bool was = picked.Contains(hid);
        _card.PickKeys(add ? was ? picked.Where(x => x != hid) : picked.Append(hid) : was && picked.Count == 1 ? [] : [hid]);
    }

    // ---- the keyboard

    bool Typed(VirtualKey key)
    {
        if (_card is null || _keys.Count == 0) return false; _at ??= _keys[0];
        if (key is VirtualKey.Space or VirtualKey.Enter) { Pick(_at.Cap.Hid, Adds); Picked?.Invoke(); }
        else if (key == VirtualKey.A && Down(VirtualKey.Control)) { _card.PickKeys(_keys.Select(k => k.Cap.Hid)); Picked?.Invoke(); }
        else if (key is VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down) _at = Next(_keys, _at, key);
        else if (key == VirtualKey.Home) _at = _keys[0]; else if (key == VirtualKey.End) _at = _keys[^1];
        else return false;
        _typed = true; Paint(); Say(); FrameworkElementAutomationPeer.FromElement(this)?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, AutomationProperties.GetName(this), "key"); return true;
    }
    static Key Next(List<Key> keys, Key at, VirtualKey to) => KeyCap.Beside(keys.Select(k => k.Cap), at.Cap, to switch { VirtualKey.Left => (-1, 0), VirtualKey.Right => (1, 0), VirtualKey.Up => (0, -1), _ => (0, 1) }) is { } cap ? keys.First(k => k.Cap == cap) : at;
}
