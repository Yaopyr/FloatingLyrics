# FloatingLyrics 官网实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 从零构建 FloatingLyrics 中文单页官网，交付单文件 `dist/index.html`，包含实时歌词舞台、可调演示台、任务栏小组件模拟、原理 / 性能 / 下载 / 隐私 / FAQ / 更新日志。

**Architecture:** 多文件源码（`src/`）+ 构建脚本按 include 标记内联成单文件（`dist/index.html`）。每个 JS 文件是 IIFE，只挂载到 `globalThis.FL` 命名空间，因此纯逻辑可在 Node 里单测。歌词演示拆成三层：纯逻辑引擎（切分 / 定时 / 布局 / 姿态 / 落点 / 逐帧采样）、DOM 舞台渲染、控制面板绑定。

**Tech Stack:** 原生 HTML / CSS / JavaScript（无框架、无构建依赖）；Node 22 `node:test`；Python 3.12 构建与静态检查；Playwright + Chromium 端到端检查。

**Spec:** `docs/superpowers/specs/2026-12-15-official-site-design.md`

## Global Constraints

以下约束对每个任务生效，逐字执行：

- 面向用户的文案为简体中文；代码注释、标识符与日志用英文。
- 交付物是单文件 `dist/index.html`：CSS 与 JS 全部内联。不引入任何 JS / CSS 框架或 npm 依赖。
- 不使用 base64 内嵌图片，不使用 `data:` URI 图片。`<img src>` 只允许使用 `{{icon256}}` / `{{icon64}}` 占位符（由构建替换为 `src/brand.json` 中的 URL）。
- 外部资源只允许三类：字体镜像 `https://miaoda.feishu.cn/fonts/css2?...`、图标 URL（`media.doubao.com`）、指向 `github.com` 的普通链接。
- 顶部导航吸顶用 `position: sticky`；整个页面禁止 `position: fixed`。
- `flex` / `grid` 容器中的文字必须用 `<span>` 包裹。
- 产品事实只能来自本计划各任务给出的文案，逐字使用数字、版本号、链接与组件名称；不得新增、不得改写。
- 禁止打开或参考仓库 `site/` 目录与既有官网设计文档（`docs/superpowers/specs/2026-12-06-floatinglyrics-website-design.md`、`docs/superpowers/plans/2026-12-06-floatinglyrics-website.md`）；禁止联网检索 FloatingLyrics 官网。
- 演示歌词只能用本计划给出的原创示例歌词，不得使用任何真实歌曲歌词。
- 演示台默认配置与产品默认一致（差异仅限本计划列出的三项演示缩放）；首屏舞台使用明确标注的展示预设。
- 无障碍：语义化标签；所有交互控件键盘可达并有可见焦点；所有 `<img>` 有非空 `alt`；正文对比度不低于 4.5:1；`prefers-reduced-motion: reduce` 下舞台显示静态歌词。
- 舞台动画帧率封顶 60 FPS，离屏暂停，不在主线程做逐像素合成。
- 每次提交前 `npm run check` 与 `npm test` 必须通过且输出干净；`npm run e2e` 在涉及 DOM 的任务中必须通过。
- 提交信息前缀：`feat(site):` / `test(site):` / `fix(site):` / `docs(site):`。每个任务至少一个提交。
- 不修改 `assets/` 下的图标文件。

## Review Focus

| # | 输入或条件 | 合理的人期望的行为 | 由哪个任务的测试钉住 |
| --- | --- | --- | --- |
| 1 | 窄屏 390×844 与超宽屏 2560×1440 | 页面不出现横向滚动，首屏文字与舞台完整可见 | Task 6 e2e |
| 2 | 系统开启「减少动态效果」 | 舞台显示静态排布的歌词，不播放动画，页面不空白 | Task 3 e2e、Task 6 e2e |
| 3 | 字体镜像不可达 | 页面用系统字体回退栈正常显示，布局不塌，无控制台报错 | Task 6 e2e |
| 4 | 长时间播放（多轮循环） | 离场歌词的 DOM 节点被移除，舞台内行数不超过「同屏句数 + 1」 | Task 3 e2e |
| 5 | 快速连点、拖动控件 | 舞台不崩溃、不出现重复行；控件状态与舞台配置一致 | Task 4 e2e |

---

### Task 1: 脚手架、构建管线与页面外壳

**Files:**
- Create: `package.json`
- Create: `.gitignore`（内容两行：`dist/` 与 `tests/artifacts/`）
- Create: `tools/build.py`
- Create: `tools/check.py`
- Create: `src/index.template.html`
- Create: `src/brand.json`
- Create: `src/styles/tokens.css`
- Create: `src/styles/base.css`
- Create: `src/styles/nav.css`
- Create: `src/sections/nav.html`
- Create: `src/sections/footer.html`
- Create: `src/js/ui.js`
- Create: `tests/build.test.mjs`
- Create: `README.md`

**Interfaces:**
- Consumes: 无（第一个任务）。
- Produces:
  - `npm run build` → `python3 tools/build.py` → 写出 `dist/index.html`。
  - `npm run check` → 构建后运行 `python3 tools/check.py dist/index.html`。
  - `npm test` → `node --test tests/*.test.mjs`。
  - `npm run e2e` → `python3 tests/e2e.py`（该文件由 Task 3 创建；Task 1 只在 `package.json` 中声明脚本）。
  - 构建契约：`src/index.template.html` 中每个 include 标记独占一行，HTML 用 `<!-- @include-file:相对路径 -->`，CSS / JS 用 `/* @include-file:相对路径 -->`；路径相对 `src/`。`tools/build.py` 按出现顺序把该行整行替换为目标文件原文。
  - 占位符契约：源码中写 `{{key}}`，构建时用 `src/brand.json` 的同名键替换；构建后产物中不得残留 `{{`。
  - `tools/build.py` CLI：`python3 tools/build.py [--root DIR] [--out FILE]`，默认 root 为仓库根目录，out 为 `dist/index.html`。以下情况必须以非零退出码失败并打印原因：include 目标缺失、产物残留 include 标记、产物残留 `{{`、任一被 include 的 JS 含 `</script`（不区分大小写）、`src/brand.json` 缺键。
  - `tools/check.py` CLI：`python3 tools/check.py <html路径>`，全部通过退出 0，否则逐条打印失败项并退出 1。
  - `src/brand.json` 键：`icon256`、`icon64`、`repo`、`releases`、`latest`、`issues`、`download`、`version`。值：
    - `icon256`: `https://media.doubao.com/space/api/box/stream/download/all_by_mount_point/ScgqbGIZyoi6LBxRfHDcewFGnFf`
    - `icon64`: `https://media.doubao.com/space/api/box/stream/download/all_by_mount_point/Gc0pblzQNo6SqyxvgJ7c0bKSnxg`
    - `repo`: `https://github.com/Yaopyr/FloatingLyrics`
    - `releases`: `https://github.com/Yaopyr/FloatingLyrics/releases`
    - `latest`: `https://github.com/Yaopyr/FloatingLyrics/releases/latest`
    - `issues`: `https://github.com/Yaopyr/FloatingLyrics/issues`
    - `download`: `https://github.com/Yaopyr/FloatingLyrics/releases/download/v2.3.1/FloatingLyrics.exe`
    - `version`: `2.3.1`
  - `FL.ui`：`FL.ui.ready(fn)`（DOM 就绪后执行，已就绪则立即执行）、`FL.ui.initNav()`、`FL.ui.initReveal()`。
  - DOM 契约：`<header id="nav">`、`<button id="nav-toggle" aria-expanded="false" aria-controls="nav-menu">`、`<nav id="nav-menu">`、`<main id="main">`、`<footer id="footer">`。
  - 模板追加协议：后续任务把 include 行追加在对应注释行之后、已有追加行之下（即按任务顺序排在末尾）：section include 追加在 `<main id="main">` 内的注释行 `<!-- 后续任务在此追加 section include -->` 之后；CSS include 追加在 `<style>` 内注释行 `/* 后续任务在此追加 CSS include */` 之后；JS include 追加在 `<script>` 内注释行 `/* 后续任务在此追加 JS include */` 之后。CSS 顺序即层叠顺序，`responsive.css` 必须排在最后。
  - 设计令牌：`src/styles/tokens.css` 按 spec §6 逐字定义，变量名即 spec 中列出的名字。

**模板骨架（`src/index.template.html` 的必备内容）：**

```html
<!doctype html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>FloatingLyrics — 把正在播放的歌词，漂浮在桌面上</title>
  <meta name="description" content="FloatingLyrics 通过 Windows 系统媒体控制读取网易云音乐的播放状态，把逐字弹出、带 3D 透视的歌词随机落在桌面工作区。单文件、免安装、无账号、无遥测。">
  <link rel="preconnect" href="https://miaoda.feishu.cn">
  <link rel="stylesheet" href="https://miaoda.feishu.cn/fonts/css2?family=Noto+Sans+SC&family=JetBrains+Mono&display=swap">
  <style>
/* @include-file:styles/tokens.css */
/* @include-file:styles/base.css */
/* @include-file:styles/nav.css */
/* 后续任务在此追加 CSS include */
  </style>
</head>
<body>
<!-- @include-file:sections/nav.html -->
<main id="main">
<!-- 后续任务在此追加 section include -->
</main>
<!-- @include-file:sections/footer.html -->
<script>
/* @include-file:js/ui.js */
/* 后续任务在此追加 JS include */
</script>
</body>
</html>
```

**导航文案（`src/sections/nav.html`，逐字）：**

- 品牌：图标 `<img src="{{icon256}}" alt="FloatingLyrics 图标">`、`<span>FloatingLyrics</span>`、版本徽标 `<span>v{{version}}</span>`。
- 锚点链接（按顺序）：`<a href="#playground"><span>演示</span></a>`、`<a href="#features"><span>功能</span></a>`、`<a href="#how"><span>原理</span></a>`、`<a href="#performance"><span>性能</span></a>`、`<a href="#start"><span>下载</span></a>`、`<a href="#faq"><span>常见问题</span></a>`。
- GitHub 链接：`<a href="{{repo}}" target="_blank" rel="noopener"><span>GitHub</span></a>`。
- 下载按钮：`<a class="btn btn-primary" href="{{download}}"><span>下载 v{{version}}</span></a>`。

**页脚文案（`src/sections/footer.html`，逐字）：**

- `非官方项目，与网易云音乐没有关联。歌词来自公开接口，仅供个人学习与桌面美化使用。`
- `演示歌词为原创示例；演示画面是浏览器内的近似模拟，不是应用截图。`
- `MIT License · Copyright (c) 2026 Yaopyr`
- 链接：`仓库` → `{{repo}}`，`全部版本` → `{{releases}}`，`问题反馈` → `{{issues}}`（均 `target="_blank" rel="noopener"`）。

**`tools/check.py` 必须检查的项：**

1. `<html lang="zh-CN">`、`<title>` 非空、`<meta name="description">` 非空、viewport meta 存在。
2. 产物中无 `@include-file`、无 `{{`。
3. 无 `<script src=...>`、无 `<link rel="stylesheet" href=...>` 指向本地相对路径；`src=` / `href=` 中不出现 `http://`；资源位置（`img src`、`link href`、`script src`、CSS `url()`）只出现允许的三个主机：`miaoda.feishu.cn`、`media.doubao.com`、`github.com`。
4. 无 `data:` URI，无 `base64`。
5. 无 `position: fixed`（不区分大小写）。
6. 所有 `<img>` 有非空 `alt`。
7. 文件大小不超过 20 MiB。

（锚点完整性检查在 Task 5 追加：此时六个导航锚点对应的 section 才全部存在。）

**Steps:**

- [ ] **Step 1: 写失败的测试** — 创建 `tests/build.test.mjs`，包含以下测试（用 `node:test` 与 `node:assert/strict`，子进程用 `node:child_process` 的 `spawnSync`）：

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { readFileSync, mkdtempSync, mkdirSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const run = (cmd, args, cwd = root) => spawnSync(cmd, args, { cwd, encoding: 'utf8' });

test('build writes dist/index.html and check passes', () => {
  const build = run('python3', ['tools/build.py']);
  assert.equal(build.status, 0, build.stderr);
  const check = run('python3', ['tools/check.py', 'dist/index.html']);
  assert.equal(check.status, 0, check.stdout + check.stderr);
});

test('output has no include markers or placeholders', () => {
  run('python3', ['tools/build.py']);
  const html = readFileSync(join(root, 'dist/index.html'), 'utf8');
  assert.ok(!html.includes('@include-file'));
  assert.ok(!html.includes('{{'));
});

test('nav carries the six anchors and the download link', () => {
  run('python3', ['tools/build.py']);
  const html = readFileSync(join(root, 'dist/index.html'), 'utf8');
  for (const id of ['#playground', '#features', '#how', '#performance', '#start', '#faq']) {
    assert.ok(html.includes(`href="${id}"`), `missing anchor ${id}`);
  }
  assert.ok(html.includes('https://github.com/Yaopyr/FloatingLyrics/releases/download/v2.3.1/FloatingLyrics.exe'));
  assert.ok(html.includes('v2.3.1'));
});

test('build fails when an include target is missing', () => {
  const dir = mkdtempSync(join(tmpdir(), 'fl-build-'));
  mkdirSync(join(dir, 'src/sections'), { recursive: true });
  writeFileSync(join(dir, 'src/brand.json'), '{}');
  writeFileSync(join(dir, 'src/index.template.html'), '<!doctype html>\n<!-- @include-file:sections/missing.html -->\n');
  const r = run('python3', [join(root, 'tools/build.py'), '--root', dir, '--out', join(dir, 'out.html')]);
  assert.notEqual(r.status, 0);
});

test('build fails when a JS include contains a closing script tag', () => {
  const dir = mkdtempSync(join(tmpdir(), 'fl-build-'));
  mkdirSync(join(dir, 'src/js'), { recursive: true });
  writeFileSync(join(dir, 'src/brand.json'), '{}');
  writeFileSync(join(dir, 'src/index.template.html'), '<!doctype html>\n<script>\n/* @include-file:js/a.js */\n</script>\n');
  writeFileSync(join(dir, 'src/js/a.js'), 'const x = "</script>";\n');
  const r = run('python3', [join(root, 'tools/build.py'), '--root', dir, '--out', join(dir, 'out.html')]);
  assert.notEqual(r.status, 0);
});
```

- [ ] **Step 2: 运行测试确认失败** — `npm test`。Expected: 5 个测试全部失败（`tools/build.py` 不存在）。

- [ ] **Step 3: 实现构建与检查脚本** — `tools/build.py`、`tools/check.py`、`package.json`、`src/brand.json`、`src/index.template.html` 按 Interfaces 与模板骨架实现。`package.json` 内容：

```json
{
  "name": "floatinglyrics-site",
  "private": true,
  "version": "1.0.0",
  "scripts": {
    "build": "python3 tools/build.py",
    "check": "python3 tools/build.py && python3 tools/check.py dist/index.html",
    "test": "node --test tests/*.test.mjs",
    "e2e": "python3 tests/e2e.py"
  }
}
```

- [ ] **Step 4: 实现设计令牌、基础样式、导航与页脚、`FL.ui`** — 令牌逐字取自 spec §6。`base.css` 提供：盒模型重置、`body` 背景与字体、`.container`（最大宽度 1200px）、`.btn` / `.btn-primary`、`.section` 纵向节奏、`[data-reveal]` 的淡入（默认可见，`initReveal` 生效后才隐藏并按观察器显现）、`:focus-visible` 焦点环、`@media (prefers-reduced-motion: reduce)` 关闭过渡。`nav.css`：sticky 顶栏、模糊背景、桌面横向链接、768px 以下显示 `#nav-toggle` 并把 `#nav-menu` 收为下拉面板。`ui.js`：`ready`、`initNav`（切换 `aria-expanded` 与面板类名；点击锚点或按 Escape 关闭）、`initReveal`（IntersectionObserver 给 `[data-reveal]` 加 `.is-visible`；减少动态效果时直接全部显现）；文件末尾 `FL.ui.ready(() => { FL.ui.initNav(); FL.ui.initReveal(); })`。

- [ ] **Step 5: 运行检查与测试** — `npm run check && npm test`。Expected: 全部通过，输出无警告。

- [ ] **Step 6: 写 README 并提交** — `README.md` 说明：这是什么、四个命令、目录结构、构建契约、发布方式（`cd dist && lark-cli apps +deploy --file-path ./index.html`）、以及「不得参考既有官网」的约束。

```bash
git add -A && git commit -m "feat(site): scaffold build pipeline, tokens, nav and footer"
```

---

### Task 2: 歌词引擎与演示数据

**Files:**
- Create: `src/js/lyric-engine.js`
- Create: `src/js/demo-data.js`
- Create: `tests/engine.test.mjs`
- Modify: `src/index.template.html`（在 JS include 注释行后追加两行）

**Interfaces:**
- Consumes: Task 1 的模板追加协议。
- Produces: `FL.engine`（纯函数，无 DOM 依赖）与 `FL.data`（常量）。Task 3、Task 4 依赖下列签名，签名不得改动。

```js
FL.engine = {
  createRng(seed),                                  // mulberry32，返回 () => [0, 1)
  splitUnits(text),                                 // → [{ text: string, spaceBefore: boolean }]
  distributeTiming(units, startMs, endMs),          // → [{ text, spaceBefore, appearAt }]，appearAt 为毫秒
  wrapRows(units, maxWidthPx, measure),             // → [number[], number[]?]，元素是 units 的下标
  rowOffsets(rowCount, rng),                        // → number[]，单位像素
  pose3d(rng, { yawMax, pitchMax, rollMax }),       // → { yaw, pitch, roll, pivotX, pivotY }
  perspectiveDistance(strength),                    // → number，像素
  fontSizes(basePx, mode, variation, rng, unitCount), // → { linePx, unitPx: number[] }
  placeLine(size, occupied, bounds, opts, rng),     // → { x, y } | null
  pickExitEffect(selected, rng),                    // → string
  glitchBurst(rng, intervalSeconds),                // → { delayMs, durationMs }
  buildLine(source, index, config, rng, measure),   // → line 模型（见下）
  sampleLine(line, tMs, config)                     // → 帧采样（见下）
};

FL.data = {
  lyrics,        // 8 句原创示例歌词
  defaults,      // 演示台默认配置
  showcase,      // 首屏展示预设（覆盖 defaults 的部分）
  palettes,      // { neon, candy, cool, warm } → 颜色数组
  exitEffects,   // [{ id, label }]，9 项
  demoTrack      // { title, artist, bpm, lineGapMs, holdMs }
};
```

**行为规格（测试必须钉住的点）：**

1. `splitUnits` 复刻 `LyricUnitSplitter`：
   - CJK 按字；拉丁字母数字连同撇号（`'` `’`）与连字符（`-` `‐` `‑`）连成词；其余标点单独成单元；空白不成为单元，只置 `spaceBefore`。
   - CJK 之后紧跟拉丁词时，该词 `spaceBefore` 为 true。
   - 例：`splitUnits("夜色落在屏幕的边缘")` → 9 个单元，全部 `spaceBefore: false`。
   - 例：`splitUnits("你听见了吗 the night is glowing")` → `你 听 见 了 吗 the night is glowing`，`the` 的 `spaceBefore` 为 true，其余三个词为 true。
   - 例：`splitUnits("Don't stop, well-known")` → `Don't`、`stop`、`,`、`well-known`。
   - 例：`splitUnits("你好，世界！")` → `你 好 ， 世 界 ！`。
2. `distributeTiming(units, 1000, 3000)`：`appearAt` 严格递增，首个不小于 1000，末个小于 3000，间隔相等（2000 / n）。
3. `wrapRows`：总宽不超过 `maxWidthPx` 时返回单行；超过时返回两行，行内下标连续且保持原顺序，两行宽度尽量均衡（两行宽度差的绝对值在所有切分点中最小）；任何情况下不超过两行。单个单元自身超宽时不被拆分。
4. `rowOffsets(1, rng)` → 一个偏移，绝对值不超过 32；`rowOffsets(2, rng)` → 两个偏移，各自绝对值不超过 32，且两者之差的绝对值不小于 24。
5. `pose3d(rng, { yawMax: 30, pitchMax: 20, rollMax: 15 })`：`yaw ∈ [-30, 30]`、`pitch ∈ [-20, 20]`、`roll ∈ [-15, 15]`、`pivotX` 与 `pivotY ∈ [0, 1]`；同种子同结果。
6. `perspectiveDistance(1) === 900`；`perspectiveDistance(0) >= 1e6`；随 strength 增大单调不增。
7. `fontSizes`：mode 为 `'off'` 时 `linePx === basePx` 且所有 `unitPx === basePx`；`'wholeLine'` 时所有 `unitPx` 等于 `linePx`，`linePx` 落在 `[basePx * (1 - variation), basePx * (1 + variation)]`；`'perCharacter'` 时 `linePx === basePx`，每个 `unitPx` 独立落在同一区间；结果夹在 `[8, 200]`。
8. `placeLine(size, occupied, bounds, { margin, gap, attempts }, rng)`：返回的位置满足 `x >= margin`、`y >= margin`、`x + size.width <= bounds.width - margin`、`y + size.height <= bounds.height - margin`；把新矩形四边各扩 `gap` 后与任何 occupied 矩形都不相交；`size` 放不下时返回 `null`；找不到位置时返回 `null`；同种子同结果。
9. `pickExitEffect(['scatter', 'dust'], rng)` 返回两者之一；`pickExitEffect([], rng)` 返回 `'fade'`。
10. `glitchBurst(rng, 7)`：`delayMs ∈ [4200, 9800]`，`durationMs ∈ [120, 200]`。
11. `buildLine(source, index, config, rng, measure)` 返回的 line 模型至少包含：
    - `index`、`startMs`、`endMs`、`text`、`translation`（无则为 `null`）；
    - `units: [{ text, spaceBefore, appearAt, sizePx, jitterX, jitterY, jitterDeg, energy, dirX, dirY }]`，其中 `appearAt` 来自 `distributeTiming`，`sizePx` 来自 `fontSizes`，`energy ∈ [0, 1]`；
    - `rows`（`wrapRows` 的结果）、`offsets`（`rowOffsets` 的结果）、`pose`（`pose3d` 的结果）；
    - `exitEffect`（`pickExitEffect(config.exitEffects, rng)`）、`exitStartMs: null`、`bursts: []`；
    - `width`、`height`（虚拟像素，含翻译行高度）。
12. `sampleLine(line, tMs, config)` 是纯时间函数，返回：
    - `{ line: { opacity, scale, x, y, rgbSplit, slice, static }, units: [{ scale, rotate, rotateX, x, y, opacity, blur, glow }] }`。
    - 入场：单元在 `appearAt` 之前 `opacity` 为 0；之后按 `config.speedMultiplier` 推进（单字入场时长 = 420 / speedMultiplier 毫秒），`elastic` 控制缩放回弹，`rotate` 控制 `rotateX` 翻入，`flyIn` 控制从 `(dirX, dirY)` 方向的位移，`colorGlow` 为 true 时单元的 `glow` 在出现瞬间为 1，600ms 内衰减到 0.35 并保持（舞台只在颜色模式为随机或渐变时使用它，与产品一致）。
    - 漂浮：`motionMode === 'perCharacter'` 时每个单元独立正弦漂移，`'wholeLine'` 时整行同一偏移；幅度为 `config.floatAmplitude`，频率为 `config.floatSpeed`。
    - 抖动：`jitterX` / `jitterY` / `jitterDeg` 是静态排版偏移，不随时间变化。
    - 退场：`line.exitStartMs` 非空时按 `exitEffect` 计算退场进度（时长 = 600 / speedMultiplier 毫秒），九种效果各有不同的 `units` / `line` 输出形态；进度到 1 时 `line.opacity` 为 0。
    - 故障抽动：`line.bursts` 中任一窗口命中时，`rgbSplit`、`slice` 或 `line.opacity` 出现短暂变化；窗口外与未配置时保持常态。
    - 律动：`config.musicReactive` 为 true 时，单元缩放乘以 `1 + (energy - 0.5) * 2 * musicReactiveIntensity`，整行缩放叠加 `musicReactiveIntensity * 0.6 * beatEnvelope`，`beatEnvelope` 由 `line.beatMs`（默认 625）算出，形态为快起慢落。
    - 同一输入必须得到同一输出（纯函数）。

**演示数据（`src/js/demo-data.js`，逐字）：**

```js
FL.data.lyrics = [
  { text: '夜色落在屏幕的边缘', translation: 'The night settles at the edge of the screen' },
  { text: '每一个字都悄悄亮起', translation: 'Every word lights up quietly' },
  { text: '光在空气里慢慢漂浮', translation: 'Light drifts slowly through the air' },
  { text: '你听见了吗 the night is glowing', translation: 'Can you hear it? The night is glowing' },
  { text: '让歌词替我说完这一句很长很长的心事', translation: 'Let the lyrics finish this long, long thought' },
  { text: "Don't stop the music, don't stop", translation: '别停下音乐，别停下' },
  { text: '把此刻唱给桌面听', translation: 'Sing this moment to the desktop' },
  { text: '直到最后一个字散成星光', translation: 'Until the last word scatters into starlight' }
];

FL.data.defaults = {
  fontSize: 56,
  colorMode: 'single',
  singleColor: '#FFFFFF',
  palette: 'neon',
  outlineEnabled: true,
  outlineColor: '#0000FF',
  outlineThickness: 0.52,
  glowStrength: 0,
  fontSizeVariationMode: 'wholeLine',
  fontSizeVariation: 0.2,
  opacity: 1,
  speedMultiplier: 1.2,
  jitterPixels: 3,
  jitterDegrees: 5,
  perspective3D: true,
  perspectiveYawMax: 30,
  perspectivePitchMax: 20,
  perspectiveRollMax: 15,
  perspectiveStrength: 1,
  floatAmplitude: 5,
  floatSpeed: 1.2,
  motionMode: 'perCharacter',
  entrance: { elastic: true, rotate: true, flyIn: true, colorGlow: true },
  exitEffects: ['scatter', 'reversePerCharacter', 'dust'],
  musicReactive: false,
  musicReactiveIntensity: 0.1,
  glitchBurst: false,
  glitchIntervalSeconds: 7,
  glitchPersistent: false,
  glitchIntensity: 0.5,
  maxVisibleLines: 2,
  margin: 24,
  gap: 16,
  maxWidthRatio: 0.6,
  showTranslation: false
};

FL.data.showcase = {
  colorMode: 'random',
  palette: 'neon',
  glowStrength: 0.6,
  fontSizeVariationMode: 'perCharacter',
  musicReactive: true,
  musicReactiveIntensity: 0.18,
  maxVisibleLines: 3
};

FL.data.palettes = {
  neon: ['#4FE3FF', '#FF5CD6', '#B57CFF', '#66FFB2', '#FFE45C'],
  candy: ['#FF8FC7', '#FFC470', '#9BE564', '#6BD5FF', '#C49BFF'],
  cool: ['#6EC6FF', '#7FE7C4', '#9C9BFF', '#B2F0FF', '#8AB4F8'],
  warm: ['#FFB067', '#FF7A7A', '#FFD166', '#FF9E80', '#FFC2A1']
};

FL.data.exitEffects = [
  { id: 'fade', label: '淡出' },
  { id: 'scatter', label: '逐字散开' },
  { id: 'floatUp', label: '整行上浮' },
  { id: 'shrink', label: '缩小' },
  { id: 'reversePerCharacter', label: '逐字反向' },
  { id: 'dust', label: '化作尘埃' },
  { id: 'glitchRgbSplit', label: '故障色差' },
  { id: 'glitchSlice', label: '故障切片' },
  { id: 'glitchStatic', label: '故障雪花' }
];

FL.data.demoTrack = { title: '示例曲目', artist: 'FloatingLyrics 演示', bpm: 96, lineGapMs: 400, holdMs: 600 };
```

**Steps:**

- [ ] **Step 1: 写失败的测试** — `tests/engine.test.mjs` 用 `node:test` 覆盖「行为规格」12 条，每条至少一个断言；测试通过 `import '../src/js/lyric-engine.js'` 与 `import '../src/js/demo-data.js'` 触发 IIFE 后读取 `globalThis.FL.engine` / `globalThis.FL.data`。另加两个保真测试：`FL.data.lyrics` 恰有 8 句且 `text` 逐字等于上面给出的 8 句；`FL.data.defaults` 中体现产品默认行为的字段取值正确——`colorMode === 'single'`、`singleColor === '#FFFFFF'`、`outlineColor === '#0000FF'`、`outlineThickness === 0.52`、`fontSizeVariationMode === 'wholeLine'`、`fontSizeVariation === 0.2`、`perspectiveYawMax === 30`、`perspectivePitchMax === 20`、`perspectiveRollMax === 15`、`motionMode === 'perCharacter'`、`exitEffects` 逐项等于 `['scatter', 'reversePerCharacter', 'dust']`、`musicReactive === false`、`glitchBurst === false`、`glitchPersistent === false`、`maxVisibleLines === 2`、`showTranslation === false`。
- [ ] **Step 2: 运行测试确认失败** — `npm test`。Expected: 新增测试全部失败（`FL.engine` 未定义）。
- [ ] **Step 3: 实现引擎与数据** — `lyric-engine.js` 与 `demo-data.js` 均为 IIFE，文件末尾不调用任何 DOM API。按 Interfaces 的签名实现全部函数；`sampleLine` 必须是纯函数。
- [ ] **Step 4: 接入模板** — 在 `src/index.template.html` 的 `/* 后续任务在此追加 JS include */` 之后追加：
  ```
  /* @include-file:js/lyric-engine.js */
  /* @include-file:js/demo-data.js */
  ```
- [ ] **Step 5: 运行检查与测试** — `npm run check && npm test`。Expected: 全部通过，输出干净。
- [ ] **Step 6: 提交**

```bash
git add -A && git commit -m "feat(site): add lyric engine and demo data with unit tests"
```

---

### Task 3: 舞台渲染与首屏

**Files:**
- Create: `src/js/stage.js`
- Create: `src/styles/stage.css`
- Create: `src/styles/hero.css`
- Create: `src/sections/hero.html`
- Create: `tests/stage.test.mjs`
- Create: `tests/e2e.py`
- Modify: `src/index.template.html`（追加 CSS include、JS include、section include）

**Interfaces:**
- Consumes: `FL.engine`、`FL.data`、`FL.ui.ready`、Task 1 的模板追加协议与设计令牌。
- Produces:
  - `FL.stage.createStage(container, options)`，options 为 `{ config, lyrics, track, seed, taskbar }`（`taskbar` 为 true 时在舞台底部渲染模拟任务栏与小组件）。返回控制器：

```js
{
  setConfig(partial),   // 合并并立即生效；越界值按规格夹紧
  resetConfig(),        // 恢复 options.config
  getConfig(),
  play(), pause(), toggle(),
  next(), prev(),       // 跳到下一句 / 上一句
  seek(ms),             // 跳到播放位置（测试与切句使用）
  getState(),           // → { playing, positionMs, visibleLines }
  on(event, handler),   // 'line'（新句进入）、'state'（播放状态变化）、'config'（配置变化）
  destroy()
}
FL.stage.instances      // 所有存活实例，供测试读取
```

  - 舞台 DOM：容器内创建 `.fl-stage`（16:9 容器）→ `.fl-stage-desktop`（壁纸）→ `.fl-stage-layer`（歌词层）→ 可选 `.fl-stage-taskbar`。虚拟显示器 1280×720，所有坐标与字号为虚拟像素；用 ResizeObserver 把 `--stage-scale` 设为 容器宽度 ÷ 1280，并对 `.fl-stage-desktop` 施加 `transform: scale(var(--stage-scale))`、`transform-origin: 0 0`。
  - 每句一个 `.fl-line`（绝对定位，承载 `perspective() rotateX rotateY rotateZ` 与 `transform-origin` 透视中心），每个单元一个 `.fl-unit` `<span>`。描边用 `-webkit-text-stroke` + `paint-order: stroke fill`，描边宽度 = 字号 × `outlineThickness` ÷ 28。
  - 配置夹紧：`fontSize ∈ [36, 120]`、`glowStrength ∈ [0, 1]`、`fontSizeVariation ∈ [0, 0.3]`、`perspectiveStrength ∈ [0, 1]`、`floatAmplitude ∈ [0, 16]`、`glitchIntervalSeconds ∈ [3, 15]`、`musicReactiveIntensity ∈ [0, 0.3]`、`maxVisibleLines ∈ [1, 5]`；`exitEffects` 为空时回退为 `['fade']`。
  - 播放循环：`requestAnimationFrame` 驱动，帧间隔不足 16ms 时跳过渲染（60 FPS 封顶）；IntersectionObserver 在舞台离屏时暂停循环；`prefers-reduced-motion: reduce` 时不启动循环，改为静态排布前 `maxVisibleLines` 句（无动画）。
  - 句子生命周期：播放位置到达 `startMs` 时用 `FL.engine.buildLine` 建句并用 `FL.engine.placeLine` 落点（占用矩形为当前可见句）；可见句数超过 `maxVisibleLines` 时最旧的一句进入退场（设 `exitStartMs` 并选定 `exitEffect`）；播放位置到达 `endMs + track.holdMs` 时该句进入退场；退场进度完成后移除其 DOM 节点并释放占用矩形；最后一句结束后空 2000ms 回到开头循环。
  - 任务栏小组件（`taskbar: true`）：`.fl-stage-taskbar` 内含 `.fl-widget`，结构为封面 `.fl-widget-cover`、上一曲按钮、播放 / 暂停按钮、下一曲按钮、只读进度条 `.fl-widget-progress`。三个按钮分别调用 `prev()`、`toggle()`、`next()`；按钮有 `aria-label`：`上一曲`、`播放` / `暂停`、`下一曲`。

**首屏文案（`src/sections/hero.html`，逐字）：**

- 根元素：`<section id="top" class="hero">`
- 眉标：`<span>Windows 桌面歌词层</span>` + `<span>v{{version}}</span>`
- 标题（`<h1>`）：`把正在播放的歌词，漂浮在桌面上`
- 副标题：`FloatingLyrics 通过 Windows 系统媒体控制读取网易云音乐的播放状态，把逐字弹出、带 3D 透视的歌词随机落在桌面工作区。不注入客户端、不需要管理员权限、不接管播放。`
- 主按钮：`<a class="btn btn-primary" href="{{download}}"><span>下载 v{{version}}</span></a>`
- 次按钮：`<a class="btn" href="{{repo}}" target="_blank" rel="noopener"><span>在 GitHub 查看源码</span></a>`
- 关键数字（四项）：
  - `37.5 MB` / `播放时平均内存（2.3.0 实测）`
  - `0` / `登录账号 · 遥测上报`
  - `66 项` / `可调设置，全部实时预览`
  - `MIT` / `开源许可`
- 舞台说明：`<span>演示画面：随机霓虹色 + 光晕 + 音乐律动。浏览器内近似模拟，不是应用截图。</span>`
- 舞台容器：`<div class="hero-stage" id="hero-stage"></div>`，由 `FL.stage.createStage(el, { config: { ...FL.data.defaults, ...FL.data.showcase }, lyrics: FL.data.lyrics, track: FL.data.demoTrack, seed: 20261215, taskbar: false })` 初始化。

**Steps:**

- [ ] **Step 1: 写失败的测试** — `tests/stage.test.mjs`（`node:test`）覆盖：配置夹紧（越界值被夹到区间内；`exitEffects: []` 回退为 `['fade']`）；`seek` 后 `getState().positionMs` 等于传入值；`next()` / `prev()` 改变当前句索引且不越界；`sampleLine` 对同一输入两次调用结果 `deepStrictEqual`（纯函数）。DOM 相关行为由 `tests/e2e.py` 覆盖。
- [ ] **Step 2: 写失败的 e2e** — `tests/e2e.py`：用 `playwright.sync_api`，Chromium 可执行路径取环境变量 `CHROMIUM_PATH`，默认 `/usr/local/bin/chromium`，启动参数 `--no-sandbox --disable-gpu`；以 `file://` 打开 `dist/index.html`。第一版断言：页面无 console error、无加载失败资源；`#hero-stage .fl-stage` 存在；2.5 秒内 `#hero-stage .fl-line` 数量 ≥ 1；`document.documentElement.scrollWidth <= window.innerWidth`；对舞台调用 `seek` 连续遍历三轮歌词后，`.fl-line` 数量不超过 `maxVisibleLines + 1`；另起一个 `reduced_motion="reduce"` 上下文，舞台内存在 `.fl-line` 且 2 秒内数量不变；截图存到 `tests/artifacts/desktop.png`（该目录已由 `.gitignore` 忽略）。脚本以非零退出码表示失败。
- [ ] **Step 3: 运行确认失败** — `npm test && npm run e2e`。Expected: 失败（`FL.stage` 未定义 / 页面无舞台）。
- [ ] **Step 4: 实现舞台与首屏** — `stage.js`（含任务栏小组件 DOM 与行为）、`stage.css`、`hero.css`、`hero.html`；在模板追加：
  ```
  /* @include-file:styles/stage.css */
  /* @include-file:styles/hero.css */
  ```
  （CSS，插在 CSS 注释行后）、`/* @include-file:js/stage.js */`（JS，插在 JS 注释行后）、`<!-- @include-file:sections/hero.html -->`（section，插在 section 注释行后）。
- [ ] **Step 5: 运行检查、测试与 e2e** — `npm run check && npm test && npm run e2e`。Expected: 全部通过。
- [ ] **Step 6: 提交**

```bash
git add -A && git commit -m "feat(site): add lyric stage, taskbar widget mock and hero"
```

---

### Task 4: 演示台与控制面板

**Files:**
- Create: `src/js/controls.js`
- Create: `src/styles/playground.css`
- Create: `src/sections/playground.html`
- Create: `tests/controls.test.mjs`
- Modify: `tests/e2e.py`（追加演示台断言）
- Modify: `src/index.template.html`（追加 CSS include、JS include、section include）

**Interfaces:**
- Consumes: `FL.stage.createStage` 控制器、`FL.data`、`FL.engine`；Task 1 的模板追加协议。
- Produces:
  - `FL.controls.schema`：`[{ group, id, label, type, key, options?, min?, max?, step? }]`，Task 5 与 Task 6 只读不改。
  - `FL.controls.applyValue(config, key, value)`：纯函数，返回新的配置对象（不改原对象）。
  - `FL.controls.createControls(container, stage)`：按 schema 渲染控件并绑定到 `stage.setConfig`；监听 `stage.on('config', ...)` 同步控件显示（`stage.setConfig` / `resetConfig` 必须触发 `config` 事件）。
  - 控件全部用原生元素：`button`（分段选择，`aria-pressed`）、`input[type=checkbox]`、`input[type=range]`、`input[type=color]`；每个控件有 `<label>` 或 `aria-label`。

**控制面板 schema（逐字，键名对应 `FL.data.defaults` 的字段）：**

| group | id | label | type | key | 取值 |
| --- | --- | --- | --- | --- | --- |
| 外观 | color-mode | 颜色模式 | segmented | `colorMode` | 单色 `single` / 随机 `random` / 渐变 `gradient` |
| 外观 | palette | 色板 | segmented | `palette` | 霓虹 `neon` / 糖果 `candy` / 冷光 `cool` / 暖阳 `warm` |
| 外观 | font-size | 字号 | range | `fontSize` | 36–120，步长 2 |
| 外观 | outline | 描边 | checkbox | `outlineEnabled` | — |
| 外观 | outline-color | 描边颜色 | color | `outlineColor` | `#RRGGBB` |
| 外观 | glow | 光晕 | range | `glowStrength` | 0–1，步长 0.05 |
| 外观 | size-mode | 随机字号 | segmented | `fontSizeVariationMode` | 关 `off` / 整句 `wholeLine` / 逐字 `perCharacter` |
| 外观 | size-variation | 随机幅度 | range | `fontSizeVariation` | 0–0.3，步长 0.01 |
| 动效 | perspective | 3D 透视 | checkbox | `perspective3D` | — |
| 动效 | perspective-strength | 透视强度 | range | `perspectiveStrength` | 0–1，步长 0.05 |
| 动效 | entrance-elastic | 弹性缩放 | checkbox | `entrance.elastic` | — |
| 动效 | entrance-rotate | 旋转翻转 | checkbox | `entrance.rotate` | — |
| 动效 | entrance-flyin | 随机飞入 | checkbox | `entrance.flyIn` | — |
| 动效 | entrance-glow | 彩色光晕 | checkbox | `entrance.colorGlow` | — |
| 动效 | motion-mode | 运动模式 | segmented | `motionMode` | 整句 `wholeLine` / 逐字 `perCharacter` |
| 动效 | float-amplitude | 漂浮幅度 | range | `floatAmplitude` | 0–16，步长 1 |
| 动效 | exit-effects | 退场效果 | checkbox-group | `exitEffects` | `FL.data.exitEffects` 的 9 项 |
| 动效 | glitch-burst | 显示期故障抽动 | checkbox | `glitchBurst` | — |
| 动效 | glitch-interval | 抽动间隔（秒） | range | `glitchIntervalSeconds` | 3–15，步长 1 |
| 动效 | glitch-persistent | 常驻故障质感 | checkbox | `glitchPersistent` | — |
| 动效 | music-reactive | 音乐律动 | checkbox | `musicReactive` | — |
| 动效 | music-intensity | 律动强度 | range | `musicReactiveIntensity` | 0–0.3，步长 0.01 |
| 系统 | max-lines | 同屏句数 | range | `maxVisibleLines` | 1–5，步长 1 |
| 系统 | translation | 显示翻译 | checkbox | `showTranslation` | — |
| 系统 | reset | 重置为默认 | button | — | 调用 `stage.resetConfig()` |

**演示台文案（`src/sections/playground.html`，逐字）：**

- 标题（`<h2>`）：`自己试：改什么，就看到什么`
- 说明：`演示台从产品的默认配置开始：白字、蓝描边、逐字弹出、3D 透视。下面的开关对应真实设置项，改动立即反映到舞台。`
- 舞台容器：`<div class="playground-stage" id="playground-stage"></div>`，由 `FL.stage.createStage(el, { config: { ...FL.data.defaults }, lyrics: FL.data.lyrics, track: FL.data.demoTrack, seed: 7, taskbar: true })` 初始化。
- 控制面板容器：`<div class="playground-controls" id="playground-controls"></div>`。
- 小组件说明：`<span>任务栏小组件只跟随网易云音乐会话；歌词层本身不接管播放、暂停、切歌或进度拖动。</span>`
- 演示差异说明：`<span>演示台为便于观看做了四处调整：字号按 2 倍取值、边距 24、间距 16、最大宽度比例 0.6，字体用系统中文字体（产品默认 Yu Gothic）；其余默认值与产品一致。</span>`

**Steps:**

- [ ] **Step 1: 写失败的测试** — `tests/controls.test.mjs` 覆盖：`FL.controls.schema` 恰有 25 项且 id 与上表逐项一致；`applyValue` 不修改原对象（`Object.freeze` 后调用不抛错）且对嵌套键 `entrance.elastic` 正确写入；`applyValue(config, 'exitEffects', [])` 回退为 `['fade']`。
- [ ] **Step 2: 追加失败的 e2e** — 在 `tests/e2e.py` 中追加：`#playground-stage .fl-widget` 存在且含三个按钮；点击 `#playground-controls` 中 `data-control="music-reactive"` 的复选框后，`FL.stage.instances[1].getConfig().musicReactive` 为 true；点击小组件播放按钮后 `getState().playing` 翻转；连续切换 20 次控件后无 console error，`.fl-line` 数量不超过 `maxVisibleLines + 1`。
- [ ] **Step 3: 运行确认失败** — `npm test && npm run e2e`。Expected: 失败。
- [ ] **Step 4: 实现控件与演示台** — `controls.js`、`playground.css`、`playground.html`；模板追加 `/* @include-file:styles/playground.css */`、`/* @include-file:js/controls.js */`、`<!-- @include-file:sections/playground.html -->`。分段选择用 `role="group"` + `aria-label`，每个选项是 `button[aria-pressed]`。
- [ ] **Step 5: 运行检查、测试与 e2e** — `npm run check && npm test && npm run e2e`。Expected: 全部通过。
- [ ] **Step 6: 提交**

```bash
git add -A && git commit -m "feat(site): add interactive playground and control panel"
```

---

### Task 5: 内容区块

**Files:**
- Create: `src/sections/features.html`
- Create: `src/sections/how.html`
- Create: `src/sections/performance.html`
- Create: `src/sections/start.html`
- Create: `src/sections/privacy.html`
- Create: `src/sections/faq.html`
- Create: `src/sections/changelog.html`
- Create: `src/styles/sections.css`
- Modify: `src/js/ui.js`（新增 `FL.ui.initFlow()`、`FL.ui.initFaq()`、`FL.ui.initScrollSpy()`）
- Create: `tests/content.test.mjs`
- Modify: `tests/e2e.py`（追加内容与交互断言）
- Modify: `tools/check.py`（追加必需 id 与必需事实字符串检查）
- Modify: `src/index.template.html`（追加 CSS include、section include）

**Interfaces:**
- Consumes: Task 1 的模板追加协议、设计令牌；`FL.ui.ready`。
- Produces: 七个 section（id 分别为 `features`、`how`、`performance`、`start`、`privacy`、`faq`、`changelog`）；`FL.ui.initFlow()`（`#how` 的步骤按钮可点选，切换 `aria-selected` 与说明面板）、`FL.ui.initFaq()`（`<details>` 折叠面板，无需 JS 也能展开）、`FL.ui.initScrollSpy()`（导航当前锚点加 `.is-active` 与 `aria-current="true"`）。

**功能全景文案（`src/sections/features.html`，18 项，标题与说明逐字）：**

标题 `功能全景`；副标题 `从一句歌词的弹出，到它离开屏幕，每一环都可调。`

| 标题 | 说明 |
| --- | --- |
| 跟随网易云播放 | 通过 Windows SMTC 自动识别当前歌曲，无需手动搜索；默认按采样时刻自动同步歌词进度。 |
| 逐字弹出 | 中文按字、英文按词切分；有逐字歌词时按逐字时间，没有时按句时长均匀铺开。 |
| 随机落点 | 每句整句随机出现在当前显示器工作区，自动避让已显示歌词，永不越界。 |
| 3D 透视 | 每句随机产生轻微的三维倾斜与近大远小；倾斜围绕一个随机点，而不是固定绕内容中心。 |
| 随机字号 | 关闭、整句随机或逐字随机；逐字模式下每个字在设定范围内拥有独立字号。 |
| 长句自动换行 | 超过最大宽度的歌词换成多行并保持字号，最多两行，分行尽量均衡并随机左右错开。 |
| 内置取色器 | 字体颜色与描边颜色可用色相 / 饱和度 / 明度选择，预设色板与十六进制输入仍然保留。 |
| 漂浮与抖动 | 整句漂浮晃动或单字独立漂浮晃动，可在设置中切换。 |
| 可组合入场动画 | 弹性缩放、旋转翻转、随机方向飞入、随机彩色与光晕。 |
| 可选退场动画 | 淡出、逐字散开、整行上浮、缩小、逐字反向、化作尘埃、故障色差、故障切片、故障雪花。 |
| 故障特效 | 显示期偶尔抽动与常驻故障质感，按组件多选，默认关闭。 |
| 音乐律动 | 歌词随系统正在播放的声音起伏：出字瞬间的能量决定字的大小，整句随重拍脉冲。默认关闭。 |
| 任务栏小组件 | 封面、上一曲、播放 / 暂停、下一曲与只读进度；不抢焦点、不进 Alt+Tab。 |
| 舞台式设置 | 窗口内常驻舞台画布实时渲染歌词，外观 / 动效 / 系统三段检查器，改什么就看到什么。 |
| 多显示器与 DPI | 按显示器工作区和 DPI 放置歌词，拓扑变化后自动重建。 |
| 全屏置顶 | 无边框或窗口化全屏的视频、游戏之上歌词保持可见，全屏期间每秒重新压回置顶层。 |
| 检查更新 | 每天最多检查一次 GitHub Releases；发现新版通过系统通知提示。 |
| 绿色便携 | 单个自包含 exe，无需安装 .NET 运行时；配置与日志只写本机。 |

**工作原理文案（`src/sections/how.html`，8 步，每步标题与说明逐字）：**

标题 `工作原理`；副标题 `从播放状态到屏幕上的一个字，中间有八步。`

| # | 标题 | 说明 |
| --- | --- | --- |
| 1 | 读取播放状态 | 每 500ms 通过 Windows SMTC 轮询一次，获取曲名、歌手、播放位置与状态。 |
| 2 | 匹配歌曲 | 用曲名与歌手在公开接口搜索并匹配，匹配结果缓存到本机。 |
| 3 | 获取歌词 | 优先取逐字歌词（YRC），失败则回退到逐句歌词（LRC）；歌词缓存 30 天。 |
| 4 | 切分与定时 | 中文按字、英文按词切分；有逐字时间用逐字时间，没有则按句时长均匀铺开。 |
| 5 | 调度 | 播放时钟以 SMTC 样本为锚点自由运行，漂移超过 1.5 秒时重新对齐。 |
| 6 | 布局 | 测量、换行（最多两行）、随机字号、随机 3D 姿态与落点，避让已显示的歌词。 |
| 7 | 逐帧采样 | 动画是时间的纯函数：入场、漂浮、抖动、退场、故障都由当前时间算出。 |
| 8 | 合成上屏 | 逐像素 3D 投影合成到 Win32 分层窗口，不经过 WPF 视觉树。 |

**性能文案（`src/sections/performance.html`，逐字）：**

标题 `性能与内存`；副标题 `歌词层是常驻后台的装饰，内存必须克制。`

- 主数字：`37.5 MB`；说明：`播放时平均私有工作集（2.3.0 实测，最大约 54MB）`
- 对比一（渲染层重写，1.4）：`3D 透视歌词播放时`；`1.3.x 约 300MB` → `1.4 约 80MB`
- 对比二（内存优化，2.3.0）：`设置窗口关闭、正常播放时`；`优化前 约 79MB` → `2.3.0 平均约 37.5MB`；补充 `30 分钟长跑无增长`
- 工程说明三条：
  1. `不走 WPF 视觉树` — `歌词直接合成到 Win32 分层窗口的 32bpp DIB，字形来自烘焙的像素缓存。`
  2. `帧调度按需运行` — `共享 16ms 帧时钟（60 FPS 封顶），只在有活动动画时合成新帧；动画是时间的纯函数，输入相同则跳过合成。`
  3. `后台回收` — `设置关闭、切歌、空闲时回收内存；检测到掉帧时自动退化为只做 GC。`
- 取舍：`发布版关闭单文件压缩：exe 约 190MB。实测开启压缩会多占约 55MB 私有内存，这是有意的内存取舍。`

**快速开始与下载文案（`src/sections/start.html`，逐字）：**

标题 `快速开始`；副标题 `三步，歌词就出现在桌面上。`

1. `启动网易云音乐客户端并播放歌曲。`
2. `运行 FloatingLyrics.exe，托盘会出现程序图标。`
3. `歌词会自动出现在桌面上；在设置里调整字体、颜色、动效、3D 透视和布局。`

下载卡片：
- 按钮：`<a class="btn btn-primary" href="{{download}}"><span>下载 FloatingLyrics {{version}}</span></a>`
- 规格行：`FloatingLyrics.exe · 193 MB · Windows 10 19041+ / Windows 11 · x64`
- 说明：`单文件，无需安装 .NET 运行时。首次启动会把原生运行时解压到 %TEMP%\.net，之后复用。`
- 链接：`全部版本` → `{{releases}}`；`查看源码` → `{{repo}}`

系统要求：
- `Windows 10 19041+ 或 Windows 11，x64。`
- `官方网易云音乐客户端（用于播放和提供 SMTC 会话）。`
- `从源码构建需要 .NET 10 SDK。`

已知限制：
- `全屏置顶仅支持无边框 / 窗口化全屏；独占全屏无法被普通窗口覆盖。`
- `任务栏小组件只支持主显示器的水平任务栏。`
- `部分歌曲的逐字歌词需要登录才能获取；匿名获取不到时按句时长均匀分配每个字的出现时间。`
- `歌词是桌面装饰层，不接管播放、暂停、切歌或进度拖动。`
- `仅支持 Windows。`
- `若程序被安全软件以低完整性运行，首次启动无法创建 %TEMP%\.net 解压目录并退出；请把 exe 放在普通目录，或加入安全软件信任区。`

**隐私文案（`src/sections/privacy.html`，逐字）：**

标题 `隐私`；副标题 `无账号、无遥测，配置只留在本机。`

- `不登录` — `不要求登录，不保存账号 Cookie，不读取网易云客户端进程内存。`
- `只访问公开接口` — `仅访问网易云公开接口（music.163.com）用于搜索歌曲和获取歌词。`
- `更新检查不上传` — `检查更新时只访问 GitHub Releases API，不上传任何本机信息。`
- `数据留在本机` — `不上传遥测、不收集使用数据；配置与日志只保存在本机 %APPDATA%\FloatingLyrics\。`

**常见问题（`src/sections/faq.html`，10 问，`<summary>` 与答案逐字）：**

1. `需要管理员权限或安装 .NET 吗？` — `都不需要。发布产物是单个自包含 exe，.NET 运行时与全部依赖已内置。`
2. `为什么不直接读取网易云客户端？` — `通过 Windows 系统媒体控制（SMTC）读取播放状态，不注入客户端、不读进程内存、不接管播放控制。`
3. `支持其他播放器吗？` — `默认只跟随网易云音乐会话；可在设置中开启「跟随任意播放器」。任务栏小组件只跟随网易云音乐。`
4. `为什么 exe 有 190 多 MB？` — `单文件内含 .NET 运行时与全部依赖。发布版关闭单文件压缩，是因为实测开启压缩会多占约 55MB 私有内存。`
5. `歌词不同步怎么办？` — `默认按采样时刻自动同步歌词进度；如有偏差，可在设置里微调同步偏移（±5 秒）。`
6. `全屏看视频或玩游戏时歌词会消失吗？` — `无边框或窗口化全屏下歌词保持可见，并每秒重新压回置顶层。独占全屏（DirectX exclusive fullscreen）无法被普通窗口覆盖。`
7. `我的配置存在哪里？` — `配置保存在 %APPDATA%\FloatingLyrics\config.json，日志在同目录的 logs\ 下，全部只留在本机。`
8. `为什么有些歌没有逐字效果？` — `部分歌曲的逐字歌词需要登录才能获取；匿名获取不到时，会按句时长均匀分配每个字的出现时间。`
9. `首次启动失败，提示错误码 5？` — `程序被以低完整性（Low Integrity）方式运行，无法创建 %TEMP%\.net 解压目录。把 exe 放到普通目录运行，或将其加入安全软件信任区。`
10. `任务栏小组件不显示？` — `小组件只支持主显示器的水平任务栏；开始菜单或快速设置打开时会被系统层级遮挡，面板关闭后立即恢复。`

**更新日志（`src/sections/changelog.html`，6 条，日期与要点逐字）：**

标题 `更新日志`；副标题 `最近六个版本。`

- `2.3.1` · `2026-12-06` — `设置修复与体验调整：修复设置窗口最小化后无法从任务栏恢复；保存失败时明确提示原因；新增「检查更新」按钮与结果反馈；故障特效支持按组件多选；删除无效设置项。`
- `2.3.0` · `2026-12-06` — `性能与内存优化：播放时私有工作集平均从约 79MB 降至约 37.5MB（最大约 54MB），30 分钟长跑无增长；发布产物加入 SignPath.io 开源项目签名计划的代码签名。`
- `2.1.1` · `2026-12-05` — `发布产物改为真正的单文件：只有一个 FloatingLyrics.exe，.NET 运行时和全部依赖都已内置。`
- `2.1.0` · `2026-12-05` — `设置窗口重构为「舞台画布 + 检查器」：窗口内实时预览与桌面一致的歌词；顶栏新增歌曲胶囊与诊断浮层；新增自定义色板编辑器；改用 HandyControl，主题跟随系统。`
- `2.0.0` · `2026-12-04` — `新增音乐律动与故障特效：退场新增故障色差、故障切片、故障雪花，另加显示期故障抽动与常驻故障质感。`
- `1.4` · `渲染层重写` — `歌词不再走 WPF 视觉树，直接合成到 Win32 分层窗口；3D 透视歌词播放时内存约 80MB（1.3.x 约 300MB）。`

链接行：`在 GitHub 查看全部版本` → `{{releases}}`。

**`tools/check.py` 追加检查：**

- 必需 id：`top`、`playground`、`features`、`how`、`performance`、`start`、`privacy`、`faq`、`changelog`。
- 锚点完整性：所有 `href="#x"` 都能在文档中找到 `id="x"`。
- 必需字符串：`37.5 MB`、`193 MB`、`Windows 10 19041+`、`%APPDATA%\FloatingLyrics\config.json`、`MIT License`、`非官方项目`、`逐字散开`、`故障雪花`、`化作尘埃`、`2.3.1`、`2.3.0`、`2.1.1`、`2.1.0`、`2.0.0`、下载 URL。

**Steps:**

- [ ] **Step 1: 写失败的测试** — `tests/content.test.mjs`（`node:test`）：构建后读取 `dist/index.html`，断言上表 18 个功能标题、8 个原理步骤标题、10 个 FAQ 问题、6 条更新日志版本号、4 条隐私标题与 4 个关键数字（`37.5 MB`、`193 MB`、`300MB`、`79MB`）都逐字出现；断言 `#how` 含 8 个 `role="tab"` 按钮；断言 `#faq` 含 10 个 `<details>`。`tools/check.py` 追加上面两项检查。
- [ ] **Step 2: 追加失败的 e2e** — `#how` 点击第 3 个步骤按钮后对应说明可见；`#faq` 第一个 `<details>` 展开后答案可见；导航在滚动到 `#performance` 时对应链接带 `aria-current="true"`。
- [ ] **Step 3: 运行确认失败** — `npm test && npm run e2e`。Expected: 失败。
- [ ] **Step 4: 实现七个区块、样式与交互** — `sections.css` 提供区块通用样式（标题区、卡片网格、步骤列表、对比条、下载卡片、折叠面板、时间线）；`ui.js` 新增三个 init 函数并在 `ready` 回调里调用。`#how` 用 `role="tablist"` / `role="tab"` / `role="tabpanel"`，键盘左右方向键切换。模板追加 `/* @include-file:styles/sections.css */` 与七个 section include（顺序：`features`、`how`、`performance`、`start`、`privacy`、`faq`、`changelog`）。
- [ ] **Step 5: 运行检查、测试与 e2e** — `npm run check && npm test && npm run e2e`。Expected: 全部通过。
- [ ] **Step 6: 提交**

```bash
git add -A && git commit -m "feat(site): add feature, how-it-works, performance, download, privacy, faq and changelog sections"
```

---

### Task 6: 响应式、可访问性与发布准备

**Files:**
- Create: `src/styles/responsive.css`
- Modify: `src/styles/*.css`、`src/sections/*.html`、`src/js/*.js`（仅限响应式与无障碍所需的修正）
- Modify: `tests/e2e.py`（追加窄屏、超宽屏、减少动态效果、字体不可达、键盘焦点断言）
- Modify: `README.md`（补齐发布步骤与验收清单）
- Modify: `src/index.template.html`（追加 `/* @include-file:styles/responsive.css */`）

**Interfaces:**
- Consumes: Task 1–5 的全部产物。
- Produces: 桌面优先基础样式之上的响应式覆盖层；验收清单。

**响应式规则：**

- 1024px 及以下：首屏与演示台由双栏转单栏；功能网格降为两列。
- 768px 及以下：导航折叠为菜单按钮；功能网格降为两列；原理步骤列表改为纵向；控制面板在舞台下方整宽排列。
- 480px 及以下：功能网格单列；按钮整宽；字号与间距按令牌降一级。
- 2560px 及以上：容器保持最大宽度 1200px 居中，舞台与网格不拉伸变形。

**Steps:**

- [ ] **Step 1: 追加失败的 e2e** — 在 `tests/e2e.py` 中追加五组断言：
  - 390×844 视口：页面无横向滚动（`scrollWidth <= innerWidth`）；`#nav-toggle` 可见且点击后 `#nav-menu` 可见；首屏标题、下载按钮、舞台都在视口宽度内。
  - 2560×1440 视口：`.container` 的计算宽度不超过 1200px；无横向滚动。
  - `prefers-reduced-motion: reduce` 上下文：舞台内有 `.fl-line`，且不存在持续运行的动画（页面加载 2 秒后 `.fl-line` 数量不变）。
  - 拦截 `https://miaoda.feishu.cn/**` 使其失败：页面没有脚本错误（被拦截的字体请求本身产生的网络错误不计）；`<h1>` 可见且高度大于 0；`document.fonts.check('16px "Noto Sans SC"')` 为 false；无横向滚动。
  - 键盘：Tab 聚焦到导航第一个链接时 `document.activeElement` 是该链接，且有可见焦点样式（`outline-style` 不为 `none` 或 `box-shadow` 非 `none`）。
  - 截图存 `tests/artifacts/mobile.png`、`tests/artifacts/wide.png`。
- [ ] **Step 2: 运行确认失败** — `npm run e2e`。Expected: 至少一组失败。
- [ ] **Step 3: 实现响应式与无障碍修正** — `responsive.css` 按规则实现；修正 e2e 暴露的问题；模板追加 CSS include。不得为了通过测试而弱化断言。
- [ ] **Step 4: 运行全部检查** — `npm run check && npm test && npm run e2e`。Expected: 全部通过。
- [ ] **Step 5: 补 README 并提交** — `README.md` 增加「发布」与「验收清单」两节。

```bash
git add -A && git commit -m "feat(site): responsive layout, accessibility fixes and release checklist"
```

---

## 收尾检查（计划级）

所有任务完成后执行；每项都要对照 Expected，不满足则派发修复。

- [ ] `npm run check` — Expected: 退出码 0，无失败项。
- [ ] `npm test` — Expected: 全部测试通过，输出干净。
- [ ] `npm run e2e` — Expected: 退出码 0。
- [ ] `git status --porcelain` — Expected: 空（工作区干净）。
- [ ] `du -h dist/index.html` — Expected: 小于 20 MiB。
- [ ] `grep -c "position: fixed" dist/index.html` — Expected: 0。
- [ ] `grep -rn "site/" src docs/superpowers/plans/2026-12-15-official-site.md` — Expected: 无对仓库既有 `site/` 目录的引用。

## 自检记录

- 计划写作时的自检（规格覆盖、步骤粒度、签名一致性、Review Focus 落点、篇幅比例）已执行；本计划的代码块只包含必须逐字落地的文案、数据与契约，实现体由实现者编写。
- 用户已指定执行方式（SDD），因此不再询问执行方法。
