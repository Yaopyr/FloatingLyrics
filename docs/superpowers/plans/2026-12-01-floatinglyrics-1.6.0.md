# FloatingLyrics 1.6.0 实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 加一个应用内 Fluent HSV 取色器（字体/描边颜色），并把长句换行改成均衡分行，避免第二行只剩一两个词。

**Architecture:** 新增纯函数 `LineWrap` 用二分目标宽度均衡分行，`LineLayoutBuilder` 复用结果；新增 `ColorHsv` 纯转换和 `HsvColorPicker` 控件，`ColorSwatchPicker` 用 Popup 承载它，预览与配置提交分离。

**Tech Stack:** .NET 10 / WPF / xUnit

**Spec:** `docs/superpowers/specs/2026-12-01-floatinglyrics-color-picker-design.md`

## Global Constraints

- 目标 `net10.0-windows10.0.19041.0`，x64；单个自包含 exe。
- 不新增依赖，不引入第三方取色库；配置仍是 `#RRGGBB`，无 alpha。
- 字体颜色与描边颜色共用同一个 `ColorSwatchPicker`。
- 拖动取色时只预览，不逐像素写配置；提交时最多写一次。
- 长句均衡分行后仍受“最大宽度”约束；单个单元本身超宽时才允许缩放。
- 现有 320 项测试必须继续通过；新增测试覆盖纯逻辑。
- 中文文案、英文注释、Conventional Commits、每任务独立提交。

## Review Focus

- 长句最后一行的宽度/单元数：不能再出现只有一两个词的“孤儿行”，同时每行不超过最大宽度。
- 只有单个超宽词/字时，均衡分行不得死循环或产生空行；仍由 `Prepare` 的 fit 缩放。
- 取色器拖动时预览/十六进制同步，但配置只在松开/关闭/防抖提交时写一次；Esc 恢复打开前的颜色。
- 预设、十六进制、取色器、外部配置重载四条来源互相同步，不互相覆盖或触发回环。
- 颜色模式不是单色、描边关闭或控件禁用时，Popup 不应能打开/残留。
- 125% DPI 下 Popup 不裁切；方块/色相/预设都可用键盘操作。

---

### Task 1: 均衡换行

**Files:**
- Create: `src/FloatingLyrics.App/Overlay/Rendering/LineWrap.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineLayoutBuilder.cs:141-190,263-281`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineWrapTests.cs`、`LineLayoutTests.cs`

**Interfaces:**
- Produces：
  - `readonly record struct LineRow(int Start, int End)`（End 不含）
  - `static LineWrap.Balance(IReadOnlyList<double> widths, double maxRowWidth) -> IReadOnlyList<LineRow>`
- Consumes：`LineLayoutBuilder` 已测好的 `advanceWidths` 和 `maxRowAdvance`。

- [ ] **Step 1: 写失败测试**

`LineWrapTests`：
```csharp
[Fact] Balance_AvoidsTinyLastRow()
    // widths [6,6,6,6,1], max 12 -> 3 rows; last row has 2 units and width 7
[Fact] Balance_KeepsEveryRowWithinMax()
    // widths [8,1,1,1,1], max 10 -> rows [8], [1,1,1,1]
[Fact] Balance_FitsInOneRow()
    // widths [3,3], max 10 -> one row [0,2]
[Fact] Balance_UsesTheFewestRows()
    // widths [4,4,4,4,4], max 8 -> 3 rows
[Fact] Balance_NoLimitOrEmpty()
    // max <= 0 / empty -> one row / empty
```
`LineLayoutTests` 新增：
- `LongLine_BalancesRowsInsteadOfLeavingOneUnit`：构造宽度使贪心最后一行只有 1 个单元，断言换行后最后一行 `End-Start >= 2` 且所有字形在 `ContentSize` 内。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "LineWrapTests|LineLayoutTests"`；Expected: FAIL（类型不存在/贪心仍留单字）。

- [ ] **Step 3: 实现均衡算法并接入布局**

`LineWrap.Balance`：
- `maxRowWidth <= 0` 或总宽不超过上限 → 一行。
- 先用贪心求最少行数 `n`。
- 二分 `W ∈ [max(widths), maxRowWidth]`，找使 `GreedyRows(W) <= n` 的最小 W（24 次或误差 <0.01）。
- 用该 W 贪心分行，返回 `LineRow` 列表；每个单元始终至少占一行。

`LineLayoutBuilder` 把当前手写 row 循环替换为 `LineWrap.Balance(advanceWidths, maxRowAdvance)`，再用返回的 `Start/End` 填 `rowIndexes/rowCursors/maxRowWidth`；`maxContentWidthDip <= 0` 时仍走单行。

- [ ] **Step 4: 运行测试**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "LineWrapTests|LineLayoutTests"`；Expected: PASS；全量测试全绿。

- [ ] **Step 5: 提交**

```bash
git add -A
git commit -m "feat(overlay): balance wrapped lyric rows"
```

---

### Task 2: RGB/HSV 转换

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Controls/ColorHsv.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/ColorHsvTests.cs`

**Interfaces:**
- Produces：
  - `readonly record struct HsvColor(double Hue, double Saturation, double Value)`
  - `static ColorHsv.FromRgb(Color color) -> HsvColor`
  - `static ColorHsv.ToRgb(HsvColor hsv) -> Color`
  - `static ColorHsv.ToRgb(double hue, double saturation, double value) -> Color`
- Consumes：现有 `ColorHex` 只负责 `#RRGGBB`。

- [ ] **Step 1: 写失败测试**

`ColorHsvTests`：
- 红 `#FF0000` → H=0/S=1/V=1；绿 `#00FF00` → 120；蓝 `#0000FF` → 240。
- 白/黑/灰：S=0，V=1/0/0.5。
- 一组颜色 RGB→HSV→RGB 往返，每通道误差 ≤1。
- H=360 与 H=0 等价；S/V 越界被夹取。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter ColorHsvTests`；Expected: FAIL。

- [ ] **Step 3: 实现纯转换**

标准 RGB↔HSV 公式；Hue 归一到 `[0,360)`，S/V 夹取 `[0,1]`；`ToRgb` 使用 `byte` 四舍五入。不处理 alpha。

- [ ] **Step 4: 运行测试**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter ColorHsvTests`；Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add -A
git commit -m "feat(settings): add RGB/HSV color conversion"
```

---

### Task 3: HsvColorPicker 控件

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Controls/HsvColorPicker.xaml(.cs)`

**Interfaces:**
- Produces：
  - `Color CurrentColor { get; }`
  - `void SetColor(Color color)`（只更新控件，不触发提交）
  - `event EventHandler<Color>? ColorPreviewed`（每次拖动/按键实时触发）
- Consumes：`ColorHsv`、现有主题资源。

- [ ] **Step 1: 搭控件结构**

`HsvColorPicker.xaml`：
- 220×140 饱和度/明度方块：底图层为纯色相，白色水平渐变，黑色垂直渐变；`Canvas` 上放 12px 圆环标记。
- 下方 0–360 色相滑杆：自定义模板，轨道为红→黄→绿→青→蓝→品红→红的渐变，`Thumb` 为白色圆环。
- 方块和滑杆都 `Focusable`，有 `AutomationProperties.Name`；焦点时显示描边。

- [ ] **Step 2: 实现交互**

- 方块：`MouseLeftButtonDown` 捕获，`MouseMove` 按位置更新 S/V；`MouseLeftButtonUp` 释放；方向键调整 S/V（±0.01）。
- 色相滑杆：`ValueChanged` 更新 H；方向键由 Slider 自带。
- 每次变化：更新 `CurrentColor`、方块底色调、标记位置、色相滑杆，并触发 `ColorPreviewed`。
- `SetColor` 用 `ColorHsv.FromRgb` 初始化，抑制事件。

- [ ] **Step 3: 构建与手工验证**

Run: `dotnet build FloatingLyrics.sln -c Release`；手工打开控件（Task 4 接入后）检查拖动、标记、键盘、主题、125% DPI。

- [ ] **Step 4: 提交**

```bash
git add -A
git commit -m "feat(settings): add in-app HSV color picker"
```

---

### Task 4: ColorSwatchPicker 接入 Popup

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Controls/ColorSwatchPicker.xaml(.cs)`

**Interfaces:**
- Consumes：`HsvColorPicker.ColorPreviewed`、`HsvColorPicker.SetColor`。
- Produces：点击颜色预览按钮打开 Popup；预览与提交分离；`SelectedColor`/`ColorChanged` 语义不变。

- [ ] **Step 1: 改预览为按钮 + Popup**

- 把 `Preview` 改成 `Button`（颜色块 + 调色提示，`AccessibleName="打开取色器"`），点击切换 `Popup.IsOpen`。
- 增加 `Popup`（`StaysOpen=false`、`Placement=Bottom`、`AllowsTransparency=true`），内容为深色 `Border`（`BrushCard`/`BrushStroke`/`CornerRadiusCard`）+ `HsvColorPicker` + 十六进制文本 + “完成”按钮。
- `IsEnabled=false` 时关闭 Popup。

- [ ] **Step 2: 预览/提交/取消**

- `HsvColorPicker.ColorPreviewed` → 更新主行 `Preview`、`HexInput`（未聚焦时）和 `_pendingColor`；启动 150ms `DispatcherTimer` 防抖提交。
- 提交：`SetCurrentValue(SelectedColorProperty, _pendingColor)`，现有 `ColorChanged` 触发；预设/十六进制仍立即提交。
- 打开时记录 `_openedColor`；Esc：停止计时器、关闭 Popup、恢复 `_openedColor`（如已提交则重新设置）且不触发新的用户改动；点击外部/“完成”：flush 后关闭。
- `SyncUi` 增加 `HsvPicker.SetColor(color)`；外部配置重载/预设/十六进制都同步到取色器。

- [ ] **Step 3: 构建与手工验证**

Run: `dotnet build FloatingLyrics.sln -c Release`、`dotnet test`。
手工：两个颜色行都能打开取色器；拖动实时预览、提交只写一次；预设/十六进制同步；Esc 恢复；点击外部关闭；颜色模式非单色时按钮禁用。

- [ ] **Step 4: 提交**

```bash
git add -A
git commit -m "feat(settings): open the color picker from the color swatch"
```

---

### Task 5: 设置页与主题收尾

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Pages/AppearancePage.xaml(.cs)`（仅必要的启用/无障碍调整）
- Modify: `src/FloatingLyrics.App/Settings/Theme.xaml`（如需要新增 Popup/滑块令牌）

- [ ] **Step 1: 检查启用/无障碍**

颜色模式不是单色时 `SingleColorPicker.IsEnabled=false`；描边关闭时 `OutlineColorPicker.IsEnabled=false`。控件禁用时 Popup 关闭，取色器不残留。两个实例的 `AccessibleName` 保持“单色”“描边颜色”。

- [ ] **Step 2: 手工回归**

125% DPI、窗口滚动到页面底部、取色器靠近屏幕边缘：Popup 不裁切、不超出屏幕；Esc/点击外部/完成一致；主题颜色与设置页一致。

- [ ] **Step 3: 提交（如无代码改动则跳过）**

```bash
git add -A
git commit -m "fix(settings): polish the color picker popup"
```

---

### Task 6: 1.6.0 验收与发布

**Files:**
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`（`<Version>1.6.0</Version>`）
- Modify: `README.md`

- [ ] **Step 1: 全量验证**

Run: `dotnet build FloatingLyrics.sln -c Release`、`dotnet test FloatingLyrics.sln -c Release`。
Expected: 0 错误；320+ 测试全绿。

- [ ] **Step 2: 手工清单**

长句均衡分行（无孤儿行、无溢出）；取色器两块颜色、拖动/键盘/预设/十六进制/Esc/外部关闭；125% DPI；颜色模式/描边禁用；现有动效、3D、翻译、退场不变。

- [ ] **Step 3: 版本与 README**

1.6.0；README 功能列表补“内置 HSV 取色器”“长句均衡换行”。

- [ ] **Step 4: 发布**

`dotnet publish`（关闭压缩）；确认单个 exe；提交 `chore(release): 1.6.0`；合并 master、打 `v1.6.0`、推送、`gh release create` 并核对更新检查识别 v1.6.0。
