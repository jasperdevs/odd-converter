"""Makes the files that the app converts in the films on the website (see films.py). Nothing in them is from anybody.

    python scripts/site/samples.py <folder> <ffmpeg>

Needs Pillow, pillow-heif, python-docx and numpy.
"""
import shutil
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import docx
from docx.oxml.ns import qn
import numpy as np
import pillow_heif
from PIL import Image, ImageDraw, ImageFilter

pillow_heif.register_heif_opener()
folder, ffmpeg = Path(sys.argv[1]) / "in", sys.argv[2]
folder.mkdir(parents=True, exist_ok=True)


def photo(seed, width, height, grain=9):
    """Hills in the evening: soft colors, a few edges, and the grain of a phone's camera."""
    rng = np.random.default_rng(seed)
    y, x = np.mgrid[0:height, 0:width].astype(np.float32)
    sky = np.array([250, 170, 120]) * (y / height)[..., None] + np.array([70, 110, 190]) * (1 - y / height)[..., None]
    for layer in range(6):
        line = height * (0.42 + layer * 0.09) + sum(np.sin(x[0] / width * f + rng.uniform(0, 6)) * height * 0.05 / (i + 1) for i, f in enumerate((5, 11, 23, 61, 140)))
        sky[y > line] = np.array([60, 90, 80]) * (1 - layer * 0.13) + rng.uniform(-8, 8, 3)
    rough = Image.fromarray(rng.integers(0, 255, (height // 3, width // 3), np.uint8)).resize((width, height), Image.Resampling.BICUBIC)
    picture = sky + (np.asarray(rough, np.float32)[..., None] - 128) * 0.12 + rng.normal(0, grain, (height, width, 1))
    return Image.fromarray(np.clip(picture, 0, 255).astype(np.uint8))


def run(*arguments):
    subprocess.run([ffmpeg, "-hide_banner", "-v", "error", "-y", *map(str, arguments)], check=True, stdin=subprocess.DEVNULL)


def photos():
    for i, name in enumerate(("IMG_2041", "IMG_2042", "IMG_2043")):
        photo(i, 4032, 3024, 6).save(folder / f"{name}.heic", quality=58 + i * 5)
    for i in range(3):
        photo(20 + i, 1654, 2339).save(folder / f"Page {i + 1}.jpg", quality=88)
    photo(9, 2480, 3508, 4).save(folder / "Scan.tif", compression="tiff_lzw")
    photo(30, 900, 600).save(folder / "Half downloaded.png")
    broken = (folder / "Half downloaded.png").read_bytes()
    (folder / "Half downloaded.png").write_bytes(broken[: len(broken) // 2])
    logo = Image.new("RGBA", (1200, 1200))
    ImageDraw.Draw(logo).ellipse((100, 100, 1100, 1100), fill=(11, 47, 184, 255), outline=(255, 255, 255, 255), width=40)
    logo.save(folder / "Logo.png")
    (folder / "Summer").mkdir(exist_ok=True)
    made = [folder / "Summer" / f"IMG_{3000 + i}.heic" for i in range(186)]
    for i in range(6):
        photo(40 + i, 2016, 1512, 6).save(made[i], quality=55 + i * 4)
    for i in range(6, len(made)):
        shutil.copyfile(made[i % 6], made[i])


def small():
    (folder / "Poster.svg").write_text('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 600 800"><path fill="#c83f02" d="M0 0h600v800H0z"/><circle cx="300" cy="330" r="190" fill="#fff"/></svg>' + "\n<!-- " + "." * 9000 + " -->\n")
    (folder / "Budget.csv").write_text("Month;Rent;Food;Travel\n" + "".join(f"2026-{m:02};{800 + m};{310 + m * 7};{45 * m % 130}\n" for m in range(1, 13)) * 40)
    (folder / "Settings.yaml").write_text("".join(f"service{i}:\n  name: Service {i}\n  port: {8000 + i}\n  active: true\n" for i in range(60)))
    tickets = [photo(60 + i, 1240, 1754).filter(ImageFilter.GaussianBlur(2)) for i in range(2)]
    tickets[0].save(folder / "Tickets.pdf", save_all=True, append_images=tickets[1:])
    steps = [photo(70, 420, 280, 2).rotate(np.sin(i / 24 * 6.283) * 8) for i in range(24)]
    steps[0].save(folder / "Dancing cat.gif", save_all=True, append_images=steps[1:], duration=50, loop=0)
    steps[0].save(folder / "Loading.webp", save_all=True, append_images=steps[1:], duration=50, loop=0)


def texts():
    for name, title, pages in (("Letter", "Our summer party", 1), ("Offer", "Offer 2026-118", 4)):
        document = docx.Document()
        for style in document.styles.element.iter(qn("w:rFonts")):  # one that every computer has
            style.attrib.clear()
            style.set(qn("w:ascii"), "Arial")
            style.set(qn("w:hAnsi"), "Arial")
        document.add_heading(title, 1)
        for page in range(pages):
            for _ in range(5):
                document.add_paragraph("Dear neighbors, on the first Saturday in July we would like to eat, talk, and dance with you in the yard behind the house. " * 3)
            table = document.add_table(rows=1, cols=2, style="Light Grid Accent 1")
            table.rows[0].cells[0].text, table.rows[0].cells[1].text = "What", "Who"
            for what, who in (("Salads", "Second floor"), ("Drinks", "Third floor"), ("Music", "Everyone")):
                cells = table.add_row().cells
                cells[0].text, cells[1].text = what, who
        document.save(folder / f"{name}.docx")
    (folder / "Notes.md").write_text("# Notes\n\n" + "- Buy **bread** and [cheese](https://example.com)\n" * 60)


def films():
    photo(5, 2240, 1260, 0).save(folder.parent / "wide.png")
    pan = ["-loop", "1", "-framerate", "30", "-i", folder.parent / "wide.png", "-f", "lavfi", "-i", "aevalsrc='0.2*sin(2*PI*t*(220+40*sin(t)))|0.2*sin(2*PI*t*330)':s=48000"]
    look = ["-vf", "crop=1920:1080:x='160+150*sin(t/2)':y=90,noise=alls=14:allf=t,format=yuv420p"]
    run(*pan, "-t", 16, *look, "-c:v", "libx264", "-preset", "veryfast", "-b:v", "24M", "-c:a", "aac", "-b:a", "192k", folder / "Birthday party.mov")
    run(*pan, "-t", 12, *look, "-c:v", "libx264", "-preset", "veryfast", "-b:v", "5M", "-c:a", "aac", "-b:a", "192k", folder.parent / "lecture.mkv")
    for i, times in enumerate((17, 22, 13)):
        run("-stream_loop", times, "-i", folder.parent / "lecture.mkv", "-c", "copy", folder / f"Lecture 0{i + 1}.mkv")
    run("-stream_loop", 8, "-i", folder.parent / "lecture.mkv", "-c", "copy", folder / "Concert.mp4")
    run(*pan[-4:], "-t", 180, "-c:a", "flac", folder / "Interview.flac")
    run(*pan[-4:], "-t", 74, "-ac", 1, folder / "Voice memo.wav")


with ThreadPoolExecutor(3) as pool:
    for done in [pool.submit(part) for part in (photos, small, texts, films)]:
        done.result()
