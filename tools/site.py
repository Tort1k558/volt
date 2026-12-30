"""Puts the website together and checks it: python tools/site.py <empty folder>

The pictures come from docs/, so that a new screenshot of the app is on the website too, without a second copy in the repository.
Everything a visitor would notice ends the script with 1: a dead link, a missing title, a page that exists in one language only,
or anything that is loaded from somebody else's server.
"""
import html
import json
import re
import shutil
import sys
import xml.etree.ElementTree as ET
from html.parser import HTMLParser
from pathlib import Path
from urllib.parse import unquote, urljoin, urlsplit

BASE = "https://tort1k558.github.io/volt/"
PREFIX = urlsplit(BASE).path
VOID = {"meta", "link", "img", "br", "hr", "input", "source", "use", "path"}


class Page(HTMLParser):
    def __init__(self, text):
        super().__init__()
        self.lang = self.title = self.description = self.canonical = None
        self.og, self.alternate, self.ids, self.links, self.loaded, self.data, self.wrong = {}, {}, [], [], [], [], []
        self.h1 = 0
        self._open, self._text = [], ""
        self.feed(text)
        self.close()
        if self._open:
            self.wrong.append(f"not closed: {self._open}")

    def handle_starttag(self, tag, attrs):
        a = dict(attrs)
        if tag not in VOID:
            self._open.append(tag)
        self._text = ""
        if "id" in a:
            self.ids.append(a["id"])
        if tag == "html":
            self.lang = a.get("lang")
        elif tag == "h1":
            self.h1 += 1
        elif tag == "a":
            self.links.append(a.get("href", ""))
        elif tag == "meta":
            if a.get("name") == "description":
                self.description = a.get("content")
            if a.get("property", "").startswith("og:"):
                self.og[a["property"]] = a.get("content")
        elif tag == "link":
            if a.get("rel") == "canonical":
                self.canonical = a["href"]
            elif a.get("rel") == "alternate":
                self.alternate[a.get("hreflang")] = a["href"]
            else:
                self.loaded.append(a.get("href", ""))
        elif tag == "img" and "alt" not in a:
            self.wrong.append(f"picture without alt: {a.get('src')}")
        if tag in ("img", "script", "iframe", "source", "video", "audio", "embed") and "src" in a:
            self.loaded.append(a["src"])
        if tag == "use":
            self.loaded.append(a.get("href", ""))
        if "srcset" in a:
            self.wrong.append("srcset is not checked by this script")

    def handle_startendtag(self, tag, attrs):
        self.handle_starttag(tag, attrs)
        if tag not in VOID:
            self.handle_endtag(tag)

    def handle_endtag(self, tag):
        if tag == "title" and self._open == ["html", "head", "title"]:
            self.title = self._text.strip()
        if tag == "script":
            self.data.append(self._text)
        if self._open and self._open[-1] == tag:
            self._open.pop()
        else:
            self.wrong.append(f"</{tag}> closes nothing")

    def handle_data(self, data):
        self._text += data


def told(data, file):
    """Search engines must not be told anything that a visitor does not see on the page."""
    text = file.read_text(encoding="utf-8")

    def plain(piece):
        return html.unescape(re.sub("<[^>]+>", "", piece)).replace("\xa0", " ").strip()

    if data["@type"] == "FAQPage":
        seen = [(plain(q), plain(a)) for q, a in re.findall(r"(?s)<summary>(.*?)</summary>\s*<p>(.*?)</p>", text)]
        if [(q["name"], q["acceptedAnswer"]["text"]) for q in data["mainEntity"]] != seen:
            return ["the questions differ from those on the page"]
    elif data["@type"] == "BreadcrumbList":
        last = data["itemListElement"][-1]
        if last["name"] != plain(re.search("(?s)<h1>(.*?)</h1>", text)[1]) or f'rel="canonical" href="{last["item"]}"' not in text:
            return ["the path does not end at this page"]
    return []


def frame(text, address, other):
    """Head and foot of a page with full addresses, so that those of all pages of a language can be compared."""
    found = re.findall(r'(?s)<a class="skip".*?</a>|<header.*?</header>|<footer.*?</footer>', text)

    def full(match):
        if match[2].startswith("#"):
            return match[0]
        link = urljoin(address, match[2])
        return f'{match[1]}="{"the same page in the other language" if link == other else link}"'

    return [re.sub(r'\b(href|src)="([^"]*)"', full, part) for part in found]


def assemble(root, out):
    if out.exists() and any(out.iterdir()):
        sys.exit(f"{out} is not empty")
    shutil.copytree(root / "website", out, dirs_exist_ok=True)
    (out / "img").mkdir()
    for picture in [*(root / "docs/screenshots").glob("*.png"), root / "docs/social-preview.png"]:
        shutil.copy(picture, out / "img")


def check(out):
    wrong = []
    pages = {p.relative_to(out).as_posix(): Page(p.read_text(encoding="utf-8")) for p in sorted(out.rglob("*.html"))}
    address = {name: BASE + name.removesuffix("index.html") for name in pages}

    def look(name, link, loaded=False):
        parts = urlsplit(link)
        if parts.scheme or parts.netloc:
            if loaded:
                wrong.append(f"{name}: loads from elsewhere: {link}")
            elif link.startswith(BASE):
                wrong.append(f"{name}: write a relative link instead of {link}")
            elif parts.scheme not in ("https", "mailto"):
                wrong.append(f"{name}: not https: {link}")
            return
        path = unquote(parts.path)
        if path.startswith("/"):
            if not path.startswith(PREFIX):
                wrong.append(f"{name}: leaves {PREFIX}: {link}")
                return
            target = out / path[len(PREFIX):]
        else:
            target = (out / name).parent / path if path else out / name
        target = target.resolve()
        if not target.is_relative_to(out):
            wrong.append(f"{name}: leaves the website: {link}")
            return
        if target.is_dir():
            if path and not path.endswith("/"):
                wrong.append(f"{name}: needs a / at the end: {link}")
            target /= "index.html"
        if not target.is_file():
            wrong.append(f"{name}: broken link: {link}")
        elif parts.fragment:
            page = pages.get(target.relative_to(out).as_posix())
            ids = page.ids if page else re.findall(r'\bid="([^"]+)"', target.read_text(encoding="utf-8"))
            if parts.fragment not in ids:
                wrong.append(f"{name}: no such place: {link}")

    for name, page in pages.items():
        wrong += [f"{name}: {w}" for w in page.wrong]
        for link in page.links:
            look(name, link)
        for link in page.loaded:
            look(name, link, loaded=True)
        if not page.title or not page.description or not page.lang:
            wrong.append(f"{name}: title, description or language is missing")
        if page.h1 != 1:
            wrong.append(f"{name}: {page.h1} main headings instead of one")
        for double in {i for i in page.ids if page.ids.count(i) > 1}:
            wrong.append(f"{name}: the id {double} exists twice")
        for text in page.data:
            try:
                wrong += [f"{name}: JSON-LD: {w}" for w in told(json.loads(text), out / name)]
            except (ValueError, KeyError, IndexError) as e:
                wrong.append(f"{name}: JSON-LD: {e!r}")
        if name == "404.html":
            continue

        russian = name.startswith("ru/")
        if page.lang != ("ru" if russian else "en"):
            wrong.append(f"{name}: says that its language is {page.lang}")
        english = name.removeprefix("ru/")
        if english not in pages or "ru/" + english not in pages:
            wrong.append(f"{name}: exists in one language only")
            continue
        if page.canonical != address[name] or page.og.get("og:url") != address[name]:
            wrong.append(f"{name}: canonical address or og:url is not {address[name]}")
        if page.alternate != {"en": address[english], "ru": address["ru/" + english], "x-default": address[english]}:
            wrong.append(f"{name}: hreflang: {page.alternate}")
        for key in ("og:title", "og:description", "og:image", "og:type"):
            if not page.og.get(key):
                wrong.append(f"{name}: {key} is missing")
        image = page.og.get("og:image", "")
        if not image.startswith(BASE) or not (out / image[len(BASE):]).is_file():
            wrong.append(f"{name}: og:image does not exist: {image}")

    real = [n for n in pages if n != "404.html"]
    # They are written into every page. The home page of the language is the pattern.
    for name in real:
        russian = name.startswith("ru/")
        home = "ru/index.html" if russian else "index.html"
        if home not in pages:
            continue
        mine, pattern = (
            frame((out / n).read_text(encoding="utf-8"), address[n], BASE + ("" if russian else "ru/") + n.removeprefix("ru/").removesuffix("index.html"))
            for n in (name, home)
        )
        if len(pattern) != 3 or mine != pattern:
            different = [part.split(">")[0] + ">" for part, wanted in zip(mine, pattern) if part != wanted]
            wrong.append(f"{name}: head or foot differs from {home}: {', '.join(different) or 'a part is missing'}")
        links = {urljoin(address[home], link) for link in pages[home].links}
        if name != home and address[name] not in links:
            wrong.append(f"{name}: {home} does not lead to it")

    for what in ("title", "description"):
        seen = {}
        for name in real:
            other = seen.setdefault(getattr(pages[name], what), name)
            if other != name:
                wrong.append(f"{name}: the same {what} as {other}")

    for css in out.rglob("*.css"):
        text = css.read_text(encoding="utf-8")
        if "@import" in text or re.search(r"url\(", text):
            wrong.append(f"{css.name}: loads another file")

    listed = [e.text for e in ET.parse(out / "sitemap.xml").iter("{http://www.sitemaps.org/schemas/sitemap/0.9}loc")]
    if sorted(listed) != sorted(address[n] for n in real):
        wrong.append(f"sitemap.xml and the pages differ: {sorted(set(listed) ^ {address[n] for n in real})}")
    return len(pages), wrong


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    folder = Path(sys.argv[1]).resolve()
    assemble(Path(__file__).resolve().parent.parent, folder)
    count, errors = check(folder)
    print(*errors, f"{count} pages, {len(errors)} wrong", sep="\n")
    sys.exit(1 if errors else 0)
