"""Rebuild src/Quill.App/Assets/Quill.ico from per-size PNG frames.

Frames below 256 px are written as uncompressed 32-bit BMP (with an AND mask), 256 px as PNG.
That is the layout Windows' own icons use; every shell, installer and resource path reads it.

    python scripts/build-icon.py                 # re-encode the frames already in Quill.ico
    python scripts/build-icon.py frames/         # or use frames/Quill-16.png ... Quill-256.png
Needs Pillow. Also refreshes docs/assets/icon.png (README header) from the 256 frame
and docs/assets/icon-96.png (website) from the 96 frame.
"""
import io, os, struct, sys
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ICO = os.path.join(ROOT, "src", "Quill.App", "Assets", "Quill.ico")
SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]


def load_frames(src):
    if src:
        return {s: Image.open(os.path.join(src, f"Quill-{s}.png")).convert("RGBA") for s in SIZES}
    ico = Image.open(ICO)
    return {s: ico.ico.getimage((s, s)).convert("RGBA") for s in SIZES}


def bmp_frame(img):
    w, h = img.size
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    px = img.tobytes("raw", "BGRA")
    rows = [px[y * w * 4:(y + 1) * w * 4] for y in range(h)][::-1]  # bottom-up
    mask_stride = ((w + 31) // 32) * 4
    mask = bytearray()
    for y in range(h - 1, -1, -1):
        row = bytearray(mask_stride)
        for x in range(w):
            if img.getpixel((x, y))[3] == 0:
                row[x // 8] |= 0x80 >> (x % 8)
        mask += row
    return header + b"".join(rows) + bytes(mask)


def png_frame(img):
    buf = io.BytesIO()
    img.save(buf, "PNG", optimize=True)
    return buf.getvalue()


def main():
    frames = load_frames(sys.argv[1] if len(sys.argv) > 1 else None)
    blobs = [(s, png_frame(frames[s]) if s >= 256 else bmp_frame(frames[s])) for s in SIZES]
    out = bytearray(struct.pack("<HHH", 0, 1, len(blobs)))
    offset = 6 + 16 * len(blobs)
    for s, b in blobs:
        out += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(b), offset)
        offset += len(b)
    for _, b in blobs:
        out += b
    with open(ICO, "wb") as f:
        f.write(out)
    frames[256].save(os.path.join(ROOT, "docs", "assets", "icon.png"), optimize=True)
    frames[96].save(os.path.join(ROOT, "docs", "assets", "icon-96.png"), optimize=True)
    print(f"Wrote {ICO} ({len(out)} bytes, sizes {SIZES})")


if __name__ == "__main__":
    main()
