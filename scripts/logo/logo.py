"""Draws OddConverter's logo, and writes every file that has it or the name.

    pip install shapely pillow numpy fonttools uharfbuzz
    python scripts/logo/logo.py <checkout of https://github.com/jasperdevs/odd-suite>

The logo is OddSnap's burst with two rays turned into arrows that pass each other. Its color, the icons, and the name
in the font Oddface come from the tools of the family's design language in OddSuite.
"""
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

from shapely import affinity
from shapely.geometry import Polygon, box
from shapely.ops import unary_union

ROOT = Path(__file__).resolve().parents[2]
C = 256  # the middle


def ray(angle, r0, w0, r1, w1):
    shape = Polygon([(r0, -w0 / 2), (r1, -w1 / 2), (r1, w1 / 2), (r0, w0 / 2)])
    return affinity.translate(affinity.rotate(shape, -angle, origin=(0, 0)), C, C)


def arrow(x0, y, x1, w0, w1, head, length, tip=22):
    """A tapered ray to the right that ends in an arrowhead."""
    neck = x1 - length
    return Polygon([(x0, y - w0 / 2), (neck, y - w1 / 2), (neck, y - head / 2), (neck + 16, y - head / 2), (x1, y - tip / 2),
                    (x1, y + tip / 2), (neck + 16, y + head / 2), (neck, y + head / 2), (neck, y + w1 / 2), (x0, y + w0 / 2)])


def rectangle(width, height, radius):
    return box(C - width / 2 + radius, C - height / 2 + radius, C + width / 2 - radius, C + height / 2 - radius).buffer(radius, quad_segs=24)


def draw():
    half = unary_union([rectangle(200, 220, 1), arrow(230, 158, 494, 96, 62, 160, 92), ray(141, 60, 140, 284, 54), ray(90, 60, 120, 214, 46)])
    whole = unary_union([half, affinity.rotate(half, 180, origin=(C, C))])
    whole = whole.buffer(14, quad_segs=24).buffer(-14, quad_segs=24)  # inner corners
    whole = whole.buffer(-11, quad_segs=24).buffer(11, quad_segs=24)  # ends
    return whole.difference(rectangle(120, 96, 13))


def path_of(shape):
    rings = [shape.exterior, *shape.interiors]
    return "".join("M" + "L".join(f"{x:.1f} {y:.1f}" for x, y in list(ring.simplify(0.12).coords)[:-1]) + "Z" for ring in rings)


def main():
    suite = Path(sys.argv[1]).resolve()

    def run(tool, *args):
        subprocess.run([sys.executable, str(suite / tool), *map(str, args)], check=True, stdout=subprocess.DEVNULL)

    logo = path_of(draw())
    (Path(__file__).parent / "logo.txt").write_text(logo, encoding="utf-8")
    square = ROOT / "assets/oddconverter-square.svg"
    square.write_text(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512"><rect width="512" height="512" rx="116" fill="#d9480f"/><path fill="#fff" fill-rule="evenodd" transform="translate(35.84 35.84) scale(.86)" d="{logo}"/></svg>\n', encoding="utf-8", newline="\n")
    run("design/logo/logo.py", "check", square, "--name", "OddConverter")
    for file, color in (("oddconverter-name-light.svg", "#000000"), ("oddconverter-name-dark.svg", "#ffffff")):
        run("font/wordmark.py", "OddConverter", square, ROOT / "assets" / file, "--color", color)
    site = ROOT / "site/public/assets/site"
    with tempfile.TemporaryDirectory() as made:
        run("design/logo/logo.py", "build", square, made, "--name", "OddConverter")
        for source, target in {
            "oddconverter-square.png": "assets/oddconverter-square.png",
            "app/oddconverter.ico": "src/OddConverter/Assets/oddconverter.ico",
            "app/oddconverter_on_dark.png": "src/OddConverter/Assets/oddconverter_on_dark.png",
            "app/linux/256x256/oddconverter.png": "src/OddConverter/Assets/oddconverter_tile.png",
            "app/oddconverter_on_light.png": "src/OddConverter/Assets/oddconverter_on_light.png",
            "app/linux/512x512/oddconverter.png": "src/OddConverter.Desktop/Assets/oddconverter.png",
            "app/oddconverter.icns": "src/OddConverter.Desktop/Assets/oddconverter.icns",
            **{f"site/{file}": f"site/public/assets/site/{file}" for file in ("favicon.ico", "favicon.svg", "apple-touch-icon.png", "icon-192.png", "icon-512.png", "icon-maskable-512.png")},
        }.items():
            shutil.copyfile(Path(made) / source, ROOT / target)
    # The big shapes behind the first screen are turned a little, and the rings of the last call are its outline.
    (site / "burst.svg").write_text(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="-40 -40 592 592"><path fill-rule="evenodd" transform="rotate(-14 256 256)" d="{logo}"/></svg>\n', encoding="utf-8", newline="\n")
    outer = re.split(r"(?<=Z)", logo)[0]
    (site / "ring.svg").write_text(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 20 512 472"><path fill="none" stroke="#000" stroke-width="22" stroke-linejoin="round" d="{outer}"/></svg>\n', encoding="utf-8", newline="\n")
    # The website draws both itself, so that they can move.
    name = (ROOT / "assets/oddconverter-name-light.svg").read_text(encoding="utf-8")
    burst, at, letters = re.search(r'class="burst"[^>]* d="([^"]+)"/><path transform="translate\(([-\d.]+) 0\)" d="([^"]+)"', name).groups()
    (ROOT / "site/src/data/name.ts").write_text(f"""// Written by scripts/logo/logo.py. Do not change it here.
export const NAME = {{
  box: "{re.search(r'viewBox="([^"]+)"', name).group(1)}",
  burst: "{burst}",
  lettersAt: {at},
  letters: "{letters}",
}};
""", encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()
