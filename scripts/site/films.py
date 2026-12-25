"""Makes the films on the website out of pictures of the real app.

    python scripts/site/samples.py <folder> <ffmpeg>     files to convert
    ODDCONVERTER_SITE_FILMS=<folder> …SiteFilms          the app converts them, and saves how that looks
    python scripts/site/films.py <folder> <ffmpeg> [film…]

What it adds is the desktop behind the window, the mouse, and the files that are dropped. Needs Pillow and numpy.
"""
import json
import math
import re
import subprocess
import sys
from functools import lru_cache
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parents[2]
FOLDER, FFMPEG, ONLY = Path(sys.argv[1]), sys.argv[2], sys.argv[3:]
OUT = ROOT / "site/public/assets/site"
BLUE = (11, 47, 184)
FPS = 30
FONTS = Path("C:/Windows/Fonts")


def font(size, name="segoeui.ttf"):
    return ImageFont.truetype(str(FONTS / name), round(size))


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
def desktop(width, height, light):
    if light:
        # Soft light from two corners, so a window stands out on it and it on the blue page.
        small = Image.new("RGB", (90, 60))
        small.putdata([mix((205, 218, 255), (120, 150, 246), (90, 214, 226), x / 89, y / 59) for y in range(60) for x in range(90)])
        return small.resize((width, height), Image.Resampling.BICUBIC)
    back = Image.new("RGB", (width, height), BLUE)
    for x, y, size, turn in ((0.02, 0.05, 0.62, 0.3), (0.98, 0.95, 0.75, 1.0), (0.95, -0.02, 0.34, 0.6), (0.03, 1.0, 0.36, 0.1)):
        size = round(size * width)
        back.paste((24, 62, 206), (round(x * width - size / 2), round(y * height - size / 2)), shape(size, LOGO, turn))
    return back


def mix(a, b, c, x, y):
    right, low = x * 0.8 + y * 0.2, max(0.0, y - x * 0.5) ** 1.5
    return tuple(round((p * (1 - right) + q * right) * (1 - low * 0.8) + r * low * 0.8) for p, q, r in zip(a, b, c))


def rounded(picture, radius):
    mask = Image.new("L", (picture.width * 2, picture.height * 2))
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, mask.width - 1, mask.height - 1), radius * 2, fill=255)
    return mask.resize(picture.size, Image.Resampling.LANCZOS)


def put(back, picture, at, radius, shadow=0.36, spread=34):
    """A window with its shadow."""
    mask = rounded(picture, radius)
    dark = Image.new("L", back.size)
    dark.paste(mask.point(lambda v: round(v * shadow)), (round(at[0]), round(at[1] + spread * 0.45)))
    back.paste((4, 10, 40), (0, 0), dark.filter(ImageFilter.GaussianBlur(spread * 0.6)))
    back.paste(picture.convert("RGB"), (round(at[0]), round(at[1])), mask)


@lru_cache
def pointer(size):
    points = [(0, 0), (0, 17), (4, 13.4), (6.6, 19.6), (9.4, 18.4), (6.9, 12.4), (12.2, 12.2)]
    big = Image.new("RGBA", (size * 3, size * 3))
    draw = ImageDraw.Draw(big)
    at = [(x * size * 3 / 24 + size * 0.2, y * size * 3 / 24 + size * 0.2) for x, y in points]
    draw.polygon(at, fill=(0, 0, 0, 255))
    draw.line([*at, at[0], at[1]], fill=(255, 255, 255, 255), width=round(size * 0.17), joint="curve")
    return big.resize((size, size), Image.Resampling.LANCZOS)


@lru_cache
def paper(kind, size):
    """A file as it hangs on the mouse while it is dragged."""
    card = Image.new("RGBA", (size, round(size * 1.25)))
    draw = ImageDraw.Draw(card)
    draw.rounded_rectangle((0, 0, card.width - 1, card.height - 1), size // 9, fill=(255, 255, 255, 255), outline=(200, 208, 235, 255), width=max(1, size // 50))
    draw.text((size / 2, card.height / 2), kind, font=font(size * 0.29, "seguisb.ttf"), fill=(*BLUE, 255), anchor="mm")
    return card


class Film:
    def __init__(self, name, width=1200, height=800, light=False):
        self.name, self.width, self.height, self.light = name, width, height, light
        self.frames, self.mouse, self.base, self.origin, self.scale, self.still = [], (width * 0.82, height * 0.96), None, (0, 0), 1, None

    def window(self, picture, zoom):
        """What the window shows from now on."""
        size = (round(picture.width * zoom), round(picture.height * zoom))
        self.origin, self.scale = ((self.width - size[0]) / 2, (self.height - size[1]) / 2), zoom * 2.5
        back = desktop(self.width, self.height, self.light).copy()
        put(back, picture.resize(size, Image.Resampling.LANCZOS), self.origin, 8 * self.scale, spread=self.width / 32)
        self.base = back

    def place(self, x, y):
        return self.origin[0] + x * self.scale, self.origin[1] + y * self.scale

    def frame(self, seconds, over=None, at=None, drag=None, press=0.0):
        shown, at = self.base.copy(), at or self.mouse
        if over:
            shown.paste(over[0], over[1], over[0])
        size = round(self.width / 30)
        if drag:
            for i, kind in reversed(list(enumerate(drag[:3]))):
                card = paper(kind, round(size * 1.7)).rotate(-8 * i + 5, expand=True, resample=Image.Resampling.BICUBIC)
                shown.paste(card, (round(at[0] + size * (0.3 + 0.75 * i)), round(at[1] + size * (0.35 + 0.1 * i))), card)
        if press:
            ring = Image.new("L", shown.size)
            r = size * (0.35 + press * 0.75)
            ImageDraw.Draw(ring).ellipse((at[0] - r, at[1] - r, at[0] + r, at[1] + r), fill=round(110 * (1 - press)))
            shown.paste(BLUE, (0, 0), ring)
        arrow = pointer(size)
        shown.paste(arrow, (round(at[0] - size * 0.07), round(at[1] - size * 0.07)), arrow)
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
    film = Film(name, 1800, 1200, light=True) if hero else Film(name)
    shots = json.loads((folder / f"{name}.json").read_text())
    zoom = 0.9 if hero else 0.72
    working = [shot for shot in shots if shot["name"].startswith("working")]
    most = 26 if hero else 16
    skip = {shot["name"] for i, shot in enumerate(working) if len(working) > most and round(i * most / len(working)) == round((i - 1) * most / len(working)) and i}
    for i, shot in enumerate(shots):
        if shot["name"] in skip:
            continue
        film.window(Image.open(folder / f"{name}-{shot['name']}.png").convert("RGB"), zoom)
        if shot["name"].startswith("working"):
            film.hold(0.1)
            continue
        over = None
        if shot["list"]:
            list_ = Image.open(folder / shot["list"]["file"]).convert("RGBA")
            list_ = list_.resize((round(list_.width * zoom), round(list_.height * zoom)), Image.Resampling.LANCZOS)
            x, y = film.place(shot["list"]["X"], shot["list"]["Y"])
            over = (list_, (round(x), round(y)))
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


def menu():
    """Explorer is drawn. What the menu says is what OddConverter puts there."""
    film = Film("menu")
    for step in ("files", "menu"):
        window = Image.new("RGB", (980, 640), (255, 255, 255))
        draw = ImageDraw.Draw(window)
        draw.rectangle((0, 0, 980, 64), fill=(243, 243, 243))
        draw.text((32, 32), "Photos", font=font(26), fill=(30, 30, 30), anchor="lm")
        for n, x in enumerate((860, 930)):
            draw.text((x, 32), "\uE922\uE8BB"[n], font=font(19, "SegoeIcons.ttf"), fill=(30, 30, 30), anchor="mm")
        thumbs = sorted((FOLDER / "in").glob("IMG_*.heic"))
        import pillow_heif
        pillow_heif.register_heif_opener()
        for n in range(6):
            x, y = 40 + n % 4 * 232, 100 + n // 4 * 250
            if n < 3:
                draw.rounded_rectangle((x - 12, y - 12, x + 212, y + 214), 8, fill=(204, 228, 247))
            thumb = Image.open(thumbs[n % 3]).resize((200, 150), Image.Resampling.LANCZOS)
            window.paste(thumb if n < 3 else thumb.transpose(Image.Transpose.FLIP_LEFT_RIGHT), (x, y))
            draw.text((x + 100, y + 180), f"IMG_{2041 + n}.heic", font=font(22), fill=(30, 30, 30), anchor="mm")
        if step == "menu":
            put(window, card := Image.new("RGB", (460, 372), (249, 249, 249)), (380, 200), 12, 0.3, 26)
            draw = ImageDraw.Draw(window)
            for n, words in enumerate(("Open", "Convert with OddConverter", "Copy", "Rename", "Delete", "Properties")):
                y = 212 + n * 58
                if n == 1:
                    draw.rounded_rectangle((388, y + 3, 832, y + 55), 6, fill=(232, 238, 255))
                    mark = shape(30, LOGO)
                    window.paste(BLUE, (404, y + 14), mark)
                draw.text((452, y + 29), words, font=font(24), fill=(30, 30, 30), anchor="lm")
        film.window(window, 1)
        film.scale = 1
        film.hold(0.4)
        if step == "files":
            film.move(film.place(385, 205), 0.7)
        else:
            film.move(film.place(610, 298), 0.6)
        film.click()
    film.hold(0.2)
    film.window(Image.open(FOLDER / "menu-files.png").convert("RGB"), 0.72)
    film.still = len(film.frames) - 5
    film.hold(1.2)
    film.window(Image.open(FOLDER / "menu-done.png").convert("RGB"), 0.72)
    film.hold(1.6)
    film.save()


def commands():
    """A terminal, with what oddconvert really says."""
    film = Film("commands")
    lines = []

    def show(typed=None, cursor=True):
        window = Image.new("RGB", (1040, 600), (12, 12, 12))
        draw = ImageDraw.Draw(window)
        draw.rectangle((0, 0, 1040, 56), fill=(32, 32, 32))
        draw.text((30, 28), "Terminal", font=font(22), fill=(230, 230, 230), anchor="lm")
        mono, y = font(25, "consola.ttf"), 84
        for text, color in [*lines, *([(typed + ("█" if cursor else ""), (242, 242, 242))] if typed is not None else [])]:
            draw.text((30, y), text, font=mono, fill=color)
            y += 37
        film.window(window, 1)

    prompt = "PS C:\\Photos> "
    for command, answers in COMMANDS:
        for n in range(0, len(command) + 1, 2):
            show(prompt + command[:n])
            film.hold(0.06)
        show(prompt + command)
        film.hold(0.35)
        lines.append((prompt + command, (242, 242, 242)))
        for answer in answers:
            lines.append((answer, (150, 200, 255)))
            show()
            film.hold(0.16)
        lines.append(("", (0, 0, 0)))
    film.still = len(film.frames) - 1
    show(prompt)
    film.hold(2)
    film.save()


COMMANDS = [
    ("oddconvert Summer --to jpg", json.loads((FOLDER / "commands.json").read_text())[0] if (FOLDER / "commands.json").exists() else []),
    ('oddconvert "Birthday party.mov" --fit 10MB', json.loads((FOLDER / "commands.json").read_text())[1] if (FOLDER / "commands.json").exists() else []),
]

if __name__ == "__main__":
    drawn_films = {"menu": menu, "commands": commands}
    names = ONLY or [path.stem for path in FOLDER.glob("*.json") if (FOLDER / f"{path.stem}-files.png").exists() or path.stem == "location"] + list(drawn_films)
    for name in names:
        drawn_films[name]() if name in drawn_films else play(FOLDER, name)
