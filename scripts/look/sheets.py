"""Puts every moment of the films of tour.ps1 at which something changed on a sheet, with its time.

    python scripts/look/sheets.py <folder> <ffmpeg>
"""
import subprocess
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

folder, ffmpeg = Path(sys.argv[1]), sys.argv[2]
FPS, WIDE, ACROSS, MOST = 30, 460, 4, 28


def frames(film, width, height):
    pipe = subprocess.Popen([ffmpeg, "-v", "error", "-i", film, "-f", "rawvideo", "-pix_fmt", "rgb24", "-"], stdout=subprocess.PIPE)
    while len(data := pipe.stdout.read(width * height * 3)) == width * height * 3:
        yield np.frombuffer(data, np.uint8).reshape(height, width, 3)


for film in sorted(folder.glob("*.mkv")):
    seen = subprocess.run([ffmpeg, "-hide_banner", "-i", film], capture_output=True, text=True).stderr
    size = next(word.strip(",") for word in seen.split() if word.strip(",").replace("x", "").isdigit() and "x" in word and not word.startswith("0x"))
    width, height = map(int, size.split("x"))
    kept, before = [], None
    for number, frame in enumerate(frames(film, width, height)):
        small = frame[::4, ::4].astype(np.int16)
        change = 1.0 if before is None else float((np.abs(small - before).max(axis=2) > 24).mean())
        before = small
        if change > 0.002:
            kept.append((change, number, frame.copy() if len(kept) < 400 else None))
    # The largest changes, in their order. The last of a run of them is how it ends.
    most = {number for _, number, _ in sorted(kept, key=lambda one: -one[0])[:MOST]}
    chosen = [one for one in kept if one[1] in most and one[2] is not None]
    if not chosen:
        continue
    high = WIDE * height // width
    sheet = Image.new("RGB", (ACROSS * WIDE, -(-len(chosen) // ACROSS) * (high + 18)), "white")
    draw = ImageDraw.Draw(sheet)
    for i, (change, number, frame) in enumerate(chosen):
        at = (i % ACROSS * WIDE, i // ACROSS * (high + 18))
        sheet.paste(Image.fromarray(frame).resize((WIDE, high), Image.Resampling.LANCZOS), (at[0], at[1] + 18))
        draw.text((at[0] + 4, at[1] + 3), f"{number / FPS:.2f} s  {change:.0%}", "black")
    sheet.save(folder / f"{film.stem}.png")
    print(film.stem, len(kept), "moments")
