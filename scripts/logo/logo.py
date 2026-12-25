"""Draws OddConverter's logo and name, and writes every file that has them.

    pip install shapely pillow
    python scripts/logo/logo.py

The logo is OddSnap's burst with two rays turned into arrows that pass each other. The two d's of the name are
OddSnap's own (site/src/components/Logo.tsx in the submodule); the other letters are drawn here to go with them.
"""
import io
import re
import struct
from pathlib import Path

from PIL import Image, ImageDraw
from shapely import affinity
from shapely.geometry import Polygon, box
from shapely.ops import unary_union

ROOT = Path(__file__).resolve().parents[2]
BLUE = "#0B2FB8"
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


# The name: letters on a baseline at 0, corners rounded like those of the d's.
LETTERS = {
    "C": (232, [[(6, -236), (62, -304), (212, -299), (226, -286), (220, -222), (208, -213), (96, -217), (82, -204), (80, -104), (94, -90), (212, -93), (226, -80), (229, -14), (216, 3), (58, -1), (0, -62)]]),
    "o": (206, [[(4, -160), (56, -218), (152, -214), (205, -162), (201, -54), (150, 3), (50, -2), (0, -54)], [(68, -138), (134, -141), (137, -81), (71, -77)]]),
    "n": (210, [[(0, -215), (76, -218), (88, -205), (148, -219), (206, -178), (210, 0), (132, 3), (128, -138), (82, -137), (84, 1), (4, 3)]]),
    "v": (212, [[(-4, -212), (72, -218), (106, -104), (138, -217), (214, -213), (150, 1), (64, 4)]]),
    "e": (206, [[(4, -160), (56, -218), (152, -214), (205, -160), (202, -88), (190, -78), (80, -75), (81, -57), (188, -61), (198, -50), (200, -10), (190, 2), (50, -1), (0, -54)], [(69, -152), (133, -154), (134, -123), (70, -120)]]),
    "r": (156, [[(0, -214), (68, -218), (80, -205), (140, -219), (157, -206), (156, -140), (144, -131), (90, -133), (80, -122), (82, 1), (4, 4)]]),
    "t": (160, [[(33, -282), (98, -287), (108, -276), (109, -215), (150, -214), (159, -204), (157, -157), (147, -149), (108, -150), (109, -75), (119, -66), (150, -68), (160, -58), (158, -8), (148, 2), (76, 3), (35, -36), (34, -149), (4, -150), (-4, -159), (-2, -205), (6, -214), (32, -215)]]),
}


def rounded(points, radius):
    """A shape with round corners, as the letters of OddSnap have them."""
    out = ""
    for i, (x, y) in enumerate(points):
        ends = []
        for (px, py) in (points[i - 1], points[(i + 1) % len(points)]):
            length = ((px - x) ** 2 + (py - y) ** 2) ** 0.5
            step = min(radius, length / 2) / length
            ends.append((x + (px - x) * step, y + (py - y) * step))
        (ax, ay), (bx, by) = ends
        out += f"{'L' if out else 'M'}{ax:.1f} {ay:.1f}Q{x:.1f} {y:.1f} {bx:.1f} {by:.1f}"
    return out + "Z"


def name_of(theirs):
    """Their two d's (each a shape and its hole), then our letters."""
    path = "".join(part + "Z" for part in theirs.split("Z")[:4])
    x = 757
    for letter in "Converter":
        width, shapes = LETTERS[letter]
        for number, shape in enumerate(shapes):
            path += rounded([(px + x, py) for px, py in shape], 9 if number == 0 else 6)
        x += width + (12 if letter == "r" else 20)
    return path, x - 12


def picture(shape, size, tile=BLUE, fill="white", scale=0.86, middle=True):
    """The tile with the logo, or the logo alone. Drawn eight times as large, so that its edges are smooth."""
    over = 8 if size <= 512 else 4
    n = size * over
    image = Image.new("L", (n, n), 0)
    pen = ImageDraw.Draw(image)
    k = n / 512 * scale
    place = lambda ring: [((x - C) * k + n / 2, (y - C) * k + n / 2) for x, y in ring.coords]
    pen.polygon(place(shape.exterior), fill=255)
    for hole in shape.interiors:
        pen.polygon(place(hole), fill=0)
    logo = image.resize((size, size), Image.LANCZOS)
    result = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    if tile:
        mask = Image.new("L", (n, n), 0)
        ImageDraw.Draw(mask).rounded_rectangle((0, 0, n - 1, n - 1), n * 0.2275, fill=255)
        result.paste(Image.new("RGBA", (size, size), tile), mask=mask.resize((size, size), Image.LANCZOS))
    result.paste(Image.new("RGBA", (size, size), fill), mask=logo)
    if not tile:  # the edges keep the color of the logo
        result = Image.new("RGBA", (size, size), fill)
        result.putalpha(logo)
    return result


def write_ico(shape, path):
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    files = []
    for size in sizes:
        stream = io.BytesIO()
        picture(shape, size).save(stream, "PNG", optimize=True)
        files.append(stream.getvalue())
    at = 6 + 16 * len(sizes)
    head = struct.pack("<HHH", 0, 1, len(sizes))
    for size, file in zip(sizes, files):
        head += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(file), at)
        at += len(file)
    path.write_bytes(head + b"".join(files))


def main():
    shape = draw()
    logo = path_of(shape)
    source = (ROOT / "external/odd-snap/site/src/components/Logo.tsx").read_text(encoding="utf-8")
    name, end = name_of(re.search(r'const NAME = "([^"]+)"', source).group(1))
    out = Path(__file__).parent
    (out / "logo.txt").write_text(logo, encoding="utf-8")
    (out / "name.txt").write_text(name, encoding="utf-8")
    box_of_name = f"-138 -346 {end + 138:.0f} 390"
    (ROOT / "assets").mkdir(exist_ok=True)
    tile = f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512"><rect width="512" height="512" rx="116.5" fill="{BLUE}"/><path fill="#fff" fill-rule="evenodd" transform="translate(35.84 35.84) scale(.86)" d="{logo}"/></svg>'
    (ROOT / "assets/oddconverter-square.svg").write_text(tile, encoding="utf-8")
    for file, color in (("oddconverter-name-light.svg", "#000"), ("oddconverter-name-dark.svg", "#fff")):
        (ROOT / "assets" / file).write_text(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="{box_of_name}" fill="{color}" fill-rule="evenodd"><path transform="translate(-155.5 -380.9) scale(.896)" d="{logo}"/><path d="{name}"/></svg>', encoding="utf-8")
    picture(shape, 1024).save(ROOT / "assets/oddconverter-square.png", optimize=True)
    app = ROOT / "src/OddConverter/Assets"
    write_ico(shape, app / "oddconverter.ico")
    picture(shape, 256, None, "white", 1).save(app / "oddconverter_on_dark.png", optimize=True)
    picture(shape, 256, None, "black", 1).save(app / "oddconverter_on_light.png", optimize=True)
    desktop = ROOT / "src/OddConverter.Desktop/Assets"
    desktop.mkdir(exist_ok=True)
    picture(shape, 512).save(desktop / "oddconverter.png", optimize=True)
    # Icons of macOS have room around their tile, for the shadow that it draws.
    mac = Image.new("RGBA", (1024, 1024), (0, 0, 0, 0))
    mac.paste(picture(shape, 824), (100, 100))
    mac.save(desktop / "oddconverter.icns")
    print("name:", box_of_name)


if __name__ == "__main__":
    main()
