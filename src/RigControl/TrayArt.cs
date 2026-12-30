using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace RigControl;

/// <summary>
/// Draws the live tray icon: a rounded tile with a number (a temperature or the airflow), coloured by how hot it is. The same tile as the logo's (tools/make-icon.py).
/// Drawn at the tray's real pixel size for the current DPI, so it stays sharp at every scale.
/// </summary>
static class TrayArt
{
    static Icon? _last;
    static IntPtr _lastHandle;

    /// <summary>Tile colour: charcoal while cool (and for the airflow), amber when warm, red when hot.</summary>
    public static Color ColorFor(double value, bool isTemperature) =>
        !isTemperature || value < 60 ? Color.FromArgb(38, 40, 43)
        : value < 80 ? Color.FromArgb(255, 176, 58)
        : Color.FromArgb(208, 38, 48);

    /// <summary>The tray's icon size in pixels at the current scale.</summary>
    public static int Size => Math.Max(16, GetSystemMetricsForDpi(SM_CXSMICON, GetDpiForSystem()));

    /// <summary>An icon with <paramref name="text"/> (one to three characters) on a tile. Frees the previous one.</summary>
    public static Icon Render(string text, Color tile)
    {
        int size = Size;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            float r = size * 0.22f;
            using (var path = RoundedRect(new RectangleF(0, 0, size, size), r))
            using (var fill = new SolidBrush(tile))
                g.FillPath(fill, path);
            using (var path = RoundedRect(new RectangleF(.5f, .5f, size - 1, size - 1), r)) // an edge, so that it stands out on a dark taskbar and a light one
            using (var edge = new Pen(tile.GetBrightness() < .3f ? Color.FromArgb(110, 114, 120) : Color.FromArgb(70, 0, 0, 0)))
                g.DrawPath(edge, path);
            // As big as fits: three digits ("100") get a smaller font than two.
            float em = size * (text.Length >= 3 ? 0.50f : 0.70f);
            using var font = new Font("Segoe UI", em, FontStyle.Bold, GraphicsUnit.Pixel);
            using var ink = new SolidBrush(tile.GetBrightness() > .55f ? Color.FromArgb(20, 21, 23) : Color.White);
            var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(text, font, ink, new RectangleF(-size * 0.05f, size * 0.02f, size * 1.1f, size), fmt);
        }
        var handle = bmp.GetHicon();
        var icon = Icon.FromHandle(handle);
        // Icon.FromHandle doesn't own the handle: free the previous one ourselves.
        var oldIcon = _last;
        var oldHandle = _lastHandle;
        _last = icon;
        _lastHandle = handle;
        oldIcon?.Dispose();
        if (oldHandle != IntPtr.Zero) DestroyIcon(oldHandle);
        return icon;
    }

    static GraphicsPath RoundedRect(RectangleF b, float r)
    {
        var p = new GraphicsPath();
        float d = r * 2;
        p.AddArc(b.X, b.Y, d, d, 180, 90);
        p.AddArc(b.Right - d, b.Y, d, d, 270, 90);
        p.AddArc(b.Right - d, b.Bottom - d, d, d, 0, 90);
        p.AddArc(b.X, b.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>The tray menu follows Windows' dark mode. It's Windows' own menu, which otherwise stays light.</summary>
    public static void DarkMenus()
    {
        // ponytail: no documented call for this; these two (uxtheme 135 and 136, since Windows 10 1903) are what Windows' own programs use. Without them the menu is light.
        try { SetPreferredAppMode(1); FlushMenuThemes(); } catch (EntryPointNotFoundException) { }
    }
    [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode); // 1: dark when Windows is
    [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();

    const int SM_CXSMICON = 49;
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr hIcon);
}
