"""Finds every text that people see in the app, and says what is missing or wrong in the translations.

    python scripts/texts/check.py            checks src/OddConverter/Localization/*.json
    python scripts/texts/check.py --list     prints the texts, as JSON

A text is written in English in the code, and is the key of its translations. So changing a text means changing the key.
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / "src"
# Single words that people see. Other single words in the code are names.
WORDS = {"Animations", "Pictures", "Videos", "Sound", "Subtitles", "Tables", "Pages", "Automatic", "Bitrate", "Done", "Failed", "Stopped", "Close", "Settings", "Convert", "Progress",
         "Cancel", "Stop", "On", "Off", "Converting", "Appearance", "Language", "Updates", "About", "General", "Speed", "Free", "Pause", "Replace", "Resume", "Help", "Links", "Support", "Website", "Donate", "Privacy", "Licenses", "Logs", "Error", "Text"} - {"Error", "Text"}
NAMES = {"Discord"}
# These have spaces, but only programs read them, or they are what FFmpeg says.
NOT_SEEN = re.compile(r"^(Display P3|Adobe RGB|No space left|Disk full|Permission denied|Invalid data found|Error opening input|Segoe |OddConverter( Data)?$|OddConverter $|--|-//|[a-z]|Input #0|24 bit|Duration|\d|[,(\]{)/\\^<]|Nothing arrived for|\.)(?!(?:\d+|name)\} )|Convert with OddConverter\.workflow|\\n|<\?xml")
SKIP = ("AppCommands.cs", "MediaInfo.cs", "PdfWriter.cs.x")


def strings(line, at=0, inside=False):
    """Every text in quotes with what comes before it, also inside the braces of one that is put together ($"..."), which itself is not one."""
    begin, depth = at, 0
    while at < len(line):
        sign = line[at]
        if sign == "'" and re.match(r"'(\\.[^']*|[^'\\])'", line[at:]):
            at += re.match(r"'(\\.[^']*|[^'\\])'", line[at:]).end()
            continue
        if inside and sign in "{}":
            depth += 1 if sign == "{" else -1
            if depth < 0:
                return at
        if sign == '"':
            start, together, raw = at, "$" in line[max(begin, at - 2):at], "@" in line[max(begin, at - 2):at]
            at += 1
            while at < len(line) and line[at] != '"':
                if line[at] == "\\" and not raw:
                    at += 1
                elif together and line[at] in "{}" and line[at:at + 2] in ("{{", "}}"):
                    at += 1
                elif together and line[at] == "{":
                    at = yield from strings(line, at + 1, True)
                at += 1
            if not together and not raw and not (start and re.match(r"\w", line[start - 1])):
                yield line[start + 1:at], line[:start]
        at += 1
    return at


def texts():
    found = {}
    files = [*(SRC / "OddConverter").rglob("*.cs"), *(SRC / "OddConverter.Desktop").glob("*.cs"), *(SRC / "OddConverter.Engine").glob("*.cs"), *(SRC / "OddConverter.Engine/App").glob("*.cs")]
    for file in sorted(files):
        if {"obj", "bin"} & set(file.parts) or file.name in SKIP:
            continue
        for number, line in enumerate(file.read_text(encoding="utf-8-sig").splitlines(), 1):
            if line.strip().startswith("//"):
                continue
            for text, before in strings(line):
                text = text.replace('\\"', '"')
                seen = text in WORDS or (" " in text and re.search("[a-z]{2}", text) and (text.startswith("{") and re.match(r"\{(\d|name)\} ", text) or text[0].isupper()) and not NOT_SEEN.search(text))
                shown = re.search(r"\b(T|Heading|Opens|Setting|Answer|IconButton|Labelled|Typed|Here|Choice|Field|Side|Number|Tick)\((?:'[^']+', )?$", before)
                if shown and not seen and re.fullmatch(r"[A-Z][a-z]+(\.\.\.)?", text):
                    seen = text not in NAMES
                if seen:
                    found.setdefault(text, f"{file.relative_to(SRC).as_posix()}:{number}")
    for file in sorted((SRC / "OddConverter/UI").glob("*.xaml")):
        for match in re.finditer(r'(?:Text|Content|Title|ToolTip|AutomationProperties.Name)="([A-Z][^"{]*)"', file.read_text(encoding="utf-8-sig")):
            if match[1] != "OddConverter":
                found.setdefault(match[1], file.relative_to(SRC).as_posix())
    return found


def marks(text):
    return sorted(re.findall(r"\{\d\}", text))


if __name__ == "__main__":
    all_ = texts()
    if "--list" in sys.argv:
        print(json.dumps(list(all_), ensure_ascii=False, indent=1))
        sys.exit()
    wrong = 0
    for file in sorted((SRC / "OddConverter/Localization").glob("*.json")):
        try:
            there = json.loads(file.read_text(encoding="utf-8"))
        except ValueError as problem:
            print(f"{file.name}: {problem}")
            wrong += 1
            continue
        for text, where in all_.items():
            if text not in there:
                print(f"{file.name}: missing, from {where}: {text}")
            elif not there[text].strip() or marks(there[text]) != marks(text) or "OddConverter" in text and "OddConverter" not in there[text]:
                print(f"{file.name}: something from the English one is not in it: {text}")
            else:
                continue
            wrong += 1
        for text in there.keys() - all_.keys():
            print(f"{file.name}: not used: {text}")
            wrong += 1
    print(f"{len(all_)} texts, {wrong} mistakes")
    sys.exit(1 if wrong else 0)
