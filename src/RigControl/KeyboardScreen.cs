using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using RigControl.Core;
using Windows.Media.Control;

namespace RigControl;

/// <summary>What Windows says is playing, whichever app plays it. Asked about once a second, and only while something shows it.</summary>
static class NowPlaying
{
    public sealed record Track(string Title, string Artist, bool Playing, TimeSpan At, DateTimeOffset Reported, double Rate, TimeSpan Length)
    {
        public TimeSpan Position => ScreenFrames.Position(At, Reported, DateTimeOffset.Now, Playing, Rate, Length);
    }

    static GlobalSystemMediaTransportControlsSessionManager? _manager;
    static volatile Track? _now;
    static long _asked = -1000;
    static int _asking;

    /// <summary>The track as last reported (null: nothing is open that plays).</summary>
    public static Track? Now
    {
        get
        {
            if (Environment.TickCount64 - Volatile.Read(ref _asked) >= 1000 && Interlocked.Exchange(ref _asking, 1) == 0) _ = Ask();
            return _now;
        }
    }

    static async Task Ask()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            static bool Plays(GlobalSystemMediaTransportControlsSession s) => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var session = _manager.GetSessions().FirstOrDefault(Plays) ?? _manager.GetCurrentSession();
            if (session is null) { _now = null; return; }
            var about = await session.TryGetMediaPropertiesAsync();
            var time = session.GetTimelineProperties();
            _now = string.IsNullOrWhiteSpace(about?.Title) ? null
                : new(about.Title.Trim(), (string.IsNullOrWhiteSpace(about.Artist) ? about.AlbumArtist : about.Artist)?.Trim() ?? "", Plays(session),
                    time.Position - time.StartTime, time.LastUpdatedTime, session.GetPlaybackInfo()?.PlaybackRate ?? 1, time.EndTime - time.StartTime);
        }
        catch { _now = null; } // the player closed while it was asked
        finally
        {
            Volatile.Write(ref _asked, Environment.TickCount64);
            Volatile.Write(ref _asking, 0);
        }
    }
}

/// <summary>Draws a keyboard's 128 × 40 screen: row by row, true for a lit pixel.</summary>
static class KeyboardScreen
{
    const int W = 128, H = 40;

    /// <summary>In a drawing, while the keyboard shows its own: RigControl can't know what that is, so only a frame.</summary>
    public static readonly bool[] Idle = [.. Enumerable.Range(0, W * H).Select(i => (i % W, i / W) is var (x, y) && x is >= 3 and < W - 3 && y is >= 3 and < H - 3 && (x is 3 or W - 4 || y is 3 or H - 4))];

    /// <summary>Two lines of text.</summary>
    public static bool[] Text(string top, string bottom) => Draw(g =>
    {
        using var font = new Font("Segoe UI", 17, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fmt = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(top, font, Brushes.White, new RectangleF(0, 0, W, 21), fmt);
        g.DrawString(bottom, font, Brushes.White, new RectangleF(0, 20, W, 21), fmt);
    });

    static string _title = "";
    static long _since;

    /// <summary>Title and artist, long ones moving along, and how far it is.</summary>
    public static bool[] Media(NowPlaying.Track t)
    {
        if (_title != t.Title + t.Artist) (_title, _since) = (t.Title + t.Artist, Environment.TickCount64);
        return Media(t, Environment.TickCount64 - _since);
    }

    internal static bool[] Media(NowPlaying.Track t, long shownMs) => Draw(g =>
    {
        using var title = new Font("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 11, GraphicsUnit.Pixel);
        using var fmt = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces };
        float Width(string s, Font f) => g.MeasureString(s, f, 10000, fmt).Width;
        void Line(string s, Font f, float y)
        {
            float width = Width(s, f);
            int moved = ScreenFrames.Scrolled(width, W, shownMs);
            g.DrawString(s, f, Brushes.White, width <= W ? (int)(W - width) / 2 : -moved, y, fmt);
            if (width > W) g.DrawString(s, f, Brushes.White, (int)width + ScreenFrames.Gap - moved, y, fmt);
        }
        static string Time(TimeSpan x) => x.TotalHours >= 1 ? x.ToString(@"h\:mm\:ss") : x.ToString(@"m\:ss");

        Line(t.Title, title, -2);
        Line(t.Artist, small, 13);
        if (t.Length <= TimeSpan.Zero) { Line(t.Playing ? "" : "Paused", small, 26); return; } // a live stream, or a player that doesn't say
        string at = t.Playing ? Time(t.Position) : "Paused", all = Time(t.Length);
        int left = (int)Width(at, small) + 5, right = W - (int)Width(all, small) - 5;
        g.DrawString(at, small, Brushes.White, 0, 26, fmt);
        g.DrawString(all, small, Brushes.White, right + 4, 26, fmt);
        g.DrawRectangle(Pens.White, left, 32, right - left - 1, 4);
        g.FillRectangle(Brushes.White, left, 32, (int)((right - left) * (t.Position / t.Length)), 4);
    });

    // ---- a picture or GIF of the user's

    /// <summary>RigControl's own copy of it, so it stays when the original is moved.</summary>
    static string File => Path.Combine(AppConfig.Folder, "keyboard-screen.img");
    const int MostFrames = 2000;
    static readonly object _loading = new();
    static (bool[][] frames, int[] delays)? _picture;
    static bool _looked;

    /// <summary>Takes a new picture; throws when it isn't one Windows can read, and keeps the old one then.</summary>
    public static void SetPicture(string path)
    {
        var picture = Load(path);
        lock (_loading)
        {
            Directory.CreateDirectory(AppConfig.Folder);
            System.IO.File.Copy(path, File, true);
            (_picture, _looked) = (picture, true);
        }
    }

    public static bool[] Picture()
    {
        lock (_loading)
        {
            if (!_looked)
            {
                _looked = true;
                try { if (System.IO.File.Exists(File)) _picture = Load(File); }
                catch (Exception e) { AppConfig.Log?.Invoke($"keyboard screen: {e.Message}"); }
            }
            return _picture is var (frames, delays) ? frames[ScreenFrames.FrameAt(delays, Environment.TickCount64)] : Text("No picture", "chosen yet");
        }
    }

    internal static (bool[][] frames, int[] delays) Load(string path)
    {
        using var stream = new MemoryStream(System.IO.File.ReadAllBytes(path)); // the file itself isn't kept open
        using var image = Image.FromStream(stream);
        bool moves = image.RawFormat.Equals(ImageFormat.Gif);
        int count = moves ? Math.Min(MostFrames, image.GetFrameCount(FrameDimension.Time)) : 1;
        const int frameDelay = 0x5100; // four bytes each, in hundredths of a second
        var times = count > 1 && image.PropertyIdList.Contains(frameDelay) ? image.GetPropertyItem(frameDelay)?.Value : null;
        var frames = new bool[count][];
        var delays = new int[count];
        // As big as fits, the whole picture showing.
        float scale = Math.Min((float)W / image.Width, (float)H / image.Height), w = image.Width * scale, h = image.Height * scale;
        for (int i = 0; i < count; i++)
        {
            if (count > 1) image.SelectActiveFrame(FrameDimension.Time, i);
            int delay = times is not null && times.Length >= i * 4 + 4 ? BitConverter.ToInt32(times, i * 4) * 10 : 0;
            delays[i] = delay is > 10 and < 600_000 ? delay : 100; // as browsers take "as fast as possible"
            frames[i] = Draw(g =>
            {
                g.InterpolationMode = scale == 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(image, (W - w) / 2, (H - h) / 2, w, h);
            });
        }
        return (frames, delays);
    }

    static bool[] Draw(Action<Graphics> draw)
    {
        using var bmp = new Bitmap(W, H, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
            g.Clear(Color.Black);
            draw(g);
        }
        var data = bmp.LockBits(new(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        var bytes = new byte[W * H * 4]; // 32-bit rows have no padding
        try { Marshal.Copy(data.Scan0, bytes, 0, bytes.Length); }
        finally { bmp.UnlockBits(data); }
        return ScreenFrames.Dots([.. Enumerable.Range(0, W * H).Select(i => (byte)((bytes[i * 4] * 29 + bytes[i * 4 + 1] * 150 + bytes[i * 4 + 2] * 77) >> 8))], W);
    }
}
