namespace RigControl.Core;

/// <summary>
/// The last hour of the overview's readings, one a second, in memory set aside once. A second without a reading is
/// NaN and stays a gap: the PC slept, the sensors were being opened again, or a sensor didn't answer.
/// One thread adds, any thread reads.
/// </summary>
public sealed class SensorHistory
{
    public const int Seconds = 3600, Cpu = 0, Gpu = 1, Liquid = 2, Air = 3, Series = 4;
    const int Size = Seconds + 128; // spare room: a reader at the old end never meets the second being overwritten

    static readonly System.Diagnostics.Stopwatch Fine = System.Diagnostics.Stopwatch.StartNew();
    static double _offset = Environment.TickCount64 / 1000.0 - Fine.Elapsed.TotalSeconds;
    /// <summary>The clock the seconds are of: Windows' own, sleep included, but smooth between its ticks.</summary>
    public static double Now
    {
        get
        {
            double fine = Fine.Elapsed.TotalSeconds, coarse = Environment.TickCount64 / 1000.0;
            if (Math.Abs(fine + _offset - coarse) > 0.1) _offset = coarse - fine;
            return fine + _offset;
        }
    }

    readonly float[][] _values = [.. Enumerable.Range(0, Series).Select(_ => { var a = new float[Size]; Array.Fill(a, float.NaN); return a; })];
    long _last = -1, _first = -1;

    /// <summary>The newest second recorded, or -1. Seconds are of any clock that never goes back and runs on while the PC sleeps.</summary>
    public long Last => Volatile.Read(ref _last);
    /// <summary>The first second ever recorded, or -1.</summary>
    public long First => Volatile.Read(ref _first);

    /// <summary>Records one second's readings (null = no reading); seconds skipped since the last call become gaps.</summary>
    public void Add(long second, params ReadOnlySpan<double?> readings)
    {
        long last = _last;
        if (second < last || second < 0) return;
        if (last >= 0)
            for (long s = Math.Max(last + 1, second - Size + 1); s < second; s++)
                foreach (var a in _values) a[s % Size] = float.NaN;
        for (int k = 0; k < Series; k++) _values[k][second % Size] = k < readings.Length && readings[k] is double v ? (float)v : float.NaN;
        if (last < 0) Volatile.Write(ref _first, second);
        Volatile.Write(ref _last, second);
    }

    /// <summary>The reading at a second, or NaN: nothing recorded, or too long ago.</summary>
    public float At(int series, long second)
    {
        long last = Last;
        return second < 0 || second > last || second <= last - Size + 64 ? float.NaN : _values[series][second % Size];
    }

    /// <summary>Averages of <paramref name="per"/> seconds each, from <paramref name="first"/> on; NaN where none of them has a reading.</summary>
    public void Columns(int series, long first, int per, Span<float> into)
    {
        for (int i = 0; i < into.Length; i++)
        {
            float sum = 0; int n = 0;
            for (long s = first + (long)i * per, end = s + per; s < end; s++) if (At(series, s) is var v && !float.IsNaN(v)) { sum += v; n++; }
            into[i] = n > 0 ? sum / n : float.NaN;
        }
    }

    /// <summary>The lowest and highest of the newest seconds, or null with no reading among them.</summary>
    public (float Lo, float Hi)? Range(int series, int seconds)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (long s = Last, end = s - Math.Min(seconds, Seconds); s > end; s--) if (At(series, s) is var v && !float.IsNaN(v)) { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
        return lo <= hi ? (lo, hi) : null;
    }
}

/// <summary>How often the 3D view draws: a whole number of screen refreshes per frame, or the motion would stutter.</summary>
public static class FramePacing
{
    /// <summary>
    /// Refreshes per frame. Touched (the pointer moves, the camera travels): every one. Otherwise 48 to 80 frames a
    /// second where the screen allows it (165 Hz: 55, 144: 48, 60: 60), and about 30 while another window has the focus.
    /// </summary>
    public static int Refreshes(double hz, bool touched, bool focused)
    {
        if (hz < 1) return 1;
        if (!focused) return Math.Max(1, (int)Math.Ceiling(hz / 30 - 0.01));
        if (touched) return 1;
        int n = Math.Max(1, (int)Math.Ceiling(hz / 60 - .01));
        return n > 1 && hz / n < 48 ? n - 1 : n; // 90 Hz: 90 rather than 45
    }
}
