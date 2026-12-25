"""Puts what the workflow "Speed" measured into docs-internal/SPEED.md and onto the website.

    gh run download <run> -D measured
    python scripts/speed/table.py measured [--version 1.0.0]
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).parents[2]
FOLDER = Path(sys.argv[1])
VERSION = sys.argv[3] if len(sys.argv) > 3 else None
parts = [json.loads(file.read_text(encoding="utf-8")) for file in sorted(FOLDER.rglob("speed.json"))]
if not parts:
    sys.exit("There is no speed.json in that folder.")
versions = {name: number for part in parts for name, number in part["versions"].items() if number}
versions["OddConverter"] = VERSION or versions["OddConverter"]
results = [result for part in parts for result in part["results"]]


def when(day):
    year, month, date = day.split("-")
    return f"{['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'][int(month) - 1]} {int(date)}, {year}"


def computer(part):
    # Marks of trade and the kind of socket say nothing to anybody.
    name = re.sub(r"\((R|TM)\)|\s+\d+-Core Processor|\s+CPU @.*", "", part["processor"]).strip()
    return f"{name} ({part['threads']} threads), {part['memory']} GB"


def shown(seconds):
    return f"{seconds * 1000:.0f} ms" if seconds < 1 else f"{seconds:.1f} s" if seconds < 60 else f"{seconds / 60:.1f} min"


def table(task):
    runs = [result for result in results if result["task"] == task]
    if not runs:
        return ""
    rows = "".join(f"| {run['app']} {versions.get(run['app'], '')} | {shown(run['seconds'])} | {run['memory'] / 2**20:.0f} MB | {run['made'] / 1e6:.1f} MB |\n" for run in runs)
    return f"| {runs[0]['about']} | Time | Memory | Result |\n|---|---|---|---|\n{rows}\n"


def first(task):
    lines = table(task).splitlines()
    return "\n".join("|".join(line.split("|")[:3]) + "|" for line in lines if line) + "\n"


where = " and ".join(dict.fromkeys(computer(part) for part in parts))
note = f"Measured on {when(max(part['date'] for part in parts))}, on a computer of GitHub with {where}, and Windows. The middle of {parts[0]['runs']} runs."
others = "".join(table(task) for task in ("video", "copy", "webp", "png", "one-heic", "sound", "table", "start"))
new = f"<!-- speed -->\n{first('heic')}\n{note}\n<!-- /speed -->\n\n{table('heic')}{others}"
file = ROOT / "docs-internal/SPEED.md"
text = file.read_text(encoding="utf-8")
text, count = re.subn(r"<!-- speed -->.*?(?=## )", lambda _: new, text, count=1, flags=re.S)
assert count, "SPEED.md has no place for it."
file.write_text(text, encoding="utf-8", newline="\n")

races = {"photos": "heic", "video": "video"}
site = {"date": max(part["date"] for part in parts), "computer": where, "tasks": {
    name: [{"name": f"{run['app']} {versions.get(run['app'], '')}".strip(), "ms": round(run["seconds"] * 1000)} for run in results if run["task"] == task] for name, task in races.items()}}
(ROOT / "site/src/data/speed.json").write_text(json.dumps(site, indent=2) + "\n", encoding="utf-8", newline="\n")
print(new)
