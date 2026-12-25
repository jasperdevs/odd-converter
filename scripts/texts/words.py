"""Holds every English text that people see against design/words.md in https://github.com/jasperdevs/odd-suite.

    python scripts/texts/words.py
"""
import json
import re
import sys

from check import ROOT, texts

NOT_OURS = """seamless effortless blazing lightning instantly easily simply intuitive beautiful stunning elegant delightful magic modern sleek robust secure
professional comprehensive user-friendly AI-powered smart intelligent cutting-edge revolutionary next-gen world-class ultimate best-in-class amazing supercharge
streamline empower elevate unlock unleash transform boost leverage utilize experience solution platform ecosystem workflow productivity hassle discover introducing
enjoy forever unfortunately sorry oops successfully please failed error invalid hotkey region directory program""".split()
WORD = re.compile(r"\b(" + "|".join(NOT_OURS) + r")(s|es|d|ed|ly)?\b", re.I)
MOST = 20


def look(where, text):
    text = re.sub(r"(?i)fast, free, open source,? and modern|^modern$", "", text)  # the four words of the family, and only there
    plain = re.sub(r"\{[^}]*\}", "9", re.sub(r"!\[|\]\([^)]*\)|`[^`]*`|<[^>]*>|https?://\S+", "", text))
    found = [f"the word {match[0]!r}" for match in WORD.finditer(plain)]
    found += [f"the mark {mark!r}" for mark in "\u2014\u2013;!" if mark in plain]
    for sentence in re.split(r"(?<=[.?!:])\s+|\n", plain):
        if (words := len(re.findall(r"[\w'.-]*\w", sentence))) > MOST:
            found.append(f"{words} words in {sentence.strip()[:70]!r}")
    for one in found:
        print(f"{where}: {one}")
    return len(found)


def lines(file):
    """The running text of a Markdown file: no code, tables, or settings at its top."""
    text = re.sub(r"\A---\n.*?\n---\n", "", file.read_text(encoding="utf-8"), flags=re.S)
    text = re.sub(r"```.*?```|<!--.*?-->", lambda match: "\n" * match[0].count("\n"), text, flags=re.S)
    for number, line in enumerate(text.splitlines(), 1):
        yield f"{file.relative_to(ROOT).as_posix()}:{number}", re.sub(r"^\s*([-*#>]|\d+\.)+\s*|&\w+;", "", "" if line.startswith("|") else line)


wrong = sum(look("app", text) for text in texts())
wrong += sum(look(f"site {key}", text) for key, text in json.loads((ROOT / "site/src/i18n/en.json").read_text(encoding="utf-8")).items())
for file in (ROOT / "README.md", ROOT / "docs/CHANGELOG.md", *sorted((ROOT / "site/src/blog").glob("*.md"))):
    if file.exists():
        wrong += sum(look(where, line) for where, line in lines(file))
print(f"{wrong} to look at")
sys.exit(1 if wrong else 0)
