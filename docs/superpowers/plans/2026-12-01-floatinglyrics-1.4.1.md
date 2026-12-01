# FloatingLyrics 1.4.1 实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 全屏时歌词保持可见并周期性置顶，同时修完 1.4 终审遗留的用户可见与内部打磨项。

**Architecture:** 移除 `HideOnFullscreen`，全屏改为 `OverlayManager.SetFullscreenActive` + 每秒 `BringToTop`；设置侧给滑杆加步长、颜色加错误态、开关改用 `ToggleButton`、热键框加脏标记；渲染侧复用帧缓冲、按 `FrameVersion` 跳过静态帧、修正呈现顺序与尘埃生命周期，并把淡出/尘埃状态机抽成 `FadingController`。

**Tech Stack:** .NET 10 / WPF / Win32 / xUnit

**Spec:** `docs/superpowers/specs/2026-12-01-floatinglyrics-1.4.1-design.md`

## Global Constraints

- 目标 `net10.0-windows10.0.19041.0`，x64，单个自包含 exe（关闭压缩）。
- 独占全屏不承诺覆盖；仅支持无边框/窗口化全屏。
- 热键默认保持空，不迁移；托盘菜单可隐藏。
- 动效、3D、退场、尘埃、翻译、描边光晕不得变化。
- 默认配置、非全屏播放 10 分钟，任务管理器「内存」≤100MB；CPU 不高于 1.4.0 的 43ms/s（均值）。
- 现有 234 项测试必须继续通过；新增测试覆盖本计划的纯逻辑。
- 中文文案、英文注释、Conventional Commits、每任务独立提交。

## Review Focus

- 全屏游戏反复获得前台时，压顶不得抢焦点或打断输入（`SWP_NOACTIVATE`；presenter 测试 + 手工）。
- 多显示器：全屏在 A 屏、用户点 B 屏或打开设置时压顶暂停但不崩溃、不隐藏歌词（手工 + README）。
- 滑杆步长在最小值/最大值/手输越界时的取整与夹取（Task 2 测试）。
- 热键框未保存输入在其它页变更、恢复默认、注册失败三路径下的结果（Task 2 测试 + 手工）。
- 动效全关的静态行停止帧钟，随后 Pop/取消隐藏能恢复且不跳变（Task 3 测试）。
- 尘埃快照释放后第二次尘埃仍正常（Task 3/4 测试 + 手工）。

---

### Task 1: 全屏显示与置顶

**Files:**
- Modify: `src/FloatingLyrics.Core/Config/AppConfig.cs`（删除 `HideOnFullscreen` 及 Clone/Normalize 引用）
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineRenderSurface.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/Win32LayerPresenter.cs`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/Pages/SystemPage.xaml(.cs)`
- Modify: `src/FloatingLyrics.App/Settings/Pages/SettingsResetScopes.cs`
- Modify: `README.md`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineRenderSurfaceTests.cs`、`tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs`

**Interfaces:**
- Produces：
  - `ILayerPresenter.BringToTop()`；`LineRenderSurface.BringToTop()`
  - `OverlayManager.SetFullscreenActive(bool active)`
- Consumes：现有 `FullscreenService.FullscreenChanged`。

- [ ] **Step 1: 写失败测试**

`LineRenderSurfaceTests`：假 presenter 记录 `BringToTop` 调用，断言 `surface.BringToTop()` 转发一次、Dispose 后不转发。
`AppConfigTests`：序列化后的 JSON 不含 `hideOnFullscreen`；反序列化含该字段的旧 JSON 不抛异常。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter LineRenderSurfaceTests` 与 `dotnet test tests/FloatingLyrics.Core.Tests --filter AppConfigTests`
Expected: FAIL（成员不存在 / JSON 仍含字段）。

- [ ] **Step 3: 实现配置与窗口置顶**

删除 `SystemConfig.HideOnFullscreen` 与 `Clone/Normalize` 引用；`Win32LayerPresenter.BringToTop` 用 `SetWindowPos(HWND_TOPMOST, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW)`，隐藏时跳过；`LineRenderSurface` 转发。

- [ ] **Step 4: 改造全屏生命周期**

删除 `App.ApplyFullscreenHidden` 与 `OverlayManager.SetFullscreenHidden` 的隐藏语义；`App.OnFullscreenChanged` 调用 `_overlay.SetFullscreenActive(isFullscreen)`（任务栏小组件仍 `SetFullscreenHidden`）。`OverlayManager` 维护 1 秒 `DispatcherTimer`：active 时对 `_lines`、`_previewLine`、`_fading`（含 dust surface）调用 `BringToTop`，进入/退出时立即调用一次。用户隐藏状态仍优先（不压顶隐藏窗口）。

- [ ] **Step 5: 设置页与文案**

删除 SystemPage 的“全屏时自动隐藏”开关与处理；`SettingsResetScopes.ResetSystem` 移除该字段；设置页提示与 README 写明“仅支持无边框/窗口化全屏；独占全屏无法覆盖；默认热键为空，可用托盘菜单隐藏”。

- [ ] **Step 6: 构建、测试、手工验证**

Run: `dotnet build -c Release`、`dotnet test`
手工：启动一个无边框全屏窗口（视频全屏或临时探针），确认歌词可见并压在其上；`Alt+Tab` 后返回仍压顶；托盘隐藏/显示正常；多显示器点击另一屏不崩溃。

- [ ] **Step 7: 提交**

```bash
git add -A
git commit -m "feat(overlay): keep lyrics topmost during fullscreen"
```

---

### Task 2: 设置交互遗留

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Controls/SliderRow.xaml(.cs)`
- Modify: `src/FloatingLyrics.App/Settings/Controls/ColorSwatchPicker.xaml(.cs)`
- Modify: `src/FloatingLyrics.App/Settings/Controls/ToggleSwitch.xaml(.cs)`
- Modify: `src/FloatingLyrics.App/Settings/Controls/HotkeyBox.xaml(.cs)`
- Modify: `src/FloatingLyrics.App/Settings/Pages/*.xaml`（给整数行设 `Step`）
- Modify: `src/FloatingLyrics.App/Settings/Pages/SystemPage.xaml.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/ControlLogicTests.cs`

**Interfaces:**
- Produces：`SliderRow.Step`（double，默认 0）；`ColorSwatchPicker.HasError`；`HotkeyBox.IsDirty`；`SystemPage.LoadFromConfig(bool force)`。

- [ ] **Step 1: 写失败测试**

`ControlLogicTests`（纯静态助手，避免 UI 注入）：
- `SliderStep.Round(27.4, 1) == 27`、`Round(27.6, 1) == 28`、`Round(-0.4, 1) == 0`；Step=0 时原值返回；越界夹取。
- `ColorHex.TryParse("#12abEF")` 成功、`"#12ab"`/`"zzzzzz"` 失败。
- `HotkeyBox` 的脏标记逻辑：外部设置不置脏，用户编辑置脏，保存/强制加载清除（抽成可测的 `HotkeyEditState`）。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter ControlLogicTests`
Expected: FAIL（类型不存在）。

- [ ] **Step 3: 实现控件改动**

`SliderRow`：新增 `Step`，滑杆 `IsSnapToTickEnabled` + `TickFrequency`，数值框提交与显示按步长；`ValueFormat` 为整数格式的行在页面设 `Step=1`。
`ColorSwatchPicker`：非法输入红框 + 提示，不提交；合法后清除。
`ToggleSwitch`：改为 `ToggleButton` 模板控件（`IsOn` ↔ `IsChecked`），保留 `IsOnChanged` 路由事件与 `AccessibleName`；删除手写鼠标切换。
`HotkeyBox`：`IsDirty` 与编辑状态；`Combination` 外部赋值不置脏；用户编辑置脏。
`SystemPage`：`OnConfigChanged` 调 `LoadFromConfig(force:false)` 跳过 dirty 热键框；恢复默认与注册失败回滚调 `force:true`。

- [ ] **Step 4: 运行测试并手工验证**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter ControlLogicTests`、全量测试。
手工：拖动整数滑杆看显示/存储一致；输入非法颜色看红框；从开关外按下拖入松开不切换；系统页输入热键后到外观页改滑杆，返回系统页输入仍在。

- [ ] **Step 5: 提交**

```bash
git add -A
git commit -m "fix(settings): snap integer sliders, show color errors and guard hotkey edits"
```

---

### Task 3: 渲染层分配、脏帧与呈现顺序

**Files:**
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineAnimationTimeline.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineSample.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/GlyphQuad.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineCompositor.cs`
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/OverlayFrameClock.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs`、`LineCompositorTests.cs`、`LineRenderSurfaceTests.cs`

**Interfaces:**
- Produces：`LineAnimationTimeline.FrameVersion`（int）、`bool HasActiveFrame`；`LineSample` 可复用；`GlyphQuad` 用 4 个 `Point` 字段。

- [ ] **Step 1: 写失败测试**

- `FrameVersion` 在 `Pop`/`ShowTranslation`/`SetMotionEnabled`/`BeginExit` 后递增；连续 `Sample` 不递增。
- `HasActiveFrame`：漂浮/抖动开启时为 true；全部关闭且 pop/exit 完成后为 false。
- `GlyphQuad` 的角点访问与现有断言一致（无数组）。
- 表面：跳过呈现时 presenter 不被调用；`PlaceAt` 后下一帧强制呈现。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter LineAnimationTimelineTests|LineCompositorTests|LineRenderSurfaceTests`
Expected: FAIL。

- [ ] **Step 3: 实现复用与脏帧**

时间线预分配 `GlyphFrame[]` 与可复用 `LineSample`；`GlyphQuad` 改 4 个 `Point` 字段；`OnFrameTick` 用复用快照列表。
`OverlayManager` 记录每行已呈现的 `FrameVersion`；无活动帧且 version 未变时跳过合成/`Present`；`PlaceAt`/可见性变化置脏。所有表面静态时停止帧钟，状态变化或重新可见时启动。

- [ ] **Step 4: 呈现顺序与尘埃**

首次显示先 `Present` 再 `Show`；用户隐藏时不 `Show` 尘埃表面；尘埃结束的 `CloseFading` 立即置空 `_dustSnapshot`。

- [ ] **Step 5: 运行测试与手工验证**

Run: `dotnet test`；`dotnet build -c Release`。
手工：关闭漂浮/抖动与所有动效，观察 CPU 下降且歌词正常；重新开启后恢复；退场尘埃连续两次正常；隐藏状态下换歌不闪现尘埃。

- [ ] **Step 6: 提交**

```bash
git add -A
git commit -m "perf(overlay): reuse frame buffers and skip static frames"
```

---

### Task 4: 超长行、OverlayManager 拆分与减少动效判定

**Files:**
- Create: `src/FloatingLyrics.App/Overlay/Rendering/OverlayManager.Fading.cs`
- Create: `src/FloatingLyrics.App/Overlay/Rendering/OverlayManager.Frames.cs`
- Create: `src/FloatingLyrics.App/Overlay/Rendering/LineFit.cs`
- Create: `src/FloatingLyrics.App/Overlay/Rendering/DustPolicy.cs`
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs`（改为 `partial`，移出淡出/帧循环成员）
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineFitTests.cs`、`DustPolicyTests.cs`

**Interfaces:**
- Produces：
  - `static LineFit.FitScale(double measuredWidth, double maxWidth, double minScale) -> double`
  - `static DustPolicy.ShouldPlayDust(ExitEffect effect, bool reducedMotion) -> bool`
  - `OverlayManager` 变为 `public sealed partial class`；新文件只承载原有私有成员，不改公开 API。

- [ ] **Step 1: 写失败测试**

`LineFitTests`：宽 1200/上限 800/最小 0.5 → 0.6666；宽 400 → 1；宽 4000/上限 800 → 0.5；上限 0 → 1。
`DustPolicyTests`：`ShouldPlayDust(Dust,false)=true`、`(Dust,true)=false`、`(Scatter,false)=false`。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter LineFitTests|DustPolicyTests`
Expected: FAIL。

- [ ] **Step 3: 实现纯函数与 partial 拆分**

`LineFit` 按 `Clamp(maxWidth / measuredWidth, minScale, 1)`（上限≤0 或宽度≤0 返回 1）；`Prepare` 用它缩放一次并在仍超宽时直接取 `minScale`。
`DustPolicy` 返回 `effect == ExitEffect.Dust && !reducedMotion`，`TryStartDust` 改用它。
把 `FadingLine`、`BeginFade`、`CloseFading`、`TryRenderDust`、尘埃快照/计时原样搬到 `OverlayManager.Fading.cs`；把 `OnFrameTick`、`RenderLine`、`TryRenderLine` 原样搬到 `OverlayManager.Frames.cs`；主文件只留调度、放置、可见性与生命周期。纯搬移，不改逻辑。

- [ ] **Step 4: 运行测试与手工对照**

Run: `dotnet test`。
手工：超长歌词不溢出屏幕；六种退场与尘埃观感不变；系统关闭动画时尘埃瞬隐；隐藏/显示与重建正常。

- [ ] **Step 5: 提交**

```bash
git add -A
git commit -m "refactor(overlay): split fade and frame code and clamp long lines"
```

---

### Task 5: 设置层结构打磨

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml(.cs)`
- Modify: `src/FloatingLyrics.App/Settings/Theme.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Controls/InfoBar.xaml(.cs)`

**Interfaces:**
- 导航项数据：`record NavItem(string Glyph, string Label, string Title, string Description)`；五项共用同一列表。

- [ ] **Step 1: 数据化导航**

用 `ItemsControl`/`ListBox.ItemTemplate` 绑定 `NavItems`，去掉五份重复的 `ListBoxItem`；页头标题/说明从同一列表取值，删除双份文案。

- [ ] **Step 2: 令牌补齐**

新增 `Thickness` 间距令牌；把新控件与旧样式中的 `CornerRadius="8"` 统一为 `CornerRadiusControl`（6）或 `CornerRadiusCard`（12）；`InfoBar` 模板可见性绑定 `IsOpen`，删除代码直接设置 `Visibility`。

- [ ] **Step 3: 构建与手工验证**

Run: `dotnet build -c Release`、`dotnet test`。
手工：五个导航项顺序/图标/标题与之前一致；切页滚动归零；InfoBar 显隐正常；125% DPI 下圆角一致。

- [ ] **Step 4: 提交**

```bash
git add -A
git commit -m "refactor(settings): data-drive navigation and finish design tokens"
```

---

### Task 6: 1.4.1 发布

**Files:**
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`（`<Version>1.4.1</Version>`）
- Modify: `README.md`

- [ ] **Step 1: 全量验证**

Run: `dotnet build FloatingLyrics.sln -c Release`、`dotnet test FloatingLyrics.sln -c Release`、`pwsh -File tools/measure-memory.ps1 -Minutes 10`
Expected: 0 错误；全部测试通过；任务管理器「内存」≤100MB；CPU 不高于 43ms/s 均值（非全屏场景）。

- [ ] **Step 2: 功能清单**

逐项打勾：全屏（无边框/窗口化）置顶、切屏不崩溃、热键/托盘隐藏、整数滑杆、颜色错误、开关拖拽、热键未保存、脏帧停表、尘埃两次、六种退场、3D、翻译、描边光晕、多显示器、设置关闭后内存回落。

- [ ] **Step 3: 版本与 README**

版本 1.4.1；README 更新全屏能力与限制、默认热键说明、发布命令。

- [ ] **Step 4: 发布提交与标签**

```bash
git add -A
git commit -m "chore(release): 1.4.1"
git tag v1.4.1
git push origin master --tags
```

- [ ] **Step 5: 发布产物**

`dotnet publish`（关闭压缩）；确认单个 exe；`gh release create v1.4.1 <exe> --title "FloatingLyrics 1.4.1" --notes-file <notes>`；核对更新检查识别到 v1.4.1。
