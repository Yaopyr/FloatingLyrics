# FloatingLyrics 官网设计（从零开始）

- 日期：2026-12-15
- 状态：已批准
- 批准方式：用户指定「使用 SDD 工作流、从零开始做官网」。方向性提问（视觉方向 / 语言范围 / 演示深度）未获回复，按推荐默认执行：**深色霓虹舞台 / 中文单页 / 可调演示台**。这三项在实现前可随时推翻，见 §11。

## 1. 意图与背景

FloatingLyrics 目前通过 GitHub Releases 分发，README 面向开发者与已安装用户。缺少一个能在十秒内回答三个问题的页面：**它是什么、看起来怎样、怎么装**。

官网面向普通 Windows 用户：他们不认识 SMTC、YRC、DIB，只关心「桌面上的歌词好不好看、会不会拖慢电脑、装起来麻不麻烦、我的数据会不会被上传」。同时保留一部分给开源社区的入口（源码、许可、更新日志）。

用户的明确约束：

- **从零开始设计**。不得参考仓库 `site/` 目录、既有线上站点及其设计文档（`docs/superpowers/specs/2026-12-06-floatinglyrics-website-design.md` 与同名 plan）。实现者不得打开这些文件，也不得联网检索 FloatingLyrics 官网。
- 演示与文案必须忠于产品真实行为与源码事实。

## 2. 目标 / 非目标 / 反目标

### 目标

1. 首屏五秒内说清产品是什么，并直接看到效果：实时运行的歌词舞台。
2. 提供可调演示台：访客能切换产品真实支持的开关，改动立即反映到舞台（与产品「改什么就看到什么」的设置体验一致）。
3. 给出可信的下载路径：版本、文件大小、系统要求、首次启动行为、已知限制。
4. 用源码事实解释原理与性能：数据流、内存数字及其取舍。
5. 完整说明隐私边界与非官方声明。

### 非目标

- 不做多语言、不做账号、不做评论、不接入任何分析或统计脚本。
- 不做后端、不做服务端渲染；纯静态单文件。
- 不复刻桌面设置窗口的 66 个设置项，只做演示台（覆盖最能体现产品差异的项）。
- 不嵌入真实歌曲歌词，不嵌入真实应用截图（本环境为 Linux，无法运行 Windows 应用；全部用浏览器内的近似模拟，并如实标注）。

### 反目标（做成这样算失败）

- 文案出现与源码或发布说明不符的事实：版本号、内存数字、下载方式、默认开关状态。
- 演示行为与产品不一致：切分规则、退场/故障组件名称与数量、默认配置。
- 窄屏（≤390px）下首屏错位、溢出或无法阅读。
- 页面依赖外链 JS/CSS 框架，或在 `file://` 下因本地相对资源而失效。

## 3. 约束

- **交付物**：`dist/index.html` 单文件，CSS/JS 全部内联；无框架、无构建依赖、无 base64 内嵌图片。
- 顶部导航吸顶使用 `position: sticky`，不使用 `position: fixed`。
- `flex` / `grid` 容器中的文字用 `<span>` 包裹。
- 外部资源仅允许：字体镜像 `https://miaoda.feishu.cn/fonts/css2?...`、本计划给出的图标 URL、以及指向 github.com 的普通链接。
- 面向用户的文案为简体中文；代码注释与日志用英文（与项目一致）。
- 舞台动画帧率上限 60 FPS；离屏暂停；不在主线程做逐像素合成。

## 4. 方案取舍

| 方案 | 取舍 | 结论 |
| --- | --- | --- |
| A. 直接手写单个 `index.html` | 交付简单；但每个任务都改同一文件，任务边界与评审面不清，逻辑无法单测 | 放弃 |
| B. 多文件源码 + 构建脚本内联成单文件 | 任务边界清晰、纯逻辑可单测、交付仍是单文件；多一个构建脚本 | **采用** |
| C. 引入静态站点生成器或前端框架 | 违反「无框架、无构建依赖」；离线环境装依赖不可靠 | 放弃 |
| D. Canvas 逐像素合成（复刻 DIB 管线） | 观感最接近产品；但实现成本高、文字不可访问、缩放模糊 | 放弃，改用 DOM + CSS 3D 变换 |

## 5. 信息架构

单页，自上而下：

1. `#top` 首屏：标题、副标题、下载与源码入口、四个关键数字、歌词舞台（展示预设）。
2. `#playground` 演示台：舞台（产品默认配置）+ 控制面板（外观 / 动效 / 系统三组）+ 任务栏小组件模拟。
3. `#features` 功能全景：Bento 网格，18 项功能。
4. `#how` 工作原理：八步数据流，可点选查看说明。
5. `#performance` 性能与内存：关键数字、对比条、三条工程说明、一条取舍。
6. `#start` 快速开始与下载：三步、系统要求、下载按钮、已知限制。
7. `#privacy` 隐私：四条边界。
8. `#faq` 常见问题：十问折叠面板。
9. `#changelog` 更新日志：时间线。
10. 页脚：非官方声明、许可、链接、演示说明。

导航锚点：`演示 / 功能 / 原理 / 性能 / 下载 / 常见问题`，外加 GitHub 图标链接与下载按钮。

## 6. 视觉方向

深色霓虹舞台：近黑底色，歌词自身是唯一的高饱和光源。

### 设计令牌（`src/styles/tokens.css`，实现者逐字采用）

- 颜色：`--bg #05060b`、`--bg-2 #0a0c14`、`--surface #10131d`、`--surface-2 #161a27`、`--line rgba(255,255,255,.08)`、`--line-strong rgba(255,255,255,.16)`、`--text #eef1f8`、`--text-2 #aab2c5`、`--text-3 #6f7890`。
- 霓虹强调色取自产品「霓虹」预设色板：`--cyan #4FE3FF`、`--pink #FF5CD6`、`--violet #B57CFF`、`--green #66FFB2`、`--yellow #FFE45C`；`--brand` 等于 `--cyan`。
- 字体（系统字体优先，镜像字体兜底）：`--font-sans: "PingFang SC", "Microsoft YaHei", "Noto Sans SC", "Segoe UI", system-ui, sans-serif`；`--font-display: var(--font-sans)`；`--font-mono: "JetBrains Mono", ui-monospace, "SFMono-Regular", Menlo, Consolas, monospace`；舞台歌词 `--font-lyric: "Microsoft YaHei", "PingFang SC", "Noto Sans SC", sans-serif`。
- 字体镜像实测只提供 Noto Sans SC 400 与 JetBrains Mono 400（Sora 等拉丁展示字体不可用），因此正文与标题走系统字体以获得真实字重；数字、版本号与路径用等宽字体。
- 字号：12 / 14 / 16 / 18 / 22 / 28 / 40，标题 `clamp(36px, 5vw, 64px)`。
- 间距：4 / 8 / 12 / 16 / 24 / 32 / 48 / 64 / 96。
- 圆角：8 / 12 / 16 / 24 / 999。
- 容器：最大宽度 1200px，左右内边距 `clamp(16px, 4vw, 32px)`。

### 断点

1024px（首屏与演示台由双栏转单栏）、768px（导航折叠为菜单按钮、网格降列）、480px（紧凑排版）。

## 7. 演示台设计

### 7.1 虚拟显示器

舞台是一块 1280×720 的虚拟显示器，用 CSS `transform: scale()` 整体缩放到容器宽度，容器保持 16:9。舞台内所有坐标、字号均为虚拟像素。

演示台为了让 28 DIP 的默认字号在小舞台里可读，按 2 倍比例取值：默认字号 56（范围 36–120）。同样出于观感，演示的边距 24、间距 16、最大宽度比例 0.6，字体用系统中文字体（产品默认 Yu Gothic）；**其余默认值与产品一致**（见 §8 事实表）。这四项与首屏的展示预设都在界面上如实标注。

### 7.2 引擎（纯逻辑，`src/js/lyric-engine.js`）

确定性：所有随机来自可设种子的 `createRng(seed)`，同种子同输入必得同输出。

- `splitUnits(text)`：复刻 `LyricUnitSplitter`——CJK 按字，拉丁按词，撇号与连字符并入词内，其余标点单独成单元，每个单元带 `spaceBefore`。
- `distributeTiming(units, startMs, endMs)`：无逐字时间时按句时长均匀铺开。
- `wrapRows(units, maxWidthPx, measure)`：超宽换行，最多两行且尽量均衡。
- `rowOffsets(rowCount, rng)`：每行随机左右错开，上限 32，两行之间至少错开 24。
- `pose3d(rng, opts)`：随机偏航 / 俯仰 / 滚转，绕随机透视中心。
- `fontSizes(basePx, mode, variation, rng, unitCount)`：关闭 / 整句随机 / 逐字随机。
- `placeLine(rects, bounds, opts, rng)`：工作区内随机落点，避让已占用矩形，永不越界。
- `pickExitEffect(selected, rng)`：从多选退场效果中随机取一种。
- `glitchBurst(rng, intervalSeconds)`：下一次抽动的时刻与持续时间（0.12–0.2 秒）。
- `sampleLine(line, tMs, config)`：纯时间函数，输出每个单元的缩放、旋转、位移、透明度与整行状态（入场、漂浮、抖动、退场、故障抽动、律动）。

### 7.3 舞台渲染（`src/js/stage.js`）

DOM + CSS 3D：每句一个绝对定位的行元素，承载 `perspective() rotateX rotateY rotateZ` 与随机 `transform-origin`；每个单元一个 `<span>`，逐帧写入 transform 与 opacity。描边用 `-webkit-text-stroke` + `paint-order: stroke fill`，描边宽度 = 字号 × 0.52 ÷ 28。

退场与故障是**行为等价的近似**，不是逐像素复刻：故障切片用「按行内条带对单元施加水平错位」表达，故障雪花用噪点遮罩加闪烁表达。

循环：60 FPS 封顶的 `requestAnimationFrame`；离屏（IntersectionObserver）暂停；`prefers-reduced-motion` 下改为静态排布一屏歌词，不播放动画。

### 7.4 控制面板（`src/js/controls.js`）

三组，与产品检查器同名：**外观**（颜色模式、色板、字号、描边、光晕、随机字号）、**动效**（3D 透视、入场四项、运动模式与漂浮幅度、退场九项多选、故障抽动与间隔、常驻故障质感、音乐律动与强度）、**系统**（同屏句数、显示翻译、重置为默认）。控件为原生 `button` / `input`，键盘可达；改动立即写入舞台配置。

### 7.5 任务栏小组件模拟

演示台舞台底部有一条模拟任务栏，小组件位于通知区域左侧：封面、上一曲、播放 / 暂停、下一曲、只读进度。按钮控制演示播放器的播放、暂停与切句。界面标注「小组件只跟随网易云音乐会话，歌词层本身不接管播放」。

## 8. 事实表（文案的唯一来源）

实现者只能使用下表中的事实，逐字使用数字、版本号与链接。

| 项 | 值 | 来源 |
| --- | --- | --- |
| 当前版本 | 2.3.1（2026-12-06 发布） | Releases |
| 下载 | `https://github.com/Yaopyr/FloatingLyrics/releases/download/v2.3.1/FloatingLyrics.exe`，193 MB | Releases 资产 |
| 最新版页 | `https://github.com/Yaopyr/FloatingLyrics/releases/latest` | GitHub |
| 仓库 / Issues | `https://github.com/Yaopyr/FloatingLyrics` / `.../issues` | AboutInfo.cs |
| 许可 | MIT，Copyright (c) 2026 Yaopyr | LICENSE |
| 系统要求 | Windows 10 19041+ 或 Windows 11，x64；官方网易云音乐客户端；从源码构建需要 .NET 10 SDK | README |
| 下载形态 | 单文件 exe，无需安装 .NET 运行时；首次启动把原生运行时解压到 `%TEMP%\.net`，之后复用 | 2.1.1 发布说明 |
| 内存（2.3.0） | 设置窗口关闭、正常播放时，私有工作集平均约 37.5MB（最大约 54MB），30 分钟长跑无增长；优化前约 79MB | 2.3.0 发布说明 |
| 内存（1.4） | 3D 透视歌词播放时约 80MB（1.3.x 约 300MB），CPU 低于 1.3.x | README |
| 体积取舍 | 关闭单文件压缩，exe 约 190MB；开启压缩会多占约 55MB 私有内存 | README / CLAUDE.md |
| 技术栈 | .NET 10 · WPF · SMTC；设置界面 HandyControl；渲染为 Win32 分层窗口 32bpp DIB 软件合成；音频采集为 WASAPI 回环 | CLAUDE.md / csproj |
| 轮询与帧率 | SMTC 500ms 轮询；共享 16ms 帧时钟（60 FPS 封顶） | CLAUDE.md |
| 歌词来源 | YRC（逐字）优先，LRC（逐句）回退；歌词缓存 30 天；匿名取不到逐字时按句时长均匀分配 | README / CLAUDE.md |
| 时钟 | 以 SMTC 样本为锚点自由运行，漂移超过 1.5 秒时重新对齐 | CLAUDE.md |
| 设置项 | 66 项；外观 / 动效 / 系统三段检查器 + 舞台画布实时预览；300ms 防抖自动保存；分范围恢复默认 | 设置重构设计 / CLAUDE.md |
| 热键 | 显示 / 隐藏歌词、暂停 / 恢复歌词、打开设置；默认不启用 | README |
| 配置与日志 | `%APPDATA%\FloatingLyrics\config.json`、`%APPDATA%\FloatingLyrics\logs\` | README |
| 隐私 | 不登录、不保存 Cookie、不读客户端进程内存；只访问网易云公开接口（music.163.com）；检查更新只访问 GitHub Releases API；无遥测 | README / AboutInfo.cs |
| 已知限制 | 全屏置顶仅支持无边框 / 窗口化全屏；小组件只支持主显示器水平任务栏；部分逐字歌词需登录；仅 Windows；歌词层不接管播放 | README |
| 低完整性 | 被以低完整性运行时首次启动无法创建 `%TEMP%\.net` 解压目录并退出；放到普通目录或加入信任区 | 2.3.1 发布说明 |
| 声明 | 非官方项目，与网易云音乐没有关联；歌词来自公开接口，仅供个人学习与桌面美化使用 | README |
| 代码签名 | 2.3.0 起由 SignPath.io 提供（SignPath Foundation 开源项目签名计划） | 2.3.0 发布说明 |

### 产品默认配置（演示台默认值的基准）

外观：字体 Yu Gothic、字重 Medium、字号 28、颜色模式 单色 `#FFFFFF`、色板 霓虹、描边开 `#0000FF` 粗细 0.52、光晕 0、随机字号 整句 幅度 0.2、不透明度 1。
动效：入场四项全开（弹性缩放 / 旋转翻转 / 随机飞入 / 彩色光晕）、速度倍率 1.2、位置随机偏移 3、角度随机倾斜 5、3D 透视开（偏航 30 / 俯仰 20 / 滚转 15 / 强度 1）、漂浮幅度 5、漂浮速度 1.2、抖动 0、运动模式 逐字、退场多选 [逐字散开, 逐字反向, 化作尘埃]、音乐律动关（强度 0.1）、显示期故障抽动关（间隔 7 秒）、常驻故障质感关（强度 0.5）。
布局：同屏句数 2、边距 0、间距 0、最大宽度比例 0.3、避免遮挡开。
歌词：显示翻译关、同步偏移 0。
系统：跟随任意播放器关、开机自启关、任务栏小组件开、三个热键默认空。

### 预设色板

- 霓虹：`#4FE3FF #FF5CD6 #B57CFF #66FFB2 #FFE45C`
- 糖果：`#FF8FC7 #FFC470 #9BE564 #6BD5FF #C49BFF`
- 冷光：`#6EC6FF #7FE7C4 #9C9BFF #B2F0FF #8AB4F8`
- 暖阳：`#FFB067 #FF7A7A #FFD166 #FF9E80 #FFC2A1`

## 9. 技术架构

```text
floatinglyrics-site/
  docs/superpowers/{specs,plans}/   设计文档与实施计划
  src/
    index.template.html             页面骨架与 include 顺序
    brand.json                      图标 URL 等构建期常量
    styles/                         tokens / base / nav / hero / stage / playground / sections / responsive
    sections/                       nav / hero / playground / features / how / performance / start / privacy / faq / changelog / footer
    js/                             ui / lyric-engine / demo-data / stage / controls
  tools/build.py                    include 内联 → dist/index.html
  tools/check.py                    产物静态检查
  tests/*.test.mjs                  node --test：引擎、舞台、控件、内容与构建产物
  tests/e2e.py                      Playwright：控制台无报错、桌面与窄屏布局
  assets/                           应用图标（PNG，构建不内联）
  dist/index.html                   交付物
```

- **构建契约**：`src/index.template.html` 中每个 `<!-- @include-file:相对路径 -->`（HTML）或 `/* @include-file:相对路径 */`（CSS/JS）独占一行；`tools/build.py` 按出现顺序把该行替换为 `src/` 下对应文件的原文。构建后不得残留 include 标记；任何被 include 的 JS 不得包含 `</script`。
- **命名空间**：每个 JS 文件是 IIFE，只向 `globalThis.FL` 挂载自己的命名空间（`FL.ui` / `FL.engine` / `FL.data` / `FL.stage` / `FL.controls`），因此在 Node 里可直接 `import` 后测试，在浏览器里按顺序拼接即可。
- **测试命令**：`npm run build`、`npm run check`（构建 + 静态检查）、`npm test`（node:test）、`npm run e2e`（Playwright）。

## 10. 留给实现者的空间

- 各区块的具体排版与微交互（在不违反 §6 令牌与 §5 结构的前提下）。
- 舞台内壁纸与任务栏的具体画法。
- 演示歌词的逐句时轴（歌词文本由计划给定，时轴由实现者排）。
- 引擎内部算法实现（只受 §7.2 的签名与测试约束）。

## 11. 可推翻的决定

以下由我代用户决定，用户随时可否决：

1. 视觉方向：深色霓虹舞台。
2. 语言与范围：中文单页。
3. 演示深度：可调演示台。
4. 首屏舞台使用展示预设（随机霓虹色 + 光晕 + 音乐律动），演示台使用产品默认配置；两者都在界面上标注。
5. 图标使用项目自带应用图标。
6. 演示歌词为原创示例。
