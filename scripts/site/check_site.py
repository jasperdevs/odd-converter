"""Checks that the website of an Odd app is like the others: python check_site.py path/to/dist   (or its address)

Opens the pages in a browser that nobody sees, 1280, 390 and 320 wide, and says
- which heading or big number isn't Oddface 400 without letter spacing, and which language should not have it
- which heading is wider than its column
- what is in the menu besides Downloads, Donate, Discord, GitHub, or is missing there
- whether all-three.webp is there, in 1600 x 827 (or 2400 x 1240 for sharp screens), on the app's color
- which part of a page and which picture has the color of another app
- in which picture a Mac window has a colored sidebar or toolbar (it looks beside the three buttons of the window)

Ends with 1 when something is off. Needs `pip install playwright` and Edge, Chrome, or `playwright install chromium`.
From https://github.com/jasperdevs/odd-suite/blob/main/design/check_site.py. Copy it, and change it only there.
"""
import json, os, re, sys, threading, time
from collections import defaultdict
from concurrent.futures import ThreadPoolExecutor
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import unquote, urljoin, urlsplit
from playwright.sync_api import sync_playwright

# From tokens.json, written by build.py: the grounds an app may have.
GROUNDS = {
    "OddSnap": ["#0b2fb8", "#08228a", "#1b44d2"],
    "OddConverter": ["#c83f02", "#d9480f", "#942c02", "#d54407"],
    "OddPDFs": ["#c2141b", "#91020d", "#d6302e"],
    "OddClipboard": ["#0a7d45", "#015b30", "#1e874f"],
    "OddZip": ["#996403", "#b87900", "#704802", "#a26a06"],
    "OddUninstaller": ["#4b5563", "#343d49", "#5a6473"],
    "OddVoice": ["#6d28c9", "#51079f", "#7c3ddc"],
    "OddExplorer": ["#067a94", "#02586c", "#18819c"],
    "OddDownloader": ["#c81e78", "#980058", "#d63084"],
    "OddSuite": ["#15161a", "#000000", "#272930"],
}
WIDTHS = (1280, 390, 320)
NOT_IN_ODDFACE = ("ar", "bg", "el", "he", "hi", "ja", "ko", "ru", "th", "uk", "zh")

LOOK = r"""(plain) => {
  const found = [], say = (what, e) => found.push([what, (e.innerText || e.textContent).trim().replace(/\s+/g, ' ').slice(0, 60)]);
  const drawn = e => e.closest('[aria-hidden="true"], svg, kbd, code, button, textarea'), seen = e => e.checkVisibility({ visibilityProperty: true }) && e.getBoundingClientRect().width > 2;
  const font = e => { const s = getComputedStyle(e); return { size: parseFloat(s.fontSize), odd: /^["']?Oddface/.test(s.fontFamily), name: s.fontFamily.split(',')[0].replace(/["']/g, ''), weight: s.fontWeight, space: parseFloat(s.letterSpacing) || 0 }; };
  const judge = (kind, e, whole) => {
    const f = font(e);
    if (plain) { if (f.odd) say(`${kind} in Oddface, which does not have the letters of this language`, whole); return; }
    if (f.size < 18.99) { if (f.odd) say(`${kind} in Oddface under 19 px`, whole); return; }
    if (!f.odd) say(`${kind} in ${f.name}, not in Oddface`, whole);
    else if (f.weight !== '400') say(`${kind} with weight ${f.weight}, not 400`, whole);
    else if (f.space) say(`${kind} with letter-spacing ${f.space}px, not 0`, whole);
  };
  const texts = root => { const all = [], walk = document.createTreeWalker(root, NodeFilter.SHOW_TEXT); while (walk.nextNode()) if (walk.currentNode.data.trim()) all.push(walk.currentNode); return all; };
  for (const h of document.querySelectorAll('h1, h2, h3, .facts dt')) {
    if (!seen(h) || h.closest('[aria-hidden="true"]')) continue;
    const kind = h.localName === 'dt' ? 'the title of a fact' : h.localName, parts = new Set(texts(h).map(t => t.parentElement).filter(e => !e.closest('svg')));
    for (const e of parts) {
      if (!e.closest('small')) judge(kind, e, h);
      else if (font(e).odd) say(`a small inside a ${kind} in Oddface`, h);
    }
    const range = document.createRange(); range.selectNodeContents(h);
    const text = range.getBoundingClientRect(), column = h.parentElement.getBoundingClientRect();
    if (text.right > Math.min(column.right, innerWidth) + 1.5 || text.left < Math.max(column.left, 0) - 1.5) say(`${kind} wider than its column`, h);
  }
  for (const t of texts(document.body)) {
    const e = t.parentElement;
    if (/^[~+−-]?\d[\d.,\s]*(%|\+|×|x|k|K|M|KB|MB|GB|ms|s|min)?$/.test(t.data.trim()) && parseFloat(getComputedStyle(e).fontSize) >= 28 && !e.closest('h1, h2, h3') && !drawn(e) && seen(e)) judge('a big number', e, e);
  }
  if (!plain && !document.querySelector('link[rel="preload"][as="font"][href*="ddface"]')) found.push(['Oddface is not preloaded', '']);
  if (!plain && [...document.querySelectorAll('h1, h2, h3')].some(h => font(h).odd) && ![...document.fonts].some(f => /Oddface/.test(f.family) && f.status === 'loaded')) found.push(['Oddface does not load', '']);
  return found;
}"""

MENU = r"""() => [...document.querySelectorAll('header nav a, header nav button')].filter(e => e.checkVisibility() && e.getBoundingClientRect().width > 2).map(e => {
  const to = e.href || '';
  return /\/downloads\/?$/.test(to) ? 'Downloads' : /\/donate\/?$/.test(to) ? 'Donate' : to === 'https://discord.gg/SbqR2C2wBC' ? 'Discord' : /^https:\/\/github\.com\/jasperdevs\/[\w-]+\/?$/.test(to) ? 'GitHub' : `"${(e.getAttribute('aria-label') || e.innerText).trim()}"`;
})"""

PICTURES = """() => [...document.querySelectorAll('img, source, video')].flatMap(e => [e.currentSrc, e.src, e.poster, ...(e.srcset || '').split(',').map(s => s.trim().split(' ')[0])])
  .filter(Boolean).map(s => new URL(s, location.href)).filter(u => u.origin === location.origin && /\\.(webp|png|jpe?g|avif)$/i.test(u.pathname)).map(u => u.href.split('?')[0])"""

# Which app's color has the edge of a picture, or a large part of the page? Near enough is 7 in Lab, which one sees only side by side.
COLORS = r"""
const lab = ([r, g, b]) => { const l = [r, g, b].map(v => (v /= 255) <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4), f = t => t > 0.008856 ? Math.cbrt(t) : 7.787 * t + 16 / 116;
  const [x, y, z] = [[0.4124, 0.3576, 0.1805, 0.9505], [0.2126, 0.7152, 0.0722, 1], [0.0193, 0.1192, 0.9505, 1.089]].map(([p, q, s, w]) => f((p * l[0] + q * l[1] + s * l[2]) / w)); return [116 * y - 16, 500 * (x - y), 200 * (y - z)]; };
const shades = Object.entries(grounds).flatMap(([app, all]) => all.map(c => [app, lab([1, 3, 5].map(i => parseInt(c.slice(i, i + 2), 16)))]));
const whose = rgb => { const c = lab(rgb); let best = [null, 7]; for (const [app, s] of shades) { const far = Math.hypot(c[0] - s[0], c[1] - s[1], c[2] - s[2]); if (far < best[1]) best = [app, far]; } return best[0]; };
"""
EDGES = "async ([grounds, all]) => {" + COLORS + r"""
  // Finds red, yellow and green in a row, as every Mac window has them, and takes the color right beside them. They are on the sidebar or the toolbar itself, and what is further down can be a photo.
  const tinted = (px, w, h) => {
    const at = (x, y) => { const i = (Math.round(y) * w + Math.round(x)) * 4; return [px[i], px[i + 1], px[i + 2]]; };
    const red = ([r, g, b]) => r > 200 && g > 60 && g < 130 && b > 50 && b < 125 && r - g > 100, yellow = ([r, g, b]) => r > 200 && g > 150 && g < 210 && b < 110, green = ([r, g, b]) => g > 160 && r < 120 && b < 120;
    const out = [], done = [];
    for (let y = 2; y < h - 2; y += 2) for (let x = 2; x < w - 2; x++) {
      if (!red(at(x, y)) || done.some(([a, b, d]) => Math.abs(a - x) < d * 2 && Math.abs(b - y) < d * 2)) continue;
      let right = x; while (right < w - 1 && red(at(right, y))) right++;
      let up = y, down = y; const middle = (x + right) / 2; while (up > 0 && red(at(middle, up))) up--; while (down < h - 1 && red(at(middle, down))) down++;
      const d = down - up - 1, cy = (up + down) / 2;
      let left = middle, end = middle; while (left > 0 && red(at(left, cy))) left--; while (end < w - 1 && red(at(end, cy))) end++;
      const cx = (left + end) / 2, wide = end - left - 1;
      if (d < 7 || d > 60 || Math.abs(wide - d) > Math.max(2, d * 0.25)) continue;
      for (let step = d * 1.3; step < d * 2.2; step += 0.5) {
        if (cx + 2 * step >= w || !yellow(at(cx + step, cy)) || !green(at(cx + 2 * step, cy)) || yellow(at(cx + step / 2, cy))) continue;
        done.push([cx, cy, d]);
        const edge = cx - d * 1.15, some = []; if (edge < 1) break;
        for (let q = Math.max(1, cy - d); q < Math.min(h - 1, cy + d * 1.4); q += 1) some.push(lab(at(edge, q)));
        const mid = k => some.map(c => c[k]).sort((a, b) => a - b)[some.length >> 1];
        out.push([d, Math.hypot(mid(1), mid(2))]); break;
      }
    }
    const most = Math.max(...out.map(o => o[0]));     // a small window can be a picture inside the app
    return out.some(([d, c]) => d > most * 0.7 && c > 8);     // #26272B has 3, no color at all has 0
  };
  const look = async url => {
    try {
      const picture = await createImageBitmap(await (await fetch(url)).blob()), w = 60, h = 40, c = new OffscreenCanvas(w, h).getContext('2d');
      c.drawImage(picture, 0, 0, w, h);
      const px = c.getImageData(0, 0, w, h).data, votes = {}; let n = 0;
      for (let y = 1; y < h - 1; y++) for (let x = 1; x < w - 1; x++) if (x === 1 || y === 1 || x === w - 2 || y === h - 2) { n++; const i = (y * w + x) * 4, app = px[i + 3] > 250 && whose([px[i], px[i + 1], px[i + 2]]); if (app) votes[app] = (votes[app] || 0) + 1; }
      const [app, most] = Object.entries(votes).sort((a, b) => b[1] - a[1])[0] || [null, 0];
      const big = Math.min(1, 2400 / picture.width), W = Math.round(picture.width * big), H = Math.round(picture.height * big), all = new OffscreenCanvas(W, H).getContext('2d');
      all.drawImage(picture, 0, 0, W, H);
      return { url, width: picture.width, height: picture.height, app: most > n / 2 ? app : null, tinted: W >= 600 && tinted(all.getImageData(0, 0, W, H).data, W, H) };
    } catch { return { url, broken: true }; }
  };
  const out = []; for (let i = 0; i < all.length; i += 8) out.push(...await Promise.all(all.slice(i, i + 8).map(look))); return out;
}"""
PARTS = "(grounds) => {" + COLORS + r"""
  return [...document.querySelectorAll('body, body *')].filter(e => { const b = e.getBoundingClientRect(); return b.width * b.height > innerWidth * 200 && !e.closest('[data-app] [data-app]'); }).map(e => {
    const c = getComputedStyle(e).backgroundColor.match(/^rgb\((\d+), (\d+), (\d+)\)$/); return c && [whose(c.slice(1).map(Number)), e.className || e.localName]; }).filter(p => p && p[0]);
}"""


class Pages(SimpleHTTPRequestHandler):
    """What was built, under the path it has on GitHub Pages."""
    def __init__(self, prefix, folder, *a): self.prefix = prefix; super().__init__(*a, directory=folder)
    def log_message(self, *a): pass
    def translate_path(self, path): return super().translate_path("/" + path[len(self.prefix):] if path.startswith(self.prefix) else "/nothing here")


def browser(p):
    for channel in ("msedge", "chrome", None):
        try: return p.chromium.launch(channel=channel, headless=True)
        except Exception as problem: last = problem
    raise last


class Check:
    def __init__(self, where):
        self.files, self.faults = [], defaultdict(lambda: defaultdict(set))
        if where.startswith("http"):
            self.base = where.rstrip("/") + "/"
        else:
            start = open(os.path.join(where, "index.html"), encoding="utf-8").read()
            address = re.search(r'<link[^>]*rel="canonical"[^>]*>', start)
            prefix = urlsplit(re.search(r'href="([^"]+)"', address[0])[1]).path if address else "/"
            ThreadingHTTPServer.request_queue_size = 128
            server = ThreadingHTTPServer(("127.0.0.1", 0), partial(Pages, prefix, where))
            threading.Thread(target=server.serve_forever, daemon=True).start()
            self.base = f"http://127.0.0.1:{server.server_port}{prefix}"
            self.files = [urljoin(self.base, os.path.relpath(os.path.join(d, f), where).replace(os.sep, "/")) for d, _, all in os.walk(where) for f in all if re.search(r"\.(webp|png|jpe?g|avif)$", f)]

    def fault(self, what, where="", example=""): self.faults[what][where].add(example)

    def open(self, page, name):
        page.goto(self.base + name, wait_until="load", timeout=30000)
        page.evaluate("document.fonts.ready")
        page.wait_for_timeout(150)

    def find_pages(self):
        with sync_playwright() as p:
            b = browser(p); page = self.context(b).new_page(); self.open(page, "")
            app = page.evaluate("[document.documentElement.dataset.app, document.querySelector('link[rel=canonical]')?.href, document.title]")
            text = page.evaluate("fetch('sitemap.xml').then(r => r.ok ? r.text() : '', () => '')")
            menus = {}
            for width in WIDTHS[:2]:
                page.set_viewport_size(dict(width=width, height=900)); page.wait_for_timeout(120); menus[width] = page.evaluate(MENU)
            home = urlsplit(app[1]).path if app[1] else urlsplit(self.base).path
            links = [urlsplit(unquote(u)).path for u in re.findall(r"<loc>([^<]+)</loc>", text)] or [urlsplit(u).path for u in page.eval_on_selector_all("a[href]", "all => all.filter(a => a.origin === location.origin).map(a => a.href)")]
            b.close()
        known = {n.lower(): n for n in GROUNDS}
        hints = [app[0] or "", urlsplit(self.base).path.strip("/").replace("-", ""), home.strip("/").replace("-", ""), re.split(r" [-–|] ", app[2])[0], re.split(r" [-–|] ", app[2])[-1]] + ["OddSnap"] * ("getoddsnap" in (app[1] or self.base))
        self.app = next((known[h.lower()] for h in hints if h.lower() in known), None)
        if not self.app: sys.exit("Which app is this? Add <html data-app=\"OddZip\">, see design/color.md.")
        if self.app != "OddSnap" and app[0] != self.app: self.fault(f'<html data-app="{self.app}"> is missing, so the page has no color of its own')
        for width, menu in menus.items():
            if menu != ["Downloads", "Donate", "Discord", "GitHub"]: self.fault(f"the menu at {width} is {', '.join(menu) or 'empty'}. It has to be Downloads, Donate, Discord, GitHub")
        names = list(dict.fromkeys([""] + [l[len(home):] for l in links if l.startswith(home) and not re.search(r"\.\w+$", l)]))
        other = [n for n in names if re.match(r"^[a-z]{2}(-[a-z]+)?/", n)]
        # Every page in English, and the first one in every other language.
        return [n for n in names if n not in other][:40] + [n for n in other if n.count("/") == 1]

    def context(self, b):
        c = b.new_context(viewport=dict(width=WIDTHS[0], height=900), reduced_motion="reduce")
        # Nobody else is asked, so GitHub's numbers can be missing. The site has to stand that anyway.
        c.route(lambda url: not url.startswith((self.base, "data:", "blob:")), lambda route: route.abort())
        return c

    def look(self, names):
        pictures = set()
        with sync_playwright() as p:
            b = browser(p); context = self.context(b)
            for name in names:
                page, at = context.new_page(), "/" + name
                try: self.open(page, name)
                except Exception as problem: self.fault("does not open", at, str(problem).split("\n")[0]); continue
                lang = page.evaluate("document.documentElement.lang") or "en"
                for width in WIDTHS:
                    page.set_viewport_size(dict(width=width, height=900)); page.wait_for_timeout(120)
                    for what, example in page.evaluate(LOOK, lang.split("-")[0] in NOT_IN_ODDFACE): self.fault(what + (f", at {width}" if "wider" in what else ""), at, example)
                    if width == WIDTHS[0]:
                        page.evaluate("async () => { for (let y = 0; y < document.body.scrollHeight; y += 800) { scrollTo(0, y); await new Promise(r => setTimeout(r, 25)); } }")
                        pictures |= set(page.evaluate(PICTURES))
                        if self.app != "OddSuite":
                            for app, part in page.evaluate(PARTS, self.grounds()):
                                if app != self.app: self.fault(f"a part of the page has the color of {app}", at, part)
                page.close()
            b.close()
        return pictures

    def grounds(self): return {n: c for n, c in GROUNDS.items() if n != "OddSuite"}     # black and white are everywhere

    def look_at_pictures(self, urls):
        # The app's own folder, or where OddSnap has it.
        three = next((u for u in sorted(urls) if u.endswith("/all-three.webp")), self.base + "assets/site/all-three.webp")
        with sync_playwright() as p:
            b = browser(p); page = self.context(b).new_page(); page.goto(self.base, wait_until="commit")
            found = page.evaluate(EDGES, [self.grounds(), sorted(set(urls) | {three})]); b.close()
        for f in found:
            name = f["url"][len(self.base):]
            if f["url"] == three:
                if f.get("broken"): self.fault("all-three.webp is missing"); continue
                if (f["width"], f["height"]) not in ((1600, 827), (2400, 1240), (2400, 1241)): self.fault(f"all-three.webp is {f['width']} x {f['height']}, not 1600 x 827")
                if f["app"] is None: self.fault("all-three.webp does not have the color of the app all around it")
            if f.get("tinted"): self.fault("a Mac window with a colored sidebar or toolbar. It has to be plain grey, #26272B", name)
            if not f.get("broken") and f["width"] >= 600 and f["app"] not in (None, self.app): self.fault(f"a picture on the color of {f['app']}", name)

    def run(self):
        start, names = time.time(), self.find_pages()
        at_once = min(6, len(names))
        with ThreadPoolExecutor(at_once) as pool: pictures = set().union(*pool.map(self.look, [names[i::at_once] for i in range(at_once)]))
        if self.app != "OddSuite": self.look_at_pictures(pictures | set(self.files))
        for what, places in sorted(self.faults.items(), key=lambda f: -len(f[1])):
            where = [f"{at} {', '.join(repr(e) for e in sorted(all)[:2] if e)}".strip() for at, all in sorted(places.items())]
            print(f"- {what}" + (f": {'; '.join(w for w in where[:3] if w)}" if any(where) else "") + (f"; and {len(where) - 3} more" if len(where) > 3 else ""))
        print(f"{self.app}: {len(self.faults) or 'nothing'} {'thing' if len(self.faults) == 1 else 'things' if self.faults else ''} to fix. {len(names)} pages at {', '.join(map(str, WIDTHS))}, {len(pictures | set(self.files))} pictures, {time.time() - start:.0f} s.".replace("  ", " "))
        return bool(self.faults)


if __name__ == "__main__":
    if len(sys.argv) != 2: sys.exit(__doc__)
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(Check(sys.argv[1]).run())
