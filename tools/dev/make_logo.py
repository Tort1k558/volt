"""Draws the Volt logo (app icon and README logo) from code, so it can be regenerated.

Design: a dark squircle tile (like Windows 11 app icons), a bold lightning bolt with a cyan → violet → magenta
gradient and a soft glow, and a gauge arc around it (monitoring). Sizes up to 24 px use a simplified bolt without the
arc and glow so the tray and title-bar icons stay crisp.

Usage: python tools/dev/make_logo.py  → src/Volt.Desktop/Assets/volt.ico, docs/logo.png
"""
import math
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[2]
S = 1024  # master size


def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))


def gradient(size, stops, angle_deg):
    """RGBA linear gradient through several colour stops."""
    w, h = size
    a = math.radians(angle_deg)
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    t = ((xx / w - 0.5) * math.cos(a) + (yy / h - 0.5) * math.sin(a)) + 0.5
    t = np.clip(t, 0, 1)
    out = np.zeros((h, w, 4), np.float32)
    for (p0, c0), (p1, c1) in zip(stops, stops[1:]):
        m = (t >= p0) & (t <= p1)
        k = ((t - p0) / max(p1 - p0, 1e-6))[m][:, None]
        out[m] = np.array(c0, np.float32) * (1 - k) + np.array(c1, np.float32) * k
    return Image.fromarray(out.astype(np.uint8), "RGBA")


def squircle_mask(size, radius_frac=0.235):
    m = Image.new("L", (size, size), 0)
    r = int(size * radius_frac)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, size - 1, size - 1], radius=r, fill=255)
    return m


# Lightning bolt in a 0..1 box, slightly italic, chunky enough for small sizes.
BOLT = [(0.60, 0.06), (0.25, 0.55), (0.47, 0.55), (0.37, 0.94), (0.77, 0.40), (0.54, 0.40), (0.66, 0.06)]


def bolt_points(size, box):
    x0, y0, x1, y1 = box
    return [((x0 + px * (x1 - x0)) * size, (y0 + py * (y1 - y0)) * size) for px, py in BOLT]


def tile(size):
    base = gradient((size, size), [(0, (34, 38, 66, 255)), (1, (12, 14, 26, 255))], 60)
    # soft violet light from the top-left
    glow = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse([-size * 0.3, -size * 0.45, size * 0.9, size * 0.6], fill=(124, 92, 255, 70))
    base = Image.alpha_composite(base, glow.filter(ImageFilter.GaussianBlur(size * 0.12)))
    out = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    out.paste(base, (0, 0), squircle_mask(size))
    # thin light rim
    rim = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    r = int(size * 0.235)
    ImageDraw.Draw(rim).rounded_rectangle([1, 1, size - 2, size - 2], radius=r, outline=(255, 255, 255, 38), width=max(1, size // 128))
    return Image.alpha_composite(out, rim)


BOLT_STOPS = [(0, (94, 231, 255, 255)), (0.5, (139, 92, 246, 255)), (1, (236, 72, 153, 255))]


def master():
    img = tile(S)
    # gauge arc: track + gradient progress (about 3/4 full), open at the bottom
    arc_box = [S * 0.14, S * 0.14, S * 0.86, S * 0.86]
    width = int(S * 0.045)
    track = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(track).arc(arc_box, 135, 405, fill=(255, 255, 255, 34), width=width)
    img = Image.alpha_composite(img, track)
    arc_mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(arc_mask).arc(arc_box, 135, 345, fill=255, width=width)
    arc = gradient((S, S), BOLT_STOPS, 0)
    arc.putalpha(arc_mask)
    img = Image.alpha_composite(img, arc)
    # end cap dot of the arc
    ex = S / 2 + (S * 0.36) * math.cos(math.radians(345))
    ey = S / 2 + (S * 0.36) * math.sin(math.radians(345))
    cap = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(cap).ellipse([ex - width * 0.9, ey - width * 0.9, ex + width * 0.9, ey + width * 0.9], fill=(236, 72, 153, 255))
    img = Image.alpha_composite(img, cap)

    pts = bolt_points(S, (0.20, 0.16, 0.80, 0.84))
    # glow behind the bolt
    g = Image.new("L", (S, S), 0)
    ImageDraw.Draw(g).polygon(pts, fill=255)
    glow = gradient((S, S), BOLT_STOPS, 70)
    glow.putalpha(g.filter(ImageFilter.GaussianBlur(S * 0.045)).point(lambda v: int(v * 0.85)))
    img = Image.alpha_composite(img, glow)
    # the bolt
    m = Image.new("L", (S, S), 0)
    ImageDraw.Draw(m).polygon(pts, fill=255)
    bolt = gradient((S, S), BOLT_STOPS, 70)
    bolt.putalpha(m)
    img = Image.alpha_composite(img, bolt)
    # highlight on the upper half of the bolt
    hl = Image.new("L", (S, S), 0)
    ImageDraw.Draw(hl).polygon(pts, fill=255)
    cut = Image.new("L", (S, S), 0)
    ImageDraw.Draw(cut).polygon([(0, 0), (S, 0), (S, S * 0.36), (0, S * 0.52)], fill=55)
    hl = Image.fromarray(np.minimum(np.array(hl), np.array(cut)).astype(np.uint8), "L")
    white = Image.new("RGBA", (S, S), (255, 255, 255, 0))
    white.putalpha(hl)
    return Image.alpha_composite(img, white)


def small(size):
    """Crisp icon for 16–24 px: tile plus a large bolt, no arc and no glow."""
    k = 8
    big = size * k
    img = tile(big)
    m = Image.new("L", (big, big), 0)
    ImageDraw.Draw(m).polygon(bolt_points(big, (0.10, 0.08, 0.90, 0.92)), fill=255)
    # lighter stops: at 16 px the bolt must stand out from the dark tile
    bolt = gradient((big, big), [(0, (140, 240, 255, 255)), (1, (196, 150, 255, 255))], 70)
    bolt.putalpha(m)
    img = Image.alpha_composite(img, bolt)
    return img.resize((size, size), Image.LANCZOS)


def main():
    m = master()
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [small(s) if s <= 24 else m.resize((s, s), Image.LANCZOS) for s in sizes]
    ico = ROOT / "src" / "Volt.Desktop" / "Assets" / "volt.ico"
    frames[-1].save(ico, format="ICO", sizes=[(s, s) for s in sizes], append_images=frames[:-1])
    m.resize((256, 256), Image.LANCZOS).save(ROOT / "docs" / "logo.png")
    # preview sheet for review
    sheet = Image.new("RGBA", (256 + 20 + 128 + 20 + 64 + 20 + 48 + 20 + 32 + 20 + 24 + 20 + 16 + 20, 276), (32, 33, 36, 255))
    x = 10
    for f in [m.resize((256, 256), Image.LANCZOS), frames[7], frames[6], frames[5], frames[3], frames[2], frames[0]]:
        sheet.alpha_composite(f, (x, 10))
        x += f.width + 20
    sheet.save(ROOT / "artifacts" / "logo-preview.png")
    print("ok", ico.stat().st_size)


if __name__ == "__main__":
    main()
