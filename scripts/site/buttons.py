"""Draws the buttons of the README. A picture on GitHub cannot load a font, so the letters are shapes (Onest, SIL Open Font License).

    python scripts/site/buttons.py
"""
import re
from pathlib import Path

from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "assets/readme"
font = instantiateVariableFont(TTFont(ROOT / "site/node_modules/@fontsource-variable/onest/files/onest-latin-wght-normal.woff2"), {"wght": 600})
glyphs, letters, unit = font.getGlyphSet(), font.getBestCmap(), font["head"].unitsPerEm
icons = (ROOT / "site/src/components/Icons.tsx").read_text(encoding="utf-8")
system = {name: re.search(rf'{name}: <svg[^>]*>(.*?)</svg>', icons, re.S).group(1) for name in ("Windows", "Mac", "Linux")}
LINE = 'fill="none" stroke="#fff" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"'
icon = {
    **system,
    "globe": f'<g {LINE}><circle cx="12" cy="12" r="9.500"/><path d="M2.500 12h19M12 2.500c6 6 6 13 0 19M12 2.500c-6 6-6 13 0 19"/></g>',
    "bug": f'<g {LINE}><path d="M4 21V4h14l-3 4.500 3 4.500H4"/></g>',
    "heart": '<path fill="#fff" d="M12 21C5 16 2 12.500 2 8.500a5.300 5.300 0 0 1 10-2.300 5.300 5.300 0 0 1 10 2.300c0 4-3 7.500-10 12.500z"/>',
}


def button(file, picture, text):
    x, shapes, size = 56, "", 20 / unit
    for letter in text:
        glyph, pen = glyphs[letters[ord(letter)]], SVGPathPen(glyphs, lambda v: f"{v:.0f}")
        glyph.draw(pen)
        if pen.getCommands():
            shapes += f'<path transform="translate({x:.1f} 31) scale({size:.4f} {-size:.4f})" d="{pen.getCommands()}"/>'
        x += glyph.width * size
    width = round(x + 22)
    (OUT / f"{file}.svg").write_text(
        f'<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="48" viewBox="0 0 {width} 48" role="img" aria-label="{text}"><rect width="{width}" height="48" rx="12" fill="#0b2fb8"/>'
        f'<g fill="#fff"><svg x="22" y="13" width="22" height="22" viewBox="0 0 24 24">{icon[picture]}</svg>{shapes}</g></svg>\n', encoding="utf-8", newline="\n")


OUT.mkdir(parents=True, exist_ok=True)
button("windows-x64", "Windows", "Most PCs (x64)")
button("windows-arm64", "Windows", "Arm64")
button("windows-portable", "Windows", "Portable ZIP")
button("mac-arm64", "Mac", "Apple silicon")
button("mac-x64", "Mac", "Intel")
button("linux-x64", "Linux", "Most computers (x64)")
button("linux-arm64", "Linux", "Arm64")
button("website", "globe", "Website")
button("report", "bug", "Report a problem")
button("kofi", "heart", "Donate on Ko-fi")
button("paypal", "heart", "Donate with PayPal")
