using System.Numerics;
using System.Runtime.InteropServices;
using RigControl.Core;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct3D11;
using Vortice.DirectWrite;
using Vortice.DXGI;

namespace RigControl.Scene;

[StructLayout(LayoutKind.Sequential)]
public struct FlatVertex { public Vector2 Pos, Uv; public uint Color; public float Kind; }

/// <summary>A damped spring: it can be sent elsewhere at any moment and keeps its speed; the frame rate doesn't matter.</summary>
public struct Spring(float x, float k, float c)
{
    public float X = x, Target = x, V;
    public readonly bool Still => MathF.Abs(Target - X) < .0005f && MathF.Abs(V) < .0005f;
    public float Step(float dt, bool calm)
    {
        if (calm) { X = Target; V = 0; return X; }
        if (Still || dt <= 0) return X;
        int n = (int)MathF.Ceiling(dt / .008f); float h = dt / n;
        while (n-- > 0) { V += (k * (Target - X) - c * V) * h; X += V * h; }
        return X;
    }
}

/// <summary>The view's colours, as 0xRRGGBB. High contrast swaps them for the ones chosen in Windows.</summary>
public sealed record Palette(int Back, int Ink, int Muted, int Band, int Grid, int Area, int[] Series)
{
    public static readonly Palette Normal = new(0x1a1b1d, 0xf3f2ee, 0xb3b2ab, 0x222326, 0x34363a, 0x3b3d41, [0xff8a5c, 0xf3d56b, 0x79c4ea, 0xb3b2ab]);
}

/// <summary>Everything flat (history, leader lines, chart text) goes into one reused vertex array and one draw call.
/// Text comes from a small glyph texture drawn once by DirectWrite. All coordinates are dips.</summary>
public sealed class Flat
{
    public const int MaxQuads = 6000;
    public readonly FlatVertex[] V = new FlatVertex[MaxQuads * 4];
    public int Quads; public float Scale = 1;
    const int Cell = 40, Cols = 32, First = 32, Last = 0xB1; // through the degree sign
    readonly float[][] _adv = [new float[256], new float[256]];
    float _cellDip, _u, _v;

    public static uint Rgb(int rgb, float a = 1) => (uint)((rgb >> 16 & 255) | (rgb & 0xff00) | (rgb & 255) << 16 | (int)(Math.Clamp(a, 0, 1) * 255) << 24);

    void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, uint col, float kind)
    {
        if (Quads >= MaxQuads) return;
        int i = Quads++ * 4;
        V[i] = new() { Pos = a, Uv = ua, Color = col, Kind = kind }; V[i + 1] = new() { Pos = b, Uv = ub, Color = col, Kind = kind };
        V[i + 2] = new() { Pos = c, Uv = uc, Color = col, Kind = kind }; V[i + 3] = new() { Pos = d, Uv = ud, Color = col, Kind = kind };
    }
    public void Rect(float x0, float y0, float x1, float y1, uint col) => Quad(new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1), default, default, default, default, col, 0);
    public void Fade(float x0, float y0, float x1, float y1, uint top, uint bottom) { Rect(x0, y0, x1, y1, top); V[Quads * 4 - 1].Color = V[Quads * 4 - 2].Color = bottom; }
    public void Below(Vector2 a, Vector2 b, float y, uint col) => Quad(a, b, new(b.X, y), new(a.X, y), default, default, default, default, col, 0);
    public void Dot(Vector2 p, float r, uint col)
    {
        float e = r + 1 / Scale, u = e * Scale;
        Quad(p + new Vector2(-e, -e), p + new Vector2(e, -e), p + new Vector2(e, e), p + new Vector2(-e, e), new(-u, -u), new(u, -u), new(u, u), new(-u, u), col, 10 + r * Scale);
    }
    /// <summary>A line through the points with mitred joins; each point has one normal, so neighbours meet exactly.</summary>
    public void Line(ReadOnlySpan<Vector2> p, float width, uint col)
    {
        if (p.Length < 2) return;
        float hw = width / 2 * Scale, e = width / 2 + 1 / Scale, u = e * Scale; Vector2 prev = default;
        for (int i = 0; i < p.Length; i++)
        {
            var d0 = i > 0 ? Dir(p[i - 1], p[i]) : Dir(p[0], p[1]); var d1 = i < p.Length - 1 ? Dir(p[i], p[i + 1]) : d0;
            var m = d0 + d1; m = m.LengthSquared() < 1e-6f ? d0 : Vector2.Normalize(m);
            var n = new Vector2(-m.Y, m.X) * (e / Math.Max(.5f, Vector2.Dot(m, d0)));
            if (i > 0) Quad(p[i - 1] - prev, p[i] - n, p[i] + n, p[i - 1] + prev, new(-u, hw), new(-u, hw), new(u, hw), new(u, hw), col, 1);
            prev = n;
        }
    }
    static Vector2 Dir(Vector2 a, Vector2 b) { var d = b - a; var l = d.Length(); return l < 1e-5f ? Vector2.UnitX : d / l; }

    public float Measure(string s, int font = 0) { float w = 0; foreach (var c in s) w += _adv[font][c & 255]; return w; }
    /// <summary>align 0 left, .5 centre, 1 right; y is the middle of the line. Returns the x after the text. Latin-1 only.</summary>
    public float Text(string s, float x, float y, uint col, float align = 0, int font = 0)
    {
        x = MathF.Round((x - Measure(s, font) * align) * Scale) / Scale; y = MathF.Round((y - _cellDip / 2) * Scale) / Scale;
        foreach (var ch in s)
        {
            int c = Math.Clamp(ch, (char)First, (char)(Last - 1)), k = c - First + font * 160; float u = k % Cols * _u, v = k / Cols * _v, pad = 4 / Scale, cell = _cellDip;
            if (c != ' ') Quad(new(x - pad, y), new(x - pad + cell, y), new(x - pad + cell, y + cell), new(x - pad, y + cell), new(u, v), new(u + _u, v), new(u + _u, v + _v), new(u, v + _v), col, 2);
            x += _adv[font][c];
        }
        return x;
    }

    public ID3D11ShaderResourceView BuildAtlas(ID3D11Device device, float scale)
    {
        Scale = scale; int cell = (int)MathF.Ceiling(Cell * MathF.Max(1, scale) / 1.25f), w = cell * Cols, h = cell * 10;
        _cellDip = cell / scale; _u = 1f / Cols; _v = 1f / 10;
        using var tex = device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
        using var surface = tex.QueryInterface<IDXGISurface>(); using var dxgi = device.QueryInterface<IDXGIDevice>();
        using var factory = D2D1.D2D1CreateFactory<ID2D1Factory1>(); using var d2d = factory.CreateDevice(dxgi); using var dc = d2d.CreateDeviceContext(DeviceContextOptions.None);
        using var target = dc.CreateBitmapFromDxgiSurface(surface, new BitmapProperties1(new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target | BitmapOptions.CannotDraw));
        using var dw = DWrite.DWriteCreateFactory<IDWriteFactory>(); using var brush = dc.CreateSolidColorBrush(new Vortice.Mathematics.Color4(1, 1, 1, 1));
        dc.Target = target; dc.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale; dc.BeginDraw(); dc.Clear(new Vortice.Mathematics.Color4(0, 0, 0, 0));
        for (int f = 0; f < 2; f++)
        {
            using var format = dw.CreateTextFormat("Segoe UI Variable Text", f == 0 ? FontWeight.Normal : FontWeight.SemiBold, Vortice.DirectWrite.FontStyle.Normal, (f == 0 ? 13 : 14) * scale);
            for (int c = First; c < Last; c++)
            {
                using var layout = dw.CreateTextLayout(((char)c).ToString(), format, cell * 2, cell);
                _adv[f][c] = layout.Metrics.WidthIncludingTrailingWhitespace / scale;
                int k = c - First + f * 160; dc.DrawTextLayout(new Vector2(k % Cols * cell + 4, k / Cols * cell + MathF.Round((cell - layout.Metrics.Height) / 2)), layout, brush);
            }
        }
        dc.EndDraw(); dc.Target = null;
        return device.CreateShaderResourceView(tex);
    }
}

/// <summary>Where the history band is and what it shows. The UI hands over a new one whenever that changes.</summary>
/// <param name="Span">0, 1, 2: 3 minutes, 15 minutes, an hour.</param>
/// <param name="Shown">Which of CPU, GPU, liquid and airflow this PC has.</param>
public sealed record BandView(SensorHistory History, float Top, float Bottom, int Span, bool[] Shown, bool Visible);

/// <summary>Draws the history band. Points sit on fixed clock times, so the lines slide instead of shimmering, and time
/// without a reading stays empty.</summary>
public sealed class Band
{
    const float Edge = 44, Axis = 40, Tags = 104;
    /// <summary>The right end is this many seconds ago, so the newest second is always there to slide towards.</summary>
    public const double Lag = 2;
    const int Bridge = 3; // seconds a line may cross without a reading: a late timer, not a gap
    const int Most = 640;
    public static readonly int[] Spans = [180, 900, 3600];
    static readonly string[] Names = ["CPU ", "GPU ", "Liquid ", "Airflow "];
    static readonly string[] Deg = [.. Enumerable.Range(0, 151).Select(i => i + "°")], Pct = [.. Enumerable.Range(0, 151).Select(i => i + "%")], Ago = [.. Enumerable.Range(0, 61).Select(i => i + " min ago")];
    static readonly int[][] Marks = [[3, 2, 1], [15, 10, 5], [60, 45, 30, 15]];

    Spring _span = new(MathF.Log(180), 90, 19), _lo = new(20, 60, 15), _hi = new(80, 60, 15);
    readonly float[][] _col = [new float[Most], new float[Most], new float[Most], new float[Most]];
    readonly Vector2[] _p = new Vector2[Most + 4]; readonly float[] _tagY = new float[3]; readonly int[] _order = [0, 1, 2];
    long _first = -1, _read = -1; int _per, _count; bool _fresh = true;

    public bool Moving => MathF.Abs(_span.Target - _span.X) > .003f || MathF.Abs(_lo.Target - _lo.X) > .1f || MathF.Abs(_hi.Target - _hi.X) > .1f;

    /// <summary>How long ago a place across the band is, or -1 outside the chart.</summary>
    public static double AgoAt(float x, float width, int span)
    {
        float left = Edge + Axis, right = width - Edge - Tags;
        return x < left || x > right || right <= left ? -1 : (right - x) / (right - left) * Spans[span] + Lag;
    }

    static string At(string[] a, float v) => a[Math.Clamp((int)MathF.Round(v), 0, 150)];

    public void Draw(Flat g, Palette c, BandView view, float dt, bool calm, float W, float mouseX, float mouseY)
    {
        g.Rect(0, view.Top, W, view.Bottom, Flat.Rgb(c.Band));
        var data = view.History; double now = SensorHistory.Now - Lag;
        float left = Edge + Axis, right = W - Edge - Tags, T = view.Top + 58, airB = view.Bottom - 24, airT = airB - 34, B = airT - 14; if (right - left < 200 || B - T < 20) return;
        _span.Target = MathF.Log(Spans[view.Span]); if (_fresh) _span.X = _span.Target; _span.Step(dt, calm);
        double span = Math.Exp(_span.X), start = now - span; float w = right - left;
        float X(double t) => right - (float)((now - t) / span * w);

        // whole columns of 1, 3 or 10 seconds, read again only when a new second is there
        int per = span <= 400 ? 1 : span <= 1500 ? 3 : 10; long first = (long)Math.Floor(start / per) - 1;
        if (_read != data.Last || _per != per || _first != first)
        {
            _count = Math.Min(Most, (int)((data.Last + 1) / per - first)); _per = per; _first = first; _read = data.Last;
            for (int k = 0; k < 4; k++) if (_count > 0) data.Columns(k, first * per, per, _col[k].AsSpan(0, _count));
        }
        float lo = 999, hi = -999;
        for (int k = 0; k < 3; k++) if (view.Shown[k]) for (int i = 0; i < _count; i++) { float v = _col[k][i]; if (v < lo) lo = v; if (v > hi) hi = v; }
        if (lo > hi) (lo, hi) = (30, 60);
        _lo.Target = MathF.Floor((lo - 1) / 10) * 10; _hi.Target = Math.Max(_lo.Target + 40, MathF.Ceiling((hi + 1) / 10) * 10);
        if (_fresh) { _lo.X = _lo.Target; _hi.X = _hi.Target; _fresh = data.Last < 0; }
        _lo.Step(dt, calm); _hi.Step(dt, calm);
        float Y(float v) => float.Lerp(B, T, (v - _lo.X) / (_hi.X - _lo.X)); float A(float v) => float.Lerp(airB, airT, v / 100);
        uint grid = Flat.Rgb(c.Grid), muted = Flat.Rgb(c.Muted);

        int gap = (_hi.Target - _lo.Target) / (B - T) > .55f ? 20 : 10; // lines stay 18 dips apart
        for (int v = (int)MathF.Ceiling(_lo.X / gap - .01f) * gap; v <= _hi.X + .1f; v += gap) { float y = MathF.Round(Y(v)); g.Rect(left, y, right, y + 1, grid); g.Text(Deg[Math.Clamp(v, 0, 150)], left - 9, y, muted, 1); }
        g.Rect(left, airB, right, airB + 1, grid);
        var marks = Marks[view.Span]; float textY = view.Bottom - 9;
        for (int i = 0; i < marks.Length; i++) { float x = X(now - marks[i] * 60); if (x >= left - 2) g.Text(Ago[marks[i]], x, textY, muted, i == 0 ? 0 : .5f); }
        g.Text("Now", right, textY, muted, 1);
        if (data.First < 0 || X(data.First) - left > 170) g.Text("Not recorded", left + 12, T + 8, muted);

        if (view.Shown[3]) Series(3, true);
        for (int k = 2; k >= 0; k--) if (view.Shown[k]) Series(k, false);

        void Series(int k, bool area)
        {
            int n = 0; double lastT = -1e9; float lastV = 0; uint col = Flat.Rgb(c.Series[k]), fill = Flat.Rgb(c.Area); double most = Math.Max(Bridge, per);
            void Flush()
            {
                if (area) for (int i = 1; i < n; i++) g.Below(_p[i - 1], _p[i], airB, fill);
                if (n == 1) g.Dot(_p[0], 1.5f, col); else g.Line(_p.AsSpan(0, n), area ? 1.5f : 2.25f, col);
                n = 0;
            }
            void Point(double t, float v)
            {
                if (float.IsNaN(v)) return;
                if (t - lastT > most + .01) Flush();
                else if (lastT < start && t >= start) _p[n++] = new(left, Place(float.Lerp(lastV, v, (float)((start - lastT) / (t - lastT)))));
                if (t >= start && n < _p.Length) _p[n++] = new(X(t), Place(v));
                lastT = t; lastV = v;
            }
            float Place(float v) => area ? A(v) : Y(v);
            for (int i = 0; i < _count; i++) { double t = (_first + i) * per + per / 2.0; if (t >= now) break; Point(t, _col[k][i]); }
            float end = Value(data, k, now); if (!float.IsNaN(end) && n > 0 && now - lastT <= per + most) { most = per + most; Point(now, end); }
            Flush();
        }

        bool on = mouseX >= left && mouseX <= right && mouseY >= view.Top + 40 && mouseY <= view.Bottom;
        double when = on ? now - (right - mouseX) / w * span : now;
        if (on) { float x = MathF.Round(mouseX); g.Rect(x, T, x + 1, airB, muted); }
        for (int k = 0; k < 4; k++)
        {
            if (!view.Shown[k] || Value(data, k, when, per) is var v && float.IsNaN(v)) continue;
            var p = new Vector2(on ? mouseX : right, k == 3 ? A(v) : Y(v)); g.Dot(p, 5.5f, Flat.Rgb(c.Band)); g.Dot(p, 3.75f, Flat.Rgb(c.Series[k]));
        }

        // the names at the right end, pushed apart when values are close
        int count = 0; for (int k = 0; k < 3; k++) if (view.Shown[k] && Value(data, k, now) is var v && !float.IsNaN(v)) { _tagY[k] = Y(v); _order[count++] = k; }
        for (int i = 1; i < count; i++) for (int j = i; j > 0 && _tagY[_order[j]] < _tagY[_order[j - 1]]; j--) (_order[j], _order[j - 1]) = (_order[j - 1], _order[j]);
        for (int i = 1; i < count; i++) _tagY[_order[i]] = Math.Max(_tagY[_order[i]], _tagY[_order[i - 1]] + 17);
        if (count > 0) _tagY[_order[count - 1]] = Math.Min(_tagY[_order[count - 1]], B); for (int i = count - 2; i >= 0; i--) _tagY[_order[i]] = Math.Min(_tagY[_order[i]], _tagY[_order[i + 1]] - 17);
        for (int i = 0; i < count; i++) { int k = _order[i]; uint col = Flat.Rgb(c.Series[k]); g.Text(At(Deg, Value(data, k, now)), g.Text(Names[k], right + 14, _tagY[k], col, 0, 1), _tagY[k], col, 0, 1); }
        if (view.Shown[3] && Value(data, 3, now) is var air && !float.IsNaN(air)) { float ay = Math.Clamp(A(air), airT + 4, airB - 8); g.Text(At(Pct, air), g.Text(Names[3], right + 14, ay, muted, 0, 1), ay, muted, 0, 1); }
    }

    /// <summary>The reading at a moment, between its two seconds; across a bridge the nearest one; NaN in a gap.</summary>
    /// <param name="near">How many seconds away a reading may be: a dip across covers that many on a long span.</param>
    public static float Value(SensorHistory h, int series, double t, int near = 1)
    {
        long s = (long)Math.Floor(t); float a = h.At(series, s), b = h.At(series, s + 1);
        if (!float.IsNaN(a) && !float.IsNaN(b)) return float.Lerp(a, b, (float)(t - s));
        for (int d = 0; d <= Math.Max(1, near / 2); d++) { if (h.At(series, s - d) is var x && !float.IsNaN(x)) return x; if (h.At(series, s + d) is var y && !float.IsNaN(y)) return y; }
        return float.NaN;
    }
}
