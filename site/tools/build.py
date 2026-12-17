#!/usr/bin/env python3
"""Inline include markers and brand placeholders into a single HTML file.

Usage:
    python3 tools/build.py [--root DIR] [--out FILE]

Contract (see plan Task 1):
  * every include marker owns a whole line in src/index.template.html
        <!-- @include-file:relative/path.html -->   (HTML)
        /* @include-file:relative/path.css */      (CSS / JS)
    paths are relative to src/; the whole line is replaced by the target file
  * {{key}} placeholders are replaced with the same key from src/brand.json
  * the build fails (non-zero exit, reason printed) when an include target is
    missing, a JS include contains "</script", brand.json lacks a key, or the
    output still contains an include marker or a "{{"
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

HTML_INCLUDE = re.compile(r"^\s*<!--\s*@include-file:(\S+?)\s*-->\s*$")
CSS_JS_INCLUDE = re.compile(r"^\s*/\*\s*@include-file:(\S+?)\s*\*/\s*$")
PLACEHOLDER = re.compile(r"\{\{([A-Za-z0-9_]+)\}\}")
SCRIPT_OPEN = re.compile(r"<script\b", re.IGNORECASE)
SCRIPT_CLOSE = re.compile(r"</script\b", re.IGNORECASE)
CLOSING_SCRIPT = re.compile(r"</script", re.IGNORECASE)

REQUIRED_BRAND_KEYS = (
    "icon256",
    "icon64",
    "repo",
    "releases",
    "latest",
    "issues",
    "download",
    "version",
)


def fail(errors: list[str]) -> int:
    for message in errors:
        print(f"build.py: error: {message}", file=sys.stderr)
    return 1


def load_brand(src_dir: Path, errors: list[str]) -> dict[str, str]:
    brand_path = src_dir / "brand.json"
    if not brand_path.is_file():
        errors.append(f"missing brand file: {brand_path}")
        return {}
    try:
        brand = json.loads(brand_path.read_text(encoding="utf-8"))
    except json.JSONDecodeError as exc:
        errors.append(f"brand.json is not valid JSON: {exc}")
        return {}
    if not isinstance(brand, dict):
        errors.append("brand.json must contain a JSON object")
        return {}
    missing = [key for key in REQUIRED_BRAND_KEYS if key not in brand]
    if missing:
        errors.append("brand.json is missing required key(s): " + ", ".join(missing))
    return {str(key): str(value) for key, value in brand.items()}


def assemble(template: str, src_dir: Path, errors: list[str]) -> str:
    src_root = src_dir.resolve()
    out_lines: list[str] = []
    in_script = False
    for line in template.splitlines(keepends=True):
        match = HTML_INCLUDE.match(line) or CSS_JS_INCLUDE.match(line)
        if match:
            relative = match.group(1)
            target = (src_dir / relative).resolve()
            try:
                target.relative_to(src_root)
            except ValueError:
                errors.append(f"include path escapes src/: {relative}")
                continue
            if not target.is_file():
                errors.append(f"include target not found: {relative}")
                continue
            content = target.read_text(encoding="utf-8")
            is_js = target.suffix.lower() == ".js" or in_script
            if is_js and CLOSING_SCRIPT.search(content):
                errors.append(f"JS include contains a closing script tag: {relative}")
                continue
            out_lines.append(content if content.endswith("\n") else content + "\n")
            continue
        out_lines.append(line)
        if SCRIPT_OPEN.search(line):
            in_script = True
        if SCRIPT_CLOSE.search(line):
            in_script = False
    return "".join(out_lines)


def build(root: Path, out: Path) -> int:
    errors: list[str] = []
    src_dir = root / "src"
    template_path = src_dir / "index.template.html"
    if not template_path.is_file():
        return fail([f"missing template: {template_path}"])

    brand = load_brand(src_dir, errors)
    html = assemble(template_path.read_text(encoding="utf-8"), src_dir, errors)

    used_keys = set(PLACEHOLDER.findall(html))
    unknown = sorted(key for key in used_keys if key not in brand)
    if unknown:
        errors.append("brand.json has no key for placeholder(s): " + ", ".join(unknown))
    html = PLACEHOLDER.sub(lambda m: brand.get(m.group(1), m.group(0)), html)

    if "@include-file" in html:
        errors.append("output still contains an include marker")
    if "{{" in html:
        errors.append("output still contains an unresolved placeholder")

    if errors:
        return fail(errors)

    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(html, encoding="utf-8")
    print(f"build.py: wrote {out} ({out.stat().st_size} bytes)")
    return 0


def main(argv: list[str] | None = None) -> int:
    default_root = Path(__file__).resolve().parent.parent
    parser = argparse.ArgumentParser(description="Build dist/index.html from src/")
    parser.add_argument("--root", type=Path, default=default_root, help="repository root")
    parser.add_argument("--out", type=Path, default=None, help="output file")
    args = parser.parse_args(argv)

    root = args.root.resolve()
    out = args.out if args.out is not None else root / "dist" / "index.html"
    return build(root, out)


if __name__ == "__main__":
    sys.exit(main())
