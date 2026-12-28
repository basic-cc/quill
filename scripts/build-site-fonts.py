"""Rebuild docs/assets/fonts/*.woff2, the website's fonts, cut down to the characters and weights the page uses.

    npm install --prefix fonts-src @fontsource-variable/{unbounded,shantell-sans,caveat,inter-tight,inter,jetbrains-mono}
    python scripts/build-site-fonts.py fonts-src/node_modules/@fontsource-variable
Needs fonttools and brotli. The weights here must match the @font-face rules in docs/index.html.
Release notes from GitHub are shown in these fonts too, so all of Latin-1 stays in.
"""
import io, os, sys
from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer

OUT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "docs", "assets", "fonts")
WEIGHTS = {
    "unbounded": (650, 750),
    "shantell-sans": (400, 700),
    "caveat": 600,
    "inter-tight": (600, 700),
    "inter": (400, 600),
    "jetbrains-mono": 500,
}
CHARACTERS = [*range(0x20, 0x7F), *range(0xA0, 0x100), *map(ord, "–—‘’“”•…−€™")]


def main():
    os.makedirs(OUT, exist_ok=True)
    for name, weight in WEIGHTS.items():
        font = TTFont(os.path.join(sys.argv[1], name, "files", f"{name}-latin-wght-normal.woff2"))
        font = instancer.instantiateVariableFont(font, {"wght": weight})
        # Saved and reopened because the subsetter trips over tables the instancer has changed in memory.
        font.flavor = None
        buffer = io.BytesIO()
        font.save(buffer)
        buffer.seek(0)
        font = TTFont(buffer)
        options = subset.Options(layout_features=["kern", "liga", "calt", "ccmp", "locl", "mark", "mkmk"])
        subsetter = subset.Subsetter(options)
        subsetter.populate(unicodes=CHARACTERS)
        subsetter.subset(font)
        font.flavor = "woff2"
        path = os.path.join(OUT, f"{name}.woff2")
        font.save(path)
        print(f"{name}.woff2 {os.path.getsize(path)} bytes")


if __name__ == "__main__":
    main()
