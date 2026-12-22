namespace RigControl.Core;

/// <summary>What a small black-and-white screen (128 × 40) needs worked out: dots for greys, which frame of an animation, how far long text has moved.</summary>
public static class ScreenFrames
{
    static readonly byte[] Bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

    /// <summary>Greys as dots in a fixed pattern, which doesn't crawl from one frame to the next. Pure black and white stay as they are.</summary>
    public static bool[] Dots(byte[] grey, int width) => [.. grey.Select((g, i) => g > (Bayer[i / width % 4 * 4 + i % width % 4] + 0.5) * 255 / 16)];

    /// <summary>The frame an endlessly repeating animation is at, by each frame's time in ms.</summary>
    public static int FrameAt(int[] delays, long ms)
    {
        ms %= Math.Max(1, delays.Sum(d => (long)d));
        int i = 0;
        while (i < delays.Length - 1 && ms >= delays[i]) ms -= delays[i++];
        return i;
    }

    public const int Gap = 30;
    /// <summary>How many pixels a text too wide for its room has moved left: it rests, then runs through once, and starts over behind a gap.</summary>
    public static int Scrolled(double width, double room, long ms)
    {
        if (width <= room) return 0;
        const int rest = 2000, pixelsPerSecond = 30;
        double run = width + Gap;
        return (int)Math.Max(0, (ms % (rest + (long)(run / pixelsPerSecond * 1000)) - rest) * pixelsPerSecond / 1000.0);
    }

    /// <summary>Where a track is now: players only report it now and then, so the time since is added while it plays.</summary>
    public static TimeSpan Position(TimeSpan reported, DateTimeOffset at, DateTimeOffset now, bool playing, double rate, TimeSpan length)
    {
        var since = now - at;
        if (playing && since > TimeSpan.Zero && since < TimeSpan.FromDays(1)) reported += since * rate; // some never say when
        return reported < TimeSpan.Zero ? TimeSpan.Zero : reported > length ? length : reported;
    }
}
