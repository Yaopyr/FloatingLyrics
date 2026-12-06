# FloatingLyrics Website Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a two-page Chinese marketing site for FloatingLyrics and deploy it on Vercel via Git integration.

**Architecture:** Static HTML/CSS in `site/`, zero JavaScript, shared `assets/site.css` and self-hosted woff2 fonts. `site/` is the Vercel project root; Vercel imports the GitHub repo, sets Root Directory to `site`, and auto-deploys on every push to `master`. No build step.

**Tech Stack:** HTML5, CSS custom properties / grid / flex / 3D transforms / keyframes, native `<details>`, self-hosted fonts (Instrument Serif, Inter variable, Noto Serif SC subset), Vercel static hosting.

**Spec:** `docs/superpowers/specs/2026-12-06-floatinglyrics-website-design.md`

## Global Constraints

- Zero JavaScript: no `<script>` tags anywhere under `site/`. FAQ uses native `<details>`.
- Chinese copy; Latin technical terms (Windows, exe, SMTC, DPI, 3D) stay in English.
- State the platform limit exactly: Windows 10 19041+ / Windows 11, x64.
- Download URL (exact): `https://github.com/Yaopyr/FloatingLyrics/releases/latest/download/FloatingLyrics.exe`
- Releases URL (exact): `https://github.com/Yaopyr/FloatingLyrics/releases`
- Never hardcode a version number; every "最新版" entry points to `releases/latest`.
- Include the non-official disclaimer and the unsigned-exe SmartScreen note.
- Colors, radii, fonts, breakpoints, and section spacing follow spec §9 exactly.
- No external requests: fonts, icons, and images are local or inline. The only external URLs are GitHub links.
- All loops respect `prefers-reduced-motion: reduce`; base styles show the final state, animations start from hidden.
- Internal links use relative `index.html` / `guide.html` so local preview works; Vercel `cleanUrls` serves `/` and `/guide`.
- Every commit message ends with `Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>`.

## Review Focus

These are the failure modes a visitor would hit that no single task otherwise exercises; each line has a test in its owning task.

1. **390px mobile overflow** — no horizontal scroll; middle nav links hidden; download button and “在电脑上打开” hint visible.
2. **Download is the exe** — the primary CTA starts the asset download directly (`latest/download/FloatingLyrics.exe`), not the Release page, with no JavaScript.
3. **Trust copy** — unsigned-exe SmartScreen note and the non-official disclaimer are present on the homepage.
4. **Reduced motion** — all looping animations stop and the static final state stays legible.
5. **Font failure** — if a woff2 fails to load, the fallback stacks keep all text readable (no invisible text).
6. **FAQ keyboard + long Chinese** — native `<details>` opens with keyboard; long headings and answers do not overflow.
7. **Links** — local `guide.html` and anchor links work in preview, and `/guide` works under Vercel `cleanUrls`.

---

### Task 1: Scaffold, design tokens, Latin fonts, header, hero

**Files:**
- Create: `site/index.html`
- Create: `site/guide.html`
- Create: `site/assets/site.css`
- Create: `site/assets/fonts/instrument-serif-latin-400.woff2`
- Create: `site/assets/fonts/inter-latin-var.woff2`
- Create: `site/assets/fonts/OFL.txt`
- Create: `site/favicon.svg`
- Create: `site/vercel.json`

**Interfaces:**
- Produces CSS tokens: `--canvas:#101012`, `--surface:#252529`, `--surface-black:#000000`, `--surface-panel:#19191b`, `--hairline:#303032`, `--hairline-soft:#28282a`, `--ink:#f7f4ef`, `--ink-soft:#c2c2c1`, `--ink-muted:#a3a3a3`, `--primary:#f7f4ef`, `--on-primary:#101012`, `--aura-pink:#e64468`, `--aura-orange:#e66121`, `--accent-pink:#fd429c`, `--accent-green:#02d95c`, `--radius-card:24px`, `--radius-media:20px`, `--radius-frame:36px`, `--radius-pill:9999px`, `--container:1240px`, `--gutter:20px`, `--section-gap:120px`, `--font-display`, `--font-body`.
- Produces shared classes: `.container`, `.section`, `.section-head`, `.eyebrow`, `.lead`, `.site-header`, `.site-header-inner`, `.brand`, `.site-nav`, `.btn`, `.btn-primary`, `.btn-ghost`, `.btn-sm`, `.btn-lg`, `.hero`, `.hero-copy`, `.hero-actions`, `.hero-meta`, `.hero-visual`, `.desktop-scene`, `.scene-wallpaper`, `.lyric-layer`, `.lyric-line`, `.lyric-char`, `.aura`, `.aura-pink`, `.aura-orange`, `.aura-magenta`, `.grain`, `.skip-link`, `.sr-only`.
- Produces header/nav markup with exact links: `index.html`, `#features`, `#demo`, `guide.html`, GitHub, download exe.
- Produces `index.html` with hero and placeholder sections carrying IDs `features`, `demo`, `settings`, `download`, `privacy`, `faq`.
- Produces `guide.html` shell with the same header and an `<h1>使用说明</h1>` placeholder in `<main>`.
- Produces `@font-face` names `Instrument Serif` (400) and `Inter` (400–600 variable).

- [ ] **Step 1: Create directories**

Run:
```bash
mkdir -p site/assets/fonts
```

- [ ] **Step 2: Download Latin fonts from Google Fonts**

Run this Python block from the repo root. It extracts the `/* latin */` woff2 URL for Instrument Serif and downloads the single Inter variable latin file:

```bash
python - <<'PY'
import re, urllib.parse, urllib.request
from pathlib import Path

UA = {'User-Agent': 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120 Safari/537.36'}
OUT = Path('site/assets/fonts')

def latin_url(css_url):
    css = urllib.request.urlopen(urllib.request.Request(css_url, headers=UA), timeout=30).read().decode()
    m = re.search(r'/\* latin \*/\s*@font-face\s*\{.*?url\((https://[^)]+\.woff2)\)', css, re.S)
    if not m:
        raise SystemExit('latin block not found: ' + css_url)
    return m.group(1)

def get(url, dest):
    data = urllib.request.urlopen(url, timeout=30).read()
    Path(OUT / dest).write_bytes(data)
    print(dest, len(data), data[:4])

get(latin_url('https://fonts.googleapis.com/css2?family=Instrument+Serif&display=swap'),
    'instrument-serif-latin-400.woff2')
get(latin_url('https://fonts.googleapis.com/css2?family=Inter:wght@400;500;600&display=swap'),
    'inter-latin-var.woff2')
PY
```

Expected: both files print `b'wOF2'`; Inter is one variable file reused for weights 400–600.

- [ ] **Step 3: Download OFL license texts**

Run:
```bash
for p in instrumentserif inter notoserifsc; do
  gh api repos/google/fonts/contents/ofl/$p/OFL.txt --jq .content | base64 -d > "/tmp/ofl-$p.txt"
done
{
  echo "Instrument Serif — SIL Open Font License 1.1"
  echo "Source: https://fonts.google.com/specimen/Instrument+Serif"
  echo
  cat /tmp/ofl-instrumentserif.txt
  echo
  echo "Inter — SIL Open Font License 1.1"
  echo "Source: https://fonts.google.com/specimen/Inter"
  echo
  cat /tmp/ofl-inter.txt
  echo
  echo "Noto Serif SC — SIL Open Font License 1.1"
  echo "Source: https://fonts.google.com/noto/specimen/Noto+Serif+SC"
  echo
  cat /tmp/ofl-notoserifsc.txt
} > site/assets/fonts/OFL.txt
```

Expected: `site/assets/fonts/OFL.txt` is non-empty and names all three fonts.

- [ ] **Step 4: Write `site/assets/site.css` — tokens, reset, typography, layout, buttons, header, hero scene**

Requirements:
- `:root` tokens exactly as listed in Interfaces.
- `--font-display: "Instrument Serif", "Noto Serif SC", "Songti SC", "STSong", "SimSun", serif;`
- `--font-body: "Inter", "PingFang SC", "Microsoft YaHei", "Noto Sans SC", sans-serif;`
- `@font-face` for Instrument Serif (`font-display: swap`) and Inter with `font-weight: 400 600`. Do not declare Noto Serif SC yet; Task 5 adds its file and declaration.
- Container 1240px + 20px padding; `.section` bottom padding 120px (72px under 820px).
- Header sticky 80px, canvas background with blur, bottom 1px hairline.
- Hero: two columns on ≥1024px (copy left, visual right), stacked below; eyebrow, serif h1 with `clamp(48px, 8vw, 96px)`, lead, primary + ghost pill buttons, meta line.
- `.desktop-scene`: aspect-ratio 16/10, `--surface-black` base, 36px radius, 1px hairline, overflow hidden, subtle radial wallpaper gradients, bottom taskbar strip 6% height.
- Three `.lyric-line` elements with different positions/sizes/colors, `perspective(800px)` + `rotateY/rotateZ`, `text-shadow` glow; each character is a `.lyric-char` span with `--i` index.
- `.lyric-char` base state is fully visible (`opacity:1; transform:none; filter:none`). Keyframes animate from `opacity:0; translateY(.4em); filter:blur(6px)`.
- Floating keyframes 8–12s; one line gets a subtle RGB-split glitch with `text-shadow` and a clipped pseudo-element.
- `.aura` blurred radial blobs (blur 90px) and `.grain` using an inline SVG `feTurbulence` data URI at opacity 0.05; `pointer-events:none`.
- `@media (prefers-reduced-motion: reduce)`: disable animations/transitions globally; ensure the final state remains visible.
- `:focus-visible` outline 2px `var(--ink)`, offset 3px; `.skip-link` styles; `.sr-only`.

- [ ] **Step 5: Write `site/index.html` head, header, hero, placeholders**

Head exact values:
```html
<!doctype html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>FloatingLyrics — 让歌词浮在桌面上</title>
  <meta name="description" content="网易云音乐正在播放的歌词，逐字弹出、3D 倾斜、随机落在桌面任意角落。Windows 桌面歌词层，绿色单文件，无账号、无遥测。">
  <link rel="icon" href="favicon.svg" type="image/svg+xml">
  <link rel="preload" href="assets/fonts/instrument-serif-latin-400.woff2" as="font" type="font/woff2" crossorigin>
  <link rel="preload" href="assets/fonts/inter-latin-var.woff2" as="font" type="font/woff2" crossorigin>
  <link rel="stylesheet" href="assets/site.css">
</head>
```

Header: `.site-header` with brand `FloatingLyrics`, nav links `功能` / `演示` / `使用说明` / `GitHub`, and a `.btn.btn-primary.btn-sm` download pill. GitHub link uses `target="_blank" rel="noopener"`.

Hero exact copy:
- eyebrow: `WINDOWS 桌面歌词 · 跟随网易云音乐`
- h1: `让歌词` line break `浮在桌面上`
- lead: `网易云音乐正在播放的歌词，逐字弹出、3D 倾斜、随机落在桌面任意角落；全屏之上也清晰可见，不抢焦点。`
- primary CTA: `下载最新版` → exe URL.
- ghost CTA: `查看使用说明` → `guide.html`.
- meta: `Windows 10 19041+ / 11 · x64 · 绿色单文件`

Scene demo text (original copy, not a real lyric): `夜色落在屏幕上`, `每一句都浮起来`, `逐字 · 3D · 随机落点`. Split each Chinese line into `.lyric-char` spans with incrementing `--i`.

Add empty placeholder sections:
```html
<section id="features" class="section" aria-label="功能"></section>
<section id="demo" class="section" aria-label="演示"></section>
<section id="settings" class="section" aria-label="设置"></section>
<section id="download" class="section" aria-label="下载"></section>
<section id="privacy" class="section" aria-label="隐私"></section>
<section id="faq" class="section" aria-label="常见问题"></section>
```

- [ ] **Step 6: Write `site/guide.html` shell**

Same `<head>` (title `使用说明 — FloatingLyrics`), same header (links point to `index.html#features`, `index.html#demo`, `guide.html`), `<main>` with `.guide-hero` containing `<h1>使用说明</h1>` and a lead. Footer placeholder added in Task 3.

- [ ] **Step 7: Write `site/favicon.svg`, `site/vercel.json`**

`favicon.svg`: 64×64 rounded square, canvas `#101012`, an ivory floating lyric stroke, one `#fd429c` dot. `aria-hidden` not needed in SVG file.

`site/vercel.json`:
```json
{
  "cleanUrls": true,
  "trailingSlash": false
}
```

- [ ] **Step 8: Run checks**

Start `python -m http.server 4173 --directory site` in the background, then run:
```bash
curl -s -o /dev/null -w "%{http_code}\n" http://127.0.0.1:4173/
curl -s -o /dev/null -w "%{http_code}\n" http://127.0.0.1:4173/guide.html
curl -s http://127.0.0.1:4173/ | grep -q "让歌词"
curl -s http://127.0.0.1:4173/ | grep -q "浮在桌面上"
grep -q -- "--canvas: #101012" site/assets/site.css
grep -q "prefers-reduced-motion" site/assets/site.css
! grep -R "<script" site
for f in site/assets/fonts/*.woff2; do head -c 4 "$f"; echo " $f"; done
```
Expected: `200`, `200`, all greps exit 0, no `<script>`, each font prints `wOF2`.

- [ ] **Step 9: Stop the server and commit**

```bash
git add site
git commit -m "$(cat <<'EOF'
feat(site): scaffold landing hero and design tokens

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 2: Feature grid, demo section, settings mockup

**Files:**
- Modify: `site/index.html`
- Modify: `site/assets/site.css`

**Interfaces:**
- Consumes tokens and shared classes from Task 1.
- Produces classes: `.feature-grid`, `.feature-card`, `.feature-icon`, `.feature-title`, `.feature-text`, `.demo-grid`, `.demo-frame`, `.demo-stage`, `.demo-caption`, `.demo-line`, `.settings-split`, `.settings-copy`, `.settings-mock`, `.mock-titlebar`, `.mock-sidebar`, `.mock-panel`, `.mock-row`, `.mock-toggle`, `.mock-segmented`, `.mock-slider`.
- Fills `#features`, `#demo`, `#settings`.

- [ ] **Step 1: Confirm the sections are empty**

Run: `grep -c 'class="feature-card"' site/index.html`
Expected: `0`.

- [ ] **Step 2: Add the feature grid**

Inside `#features`, add `.section-head` with h2 `桌面上的每一句，都可以不一样` and the 8 cards from spec §8.2. Each card: inline SVG icon (24px, stroke 1.5, `currentColor`), h3 title, one-sentence text. Exact card titles: `逐字弹出`, `随机落点`, `3D 透视`, `随机字号与换行`, `可组合动效`, `任务栏小组件`, `多显示器与全屏`, `即时设置`. Icons are simple line symbols; builder chooses the paths.

- [ ] **Step 3: Add the demo section**

Inside `#demo`, add h2 `不止一句歌词`, a one-line lead, and three `.demo-frame` elements:
1. caption `逐字弹出` — text `夜色落在屏幕上` split into characters, staggered reveal.
2. caption `3D 透视` — text `每一句都浮起来` with perspective tilt and slow float.
3. caption `故障退场` — text `逐字 · 3D · 随机落点` with RGB split and slice glitch.
Each frame has `.demo-stage` (16/9, `--surface`, 20px radius) and `.demo-caption` (h3 + one sentence). Animations loop 9–12s with long static pauses.

- [ ] **Step 4: Add the settings mockup**

Inside `#settings`, add a two-column `.settings-split`:
- Left `.settings-copy`: h2 `把每一句歌词调成你的样子`, paragraph `外观、动效、布局、系统四组设置，修改即时保存并实时预览。字体、字号、随机方式、3D 透视、故障特效都可以单独调。`, ghost link `查看设置说明 →` → `guide.html#settings`.
- Right `.settings-mock` marked `aria-hidden="true"` (decorative): Fluent-style window with title bar `FloatingLyrics 设置`; sidebar items `外观` (active ivory pill), `动效`, `布局`, `系统`; panel rows `字体 Microsoft YaHei`, `字号 56 px` with slider, `大小随机方式` segmented `关闭 / 整句随机 / 逐字随机` (逐字随机 active), `3D 透视` toggle on, `故障特效` toggle on, `同步偏移 0 ms`.

- [ ] **Step 5: Add CSS for the three sections**

Requirements:
- `.feature-grid` 4 columns ≥1240px, 2 columns 820–1239px, 1 column <820px; cards `--surface`, 1px hairline, 24px radius, 20–24px padding, no shadow.
- `.demo-grid` 3 columns desktop, 1 column mobile; frames use `--surface` and 20px radius.
- `.settings-split` 2 columns ≥1024px, stacked below; mock uses `--surface-panel`, 24px radius, 1px hairline, Fluent-like spacing.
- All loops respect the existing reduce block; do not add a second reduce block that conflicts.

- [ ] **Step 6: Run checks**

```bash
grep -c 'class="feature-card"' site/index.html   # 8
grep -c 'class="demo-frame"' site/index.html     # 3
grep -c 'class="mock-row"' site/index.html       # >= 5
grep -q "可组合动效" site/index.html
! grep -R "<script" site
```
Expected: counts above; all greps pass.

- [ ] **Step 7: Controller visual check (main session)**

Open `http://127.0.0.1:4173/` at 1440px. Confirm: feature grid is 4×2, cards are evenly sized, demo frames animate, settings mock is legible, no console errors. This step is run by the controller, not the implementer.

- [ ] **Step 8: Commit**

```bash
git add site/index.html site/assets/site.css
git commit -m "$(cat <<'EOF'
feat(site): add features, motion demos, and settings mockup

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 3: Download, privacy, FAQ, footer

**Files:**
- Modify: `site/index.html`
- Modify: `site/assets/site.css`

**Interfaces:**
- Consumes shared classes from Tasks 1–2.
- Produces classes: `.download-panel`, `.download-list`, `.download-meta`, `.download-note`, `.mobile-hint`, `.privacy-list`, `.disclaimer`, `.faq-list`, `.faq-item`, `.faq-summary`, `.site-footer`, `.footer-grid`, `.footer-col`, `.footer-legal`.
- Fills `#download`, `#privacy`, `#faq`; adds the site footer.

- [ ] **Step 1: Add the download section**

Before the markup, regenerate the display subset with the same script as Task 9 (Step 1), adding these new display strings: `一个 exe，双击就能用`, `隐私与免责`, `常见问题`. Keep `wOF2` and record the size.

Inside `#download`, add a `.download-panel` (transparent glass: `rgba(37, 37, 41, 0.45)`, 1px hairline, 36px radius; not an opaque card) with full-bleed auras behind the section:
- h2 `一个 exe，双击就能用` with `.lyric-fx`
- lead `自包含，无需安装 .NET 运行时。不登录、无遥测，配置与日志只保存在本机。`
- `.btn.btn-primary.btn-lg` `下载最新版` → `https://github.com/Yaopyr/FloatingLyrics/releases/latest/download/FloatingLyrics.exe`
- ghost link `全部版本` → `https://github.com/Yaopyr/FloatingLyrics/releases`
- meta `Windows 10 19041+ / Windows 11 · x64 · 约 193MB · 单文件 · MIT`
- note `exe 尚未代码签名，首次运行 Windows 可能显示 SmartScreen 提示：点「更多信息 → 仍要运行」。`
- `.mobile-hint` `仅支持 Windows，建议在电脑上打开本页下载。` (visible only <820px)

Give the panel `.fx` with a subtle rise (`--fx-y: 28px`, no rotation), so it enters and leaves on scroll.

- [ ] **Step 2: Add privacy and disclaimer**

Inside `#privacy`, add h2 `隐私与免责` with `.lyric-fx` and a 5-item list from spec §8.4. Add a `.disclaimer` block with `FloatingLyrics 是非官方项目，与网易云音乐没有关联。歌词来自公开接口，仅供个人学习与桌面美化使用。` Give the section head and list `.fx` (alternate rise/tilt, subtle).

- [ ] **Step 3: Add FAQ**

Inside `#faq`, add h2 `常见问题` with `.lyric-fx` and six native `<details>` items. Give the section head `.fx`; do not animate individual details. Exact questions:
1. `歌词不同步怎么办？` → 设置窗口的「播放诊断」里微调「同步偏移」；确认网易云音乐客户端正在播放。
2. `为什么有的歌没有逐字歌词？` → 部分逐字歌词需要登录才能获取；匿名拿不到时会按句时长均匀分配。
3. `独占全屏的游戏里能看到吗？` → 不能；只支持无边框/窗口化全屏。
4. `任务栏小组件为什么不显示？` → 只支持主显示器水平任务栏，且只跟随网易云音乐会话。
5. `会接管播放控制吗？` → 不会；歌词层只读，小组件通过 SMTC 转发控制。
6. `会收集我的数据吗？` → 不登录、不上传遥测；配置与日志只保存在本机 `%APPDATA%\FloatingLyrics\`。

- [ ] **Step 4: Add the footer**

`.site-footer` with brand, tagline, three link columns (`产品`: 功能/演示/下载; `使用`: 使用说明/常见问题; `项目`: GitHub/Releases/Issues/MIT License), a hairline rule, and the legal row `© 2026 FloatingLyrics · 非官方项目，与网易云音乐没有关联。` All external links `target="_blank" rel="noopener"`. Add the same footer markup to `site/guide.html` now.

- [ ] **Step 5: Add CSS**

The download panel is `rgba(37, 37, 41, 0.45)` with a 1px hairline and 36px radius; auras live behind the section (full-bleed), not inside the panel. Download list two columns on desktop, one on mobile; `.mobile-hint { display:none }` and `@media (max-width: 819.98px){ .mobile-hint{display:block} }`; FAQ rows with bottom hairline and `summary` cursor/focus; footer grid 3 columns desktop, stacked mobile; legal row `--ink-muted` 12px. Keep `.lyric-fx` on headings only and `.fx` on wrappers; never both on one element.

- [ ] **Step 6: Run checks**

```bash
grep -q "releases/latest/download/FloatingLyrics.exe" site/index.html
grep -q "SmartScreen" site/index.html
grep -q "非官方项目" site/index.html
grep -q "Windows 10 19041+ / Windows 11" site/index.html
grep -c '<details' site/index.html    # 6
! grep -R "<script" site
! grep -R "2\.3\.1" site
curl -sIL --ssl-no-revoke -o /dev/null -w "%{http_code} %{url_effective}\n" \
  https://github.com/Yaopyr/FloatingLyrics/releases/latest/download/FloatingLyrics.exe
```
Expected: all greps pass, details count 6, no version hardcode, curl ends at `200` on a `…/releases/download/v…/FloatingLyrics.exe` URL. `--ssl-no-revoke` avoids this machine's schannel revocation-check failure (exit 35); it does not change the download itself. `guide.html#settings` will not resolve until Task 4 adds that id — skip guide anchors in this task's link check and re-run it in Task 4.

Run a local link and anchor check from the repo root:
```bash
python - <<'PY'
from html.parser import HTMLParser
from pathlib import Path
from urllib.parse import urlparse

class P(HTMLParser):
    def __init__(self):
        super().__init__(); self.hrefs=[]; self.ids=set()
    def handle_starttag(self, tag, attrs):
        d=dict(attrs)
        if tag == 'a' and 'href' in d: self.hrefs.append(d['href'])
        if 'id' in d: self.ids.add(d['id'])

parsed={}
for page in Path('site').glob('*.html'):
    p=P(); p.feed(page.read_text(encoding='utf-8')); parsed[page.name]=p

for name, page in parsed.items():
    for href in page.hrefs:
        u=urlparse(href)
        if u.scheme: continue
        target_name=u.path or name
        target=parsed.get(target_name)
        if target is None:
            if not (Path('site')/target_name).exists():
                raise SystemExit(f'{name}: missing {href}')
            continue
        if u.fragment and u.fragment not in target.ids:
            raise SystemExit(f'{name}: missing anchor {href}')
print('links ok')
PY
```
Expected: `links ok`.

- [ ] **Step 7: Controller visual check**

At 1440px and 390px: preview at 390px shows the mobile hint and hides nav links; download panel and FAQ are readable.

- [ ] **Step 8: Commit**

```bash
git add site/index.html site/guide.html site/assets/site.css
git commit -m "$(cat <<'EOF'
feat(site): add download, privacy, FAQ, and footer

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 4: Guide page content

**Files:**
- Modify: `site/guide.html`
- Modify: `site/assets/site.css`
- Update: `site/assets/fonts/noto-serif-sc-display.woff2` (add the guide display strings)

**Interfaces:**
- Consumes header/footer, tokens, `.fx`, `.lyric-fx`.
- Produces classes: `.guide-hero`, `.guide-section`, `.guide-grid`, `.steps`, `.settings-group`, `.hotkey-table`, `.path-list`.
- Produces anchors `#quick-start`, `#settings`, `#hotkeys`, `#files`, `#updates`, `#build`, `#faq`, `#privacy` — this resolves `guide.html#settings` from the homepage.

- [ ] **Step 0: Regenerate the display subset**

Run the same Google Fonts `text=` script as Task 3, using the full Task 3 character list plus these guide display strings: `使用说明`, `快速开始`, `设置`, `全局热键`, `文件位置`, `检查更新`, `从源码构建`, `常见问题`, `隐私与免责`. Keep every previous string. Decode the resulting woff2 cmap (fontTools + brotli are in user site-packages) and confirm every display string on both pages is covered.

- [ ] **Step 1: Replace the placeholder `<main>`**

Keep the existing `.guide-hero` h1 `使用说明` (add `.lyric-fx`) and its lead. Add sections in this order, each `<section class="guide-section" id="…">`:
1. `#quick-start` — h2 `快速开始`; ordered 3 steps: 启动网易云音乐并播放 → 运行 `FloatingLyrics.exe`（托盘出现图标）→ 歌词出现，在托盘或设置里调整。
2. `#settings` — h2 `设置`; four `.settings-group` blocks: `外观`, `动效`, `布局`, `系统`. Each: one short paragraph + a compact `<ul>` of the main controls that actually exist in the app (consult `src/FloatingLyrics.Core/Config/AppConfig.cs` and the settings window markup for names; do not invent controls or document every slider).
3. `#hotkeys` — h2 `全局热键`; intro line `默认不启用，避免占用已有按键组合`; table with rows `显示 / 隐藏歌词`, `暂停 / 恢复歌词`, `打开设置`; note `需至少一个修饰键（Ctrl/Alt/Shift/Win）+ 一个按键；留空表示不启用；冲突时保留原热键`.
4. `#files` — h2 `文件位置`; `.path-list` with `%APPDATA%\FloatingLyrics\config.json`, `lyrics\`, `song-matches.json`, `logs\`.
5. `#updates` — h2 `检查更新`; paragraph: daily at most once, GitHub Releases API, system notification opens the Release page, no local data uploaded.
6. `#build` — h2 `从源码构建`; code block with `dotnet build FloatingLyrics.sln -c Release` and `dotnet test FloatingLyrics.sln -c Debug`; link `完整发布说明见 README →` → GitHub README.
7. `#faq` — h2 `常见问题`; the 6 homepage questions plus `启动失败、被杀软拦截或出现 SmartScreen 提示怎么办？` and `下载很慢或失败怎么办？` as native `<details>`. Add a ninth item `支持哪些 Windows 版本？` whose answer states the exact platform limit `Windows 10 19041+ / Windows 11，x64` and that 32-bit systems are not supported — this covers spec §7.2's 系统要求 topic.
8. `#privacy` — h2 `隐私与免责`; 5 privacy bullets + the exact non-official disclaimer.

Use `.lyric-fx` on the section h2s and `.fx` on section wrappers or heads (never both on one element). Keep body copy, FAQ answers, and tables on the body font.

- [ ] **Step 2: Add guide CSS**

Guide hero with the display h1 and lead; section max-width 900px for reading; `.settings-group` as transparent hairline-separated blocks (no heavy cards) in a 2-column term/description layout ≥820px; `.hotkey-table` full-width with hairline rules; `.path-list` monospace with `--surface-panel` background; code blocks `--surface-panel`, 12px radius, horizontal scroll. Mobile: table scrolls inside its container, no page overflow. Respect the existing reduced-motion block.

- [ ] **Step 3: Run checks**

```bash
grep -q 'id="quick-start"' site/guide.html
grep -q 'id="settings"' site/guide.html
grep -c 'class="settings-group"' site/guide.html   # 4
grep -c '<tr>' site/guide.html                     # 4 (header + 3 actions)
grep -q "dotnet build FloatingLyrics.sln -c Release" site/guide.html
grep -q "启动失败" site/guide.html
grep -c '<details' site/guide.html                 # 9
! grep -R "<script" site
head -c 4 site/assets/fonts/noto-serif-sc-display.woff2; echo   # wOF2
```
Then rerun the local link checker from Task 3 with no suppressions.
Expected: all pass; `links ok` including `guide.html#settings`.

- [ ] **Step 4: Commit**

```bash
git add site/guide.html site/assets/site.css
git commit -m "$(cat <<'EOF'
feat(site): add the Chinese usage guide

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 5: Accessibility, SEO, and font verification pass

**Files:**
- Modify: `site/index.html`, `site/guide.html`, `site/assets/site.css`
- Create: `site/robots.txt`
- Modify: `.gitignore` (add `site/.vercel/`)

**Interfaces:**
- Verifies the existing font stack: `noto-serif-sc-display.woff2` (Noto Serif SC 600, display only), `instrument-serif-latin-400.woff2`, `inter-latin-var.woff2`. Do not create a second Noto subset; body Chinese intentionally uses the system stack.
- Adds Open Graph tags and `robots.txt`; a canonical URL and `sitemap.xml` wait for the deployed domain (Task 6).

Ruling: the old Task 5's 400-weight full-CJK subset is dropped — body Chinese uses the system stack by design, and the only Noto face is the 600 display subset already generated in Tasks 7/9/4. — Why: a second subset adds weight and a second way to drift. — Cost if wrong: body headings would need a new subset, which the display face already covers.

- [ ] **Step 1: Audit the accessibility foundations**

Do not add duplicates; check and fix only what is missing:
- Both pages: `<a class="skip-link" href="#main">` first in `<body>`, `<main id="main">`, `lang="zh-CN"`, one `h1` per page, heading levels without skips.
- Nav has an accessible name; every external link has `target="_blank" rel="noopener"`; decorative elements (`.lyric-field`, `.aura`, `.grain`, setting mockup, feature/demo icons) are `aria-hidden="true"` and not focusable.
- `:focus-visible` is visible on links, buttons, `<summary>`, and any focusable control; no `outline: none` without a replacement.
- `<ol class="steps">` keeps real list semantics; its generated 01/02/03 markers may not be announced by every screen reader — accept this (the order is inherent in `<ol>`), do not add duplicate numbering text.
- Per-character spans in the hero, manifesto, fragments, and demo lines read as continuous text in modern screen readers; do not add `aria-label` (it would replace the text in the accessible name) and do not hide the spans.

- [ ] **Step 2: Add Open Graph metadata and robots.txt**

Add to both pages:
```html
<meta property="og:type" content="website">
<meta property="og:locale" content="zh_CN">
<meta property="og:title" content="FloatingLyrics — 让歌词浮在桌面上">
<meta property="og:description" content="网易云音乐正在播放的歌词，逐字弹出、3D 倾斜、随机落在桌面任意角落；全屏之上也清晰可见。">
```
Create `site/robots.txt`:
```text
User-agent: *
Allow: /
```
Add `site/.vercel/` to the root `.gitignore`.

- [ ] **Step 3: Verify the font wiring and coverage**

- Confirm `@font-face "Noto Serif SC"` is weight 600 with `font-display: swap`, `--font-display` starts with it, and both pages preload `assets/fonts/noto-serif-sc-display.woff2`.
- Decode the woff2 cmap (fontTools + brotli are in user site-packages) and compare it against every display string on both pages (hero, manifesto, fragments, feature titles, demo lines, section h2s, guide h1/h2s, download h2). If any glyph is missing, regenerate the subset with the full display-string set and verify again.
- Do not rename or remove the existing font files; if you regenerate, keep the same path.

- [ ] **Step 4: Run automated checks**

```bash
! grep -R "<script" site
! grep -R "fonts.googleapis\|fonts.gstatic" site
! grep -R "2\.3\.1" site
grep -q "prefers-reduced-motion" site/assets/site.css
grep -q 'class="skip-link"' site/index.html
grep -q 'class="skip-link"' site/guide.html
grep -q 'id="main"' site/index.html
grep -q 'id="main"' site/guide.html
grep -q "og:title" site/index.html
grep -q "og:title" site/guide.html
grep -q "noto-serif-sc-display.woff2" site/index.html
head -c 4 site/assets/fonts/noto-serif-sc-display.woff2; echo   # wOF2
```
Then rerun the full local link checker with no suppressions (`links ok`) and the duplicate-id check.

- [ ] **Step 5: Controller visual and accessibility verification**

- 1440/1024/390: `document.documentElement.scrollWidth <= window.innerWidth`; no horizontal page scroll.
- 390: nav links hidden; download button and mobile hint visible; tables/code scroll only inside their containers.
- Keyboard: Tab reaches the skip link, nav links, both download CTAs, the FAQ summaries on both pages, footer links; Enter/Space toggles a FAQ; focus ring is visible.
- Reduced motion: emulate or add a temporary override; all text visible, loops and scroll FX off.
- Font failure: temporarily rename `instrument-serif-latin-400.woff2`, `inter-latin-var.woff2`, and `noto-serif-sc-display.woff2`, reload, confirm every page stays readable, then restore the files.
- Confirm the new OG tags and `robots.txt` are served (preview 200).

- [ ] **Step 6: Commit**

```bash
git add site .gitignore
git commit -m "$(cat <<'EOF'
feat(site): polish accessibility, metadata, and font coverage

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 6: Vercel Git integration deployment (user-assisted)

**Files:** none (configuration happens in the Vercel dashboard).

**Interfaces:**
- Consumes the committed `site/` directory and `site/vercel.json`.
- Produces a production URL and automatic deploys on push to `master`.

- [ ] **Step 1: Ensure the branch is ready**

```bash
git status --short          # clean
git push origin master      # site files must be on GitHub for Vercel to import
```
Expected: push succeeds; Vercel can see the latest `site/`.

- [ ] **Step 2: User imports the repo in Vercel**

User actions (browser):
1. Vercel dashboard → Add New → Project.
2. Import `Yaopyr/FloatingLyrics` (authorize the Vercel GitHub App if asked).
3. Root Directory: `site`.
4. Framework Preset: `Other`.
5. Build Command, Output Directory, Install Command: leave empty.
6. Production Branch: `master`.
7. Deploy.

- [ ] **Step 3: Capture and verify the production URL**

```bash
curl -s -o /dev/null -w "%{http_code}\n" https://<domain>/
curl -s -o /dev/null -w "%{http_code}\n" https://<domain>/guide
curl -sIL -o /dev/null -w "%{http_code} %{url_effective}\n" \
  https://github.com/Yaopyr/FloatingLyrics/releases/latest/download/FloatingLyrics.exe
```
Expected: `200`, `200`, and a final `200` on the release asset.

- [ ] **Step 4: Confirm auto-deploy**

Confirm in the Vercel dashboard that the project's Production Branch is `master` and the initial deployment is a Production Deployment. No extra commit is needed; the next push to `master` will deploy automatically. Note the deployment URL and project link in the task report.

---

### Task 7: Full-page lyric canvas hero and scroll FX foundation (Revision 2)

**Files:**
- Modify: `site/index.html`
- Modify: `site/assets/site.css`
- Create: `site/assets/fonts/noto-serif-sc-display.woff2`

**Interfaces:**
- Removes the old `.desktop-scene` / `.scene-wallpaper` / `.lyric-layer` demo frame from markup and CSS.
- Produces `.lyric-field` (fixed full-viewport layer), `.lyric-fragment`, `.lyric-fx`, `.fx`, `.fx-rise`, `.fx-tilt`, `.fx-zoom`, `.fx-glitch`, `.manifesto`, `.hero-char`.
- Produces `@font-face "Noto Serif SC"` weight 600 and updates `--font-display`; Instrument Serif remains for Latin wordmark/accent.
- Produces `#manifesto` with three full-width lyric lines that demonstrate scroll entrance/exit.
- Consumes the Task 1 tokens, header, and hero copy; keeps the header/nav and all six placeholder section IDs.

- [ ] **Step 1: Generate the Noto Serif SC 600 display subset**

Run from the repo root (after reading the final visible Chinese strings from the new hero/manifesto copy):
```bash
python - <<'PY'
import re, urllib.parse, urllib.request
from pathlib import Path

text = Path('site/index.html').read_text(encoding='utf-8') + '每一句都随机落在桌面上逐字弹出，3D 倾斜，永不越界全屏之上，也清晰可见逐字弹出3D 透视随机落点全屏置顶随机字号任务栏小组件每一句都浮起来夜色落在屏幕上永不越界故障切片漂浮发光'
chars = sorted({c for c in text if '一' <= c <= '鿿'})
url = 'https://fonts.googleapis.com/css2?family=Noto+Serif+SC:wght@600&text=' + urllib.parse.quote(''.join(chars))
UA = {'User-Agent': 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120 Safari/537.36'}
css = urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=30).read().decode()
m = re.search(r'url\((https://[^)]+)\)', css)
if not m: raise SystemExit('woff2 url not found')
data = urllib.request.urlopen(m.group(1), timeout=30).read()
Path('site/assets/fonts/noto-serif-sc-display.woff2').write_bytes(data)
print('bytes', len(data), 'sig', data[:4])
PY
```
Expected: `sig b'wOF2'`; size under 800KB. If the network fails, keep the system serif fallback and record it in the report.

- [ ] **Step 2: Wire the display font**

Add `@font-face` for `"Noto Serif SC"` weight 600 (`font-display: swap`) and preload it on both pages. Set `--font-display: "Noto Serif SC", "Songti SC", "STSong", "SimSun", serif;` and keep `--font-latin: "Instrument Serif", serif;` for the `.brand` and Latin accents. Display headings use weight 600; body stays on `--font-body`.

- [ ] **Step 3: Replace the boxed hero with a full-bleed lyric poster**

Remove the `.desktop-scene` markup and its CSS. Inside `.hero`:
- Keep the exact eyebrow, h1 copy, lead, CTAs, and meta.
- Split the h1 into `.hero-char` spans with incrementing `--i`; give each a deterministic 3D transform (`rotateY`, `rotateZ`, `translateY`, `scale`) and glow, but keep the sentence readable.
- Hero is full-bleed (`min-height: calc(100svh - 80px)`), no card, no frame; a full-width aura and grain sit behind it.
- The global lyric field (Step 4) provides the surrounding visual; the hero copy stays legible.
- Add a small scroll cue at the bottom of the hero (`向下滚动`), decorative.

- [ ] **Step 4: Add the global fixed lyric field**

Insert as the first child of `<body>`, before the skip link/header:
```html
<div class="lyric-field" aria-hidden="true">
  <span class="lyric-fragment" style="--x:8%;  --y:14%; --r:-9deg; --s:1.1;  --o:.34; --b:0">逐字弹出</span>
  ...
</div>
```
Use at least 12 fragments with original product phrases: `逐字弹出`, `3D 透视`, `随机落点`, `全屏置顶`, `随机字号`, `任务栏小组件`, `每一句都浮起来`, `夜色落在屏幕上`, `永不越界`, `故障切片`, `漂浮`, `发光`. Vary `--x`, `--y`, `--r`, `--s`, `--o`, `--b`; alternate colors (ivory, `--ink-soft`, `--accent-pink`, `--aura-orange`) and font families.

CSS: `.lyric-field { position: fixed; inset: 0; z-index: 0; pointer-events: none; overflow: hidden; }`; `.lyric-fragment { position: absolute; font-family: var(--font-display); white-space: nowrap; text-shadow: 0 0 24px currentColor; animation: lyric-drift 18-30s ease-in-out infinite alternate; }`; content sections `position: relative; z-index: 1`; header `z-index: 2`. Under 820px hide at least half the fragments and lower opacity. Reduced motion stops the drift.

- [ ] **Step 5: Add the scrolling manifesto band**

Insert `<section id="manifesto" class="section manifesto" aria-label="歌词画布">` after the hero with three full-width lines:
- `每一句都随机落在桌面上`
- `逐字弹出，3D 倾斜，永不越界`
- `全屏之上，也清晰可见`

Each line is a `<p class="manifesto-line fx fx-rise">` (use a different `.fx-*` per line), with `--fx-*` values for rotation/offset/blur. This band is the visible proof of the scroll effects.

- [ ] **Step 6: Add scroll-driven entrance/exit CSS**

Add a `@supports (animation-timeline: view())` block:
```css
@supports (animation-timeline: view()) {
  .fx {
    animation: fx-in-out linear both;
    animation-timeline: view();
    animation-range: entry 0% exit 100%;
  }
  @keyframes fx-in-out {
    0%   { opacity: 0; transform: translate3d(var(--fx-x, 0), var(--fx-y, 24px), 0) rotate(var(--fx-r, 0deg)) scale(var(--fx-s, .94)); filter: blur(var(--fx-b, 6px)); }
    20%, 80% { opacity: 1; transform: none; filter: none; }
    100% { opacity: 0; transform: translate3d(var(--fx-x2, 0), var(--fx-y2, -24px), 0) rotate(var(--fx-r2, 0deg)) scale(var(--fx-s2, 1.04)); filter: blur(var(--fx-b2, 6px)); }
  }
}
```
Add `.fx-rise`, `.fx-tilt`, `.fx-zoom`, `.fx-glitch` variants that set the `--fx-*` values; `.fx-glitch` may add a short RGB-split `text-shadow` at 22–28% and 72–78%. Without support, the content remains static and visible. The existing `prefers-reduced-motion` block must disable these animations and keep the final state visible.

- [ ] **Step 7: Apply lyric styling to display text**

Add `.lyric-fx` (3D tilt, glow, no frame) and apply it to the hero h1 and manifesto lines. Do not apply it to body copy, nav links, or CTAs. Remove now-unused scene CSS: `.desktop-scene`, `.scene-wallpaper`, `.lyric-layer`, `.lyric-line`, old scene keyframes.

- [ ] **Step 8: Run checks**

```bash
! grep -R "desktop-scene" site
grep -q 'class="lyric-field"' site/index.html
grep -c 'class="lyric-fragment"' site/index.html   # >= 12
grep -q 'id="manifesto"' site/index.html
grep -q 'animation-timeline: view()' site/assets/site.css
grep -q '@supports (animation-timeline: view())' site/assets/site.css
grep -q 'prefers-reduced-motion' site/assets/site.css
! grep -R '<script' site
! grep -R 'fonts.googleapis\|fonts.gstatic' site
head -c 4 site/assets/fonts/noto-serif-sc-display.woff2; echo
curl -s -o /dev/null -w "%{http_code}\n" http://127.0.0.1:4173/
```
Expected: all pass; font prints `wOF2`; page returns 200.

- [ ] **Step 9: Controller visual and scroll check (main session)**

At 1440/1024/390: no horizontal overflow; no framed demo; lyric fragments visible behind the hero; hero copy readable; scrolling into `#manifesto` shows entrance and exit movement. Check `prefers-reduced-motion` via a temporary override and confirm static final state. Show the user a screenshot for direction approval before Task 8.

- [ ] **Step 10: Commit**

```bash
git add site
git commit -m "$(cat <<'EOF'
feat(site): turn the page into a full-bleed lyric canvas

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

### Task 8: Per-character lyric motion and software-style scroll in/out (Revision 3)

**Files:**
- Modify: `site/index.html`
- Modify: `site/assets/site.css`

**Interfaces:**
- Consumes `.lyric-field`, `.lyric-fragment`, `.hero-char`, `#manifesto`, `.manifesto-line`, `.lyric-fx`, `--i` convention.
- Produces `.seq`, `.seq-char`, `.char`, `.seq-pop`, `.seq-tilt`, `.seq-glitch`, keyframes `seq-pop`, `seq-tilt`, `seq-glitch`, `char-wobble`, `char-glitch`.
- Produces per-character idle wobble on hero, manifesto, and fragment text.
- Produces occasional glitch on roughly one in eight characters via deterministic selectors.

- [ ] **Step 1: Split display text into character units**

Manifesto: each `<p class="manifesto-line seq seq-pop|seq-tilt|seq-glitch">` contains one `<span class="seq-char" style="--i:N"><span class="char">X</span></span>` per unit, in reading order, `--i` starting at 0 per line. Chinese characters are single units; a Latin run such as `3D` is one unit; a literal space in the copy stays a plain text node between spans (do not add indentation or newlines inside a line, and do not put whitespace between consecutive Chinese units). Remove the `.fx` classes from the three manifesto lines; keep the lines' text identical to `每一句都随机落在桌面上`, `逐字弹出，3D 倾斜，永不越界`, `全屏之上，也清晰可见`.
Hero: inside each existing `.hero-char`, wrap the text in `<span class="char">X</span>`; keep its `--i`.
Fragments: inside each `.lyric-fragment`, wrap each unit in `<span class="char" style="--i:N">X</span>` with `--i` from 0; keep the fragment's phrase and options unchanged.

- [ ] **Step 2: Idle per-character wobble**

```css
.char {
  display: inline-block;
  animation: char-wobble 6.5s ease-in-out infinite alternate;
  animation-delay: calc(var(--i, 0) * -0.37s);
}

.seq-char:nth-child(3n) .char { animation-duration: 8.2s; }
.seq-char:nth-child(4n + 2) .char { animation-duration: 7.4s; }

@keyframes char-wobble {
  0%   { translate: 0 0;                rotate: -0.8deg; }
  50%  { translate: 0.04em -0.06em;     rotate: 0.7deg; }
  100% { translate: -0.03em 0.02em;     rotate: 0.2deg; }
}
```
Use the individual `translate`/`rotate` properties so the parent `.hero-char` transform and `.lyric-fragment` drift keep composing.

- [ ] **Step 3: Occasional glitch**

```css
/* --i restarts per fragment/line, so repeated indexes would glitch in lockstep.
   --gp gives each container a different phase (consumed only by char-glitch). */
.lyric-fragment:nth-child(3n + 1) .char { --gp: -2.9s; }
.lyric-fragment:nth-child(3n + 2) .char { --gp: -5.3s; }
.lyric-fragment:nth-child(3n)     .char { --gp: -8.4s; }
.manifesto-line:nth-child(2) .char { --gp: -4.1s; }
.manifesto-line:nth-child(3) .char { --gp: -7.7s; }
.hero-char:nth-child(4n + 1) .char { --gp: -1.4s; }
.hero-char:nth-child(4n + 3) .char { --gp: -6.2s; }

.seq-char:nth-child(9n + 4) .char,
.lyric-fragment:nth-child(4n + 1) .char:nth-child(3n + 2),
.hero-char:nth-child(7n + 2) .char {
  animation-name: char-wobble, char-glitch;
  animation-duration: 7.6s, 11.3s;
  animation-delay: calc(var(--i, 0) * -0.37s), calc(var(--i, 0) * -1.9s + var(--gp, 0s));
  animation-iteration-count: infinite, infinite;
  animation-direction: alternate, normal;
  animation-timing-function: ease-in-out, steps(1, end);
}

@keyframes char-glitch {
  0%, 90.4%, 93.6%, 100% { transform: none; clip-path: none; filter: none; }
  91%  { transform: translateX(-0.06em) skewX(3deg); clip-path: inset(12% 0 38% 0);
         filter: drop-shadow(-0.05em 0 var(--accent-pink)) drop-shadow(0.05em 0 var(--accent-green)); }
  92%  { transform: translateX(0.05em) skewX(-2.5deg); clip-path: inset(46% 0 8% 0);
         filter: drop-shadow(0.06em 0 var(--accent-green)) drop-shadow(-0.06em 0 var(--accent-pink)); }
  93%  { transform: none; clip-path: inset(22% 0 22% 0); filter: none; }
}
```
After any change to the glitch selectors or `--gp` values, re-run the concurrency phase check and keep max simultaneous glitchers ≤ 2. Glitch must not touch `translate`, `rotate`, or `text-shadow`: the wobble owns `translate`/`rotate` on the same element, and its animation would override the glitch's rest frames; `text-shadow: none` would kill the inherited glow. Use `transform`, `clip-path`, and `filter` only, so the glitch composes with the wobble.

- [ ] **Step 4: Scroll-driven per-character entrance and exit**

```css
@supports (animation-timeline: view()) {
  .seq-char {
    animation: seq-pop linear both;
    animation-timeline: view();
    animation-range: entry calc(var(--i, 0) * 2.4%) exit calc(var(--i, 0) * 1.2%);
  }
  .seq-tilt .seq-char { animation-name: seq-tilt; }
  .seq-glitch .seq-char { animation-name: seq-glitch; }
}
```
Give `seq-pop` (opacity/blur/scale/translate), `seq-tilt` (`perspective` + `rotateY`), and `seq-glitch` (slice `clip-path` + RGB split) their own keyframes; each holds 1/0-visible between roughly 14% and 84% of its range. The per-character `--i` offsets are the stagger: earlier characters enter and leave first, later ones trail. Verify in Chromium DevTools that `getComputedStyle(el).animationRange` resolves to the expected entry/exit values, not `auto`.
Without `@supports`, the base markup stays statically visible. The existing `prefers-reduced-motion` block already disables every animation and leaves the final state.

- [ ] **Step 5: Run checks**

```bash
! grep -R '<script' site
! grep -R 'fonts.googleapis\|fonts.gstatic' site
grep -c 'seq-char' site/index.html          # >= 30
grep -c 'class="char"' site/index.html      # >= 90
grep -q 'char-wobble' site/assets/site.css
grep -q 'char-glitch' site/assets/site.css
grep -q 'seq-tilt' site/assets/site.css
grep -q 'animation-range: entry' site/assets/site.css
python - <<'PY'
import re, pathlib
html = pathlib.Path('site/index.html').read_text(encoding='utf-8')
for s in ('每一句都随机落在桌面上', '逐字弹出，3D 倾斜，永不越界', '全屏之上，也清晰可见'):
    flat = re.sub(r'<[^>]+>', '', html)
    assert s in flat, s
print('copy ok')
PY
curl -s -o /dev/null -w "%{http_code}\n" http://127.0.0.1:4173/
```
Expected: all pass.

- [ ] **Step 6: Controller visual and scroll check (main session)**

At 1440/1024/390: no horizontal overflow; manifesto text still reads as three sentences; scrolling slowly through `#manifesto` shows per-character staggered entrance and exit (not a whole-line fade); characters idle-wobble while visible; a glitch flicker appears occasionally but never on many characters at once. Confirm `prefers-reduced-motion` keeps everything static and visible. Show the user a short screen recording or two scroll-position screenshots.

- [ ] **Step 7: Commit**

```bash
git add site
git commit -m "$(cat <<'EOF'
feat(site): animate lyrics character by character

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

### Task 9: Homepage content — features, motion demos, settings mockup (Revision 2/3 language)

**Files:**
- Modify: `site/index.html`
- Modify: `site/assets/site.css`
- Update: `site/assets/fonts/noto-serif-sc-display.woff2` (regenerate with the new display copy)

**Interfaces:**
- Consumes `.section`, `.container`, `.eyebrow`, `.lead`, `.fx`, `.lyric-fx`, the color/space tokens, and the existing `@supports`/reduced-motion blocks.
- Produces `.feature-grid`, `.feature-card`, `.feature-icon`, `.feature-title`, `.feature-text`, `.lyric-fx-sm`, `.demo-strip`, `.demo-row`, `.demo-meta`, `.demo-label`, `.demo-line`, `.demo-char`, `.settings-split`, `.settings-copy`, `.settings-mock`, `.mock-titlebar`, `.mock-sidebar`, `.mock-panel`, `.mock-row`, `.mock-toggle`, `.mock-segmented`, `.mock-slider`.
- Fills the empty `#features`, `#demo`, `#settings` sections; keeps their ids and the nav anchors working.

Ruling: §15.4 supersedes §7.1's heavy cards and framed media boxes. Feature cells are transparent with hairline separators; the three motion demos are frameless full-bleed rows; only the settings mockup keeps a single hairline panel because it depicts the real settings window. Card titles use the display font with a subtle tilt per §15.2. — Why: the user rejected anything that reads as a framed demo. — Cost if wrong: these three sections need a visual rework.

- [ ] **Step 1: Regenerate the display font subset**

The new headings, card titles, and demo lines add display glyphs (including the fullwidth comma `，`, the middle dot `·`, and `3D`). Run from the repo root:

```bash
python - <<'PY'
import urllib.parse, urllib.request
from pathlib import Path

text = ''.join([
    '让歌词浮在桌面上',
    '每一句都随机落在桌面上', '逐字弹出，3D 倾斜，永不越界', '全屏之上，也清晰可见',
    '逐字弹出', '3D 透视', '随机落点', '全屏置顶', '随机字号', '任务栏小组件',
    '每一句都浮起来', '夜色落在屏幕上', '永不越界', '故障切片', '漂浮', '发光',
    '桌面上的每一句，都可以不一样', '随机字号与换行', '可组合动效', '多显示器与全屏',
    '即时设置', '不止一句歌词', '逐字 · 3D · 随机落点', '把每一句歌词调成你的样子',
])
chars = ''.join(sorted(set(text)))
url = 'https://fonts.googleapis.com/css2?family=Noto+Serif+SC:wght@600&text=' + urllib.parse.quote(chars)
UA = {'User-Agent': 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120 Safari/537.36'}
css = urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=30).read().decode()
import re
m = re.search(r'url\((https://[^)]+)\)', css)
if not m:
    raise SystemExit('woff2 url not found')
data = urllib.request.urlopen(m.group(1), timeout=30).read()
Path('site/assets/fonts/noto-serif-sc-display.woff2').write_bytes(data)
print('bytes', len(data), 'sig', data[:4])
PY
```
Expected: `sig b'wOF2'`; size under 800KB. If the network fails, keep the existing subset and record it in the report; Task 5 will retry.

- [ ] **Step 2: Feature grid**

Inside `#features`, add a `.section-head` with h2 `桌面上的每一句，都可以不一样` and a one-line lead. Add `.feature-grid` with 8 `.feature-card` cells. Each has an inline SVG icon (24px, 1.5 stroke, `currentColor`, `aria-hidden="true"`), an h3 `.feature-title`, and the exact text from spec §8.2:

1. `逐字弹出` — 中文按字、英文按词切分；有逐字歌词时按逐字时间，没有时按句时长均匀铺开。
2. `随机落点` — 每句独立随机出现在当前显示器工作区，自动避让已显示的歌词，永不越界。
3. `3D 透视` — 每句随机产生轻微三维倾斜与近大远小，并有随机透视中心。
4. `随机字号与换行` — 支持整句或逐字随机字号；长句最多两行，保持字号并随机错开。
5. `可组合动效` — 入场、退场、故障效果多选，每次随机；显示期故障抽动与常驻质感可单独开关。
6. `任务栏小组件` — 封面、上一曲/播放/下一曲、只读进度；不抢焦点、不进 Alt+Tab。
7. `多显示器与全屏` — 按显示器工作区和 DPI 放置；无边框/窗口化全屏之上保持置顶。
8. `即时设置` — Fluent 风格设置窗，修改即时保存并实时预览；关闭后内存回落。

- [ ] **Step 3: Motion demos**

Inside `#demo`, add a `.section-head` with h2 `不止一句歌词` and one-line lead `入场、退场、故障，每一次都不一样。` Then three `.demo-row` elements separated by hairlines, no frames:
1. `.demo-meta` label `逐字弹出` + line `中文按字、英文按词，逐个亮起。` and `.demo-line` text `夜色落在屏幕上`, split into `.demo-char` spans with `--i`; characters pop in sequentially, hold, reset; loop 9s.
2. label `3D 透视` + line `轻微倾斜，近大远小。`; `.demo-line` text `每一句都浮起来` with a slow `perspective` tilt loop, 12s alternate.
3. label `故障退场` + line `切片、RGB 分离，然后消失。`; `.demo-line` text `逐字 · 3D · 随机落点`; loop 10s: visible → glitch slices → fade out → rest → reappear.
Base styles leave every demo line visible; the existing reduced-motion block stops the loops.

- [ ] **Step 4: Settings mockup**

Inside `#settings`, add `.settings-split`:
- `.settings-copy`: h2 `把每一句歌词调成你的样子`, paragraph `外观、动效、布局、系统四组设置，修改即时保存并实时预览。字体、字号、随机方式、3D 透视、故障特效都可以单独调。`, ghost link `查看设置说明 →` → `guide.html#settings`.
- `.settings-mock` marked `aria-hidden="true"`: a hairline panel with title bar `FloatingLyrics 设置`; sidebar items `外观` (active ivory pill), `动效`, `布局`, `系统`; rows `字体 Microsoft YaHei`, `字号 56 px` with slider, `大小随机方式` segmented `关闭 / 整句随机 / 逐字随机` (逐字随机 active), `3D 透视` toggle on, `故障特效` toggle on, `同步偏移 0 ms`.

- [ ] **Step 5: CSS for the three sections**

- `.section-head` h2 uses `.lyric-fx`; `.feature-title` uses `--font-display` 20px 600 and `.lyric-fx-sm` (a subtler version of the 3D tilt, no glow bloom).
- `.feature-grid`: 4 columns at ≥1240px, 2 at 820–1239px, 1 below 820px; cells transparent, `border-top: 1px solid var(--hairline-soft)`, padding `28px 0`; no background, radius, shadow, or hover lift.
- `.demo-row`: two columns (meta 280px + line 1fr) ≥1024px, stacked below; hairline between rows; `.demo-line` uses the display font `clamp(40px, 6vw, 88px)`, `.lyric-fx` glow, and no frame.
- `.settings-split`: 2 columns ≥1024px, stacked below; mock uses `--surface-panel`, 24px radius, 1px hairline, Fluent spacing; mock text is decorative only.
- Scroll effects: `.section-head` and every `.feature-card` and `.demo-row` get `.fx` with varied `--fx-*` values; do not put `.fx` on an element that also has `.lyric-fx` (the `.fx.lyric-fx` fallback exists but this task keeps them on separate wrappers).
- All loops respect the existing reduced-motion block; do not add a second reduce block.

- [ ] **Step 6: Run checks**

```bash
grep -o 'class="feature-card"' site/index.html | wc -l      # 8
grep -o 'class="demo-row"' site/index.html | wc -l          # 3
grep -o 'class="mock-row"' site/index.html | wc -l          # >= 5
grep -q '桌面上的每一句' site/index.html
grep -q '不止一句歌词' site/index.html
grep -q '把每一句歌词调成你的样子' site/index.html
! grep -R '<script' site
! grep -R 'fonts.googleapis\|fonts.gstatic' site
head -c 4 site/assets/fonts/noto-serif-sc-display.woff2; echo   # wOF2
curl -s -o /dev/null -w "%{http_code}\n" http://127.0.0.1:4173/ # 200
```

- [ ] **Step 7: Controller visual check**

At 1440/1024/390: feature grid 4/2/1 columns, no horizontal overflow, demo rows animate with long static holds, settings mock legible, section headings render in Noto Serif SC 600 (not SimSun), reduced motion leaves all three sections static and readable. Show the user screenshots (non-blocking; the visual direction is already approved).

- [ ] **Step 8: Commit**

```bash
git add site
git commit -m "$(cat <<'EOF'
feat(site): fill the homepage sections in the lyric-canvas language

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

- [ ] **Step 5: Post-deploy metadata**

Once the domain is known, edit both pages: add `<link rel="canonical">` and `og:url`; give guide.html its own `<meta name="description">` and `og:description` (currently identical to the homepage); create `site/sitemap.xml` listing `/` and `/guide`; commit, push to `master`, then re-verify `/`, `/guide`, and a HEAD on the download URL.

## Execution Handoff

The user's global instructions prefer Subagent-Driven Development. Dispatch one implementer per task with only that task's brief and the spec path; gate each task with a fresh reviewer before moving on. Task 10 (Revision 4) runs after Task 9's review; Task 6 is user-assisted and must be run by the controller after Task 10 is accepted, and it now carries the post-deploy metadata step.

### Task 10: Scroll as scene change — pinned scenes and in-place lyric transitions (Revision 4)

**Files:**
- Modify: `site/index.html` (scene wrappers, `--n` on manifesto lines)
- Modify: `site/assets/site.css`

**Interfaces:**
- Consumes the existing `.hero`, `#manifesto`, `#demo`, `.hero-char`, `.seq-char`, `.char`, `.fx`, `fx-*` classes and the per-char `--i` inline values.
- Produces `.scene-track` / `.scene` structure replicated by nothing else; the guide page is untouched.

**Step 0: Final-review fix — feature titles become sans 500**

`.feature-title` currently uses `var(--font-display)` at 600, which violates spec §9.2 (“卡片标题一律无衬线 500”). Change its rules (keeping the per-card tilt selectors) to:

```css
.feature-title {
  margin-top: 18px;
  font-family: var(--font-body);
  font-size: 20px;
  font-weight: 500;
  line-height: 1.2;
}
```

- [ ] **Step 1: Wrap the scenes in index.html**

Wrap each of the three scenes without changing their inner markup:

```html
<div class="scene-track">
  <section class="hero scene" …>…</section>
</div>
```

The manifesto and demo `<section>` elements gain `scene`; wrap the demo section only in markup (its pinning is gated by CSS). On each `.manifesto-line`, add inline `--n` equal to its character span count (11, 13, 10).

- [ ] **Step 2: Remove every vertical translate**

In `site/assets/site.css`:
- `fx-in-out` 0% / 100% frames: drop the Y argument — `translate3d(var(--fx-x, 0), 0, 0)`; delete all `--fx-y` / `--fx-y2` declarations from `.fx-rise/.fx-tilt/.fx-zoom/.fx-glitch` and the inline `--fx-y` values on `.download-panel` in index.html.
- `seq-pop`: remove both `translate` lines (keep opacity/scale/blur).
- `hero-char-in`: remove `translate: 0 0.22em`.
- `demo-pop`: remove all `translate3d` Y offsets (keep scale/blur).
- `lyric-drift`: remove vertical drift; float via rotate/scale only.
- Keep `.char` wobble and `char-glitch` untouched.

- [ ] **Step 3: Scene structure and track timeline**

```css
@media (prefers-reduced-motion: no-preference) {
  @supports (animation-timeline: view()) {
    .scene-track { position: relative; height: 220svh; view-timeline-name: --track; }
    .scene { position: sticky; top: 0; height: 100svh; overflow: clip; }
    /* demo pins only when its three rows fit one screen */
    #demo.scene { position: static; height: auto; }
    @media (min-width: 1240px) and (min-height: 860px) {
      #demo.scene { position: sticky; top: 0; height: 100svh; }
    }
  }
}
```

Inside the same `@supports` block:
- `.scene .fx { animation-timeline: --track; animation-range: contain 0% contain 100%; }` (entries in the first 20%, exits in the last 20% of the pin, per `fx-in-out`'s existing percentages).
- Hero decorations fade before unpin: `.hero-decor, .scroll-cue { animation: scene-decor-out linear both; animation-timeline: --track; animation-range: contain 82% contain 98%; }` with `@keyframes scene-decor-out { to { opacity: 0; } }`.

- [ ] **Step 4: Per-character in-place transitions**

Replace the existing `.seq-char` scroll block (`@supports` section around the `seq-pop` / `seq-tilt` / `seq-glitch` range assignment) with track-driven entrance and exit. Keep the three keyframe bodies (minus any translate) per §16.3 flavor:

```css
.scene .seq-char {
  animation: scene-in linear both, scene-out linear forwards;
  animation-timeline: --track, --track;
  animation-range:
    contain calc(var(--i) * 1.2%) contain calc(var(--i) * 1.2% + 14%),
    contain calc(min(74% + (var(--n) - 1 - var(--i)) * 1.2%, 86%)) contain calc(min(74% + (var(--n) - 1 - var(--i)) * 1.2% + 14%, 100%));
}
```

The `min()` clamp keeps every exit inside the pinned `contain` phase (a 13-character line would otherwise reach 102.4%). `scene-out` uses `forwards` rather than `both`: a `both` fill would pre-apply the exit's final state (actually its first frame at `forwards`? no) — verified empirically that `both, both` lets the second animation's backwards fill override the entrance; `forwards` on the exit and `both` on the entrance is the combination that works.

- [ ] **Step 5: Verify**

```bash
curl -s -o /dev/null -w "%{http_code}\n" http://127.0.0.1:4173/
grep -c '<script' site/index.html      # 0
grep -R 'fonts.googleapis\|fonts.gstatic' site   # no output
```

Browser at 1440, 1024, 390: while pinned, text is stationary (measure a `.seq-char` bounding box across scroll steps inside one scene — x/y unchanged); between scenes the viewport shows no moving text; entries/exits are per-character and staggered; anchors `#features`, `#demo`, `#settings`, `#download`, `#faq` land correctly; no horizontal overflow (`scrollWidth <= innerWidth`); reduced-motion emulation shows the page unpinned with all content readable; a viewport below 1240 or shorter than 860 shows the demo unpinned.

- [ ] **Step 6: Commit**

```bash
git add site
git commit -m "$(cat <<'EOF'
feat(site): make scrolling change scenes instead of moving content

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

