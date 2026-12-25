"""Rebuild the Inno Setup wizard images in installer/ from src/Quill.App/Assets/Quill-512.png.

    python scripts/build-installer-images.py

Writes one 24-bit BMP per DPI scale (100% to 250%) so Setup picks a crisp image instead of stretching:
  installer/wizard-large-<pct>.bmp  left panel of the Finished page (164x314 at 100%)
  installer/wizard-small-<pct>.bmp  top-right logo on the other pages (55x55 at 100%)
Needs Pillow.
"""
import os
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LOGO = os.path.join(ROOT, "src", "Quill.App", "Assets", "Quill-512.png")
OUT = os.path.join(ROOT, "installer")
SCALES = [100, 125, 150, 175, 200, 250]
TOP, BOTTOM = (240, 244, 255), (214, 224, 255)  # soft tint of the icon's blue


def logo(size):
    return Image.open(LOGO).convert("RGBA").resize((size, size), Image.LANCZOS)


def large(pct):
    w, h = round(164 * pct / 100), round(314 * pct / 100)
    img = Image.new("RGB", (w, h))
    px = img.load()
    for y in range(h):
        t = y / (h - 1)
        row = tuple(round(a + (b - a) * t) for a, b in zip(TOP, BOTTOM))
        for x in range(w):
            px[x, y] = row
    s = round(w * 0.62)
    img.paste(m := logo(s), ((w - s) // 2, round(h * 0.30) - s // 2), m)
    return img


def small(pct):
    w = round(55 * pct / 100)
    img = Image.new("RGB", (w, w), (255, 255, 255))
    s = round(w * 0.92)
    img.paste(m := logo(s), ((w - s) // 2, (w - s) // 2), m)
    return img


for pct in SCALES:
    large(pct).save(os.path.join(OUT, f"wizard-large-{pct}.bmp"))
    small(pct).save(os.path.join(OUT, f"wizard-small-{pct}.bmp"))
print("wrote", len(SCALES) * 2, "images to", OUT)
