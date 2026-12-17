#!/usr/bin/env python3
"""Static checks for the built single-file site.

Usage:
    python3 tools/check.py <html-path>

Exits 0 when every check passes, otherwise prints one line per failed item and
exits 1.

Tags and attributes are read with html.parser.HTMLParser, so a ">" inside a
quoted attribute value never truncates a tag, and markup inside comments or
script/style content is not mistaken for a tag.
"""

from __future__ import annotations

import json
import re
import sys
from html.parser import HTMLParser
from pathlib import Path
from urllib.parse import urlsplit

ALLOWED_HOSTS = {"miaoda.feishu.cn", "media.doubao.com", "github.com"}
MAX_BYTES = 20 * 1024 * 1024

# Every content block of the page, in document order.
REQUIRED_IDS = (
    "top",
    "playground",
    "features",
    "how",
    "performance",
    "start",
    "privacy",
    "faq",
    "changelog",
)

# Product facts that must survive the copy verbatim.
REQUIRED_STRINGS = (
    "37.5 MB",
    "193 MB",
    "Windows 10 19041+",
    "%APPDATA%\\FloatingLyrics\\config.json",
    "MIT License",
    "非官方项目",
    "逐字散开",
    "故障雪花",
    "化作尘埃",
    "2.3.1",
    "2.3.0",
    "2.1.1",
    "2.1.0",
    "2.0.0",
)

CSS_URL = re.compile(r"""url\(\s*(?:"([^"]*)"|'([^']*)'|([^)'"\s]+))\s*\)""", re.IGNORECASE)
DATA_URI = re.compile(
    r"data:\s*(?:[a-z0-9][a-z0-9.+-]*\s*/\s*[a-z0-9][a-z0-9.+-]*|;?\s*base64)",
    re.IGNORECASE,
)
FIXED_POSITION = re.compile(r"position\s*:\s*fixed", re.IGNORECASE)


class TagCollector(HTMLParser):
    """Collect every start tag with its attributes, plus the <title> text."""

    def __init__(self) -> None:
        super().__init__(convert_charrefs=True)
        self.tags: list[tuple[str, dict[str, str]]] = []
        self.title_parts: list[str] = []
        self._in_title = False

    def handle_starttag(self, tag: str, attrs: list[tuple[str, str | None]]) -> None:
        name = tag.lower()
        attributes = {key.lower(): (value if value is not None else "") for key, value in attrs}
        self.tags.append((name, attributes))
        if name == "title":
            self._in_title = True

    def handle_endtag(self, tag: str) -> None:
        if tag.lower() == "title":
            self._in_title = False

    def handle_data(self, data: str) -> None:
        if self._in_title:
            self.title_parts.append(data)

    def find(self, name: str) -> list[dict[str, str]]:
        return [attrs for tag, attrs in self.tags if tag == name]


def parse(html: str) -> TagCollector:
    collector = TagCollector()
    collector.feed(html)
    collector.close()
    return collector


def check_head(page: TagCollector) -> list[str]:
    problems: list[str] = []
    html_tags = page.find("html")
    if not html_tags or html_tags[0].get("lang", "") != "zh-CN":
        problems.append("missing <html lang=\"zh-CN\">")

    if not "".join(page.title_parts).strip():
        problems.append("<title> is missing or empty")

    descriptions = [attrs for attrs in page.find("meta") if attrs.get("name", "").lower() == "description"]
    if not descriptions:
        problems.append("meta description is missing")
    elif not any(attrs.get("content", "").strip() for attrs in descriptions):
        problems.append("meta description is empty")

    viewports = [attrs for attrs in page.find("meta") if attrs.get("name", "").lower() == "viewport"]
    if not viewports:
        problems.append("viewport meta is missing")
    elif not any(attrs.get("content", "").strip() for attrs in viewports):
        problems.append("viewport meta is empty")
    return problems


def check_markers(html: str) -> list[str]:
    problems: list[str] = []
    if "@include-file" in html:
        problems.append("output still contains an include marker")
    if "{{" in html:
        problems.append("output still contains a placeholder")
    return problems


def host_of(value: str) -> str | None:
    parts = urlsplit(value.strip())
    if not parts.scheme and not parts.netloc:
        return None
    return parts.hostname or ""


def check_resources(page: TagCollector, html: str) -> list[str]:
    problems: list[str] = []
    for tag, attrs in page.tags:
        for name in ("src", "href"):
            if name not in attrs:
                continue
            value = attrs[name]
            if "http://" in value.lower():
                problems.append(f"<{tag} {name}> uses http:// ({value})")

        if tag == "script" and "src" in attrs:
            problems.append(f"<script src> is not allowed ({attrs['src']})")

        if tag == "img" and "src" in attrs:
            host = host_of(attrs["src"])
            if host is None:
                problems.append(f"<img src> must be an absolute URL ({attrs['src']})")
            elif host not in ALLOWED_HOSTS:
                problems.append(f"<img src> host is not allowed: {host}")

        if tag == "link" and "href" in attrs:
            host = host_of(attrs["href"])
            if host is None:
                problems.append(f"<link href> points at a local path ({attrs['href']})")
            elif host not in ALLOWED_HOSTS:
                problems.append(f"<link href> host is not allowed: {host}")

    for match in CSS_URL.finditer(html):
        value = match.group(1) or match.group(2) or match.group(3) or ""
        if value.startswith("#"):
            continue
        host = host_of(value)
        if host is None:
            problems.append(f"CSS url() points at a local path ({value})")
        elif host not in ALLOWED_HOSTS:
            problems.append(f"CSS url() host is not allowed: {host}")
    return problems


def check_embedded_data(html: str) -> list[str]:
    problems: list[str] = []
    if DATA_URI.search(html):
        problems.append("output contains a data: URI")
    if "base64" in html.lower():
        problems.append("output contains base64 content")
    return problems


def check_positioning(html: str) -> list[str]:
    if FIXED_POSITION.search(html):
        return ["output uses position: fixed"]
    return []


def check_images(page: TagCollector) -> list[str]:
    problems: list[str] = []
    for attrs in page.find("img"):
        if not attrs.get("alt", "").strip():
            problems.append("<img> without a non-empty alt")
    return problems


def collect_ids(page: TagCollector) -> set[str]:
    return {attrs["id"] for _tag, attrs in page.tags if attrs.get("id")}


def check_required_ids(page: TagCollector) -> list[str]:
    ids = collect_ids(page)
    return [f'missing required id "{wanted}"' for wanted in REQUIRED_IDS if wanted not in ids]


def check_anchors(page: TagCollector) -> list[str]:
    """Every in-page link, including #top and #playground, needs a target."""
    ids = collect_ids(page)
    problems: list[str] = []
    seen: set[str] = set()
    for tag, attrs in page.tags:
        if tag != "a":
            continue
        href = attrs.get("href", "")
        if not href.startswith("#") or len(href) == 1:
            continue
        target = href[1:]
        if target not in ids and href not in seen:
            seen.add(href)
            problems.append(f'anchor {href} has no element with id="{target}"')
    return problems


def download_url() -> str | None:
    """The release asset URL, read from src/brand.json.

    There is no fallback copy on purpose: src/brand.json is the single source
    of the version and the download URL, so a missing or incomplete file is a
    failure of the check rather than a silent check against a stale URL.
    """
    brand_path = Path(__file__).resolve().parent.parent / "src" / "brand.json"
    try:
        brand = json.loads(brand_path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return None
    value = brand.get("download") if isinstance(brand, dict) else None
    return value if isinstance(value, str) and value else None


def check_required_strings(html: str) -> list[str]:
    problems = [f'missing required text "{text}"' for text in REQUIRED_STRINGS if text not in html]
    url = download_url()
    if url is None:
        problems.append("src/brand.json is missing or has no download URL")
    elif url not in html:
        problems.append(f'missing required text "{url}"')
    return problems


def main(argv: list[str]) -> int:
    if len(argv) != 2:
        print("usage: python3 tools/check.py <html-path>", file=sys.stderr)
        return 1

    path = Path(argv[1])
    if not path.is_file():
        print(f"check.py: FAIL file not found: {path}")
        return 1

    size = path.stat().st_size
    html = path.read_text(encoding="utf-8")
    page = parse(html)

    failures: list[str] = []
    failures += check_head(page)
    failures += check_markers(html)
    failures += check_resources(page, html)
    failures += check_embedded_data(html)
    failures += check_positioning(html)
    failures += check_images(page)
    failures += check_required_ids(page)
    failures += check_anchors(page)
    failures += check_required_strings(html)
    if size > MAX_BYTES:
        failures.append(f"file is {size} bytes, over the 20 MiB limit")

    if failures:
        for item in failures:
            print(f"check.py: FAIL {item}")
        return 1

    print(f"check.py: OK ({path}, {size} bytes)")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
