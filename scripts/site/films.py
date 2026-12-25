"""Makes the films on the website out of pictures of the real app.

    python scripts/site/samples.py <folder> <ffmpeg>     files to convert
    ODDCONVERTER_SITE_FILMS=<folder> …SiteFilms          the app converts them, and saves how that looks
    python scripts/site/films.py <folder> <ffmpeg> [film…]

What it adds is what a Mac adds: grey where the glass is, the buttons of the window, its shadow, and the mouse. And
the ground, and the files that are dropped. .github/workflows/films.yml does all of it on a Mac, with the letters of
Apple. Needs Pillow, numpy, fonttools and brotli.
"""
import json
import math
import re
import subprocess
import sys
from functools import lru_cache
from io import BytesIO
from pathlib import Path

from fontTools.ttLib import TTFont
from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parents[2]
FOLDER, FFMPEG, ONLY = Path(sys.argv[1]), sys.argv[2], sys.argv[3:]
OUT = ROOT / "site/public/assets/site"
SOLID, DARK, LIGHT, PALE = (200, 63, 2), (148, 44, 2), (213, 68, 7), (252, 198, 181)  # the shades in site/src/index.css
FPS = 30
SHARP = 2.5  # pixels of the pictures of the app for each of its units
MONO = next((path for path in map(Path, ("/System/Library/Fonts/SFNSMono.ttf", "/System/Library/Fonts/Menlo.ttc", "C:/Windows/Fonts/CascadiaMono.ttf", "C:/Windows/Fonts/consola.ttf")) if path.exists()), None)


@lru_cache
def onest(size, weight=400):
    """The font of the website."""
    font, plain = TTFont(ROOT / "site/node_modules/@fontsource-variable/onest/files/onest-latin-wght-normal.woff2"), BytesIO()
    font.flavor = None
    font.save(plain)
    made = ImageFont.truetype(BytesIO(plain.getvalue()), round(size))
    made.set_variation_by_axes([weight])
    return made


def shape(size, points, turn=0):
    """A filled path of the logo, as a mask."""
    big = Image.new("L", (size * 2, size * 2))
    draw, holes = ImageDraw.Draw(big), 0
    for part in points:
        around = [(size + ((x - 256) * math.cos(turn) - (y - 256) * math.sin(turn)) * size / 270, size + ((x - 256) * math.sin(turn) + (y - 256) * math.cos(turn)) * size / 270) for x, y in part]
        draw.polygon(around, fill=0 if holes else 255)
        holes += 1
    return big.resize((size, size), Image.Resampling.LANCZOS)


LOGO = [[tuple(map(float, point.split())) for point in re.findall(r"[-\d.]+ [-\d.]+", part)] for part in (ROOT / "scripts/logo/logo.txt").read_text().strip().split("Z") if part.strip()]


@lru_cache
def desktop(width, height, dark=False):
    """The color of OddConverter with one very large logo, cut off at the edge."""
    # Dark at the top of the website, so that it stands out from the page there.
    ground, mark = (DARK, SOLID) if dark else (SOLID, LIGHT)
    back = Image.new("RGB", (width, height), ground)
    size = round(width * 1.15)
    back.paste(mark, (round(width * 0.34), round(-height * 0.42)), shape(size, LOGO, 0.24))
    return back


def rounded(picture, radius):
    mask = Image.new("L", (picture.width * 2, picture.height * 2))
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, mask.width - 1, mask.height - 1), radius * 2, fill=255)
    return mask.resize(picture.size, Image.Resampling.LANCZOS)


GLASS, MENU = (38, 39, 43), (47, 47, 49)  # What a picture has where a Mac has its glass: one dark grey, never a color.


def glass(back, at, areas, color):
    for area in areas:
        size = round(area["Width"]), round(area["Height"])
        shown = Image.new("RGB", size, color)
        back.paste(shown, (round(area["X"] + at[0]), round(area["Y"] + at[1])), rounded(shown, area["Radius"]))


def on_mac(back, picture, at, areas, unit, lights=19):
    """A window of a Mac, from a picture that is see-through where the glass is. Its buttons are so far from the top."""
    at = (round(at[0]), round(at[1]))
    box = (*at, at[0] + picture.width, at[1] + picture.height)
    whole = back.copy()
    glass(whole, at, areas, GLASS)
    window = whole.crop(box).convert("RGBA")
    window.alpha_composite(picture)
    draw = ImageDraw.Draw(window)
    if lights:
        for i, color in enumerate(((255, 95, 87), (254, 188, 46), (40, 200, 64))):
            big = Image.new("L", (round(14 * unit) * 4,) * 2)
            ImageDraw.Draw(big).ellipse((0, 0, big.width - 1, big.height - 1), fill=255)
            dot = big.resize((round(14 * unit),) * 2, Image.Resampling.LANCZOS)
            window.paste(color, (round((19 + i * 23) * unit), round(lights * unit)), dot)
    # The thin light edge of dark windows.
    edge = Image.new("L", (window.width * 2, window.height * 2))
    ImageDraw.Draw(edge).rounded_rectangle((0, 0, edge.width - 1, edge.height - 1), 16 * unit * 2, outline=60, width=max(2, round(unit * 2)))
    window.paste((255, 255, 255), (0, 0), edge.resize(window.size, Image.Resampling.LANCZOS))
    put(back, window.convert("RGB"), at, 16 * unit, 0.45, back.width / 26)


def put(back, picture, at, radius, shadow=0.36, spread=34):
    """A window with its shadow."""
    mask = rounded(picture, radius)
    dark = Image.new("L", back.size)
    dark.paste(mask.point(lambda v: round(v * shadow)), (round(at[0]), round(at[1] + spread * 0.45)))
    back.paste((30, 8, 0), (0, 0), dark.filter(ImageFilter.GaussianBlur(spread * 0.6)))
    back.paste(picture.convert("RGB"), (round(at[0]), round(at[1])), mask)


@lru_cache
def pointer(size):
    """The big black one of a Mac."""
    points = [(1, 1), (1, 17), (4.8, 13.4), (7.3, 19.3), (9.8, 18.2), (7.3, 12.5), (12.5, 12.5)]
    big = Image.new("RGBA", (size * 3, size * 3))
    at = [(x * size * 3 / 21, y * size * 3 / 21) for x, y in points]
    shade = big.copy()
    ImageDraw.Draw(shade).polygon([(x + size * 0.06, y + size * 0.16) for x, y in at], fill=(0, 0, 0, 110))
    big = Image.alpha_composite(big, shade.filter(ImageFilter.GaussianBlur(size * 0.1)))
    draw = ImageDraw.Draw(big)
    draw.polygon(at, fill=(0, 0, 0, 255))
    draw.line([*at, at[0], at[1]], fill=(255, 255, 255, 255), width=round(size * 0.19), joint="curve")
    return big.resize((size, size), Image.Resampling.LANCZOS)


@lru_cache
def paper(kind, size):
    """A file as it hangs on the mouse while it is dragged."""
    card = Image.new("RGBA", (size, round(size * 1.25)))
    draw = ImageDraw.Draw(card)
    draw.rounded_rectangle((0, 0, card.width - 1, card.height - 1), size // 9, fill=(255, 255, 255, 255), outline=(215, 215, 215, 255), width=max(1, size // 50))
    draw.text((size / 2, card.height / 2), kind, font=onest(size * 0.27, 700), fill=(*SOLID, 255), anchor="mm")
    return card


class Film:
    def __init__(self, name, width=1200, height=800, dark=False):
        self.name, self.width, self.height, self.dark, self.pointer = name, width, height, dark, True
        self.frames, self.mouse, self.base, self.origin, self.scale, self.still = [], (width * 0.82, height * 0.96), None, (0, 0), 1, None

    def window(self, picture, zoom, areas=(), lights=19):
        """What the window shows from now on."""
        size = (round(picture.width * zoom), round(picture.height * zoom))
        self.origin, self.scale = (round((self.width - size[0]) / 2), round((self.height - size[1]) / 2)), zoom * SHARP
        back = desktop(self.width, self.height, self.dark).copy()
        areas = [{key: value * zoom for key, value in area.items()} for area in areas]
        on_mac(back, picture.convert("RGBA").resize(size, Image.Resampling.LANCZOS), self.origin, areas, self.scale, lights)
        self.base = back

    def open(self, picture, x, y, zoom, areas):
        """A list over the window, which is glass."""
        picture = picture.convert("RGBA").resize((round(picture.width * zoom), round(picture.height * zoom)), Image.Resampling.LANCZOS)
        at = tuple(map(round, self.place(x, y)))
        areas = [{key: value * zoom for key, value in area.items()} for area in areas]
        shown = self.base.copy()
        for area in areas:
            shade = Image.new("L", shown.size)
            ImageDraw.Draw(shade).rounded_rectangle((at[0] + area["X"], at[1] + area["Y"] + 8, at[0] + area["X"] + area["Width"], at[1] + area["Y"] + area["Height"] + 8), area["Radius"], fill=110)
            shown.paste((0, 0, 0), (0, 0), shade.filter(ImageFilter.GaussianBlur(16)))
        glass(shown, at, areas, MENU)
        layer = shown.convert("RGBA")
        layer.alpha_composite(picture, at)
        return layer.convert("RGB")

    def place(self, x, y):
        return self.origin[0] + x * self.scale, self.origin[1] + y * self.scale

    def frame(self, seconds, over=None, at=None, drag=None, press=0.0):
        shown, at = (over or self.base).copy(), at or self.mouse
        size = round(self.width / 21)
        if drag:
            for i, kind in reversed(list(enumerate(drag[:3]))):
                card = paper(kind, round(size * 1.2)).rotate(-8 * i + 5, expand=True, resample=Image.Resampling.BICUBIC)
                shown.paste(card, (round(at[0] + size * (0.3 + 0.55 * i)), round(at[1] + size * (0.45 + 0.08 * i))), card)
        if press:
            ring = Image.new("L", shown.size)
            r = size * (0.25 + press * 0.55)
            ImageDraw.Draw(ring).ellipse((at[0] - r, at[1] - r, at[0] + r, at[1] + r), fill=round(110 * (1 - press)))
            shown.paste((255, 255, 255), (0, 0), ring)
        if self.pointer:
            arrow = pointer(size)
            shown.paste(arrow, (round(at[0] - size * 0.05), round(at[1] - size * 0.05)), arrow)
        self.frames.append((shown, seconds))

    def move(self, to, seconds=0.55, over=None, drag=None):
        start, steps = self.mouse, max(2, round(seconds * FPS))
        for step in range(1, steps + 1):
            t = step / steps
            t = t * t * (3 - 2 * t)
            bend = math.sin(t * math.pi) * 0.05 * (to[0] - start[0])
            self.mouse = (start[0] + (to[0] - start[0]) * t, start[1] + (to[1] - start[1]) * t - abs(bend))
            self.frame(1 / FPS, over, drag=drag)

    def click(self, over=None):
        for press in (0.15, 0.4, 0.7, 0.95):
            self.frame(1 / FPS, over, press=press)

    def hold(self, seconds, over=None):
        self.frame(seconds, over)

    def save(self):
        OUT.mkdir(parents=True, exist_ok=True)
        still = self.still if self.still is not None else len(self.frames) - 1
        pictures = [picture for picture, _ in self.frames]
        pictures[still].save(OUT / f"{self.name}-still.webp", quality=88, method=6)
        total = round(sum(seconds for _, seconds in self.frames) * 1000)
        if self.name == "hero":
            pictures[0].save(OUT / "hero-first.webp", quality=88, method=6)
            run = subprocess.Popen([FFMPEG, "-hide_banner", "-v", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{self.width}x{self.height}", "-r", str(FPS), "-i", "-", "-c:v", "libx264", "-preset", "slow", "-crf", "21", "-tune", "animation", "-pix_fmt", "yuv420p", "-movflags", "+faststart", str(OUT / "hero.mp4")], stdin=subprocess.PIPE)
            for picture, seconds in self.frames:
                data = picture.tobytes()
                for _ in range(max(1, round(seconds * FPS))):
                    run.stdin.write(data)
            run.stdin.close()
            assert run.wait() == 0
            print(self.name, total, "ms", (OUT / "hero.mp4").stat().st_size // 1000, "KB")
            return
        # Same pictures after each other become one that stays longer.
        kept = [[pictures[0], self.frames[0][1]]]
        for picture, seconds in self.frames[1:]:
            if ImageChops.difference(picture, kept[-1][0]).getbbox():
                kept.append([picture, seconds])
            else:
                kept[-1][1] += seconds
        file = OUT / f"{self.name}.webp"
        kept[0][0].save(file, save_all=True, append_images=[p for p, _ in kept[1:]], duration=[round(s * 1000) for _, s in kept], loop=0, quality=86, method=3, minimize_size=False, allow_mixed=False, kmax=400, kmin=200)
        print(self.name, total, "ms", len(kept), "pictures", file.stat().st_size // 1000, "KB")


DROPS = {"hero": ["MOV", "HEIC", "WAV"], "folders": ["HEIC", "HEIC", "HEIC"]}


def play(folder, name):
    """A film of the app, from what SiteFilms saved."""
    hero = name == "hero"
    film = Film(name, 1800, 1200, dark=True) if hero else Film(name)
    shots = json.loads((folder / f"{name}.json").read_text())
    working = [shot for shot in shots if shot["name"].startswith("working")]
    most = 26 if hero else 16
    skip = {shot["name"] for i, shot in enumerate(working) if len(working) > most and round(i * most / len(working)) == round((i - 1) * most / len(working)) and i}
    for i, shot in enumerate(shots):
        if shot["name"] in skip:
            continue
        picture = Image.open(folder / f"{name}-{shot['name']}.png")
        zoom = (1500 if hero else 1000) / picture.width
        # Beside the main window, all have the usual bar of a Mac, which is lower.
        film.window(picture, zoom, shot["glass"], 9 if name in ("cut", "compare") and shot["name"] != "files" else 19)
        if shot["name"].startswith("working"):
            film.hold(0.1)
            continue
        if shot["name"].startswith("drag"):
            film.mouse = film.place(shot["to"]["X"], shot["to"]["Y"])
            film.hold(0.07)
            continue
        over = None
        if shot["list"]:
            over = film.open(Image.open(folder / shot["list"]["file"]), shot["list"]["X"], shot["list"]["Y"], zoom, shot["list"]["glass"])
        if shot["name"] == "empty":
            film.hold(0.35)
            film.mouse = (film.width * 0.97, film.height * 1.02)
            film.move((film.width * 0.5, film.height * 0.47), 0.9, drag=DROPS[name])
            continue
        last = i == len(shots) - 1
        film.hold(0.15 if shot["name"].startswith("typed") else 0.3 if shot["to"] else 0.5, over)
        if shot["name"].startswith("typed") and shot["name"] != "typed5":
            continue
        if last or shot["name"] == "done":
            film.still = len(film.frames) - 1
            film.hold(2.2, over)
        elif shot["to"]:
            film.move(film.place(shot["to"]["X"], shot["to"]["Y"]), 0.6, over)
            film.hold(0.12, over)
            film.click(over)
    film.save()


def taken(film, name, zoom, corner):
    """What scripts/site/mac.sh took of the screen of a Mac."""
    film.origin, film.scale = (-corner[0] * zoom, -corner[1] * zoom), zoom
    shown = desktop(film.width, film.height).copy()
    windows = json.loads((FOLDER / f"{name}.json").read_text())["windows"]
    # The picture of a window has its menus in it.
    left, top = min(window["x"] for window in windows), min(window["y"] for window in windows)
    right, bottom = max(window["x"] + window["width"] for window in windows), max(window["y"] + window["height"] for window in windows)
    picture = Image.open(FOLDER / windows[0]["file"]).convert("RGBA").resize((round((right - left) * zoom), round((bottom - top) * zoom)), Image.Resampling.LANCZOS)
    whole = Image.new("RGBA", picture.size, (*GLASS, 255))
    whole.alpha_composite(picture)
    there = picture.getchannel("A").point(lambda alpha: min(255, alpha * 2))  # glass is a little see-through
    x, y = map(round, film.place(left, top))
    shade = Image.new("L", shown.size)
    shade.paste(there, (x, y + round(film.width / 90)))
    shown.paste((0, 0, 0), (0, 0), shade.filter(ImageFilter.GaussianBlur(film.width / 52)).point(lambda alpha: round(alpha * 0.45)))
    shown.paste(whole.convert("RGB"), (x, y), there)
    film.base = shown


# On the screen of mac.sh: a photo, and "Convert with OddConverter" in its menu.
FINDER = {"photo": (371, 224), "entry": (465, 668)}


def menu():
    """The menu of Finder, and then what OddConverter shows."""
    film = Film("menu")
    zoom, corner = 1.12, (-46, 25)
    taken(film, "finder-files", zoom, corner)
    film.hold(0.5)
    film.move(film.place(*FINDER["photo"]), 0.7)
    film.click()
    taken(film, "finder-menu", zoom, corner)
    film.hold(0.2)
    film.move(film.place(*FINDER["entry"]), 0.9)
    taken(film, "finder-entry", zoom, corner)
    film.hold(0.3)
    film.still = len(film.frames) - 1
    film.hold(0.2)
    film.click()
    # Without this, WebP keeps parts of Finder that have nearly the same color.
    film.base = desktop(film.width, film.height).copy()
    film.hold(0.15)
    shots = json.loads((FOLDER / "menu.json").read_text())
    for shot in (shots[0], shots[-1]):
        picture = Image.open(FOLDER / f"menu-{shot['name']}.png")
        film.window(picture, 1000 / picture.width, shot["glass"])
        film.hold(1.4)
    film.save()


def commands():
    """The terminal of a Mac, while oddconverter works in it."""
    film = Film("commands")
    film.pointer = False
    files = sorted(FOLDER.glob("terminal-*.json"))
    times = [json.loads(file.read_text())["time"] for file in files]
    window = json.loads(files[0].read_text())["windows"][-1]
    zoom = min(1040 / window["width"], 700 / window["height"])
    corner = (window["x"] + (window["width"] - film.width / zoom) / 2, window["y"] + (window["height"] - film.height / zoom) / 2)
    for file, begin, end in zip(files, times, [*times[1:], times[-1] + 1.5]):
        taken(film, file.stem, zoom, corner)
        film.hold(min(end - begin, 0.1) if end != times[-1] + 1.5 else 1.5)
    film.still = len(film.frames) - 1
    film.save()


if __name__ == "__main__":
    drawn_films = {name: film for name, film, needs in (("menu", menu, "finder-entry.json"), ("commands", commands, "terminal-000.json")) if (FOLDER / needs).exists()}
    names = ONLY or [path.stem for path in FOLDER.glob("*.json") if (FOLDER / f"{path.stem}-files.png").exists() and path.stem not in ("menu", "three") or path.stem == "location"] + list(drawn_films)
    for name in names:
        drawn_films[name]() if name in drawn_films else play(FOLDER, name)
