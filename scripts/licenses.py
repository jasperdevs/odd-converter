"""Writes licenses/rust.txt: every library in the Rust part of the app, and the text of its license.

    python scripts/licenses.py            writes it
    python scripts/licenses.py --check    fails when it is out of date
"""
import json
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
FILE = ROOT / "licenses/rust.txt"
# When there is a choice, the first of these is what the app uses.
FIRST = ["MIT", "Apache-2.0", "BSD-3-Clause", "Zlib"]


def used():
    data = json.loads(subprocess.run(["cargo", "metadata", "--format-version", "1", "--locked", "--manifest-path", ROOT / "core/Cargo.toml"], capture_output=True, check=True).stdout)
    nodes = {node["id"]: node for node in data["resolve"]["nodes"]}
    found, todo = set(), list(data["workspace_members"])
    while todo:
        if (one := todo.pop()) in found:
            continue
        found.add(one)
        # What only builds or tests it is not in the app.
        todo += [dep["pkg"] for dep in nodes[one]["deps"] if any(kind["kind"] is None for kind in dep["dep_kinds"])]
    return sorted((package for package in data["packages"] if package["id"] in found and package["source"]), key=lambda package: (package["name"], package["version"]))


def texts_of(package):
    folder = Path(package["manifest_path"]).parent
    files = [file for file in sorted(folder.iterdir()) if file.is_file() and re.match(r"(?i)(un)?licen[cs]e|copying|notice|copyright", file.name)]
    if len(files) > 1 and " OR " in (package["license"] or "").replace("/", " OR "):
        for name in FIRST:
            chosen = [file for file in files if name.split("-")[0].lower() in file.name.lower()]
            if chosen:
                files = chosen + [file for file in files if "notice" in file.name.lower() and file not in chosen]
                break
    return [file.read_text(encoding="utf-8", errors="replace").replace("\r\n", "\n").strip() for file in files]


same, without = {}, []
for package in used():
    name = f"{package['name']} {package['version']} ({package['license']})" + (f"\n  {package['repository']}" if package["repository"] else "")
    texts = texts_of(package)
    if not texts:
        without.append(name + (f"\n  By {', '.join(re.sub(r' *<.*?>', '', author) for author in package['authors'])}" if package["authors"] else ""))
    for text in texts:
        same.setdefault(text, []).append(name)

line = "=" * 80
parts = ["The libraries in the Rust part of OddConverter, and their licenses.\nMade by scripts/licenses.py. Don't edit it by hand."]
if without:
    parts.append("These come without a text of their own. MIT and Apache-2.0 are in THIRD-PARTY-NOTICES.md and further below.\n\n" + "\n".join(without))
parts += ["\n".join(names) + "\n\n" + text for text, names in sorted(same.items(), key=lambda one: one[1][0])]
result = f"\n\n{line}\n\n".join(parts) + "\n"
if "--check" in sys.argv:
    sys.exit(0 if FILE.exists() and FILE.read_text(encoding="utf-8") == result else "licenses/rust.txt is out of date. Run python scripts/licenses.py.")
FILE.write_text(result, encoding="utf-8", newline="\n")
print(len(used()), "libraries,", len(same), "texts,", len(without), "without one,", FILE.stat().st_size, "bytes")
