using System.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using RigControl.Core;
using Windows.Foundation;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace RigControl.Controls;

/// <summary>
/// Drag points to shape a temperature -> fan % curve. Double-click adds a point, right-click removes one. With the
/// keyboard: Tab goes from point to point, the arrow keys move one, Insert adds one after it and Delete removes it.
/// A glowing marker shows where the curve is right now and glides as the temperature moves.
/// </summary>
public sealed class CurveEditor : Grid
{
    const double Pad = 40;
    /// <summary>The temperatures the graph spans (see <see cref="SetRange"/>).</summary>
    public double TMin { get; private set; } = 20;
    public double TMax { get; private set; } = 100;

    /// <summary>A narrower span for curves that live in a few degrees (coolant: 20–60 instead of 20–100).</summary>
    public void SetRange(double min, double max)
    {
        if (min == TMin && max == TMax || max <= min) return;
        (TMin, TMax) = (min, max);
        Redraw();
    }

    readonly Canvas _canvas = new() { Background = new SolidColorBrush(Colors.Transparent) };
    readonly Path _area = new();
    readonly Polyline _line = new() { StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round };
    readonly List<Handle> _thumbs = [];
    readonly Ellipse _marker = new() { Width = 14, Height = 14, StrokeThickness = 2 };
    readonly Ellipse _markerRing = new() { Width = 14, Height = 14, StrokeThickness = 2 };
    readonly Line _markerDrop = new() { StrokeThickness = 1, StrokeDashArray = [3, 3] };
    readonly SolidColorBrush _hot = new();
    readonly TextBlock _markerText = new() { FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    readonly Smooth _mx = new(6), _my = new(6);
    List<CurvePoint> _points = [new(30, 30), new(80, 100)];
    int _drag = -1;
    bool _hasMarker;

    public event Action<List<CurvePoint>>? PointsChanged;

    public CurveEditor()
    {
        MinHeight = 150;
        Children.Add(_canvas);
        _line.Stroke = Res("Ink"); _markerDrop.Stroke = Res("Strong");
        _area.Fill = Res("Ink"); _area.Opacity = .07;
        _marker.Fill = _markerRing.Stroke = _markerText.Foreground = _hot; _marker.Stroke = Res("Back");
        _markerRing.RenderTransform = new ScaleTransform { CenterX = 7, CenterY = 7 };

        SizeChanged += (_, _) => Redraw();
        _canvas.PointerMoved += OnMove;
        _canvas.PointerReleased += (_, e) => EndDrag(e);
        _canvas.PointerCanceled += (_, e) => EndDrag(e);
        _canvas.DoubleTapped += OnDoubleTap;

        PropertyChangedEventHandler moveMarker = (_, _) => PlaceMarker();
        _mx.PropertyChanged += moveMarker;
        _my.PropertyChanged += moveMarker;

        // Pulsing ring around the live marker.
        var sb = new Storyboard { RepeatBehavior = new(3) }; // to be found by; for ever, it would cost more than the whole 3D view
        foreach (var prop in new[] { "ScaleX", "ScaleY" })
        {
            var a = new DoubleAnimation { From = 1, To = 2.8, Duration = TimeSpan.FromSeconds(1.6), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            Storyboard.SetTarget(a, _markerRing.RenderTransform);
            Storyboard.SetTargetProperty(a, prop);
            sb.Children.Add(a);
        }
        var fade = new DoubleAnimation { From = 0.9, To = 0, Duration = TimeSpan.FromSeconds(1.6) };
        Storyboard.SetTarget(fade, _markerRing);
        Storyboard.SetTargetProperty(fade, "Opacity");
        sb.Children.Add(fade);
        Action pulse = () =>
        {
            if (!Scene.Motion.On) { sb.Stop(); _markerRing.Opacity = 0; return; }
            if (sb.GetCurrentState() == ClockState.Stopped) sb.Begin();
            if (Frames.Visible) sb.Resume(); else sb.Pause();
        };
        Loaded += (_, _) => { pulse(); Frames.VisibleChanged += pulse; Scene.Motion.Changed += pulse; };
        Unloaded += (_, _) => { sb.Stop(); Frames.VisibleChanged -= pulse; Scene.Motion.Changed -= pulse; };
    }

    static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    public void SetPoints(IEnumerable<CurvePoint> points)
    {
        _points = [.. points.OrderBy(p => p.Temp)];
        if (_points.Count < 2) _points = [new(30, 30), new(80, 100)];
        _committed = [.. _points];
        Redraw();
    }

    List<CurvePoint> _committed = [];

    /// <summary>An edit is finished (a drag let go, a point added or removed): report the new points.</summary>
    void Commit()
    {
        if (_points.SequenceEqual(_committed)) return; // a click without a move
        _committed = [.. _points];
        PointsChanged?.Invoke([.. _points]);
    }

    /// <summary>The points now, coolest first.</summary>
    public IReadOnlyList<CurvePoint> Points => _points;

    /// <summary>
    /// Points typed in as numbers (the keyboard way to edit a curve): kept within the graph, whole numbers, coolest
    /// first, one point per temperature. Fewer than two points are refused.
    /// </summary>
    public void SetTypedPoints(IEnumerable<CurvePoint> typed)
    {
        var list = typed
            .Select(p => new CurvePoint(Math.Round(Math.Clamp(p.Temp, TMin, TMax)), Math.Round(Math.Clamp(p.Percent, 0, 100))))
            .GroupBy(p => p.Temp).Select(g => g.Last())
            .OrderBy(p => p.Temp).ToList();
        if (list.Count < 2) return;
        _points = list;
        Redraw();
        Commit();
    }

    /// <summary>Where the curve is now: input temperature and resulting percent.</summary>
    public void SetLive(double? temp, double? percent)
    {
        _hasMarker = temp is not null && percent is not null;
        if (!_hasMarker) { PlaceMarker(); return; }
        if (_mx.Value == 0 && _my.Value == 0) { _mx.Snap(temp!.Value); _my.Snap(percent!.Value); }
        _mx.Target = temp!.Value;
        _my.Target = percent!.Value;
    }

    double W => Math.Max(ActualWidth - Pad * 1.5, 10);
    double H => Math.Max(ActualHeight - Pad * 1.5, 10);
    Point ToScreen(double t, double p) => new(Pad + (t - TMin) / (TMax - TMin) * W, Pad * 0.5 + (1 - p / 100) * H);
    (double t, double p) FromScreen(Point s) => (TMin + (s.X - Pad) / W * (TMax - TMin), (1 - (s.Y - Pad * 0.5) / H) * 100);

    void Redraw()
    {
        if (ActualWidth <= 0 || _points.Count == 0) return;
        _canvas.Children.Clear();
        Brush grid = Res("Rule"), label = Res("Muted");
        bool low = ActualHeight < 230;
        for (int t = (int)TMin; t <= TMax; t += TMax - TMin <= 50 ? 5 : 10)
        {
            var a = ToScreen(t, 0); var b = ToScreen(t, 100);
            _canvas.Children.Add(new Line { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = grid });
            var tb = new TextBlock { Text = $"{t}°", FontSize = 13, Foreground = label };
            Canvas.SetLeft(tb, a.X - 10); Canvas.SetTop(tb, a.Y + 6);
            _canvas.Children.Add(tb);
        }
        for (int p = 0; p <= 100; p += low ? 50 : 25)
        {
            var a = ToScreen(TMin, p); var b = ToScreen(TMax, p);
            _canvas.Children.Add(new Line { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = grid });
            var tb = new TextBlock { Text = $"{p}%", FontSize = 13, Foreground = label };
            Canvas.SetLeft(tb, 0); Canvas.SetTop(tb, a.Y - 9);
            _canvas.Children.Add(tb);
        }

        Shape();
        _canvas.Children.Add(_area);
        _canvas.Children.Add(_line);

        _canvas.Children.Add(_markerDrop);
        _canvas.Children.Add(_markerRing);
        _canvas.Children.Add(_marker);
        _canvas.Children.Add(_markerText);

        _thumbs.Clear();
        for (int i = 0; i < _points.Count; i++)
        {
            var thumb = Thumb(i);
            _thumbs.Add(thumb);
            _canvas.Children.Add(thumb);
        }
        PlaceThumbs();
        PlaceMarker();
    }

    /// <summary>The line and what's under it, from the points as they are now.</summary>
    void Shape()
    {
        // Line spans the whole range: flat before the first and after the last point (that's how it runs).
        var pts = new List<Point> { ToScreen(TMin, _points[0].Percent) };
        pts.AddRange(_points.Select(p => ToScreen(p.Temp, p.Percent)));
        pts.Add(ToScreen(TMax, _points[^1].Percent));
        _line.Points.Clear();
        foreach (var p in pts) _line.Points.Add(p);
        var fig = new PathFigure { StartPoint = ToScreen(TMin, 0), IsClosed = true };
        foreach (var p in pts) fig.Segments.Add(new LineSegment { Point = p });
        fig.Segments.Add(new LineSegment { Point = ToScreen(TMax, 0) });
        _area.Data = new PathGeometry { Figures = { fig } };
    }

    /// <summary>A point, also for the keyboard and screen readers.</summary>
    sealed partial class Handle : ContentControl
    {
        protected override Microsoft.UI.Xaml.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer(this);
    }

    Handle Thumb(int index)
    {
        var e = new Handle
        {
            Content = new Ellipse { Width = 18, Height = 18, Fill = Res("Back"), Stroke = Res("Ink"), StrokeThickness = 2.5 },
            Width = 18, Height = 18, IsTabStop = true, UseSystemFocusVisuals = true, FocusVisualMargin = new(-4), CornerRadius = new(13),
            RenderTransform = new ScaleTransform { CenterX = 9, CenterY = 9 },
        };
        ToolTipService.SetToolTip(e, "Drag to move, right-click to remove");
        e.KeyDown += OnKey;
        e.PointerEntered += (_, _) => { SetCursor(InputSystemCursorShape.SizeAll); Grow(e, 1.4); };
        e.PointerExited += (_, _) => { if (_drag < 0) { SetCursor(InputSystemCursorShape.Arrow); Grow(e, 1); } };
        e.PointerPressed += (_, args) =>
        {
            if (args.GetCurrentPoint(e).Properties.IsRightButtonPressed)
            {
                if (_points.Count > 2) { _points.RemoveAt(_thumbs.IndexOf(e)); Redraw(); Commit(); }
            }
            else
            {
                _drag = _thumbs.IndexOf(e);
                e.Focus(FocusState.Pointer);
                _canvas.CapturePointer(args.Pointer);
            }
            args.Handled = true;
        };
        return e;
    }

    void SetCursor(InputSystemCursorShape shape) => base.ProtectedCursor = InputSystemCursor.Create(shape);

    static void Grow(UIElement e, double s)
    {
        var st = (ScaleTransform)e.RenderTransform;
        var sb = new Storyboard();
        foreach (var prop in new[] { "ScaleX", "ScaleY" })
        {
            var a = new DoubleAnimation { To = s, Duration = TimeSpan.FromMilliseconds(160), EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } };
            Storyboard.SetTarget(a, st);
            Storyboard.SetTargetProperty(a, prop);
            sb.Children.Add(a);
        }
        sb.Begin();
    }

    void PlaceThumbs()
    {
        for (int i = 0; i < _thumbs.Count; i++)
        {
            var s = ToScreen(_points[i].Temp, _points[i].Percent);
            Canvas.SetLeft(_thumbs[i], s.X - 9);
            Canvas.SetTop(_thumbs[i], s.Y - 9);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_thumbs[i], $"Point {i + 1} of {_points.Count}: {_points[i].Temp:0} °C, {_points[i].Percent:0}%");
        }
    }

    void OnMove(object sender, PointerRoutedEventArgs e)
    {
        if (_drag < 0) return;
        var (t, p) = FromScreen(e.GetCurrentPoint(_canvas).Position);
        Move(_drag, t, p);
        ToolTipService.SetToolTip(_thumbs[_drag], $"{_points[_drag].Temp:0} °C, {_points[_drag].Percent:0}%");
    }

    /// <summary>Moves a point, between its neighbours so the curve stays a function of temperature.</summary>
    void Move(int i, double t, double p)
    {
        double lo = i > 0 ? _points[i - 1].Temp + 1 : TMin, hi = i < _points.Count - 1 ? _points[i + 1].Temp - 1 : TMax;
        _points[i] = new(Math.Round(Math.Clamp(t, lo, Math.Max(lo, hi))), Math.Round(Math.Clamp(p, 0, 100)));
        Shape(); PlaceThumbs();
    }

    void OnKey(object sender, KeyRoutedEventArgs e)
    {
        int i = _thumbs.IndexOf((Handle)sender); if (i < 0) return;
        var (t, p) = (_points[i].Temp, _points[i].Percent);
        switch (e.Key)
        {
            case Windows.System.VirtualKey.Left: Move(i, t - 1, p); break;
            case Windows.System.VirtualKey.Right: Move(i, t + 1, p); break;
            case Windows.System.VirtualKey.Up: Move(i, t, p + 1); break;
            case Windows.System.VirtualKey.Down: Move(i, t, p - 1); break;
            case Windows.System.VirtualKey.Delete when _points.Count > 2: _points.RemoveAt(i); Redraw(); _thumbs[Math.Min(i, _thumbs.Count - 1)].Focus(FocusState.Keyboard); break;
            case Windows.System.VirtualKey.Insert:
                double to = i < _points.Count - 1 ? _points[i + 1].Temp : TMax, at = Math.Round((t + to) / 2);
                if (at <= t || at >= to && i < _points.Count - 1) return; // no whole degree between them
                _points.Insert(i + 1, new(at, i < _points.Count - 1 ? Math.Round((p + _points[i + 1].Percent) / 2) : p)); Redraw(); _thumbs[i + 1].Focus(FocusState.Keyboard); break;
            default: return;
        }
        e.Handled = true;
        Commit();
    }

    void EndDrag(PointerRoutedEventArgs e)
    {
        if (_drag < 0) return;
        _drag = -1;
        _canvas.ReleasePointerCapture(e.Pointer);
        SetCursor(InputSystemCursorShape.Arrow);
        Commit();
    }

    void OnDoubleTap(object sender, DoubleTappedRoutedEventArgs e)
    {
        var (t, p) = FromScreen(e.GetPosition(_canvas));
        t = Math.Round(Math.Clamp(t, TMin, TMax));
        if (_points.Any(x => Math.Abs(x.Temp - t) < 1)) return;
        _points.Add(new(t, Math.Round(Math.Clamp(p, 0, 100))));
        _points.Sort((a, b) => a.Temp.CompareTo(b.Temp));
        Redraw();
        Commit();
    }

    void PlaceMarker()
    {
        var vis = _hasMarker ? Visibility.Visible : Visibility.Collapsed;
        _marker.Visibility = _markerRing.Visibility = _markerDrop.Visibility = _markerText.Visibility = vis;
        if (!_hasMarker || ActualWidth <= 0) return;
        var s = ToScreen(Math.Clamp(_mx.Value, TMin, TMax), _my.Value);
        Canvas.SetLeft(_marker, s.X - 7); Canvas.SetTop(_marker, s.Y - 7);
        Canvas.SetLeft(_markerRing, s.X - 7); Canvas.SetTop(_markerRing, s.Y - 7);
        var bottom = ToScreen(_mx.Value, 0);
        _markerDrop.X1 = _markerDrop.X2 = s.X; _markerDrop.Y1 = s.Y; _markerDrop.Y2 = bottom.Y;
        _markerText.Text = $"{_mx.Value:0}°, {_my.Value:0}%";
        _hot.Color = Heat.Of(_mx.Value);
        Canvas.SetLeft(_markerText, Math.Max(Pad, Math.Min(s.X + 14, ActualWidth - 74))); Canvas.SetTop(_markerText, s.Y + 30 > Pad * .5 + H ? s.Y - 30 : s.Y + 6); // under the line, which climbs to the right
    }
}
