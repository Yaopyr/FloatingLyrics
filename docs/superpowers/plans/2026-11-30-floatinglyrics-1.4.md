# FloatingLyrics 1.4 实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 把歌词覆盖层从 WPF 视觉树改为自绘合成，运行内存压到 100MB 以下；同时按 WinUI3/Fluent 风格重建设置界面。

**Architecture:** 去掉 `Viewport2DVisual3D` 与每行 WPF 视觉树，改为「不可变布局计划 + 纯时间函数 + 逐字形四边形投影 + BGRA 软件合成 + 单个 `Image` 透明窗口」。字形仍由 WPF 烘焙保证观感；透视沿用现有 `Matrix3D`；设置界面保持 WPF，用 Fluent 令牌与自绘控件重建外壳与页面。

**Tech Stack:** .NET 10 / WPF / C# 13 / xUnit / unsafe pixel loops

**Spec:** `docs/superpowers/specs/2026-11-30-floatinglyrics-1.4-design.md`

## Global Constraints

- 目标框架 `net10.0-windows10.0.19041.0`，`x64`，WPF，单文件自包含 exe。
- 内存验收：默认 2 句、任务栏小组件开、单显示器、125% DPI、三种退场全开，连续播放 10 分钟，任务管理器「内存」每 5 秒采样均 ≤100MB。
- 视觉：布局、字形、动画曲线、时长、取值范围不得变化；允许亚像素抗锯齿差异。
- CPU：播放 60 秒平均不高于 1.3.20（同配置同机器）。
- 设置窗口关闭即销毁；下次打开重建。
- 发布版必须保持单个自包含 exe；关闭单文件压缩。
- 现有 163+ 测试必须继续通过。
- 提交使用 Conventional Commits；每个 Task 独立提交。
- 新代码注释沿用现有代码库风格（英文）；用户可见文案保持中文。

## Review Focus

- 超长歌词 + `maxWidthRatio` 缩放：窗口必须容纳缩放后的整行，不能裁切或溢出屏幕。（Task 3 测试）
- 125%/150%/200% DPI 与多显示器 DPI 变化：合成缓冲、窗口像素尺寸与字形采样必须一一对应。（Task 5 测试）
- 播放中 seek / 重同步：已显示字形不得重播，`animate=false` 必须直接落终态。（Task 4 测试）
- 全屏隐藏/恢复、暂停/恢复：漂浮与抖动时钟暂停且不跳变。（Task 4 测试）
- 尘埃退场与新行入场重叠：复用缓冲不得读到上一行的残影。（Task 7 测试 + 手工验证）

---

### Task 1: 渲染可行性原型（Spike）

**Files:**
- Create: `tools/FloatingLyrics.RenderProbe/FloatingLyrics.RenderProbe.csproj`
- Create: `tools/FloatingLyrics.RenderProbe/Program.cs`
- Create: `tools/FloatingLyrics.RenderProbe/ProbeCompositor.cs`

**Interfaces:**
- Produces: 内存 / CPU / 帧耗时实测数字，写入设计文档 §5.8 的「实测结果」小节（Task 1 Step 6）。
- 该原型不进入产品代码，不参与发布。

- [ ] **Step 1: 创建探针项目**

`FloatingLyrics.RenderProbe.csproj`：`WinExe`、`net10.0-windows`、`UseWPF=true`、`AllowUnsafeBlocks=true`，不引用主项目。

- [ ] **Step 2: 实现两个透明窗口 + 逐字形投影合成**

每个窗口 1200×300 DIP、`AllowsTransparency=true`、`WindowStyle=None`、`Opacity=0.01`（不可见但真实渲染）。每个窗口 20 个 2x 字形位图（用 `RenderTargetBitmap` 烘焙 28 号「Yu Gothic」文本），按 `M34 = -1/distance`、偏航 20°、俯仰 5° 的 `Matrix3D` 投影到目标四边形，逐像素双线性采样 + Alpha 混合，60fps 写入 `WriteableBitmap`。

- [ ] **Step 3: 输出指标**

每秒打印：`PrivateMemorySize64`、`WorkingSet64`、`Process.TotalProcessorTime` 增量、最近 60 帧平均合成耗时。

- [ ] **Step 4: 运行并记录**

Run: `dotnet run -c Release --project tools/FloatingLyrics.RenderProbe`
Expected: 连续输出 ≥30 行采样；稳态私有内存 ≤85MB，两窗整帧合成 ≤3ms。

- [ ] **Step 5: 决策门**

若达标：继续 Task 2。若未达标：停止，把实测数字汇报给用户，重新选择（Win32 分层窗口或调整目标）。

- [ ] **Step 6: 把结果写回设计文档并提交**

在设计文档 §5.8 末尾追加「实测结果」：日期、机器、私有内存、工作集、帧耗时、CPU；同时记录未达标项与结论。

```bash
git add tools/FloatingLyrics.RenderProbe docs/superpowers/specs/2026-11-30-floatinglyrics-1.4-design.md
git commit -m "chore(probe): measure custom overlay compositor memory and frame cost"
```

---

### Task 2: App 测试工程与缓动对齐

**Files:**
- Create: `tests/FloatingLyrics.App.Tests/FloatingLyrics.App.Tests.csproj`
- Create: `tests/FloatingLyrics.App.Tests/Overlay/EasingTests.cs`
- Create: `src/FloatingLyrics.App/Overlay/Rendering/WpfEasing.cs`
- Modify: `FloatingLyrics.sln`

**Interfaces:**
- Produces:
  - `WpfEasing.QuadraticOut(double t) -> double`
  - `WpfEasing.CubicOut(double t) -> double`
  - `WpfEasing.BackOut(double t, double amplitude) -> double`
  - 三个函数对 `t ∈ [0,1]` 与 WPF `QuadraticEase/CubicEase/BackEase(EaseOut)` 的 `Ease()` 误差 <1e-9。

- [ ] **Step 1: 写失败测试**

`EasingTests`：对 `t = 0, 0.13, 0.37, 0.5, 0.81, 1`，断言 `WpfEasing.QuadraticOut(t)` 等于 `new QuadraticEase { EasingMode = EasingMode.EaseOut }.Ease(t)`；Cubic、Back(0.45) 同理。另断言 `t=0 → 0`、`t=1 → 1`。

- [ ] **Step 2: 创建测试工程并确认失败**

工程：`net10.0-windows`、`UseWPF=true`、`AllowUnsafeBlocks=true`，引用 `FloatingLyrics.App`；包：`Microsoft.NET.Test.Sdk 17.14.1`、`xunit 2.9.3`、`xunit.runner.visualstudio 3.1.4`、`Xunit.StaFact 1.2.69`。`dotnet sln add` 加入解决方案。

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter EasingTests`
Expected: 编译失败（`WpfEasing` 不存在）。

- [ ] **Step 3: 实现缓动函数**

标准 EaseOut 公式；`BackOut(t, a) = 1 + (a + 1) * pow(t - 1, 3) + a * pow(t - 1, 2)`，若与 WPF 采样不一致，以测试打印的 WPF 值为准修正。

- [ ] **Step 4: 运行测试**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter EasingTests`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add tests/FloatingLyrics.App.Tests src/FloatingLyrics.App/Overlay/Rendering/WpfEasing.cs FloatingLyrics.sln
git commit -m "test(overlay): add app test project and easing parity coverage"
```

---

### Task 3: 不可变布局计划

**Files:**
- Create: `src/FloatingLyrics.App/Overlay/Rendering/LineLayoutPlan.cs`
- Create: `src/FloatingLyrics.App/Overlay/Rendering/LineLayoutBuilder.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineLayoutTests.cs`

**Interfaces:**
- Produces:
  - `record GlyphPlacement(int UnitIndex, BitmapSource Bitmap, double Left, double Top, double RestingRotation)`
  - `record LineLayoutPlan(IReadOnlyList<GlyphPlacement> Glyphs, BitmapSource? Translation, double TranslationLeft, double TranslationTop, double TranslationOpacity, double LayoutWidth, double LayoutHeight, double PlaneWidth, double PlaneHeight, double PlaneMarginX, double PlaneMarginY, double TextureScale, Matrix3D PlaneToWindow, Size ContentSize)`
  - `static LineLayoutBuilder.Build(LyricLine line, LineStyle style, GlyphBitmapCache cache, AnimationSettings animation, TranslationStyle? translation, TextMeasurer measurer, Random random, bool motionAllowed) -> LineLayoutPlan`
- 布局算法从 `LyricLineVisual` 构造函数（`src/FloatingLyrics.App/Overlay/LyricLineVisual.cs:155-470`）逐行迁移：advance、空格、jitter、margin、content bounds、投影、`PlaneToWindow`。

- [ ] **Step 1: 写失败测试**

`LineLayoutTests`：
- 两字中文 + 无空格：`Glyphs.Count == 2`，第二个 `Left` 等于第一个 `Left + 第一个位图逻辑宽度`。
- `motionAllowed=false` 时 `PlaneMarginX == 0 && PlaneMarginY == 0`（2D），`TextureScale == 1`。
- `animation.Perspective3D=true` 时 `TextureScale == 2`，`PlaneWidth == LayoutWidth + 2 * PlaneMarginX`。
- 24 字长行：`ContentSize.Width * dpi` 不超过按现有 `maxWidthRatio` 缩放前的估算值（测试按布局自身的 `PlaneToWindow` 断言内容四角落在 `[0, ContentSize]` 内）。
- `translation != null` 时，翻译比正文更宽的情况下 `ContentSize.Width` 覆盖翻译宽度。
- 透视投影下：四角经 `PlaneToWindow` 后全部落在 `ContentSize` 内（含 safety 边距）。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter LineLayoutTests`
Expected: FAIL（类型不存在）。

- [ ] **Step 3: 实现布局计划与构建器**

按迁移算法生成 `LineLayoutPlan`；`PlaneToWindow` 由现有 `safety` 偏移、`PerspectiveProjection.CreateMatrix`、`1/TextureScale` 与投影包围盒平移组合而成。不要把 WPF 元素塞进计划；只保留 `BitmapSource` 与数值。

- [ ] **Step 4: 运行测试**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter LineLayoutTests`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/Rendering tests/FloatingLyrics.App.Tests/Overlay/LineLayoutTests.cs
git commit -m "feat(overlay): extract immutable line layout plan"
```

---

### Task 4: 动画时间线

**Files:**
- Create: `src/FloatingLyrics.App/Overlay/Rendering/LineAnimationTimeline.cs`
- Create: `src/FloatingLyrics.App/Overlay/Rendering/LineSample.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs`

**Interfaces:**
- Produces:
  - `readonly record struct GlyphFrame(double Scale, double Rotation, double OffsetX, double OffsetY, double Opacity, bool Visible)`
  - `record LineSample(GlyphFrame[] Glyphs, double LineOffsetX, double LineOffsetY, double LineRotation, double LineScale, double Opacity, double TranslationOpacity)`
  - `class LineAnimationTimeline`：
    - 构造 `(LineLayoutPlan plan, AnimationSettings settings, bool motionAllowed, int seed)`
    - `void Pop(int unitIndex, bool animate, TimeSpan now)`
    - `void ShowTranslation(TimeSpan now)`
    - `void SetMotionEnabled(bool enabled)`
    - `void BeginExit(ExitEffect effect, int durationMs, TimeSpan now)`
    - `LineSample Sample(TimeSpan now, double deltaSeconds)`
    - `bool ExitCompleted(TimeSpan now)`
- 动画参数与缓动沿用设计文档 §5.4 表格；漂浮/抖动沿用 `LyricLineVisual.ApplyMotionFrame` 的正弦与「单帧最多 60ms」语义。

- [ ] **Step 1: 写失败测试**

- Pop：`now=0` 时 `Opacity==0`；`now=duration` 时 `Opacity==1 && Scale==1`；`animate=false` 时 `now=0` 即终态。
- 重复 Pop 已显示的 `unitIndex`：不改变该字形状态（模拟 seek 重播保护）。
- 运动暂停：`SetMotionEnabled(false)` 后 `Sample` 的 `LineOffsetX` 保持不变；恢复后从暂停位置继续，不跳变。
- 60ms 上限：传入 `deltaSeconds=0.5` 时，相位推进不超过按 0.06s 计算的位移。
- 退场：fade 在 `durationMs` 后 `Opacity==0 && ExitCompleted`；shrink 结束时 `LineScale≈0.15`；floatUp 位移为 `-48 * TextureScale`。
- 翻译：`ShowTranslation` 后 300ms `TranslationOpacity == 期望值`。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter LineAnimationTimelineTests`
Expected: FAIL。

- [ ] **Step 3: 实现时间线**

每个字形的 Pop 记录 `(kind, startTime, duration, random params)`，`Sample` 用 `WpfEasing` 求值；漂浮/抖动按 `deltaSeconds` 累加相位；退场按 `ExitEffect` 分支。禁止使用 WPF Storyboard / Animatable。

- [ ] **Step 4: 运行测试**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter LineAnimationTimelineTests`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/Rendering tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs
git commit -m "feat(overlay): add pure line animation timeline"
```

---

### Task 5: 逐字形投影与软件合成器

**Files:**
- Create: `src/FloatingLyrics.App/Overlay/Rendering/LineCompositor.cs`
- Create: `src/FloatingLyrics.App/Overlay/Rendering/GlyphQuad.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineCompositorTests.cs`
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`（`AllowUnsafeBlocks`）

**Interfaces:**
- Produces:
  - `class LineCompositor(int pixelWidth, int pixelHeight)`：`byte[] Pixels`、`void Clear()`、`void Render(LineLayoutPlan plan, LineSample sample, double dpiScale, double surfaceOpacity)`
  - `static GlyphQuad.Project(in Matrix3D planeToWindow, Rect glyphBounds, GlyphFrame frame, Size layoutSize, LineSample line, double dpiScale) -> (Point[] Corners, double Opacity)`
- 合成规则：预乘 BGRA；字形本地变换（绕字形中心缩放/旋转 + 位移）→ 行级变换（绕布局中心旋转/缩放 + 位移）→ `PlaneToWindow` → `dpiScale`；逐像素逆映射 + 双线性采样 + source-over。

- [ ] **Step 1: 写失败测试**

- 单位矩阵、1x 位图（4×4 纯白不透明）落在目标 (0,0)：输出缓冲对应像素为白色且 Alpha 正确。
- `dpiScale=2`：同样 4×4 位图输出 8×8 区域，四角采样正确。
- 50% 透明度白色叠在黑底：输出约为 (128,128,128)。
- 目标四边形完全在缓冲外：不抛异常且不写像素。
- 缩放 2 倍 + 旋转 90° 的四角坐标符合预期（整数断言，容差 1e-6）。
- 全透明位图：整块缓冲保持清零。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter LineCompositorTests`
Expected: FAIL。

- [ ] **Step 3: 实现投影与合成**

轴对齐（无旋转、无透视）时走整数缩放快速路径；其余用逆四边形映射。`unsafe` 指针循环集中在 `LineCompositor`；`Clear()` 只在整行重绘时调用。

- [ ] **Step 4: 运行测试**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter LineCompositorTests`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/Rendering src/FloatingLyrics.App/FloatingLyrics.App.csproj tests/FloatingLyrics.App.Tests/Overlay/LineCompositorTests.cs
git commit -m "feat(overlay): add glyph quad projection and software compositor"
```

---

### Task 6: 渲染面、帧时钟与集成（静态 + 弹出 + 运动）

阶段 0 实测：Win32 分层窗口 43MB vs WPF 透明窗口 105MB。本任务按 Win32 实施，不保留 WPF 窗口路径。

**Files:**
- Create: `src/FloatingLyrics.App/Overlay/Rendering/LineRenderSurface.cs`
- Create: `src/FloatingLyrics.App/Overlay/Rendering/Win32LayerPresenter.cs`
- Create: `src/FloatingLyrics.App/Overlay/Rendering/OverlayFrameClock.cs`
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs`（含 `FL_DETERMINISTIC_SEED` 时给 `_random` 播种）
- Delete: `src/FloatingLyrics.App/Overlay/LyricLineWindow.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineRenderSurfaceTests.cs`

**Interfaces:**
- Produces:
  - `interface ILayerPresenter : IDisposable`：`void Present(byte[] pixels, int width, int height, PixelRect bounds, double opacity)`
  - `class LineRenderSurface : IDisposable`：构造 `(Size contentDip, double dpi, ILayerPresenter presenter)`；`int PixelWidth`、`int PixelHeight`、`void Submit(byte[] pixels, double opacity)`、`void PlaceAt(PixelRect rect)`、`void Show()`、`void Hide()`、`void Close()`；不暴露 WPF `Window`。
  - `class Win32LayerPresenter : ILayerPresenter`：`CreateWindowEx`（`WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_NOREDIRECTIONBITMAP`）+ top-down 32bpp DIB + `UpdateLayeredWindow(ULW_ALPHA)`。
  - `class OverlayFrameClock : IDisposable`：`event Action<TimeSpan, double>? Tick`、`void Start()`、`void Stop()`、`bool IsRunning`。
- Consumes：Task 3 的 `LineLayoutBuilder`、Task 4 的 `LineAnimationTimeline`、Task 5 的 `LineCompositor`。

- [ ] **Step 1: 写失败测试**

`LineRenderSurfaceTests`（用假的 `ILayerPresenter`，不需要 STA）：
- 构造 200×100 DIP、dpi=2：`PixelWidth==400 && PixelHeight==200`。
- `Submit` 把同一数组、像素尺寸与 `PlaceAt` 传入的 `PixelRect`、以及透明度原样交给 presenter。
- `Dispose` 调用 presenter 的 `Dispose` 恰好一次。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter LineRenderSurfaceTests`
Expected: FAIL。

- [ ] **Step 3: 实现渲染面与时钟**

`LineRenderSurface` 只负责尺寸、位置、可见性与提交转发；`Win32LayerPresenter` 负责窗口创建、扩展样式、DIB section、`UpdateLayeredWindow` 与销毁。窗口像素尺寸 = 内容 DIP × dpi（向上取整）。`OverlayFrameClock` 用 16ms `DispatcherTimer`（`DispatcherPriority.Render`），所有行共享；无可见行时停止。

- [ ] **Step 4: 改造 OverlayManager**

`VisibleLine` 持有 `LineRenderSurface + LineLayoutPlan + LineAnimationTimeline + LineCompositor`；`ShowLine/ShowUnit/HideLine/Rebuild/Preview` 改为调用新管线。退场暂时统一走 fade（Task 7 补齐其余效果）；尘埃在 Task 7 前不触发。`ApplyMotion` 改为 `timeline.SetMotionEnabled`。窗口定位沿用 `PlacementEngine` 与 `PixelRect`。

- [ ] **Step 5: 构建并跑全部测试**

Run: `dotnet build -c Release` 与 `dotnet test`
Expected: 0 错误；现有与新增测试全部通过。

- [ ] **Step 6: 手工验证窗口可见性**

启动 `artifacts/publish/FloatingLyrics.exe` 对应新构建，确认歌词显示、逐字弹出、漂浮、拖动设置滑杆后重建、全屏隐藏正常；确认任务管理器内存明显低于 1.3.20。

- [ ] **Step 7: 提交**

```bash
git add src/FloatingLyrics.App/Overlay tests/FloatingLyrics.App.Tests/Overlay/LineRenderSurfaceTests.cs
git commit -m "feat(overlay): render lyric lines through the software compositor"
```

---

### Task 7: 退场效果与尘埃，删除旧视觉树

**Files:**
- Create: `src/FloatingLyrics.App/Overlay/Rendering/DustExit.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineAnimationTimeline.cs`
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs`
- Delete: `src/FloatingLyrics.App/Overlay/LyricLineVisual.cs`
- Delete: `src/FloatingLyrics.App/Overlay/AnimationCatalog.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/DustExitTests.cs`

**Interfaces:**
- Produces:
  - `sealed class DustExit : IDisposable`：`static DustExit Create(byte[] frame, int width, int height, double dpr, int marginPixels, int seed)`；`void Render(double elapsedSeconds, byte[] target, int targetWidth, int targetHeight)`；`bool Completed(double elapsedSeconds)`。
- `LineAnimationTimeline` 补齐 scatter / reversePerCharacter / floatUp / shrink / dust 的 per-glyph 变换与时间。

- [ ] **Step 1: 写失败测试**

`DustExitTests`：
- 4×4 全不透明红块 + margin 2：粒子数 >0，输出缓冲总像素数等于 `(4+4)×(4+4)`。
- `elapsed=0` 时输出包含部分原始颜色；`elapsed=3.0` 时输出全透明。
- 全透明输入：不产生粒子，输出保持全透明且不抛异常。
- 粒子源坐标全部落在输入缓冲范围内（随机 100 次抽样）。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter DustExitTests`
Expected: FAIL。

- [ ] **Step 3: 实现尘埃退场**

从当前合成帧取快照；粒子切块、速度、加速度、透明度公式沿用 `LyricLineVisual` 现有实现；缓冲全局复用一块（`OverlayManager` 持有），同时只允许一个尘埃退场，其余退场排队按 fade 执行。

- [ ] **Step 4: 接入其余退场**

按设计文档 §5.4 表格实现 scatter（逐字随机位移/旋转/缩放/延迟）、reverse（反向逐字）、floatUp、shrink、fade；`OverlayManager.BeginFade` 改为按效果调用 timeline。

- [ ] **Step 5: 删除旧视觉树**

删除 `LyricLineVisual.cs` 与 `AnimationCatalog.cs`；清理 `LyricLineWindow` 中不再使用的构造参数；确认无残留引用。

- [ ] **Step 6: 构建、测试、手工对照**

Run: `dotnet build -c Release`、`dotnet test`
Expected: 0 错误，测试全绿。
用 `FL_DETERMINISTIC_SEED=12345` 启动新旧两版，逐项截图对照：2D/3D、弹出、漂浮、抖动、六种退场、翻译、描边光晕。

- [ ] **Step 7: 提交**

```bash
git add -A
git commit -m "feat(overlay): restore all exit effects and remove the WPF visual tree"
```

---

### Task 8: 内存收尾与发布形态

**Files:**
- Modify: `src/FloatingLyrics.App/Overlay/GlyphBitmapCache.cs`
- Create: `tools/measure-memory.ps1`
- Modify: `README.md`（发布命令）
- Test: `tests/FloatingLyrics.App.Tests/Overlay/GlyphBitmapCacheTests.cs`

**Interfaces:**
- `GlyphBitmapCache` 新增 `long BudgetBytes`（默认 24MB）；淘汰按估算字节数计算：`pixelWidth * pixelHeight * 4`。

- [ ] **Step 1: 写失败测试**

`GlyphBitmapCacheTests`：
- 预算设为 1MB，连续请求 100 个 128×128 字形后，缓存估算字节 ≤1MB。
- 同一 key 再次请求命中，不增加估算字节。
- `Clear()` 后估算字节为 0。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter GlyphBitmapCacheTests`
Expected: FAIL。

- [ ] **Step 3: 实现字节预算淘汰**

保留 LRU；容量常量改为字节预算；新增 `EstimatedBytes` 只读属性用于测试与诊断日志。

- [ ] **Step 4: 关闭单文件压缩并更新 README**

发布命令追加 `-p:EnableCompressionInSingleFile=false`；README 说明 exe 体积变化与原因。`dotnet publish` 产出仍为单个 exe。

- [ ] **Step 5: 编写测量脚本**

`tools/measure-memory.ps1`：按进程名采样 10 分钟，每 5 秒记录 `WorkingSet64`、`PrivateMemorySize64`、CPU 增量到 CSV；结束时打印最大值。

- [ ] **Step 6: 实测与决策**

Run: `./tools/measure-memory.ps1 -Minutes 10`
Expected: `PrivateMemorySize64` 全部采样 ≤100MB（任务管理器读数通常略低）。
若超标：不提交发布配置，先按设计 §8 把 `LineRenderSurface` 换成 Win32 分层窗口（新增任务），再复测。

- [ ] **Step 7: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/GlyphBitmapCache.cs tools/measure-memory.ps1 README.md tests/FloatingLyrics.App.Tests/Overlay/GlyphBitmapCacheTests.cs
git commit -m "perf(overlay): budget the glyph cache and publish without bundle compression"
```

---

### Task 9: 设置外壳与令牌

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/Theme.xaml`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`

**Interfaces:**
- `SettingsWindow` 构造签名不变；使用 WPF 标准 `Closed` 事件，宿主在关闭后置空并释放。
- 外壳提供五个页面宿主：`PlaybackContentHost`、`AppearanceContentHost`、`AnimationContentHost`、`LayoutContentHost`、`SystemContentHost`（Task 11 填充）。
- `App.OpenSettings` 每次创建新窗口；关闭时销毁，不再 `Hide()`。

- [ ] **Step 1: 重写外壳**

左侧 220px 导航（图标 + 文字 + 选中高亮），右侧页头 + 滚动内容，底部状态栏；默认 960×680，最小 820×560；保留标题栏、实时预览、最小化/关闭。

- [ ] **Step 2: 扩展设计令牌**

`Theme.xaml` 增加间距、圆角、字号、`CardBorder`、`NavItem`、`PageHeader`、焦点框等资源；保留现有强调色与深色表面。

- [ ] **Step 3: 关闭即销毁**

`SettingsWindow` 的 `Closing` 不再取消；`Dispose` 时释放页面；`App` 在窗口关闭后置空 `_settingsWindow`。移除「关闭只隐藏」注释与相关分支。

- [ ] **Step 4: 构建与手工验证**

Run: `dotnet build -c Release`
打开设置 → 切换五个页面 → 关闭 → 再次打开；确认重建正常、预览按钮状态正确、窗口置前逻辑不变。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Settings src/FloatingLyrics.App/App.xaml.cs
git commit -m "feat(settings): rebuild the shell with fluent navigation and destroy on close"
```

---

### Task 10: Fluent 控件集

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Controls/SettingCard.xaml(.cs)`
- Create: `src/FloatingLyrics.App/Settings/Controls/SettingRow.xaml(.cs)`
- Create: `src/FloatingLyrics.App/Settings/Controls/ToggleSwitch.xaml(.cs)`
- Create: `src/FloatingLyrics.App/Settings/Controls/SliderRow.xaml(.cs)`
- Create: `src/FloatingLyrics.App/Settings/Controls/ComboBoxRow.xaml(.cs)`
- Create: `src/FloatingLyrics.App/Settings/Controls/ColorSwatchPicker.xaml(.cs)`
- Create: `src/FloatingLyrics.App/Settings/Controls/InfoBar.xaml(.cs)`
- Create: `src/FloatingLyrics.App/Settings/Controls/Expander.xaml(.cs)`
- Create: `src/FloatingLyrics.App/Settings/Controls/HotkeyBox.xaml(.cs)`

**Interfaces:**
- `ToggleSwitch`：`bool IsOn` + `RoutedEvent IsOnChanged`。
- `SliderRow`：`double Minimum/Maximum/Value`、`string Unit`、`string ValueFormat`、`event EventHandler<double> ValueChanged`。
- `ComboBoxRow`：`IReadOnlyList<(string Label, object Value)> Items`、`object? SelectedValue`。
- `ColorSwatchPicker`：`Color SelectedColor`、`event EventHandler<Color> ColorChanged`。
- `HotkeyBox`：`string Combination`、`bool HasError`。
- 所有控件提供 `AccessibleName` 与可见焦点框。

- [ ] **Step 1: 实现控件**

每个控件一个 XAML + code-behind，样式引用 `Theme.xaml` 令牌；不引入第三方 UI 库。

- [ ] **Step 2: 建立控件预览页（仅调试）**

在 `SettingsWindow` 增加隐藏的 `--settings-preview` 启动参数，直接展示全部控件，便于人工检查；发布不影响。

- [ ] **Step 3: 手工验证**

逐项检查：鼠标悬停/按下/禁用、键盘 Tab 顺序、焦点框、深色背景对比度、DPI 125% 下不模糊。

- [ ] **Step 4: 提交**

```bash
git add src/FloatingLyrics.App/Settings/Controls
git commit -m "feat(settings): add fluent setting controls"
```

---

### Task 11: 五个设置页面迁移

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Pages/PlaybackPage.xaml(.cs)`
- Create: `src/FloatingLyrics.App/Settings/Pages/AppearancePage.xaml(.cs)`
- Create: `src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml(.cs)`
- Create: `src/FloatingLyrics.App/Settings/Pages/LayoutPage.xaml(.cs)`
- Create: `src/FloatingLyrics.App/Settings/Pages/SystemPage.xaml(.cs)`
- Delete: `src/FloatingLyrics.App/Settings/PlaybackTab.xaml(.cs)`、`AppearanceTab.*`、`AnimationTab.*`、`LayoutTab.*`、`SystemTab.*`

**Interfaces:**
- 每页构造 `(ConfigService config, ..., Action onSaved)`，与现 Tab 一致；`PlaybackPage` 额外接收 `LyricEngine` 并实现 `IDisposable`。
- 配置读写逻辑逐段迁移，不改变字段与默认值。

- [ ] **Step 1: 播放页**

当前歌曲卡、匹配状态、SMTC 指引 `InfoBar`、播放器来源、同步偏移。

- [ ] **Step 2: 外观页**

字体与字号、颜色（`ColorSwatchPicker`）、描边与光晕、文字内容（拆分/翻译）。

- [ ] **Step 3: 动效页**

入场、退场（多选 + 至少保留一个）、节奏、3D 透视（`Expander`）、漂浮与抖动（`Expander`）。

- [ ] **Step 4: 布局页**

同屏句数、边距、间距、最大宽度、显示器列表、任务栏小组件。

- [ ] **Step 5: 系统页**

窗口与启动、全局热键（`HotkeyBox`）、维护（重置/打开配置目录）、关于；保留版本、配置路径、退出入口。

- [ ] **Step 6: 每页恢复默认**

页头「恢复默认」只重置该页配置，二次确认。

- [ ] **Step 7: 构建与逐页回归**

Run: `dotnet build -c Release` 与 `dotnet test`
逐页验证：改动即时保存、状态栏时间刷新、覆盖层刷新、重开设置值保持、键盘可操作。

- [ ] **Step 8: 提交**

```bash
git add -A
git commit -m "feat(settings): migrate all pages to fluent cards and controls"
```

---

### Task 12: 1.4.0 发布

**Files:**
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`（`<Version>1.4.0</Version>`）
- Modify: `README.md`（体积、内存说明）
- Create: 发布产物 `artifacts/publish/FloatingLyrics.exe`

- [ ] **Step 1: 全量验证**

Run: `dotnet build -c Release`、`dotnet test`、`./tools/measure-memory.ps1 -Minutes 10`
Expected: 构建 0 错误；全部测试通过；内存采样 ≤100MB；CPU 不高于 1.3.20。

- [ ] **Step 2: 视觉与功能清单**

逐项打勾：2D/3D、弹出、漂浮、抖动、六种退场、翻译、描边光晕、多显示器、全屏隐藏、暂停/恢复、热键、预览、更新检查、SMTC 指引、设置关闭后内存回落。

- [ ] **Step 3: 版本与文档**

版本改为 `1.4.0`；README 更新发布命令、exe 体积、内存表现。

- [ ] **Step 4: 发布提交与标签**

```bash
git add src/FloatingLyrics.App/FloatingLyrics.App.csproj README.md
git commit -m "chore(release): 1.4.0"
git tag v1.4.0
git push origin master --tags
```

- [ ] **Step 5: 发布产物**

按 README 命令 `dotnet publish`；确认单个 exe；上传 GitHub Release 并核对更新检查识别到 `v1.4.0`。
