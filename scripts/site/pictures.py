"""The still pictures of the website and the README: the three systems, and the one that shows when a link is shared. The icons are from scripts/logo/logo.py.

    python scripts/site/pictures.py <folder>

The folder has windows-dark-Three.png and linux-dark-Three.png of "Pictures-…", which the workflow Build saves on each
system, and three* and hero* of "Taken", which the workflow Films saves. Needs what films.py needs.
"""
import json
import re
import sys
from pathlib import Path

sys.argv = [sys.argv[0], sys.argv[1], ""]
sys.path.insert(0, str(Path(__file__).parent))
from films import OUT, ROOT, SHARP, desktop, on_mac, onest, put  # noqa: E402
from fontTools.pens.recordingPen import RecordingPen  # noqa: E402, F401
from fontTools.svgLib.path import parse_path  # noqa: E402
from PIL import Image, ImageDraw  # noqa: E402

LOOKS = Path(sys.argv[1])


def look(name, width):
    """A window as the tests save it. On Linux its title bar is the system's, so it is not in there."""
    picture = Image.open(LOOKS / f"{name}.png").convert("RGB")
    if name.startswith("linux"):
        unit = picture.width / 760
        whole = Image.new("RGB", (picture.width, picture.height + round(46 * unit)), (48, 48, 48))
        whole.paste(picture, (0, whole.height - picture.height))
        draw, middle = ImageDraw.Draw(whole), 23 * unit
        draw.text((whole.width / 2, middle), "OddConverter", font=onest(15 * unit, 700), fill=(255, 255, 255), anchor="mm")
        x = whole.width - 24 * unit
        draw.ellipse((x - 12 * unit, middle - 12 * unit, x + 12 * unit, middle + 12 * unit), fill=(76, 76, 76))
        for way in (-1, 1):
            draw.line((x - 4 * unit, middle - 4 * unit * way, x + 4 * unit, middle + 4 * unit * way), fill=(255, 255, 255), width=round(1.6 * unit))
        picture = whole
    return picture.resize((round(width), round(width * picture.height / picture.width)), Image.Resampling.LANCZOS)


def on_a_mac(back, film, shot, x, y, width):
    areas = next(one["glass"] for one in json.loads((LOOKS / f"{film}.json").read_text()) if one["name"] == shot)
    picture = Image.open(LOOKS / f"{film}-{shot}.png").convert("RGBA")
    zoom = width / picture.width
    small = picture.resize((round(width), round(picture.height * zoom)), Image.Resampling.LANCZOS)
    on_mac(back, small, (x, y), [{key: value * zoom for key, value in area.items()} for area in areas], zoom * SHARP)


def three(width, height, windows, linux, mac):
    """Windows behind at the left, Linux behind at the right, and a Mac in front. The same for every app of the family."""
    back = desktop(width, height).copy()
    for name, (x, y, wide), radius in (("windows-dark-Three", windows, 8), ("linux-dark-Three", linux, 15)):
        put(back, look(name, wide), (x, y), radius * wide / 760, 0.45, width / 40)
    on_a_mac(back, "three", "files", *mac)
    return back


def name(height):
    """The app's name in the family's font with the logo as its O, white."""
    svg = (ROOT / "assets/oddconverter-name-dark.svg").read_text(encoding="utf-8")
    left, top, width, tall = map(float, re.search(r'viewBox="([^"]+)"', svg)[1].split())
    burst, right, letters = re.search(r'class="burst"[^>]* d="([^"]+)"/><path transform="translate\(([-\d.]+) 0\)" d="([^"]+)"', svg).groups()
    scale = height / tall * 3
    mask = Image.new("L", (round(width * scale), round(tall * scale)))
    draw = ImageDraw.Draw(mask)

    def area(points):
        return sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(points, points[1:] + points[:1]))

    for path, dx in ((burst, 0), (letters, float(right))):
        pen = RecordingPen()
        parse_path(path, pen)
        contour, contours = [], []
        for kind, points in pen.value:
            if kind == "moveTo":
                contour = [points[0]]
            elif kind == "lineTo":
                contour.append(points[0])
            elif kind == "qCurveTo":
                (ax, ay), (cx, cy), (ex, ey) = contour[-1], *points
                contour += [((1 - t) ** 2 * ax + 2 * t * (1 - t) * cx + t * t * ex, (1 - t) ** 2 * ay + 2 * t * (1 - t) * cy + t * t * ey) for t in (n / 12 for n in range(1, 13))]
            else:
                contours.append(contour)
        outside = area(max(contours, key=lambda c: abs(area(c)))) > 0
        for part in sorted(contours, key=lambda c: (area(c) > 0) != outside):
            draw.polygon([((x + dx - left) * scale, (y - top) * scale) for x, y in part], fill=255 if (area(part) > 0) == outside else 0)
    return mask.resize((round(mask.width / 3), round(mask.height / 3)), Image.Resampling.LANCZOS)


def social(width, height):
    back = desktop(width, height, False).copy()
    word = name(200)
    word = word.resize((round(width * 0.44), round(word.height * width * 0.44 / word.width)), Image.Resampling.LANCZOS)
    back.paste((255, 255, 255), (round(width * 0.06), round(height * 0.18)), word)
    draw = ImageDraw.Draw(back)
    for i, line in enumerate(("The free and", "open source converter", "for nearly every file")):
        draw.text((width * 0.063, height * (0.45 + i * 0.105)), line, font=onest(round(height * 0.078), 600), fill=(255, 255, 255))
    draw.text((width * 0.063, height * 0.82), "Windows, Mac, and Linux", font=onest(round(height * 0.044), 500), fill=(255, 255, 255))
    on_a_mac(back, "hero", "discord", width * 0.55, height * 0.17, height * 1.1)
    return back


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    three(2400, 1240, (70, 70, 1059), (1270, 70, 1059), (580, 291, 1239)).save(OUT / "all-three.webp", quality=88, method=6)
    small = three(1200, 800, (36, 60, 560), (604, 60, 560), (240, 260, 720))
    for file in ("look", "look-still"):
        small.save(OUT / f"{file}.webp", quality=88, method=6)
    social(1280, 640).save(OUT / "social.png", optimize=True)
    readme = ROOT / "assets/readme"
    readme.mkdir(parents=True, exist_ok=True)
    social(2560, 1100).save(readme / "banner.webp", quality=90, method=6)
