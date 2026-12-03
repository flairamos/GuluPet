"""Generate the application icon (.ico) used by the executable and tray.

If a built-in skin sprite is available it is cropped to the head and used as the
icon artwork; otherwise a flat placeholder is drawn.  Re-run after art changes.
"""
import os
import sys
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "assets")
SRC = os.path.join(ASSETS, "skins", "cat", "idle_00.png")


def head_crop(img: Image.Image) -> Image.Image:
    bbox = img.getbbox()
    if not bbox:
        return img
    x0, y0, x1, y1 = bbox
    w = x1 - x0
    # head occupies roughly the top 46% of the character box
    side = int(w * 1.02)
    cx = (x0 + x1) // 2
    top = y0
    box = (cx - side // 2, top, cx + side // 2, top + side)
    return img.crop(box)


def rounded_tile(size: int) -> Image.Image:
    """Fallback placeholder: a soft peach rounded square with two eyes."""
    s = size * 4
    im = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle([s * 0.06, s * 0.06, s * 0.94, s * 0.94], radius=int(s * 0.28),
                        fill=(249, 220, 166, 255), outline=(138, 85, 39, 255), width=int(s * 0.03))
    for cx in (0.36, 0.64):
        d.ellipse([s * (cx - 0.10), s * 0.34, s * (cx + 0.10), s * 0.58], fill=(58, 42, 32, 255))
        d.ellipse([s * (cx - 0.05), s * 0.38, s * (cx + 0.01), s * 0.46], fill=(255, 255, 255, 255))
    d.arc([s * 0.38, s * 0.60, s * 0.62, s * 0.76], 20, 160, fill=(138, 85, 39, 255), width=int(s * 0.025))
    return im.resize((size, size), Image.LANCZOS)


def main() -> int:
    base = None
    if os.path.exists(SRC):
        with Image.open(SRC) as im:
            base = head_crop(im.convert("RGBA"))

    sizes = [16, 24, 32, 48, 64, 128, 256]
    frames = []
    for size in sizes:
        if base is not None:
            # square already; pad a little then resize
            pad = int(size * 0.04)
            tile = Image.new("RGBA", (size, size), (0, 0, 0, 0))
            inner = base.resize((size - pad * 2, size - pad * 2), Image.LANCZOS)
            tile.alpha_composite(inner, (pad, pad))
            frames.append(tile)
        else:
            frames.append(rounded_tile(size))

    os.makedirs(ASSETS, exist_ok=True)
    out = os.path.join(ASSETS, "app.ico")
    frames[-1].save(out, format="ICO", sizes=[(s, s) for s in sizes])
    print("icon written:", out, "source:", "sprite" if base is not None else "placeholder")
    return 0


if __name__ == "__main__":
    sys.exit(main())
