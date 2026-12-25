"""The still pictures of the website and the README: the three systems, and the one that shows when a link is shared. The icons are from scripts/logo/logo.py.

    python scripts/site/pictures.py <folder with the pictures that the window tests save>

The window tests save them when ODDCONVERTER_TEST_PICTURES is a folder. windows-light-Site.png is hero-files.png of the films. Needs Pillow and fonttools.
"""
import re
import sys
from pathlib import Path

sys.argv = [sys.argv[0], sys.argv[1], ""]
sys.path.insert(0, str(Path(__file__).parent))
from films import OUT, ROOT, desktop, put  # noqa: E402
from fontTools.pens.recordingPen import RecordingPen  # noqa: E402, F401
from fontTools.svgLib.path import parse_path  # noqa: E402
from PIL import Image, ImageDraw, ImageFont  # noqa: E402

LOOKS = Path(sys.argv[1])
FONT = ROOT / "site/node_modules/@fontsource-variable/onest/files/onest-latin-wght-normal.woff2"


def onest(size, weight):
    font = ImageFont.truetype(str(FONT), size)
    font.set_variation_by_axes([weight])
    return font


def look(name):
    """A window as the tests save it. On a Mac and on Linux its title bar is the system's, so it is not in there."""
    picture = Image.open(LOOKS / f"{name}.png").convert("RGB")
    if name.startswith("windows"):
        return picture
    whole = Image.new("RGB", (picture.width, picture.height + 48), picture.getpixel((4, 4)))
    whole.paste(picture, (0, 48))
    draw, dark = ImageDraw.Draw(whole), "dark" in name
    ink = (235, 235, 235) if dark else (50, 50, 50)
    if name.startswith("mac"):
        draw.text((whole.width / 2, 24), "OddConverter", font=onest(19, 650), fill=ink, anchor="mm")
        for i, color in enumerate(((255, 95, 87), (254, 188, 46), (40, 200, 64))):
            draw.ellipse((18 + i * 30, 15, 36 + i * 30, 33), fill=color)
    else:
        draw.text((whole.width / 2, 24), "OddConverter", font=onest(20, 700), fill=ink, anchor="mm")
        for i in range(3):
            x = whole.width - 34 - i * 50
            draw.ellipse((x - 17, 7, x + 17, 41), fill=(64, 64, 64) if dark else (235, 235, 235))
            shape_ = [((x - 6, 18, x + 6, 30), (x - 6, 30, x + 6, 18)), ((x - 6, 18, x + 6, 18), (x + 6, 18, x + 6, 30), (x + 6, 30, x - 6, 30), (x - 6, 30, x - 6, 18)), ((x - 6, 28, x + 6, 28),)][i]
            for line in shape_:
                draw.line(line, fill=ink, width=2)
    return whole


def three(width, height, zoom, places):
    back = desktop(width, height, False).copy()
    for name, x, y in places:
        window = look(name)
        window = window.resize((round(window.width * zoom), round(window.height * zoom)), Image.Resampling.LANCZOS)
        put(back, window, (x * width, y * height), 14 * zoom, 0.45, width / 40)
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
    window = look("windows-light-Site")
    zoom = height * 0.86 / window.height
    window = window.resize((round(window.width * zoom), round(window.height * zoom)), Image.Resampling.LANCZOS)
    put(back, window, (width * 0.54, height * 0.09), 14 * zoom, 0.45, width / 40)
    return back


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    three(2400, 1240, 1.06, [("linux-light-Files", 0.03, 0.05), ("mac-dark-Files", 0.465, 0.07), ("windows-light-Site", 0.29, 0.27)]).save(OUT / "all-three.webp", quality=88, method=6)
    small = three(1200, 800, 0.62, [("linux-light-Files", 0.03, 0.05), ("mac-dark-Files", 0.375, 0.2), ("windows-light-Site", 0.12, 0.34)])
    for file in ("look", "look-still"):
        small.save(OUT / f"{file}.webp", quality=88, method=6)
    social(1280, 640).save(OUT / "social.png", optimize=True)
    readme = ROOT / "assets/readme"
    readme.mkdir(parents=True, exist_ok=True)
    social(2560, 1100).save(readme / "banner.webp", quality=90, method=6)
