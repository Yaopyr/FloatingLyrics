# 设置窗口重构设计：HandyControl · 舞台画布 + 属性检查器

日期：2026-12-05
状态：待批准
取代：`docs/superpowers/specs/2026-12-04-wpfui-settings-refactor-design.md`（基于 WPF-UI 的 5 页卡片式设置）

## 1. 意图与背景

现状设置窗口是 WPF-UI 的 `FluentWindow` + `NavigationView` + 5 个页面，每页一堆 `CardControl`，每个数值项一行「滑块 + NumberBox + 单位」。使用上的问题：

- 调外观/动效时看不到效果。现有「实时预览」要手动开，而且渲染在桌面层，容易被别的窗口挡住或正好落在看不到的位置。
- 空间类参数（屏幕边距、歌词间距、同屏句数、最大宽度比例、显示器选择）只能靠想象。
- 诊断信息（当前歌曲、匹配状态、来源 ID、SMTC 指引）占了一整页，但平时只需要一行。
- 66 个设置项分散在 5 页，常用项和冷门项同级。

目标：把「调什么就看到什么」变成默认状态——窗口内常驻一个舞台画布实时渲染歌词；设置项按「外观 / 动效 / 系统」三段检查器组织；诊断收进顶栏胶囊；控件库从 WPF-UI 换成 HandyControl。

## 2. 目标 / 非目标 / 反目标

### 目标

- 窗口内实时预览歌词，走与桌面**同一条合成路径**（同一套样式、3D 透视、逐字弹出、退场、故障），改任何外观或动效项立即可见。
- 空间类参数在画布上可见：显示器拓扑、落点、边距/间距/最大宽度参考线。
- 66 个设置项一个不丢；冷门项折叠但可展开，折叠标题带状态摘要。
- 诊断信息常驻但只占一行，异常时才展开。
- 全部控件换成 HandyControl，移除 WPF-UI 依赖。
- 保持现有行为：自动保存（300ms 防抖）、热键显式保存、分范围恢复默认、二次确认、轻量通知。

### 非目标

- 不改配置模型的字段集合（自定义色板沿用已有的 `Appearance.CustomPalette`，只加数量上限）。
- 不重写歌词引擎、SMTC、渲染管线；画布只复用，不改造。
- 不做设置搜索、不做场景预设、不做界面主题设置项。
- 不做「按真实显示器全尺寸等比缩略后渲染歌词」（见 8.1 的取舍）。

### 反目标（做成这样算失败）

- 画布里的歌词和桌面上看起来不一样（字号、3D 姿态、描边、光晕、动画节奏任何一项不一致）。
- 常驻画布渲染把私有工作集推过 100MB 验收线，或打开设置窗口就影响桌面歌词层正常播放。
- 为了新界面破坏配置兼容性：已有的 `config.json` 必须照常加载。

## 3. 约束

- WPF / .NET 10 / x64 / Windows 10 19041+；窗口约 1000×700，最小 900×600。
- 控件库：HandyControl（NuGet 包 id `HandyControls`，3.5.x；XAML 命名空间 `https://handyorg.github.io/handycontrol`，前缀 `hc:`）。
- 界面主题跟随系统深/浅色，不新增主题配置项。
- 数值项统一「滑块 + 数字框 + 单位」。
- 恢复默认的作用域 = 该范围界面实际显示的条目白名单。
- 面向用户的文案用中文；代码注释与日志用英文。
- 配置字段变更必须同时更新 `AppConfig.Clone()` 与 `Normalize()`。
- 内存验收线：播放时私有工作集 ≤100MB（`tools/measure-memory.ps1`）。

## 4. 方案对比与选择

| 方向 | 组织逻辑 | 擅长 | 牺牲 |
|---|---|---|---|
| **A 舞台画布 + 属性检查器（选中）** | 左：显示器拓扑 + 实时渲染舞台；右：外观/动效/系统三段检查器；顶栏胶囊放诊断 | 所见即所得；空间参数可见；诊断不占版面 | 需要新增一条窗口内渲染路径；窗口变窄时检查器要滚动 |
| B 任务章节 + 单页渐进披露 | 一页四章（外观/动效/歌词源/系统），吸顶锚点 + 「展开更多」 | 路径最浅 | 66 项挤成一页超长滚动；折叠项变成二次导航反而更难找；窗口内预览条与桌面预览重复 |
| C 搜索优先 + 场景预设 | 搜索框过滤 + 场景预设 + 底部诊断状态条 | 定位快 | 「偏航角上限」「律动强度」这类名词用户搜不到；预设覆盖与「自动保存 + 分范围恢复默认」语义冲突 |

选 A 的理由：66 项里有 41 项是外观/动效参数，调这类参数唯一有效的反馈是立刻看到；空间类参数在画布上是可见图形；只有 3 个检查器标签、无卡片堆砌。B 的折叠让「藏起来但能调到」退化成「藏起来还要逐个展开」，C 的预设不可逆且名词不可搜。

## 5. 已定决策

| 编号 | 决策 |
|---|---|
| D1 | 采用方向 A |
| D2 | 画布做**真渲染**：复用 `LineCompositor` 输出到 `WriteableBitmap`，不走 WPF 视觉树 |
| D3 | 所有数值项都配数字输入框（滑块 + 数字框 + 单位） |
| D4 | 「系统」范围的恢复默认**包含**开机自动启动（会写 HKCU Run） |
| D5 | 主题跟随系统深/浅色，不新增配置项；用自建颜色令牌 + 覆盖 HandyControl 样式，降低库升级风险 |
| D6 | 新增自定义色板编辑 UI（增/删/改/排序，上限 16 色） |
| D7 | 恢复默认按界面范围白名单，共 5 个范围：外观 / 动效 / 布局 / 系统 / 歌词源 |
| D8 | 不做搜索框、不做场景预设 |
| D9 | 保留桌面「实时预览」按钮：画布常驻，桌面预览仍可手动开启，用来看真实尺寸与真实壁纸上的效果 |
| D10 | 移除 WPF-UI 包引用。已核实其使用范围为 `App.xaml`、`App.xaml.cs`、`Settings/` 目录，以及 `tests/FloatingLyrics.App.Tests/Settings/` 中通过 `NumericField` / `ColorField` 间接引用的测试 |
| D11 | 旧设置脚手架整体废弃重写：`SettingsPageProvider`、`SettingsPageBase`、5 个 Page、`Settings/Controls/NumericField`、`Settings/Controls/ColorField`、`HotkeyField` 等及其测试。不做「保留复用」，因为它们绑定 WPF-UI 的 `Page` / `NumberBox` / `ToggleSwitch` / `MessageBox` |
| D12 | 画布使用**独立的**字形缓存（4MB 预算），不与桌面层共享，不改 `OverlayManager` 的缓存与清理逻辑（依据见 8.2） |

## 6. 界面结构

```
┌────────────────────────────────────────────────────────────────────────────┐
│ ◈ FloatingLyrics  ♪ 晴天-周杰伦 · 已匹配 LRC+YRC ▾   [▶ 实时预览] [⋯]      │48
├─────────────────────────────────────────────┬──────────────────────────────┤
│ ┌ 显示器拓扑（真实比例，点击启用/停用）─────┐ │ [外观][动效][系统]    ↺本范围 │
│ │ ┌──────────────┐ ┌────────┐              │ │ ──────────────────────────── │
│ │ │ ▭ 主屏        │ │ ▭ 副屏 │              │ │ 字体与字号                   │
│ │ │  (落点示意框) │ └────────┘              │ │  字体      [Yu Gothic ▾]    │
│ │ └──────────────┘                         │ │  字号  ──●── [ 28 ] px      │
│ └─────────────────────────────────────────┘ │  字重      [中等 ▾]          │
│ ┌ 舞台（虚拟 1280×720 屏，等比缩放显示）──┐ │  透明度 ──●── [100] %        │
│ │                                         │ │  ...                        │
│ │        ♪ 示例歌词（真实合成）            │ │                             │
│ │                                         │ │ 颜色                        │
│ │                                         │ │  ...                        │
│ └─────────────────────────────────────────┘ │                             │
│ 布局  同屏 2 句 · 边距 0 px · 间距 0 px      │                             │
│       最大宽度 30% · ☑ 避免遮挡        ↺    │                             │
├─────────────────────────────────────────────┴──────────────────────────────┤
│ ✓ 已自动保存 12:04:33        v2.0.0 · .NET 10 · WPF · SMTC · %APPDATA%\…   │28
└────────────────────────────────────────────────────────────────────────────┘
```

- 顶栏 48px：应用名 + 歌曲胶囊（歌名/歌手/匹配状态/来源 ID，点开是诊断浮层）+「实时预览」开关 + `[⋯]` 菜单（打开配置目录、恢复默认设置、关于）。
- 左栏：显示器拓扑 + 舞台 + 布局参数行 + 布局范围恢复默认。
- 右栏：三段检查器，独立滚动；每个范围标题右侧有「恢复本范围默认」。
- 底栏 28px：自动保存状态 + 版本/技术栈/配置路径。
- 窗口缩到 900×600 时：左栏等比缩小，检查器宽度从 380 降到 340。

## 7. 信息架构与设置项映射

编号沿用设计讨论时的清单编号。

### 顶栏胶囊 + 诊断浮层（范围：歌词源）

| 项 | 说明 |
|---|---|
| 55 当前歌曲 | 歌名 + 歌手；无播放时「未检测到正在播放的歌曲」 |
| 57 匹配状态 | 一行状态文字；匹配中显示加载指示 |
| 58 来源 ID | 只读，可复制 |
| 56 重新匹配当前歌曲 | 主按钮，在浮层内 |
| 59 SMTC 指引 | 警告横幅，可关闭；仅在长时间检测不到网易云时出现在胶囊下方 |
| 24 同步偏移 | -5 ~ 5 s，滑块 + 数字框 + 单位 |

### 左栏：显示器拓扑 + 舞台 + 布局（范围：布局）

| 项 | 说明 |
|---|---|
| 51 显示器 | 拓扑图上点击启用/停用；全不选 = 全部显示器 |
| 20 同屏句数 | 1 ~ 5 句 |
| 21 屏幕边距 | 0 ~ 200 px |
| 22 歌词间距 | 0 ~ 100 px |
| 23 最大宽度比例 | 30 ~ 100 % |
| 43 避免歌词互相遮挡 | 开关 |

### 右栏检查器 · 外观（范围：外观）

| 分组 | 项 |
|---|---|
| 字体与字号 | 25 字体、1 字号、26 字重、2 整体透明度、29 大小随机方式、5 字号随机幅度 |
| 颜色 | 27 颜色模式、28 调色板、47 单色、49 自定义色板（新增编辑 UI） |
| 描边与光晕 | 33 启用描边、48 描边颜色、3 描边粗细、4 光晕强度、38 彩色光晕 |
| 歌词文本 | 30 拆分方式、34 翻译副行 |

### 右栏检查器 · 动效（范围：动效）

| 分组 | 项 |
|---|---|
| 入场效果 | 35 弹性缩放、36 旋转、37 飞入 |
| 退场效果 | 50 退场多选（9 项，至少保留一个）、9 旧句淡出时长 |
| 节奏 | 6 动画速度倍率、7 位置抖动、8 旋转抖动 |
| 音乐律动 | 39 音乐律动、10 律动强度 |
| 3D 透视（折叠） | 40 3D 透视、11 偏航角上限、12 俯仰角上限、13 滚转角上限、14 透视强度、31 透视方向 |
| 漂浮与抖动（折叠） | 32 漂浮晃动、15 漂浮幅度、16 漂浮速度、17 抖动幅度 |
| 故障特效（折叠） | 41 显示期故障抽动、42 常驻故障质感、18 故障强度、19 故障间隔 |

### 右栏检查器 · 系统（范围：系统）

| 分组 | 项 |
|---|---|
| 启动与窗口 | 45 开机自动启动、44 显示任务栏小组件、46 跟随任意播放器（实验性）、66 全屏置顶说明 |
| 全局热键 | 52 显示/隐藏歌词、53 暂停/恢复歌词、54 打开设置 + 「保存热键」+ 状态行 |
| 维护 | 60 打开配置目录、61 恢复默认设置（二次确认） |
| 关于 | 62 应用名/版本/配置路径/技术栈/隐私说明 |

### 窗口级

63 实时预览开关、64 轻量通知、65 分范围恢复默认、自动保存状态。

## 8. 舞台画布（核心新增）

### 8.1 组成与取舍

画布分两块：

1. **显示器拓扑**：按真实比例画所有显示器的 `Bounds`，标出主屏；点击切换该显示器是否启用（联动 `Layout.Monitors`）；在启用的显示器上画当前落点示意框（由 `PlacementEngine` 算出，只画矩形，不渲染文字）。
2. **舞台**：一个虚拟单屏，逻辑尺寸固定 **1280×720 物理像素**，歌词按 1:1 合成到离屏缓冲，再**整体等比缩放**绘制到画布区域。

为什么不用「真实显示器等比缩略 + 直接缩略渲染」：两块 1920 宽的屏并排后缩到约 600 DIP 宽，缩放系数约 0.16，28px 的字只剩 4–5px，完全看不清，无法判断字体、描边、光晕和 3D 姿态。1280×720 虚拟屏 + 整体缩放（约 0.55–0.6）能保证 28px 字缩到约 16px，仍然可读，同时布局参数按接近真实 1080p 屏的比例生效。

代价：缩放后细节（0.52px 描边、弱光晕）会变弱。所以保留桌面「实时预览」（D9）作为真实尺寸校验。

舞台上叠加的参考线（用 WPF 矢量元素画在图像之上，共用同一缩放系数）：工作区边框、屏幕边距框、最大宽度带、歌词间距标记。舞台底色用中性深色渐变（保证白字可见），不复制真实壁纸。

### 8.2 渲染路径

已核实的事实：

- `LineCompositor.Render(Span<byte> target, int stride, LineLayoutPlan plan, LineSample sample, double dpiScale, double surfaceOpacity, int offsetX = 0, int offsetY = 0)` 与 Win32 完全解耦，只写调用方给的缓冲；输出 top-down premultiplied BGRA32；**每次调用先清空整个目标缓冲**，只渲染一行。见 `src/FloatingLyrics.App/Overlay/Rendering/LineCompositor.cs:60-79`。
- 桌面层把 `sample.Opacity` 置 1、`surfaceOpacity` 传 1，样式透明度与退场淡出由 `Surface.Present(styleOpacity * exitOpacity, frameVersion)` 在 Win32 层施加。见 `src/FloatingLyrics.App/Overlay/Rendering/OverlayManager.Frames.cs:9-35`。画布没有 presenter，**必须自己施加**（把 `styleOpacity` 传进 `Render`，或合成后整体乘一次）。
- 字形由 `GlyphBitmapCache` 用 `RenderTargetBitmap` 以 Pbgra32 烘焙成原始 premultiplied 像素，按 `style.DpiScale` 计算像素尺寸。见 `src/FloatingLyrics.App/Overlay/GlyphBitmapCache.cs:91-138`。
- 布局入口 `LineLayoutBuilder.Build(...)`；3D 时走 `PerspectiveLayout.Resolve`，3D 平面按 2x DIP 构建再由 `PlaneToWindow` 缩回。见 `src/FloatingLyrics.App/Overlay/Rendering/LineLayoutBuilder.cs:49-75`、`:123-133`。
- 动画采样 `LineAnimationTimeline.Sample(now, deltaSeconds)` → `LineSample`，并维护 `HasActiveFrame` / `FrameVersion`。见 `src/FloatingLyrics.App/Overlay/Rendering/LineAnimationTimeline.cs:453-508`。
- 桌面预览现状：`OverlayManager.ShowPreview(text, translation)` 自建合成行并逐字每 120ms 弹出一个单元，用自己的 Win32 surface。见 `src/FloatingLyrics.App/Overlay/OverlayManager.cs:306-404`。
- 显示器：`MonitorService.GetMonitors()` 返回 `MonitorInfo(Id, Bounds, WorkArea, DpiScale, IsPrimary)`（物理像素），并有 `Changed` 事件。见 `src/FloatingLyrics.App/Overlay/MonitorService.cs:9-62`。

画布每帧流程：

1. 每一行（最多 `MaxVisibleLines` 行）：用虚拟屏（1280×720、`DpiScale = 1.0`）和当前配置构造 `LineStyle`，调 `LineLayoutBuilder.Build` 得到 `LineLayoutPlan`。
2. `timeline.Sample(now, dt)` 得到 `LineSample`。
3. `compositor.Render(scratch, scratchStride, plan, sample, dpiScale: 1.0, surfaceOpacity: styleOpacity, offsetX, offsetY)` 写进**该行专属的离屏缓冲**（因为 `Render` 会清空目标，不能直接写舞台缓冲）。
4. 把每行缓冲按 premultiplied source-over 合成进 1280×720 舞台缓冲。
5. 舞台缓冲整体等比缩放（双线性）写进 `WriteableBitmap`（`PixelFormats.Pbgra32`，stride = 宽 × 4，行序 top-down，与 `LineCompositor` 的假设一致），`AddDirtyRect` + `Unlock`。
6. `HasActiveFrame` / `FrameVersion` 为「无变化」时整帧跳过，不合成、不缩放。

实现时必须核对（不要凭猜）：

- `LineLayoutBuilder.Build`、`OverlayManager.Prepare`、`PlacementEngine`、`LineStyleFactory` 的完整签名，以及能否脱离 `OverlayManager` 的内部状态独立调用。
- `LineSample` / `GlyphFrame` / `LineLayoutPlan` 的可见性（App 内可直接用 internal）。
- 字形缓存：**已定为画布独立缓存，不与桌面层共享**。依据：`GlyphStyle` 把 `DpiScale` 计入缓存 key（`src/FloatingLyrics.App/Overlay/GlyphStyle.cs:8-17`），画布用 1.0、桌面用真实显示器 DPI（1.25/1.5），条目本就不相同，共享没有去重收益；而缓存是 App 级单例、默认预算只有 8MB LRU（`src/FloatingLyrics.App/Overlay/GlyphBitmapCache.cs:16`），画布条目会挤掉桌面正在播放的字形；且 `OverlayManager.ClearIdleGlyphCache()`（`OverlayManager.cs:428-444`）与字体变更时的整库清理会连带清掉画布字形。画布缓存预算 4MB，窗口关闭时释放。**不修改 `OverlayManager` 的缓存与清理逻辑。**
- 退场「尘埃」效果目前走 `OverlayManager` 的粒子路径（`TryRenderDust`），能否复用；不能复用时画布跳过 dust，其余退场效果照常演示。
- `WriteableBitmap` 的 stride 与行序实测。

### 8.3 调度与生命周期

- 画布用设置窗口自己拥有的 16ms `DispatcherTimer`，只在窗口可见且未最小化时运行；全部在 UI 线程。
- **不触碰** `OverlayManager` 的帧时钟、surface 与预览行；画布是一条独立管线，只读配置与显示器信息。
- 画布循环播放 3 句示例歌词（每句约 8 秒），第 2 句带翻译副行：逐字弹出 → 停留 → 用当前启用的退场效果中随机一种退场 → 下一句。配置变更时立即重建行（等价于现有 `RefreshStyle` / `RebuildPreview` 的语义）。
- 画布的随机源用固定种子（复用现有 `FL_DETERMINISTIC_SEED` 机制），避免每次改设置歌词落点乱跳。
- 窗口关闭/隐藏时停表、释放缓冲、清空画布专用字形缓存。

### 8.4 内存与性能

- 舞台缓冲 1280×720×4 ≈ 3.7MB；每行离屏缓冲复用一份（最坏同尺寸）；画布 `WriteableBitmap` 约 0.75MB；画布字形缓存预算 4MB。总量可接受。
- 每帧多一次整幅缩放（92 万像素双线性）；仅窗口打开时运行。
- 画布与桌面歌词层同在 UI 线程，所以必须有节流与验收标准：
  - 画布帧率上限 **30fps（32ms tick）**；`HasActiveFrame` / `FrameVersion` 无变化时整帧跳过，不合成不缩放。
  - 单帧 UI 线程耗时目标 **≤8ms**（最多 5 行 `Render` + 逐行 source-over + 缩放）；超出时下一帧降级为只合成变化最大的行。
  - 验收：设置窗口打开并停留时，桌面歌词动画**不得出现可感知卡顿**；`pwsh -File tools/measure-memory.ps1 -Minutes 10` 在「设置窗口关闭」与「设置窗口打开并停留」两种状态下私有工作集均 ≤100MB。

## 9. 检查器

- 三段切换用分段控件（`hc:TabControl` 隐藏 TabStrip 或 `hc:ButtonGroup`），不用左侧导航。
- 每个范围标题右侧「恢复本范围默认」。
- 行模板：标签列固定 176，滑块列 `*`，数字框 96，单位 36；行高 28，组内行距 8，分组间 16。
- 说明文字 12px 次要色，紧贴标签下方，不占整行。
- 折叠组（3D 透视 / 漂浮与抖动 / 故障特效）默认收起，标题右侧显示状态摘要（如「已开启 · 6 项」「单字 · 5 px」「已关闭」）。
- 开关关闭时子项整行 45% 透明度且不可聚焦，行尾显示「需开启「X」」。

## 10. 顶栏胶囊与诊断

- 胶囊一行：歌名 · 歌手 · 匹配状态点。点击展开浮层：来源 ID、匹配状态全文、「重新匹配当前歌曲」主按钮、同步偏移。
- 长时间检测不到网易云时，胶囊下方出现可关闭的警告横幅（SMTC 指引全文）。
- `[⋯]` 菜单：打开配置目录、恢复默认设置（二次确认）、关于。
- 底栏：自动保存状态（「正在保存…」→「✓ 已自动保存 HH:mm:ss」，失败转红并常驻到下次成功）+ 版本/技术栈/配置路径。

## 11. 视觉语言

| 令牌 | 深色 | 浅色 |
|---|---|---|
| 窗口底 / 面板 / 描边 | `#1B1B1F` / `#242429` / `#33333A` | `#F6F7F9` / `#FFFFFF` / `#E3E5EA` |
| 主文本 / 次文本 / 禁用 | `#E8E8EC` / `#9A9AA5` / `#6A6A75` | `#1A1C20` / `#5F6672` / `#A0A6B0` |
| 强调（选中、滑块、焦点环） | `#6E9BFF` | `#3B6FE0` |
| 成功 / 警告 / 错误 | `#3FBF7F` / `#E0A030` / `#E5484D` | `#1F9D55` / `#B7791F` / `#D93A3A` |

- 字号：窗口标题 15/600，区块标题 13/600，行标签 12/400，数值 12/600（等宽数字），辅助与提示 11（最小值）。
- 圆角：窗口 8，分组容器 6，控件 4，色块 3。
- 间距阶梯 4/8/12/16/24。
- 强调色只用于：主按钮、开关开启、滑块填充、选中态、焦点环（2px）。警告横幅 = 警告色 12% 底 + 左侧 3px 竖条。
- 主题切换：自建 Light/Dark 令牌字典 + 覆盖 HandyControl 样式；监听系统主题变化（替换现有的 `Wpf.Ui.Appearance.ApplicationThemeManager.ApplySystemTheme()` 与 `SystemThemeWatcher`）。

## 12. HandyControl 控件映射

### 结论来源

控件可用性 spike 已完成：`FloatingLyrics.App.csproj` 引入 `HandyControls 3.5.2`（程序集 `HandyControl 3.5.2.0`，`lib/net8.0/HandyControl.dll`），在 `net10.0-windows10.0.19041.0` + x64 下编译通过。结论来自对**实际还原程序集**的反射枚举（`HandyControl.Controls` 命名空间的公开类型）与主题资源字典（`HandyControl.Themes.Theme.ControlsResources`）的枚举，并由 `tests/FloatingLyrics.App.Tests/Settings/HandyControlAvailabilityTests.cs` 的断言锁定。本节即定稿，后续所有 UI 任务以本节为准；升级包版本时必须重跑该测试。

### 存在（走 `hc:` 控件）

| 界面元素 | 控件 | 关键属性 / API（已核实） |
|---|---|---|
| 窗口外壳 | `hc:Window` | `ShowNonClientArea` / `NonClientAreaHeight` / `NonClientAreaContent` / `NonClientAreaBackground` / `ShowTitle` / `TitleAlignment` / `ShowIcon` / `ShowMinButton` / `ShowMaxButton` / `ShowCloseButton` / `SystemBackdropType` / `IsFullScreen` |
| 三段切换 | `hc:TabControl`（配 `hc:TabItem`）或 `hc:ButtonGroup` | `TabControl`：`TabItemHeight` / `TabItemWidth` / `IsTabFillEnabled` / `IsScrollable` / `IsAnimationEnabled`；`ButtonGroup`：`Orientation` / `Layout` |
| 数字框 | `hc:NumericUpDown` | `Value`（`double`）/ `Minimum` / `Maximum` / `Increment`（均 `double`）/ `DecimalPlaces`（`int?`）/ `ValueFormat`（`string`）/ `IsReadOnly`；事件 `ValueChanged` 的处理器类型是 `EventHandler<HandyControl.Data.FunctionEventArgs<double>>`——`FunctionEventArgs<T>` 派生自 `RoutedEventArgs`，唯一数据属性是 `Info`（无 `OldValue` / `NewValue`） |
| 下拉 | `hc:ComboBox` | `AutoComplete` / `SearchFunc` / `CaretBrush` / `SelectionBrush` / `SelectionTextBrush` |
| 文本框 | `hc:TextBox` | 继承原生 `TextBox`，自身无新增属性；占位符与清除按钮走附加属性 `hc:InfoElement.Placeholder` / `InfoElement.ShowClearButton`（另有 `InfoElement.Necessary` / `RegexPattern` / `Symbol` / `IsReadOnly`） |
| 颜色选择 | `hc:ColorPicker` | `SelectedBrush`（`SolidColorBrush`）/ `CanDispose` |
| 分组容器 | `hc:Card` | `Header` / `HeaderTemplate` / `Footer` / `FooterTemplate` |
| 分隔线 | `hc:Divider` | `Content` / `Orientation` / `LineStroke` / `LineStrokeThickness` / `LineStrokeDashArray` |
| 徽标 / 标签 | `hc:Badge`、`hc:Tag` | `Badge`：`Text` / `Value` / `Maximum` / `Status` / `ShowBadge` / `BadgeMargin`；`Tag`：`Header` / `HasHeader` / `IsSelected` / `Selectable` / `ShowCloseButton` |
| 加载指示 | `hc:LoadingCircle` / `hc:LoadingLine` / `hc:LoadingIndicator` | `LoadingBase`（Circle/Line 的基类）：`IsRunning` / `DotCount` / `DotDiameter` / `DotSpeed` / `DotInterval` / `DotDelayTime` / `DotBorderBrush` / `DotBorderThickness`；`LoadingIndicator`：`IsActive` / `SpeedRatio` |
| 二次确认 | `hc:Dialog` | 静态 `Dialog.Show(content, token)` / `Dialog.Show(token)` / `Dialog.Close(token)` / `Dialog.Register(token, element)` / `Dialog.Unregister(...)`；实例 `MaskBrush` / `IsClosed`；附加属性 `Dialog.Token` / `Dialog.MaskCanClose` |
| 轻量通知 | `hc:Notification` 或 `hc:Growl` | `Notification.Show(content, showAnimation, staysOpen)`（`ShowAnimation`：`None` / `HorizontalMove` / `VerticalMove` / `Fade`）；`Growl.Info/Success/Warning/Error/Fatal(message, token)` 与对应 `*Global(...)`、`Growl.Register(token, panel)`；`GrowlInfo`：`Message` / `Type` / `Icon` / `ShowDateTime` / `WaitTime` / `StaysOpen` / `ShowCloseButton` / `Token` |
| 按钮组 / 菜单 | `hc:ButtonGroup`、`hc:SplitButton`、`hc:ContextMenuButton` | `SplitButton`：`DropDownContent` / `IsDropDownOpen` / `HitMode` / `MaxDropDownHeight` |

### 不存在（走兜底）

| 界面元素 | 原计划 | 定稿 |
|---|---|---|
| 滑块 | `hc:Slider` | **无 `hc:Slider` 类型**。用原生 `Slider` + HandyControl 主题隐式样式（`Theme.ControlsResources` 中键为 `System.Windows.Controls.Slider` 的 `Style`，目标类型即原生 `Slider`） |
| 开关（switch 形态） | `hc:ToggleSwitch` / `hc:ToggleButton` | **两者都不存在**。用原生 `ToggleButton` + 主题样式键 `ToggleButtonSwitch`（另有 `ToggleButtonSwitch.Small`，目标类型是 `System.Windows.Controls.Primitives.ToggleButton`）。枚举到的样式里没有以 `System.Windows.Controls.Primitives.ToggleButton` 为键的隐式样式，必须显式写 `Style="{StaticResource ToggleButtonSwitch}"` |
| 多选 chip | `hc:ToggleButton`（chip 样式） | 同上：原生 `ToggleButton` + 主题样式键（`ToggleButtonCustom` / `ToggleButtonIcon*` 等），或 `hc:ToggleBlock`（主题有 `ToggleBlockBaseStyle` / `ToggleBlockIcon`） |
| 分段控件 | `hc:Segmented` | **无 `Segmented`**。用 `hc:TabControl`（三段切换）或 `hc:ButtonGroup` + 选中态 |
| 图标 | `hc:PackIcon` | **无 `PackIcon`**。`Path` + `StreamGeometry`，配合附加属性 `hc:IconElement.Geometry` / `IconElement.Width` / `IconElement.Height`（主题另有 `PathBaseStyle` 等 Path 样式） |
| 警告横幅 | 无对应控件 | **无 `Alert`**。`hc:Card` + 左侧 3px 色条 + 图标 + 文本（保持原兜底） |
| 轻量 toast | `hc:Toast` | **无 `Toast`**。用 `hc:Notification` 或 `hc:Growl`（见上表），不需要「底栏内联文字 + 淡出」兜底 |
| 提示气泡 | `hc:ToolTip` | **无 `hc:ToolTip` 类型**。默认用原生 `ToolTip`（主题有隐式样式 + `ToolTipBaseStyle`）；需要更丰富气泡时用 `hc:Poptip`（附加属性 `Poptip.Content` / `Placement` / `IsOpen` / `Delay` / `HitMode`）或 `hc:TipElement`（`Placement` / `StringFormat` / `Visibility`） |
| 折叠 | `hc:Expander` | **无 `hc:Expander` 类型**。原生 `Expander` + HandyControl 主题样式（与原计划一致） |
| 按钮 | `hc:Button` | **无 `hc:Button` 类型**。原生 `Button` + 主题样式（主题有 `ButtonIcon` / `ButtonIconCircular` 等键）；需要下拉菜单时用 `hc:SplitButton` / `hc:ContextMenuButton` |
| 主题跟随系统 | `hc:Theme` / `ThemeManager` 是否有系统跟随开关 | **有**：`HandyControl.Themes.ThemeManager` 提供 `Current.UsingSystemTheme` / `UsingWindowsAppTheme` / `ApplicationTheme`（`Light` / `Dark`）/ `ActualApplicationTheme` / 静态 `GetSystemTheme(bool)` / `ActualThemeChangedEvent`。D5 仍按「自建颜色令牌 + 覆盖 HandyControl 样式」执行，主题同步可借上述 API |

## 13. 交互细节

- **自动保存**：修改即生效，300ms 防抖落盘；底栏显示状态，不逐行提示。仅「保存热键 / 重新匹配 / 恢复默认 / 打开配置目录」发约 2 秒的轻量通知（成功绿点、错误红点）。
- **数值校验**：`NumericUpDown` 用 `Minimum` / `Maximum` / `Increment` / `DecimalPlaces` 钳制，越界自动回夹。颜色非法时输入框红框 + 下方 11px 红字「请输入 #RRGGBB 格式的颜色值」，该值不落盘、沿用旧值，失焦回滚；点色块直接写值并清除错误。
- **联动禁用**：子项 `IsEnabled` 绑父开关；禁用时 45% 透明度、不可聚焦、行尾提示原因。适用：描边三项、律动强度、调色板（单色模式下禁用）、单色输入（仅单色模式启用）、3D 透视子项、故障强度与间隔。
- **退场至少一个**：仅剩 1 个已选 chip 时保持选中且禁止取消，悬停提示「至少保留一个退场效果」；未选项仍可点。
- **自定义色板**（调色板 = 自定义 时出现）：色块行，每块 20×20、圆角 3；拖拽排序；悬停出「×」删除；点击原地展开为「色块 + `#RRGGBB` 文本框 + 12 个预设色」；末尾虚线「+」块添加；上限 16 色（到上限时「+」禁用并提示）。空列表显示「自定义色板为空，将回退为霓虹色板」+「+ 添加颜色」；允许删到空。
- **热键**：点击进入捕获态（描边变强调色，提示「按下组合键，Esc 取消」）；只按修饰键提示「还需一个按键」；留空显示「未设置」；有改动才高亮「保存热键」；冲突时保留原热键并红字提示；保存后状态行显示「已保存」。
- **二次确认**：统一模态对话框 + 遮罩。范围级文案「将只恢复「X」设置为默认值，确定继续吗？」，全局文案「将恢复全部设置为默认值，确定继续吗？」；默认焦点在「取消」，确认按钮用危险色。
- **滚动**：只有检查器滚动；舞台与拓扑不滚；最小宽度下不出现横向滚动；折叠组展开不改变窗口尺寸；字体下拉用虚拟化列表。
- **实时预览（桌面）**：顶栏开关，开启后桌面歌词层循环播放示例句，文案切换为「停止预览」；画布始终常驻，不受此开关影响。

## 14. 恢复默认作用域（白名单）

| 范围 | 恢复的字段 |
|---|---|
| 外观 | `Appearance.*` 全部；`Lyrics.SplitMode`；`Lyrics.ShowTranslation`；`Animation.ColorGlow` |
| 动效 | `Animation.*` 除 `ColorGlow` |
| 布局 | `Layout.*` 全部 |
| 系统 | `System.AutoStart`；`System.ToggleHotkey`；`System.PauseHotkey`；`System.SettingsHotkey`；`System.ShowTaskbarWidget`；`System.FollowAnyPlayer` |
| 歌词源 | `Lyrics.SyncOffsetSeconds` |

现有的 `SettingsResetScopes` 已是白名单思路，但作用域按旧页面划分，需按上表重写。注意「彩色光晕」在配置里属于 `Animation`，界面归到外观范围。

## 15. 配置模型与兼容

- 不新增配置字段。自定义色板沿用 `Appearance.CustomPalette`（`List<string>`，`Normalize()` 已做 hex 校验与去重）。
- 唯一模型改动：`Normalize()` 对 `CustomPalette` 截断到前 16 项，保证配置文件有界。`Clone()` 已复制该列表，无需改。
- 旧 `config.json` 必须照常加载；不迁移、不重命名任何已有字段。

## 16. 留给实现者

- **首个任务必须是控件可用性 spike**（见 §12）：还原包、复核控件、验证 net10 兼容性。
- 5 个范围的具体控件搭建顺序、拆分方式（先画布管线还是先检查器）、测试策略。
- HandyControl 主题字典与自建令牌的合并方式。
- 舞台参考线用矢量元素还是烘焙进缓冲。
- 是否给舞台加「定格」开关（暂停动画看单帧）。

## 17. 待确认问题

若不反对，实现按以下默认取值推进：

1. **舞台虚拟屏尺寸**：1280×720 + 整体缩放（默认）。备选是 1:1 显示并允许平移。
2. **尘埃退场**：能复用 `OverlayManager` 的粒子实现就演示；不能则画布跳过 dust，其余退场效果照常。
3. **字形缓存**：独立 4MB 预算（已定，见 D12）。
4. **舞台底色**：中性深色渐变，保证白字可见。
5. **舞台定格开关**：先不做，看实现成本再决定。
6. **HandyControl 版本**：锁定 NuGet 上的 3.5.2；若 spike 发现与 master 差异导致缺控件，按 §12 兜底表处理，不升级到预览版。
