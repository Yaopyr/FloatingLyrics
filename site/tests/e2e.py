#!/usr/bin/env python3
"""End-to-end checks for the built single-file site.

Usage:
    python3 tests/e2e.py

Builds dist/index.html first, then opens it over file:// in Chromium
(executable from CHROMIUM_PATH, default /usr/local/bin/chromium) and checks
the hero stage and the playground: no console errors, no failed requests, the
stages render, lyrics appear, the page does not scroll sideways, repeated
seeking keeps the line count bounded, the control panel drives the playground
stage and follows it back on all 25 controls, the taskbar widget buttons work,
the content sections answer to clicks and keyboard (the eight flow steps, the
ten FAQ panels) and the navigation highlights the section in view, and a
reduced-motion context shows a static layout.
Task 6 adds the responsive layer: the 390x844 phone viewport (no sideways
scroll, the collapsed navigation opens and closes, the first screen fits),
the 2560x1440 viewport (the container stays 1200px and centred, nothing is
stretched), a narrow reduced-motion context, the unreachable font mirror,
keyboard focus on the navigation and a sweep over the breakpoints that also
audits the text contrast of the whole page.
The font mirror is pinned inside every context, so no check depends on the
network; every other request and console error stays strict.
Screenshots land in tests/artifacts/. Exits non-zero on failure.
"""

from __future__ import annotations

import os
import re
import subprocess
import sys
from pathlib import Path

from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parent.parent
DIST = ROOT / "dist" / "index.html"
ARTIFACTS = ROOT / "tests" / "artifacts"
CHROMIUM_PATH = os.environ.get("CHROMIUM_PATH", "/usr/local/bin/chromium")
CHROMIUM_ARGS = ["--no-sandbox", "--disable-gpu"]
VIEWPORT = {"width": 1440, "height": 900}
MOBILE_VIEWPORT = {"width": 390, "height": 844}
WIDE_VIEWPORT = {"width": 2560, "height": 1440}

# The font mirror is the only external resource the page loads, and it is
# flaky in this environment, so every context pins it instead of reaching the
# network: the stylesheet comes back empty (the page then uses its system font
# stack) and a font file request, should one ever be made, gets an empty 200.
# Requests to every other host and every console error stay strict.
FONT_MIRROR_CSS = re.compile(r"^https://miaoda\.feishu\.cn/")
FONT_MIRROR_FILES = re.compile(r"^https://[^/]+\.feishucdn\.com/")
PINNED = {"contexts": 0, "stylesheets": 0, "font_files": 0}

# The unreachable-font context is deliberately outside the pin above: the
# stylesheet comes back with one @font-face rule pointing at a font file that
# the test then aborts, so the page has to fall back to its system font stack.
# It never touches PINNED, because the guard in main() only counts the
# default contexts.
UNREACHABLE_CSS = (
    '@font-face { font-family: "Noto Sans SC"; '
    'src: url("https://sf3-scmcdn-cn.feishucdn.com/noto-sans-sc.woff2") '
    'format("woff2"); }'
)
UNREACHABLE = {"stylesheets": 0, "font_files": 0}

# Walks three full loops of the demo lyrics and reports the largest number of
# line nodes the stage ever held.
SWEEP_JS = """
() => {
  const ctl = FL.stage.instances.find((item) => item.container &&
    item.container.id === 'hero-stage');
  if (!ctl) return { error: 'hero stage instance not found' };
  const track = FL.data.demoTrack;
  const limit = ctl.getConfig().maxVisibleLines;
  let worst = 0;
  for (let loop = 0; loop < 3; loop += 1) {
    for (let i = 0; i < FL.data.lyrics.length; i += 1) {
      const slot = FL.engine.lineSchedule(i, track);
      const positions = [
        slot.startMs,
        slot.startMs + 200,
        slot.endMs,
        slot.endMs + track.holdMs,
        slot.endMs + track.holdMs + 300,
      ];
      for (const ms of positions) {
        ctl.seek(ms);
        const count = document.querySelectorAll('#hero-stage .fl-line').length;
        worst = Math.max(worst, count);
      }
    }
  }
  return { worst: worst, limit: limit };
}
"""

# Sets a range input of the control panel the way a drag does: a new value
# plus an input event.
RANGE_JS = """
([id, value]) => {
  const input = document.querySelector(`#playground-controls [data-control="${id}"]`);
  if (!input) return false;
  input.value = value;
  input.dispatchEvent(new Event('input', { bubbles: true }));
  return true;
}
"""

# Line nodes of the playground stage next to the limit that applies right now.
LINES_JS = """
() => {
  const ctl = FL.stage.instances[1];
  const nodes = Array.from(document.querySelectorAll('#playground-stage .fl-line'));
  const texts = nodes.map((node) => node.textContent.trim());
  return {
    count: nodes.length,
    limit: ctl.getConfig().maxVisibleLines,
    duplicates: texts.length - new Set(texts).size,
  };
}
"""

# Every control of the panel moved away from its default on the stage side.
# The panel has to follow, which is what the consistency check below reads.
STAGE_SWEEP_JS = """
() => FL.stage.instances[1].setConfig({
  colorMode: 'random',
  palette: 'warm',
  fontSize: 64,
  outlineEnabled: false,
  outlineColor: '#123456',
  glowStrength: 0.35,
  fontSizeVariationMode: 'perCharacter',
  fontSizeVariation: 0.11,
  perspective3D: false,
  perspectiveStrength: 0.45,
  'entrance.elastic': false,
  'entrance.rotate': false,
  'entrance.flyIn': false,
  'entrance.colorGlow': false,
  motionMode: 'wholeLine',
  floatAmplitude: 9,
  exitEffects: ['shrink', 'dust'],
  glitchBurst: true,
  glitchIntervalSeconds: 9,
  glitchPersistent: true,
  musicReactive: true,
  musicReactiveIntensity: 0.22,
  maxVisibleLines: 4,
  showTranslation: true,
})
"""

# Compares what all 25 controls show with what the stage holds, item by item
# through FL.controls.schema. Returns one line per mismatch, none when the
# panel and the stage agree.
CONSISTENCY_JS = """
() => {
  const config = FL.stage.instances[1].getConfig();
  const read = (key) => key.split('.').reduce((cursor, part) => (
    cursor && typeof cursor === 'object' ? cursor[part] : undefined
  ), config);
  const mismatches = [];
  const decimalsOf = (step) => {
    const text = String(step);
    const dot = text.indexOf('.');
    return dot < 0 ? 0 : text.length - dot - 1;
  };
  for (const item of FL.controls.schema) {
    const hosts = document.querySelectorAll(`#playground-controls [data-control="${item.id}"]`);
    if (hosts.length !== 1) {
      mismatches.push(`${item.id}: ${hosts.length} elements carry the control`);
      continue;
    }
    const host = hosts[0];
    const readout = host.parentElement
      ? host.parentElement.querySelector('.control-value') : null;
    if (item.type === 'button') {
      if (host.tagName !== 'BUTTON' || host.textContent.trim() !== item.label) {
        mismatches.push(`${item.id}: not a button labelled ${item.label}`);
      }
      continue;
    }
    const expected = read(item.key);
    if (expected === undefined) {
      mismatches.push(`${item.id}: the stage has no value for ${item.key}`);
      continue;
    }
    if (item.type === 'segmented') {
      for (const option of item.options) {
        const button = host.querySelector(`[data-value="${option.value}"]`);
        const pressed = button ? button.getAttribute('aria-pressed') === 'true' : null;
        const want = option.value === expected;
        if (pressed !== want) {
          mismatches.push(`${item.id}/${option.value}: pressed=${pressed}, stage says ${want}`);
        }
      }
    } else if (item.type === 'checkbox') {
      if (host.checked !== expected) {
        mismatches.push(`${item.id}: checked=${host.checked}, stage says ${expected}`);
      }
    } else if (item.type === 'range') {
      const shown = Number(expected).toFixed(decimalsOf(item.step));
      if (host.value !== String(expected)) {
        mismatches.push(`${item.id}: value=${host.value}, stage says ${expected}`);
      }
      if (!readout || readout.textContent !== shown) {
        mismatches.push(`${item.id}: readout=${readout && readout.textContent}, stage says ${shown}`);
      }
    } else if (item.type === 'color') {
      if (host.value !== String(expected).toLowerCase()) {
        mismatches.push(`${item.id}: value=${host.value}, stage says ${expected}`);
      }
      if (!readout || readout.textContent !== String(expected).toUpperCase()) {
        mismatches.push(`${item.id}: readout=${readout && readout.textContent}, stage says ${expected}`);
      }
    } else if (item.type === 'checkbox-group') {
      const list = Array.isArray(expected) ? expected : [];
      for (const option of item.options) {
        const box = host.querySelector(`input[value="${option.value}"]`);
        const checked = box ? box.checked : null;
        const want = list.indexOf(option.value) >= 0;
        if (checked !== want) {
          mismatches.push(`${item.id}/${option.value}: checked=${checked}, stage says ${want}`);
        }
      }
    } else {
      mismatches.push(`${item.id}: unknown control type ${item.type}`);
    }
  }
  return mismatches;
}
"""

# Reports every selector that is missing, not rendered, or sticks out of the
# viewport horizontally. Boxes are in CSS pixels of the current viewport.
IN_VIEWPORT_JS = """
([selectors, width]) => {
  const problems = [];
  for (const selector of selectors) {
    const node = document.querySelector(selector);
    if (!node) {
      problems.push(`${selector}: missing`);
      continue;
    }
    const box = node.getBoundingClientRect();
    if (box.width <= 0 || box.height <= 0) {
      problems.push(`${selector}: not rendered`);
      continue;
    }
    if (box.left < -0.5 || box.right > width + 0.5) {
      problems.push(`${selector}: spans ${Math.round(box.left)}..${Math.round(box.right)} of 0..${width}`);
    }
  }
  return problems;
}
"""

# The layout facts the breakpoint sweep reads: horizontal overflow, the
# container box, the navigation padding on both sides, which navigation
# control is on screen, the column counts of the three grids, whether the
# hero and the playground are one or two columns, where the stage column
# sits and how wide the full-width buttons are.
LAYOUT_JS = """
() => {
  const tracks = (selector) => {
    const node = document.querySelector(selector);
    if (!node) return null;
    const value = getComputedStyle(node).gridTemplateColumns;
    if (!value || value === 'none') return [];
    return value.split(' ').filter((part) => part.trim().length > 0);
  };
  const box = (selector) => {
    const node = document.querySelector(selector);
    if (!node) return null;
    const rect = node.getBoundingClientRect();
    return {
      left: rect.left, right: rect.right, top: rect.top,
      bottom: rect.bottom, width: rect.width, height: rect.height,
    };
  };
  const visible = (selector) => {
    const node = document.querySelector(selector);
    if (!node) return false;
    const style = getComputedStyle(node);
    if (style.display === 'none' || style.visibility === 'hidden') return false;
    const rect = node.getBoundingClientRect();
    return rect.width > 0 && rect.height > 0;
  };
  const nav = box('.nav-inner');
  const brand = box('.nav-brand');
  const menu = box('#nav-menu');
  const container = document.querySelector('.container');
  const stage = box('#hero-stage .fl-stage');
  return {
    overflow: document.documentElement.scrollWidth - window.innerWidth,
    innerWidth: window.innerWidth,
    containerWidth: container ? container.getBoundingClientRect().width : null,
    containerLeft: container ? container.getBoundingClientRect().left : null,
    containerRight: container ? container.getBoundingClientRect().right : null,
    navLeftPad: nav && brand ? brand.left - nav.left : null,
    navRightPad: nav && menu ? nav.right - menu.right : null,
    navMenuVisible: visible('#nav-menu'),
    navToggleVisible: visible('#nav-toggle'),
    heroColumns: tracks('.hero-inner'),
    playgroundColumns: tracks('.playground-body'),
    featureColumns: tracks('.feature-grid'),
    flowColumns: tracks('.flow-tabs'),
    stageColPosition: (() => {
      const node = document.querySelector('.playground-stage-col');
      return node ? getComputedStyle(node).position : null;
    })(),
    stageCol: box('.playground-stage-col'),
    controls: box('#playground-controls'),
    stageRatio: stage && stage.height > 0 ? stage.width / stage.height : null,
    heroActionButtons: Array.from(document.querySelectorAll('.hero-actions .btn'))
      .map((node) => node.getBoundingClientRect().width),
    heroActions: box('.hero-actions'),
    downloadButton: box('.download-card .btn'),
    downloadCardContent: (() => {
      const node = document.querySelector('.download-card');
      if (!node) return null;
      const style = getComputedStyle(node);
      return node.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
    })(),
  };
}
"""

# Every text node of the page outside the simulated desktop of the stage,
# with the contrast of its colour against the background it really sits on
# (semi-transparent backgrounds are composited over their ancestors). Large
# text (24px, or 18.66px bold and up) needs 3:1, everything else 4.5:1.
CONTRAST_JS = """
() => {
  const parse = (value) => {
    const match = String(value).match(/rgba?\\(([^)]+)\\)/);
    if (!match) return null;
    const parts = match[1].split(',').map((part) => Number(part.trim()));
    return { r: parts[0], g: parts[1], b: parts[2], a: parts.length > 3 ? parts[3] : 1 };
  };
  const luminance = (color) => {
    const channel = (value) => {
      const v = value / 255;
      return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4);
    };
    return 0.2126 * channel(color.r) + 0.7152 * channel(color.g) + 0.0722 * channel(color.b);
  };
  const over = (front, back) => ({
    r: front.r * front.a + back.r * (1 - front.a),
    g: front.g * front.a + back.g * (1 - front.a),
    b: front.b * front.a + back.b * (1 - front.a),
    a: 1,
  });
  const backgroundOf = (node) => {
    const layers = [];
    let element = node;
    while (element && element.nodeType === 1) {
      const color = parse(getComputedStyle(element).backgroundColor);
      if (color && color.a > 0) {
        layers.push(color);
        if (color.a >= 1) break;
      }
      element = element.parentElement;
    }
    let base = { r: 5, g: 6, b: 11, a: 1 };
    for (let i = layers.length - 1; i >= 0; i -= 1) {
      base = over(layers[i], base);
    }
    return base;
  };
  const ratio = (front, back) => {
    const a = luminance(front);
    const b = luminance(back);
    return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
  };
  const problems = [];
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  let node = walker.nextNode();
  while (node) {
    const text = node.textContent.trim();
    const element = node.parentElement;
    if (text && element && !element.closest('.fl-stage')) {
      const style = getComputedStyle(element);
      if (style.display !== 'none' && style.visibility !== 'hidden') {
        const size = parseFloat(style.fontSize);
        const weight = Number(style.fontWeight) || 400;
        const large = size >= 24 || (size >= 18.66 && weight >= 700);
        const need = large ? 3 : 4.5;
        const color = parse(style.color);
        const background = backgroundOf(element);
        const effective = color && color.a < 1 ? over(color, background) : color;
        const value = color ? ratio(effective, background) : 1;
        if (value + 0.005 < need) {
          problems.push(`${element.tagName.toLowerCase()}.${element.className || '-'}: `
            + `${Math.round(value * 100) / 100}:1 < ${need}:1 `
            + `(${style.color} on rgb(${Math.round(background.r)}, `
            + `${Math.round(background.g)}, ${Math.round(background.b)}), ${size}px) `
            + `"${text.slice(0, 24)}"`);
        }
      }
    }
    node = walker.nextNode();
  }
  return problems;
}
"""


def build() -> list[str]:
    result = subprocess.run(
        [sys.executable, "tools/build.py"],
        cwd=ROOT,
        capture_output=True,
        text=True,
    )
    if result.returncode != 0:
        return [f"build failed: {result.stderr.strip() or result.stdout.strip()}"]
    if not DIST.is_file():
        return [f"missing build output: {DIST}"]
    return []


def pin_font_mirror(context) -> None:
    """Answer every font mirror request from inside the test, never the network."""

    def stylesheet(route) -> None:
        PINNED["stylesheets"] += 1
        route.fulfill(status=200, content_type="text/css", body="")

    def font_file(route) -> None:
        PINNED["font_files"] += 1
        route.fulfill(status=200, content_type="font/woff2", body="")

    context.route(FONT_MIRROR_CSS, stylesheet)
    context.route(FONT_MIRROR_FILES, font_file)


def wait_for_font_stylesheet(page, problems: list[str]) -> None:
    """The mirror stylesheet is loaded without blocking rendering, so its
    request can land after the load event. Wait until the browser has
    answered it (the link switches to media="all" in its onload handler)
    before the context is closed and the pin counter in main() is read."""
    try:
        page.wait_for_function(
            """() => {
              const link = document.querySelector(
                'link[rel="stylesheet"][href*="miaoda.feishu.cn"]');
              return Boolean(link) && link.media === 'all';
            }""",
            timeout=5000,
        )
    except Exception:
        problems.append("the font mirror stylesheet was never answered")


def open_page(browser, viewport=None, **context_options):
    context = browser.new_context(viewport=viewport or VIEWPORT, **context_options)
    pin_font_mirror(context)
    PINNED["contexts"] += 1
    page = context.new_page()
    problems: list[str] = []
    page.on("console", lambda message: problems.append(f"console error: {message.text}")
            if message.type == "error" else None)
    page.on("pageerror", lambda error: problems.append(f"page error: {error}"))
    page.on("requestfailed", lambda request: problems.append(
        f"request failed: {request.url} ({request.failure})"))
    page.goto(DIST.as_uri(), wait_until="load")
    wait_for_font_stylesheet(page, problems)
    return context, page, problems


def check_hero(browser) -> list[str]:
    failures: list[str] = []
    context, page, problems = open_page(browser)
    try:
        if not page.locator("#hero-stage .fl-stage").count():
            failures.append("#hero-stage .fl-stage is missing")
            return failures + problems

        try:
            page.wait_for_function(
                "document.querySelectorAll('#hero-stage .fl-line').length >= 1",
                timeout=2500,
            )
        except Exception:
            failures.append("no .fl-line inside #hero-stage within 2.5s")

        # Let the first line finish its entrance so the screenshot shows it.
        page.wait_for_timeout(1200)
        ARTIFACTS.mkdir(parents=True, exist_ok=True)
        page.screenshot(path=str(ARTIFACTS / "desktop.png"))

        overflow = page.evaluate(
            "document.documentElement.scrollWidth - window.innerWidth")
        if overflow > 0:
            failures.append(f"page scrolls sideways by {overflow}px")

        state = page.evaluate("() => FL.stage.instances[0].getState()")
        if not state.get("playing"):
            failures.append("hero stage is not playing")

        sweep = page.evaluate(SWEEP_JS)
        if "error" in sweep:
            failures.append(sweep["error"])
        elif sweep["worst"] > sweep["limit"] + 1:
            failures.append(
                f"stage held {sweep['worst']} lines, limit is {sweep['limit'] + 1}")

        # The pause control next to the caption: it toggles the stage and its
        # label follows the state.
        toggle = page.locator("#top .hero-stage-toggle")
        if not toggle.count():
            failures.append("the hero pause control is missing")
        else:
            if toggle.inner_text().strip() != "暂停演示":
                failures.append(
                    f"pause control reads {toggle.inner_text().strip()!r} while playing")
            toggle.click()
            paused = page.evaluate("() => FL.stage.instances[0].getState().playing")
            if paused:
                failures.append("clicking the pause control did not pause the stage")
            if toggle.inner_text().strip() != "继续演示":
                failures.append(
                    f"pause control reads {toggle.inner_text().strip()!r} while paused")
            toggle.click()
            resumed = page.evaluate("() => FL.stage.instances[0].getState().playing")
            if not resumed:
                failures.append("clicking the pause control again did not resume the stage")
    finally:
        context.close()
    return failures + problems


def check_reduced_motion(browser) -> list[str]:
    failures: list[str] = []
    context, page, problems = open_page(browser, reduced_motion="reduce")
    try:
        if not page.locator("#hero-stage .fl-stage").count():
            failures.append("reduced motion: #hero-stage .fl-stage is missing")
            return failures + problems

        first = page.locator("#hero-stage .fl-line").count()
        if first < 1:
            failures.append("reduced motion: the stage shows no lyric line")
        page.wait_for_timeout(2000)
        second = page.locator("#hero-stage .fl-line").count()
        if second != first:
            failures.append(
                f"reduced motion: line count changed from {first} to {second}")

        state = page.evaluate("() => FL.stage.instances[0].getState()")
        if state.get("playing"):
            failures.append("reduced motion: the stage is still animating")

        visible = page.evaluate(
            """() => {
              const line = document.querySelector('#hero-stage .fl-line');
              const unit = line ? line.querySelector('.fl-unit') : null;
              return {
                line: line ? Number(getComputedStyle(line).opacity) : 0,
                unit: unit ? Number(getComputedStyle(unit).opacity) : 0,
              };
            }""")
        if visible["line"] < 0.99 or visible["unit"] < 0.99:
            failures.append(
                f"reduced motion: the static lyric is not fully visible ({visible})")

        if page.locator("#top .hero-stage-toggle").is_visible():
            failures.append("reduced motion: the pause control should be hidden")
    finally:
        context.close()
    return failures + problems


def check_playground(browser) -> list[str]:
    failures: list[str] = []
    context, page, problems = open_page(browser)
    try:
        if not page.locator("#playground-stage .fl-stage").count():
            failures.append("#playground-stage .fl-stage is missing")
            return failures + problems

        instances = page.evaluate("() => FL.stage.instances.length")
        if instances < 2:
            failures.append(f"expected a hero and a playground stage, found {instances}")
            return failures + problems
        host = page.evaluate(
            "() => FL.stage.instances[1].container && FL.stage.instances[1].container.id")
        if host != "playground-stage":
            failures.append(
                f"FL.stage.instances[1] lives in #{host}, expected #playground-stage")
            return failures + problems

        # The playground starts from the product defaults, nothing else.
        config = page.evaluate("() => FL.stage.instances[1].getConfig()")
        defaults = page.evaluate("() => FL.data.defaults")
        if config != defaults:
            failures.append("the playground stage does not start from FL.data.defaults")

        rendered = page.locator("#playground-controls [data-control]").count()
        if rendered != 25:
            failures.append(f"the control panel renders {rendered} controls, expected 25")

        # ---- taskbar widget: three buttons and a read-only progress bar ----
        widget = page.locator("#playground-stage .fl-widget")
        if not widget.count():
            failures.append("#playground-stage .fl-widget is missing")
        else:
            buttons = widget.locator("button")
            if buttons.count() != 3:
                failures.append(f"the widget has {buttons.count()} buttons, expected 3")
            else:
                labels = [buttons.nth(i).get_attribute("aria-label") for i in range(3)]
                if labels[0] != "上一曲" or labels[2] != "下一曲" or labels[1] not in ("播放", "暂停"):
                    failures.append(f"widget button labels are {labels}")
            bars = widget.locator('[role="progressbar"]')
            if bars.count() != 1:
                failures.append(f"the widget has {bars.count()} progress bars, expected 1")
            else:
                bar = bars.first
                for attribute in ("aria-valuemin", "aria-valuemax", "aria-valuenow"):
                    if bar.get_attribute(attribute) is None:
                        failures.append(f"the progress bar has no {attribute}")
                if bar.locator("input, button, a, [tabindex]").count():
                    failures.append("the progress bar is not read-only")

        try:
            page.wait_for_function(
                "document.querySelectorAll('#playground-stage .fl-line').length >= 1",
                timeout=2500,
            )
        except Exception:
            failures.append("no .fl-line inside #playground-stage within 2.5s")

        page.locator("#playground").scroll_into_view_if_needed()
        page.wait_for_timeout(1200)
        ARTIFACTS.mkdir(parents=True, exist_ok=True)
        page.screenshot(path=str(ARTIFACTS / "playground.png"))

        # ---- a checkbox drives the stage ----
        reactive = page.locator('#playground-controls [data-control="music-reactive"]')
        if reactive.count() != 1:
            failures.append("the music-reactive checkbox is missing")
        else:
            if page.evaluate("() => FL.stage.instances[1].getConfig().musicReactive") is not False:
                failures.append("music-reactive is on before it was touched")
            reactive.click()
            if not page.evaluate("() => FL.stage.instances[1].getConfig().musicReactive"):
                failures.append("clicking music-reactive did not reach the stage")
            reactive.click()
            if page.evaluate("() => FL.stage.instances[1].getConfig().musicReactive"):
                failures.append("clicking music-reactive again did not switch it off")

        # ---- the widget play button flips the playing state ----
        toggle = page.locator('#playground-stage .fl-widget [data-action="toggle"]')
        if toggle.count() != 1:
            failures.append("the widget play button is missing")
        else:
            before = page.evaluate("() => FL.stage.instances[1].getState().playing")
            toggle.click()
            after = page.evaluate("() => FL.stage.instances[1].getState().playing")
            if after == before:
                failures.append("the widget play button did not flip the playing state")
            expected = "播放" if not after else "暂停"
            label = toggle.get_attribute("aria-label")
            if label != expected:
                failures.append(
                    f"the play button reads {label!r} after the click, expected {expected!r}")
            toggle.click()
            if page.evaluate("() => FL.stage.instances[1].getState().playing") != before:
                failures.append("the widget play button did not flip the state back")

        # ---- next / prev move the line index (paused, so nothing else does) ----
        if widget.count():
            page.evaluate("() => { FL.stage.instances[1].pause(); FL.stage.instances[1].seek(0); }")
            start = page.evaluate("() => FL.stage.instances[1].getIndex()")
            widget.locator('[data-action="next"]').click()
            following = page.evaluate("() => FL.stage.instances[1].getIndex()")
            if following != start + 1:
                failures.append(f"next moved the line index from {start} to {following}")
            widget.locator('[data-action="prev"]').click()
            back = page.evaluate("() => FL.stage.instances[1].getIndex()")
            if back != start:
                failures.append(f"prev moved the line index from {following} to {back}")
            widget.locator('[data-action="prev"]').click()
            if page.evaluate("() => FL.stage.instances[1].getIndex()") != 0:
                failures.append("prev at the first line left the index")
            page.evaluate("() => FL.stage.instances[1].play()")

        # ---- 20 quick control changes: no error, bounded lines, no repeats ----
        worst_excess = 0
        repeats = 0
        for step in range(20):
            kind = step % 5
            if kind == 0:
                page.locator('#playground-controls [data-control="music-reactive"]').click()
            elif kind == 1:
                value = ["candy", "cool", "warm", "neon"][step % 4]
                page.locator(
                    f'#playground-controls [data-control="palette"] [data-value="{value}"]'
                ).click()
            elif kind == 2:
                page.locator('#playground-controls [data-control="translation"]').click()
            elif kind == 3:
                page.evaluate(RANGE_JS, ["font-size", str(36 + (step % 5) * 2)])
            else:
                page.evaluate(RANGE_JS, ["max-lines", str(1 + step % 5)])
            lines = page.evaluate(LINES_JS)
            worst_excess = max(worst_excess, lines["count"] - lines["limit"])
            repeats += lines["duplicates"]
        if worst_excess > 1:
            failures.append(
                f"the stage held {worst_excess} lines more than maxVisibleLines")
        if repeats:
            failures.append(f"{repeats} duplicate lyric lines after quick control changes")

        # ---- all 25 controls still show what the stage holds ----
        def consistent(label: str) -> None:
            for line in page.evaluate(CONSISTENCY_JS):
                failures.append(f"{label}: {line}")

        consistent("after the quick control changes")

        # ---- one real interaction per control type ----
        # Segmented: a real mouse click on an option.
        gradient = page.locator(
            '#playground-controls [data-control="color-mode"] [data-value="gradient"]')
        gradient.click()
        if page.evaluate("() => FL.stage.instances[1].getConfig().colorMode") != "gradient":
            failures.append("a real click on the gradient option did not reach the stage")
        if gradient.get_attribute("aria-pressed") != "true":
            failures.append("the gradient option is not pressed after a real click")

        # Checkbox: the keyboard. Space activates a native checkbox, Enter
        # does not, so the check uses Space.
        burst = page.locator('#playground-controls [data-control="glitch-burst"]')
        burst.scroll_into_view_if_needed()
        burst.focus()
        burst_before = page.evaluate("() => FL.stage.instances[1].getConfig().glitchBurst")
        page.keyboard.press("Space")
        if page.evaluate("() => FL.stage.instances[1].getConfig().glitchBurst") == burst_before:
            failures.append("Space on a focused checkbox did not switch it")
        if burst.is_checked() != (not burst_before):
            failures.append("the checkbox does not show the state Space left it in")
        page.keyboard.press("Space")
        if page.evaluate("() => FL.stage.instances[1].getConfig().glitchBurst") != burst_before:
            failures.append("Space again did not switch the checkbox back")

        # Checkbox group: a real click on one of the nine labels.
        shrink = page.locator(
            '#playground-controls [data-control="exit-effects"] label', has_text="缩小")
        shrink.click()
        if "shrink" not in page.evaluate(
                "() => FL.stage.instances[1].getConfig().exitEffects"):
            failures.append("a real click on the 缩小 exit effect did not reach the stage")
        if not shrink.locator("input").is_checked():
            failures.append("the 缩小 exit effect box is not checked after a real click")

        # Range: the keyboard moves it one step at a time, End / Home jump.
        glow = page.locator('#playground-controls [data-control="glow"]')
        glow.scroll_into_view_if_needed()
        glow.focus()
        glow_start = page.evaluate("() => FL.stage.instances[1].getConfig().glowStrength")
        page.keyboard.press("ArrowRight")
        glow_step = page.evaluate("() => FL.stage.instances[1].getConfig().glowStrength")
        if abs(glow_step - glow_start - 0.05) > 1e-9:
            failures.append(
                f"ArrowRight moved the glow from {glow_start} to {glow_step}, expected one step")
        page.keyboard.press("End")
        if page.evaluate("() => FL.stage.instances[1].getConfig().glowStrength") != 1:
            failures.append("End did not take the glow slider to its maximum")
        page.keyboard.press("Home")
        if page.evaluate("() => FL.stage.instances[1].getConfig().glowStrength") != 0:
            failures.append("Home did not take the glow slider to its minimum")

        # Range: a real mouse drag across the track.
        size = page.locator('#playground-controls [data-control="font-size"]')
        size.scroll_into_view_if_needed()
        # Centre the slider in the viewport, then prove the drag really starts
        # on the slider: the sticky navigation must not sit on top of it.
        page.evaluate(
            """() => {
              const el = document.querySelector(
                '#playground-controls [data-control="font-size"]');
              const rect = el.getBoundingClientRect();
              window.scrollBy(0, rect.top + rect.height / 2 - window.innerHeight / 2);
            }""")
        box = size.bounding_box()
        size_before = page.evaluate("() => FL.stage.instances[1].getConfig().fontSize")
        middle = box["y"] + box["height"] / 2
        start_x = box["x"] + box["width"] * 0.3
        if page.evaluate(
                """([x, y]) => {
                  const el = document.querySelector(
                    '#playground-controls [data-control="font-size"]');
                  const hit = document.elementFromPoint(x, y);
                  return !(hit && (hit === el || el.contains(hit)));
                }""",
                [start_x, middle]):
            failures.append("the font size slider is covered at the point the drag starts")
        page.mouse.move(start_x, middle)
        page.mouse.down()
        page.mouse.move(box["x"] + box["width"] * 0.7, middle, steps=12)
        page.mouse.up()
        dragged = page.evaluate("() => FL.stage.instances[1].getConfig().fontSize")
        if dragged == size_before:
            failures.append("a real drag on the font size slider did not change the stage")
        if dragged != float(size.input_value()):
            failures.append(
                f"after a drag the slider shows {size.input_value()} and the stage holds {dragged}")

        # Colour: a real input event (Playwright fills the colour input).
        outline = page.locator('#playground-controls [data-control="outline-color"]')
        outline.scroll_into_view_if_needed()
        outline.fill("#ff5cd6")
        if page.evaluate("() => FL.stage.instances[1].getConfig().outlineColor") != "#ff5cd6":
            failures.append("filling the outline colour did not reach the stage")

        consistent("after the real interactions")

        # ---- the stage moves every setting, and all 25 controls follow ----
        page.evaluate(STAGE_SWEEP_JS)
        consistent("after the stage moved every setting")

        # ---- the controls follow the stage ----
        page.evaluate(
            "() => FL.stage.instances[1].setConfig({ palette: 'cool', musicReactive: true })")
        cool = page.locator('#playground-controls [data-control="palette"] [data-value="cool"]')
        neon = page.locator('#playground-controls [data-control="palette"] [data-value="neon"]')
        if cool.get_attribute("aria-pressed") != "true":
            failures.append("the palette control does not show the value set on the stage")
        if neon.get_attribute("aria-pressed") != "false":
            failures.append("the palette control still presses an option that is off")
        if not page.locator('#playground-controls [data-control="music-reactive"]').is_checked():
            failures.append("the music-reactive box does not follow the stage")

        # ---- reset restores the product defaults on both sides ----
        page.locator('#playground-controls [data-control="reset"]').click()
        if page.evaluate("() => FL.stage.instances[1].getConfig()") != defaults:
            failures.append("the reset button did not restore the product defaults")
        if page.locator('#playground-controls [data-control="music-reactive"]').is_checked():
            failures.append("the music-reactive box is still checked after a reset")
        if neon.get_attribute("aria-pressed") != "true":
            failures.append("the palette control is not back on neon after a reset")
        consistent("after the reset")

        overflow = page.evaluate(
            "document.documentElement.scrollWidth - window.innerWidth")
        if overflow > 0:
            failures.append(f"page scrolls sideways by {overflow}px")
    finally:
        context.close()
    return failures + problems


def check_playground_reduced_motion(browser) -> list[str]:
    failures: list[str] = []
    context, page, problems = open_page(browser, reduced_motion="reduce")
    try:
        if not page.locator("#playground-stage .fl-stage").count():
            failures.append("reduced motion: #playground-stage .fl-stage is missing")
            return failures + problems

        first = page.locator("#playground-stage .fl-line").count()
        if first < 1:
            failures.append("reduced motion: the playground stage shows no lyric line")
        page.wait_for_timeout(2000)
        second = page.locator("#playground-stage .fl-line").count()
        if second != first:
            failures.append(
                f"reduced motion: playground line count changed from {first} to {second}")

        if page.evaluate("() => FL.stage.instances[1].getState().playing"):
            failures.append("reduced motion: the playground stage is still animating")

        rendered = page.locator("#playground-controls [data-control]").count()
        if rendered != 25:
            failures.append(
                f"reduced motion: the control panel renders {rendered} controls, expected 25")

        # The controls still work; the static layout is rebuilt with the change.
        page.locator('#playground-controls [data-control="translation"]').click()
        if not page.evaluate("() => FL.stage.instances[1].getConfig().showTranslation"):
            failures.append("reduced motion: the translation switch did not reach the stage")
        if page.locator("#playground-stage .fl-translation").count() < 1:
            failures.append("reduced motion: the static layout shows no translation line")

        # The widget buttons are not dead controls: 「下一曲」 moves the
        # playhead, the stage shows the next line and the progress bar follows.
        next_button = page.locator('#playground-stage .fl-widget [data-action="next"]')
        if not next_button.count():
            failures.append("reduced motion: the widget has no next button")
        else:
            index_before = page.evaluate("() => FL.stage.instances[1].getIndex()")
            lines_before = page.evaluate(
                "() => Array.from(document.querySelectorAll('#playground-stage .fl-line'))"
                ".map((node) => node.textContent).join('|')")
            next_button.click()
            index_after = page.evaluate("() => FL.stage.instances[1].getIndex()")
            lines_after = page.evaluate(
                "() => Array.from(document.querySelectorAll('#playground-stage .fl-line'))"
                ".map((node) => node.textContent).join('|')")
            if index_after <= index_before:
                failures.append(
                    f"reduced motion: next moved the index from {index_before} "
                    f"to {index_after}")
            if lines_after == lines_before:
                failures.append("reduced motion: next did not change the lines on stage")
            state = page.evaluate("() => FL.stage.instances[1].getState()")
            if not state.get("positionMs"):
                failures.append("reduced motion: next left the playhead at 0")
            if state.get("playing"):
                failures.append("reduced motion: next started the animation loop")
            bar = page.locator('#playground-stage .fl-widget [role="progressbar"]')
            if int(bar.get_attribute("aria-valuenow") or "0") <= 0:
                failures.append(
                    "reduced motion: the progress bar still reads "
                    f"{bar.get_attribute('aria-valuenow')} after next")

            # Nothing keeps moving: the stage is still a static layout.
            settled = page.locator("#playground-stage .fl-line").count()
            page.wait_for_timeout(1000)
            if page.locator("#playground-stage .fl-line").count() != settled:
                failures.append("reduced motion: the line count changed after next")
    finally:
        context.close()
    return failures + problems


def check_content(browser) -> list[str]:
    """The flow steps, the FAQ panels and the navigation scroll spy."""
    failures: list[str] = []
    context, page, problems = open_page(browser)
    try:
        # ---- #how: clicking the third step shows its description ----
        tabs = page.locator('#how [role="tab"]')
        if tabs.count() != 8:
            failures.append(f"#how exposes {tabs.count()} tabs, expected 8")
        else:
            first_panel = page.locator("#how-panel-1")
            third_panel = page.locator("#how-panel-3")
            if not first_panel.is_visible():
                failures.append("the first flow panel is not visible before any click")
            if third_panel.is_visible():
                failures.append("the third flow panel is visible before its tab was clicked")
            tabs.nth(2).click()
            if not third_panel.is_visible():
                failures.append("clicking the third step did not show its panel")
            else:
                text = third_panel.inner_text().strip()
                if "优先取逐字歌词（YRC）" not in text:
                    failures.append(f"the third flow panel reads {text!r}")
            if first_panel.is_visible():
                failures.append("the first flow panel stayed visible after the third step")
            if tabs.nth(2).get_attribute("aria-selected") != "true":
                failures.append("the third step tab is not aria-selected after the click")
            if tabs.nth(0).get_attribute("aria-selected") != "false":
                failures.append("the first step tab is still aria-selected after the click")

            # Arrow keys move the selection, as a tab list has to.
            tabs.nth(2).focus()
            page.keyboard.press("ArrowRight")
            if tabs.nth(3).get_attribute("aria-selected") != "true":
                failures.append("ArrowRight did not select the fourth step")
            if not page.locator("#how-panel-4").is_visible():
                failures.append("ArrowRight did not show the fourth panel")
            page.keyboard.press("ArrowLeft")
            if tabs.nth(2).get_attribute("aria-selected") != "true":
                failures.append("ArrowLeft did not select the third step again")
            page.keyboard.press("End")
            if tabs.nth(7).get_attribute("aria-selected") != "true":
                failures.append("End did not select the last step")
            page.keyboard.press("Home")
            if tabs.nth(0).get_attribute("aria-selected") != "true":
                failures.append("Home did not select the first step")

        # ---- #faq: the first panel opens and shows its answer ----
        panels = page.locator("#faq details")
        if panels.count() != 10:
            failures.append(f"#faq has {panels.count()} <details>, expected 10")
        else:
            first = panels.first
            answer = first.locator(".faq-answer")
            if answer.is_visible():
                failures.append("the first FAQ answer is visible while the panel is closed")
            first.locator("summary").click()
            if not answer.is_visible():
                failures.append("clicking the first FAQ summary did not open the answer")
            else:
                text = answer.inner_text().strip()
                if "都不需要。发布产物是单个自包含 exe" not in text:
                    failures.append(f"the first FAQ answer reads {text!r}")
            if not first.evaluate("node => node.open"):
                failures.append("the first FAQ panel is not open after the click")

        # ---- scroll spy: the navigation follows the section in view ----
        for anchor in ("playground", "features", "how", "performance", "start", "faq"):
            link = f'#nav-menu a[href="#{anchor}"]'
            if not page.locator(link).count():
                failures.append(f"the navigation has no link to #{anchor}")

        page.evaluate(
            """() => {
              const target = document.querySelector('#performance');
              if (target) {
                target.scrollIntoView({ block: 'start' });
              }
            }""")
        if not page.locator("#performance").count():
            failures.append("the page has no #performance section to scroll to")
        else:
            try:
                page.wait_for_function(
                    """() => {
                      const link = document.querySelector('#nav-menu a[href="#performance"]');
                      return Boolean(link) && link.getAttribute('aria-current') === 'true'
                        && link.classList.contains('is-active');
                    }""",
                    timeout=3000,
                )
            except Exception:
                failures.append(
                    "scrolling to #performance did not mark its navigation link as current")

            active = page.evaluate(
                """() => Array.from(document.querySelectorAll('#nav-menu a[aria-current]'))
                  .map((node) => node.getAttribute('href'))""")
            if active != ["#performance"]:
                failures.append(f"the navigation marks {active} as current at #performance")
    finally:
        context.close()
    return failures + problems


def check_mobile(browser) -> list[str]:
    """390x844: no sideways scroll, the collapsed navigation works and the
    first screen fits the viewport width."""
    failures: list[str] = []
    context, page, problems = open_page(browser, viewport=MOBILE_VIEWPORT)
    try:
        layout = page.evaluate(LAYOUT_JS)
        if layout["overflow"] > 0:
            failures.append(f"390x844: page scrolls sideways by {layout['overflow']}px")

        toggle = page.locator("#nav-toggle")
        if not toggle.is_visible():
            failures.append("390x844: #nav-toggle is not visible")
        else:
            menu = page.locator("#nav-menu")
            if menu.is_visible():
                failures.append("390x844: #nav-menu is open before the toggle was clicked")
            toggle.click()
            if not menu.is_visible():
                failures.append("390x844: clicking #nav-toggle did not show #nav-menu")
            if toggle.get_attribute("aria-expanded") != "true":
                failures.append("390x844: #nav-toggle does not report aria-expanded=true")
            page.keyboard.press("Escape")
            if menu.is_visible():
                failures.append("390x844: Escape did not close #nav-menu")
            if page.evaluate("() => document.activeElement && document.activeElement.id") != "nav-toggle":
                failures.append("390x844: Escape did not return the focus to #nav-toggle")

        for line in page.evaluate(
                IN_VIEWPORT_JS,
                [[".hero h1", ".hero-actions .btn-primary", "#hero-stage .fl-stage"],
                 layout["innerWidth"]]):
            failures.append(f"390x844: {line}")

        # Below 480px the buttons run the full width of their row.
        actions = layout["heroActions"]
        if actions:
            for width in layout["heroActionButtons"]:
                if abs(width - actions["width"]) > 1:
                    failures.append(
                        f"390x844: a hero button is {width}px wide, the row is "
                        f"{actions['width']}px")
        card = layout["downloadCardContent"]
        button = layout["downloadButton"]
        if card is not None and button:
            if abs(button["width"] - card) > 1:
                failures.append(
                    f"390x844: the download button is {button['width']}px wide, "
                    f"the card content is {card}px")

        # The feature grid is a single column and the panel sits under the stage.
        if len(layout["featureColumns"]) != 1:
            failures.append(
                f"390x844: the feature grid has {len(layout['featureColumns'])} columns")
        stage_col = layout["stageCol"]
        controls = layout["controls"]
        if stage_col and controls:
            if controls["top"] < stage_col["bottom"] - 1:
                failures.append("390x844: the control panel is not below the stage")
            if abs(controls["width"] - stage_col["width"]) > 1:
                failures.append(
                    f"390x844: the control panel is {controls['width']}px wide, "
                    f"the stage column is {stage_col['width']}px")

        page.wait_for_timeout(400)
        ARTIFACTS.mkdir(parents=True, exist_ok=True)
        page.screenshot(path=str(ARTIFACTS / "mobile.png"))
    finally:
        context.close()
    return failures + problems


def check_wide(browser) -> list[str]:
    """2560x1440: the container stays 1200px wide and centred, nothing is
    stretched."""
    failures: list[str] = []
    context, page, problems = open_page(browser, viewport=WIDE_VIEWPORT)
    try:
        layout = page.evaluate(LAYOUT_JS)
        if layout["overflow"] > 0:
            failures.append(f"2560x1440: page scrolls sideways by {layout['overflow']}px")

        width = layout["containerWidth"]
        if width is None:
            failures.append("2560x1440: the page has no .container")
        else:
            if width > 1200.5:
                failures.append(f"2560x1440: .container is {width}px wide, over 1200px")
            left = layout["containerLeft"]
            right = layout["innerWidth"] - layout["containerRight"]
            if abs(left - right) > 1:
                failures.append(
                    f"2560x1440: .container is not centred ({left}px left, {right}px right)")

        ratio = layout["stageRatio"]
        if ratio is None or abs(ratio - 16 / 9) > 0.02:
            failures.append(f"2560x1440: the stage aspect ratio is {ratio}, expected 16:9")

        columns = layout["featureColumns"]
        if not columns:
            failures.append("2560x1440: the feature grid has no columns")
        else:
            widest = max(float(value.replace("px", "")) for value in columns)
            if widest > 320:
                failures.append(
                    f"2560x1440: a feature column is {widest}px wide, the grid is stretched")

        if len(layout["heroColumns"]) != 2:
            failures.append(
                f"2560x1440: the hero has {len(layout['heroColumns'])} columns")
        if layout["stageColPosition"] != "sticky":
            failures.append(
                f"2560x1440: the stage column is {layout['stageColPosition']}, not sticky")

        page.wait_for_timeout(400)
        ARTIFACTS.mkdir(parents=True, exist_ok=True)
        page.screenshot(path=str(ARTIFACTS / "wide.png"))
    finally:
        context.close()
    return failures + problems


def check_narrow_reduced_motion(browser) -> list[str]:
    """390x844 with reduced motion: a static stage, and a page that is not
    blank."""
    failures: list[str] = []
    context, page, problems = open_page(
        browser, viewport=MOBILE_VIEWPORT, reduced_motion="reduce")
    try:
        if not page.locator("#hero-stage .fl-stage").count():
            failures.append("narrow reduced motion: #hero-stage .fl-stage is missing")
            return failures + problems

        first = page.locator("#hero-stage .fl-line").count()
        if first < 1:
            failures.append("narrow reduced motion: the stage shows no lyric line")
        page.wait_for_timeout(2000)
        second = page.locator("#hero-stage .fl-line").count()
        if second != first:
            failures.append(
                f"narrow reduced motion: line count changed from {first} to {second}")

        if page.evaluate("() => FL.stage.instances[0].getState().playing"):
            failures.append("narrow reduced motion: the stage is still animating")

        heading = page.locator("h1").first
        if not heading.is_visible():
            failures.append("narrow reduced motion: the h1 is not visible")
        else:
            height = heading.bounding_box()["height"]
            if height <= 0:
                failures.append(f"narrow reduced motion: the h1 is {height}px high")

        text_length = page.evaluate(
            "() => document.querySelector('main').innerText.trim().length")
        if text_length < 500:
            failures.append(
                f"narrow reduced motion: the page shows only {text_length} characters")

        overflow = page.evaluate(
            "document.documentElement.scrollWidth - window.innerWidth")
        if overflow > 0:
            failures.append(f"narrow reduced motion: page scrolls sideways by {overflow}px")
    finally:
        context.close()
    return failures + problems


def open_page_font_unreachable(browser):
    """A context whose font mirror answers with one @font-face rule whose
    file is then aborted: the page has to fall back to its system fonts."""
    context = browser.new_context(viewport=VIEWPORT)

    def stylesheet(route) -> None:
        UNREACHABLE["stylesheets"] += 1
        route.fulfill(status=200, content_type="text/css", body=UNREACHABLE_CSS)

    def font_file(route) -> None:
        UNREACHABLE["font_files"] += 1
        route.abort()

    context.route(FONT_MIRROR_CSS, stylesheet)
    context.route(FONT_MIRROR_FILES, font_file)

    page = context.new_page()
    problems: list[str] = []

    def on_console(message) -> None:
        if message.type != "error":
            return
        location = message.location or {}
        if FONT_MIRROR_FILES.match(location.get("url") or ""):
            # The blocked font file itself; not a script error.
            return
        problems.append(f"console error: {message.text}")

    def on_failed(request) -> None:
        if FONT_MIRROR_FILES.match(request.url):
            return
        problems.append(f"request failed: {request.url} ({request.failure})")

    page.on("console", on_console)
    page.on("pageerror", lambda error: problems.append(f"page error: {error}"))
    page.on("requestfailed", on_failed)
    page.goto(DIST.as_uri(), wait_until="load")
    wait_for_font_stylesheet(page, problems)
    return context, page, problems


def check_font_unreachable(browser) -> list[str]:
    """The font mirror cannot be reached: the page still renders."""
    failures: list[str] = []
    context, page, problems = open_page_font_unreachable(browser)
    try:
        page.wait_for_timeout(1000)

        if UNREACHABLE["stylesheets"] != 1:
            failures.append(
                f"font unreachable: the mirror stylesheet was answered "
                f"{UNREACHABLE['stylesheets']} times, expected once")
        if UNREACHABLE["font_files"] < 1:
            failures.append("font unreachable: no font file request was blocked")

        heading = page.locator("h1").first
        if not heading.is_visible():
            failures.append("font unreachable: the h1 is not visible")
        else:
            height = heading.bounding_box()["height"]
            if height <= 0:
                failures.append(f"font unreachable: the h1 is {height}px high")

        loaded = page.evaluate("() => document.fonts.check('16px \"Noto Sans SC\"')")
        if loaded:
            failures.append(
                'font unreachable: document.fonts.check(\'16px "Noto Sans SC"\') is true')

        overflow = page.evaluate(
            "document.documentElement.scrollWidth - window.innerWidth")
        if overflow > 0:
            failures.append(f"font unreachable: page scrolls sideways by {overflow}px")
    finally:
        context.close()
    return failures + problems


def check_keyboard(browser) -> list[str]:
    """Tab reaches the first navigation link and shows a focus ring."""
    failures: list[str] = []
    context, page, problems = open_page(browser)
    try:
        first_link = page.locator("#nav-menu a").first
        if not first_link.count():
            failures.append("keyboard: #nav-menu has no link")
            return failures + problems

        reached = False
        for _ in range(8):
            page.keyboard.press("Tab")
            if page.evaluate(
                    "() => document.activeElement === document.querySelector('#nav-menu a')"):
                reached = True
                break
        if not reached:
            failures.append("keyboard: Tab never reached the first navigation link")
            return failures + problems

        focus = page.evaluate(
            """() => {
              const node = document.activeElement;
              const style = getComputedStyle(node);
              return {
                outlineStyle: style.outlineStyle,
                outlineWidth: parseFloat(style.outlineWidth) || 0,
                boxShadow: style.boxShadow,
                matches: node.matches(':focus-visible'),
              };
            }""")
        if not focus["matches"]:
            failures.append("keyboard: the focused link does not match :focus-visible")
        if focus["outlineStyle"] == "none" and focus["boxShadow"] == "none":
            failures.append("keyboard: the focused link shows no visible focus style")
        if focus["outlineStyle"] != "none" and focus["outlineWidth"] <= 0:
            failures.append("keyboard: the focus outline has no width")
    finally:
        context.close()
    return failures + problems


# The widths the responsive rules are written for, the two edges of the
# 769px-799px band where the navigation links used to lose their padding, and
# two widths inside the 481-767px band that used to be verified by hand.
BREAKPOINT_WIDTHS = (390, 480, 560, 700, 768, 769, 785, 799, 800, 1024, 1025, 1440, 2560)


def check_breakpoints(browser) -> list[str]:
    """Every responsive rule of the plan, width by width, plus a contrast
    audit of the whole page at that width."""
    failures: list[str] = []
    for width in BREAKPOINT_WIDTHS:
        context, page, problems = open_page(
            browser, viewport={"width": width, "height": 900})
        try:
            layout = page.evaluate(LAYOUT_JS)
            label = f"{width}px"

            if layout["overflow"] > 0:
                failures.append(f"{label}: page scrolls sideways by {layout['overflow']}px")
            container_width = layout["containerWidth"]
            if container_width is not None and container_width > 1200.5:
                failures.append(f"{label}: .container is {container_width}px wide")

            # Navigation: collapsed at 768px and below, links above it, and the
            # same padding on both sides whenever the links are on screen.
            if width <= 768:
                if not layout["navToggleVisible"]:
                    failures.append(f"{label}: #nav-toggle is not visible")
                if layout["navMenuVisible"]:
                    failures.append(f"{label}: #nav-menu is open without a click")
            else:
                if layout["navToggleVisible"]:
                    failures.append(f"{label}: #nav-toggle is visible next to the links")
                if not layout["navMenuVisible"]:
                    failures.append(f"{label}: #nav-menu is not visible")
                left = layout["navLeftPad"]
                right = layout["navRightPad"]
                if left is None or right is None or abs(left - right) > 1:
                    failures.append(
                        f"{label}: the navigation padding is {left}px left and "
                        f"{right}px right")

            # 1024px and below: hero and playground are one column.
            hero_columns = len(layout["heroColumns"])
            playground_columns = len(layout["playgroundColumns"])
            if width <= 1024:
                if hero_columns != 1:
                    failures.append(f"{label}: the hero has {hero_columns} columns")
                if playground_columns != 1:
                    failures.append(
                        f"{label}: the playground has {playground_columns} columns")
                if layout["stageColPosition"] != "static":
                    failures.append(
                        f"{label}: the stage column is {layout['stageColPosition']}")
            else:
                if hero_columns != 2:
                    failures.append(f"{label}: the hero has {hero_columns} columns")
                if playground_columns != 2:
                    failures.append(
                        f"{label}: the playground has {playground_columns} columns")

            # Feature grid: one column at 480px and below, two columns up to
            # 1024px.
            feature_columns = len(layout["featureColumns"])
            if width <= 480:
                if feature_columns != 1:
                    failures.append(
                        f"{label}: the feature grid has {feature_columns} columns")
            elif width <= 1024:
                if feature_columns != 2:
                    failures.append(
                        f"{label}: the feature grid has {feature_columns} columns")

            # Flow steps: a vertical list at 768px and below.
            flow_columns = len(layout["flowColumns"])
            if width <= 768 and flow_columns != 1:
                failures.append(f"{label}: the flow steps have {flow_columns} columns")

            for line in page.evaluate(CONTRAST_JS):
                failures.append(f"{label}: contrast {line}")
        finally:
            context.close()
        failures += [f"{width}px: {item}" for item in problems]
    return failures


def main() -> int:

    failures = build()
    if failures:
        for item in failures:
            print(f"e2e.py: FAIL {item}")
        return 1

    with sync_playwright() as playwright:
        browser = playwright.chromium.launch(
            executable_path=CHROMIUM_PATH,
            args=CHROMIUM_ARGS,
        )
        try:
            failures += check_hero(browser)
            failures += check_playground(browser)
            failures += check_content(browser)
            failures += check_reduced_motion(browser)
            failures += check_playground_reduced_motion(browser)
            failures += check_mobile(browser)
            failures += check_wide(browser)
            failures += check_narrow_reduced_motion(browser)
            failures += check_font_unreachable(browser)
            failures += check_keyboard(browser)
            failures += check_breakpoints(browser)
        finally:
            browser.close()

    # The gate must not depend on the font mirror: every context has to get
    # its stylesheet from the pin, and no font file may be fetched at all.
    if PINNED["stylesheets"] != PINNED["contexts"]:
        failures.append(
            f"the font mirror pin answered {PINNED['stylesheets']} of "
            f"{PINNED['contexts']} stylesheet requests")
    if PINNED["font_files"]:
        failures.append(
            f"{PINNED['font_files']} font file requests were made despite the pinned stylesheet")

    if failures:
        for item in failures:
            print(f"e2e.py: FAIL {item}")
        return 1

    print(f"e2e.py: OK ({DIST}, screenshots in {ARTIFACTS}, "
          f"font mirror pinned in {PINNED['contexts']} contexts)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
