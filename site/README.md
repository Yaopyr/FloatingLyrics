# FloatingLyrics 官网（从零构建）

FloatingLyrics 的中文单页官网：首屏实时歌词舞台、可调演示台、任务栏小组件模拟，以及原理 / 性能 / 下载 / 隐私 / 常见问题 / 更新日志。交付物是**单个文件** `dist/index.html`，CSS 与 JS 全部内联，无框架、无 npm 依赖。

## 四个命令

| 命令 | 作用 |
| --- | --- |
| `npm run build` | 运行 `python3 tools/build.py`，把 `src/` 内联成 `dist/index.html` |
| `npm run check` | 构建后运行 `python3 tools/check.py dist/index.html`（静态检查） |
| `npm test` | 运行 `node --test tests/*.test.mjs`（构建契约与纯逻辑单测） |
| `npm run e2e` | 运行 `python3 tests/e2e.py`（Playwright + Chromium） |

环境：Node 22、Python 3.12；端到端检查需要 Playwright 与 Chromium（可执行路径取环境变量 `CHROMIUM_PATH`，默认 `/usr/local/bin/chromium`）。

## 目录结构

```text
src/
  index.template.html   页面骨架与 include 顺序
  brand.json            图标 URL、仓库链接、版本号等构建期常量
  styles/               tokens / base / nav / stage / hero / playground / sections / responsive（层叠顺序即 include 顺序）
  sections/             nav / hero / playground / … / footer 的 HTML 片段
  js/                   ui / lyric-engine / demo-data / stage / controls（每个文件是 IIFE，只挂载到 globalThis.FL）
tools/build.py          include 内联 + 占位符替换 → dist/index.html
tools/check.py          产物静态检查
tests/*.test.mjs        node:test 单测
tests/e2e.py            Playwright 端到端检查
assets/                 应用图标（PNG，构建不内联）
dist/index.html         交付物（被 .gitignore 忽略）
```

## 构建契约

- `src/index.template.html` 中每个 include 标记**独占一行**：
  - HTML：`<!-- @include-file:相对路径 -->`
  - CSS / JS：`/* @include-file:相对路径 */`
  - 路径相对 `src/`；`tools/build.py` 按出现顺序把整行替换为目标文件原文。
- 占位符：源码写 `{{key}}`，构建时用 `src/brand.json` 的同名键替换；产物中不得残留 `{{`。
- 追加协议：后续任务把新的 include 行追加在模板注释行之后、已有追加行之下（按任务顺序排在末尾）；`responsive.css` 必须排在 CSS include 的最后。
- 构建在以下情况以非零退出码失败并打印原因：include 目标缺失、被 include 的 JS 含 `</script`、`src/brand.json` 缺键、产物残留 include 标记或 `{{`。
- `tools/check.py` 检查：语言 / 标题 / 描述 / viewport、无 include 标记与占位符、无本地相对资源与 `http://`、资源主机白名单（`miaoda.feishu.cn`、`media.doubao.com`、`github.com`）、无 `data:` URI 与 base64、无 `position: fixed`、所有 `<img>` 有非空 `alt`、文件不超过 20 MiB。

## 发布

```bash
npm run check && npm test && npm run e2e
cd dist && lark-cli apps +deploy --file-path ./index.html
```

1. `npm run check`：构建并做静态检查，必须退出码 0（产物不得含 include 标记、占位符、`data:` URI、`position: fixed`，且不超过 20 MiB）。
2. `npm test`：构建契约与纯逻辑单测，必须全部通过。
3. `npm run e2e`：Playwright + Chromium；需要 Playwright 与 Chromium，路径可用 `CHROMIUM_PATH` 指定。截图落在 `tests/artifacts/`（`desktop.png`、`playground.png`、`mobile.png`、`wide.png`）。
4. 换版本时只改 `src/brand.json`（`version`、`download` 等）：文案里的版本号与链接、`tools/check.py` 的下载 URL 校验、`tests/build.test.mjs` 与 `tests/content.test.mjs` 的断言都从这一个文件读取，仓库里没有第二份副本。`tools/check.py` 不带回退常量，`src/brand.json` 缺失或没有 `download` 时 `npm run check` 直接失败。
5. 部署的只有 `dist/index.html` 一个文件；`dist/` 与 `tests/artifacts/` 都被 `.gitignore` 忽略，不提交。

## 验收清单

| 验收点 | 由谁钉住 |
| --- | --- |
| 窄屏 390×844 无横向滚动，导航折叠为菜单按钮并可开合，首屏标题 / 下载按钮 / 舞台都在视口内 | `npm run e2e`：`check_mobile` |
| 超宽屏 2560×1440 容器保持 1200px 且居中，舞台与网格不被拉伸 | `npm run e2e`：`check_wide` |
| 1024 / 768 / 480 / 2560 四条断点规则逐条成立，导航左右内边距对称 | `npm run e2e`：`check_breakpoints`（390–2560 共 11 个宽度） |
| 正文对比度不低于 4.5:1（大字号 3:1） | `npm run e2e`：`check_breakpoints` 内的整页对比度审计 |
| 「减少动态效果」下舞台显示静态歌词、页面不空白 | `npm run e2e`：`check_reduced_motion`、`check_playground_reduced_motion`、`check_narrow_reduced_motion` |
| 字体镜像不可达时回退系统字体、布局不塌、无脚本错误 | `npm run e2e`：`check_font_unreachable` |
| 键盘可达且有可见焦点 | `npm run e2e`：`check_keyboard` |
| 长时间播放后离场歌词节点被回收 | `npm run e2e`：`check_hero`（三轮循环扫描） |
| 快速连点 / 拖动控件后舞台不崩溃、不出现重复行 | `npm run e2e`：`check_playground` |
| 单文件、无外部脚本 / 样式、主机白名单、`<img>` 均有 `alt` | `npm run check` |
| 构建契约与纯逻辑（引擎、舞台、控制面板、文案逐字） | `npm test` |

## 约定（简报逐字清单之外的登记）

- 导航容器是 `<nav id="nav-menu" aria-label="主导航">`；菜单按钮 `#nav-toggle` 带 `aria-expanded` 与 `aria-controls="nav-menu"`，Escape 关闭并把焦点还给按钮。
- `FL.controls.createControls(container, stageController)` 返回 `{ destroy }`（没有可绑定的控件时返回 `null`）；`data-control="<id>"` 只挂在唯一一个元素上，e2e 逐项断言「每个 id 恰好一个宿主」。
- 页脚样式在 `src/styles/base.css`（`.footer` / `.footer-inner` / `.footer-note` / `.footer-license` / `.footer-links`）。
- 设计令牌名以 `src/styles/tokens.css` 为准；`--text-3` 在 `--bg-2` 上 4.43:1、在 `--surface` 上 4.21:1，只用于装饰、禁用态或大字号，不得用作这两类底色上的正文。
- `src/styles/responsive.css` 是最后一个 CSS include，是桌面优先基础样式之上的响应式覆盖层；组件文件里的内边距微调保留在各自文件里。
- `tests/e2e.py` 的默认上下文把字体镜像固定为空样式表（`main()` 的守卫要求「样式表固定数 = 默认上下文数、字体文件请求数 = 0」）；「字体不可达」是另一个独立上下文，用一段声明了 `@font-face` 的最小 CSS 加 `route.abort()`，不计入该守卫。图标主机 `media.doubao.com` 不固定，加载失败按真实回归处理。

## 约束

- 本官网**从零设计**：不得打开或参考仓库 `site/` 目录、既有线上站点及其设计文档（`docs/superpowers/specs/2026-12-06-floatinglyrics-website-design.md`、`docs/superpowers/plans/2026-12-06-floatinglyrics-website.md`），也不得联网检索 FloatingLyrics 官网。
- 产品事实只能来自实施计划各任务给出的文案，逐字使用数字、版本号、链接与组件名称。
- 不修改 `assets/` 下的图标文件。
