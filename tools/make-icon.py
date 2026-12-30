"""Draws RigControl's icon, a case fan with a lit ring, into src/RigControl/Assets (RigControl.ico and .png).

Every size is drawn on its own: small ones get fewer blades, a thicker ring and edges on whole pixels.
Needs Pillow. `make-icon.py preview.png` also draws the small sizes enlarged, on a dark and a light taskbar.
"""
import io, math, struct, sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

FRAME, EDGE, RING, BLADE, WELL = (38, 40, 43), (92, 96, 102), (255, 176, 58), (244, 245, 246), (20, 21, 23)
# size: ring's outer edge (from the icon's edge), ring thickness, blades, hub's radius, gap between ring and blades; all in pixels
SMALL = {16: (1, 2, 3, 1.5, .4), 20: (1, 2, 5, 1.4, .5), 24: (2, 2, 5, 1.7, .8), 32: (3, 3, 5, 2.6, 1), 40: (4, 3, 5, 3.2, 1.5), 48: (5, 4, 5, 4, 1.5)}
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]


def blade(cx, cy, r0, r1, at, wide, sweep):
    """A fan blade: narrow at the hub, wide and swept at its tip."""
    lead, trail = [], []
    for i in range(33):
        t = i / 32
        r, turn, half = r0 + (r1 - r0) * t, at + sweep * t, wide * (.42 + .58 * t ** .8) / 2
        lead.append((cx + r * math.cos(turn + half), cy + r * math.sin(turn + half)))
        trail.append((cx + r * math.cos(turn - half), cy + r * math.sin(turn - half)))
    tip = [(cx + r1 * math.cos(at + sweep + wide / 2 - wide * i / 24), cy + r1 * math.sin(at + sweep + wide / 2 - wide * i / 24)) for i in range(25)]
    return lead + tip + trail[::-1]


def draw(size):
    k = 16 if size <= 64 else 6
    n = size * k
    inset, thick, blades, hub, gap = SMALL.get(size) or (size * .105, size * .062, 7, size * .085, size * .03)
    im = Image.new("RGBA", (n, n))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle((0, 0, n - 1, n - 1), n * (.2 if size > 24 else .25), FRAME + (255,), EDGE + (255,), k if size <= 64 else round(n * .012))
    c = n / 2
    ring = c - inset * k
    if size >= 40:  # the frame's four screws
        at, r = n * .115, n * .032
        for x in (at, n - at):
            for y in (at, n - at):
                d.ellipse((x - r, y - r, x + r, y + r), WELL + (255,))
    if size >= 64:  # the light the ring throws on the frame
        glow = Image.new("RGBA", (n, n), RING + (0,))
        ImageDraw.Draw(glow).ellipse((c - ring, c - ring, c + ring, c + ring), outline=RING + (150,), width=round(thick * k))
        im.alpha_composite(Image.composite(glow.filter(ImageFilter.GaussianBlur(n * .03)), Image.new("RGBA", (n, n)), im.getchannel("A")))
        d = ImageDraw.Draw(im)
    d.ellipse((c - ring, c - ring, c + ring, c + ring), WELL + (255,))
    d.ellipse((c - ring, c - ring, c + ring, c + ring), outline=RING + (255,), width=round(thick * k))
    tip = ring - (thick + gap) * k
    for i in range(blades):
        d.polygon(blade(c, c, hub * k * .6, tip, math.tau * i / blades - math.pi / 2, math.tau / blades * .62, .75), BLADE + (255,))
    d.ellipse((c - hub * k, c - hub * k, c + hub * k, c + hub * k), BLADE + (255,))
    if size >= 48:
        h = hub * k * .55
        d.ellipse((c - h, c - h, c + h, c + h), FRAME + (255,))
    return im.resize((size, size), Image.Resampling.BOX)


def frame(im):
    """A picture as an .ico holds it: PNG when large, a bitmap when small (older readers only take those)."""
    w = im.width
    if w > 64:
        out = io.BytesIO()
        im.save(out, "PNG", optimize=True)
        return out.getvalue()
    pixels = im.transpose(Image.Transpose.FLIP_TOP_BOTTOM).tobytes("raw", "BGRA")
    return struct.pack("<IiiHHIIiiII", 40, w, w * 2, 1, 32, 0, len(pixels), 0, 0, 0, 0) + pixels + bytes((w + 31) // 32 * 4 * w)


root = Path(__file__).resolve().parent.parent
icons = {s: draw(s) for s in SIZES}
frames = [frame(i) for i in icons.values()]
at, head, body = 6 + 16 * len(frames), struct.pack("<HHH", 0, 1, len(frames)), b""
for s, f in zip(SIZES, frames):
    head += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(f), at + len(body))
    body += f
(root / "src/RigControl/Assets/RigControl.ico").write_bytes(head + body)
icons[256].save(root / "src/RigControl/Assets/RigControl.png", optimize=True)

if len(sys.argv) > 1:
    sheet = Image.new("RGB", (1180, 720), (128, 128, 128))
    for row, back in enumerate([(28, 28, 28), (238, 238, 238)]):
        sheet.paste(back, (0, row * 360, 1180, row * 360 + 360))
        x = 12
        for s in SIZES[:6]:
            tile = Image.new("RGB", (s, s), back)
            tile.paste(icons[s], (0, 0), icons[s])
            sheet.paste(tile, (x, row * 360 + 12))
            sheet.paste(tile.resize((s * 6, s * 6), Image.Resampling.NEAREST), (x, row * 360 + 64))
            x += max(s * 6, s) + 8
    big = icons[256]
    sheet.paste(big.resize((100, 100), Image.Resampling.LANCZOS), (1070, 10), big.resize((100, 100), Image.Resampling.LANCZOS))
    sheet.save(sys.argv[1])
    big.save(Path(sys.argv[1]).with_name("icon-256.png"))
