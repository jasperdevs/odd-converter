"""Measures how long OddConverter takes, beside other converters, with the same files.

    pip install pillow pillow-heif numpy psutil
    python scripts/speed/speed.py <folder> --ours <oddconverter> [--ffmpeg F] [--magick M] [--handbrake H] [--office O] [--runs 3] [--only name,...]

It makes the files itself (once, in <folder>), runs each converter several times, and prints the middle value.
The first run of each is not counted, so that everything is in memory for all of them.
Speeds depend on the computer. Only compare numbers of one run of this script with each other.
"""
import argparse
import csv
import json
import os
import platform
import random
import re
import shutil
import statistics
import subprocess
import sys
import threading
import time
import wave
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np
import pillow_heif
import psutil
from PIL import Image, ImageFilter

ask = argparse.ArgumentParser()
ask.add_argument("folder", type=Path)
for name in ("ours", "ffmpeg", "magick", "handbrake", "office"):
    ask.add_argument(f"--{name}")
ask.add_argument("--runs", type=int, default=3)
ask.add_argument("--only", default="")
ask.add_argument("--photos", type=int, default=100)
ask.add_argument("--json", type=Path)
given = ask.parse_args()
FILES, OUT = given.folder.resolve() / "files", given.folder.resolve() / "out"
QUIET = {"creationflags": subprocess.CREATE_NO_WINDOW} if os.name == "nt" else {}
pillow_heif.register_heif_opener()


def photo(seed):
    """12 megapixels with soft colors, edges, and the grain of a phone's camera."""
    rng = np.random.default_rng(seed)
    y, x = np.mgrid[0:3000, 0:4000].astype(np.float32)
    picture = np.array([250, 170, 120]) * (y / 3000)[..., None] + np.array([70, 110, 190]) * (1 - y / 3000)[..., None]
    for layer in range(6):
        line = 3000 * (0.4 + layer * 0.09) + sum(np.sin(x[0] / 4000 * f + rng.uniform(0, 6)) * 150 / (i + 1) for i, f in enumerate((5, 11, 23, 61, 140)))
        picture[y > line] = np.array([70, 100, 80]) * (1 - layer * 0.13) + rng.uniform(-20, 20, 3)
    rough = Image.fromarray(rng.integers(0, 255, (1000, 1333), np.uint8)).resize((4000, 3000), Image.Resampling.BICUBIC).filter(ImageFilter.GaussianBlur(1))
    picture += (np.asarray(rough, np.float32)[..., None] - 128) * 0.35 + rng.normal(0, 5, (3000, 4000, 1))
    return Image.fromarray(picture.clip(0, 255).astype(np.uint8))


def prepare():
    done = FILES / "done"
    if done.exists() and done.read_text() == str(given.photos):
        return
    shutil.rmtree(FILES, ignore_errors=True)
    for name in ("jpg", "heic", "png"):
        (FILES / name).mkdir(parents=True)

    def make(seed):
        picture = photo(seed)
        picture.save(FILES / f"jpg/{seed:03}.jpg", quality=92)
        picture.save(FILES / f"heic/{seed:03}.heic", quality=60)
        picture.resize((2000, 1500)).save(FILES / f"png/{seed:03}.png")

    with ThreadPoolExecutor(4) as pool:
        list(pool.map(make, range(8)))
    for n in range(8, given.photos):
        for name in ("jpg", "heic", "png"):
            shutil.copy(FILES / f"{name}/{n % 8:03}.{name}", FILES / f"{name}/{n:03}.{name}")
    run([given.ffmpeg, "-v", "error", "-y", "-loop", "1", "-framerate", "30", "-i", FILES / "jpg/001.jpg", "-f", "lavfi", "-i", "sine=440:r=48000", "-t", "40",
         "-vf", "crop=1920:1080:x='1000+900*sin(t/3)':y='900+700*cos(t/4)',noise=alls=6:allf=t", "-c:v", "libx264", "-preset", "veryfast", "-crf", "17", "-pix_fmt", "yuv420p", "-c:a", "aac", FILES / "video.mkv"])
    # As a phone records it. The other video can be copied into an MP4, this one has to be encoded again.
    run([given.ffmpeg, "-v", "error", "-y", "-i", FILES / "video.mkv", "-c:v", "libx265", "-preset", "veryfast", "-crf", "22", "-tag:v", "hvc1", "-c:a", "copy", FILES / "phone.mov"])
    with wave.open(str(FILES / "sound.wav"), "wb") as sound:
        sound.setnchannels(2)
        sound.setsampwidth(2)
        sound.setframerate(44100)
        t = np.arange(44100 * 600) / 44100
        left = np.sin(2 * np.pi * (220 + 40 * np.sin(t / 2)) * t) * 9000 + np.random.default_rng(1).normal(0, 900, t.size)
        sound.writeframes(np.stack([left, np.roll(left, 300)], 1).astype(np.int16).tobytes())
    pick = random.Random(1)
    with open(FILES / "table.csv", "w", newline="", encoding="utf-8") as file:
        table = csv.writer(file)
        table.writerow(["Number", "Name", "City", "Date", "Amount", "Paid", "Note", "Share"])
        for n in range(200_000):
            table.writerow([n, pick.choice(["Ana", "Björn", "Chloé", "Dmitri", "愛"]) + str(n % 997), pick.choice(["Berlin", "Zürich", "São Paulo", "Oslo"]), f"2026-{n % 12 + 1:02}-{n % 28 + 1:02}",
                            f"{pick.random() * 9000:.2f}", pick.choice(["yes", "no"]), "a note, with a comma" if n % 9 == 0 else "", f"{pick.random():.6f}"])
    done.write_text(str(given.photos))


def run(command, **more):
    subprocess.run([str(part) for part in command], check=True, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, **QUIET, **more)


def measure(command, cwd):
    """Seconds, and the most memory that it and what it started had at once."""
    start = time.perf_counter()
    process = subprocess.Popen([str(part) for part in command], cwd=cwd, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, **QUIET)
    most, seen = 0, threading.Event()

    def look():
        nonlocal most
        while not seen.wait(0.05):
            try:
                own = psutil.Process(process.pid)
                most = max(most, sum(each.memory_info().rss for each in [own, *own.children(recursive=True)]))
            except psutil.Error:
                pass

    watcher = threading.Thread(target=look)
    watcher.start()
    errors = process.stderr.read()
    code = process.wait()
    seconds = time.perf_counter() - start
    seen.set()
    watcher.join()
    if code:
        raise RuntimeError(f"{command[0]} ended with {code}: {errors.decode(errors='replace')[-400:]}")
    return seconds, most


def tasks():
    """What to do, and the command of each converter. {out} is an empty folder that each run gets."""
    ours, ffmpeg, magick, handbrake, office = given.ours, given.ffmpeg, given.magick, given.handbrake, given.office
    video, phone, sound, table = FILES / "video.mkv", FILES / "phone.mov", FILES / "sound.wav", FILES / "table.csv"

    def folder(name, to, quality):
        return {
            "OddConverter": ours and [ours, FILES / name, "--to", to, "-o", OUT],
            "ImageMagick": magick and [magick, "mogrify", "-path", OUT, "-format", to, "-quality", str(quality), *sorted((FILES / name).iterdir())],
        }

    yield "start", "Start, and say the version", {"OddConverter": ours and [ours, "--version"], "ImageMagick": magick and [magick, "-version"], "FFmpeg": ffmpeg and [ffmpeg, "-version"]}
    yield "one-heic", "One 12 MP HEIC photo to JPG", {
        "OddConverter": ours and [ours, FILES / "heic/000.heic", "--to", "jpg", "-o", OUT],
        "ImageMagick": magick and [magick, FILES / "heic/000.heic", "-quality", "90", OUT / "0.jpg"]}
    yield "heic", f"{given.photos} HEIC photos to JPG", folder("heic", "jpg", 90)
    yield "webp", f"{given.photos} JPG photos to WebP", folder("jpg", "webp", 86)
    yield "png", f"{given.photos} PNG pictures to JPG", folder("png", "jpg", 90)
    yield "video", "40 s of 1080p H.265 video to H.264, on the processor", {
        "OddConverter": ours and [ours, phone, "--to", "mp4", "--codec", "h264", "--graphics", "never", "-o", OUT],
        "HandBrake": handbrake and [handbrake, "--preset", "Fast 1080p30", "-i", phone, "-o", OUT / "v.mp4"],
        "FFmpeg": ffmpeg and [ffmpeg, "-i", phone, "-c:v", "libx264", OUT / "v.mp4"]}
    yield "copy", "MKV to MP4, as the app does it by itself", {
        "OddConverter": ours and [ours, video, "--to", "mp4", "-o", OUT],
        "HandBrake": handbrake and [handbrake, "--preset", "Fast 1080p30", "-i", video, "-o", OUT / "v.mp4"],
        "FFmpeg": ffmpeg and [ffmpeg, "-i", video, "-c", "copy", OUT / "v.mp4"]}
    yield "sound", "10 minutes of WAV to MP3", {
        "OddConverter": ours and [ours, sound, "--to", "mp3", "-o", OUT],
        "FFmpeg": ffmpeg and [ffmpeg, "-i", sound, "-b:a", "192k", OUT / "s.mp3"]}
    yield "table", "A CSV of 200,000 rows to Excel", {
        "OddConverter": ours and [ours, table, "--to", "xlsx", "-o", OUT],
        "LibreOffice": office and [office, "--headless", "--convert-to", "xlsx", "--outdir", OUT, table]}


def version(command, pattern):
    text = subprocess.run(command, capture_output=True, stdin=subprocess.DEVNULL, **QUIET)
    found = re.search(pattern, (text.stdout + text.stderr).decode(errors="replace"))
    return found[1] if found else ""


def processor():
    if os.name == "nt":
        return version(["powershell", "-NoProfile", "-Command", "(Get-CimInstance Win32_Processor).Name"], r"(\S.*\S)")
    return version(["lscpu"], r"Model name:\s*(.*)") if sys.platform == "linux" else version(["sysctl", "-n", "machdep.cpu.brand_string"], r"(.*)")


NUMBER = r"(\d+\.\d+(?:[.-]\d+)*)"
versions = {app: version(command, pattern) for app, command, pattern in (
    ("OddConverter", [given.ours, "--version"], NUMBER), ("ImageMagick", [given.magick, "-version"], "ImageMagick " + NUMBER), ("FFmpeg", [given.ffmpeg, "-version"], "version " + NUMBER),
    ("HandBrake", [given.handbrake, "--version"], "HandBrake " + NUMBER), ("LibreOffice", [given.office, "--version"], "LibreOffice " + NUMBER)) if command[0]}
print(versions)
prepare()
results = []
for name, about, commands in tasks():
    if given.only and name not in given.only.split(","):
        continue
    print(f"\n{about}")
    for app, command in commands.items():
        if not command:
            continue
        runs = []
        for n in range(given.runs + 1):
            shutil.rmtree(OUT, ignore_errors=True)
            OUT.mkdir(parents=True)
            runs.append(measure(command, OUT))
        seconds = statistics.median(each[0] for each in runs[1:])
        size = sum(file.stat().st_size for file in OUT.rglob("*") if file.is_file())
        memory = max(each[1] for each in runs)
        print(f"  {app:14} {seconds:8.2f} s   {memory / 2**20:6.0f} MB of memory   {size / 1e6:8.1f} MB made   ({', '.join(f'{each[0]:.2f}' for each in runs[1:])})", flush=True)
        results.append({"task": name, "about": about, "app": app, "seconds": round(seconds, 3), "memory": memory, "made": size})
shutil.rmtree(OUT, ignore_errors=True)
print(f"\n{platform.platform()}, {psutil.cpu_count(logical=False)} cores, {psutil.cpu_count()} threads, {psutil.virtual_memory().total / 2**30:.0f} GB")
if given.json:
    given.json.write_text(json.dumps({"date": time.strftime("%Y-%m-%d"), "system": platform.platform(), "processor": processor(), "threads": psutil.cpu_count(), "memory": round(psutil.virtual_memory().total / 2**30), "runs": given.runs, "versions": versions, "results": results}, indent=1))
