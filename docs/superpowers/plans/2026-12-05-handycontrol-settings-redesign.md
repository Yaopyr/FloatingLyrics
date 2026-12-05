# 设置窗口重构（HandyControl · 舞台画布 + 检查器）实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 把设置窗口从 WPF-UI 的 5 页卡片式界面，重构为 HandyControl 的「显示器拓扑 + 实时渲染舞台 + 外观/动效/系统三段检查器」，66 个设置项一个不丢，并在窗口内实时预览与桌面一致的歌词。

**Architecture:** 新窗口外壳（`hc:Window`）分顶栏 / 左栏（拓扑 + 舞台 + 布局参数）/ 右栏（三段检查器）/ 底栏（保存状态）。舞台是一条**独立**的渲染管线：复用 `LineLayoutBuilder` / `LineAnimationTimeline` / `LineCompositor`，把结果写进 `WriteableBitmap`，不触碰 `OverlayManager` 的帧时钟、surface 与缓存。为保证与桌面一致，先把 `OverlayManager` 里私有的行准备逻辑抽成共享的 `LinePreparation` / `LinePlacement` / `PreviewLineFactory`，桌面层与舞台都调用它。旧设置脚手架在最后一个任务整体删除。

**Tech Stack:** .NET 10、WPF、x64、`HandyControls` 3.5.2（命名空间 `https://handyorg.github.io/handycontrol`，前缀 `hc:`）、xUnit + `Xunit.StaFact`。

**Spec:** `docs/superpowers/specs/2026-12-05-handycontrol-settings-redesign-design.md`

## Global Constraints

- 目标框架 `net10.0-windows10.0.19041.0`，`PlatformTarget=x64`，`AllowUnsafeBlocks=true`；仅 Windows 10 19041+ / Windows 11。
- `FloatingLyrics.Core` 不得引用 WPF/WinForms/Win32 P/Invoke；平台相关逻辑放 App。
- 界面主题跟随系统深/浅色，**不新增主题配置项**；用自建颜色令牌 + 覆盖 HandyControl 样式。
- 数值项统一「滑块 + 数字框 + 单位」。
- 所有修改自动保存（`ConfigService` 300ms 防抖），无「确定/应用」按钮；只有全局热键需要显式点「保存热键」。
- 恢复默认的作用域 = 该范围界面实际显示的条目白名单，共 5 个范围：外观 / 动效 / 布局 / 系统 / 歌词源。
- 不新增配置字段；唯一模型改动是 `Normalize()` 把 `Appearance.CustomPalette` 截断到前 16 项。配置字段变更必须同时更新 `Clone()` 与 `Normalize()`。
- 面向用户文案用中文；代码注释与日志用英文。
- 内存验收线：播放时私有工作集 ≤100MB（`pwsh -File tools/measure-memory.ps1 -Minutes 10`）。
- 画布与桌面歌词层同在 UI 线程：画布上限 30fps（32ms tick），`HasActiveFrame`/`FrameVersion` 无变化时整帧跳过，单帧 UI 线程耗时目标 ≤8ms。
- 画布使用**独立的** `GlyphBitmapCache`（预算 4MB），不与桌面层共享，不修改 `OverlayManager` 的缓存与清理逻辑。
- 构建与测试命令：`dotnet build FloatingLyrics.sln -c Release`、`dotnet test FloatingLyrics.sln -c Debug`；单类测试用 `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~X"`。
- 每个任务结束提交一次，提交信息用 Conventional Commits。

## Review Focus

以下五类输入是设计文档隐含、但单个任务的测试最容易漏掉的，必须在对应任务里补上测试：

1. **旧/异常配置加载**：`config.json` 含超范围数值、非法 hex、自定义色板超过 16 项时，`Normalize()` 必须钳制/截断且不丢其它字段。→ Task 10 加测试。
2. **外部热重载与正在编辑的控件**：`config.json` 被外部改写时窗口要刷新控件，且**不能**把外部值当成用户输入再写回（避免回环保存）。→ Task 3 加测试。
3. **显示器拓扑 / DPI 变化**：舞台与拓扑必须重建，缓冲与字形不得泄漏，画布不得抛异常。→ Task 6、Task 8 加测试。
4. **设置窗口开着时桌面歌词仍在播放**：画布不得影响桌面层，不得顶破 100MB。→ Task 6 断言独立缓存预算，Task 14 做实测验收。
5. **热键部分注册失败**：必须整体回滚到已保存的组合，不能留下半注册状态。→ Task 12 加测试。

---

### Task 1: HandyControl 控件可用性 spike

**Files:**
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`（新增 `PackageReference Include="HandyControls" Version="3.5.2"`）
- Create: `tests/FloatingLyrics.App.Tests/Settings/HandyControlAvailabilityTests.cs`
- Modify: `docs/superpowers/specs/2026-12-05-handycontrol-settings-redesign-design.md`（§12 定稿）

**Interfaces:**
- Consumes: 无。
- Produces: 一份写进设计文档 §12 的「控件可用性结论」（每个控件走 `hc:` 还是兜底），以及 `HandyControlAvailabilityTests` 里记录的现状断言。后续所有 UI 任务以该结论为准；`NumericUpDown.Value` 的类型与 `ValueChanged` 事件签名也在本任务记录（Task 5 依赖）。

- [ ] **Step 1: 加包并确认能编译**

在 `FloatingLyrics.App.csproj` 的 `PackageReference` 组里加 `HandyControls` 3.5.2（此时**不要**移除 `WPF-UI 4.3.0`）。
Run: `dotnet build FloatingLyrics.sln -c Release`
Expected: 编译通过；`HandyControls` 出现在 `obj/project.assets.json`。

- [ ] **Step 2: 写控件可用性测试**

在 `HandyControlAvailabilityTests` 里用反射枚举 `HandyControl.Controls` 所在程序集的公开类型，按名字断言下列类型**存在**：`Window`、`TabControl`、`Slider`、`NumericUpDown`、`ComboBox`、`TextBox`、`ColorPicker`、`Card`、`Divider`、`Badge`、`Tag`、`Dialog`、`Notification`、`Growl`、`Loading`、`ButtonGroup`、`SplitButton`、`ToggleButton`；并对 `ToggleSwitch`、`Segmented`、`PackIcon`、`Alert`、`Toast` 各写一条断言，记录它们当前**是否存在**（存在则 `Assert.True`，不存在则 `Assert.False`），测试名里写明结论。另加一条测试记录 `NumericUpDown.Value` 的属性类型与 `ValueChanged` 事件处理器类型。
Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~HandyControlAvailabilityTests"`
Expected: 先 FAIL（类型/属性名猜错或包未还原），修正断言到与实际程序集一致后 PASS。

- [ ] **Step 3: 把结论写回设计文档 §12**

把「待核实」表里每一行改成定稿：存在的写 `hc:` 控件名与关键属性；不存在的写兜底方案。同时记录 `NumericUpDown.Value` 的类型。
Expected: 文档 §12 不再含「待核实」字样。

- [ ] **Step 4: 提交**

```bash
git add src/FloatingLyrics.App/FloatingLyrics.App.csproj tests/FloatingLyrics.App.Tests/Settings/HandyControlAvailabilityTests.cs docs/superpowers/specs/2026-12-05-handycontrol-settings-redesign-design.md
git commit -m "chore: add HandyControls and pin down control availability"
```

---

### Task 2: 主题令牌与系统主题跟随

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Theme/ThemeTokens.cs`
- Create: `src/FloatingLyrics.App/Settings/Theme/ThemeDictionary.Light.xaml`、`ThemeDictionary.Dark.xaml`
- Create: `src/FloatingLyrics.App/Settings/Theme/SystemThemeController.cs`
- Modify: `src/FloatingLyrics.App/App.xaml`（合并 HandyControl 主题字典 + 令牌字典；**保留** WPF-UI 字典，旧窗口仍要能用）
- Create: `tests/FloatingLyrics.App.Tests/Settings/ThemeTokensTests.cs`

**Interfaces:**
- Consumes: Task 1 的控件结论。
- Produces:
  - `internal sealed record ThemeTokens(IReadOnlyDictionary<string, string> Colors)`，静态成员 `ThemeTokens.Dark` / `ThemeTokens.Light`；键名与设计文档 §11 的令牌表一一对应（`WindowBackground`、`PanelBackground`、`Stroke`、`TextPrimary`、`TextSecondary`、`TextDisabled`、`Accent`、`Success`、`Warning`、`Danger`）。
  - `internal sealed class SystemThemeController`：`void Attach(Window window)`、`void Detach()`、`event Action<bool>? IsDarkChanged`、`bool IsDark { get; }`。内部监听系统主题变化并替换 `Application.Current.Resources.MergedDictionaries` 里的令牌字典。
  - XAML 资源键：令牌以 `ThemeTokens.<Key>` 形式暴露为 `SolidColorBrush`，例如 `{DynamicResource ThemeTokens.Accent}`。

- [ ] **Step 1: 写失败测试**

`ThemeTokensTests`：① `Dark` 与 `Light` 的键集合完全相同；② 十个键都存在且值是 `#RRGGBB` 或 `#AARRGGBB`；③ 设计文档 §11 里给出的具体色值与实现一致（逐个断言，例如 `Dark` 的 `Accent == "#6E9BFF"`、`Light` 的 `Accent == "#3B6FE0"`）；④ `SystemThemeController` 在 `IsDark` 变化时触发 `IsDarkChanged` 且切换后 `Application.Current.Resources["ThemeTokens.Accent"]` 可解析（用 `Xunit.StaFact`）。
Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~ThemeTokensTests"`
Expected: FAIL（类型不存在）。

- [ ] **Step 2: 实现 `ThemeTokens` 与两套字典**

`ThemeTokens.cs` 是纯数据（无 WPF 依赖）；两个 XAML 字典把每个键定义成 `SolidColorBrush`，并额外提供 HandyControl 需要的覆盖键（按钮/输入框/滑块/开关的强调色与圆角），覆盖键在两套字典里必须同名。

- [ ] **Step 3: 实现 `SystemThemeController` 并接入 `App.xaml`**

`App.xaml` 的 `MergedDictionaries` 顺序：HandyControl 主题字典 → 令牌字典 → 现有 WPF-UI 字典（保留）。控制器负责在系统主题变化时替换令牌字典并触发 `IsDarkChanged`。**本任务不改 `App.xaml.cs`**（旧的 `Wpf.Ui.Appearance.ApplicationThemeManager.ApplySystemTheme()` 暂时保留，避免旧窗口坏掉）。

- [ ] **Step 4: 跑测试并提交**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~ThemeTokensTests"` → PASS；`dotnet build FloatingLyrics.sln -c Release` → 通过。

```bash
git add src/FloatingLyrics.App/Settings/Theme src/FloatingLyrics.App/App.xaml tests/FloatingLyrics.App.Tests/Settings/ThemeTokensTests.cs
git commit -m "feat: add theme tokens and system theme controller"
```

---

### Task 3: 设置会话与恢复范围

**Files:**
- Create: `src/FloatingLyrics.App/Settings/SettingsSession.cs`
- Create: `src/FloatingLyrics.App/Settings/SettingsScopes.cs`
- Modify: `src/FloatingLyrics.App/Configuration/ConfigService.cs`（新增 `public event Action<Exception>? SaveFailed;`，在 `SaveNow()` 与 `Dispose()` 的 `catch (IOException or UnauthorizedAccessException)` 里触发）
- Create: `tests/FloatingLyrics.App.Tests/Settings/SettingsSessionTests.cs`
- Create: `tests/FloatingLyrics.App.Tests/Settings/SettingsScopesTests.cs`（替换现有 `SettingsResetScopesTests.cs`，后者删除）

**Interfaces:**
- Consumes: `ConfigService`（`Current`、`Update(Action<AppConfig>)`、`Changed`）。
- Produces:
  - `internal enum SettingsScope { Appearance, Animation, Layout, System, Lyrics }`
  - `internal static class SettingsScopes`：`static void Reset(SettingsScope scope, AppConfig config)`，白名单严格按设计文档 §14（外观含 `Animation.ColorGlow`；动效为 `Animation.*` 除 `ColorGlow`；布局为 `Layout.*`；系统为 `AutoStart` + 三个热键 + `ShowTaskbarWidget` + `FollowAnyPlayer`；歌词源为 `Lyrics.SyncOffsetSeconds`）；另有 `static void ResetAll(AppConfig config)`——依次重置 5 个范围，供 `[⋯]` 菜单的「恢复默认设置」使用。
  - `internal sealed class SettingsSession : IDisposable`：`SettingsSession(ConfigService config)`、`AppConfig Current { get; }`、`void Update(Action<AppConfig> mutate)`、`void ResetScope(SettingsScope scope)`、`event Action<AppConfig>? Changed`、`event Action<SaveStatus>? SaveStatusChanged`、`SaveStatus SaveStatus { get; }`、`void Notify(string message, bool isError = false)`、`event Action<string, bool>? Notified`、`void Dispose()`。`SaveStatus` 为 `enum { Idle, Saving, Saved, Failed }`：每次 `Update` 置 `Saving`，300ms 后置 `Saved`；收到 `ConfigService.SaveFailed` 置 `Failed` 并保持到下次成功。
  - `Update` 必须是**幂等安全**的：外部 `Changed`（磁盘热重载）只刷新 UI，不触发 `Update`（Review Focus 2）。

- [ ] **Step 1: 写失败测试**

`SettingsScopesTests`（纯逻辑，直接构造 `AppConfig`）：五个范围各自只恢复白名单字段，**其它字段保持原值**；重点断言「外观范围会改 `Animation.ColorGlow`，动效范围不会」「系统范围会改 `System.AutoStart`」「歌词源范围只改 `SyncOffsetSeconds`」；另加一条：把每个字段都改成非默认值后调 `ResetAll`，断言整份配置等于 `AppConfig.CreateDefault()`。
`SettingsSessionTests`：① `Update` 后 `SaveStatus` 依次变为 `Saving` → `Saved`；② 外部 `Changed` 不会调用 `Update`（用可计数的 mutate 回调断言 0 次）；③ `ResetScope` 只改白名单；④ `Notify` 触发 `Notified` 且带 `isError`；⑤ 触发 `ConfigService.SaveFailed` 后 `SaveStatus == Failed` 且保持。
Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~SettingsScopesTests|FullyQualifiedName~SettingsSessionTests"`
Expected: FAIL（类型不存在）。

- [ ] **Step 2: 实现 `SettingsScopes` 与 `SettingsSession`**

`SettingsScopes.Reset` 用「先 `Clone()` 出默认实例再逐字段赋值」的方式实现，避免漏字段。`SettingsSession` 订阅 `ConfigService.Changed` 与 `SaveFailed`，`Dispose` 时解除订阅并停掉自己的状态定时器。

- [ ] **Step 3: 跑测试并提交**

Run: 上面两个测试类 → PASS；`dotnet build FloatingLyrics.sln -c Release` → 通过。

```bash
git add src/FloatingLyrics.App/Settings/SettingsSession.cs src/FloatingLyrics.App/Settings/SettingsScopes.cs src/FloatingLyrics.App/Configuration/ConfigService.cs tests/FloatingLyrics.App.Tests/Settings/SettingsSessionTests.cs tests/FloatingLyrics.App.Tests/Settings/SettingsScopesTests.cs
git rm tests/FloatingLyrics.App.Tests/Settings/SettingsResetScopesTests.cs
git commit -m "feat: add settings session and scope-based reset"
```

---

### Task 4: 抽取可复用的行准备逻辑

**Files:**
- Create: `src/FloatingLyrics.App/Overlay/Rendering/LinePreparation.cs`
- Create: `src/FloatingLyrics.App/Overlay/Rendering/LinePlacement.cs`
- Create: `src/FloatingLyrics.App/Overlay/Rendering/PreviewLineFactory.cs`
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs`（`Prepare` 改为调用共享逻辑；`CreatePreviewLine` 与 `CreateAnimationSettings` 迁出；常量迁出）
- Create: `tests/FloatingLyrics.App.Tests/Overlay/LinePreparationTests.cs`

**Interfaces:**
- Consumes: `LineLayoutBuilder.Build`、`LineStyleFactory.Create`、`LineFit`、`GlyphBitmapCache`、`TextMeasurer`、`PlacementEngine.Place`、`PlacementOptions`、`LineAnimationTimeline`、`LineCompositor`、`LyricLine`/`LyricUnit`。
- Produces（`internal`，App 与 App.Tests 可见）：
  - `LinePreparation` 常量：`WindowPadding = 120`、`MinFontScale = 0.5`、`MaxWrappedRows = 2`、`TranslationScale = 0.55`、`TranslationOpacity = 0.85`、`PreviewUnitIntervalMs = 120`（值来自 `OverlayManager.cs:28-33`，迁移后值不得变）。
  - `static AnimationSettings CreateAnimationSettings(AppConfig config)`（迁自 `OverlayManager.cs:1233`）。
  - `static LinePlan Plan(LyricLine line, int lineIndex, AppConfig config, double dpiScale, PixelRect workArea, GlyphBitmapCache cache, TextMeasurer measurer, Random random, bool motionAllowed)`——包含 `OverlayManager.cs:724-809` 的全部逻辑：maxWidth/contentLimit 计算、`LineStyleFactory.Create` + `GlyphSizeSeed`、`LineLayoutBuilder.Build`、两次 `LineFit` 收敛重建。
  - `static LineSurfaceSize SurfaceSize(LineLayoutPlan plan, double dpiScale)`——`pixelWidth/pixelHeight = ceil((ContentSize + WindowPadding*2) * dpiScale)`，`offsetX = offsetY = round(WindowPadding * dpiScale)`（对应 `OverlayManager.cs:823-866`）。
  - `static int PaddingPixels(double dpiScale)`。
  - `internal sealed record LinePlan(LineStyle Style, LineLayoutPlan Plan, AnimationSettings Animation, TranslationStyle? Translation, double StyleOpacity)`；`internal readonly record struct LineSurfaceSize(int PixelWidth, int PixelHeight, int OffsetX, int OffsetY)`。
  - `LinePlacement.Place(LineLayoutPlan plan, double dpiScale, AppConfig config, PixelRect workArea, IReadOnlyList<PixelRect> occupied, Random random)` → `PixelRect`（迁自 `OverlayManager.PlaceWindow` 的参数构造，margin/gap 乘 dpiScale、`AvoidOverlap` 由调用方决定是否传 occupied）。
  - `PreviewLineFactory.Create(string text, string? translation)` → `LyricLine`（迁自 `OverlayManager.cs:1289-1314`）。

- [ ] **Step 1: 写失败测试**

`LinePreparationTests`：① 用固定种子 `Random` 与默认 `AppConfig` 对一句示例歌词 `Plan(...)`，断言 `Plan.Plan.ContentSize.Width > 0`、`StyleOpacity` 在 `[0,1]`、`SurfaceSize` 的像素尺寸 ≥ 内容尺寸且 offset 等于 `PaddingPixels(dpiScale)`；② 同一 `Random` 种子两次 `Plan` 得到相同的 `ContentSize`（确定性）；③ `MaxWidthRatio` 调小时 `ContentSize.Width` 不超过 `LineFit.ContentLimit` 的结果（长句换行/缩放仍生效）；④ `PreviewLineFactory.Create("让歌词漂浮在屏幕之上", "翻译")` 的 `Units.Count` 在 3–5 之间且拼接后等于原文；⑤ `LinePlacement.Place` 返回的矩形落在 `workArea` 内。
Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~LinePreparationTests"`
Expected: FAIL（类型不存在）。

- [ ] **Step 2: 抽出共享逻辑并让 `OverlayManager` 改为调用**

把 `Prepare` 里 724-809 的计算整段搬进 `LinePreparation.Plan`，`Prepare` 只保留 Win32 surface 创建、`LineCompositor`/`LineAnimationTimeline` 构造与 anchor 选择。`CreateAnimationSettings`、`CreatePreviewLine`、`PlaceWindow` 的参数构造、常量同样迁出。**行为必须不变**：不要改任何数值、不要改调用顺序、不要改 `Random` 消耗顺序（顺序变化会改变 3D 姿态与抖动）。

- [ ] **Step 3: 跑全量测试确认桌面层未回归**

Run: `dotnet test FloatingLyrics.sln -c Debug`
Expected: 全部 PASS（尤其 `LineLayoutTests`、`LineCompositorTests`、`LineWrapTests`、`LineFitTests`、`PerspectiveProjectionTests`、`GlyphBitmapCacheTests`）。

- [ ] **Step 4: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/Rendering/LinePreparation.cs src/FloatingLyrics.App/Overlay/Rendering/LinePlacement.cs src/FloatingLyrics.App/Overlay/Rendering/PreviewLineFactory.cs src/FloatingLyrics.App/Overlay/OverlayManager.cs tests/FloatingLyrics.App.Tests/Overlay/LinePreparationTests.cs
git commit -m "refactor: extract shared line preparation for overlay and stage"
```

---

### Task 5: 数值行、颜色字段与色板预设（HandyControl 版）

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Controls/NumericRow.cs`
- Create: `src/FloatingLyrics.App/Settings/Controls/ColorPresets.cs`
- Modify: `src/FloatingLyrics.App/Settings/Controls/ColorField.cs`（去掉 `Wpf.Ui.Controls` 依赖，预设改用 `ColorPresets`）
- Create: `tests/FloatingLyrics.App.Tests/Settings/NumericRowTests.cs`
- Modify: `tests/FloatingLyrics.App.Tests/Settings/ColorFieldTests.cs`

旧的 `NumericField.cs` 与 `NumericFieldTests.cs` **本任务保留**（5 个旧页面还在用 `Wpf.Ui` 的 `NumberBox`，无法直接换成 `NumericUpDown`），它们在 Task 14 随旧页面一起删除。

**Interfaces:**
- Consumes: Task 1 记录的 `NumericUpDown.Value` 类型与 `ValueChanged` 签名。
- Produces:
  - `internal static class NumericRow`：`static void Wire(Slider slider, NumericUpDown box)`——滑块与数字框双向同步；数字框为空/非法时**不**改滑块；外部赋值不触发写回。签名里的 `NumericUpDown` 用 Task 1 记录的实际类型。
  - `internal static class ColorPresets`：`static IReadOnlyList<string> Hex { get; }`——12 个预设，值与现有 `ColorField.Presets`（`ColorField.cs:80-94`）完全一致。
  - `ColorField` 公开行为不变（`SelectedColor`、`ColorChanged`、`CommitHexText()`、构造签名 `(TextBox hexBox, Panel swatchPanel, TextBlock errorText)`），只把按钮换成 HandyControl/原生按钮。

- [ ] **Step 1: 写失败测试**

`NumericRowTests`（`Xunit.StaFact`）：① 拖滑块后数字框同步；② 改数字框后滑块同步；③ 数字框清空/非法值时滑块不变；④ 外部同时赋值两者不产生写回。`ColorFieldTests` 保留现有 4 个用例并加一条：预设来自 `ColorPresets.Hex` 且共 12 项。
Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~NumericRowTests|FullyQualifiedName~ColorFieldTests"`
Expected: FAIL（`NumericRow` 不存在）。

- [ ] **Step 2: 实现 `NumericRow`、`ColorPresets`，改造 `ColorField`**

`NumericRow.Wire` 用一个「正在同步」标志避免双向回环；数字框值变化时把值钳制到滑块的 `Minimum`/`Maximum`。`ColorField` 里的色块按钮改用 `hc:Button`（或原生 `Button` + 令牌样式），不再 `using Wpf.Ui.Controls`。

- [ ] **Step 3: 跑测试并提交**

Run: 上述两个测试类 → PASS；`dotnet build FloatingLyrics.sln -c Release` → 通过（旧页面与 `NumericField` 未改动，不应出现编译错误）。

```bash
git add src/FloatingLyrics.App/Settings/Controls/NumericRow.cs src/FloatingLyrics.App/Settings/Controls/ColorPresets.cs src/FloatingLyrics.App/Settings/Controls/ColorField.cs tests/FloatingLyrics.App.Tests/Settings/NumericRowTests.cs tests/FloatingLyrics.App.Tests/Settings/ColorFieldTests.cs
git commit -m "refactor: add HandyControl numeric row and WPF-UI-free color field"
```

---

### Task 6: 舞台渲染器

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Stage/StageRenderer.cs`
- Create: `src/FloatingLyrics.App/Settings/Stage/StagePreviewLines.cs`
- Create: `src/FloatingLyrics.App/Settings/Stage/StageView.xaml`、`StageView.xaml.cs`
- Create: `tests/FloatingLyrics.App.Tests/Settings/StageRendererTests.cs`

**Interfaces:**
- Consumes: Task 4 的 `LinePreparation` / `LinePlacement` / `PreviewLineFactory`；`LineAnimationTimeline`（`Pop`、`ShowTranslation`、`Sample`、`HasActiveFrame`、`FrameVersion`；`musicEnergy` 传 `null`）；`LineCompositor.Render`；`GlyphBitmapCache`。
- Produces:
  - `internal sealed class StageRenderer : IDisposable`
    - `const int VirtualWidth = 1280; const int VirtualHeight = 720;`
    - `StageRenderer(int pixelWidth, int pixelHeight)`——目标缓冲尺寸（画布区域的像素尺寸）。
    - `void Rebuild(AppConfig config)`——按当前配置重建所有行（最多 `Layout.MaxVisibleLines` 行），用固定种子 `Random`（种子取自 `FL_DETERMINISTIC_SEED`，缺省用固定常量）。
    - `bool RenderFrame(TimeSpan now, double deltaSeconds, Span<byte> target, int stride)`——返回是否真的合成了新帧；`target` 是 `WriteableBitmap` 的 back buffer（`Pbgra32`、top-down、stride = 宽 × 4）。无活动帧时返回 `false` 且不写缓冲。
    - `bool NeedsFrame { get; }`——任一行的 `HasActiveFrame` 为真或 `FrameVersion` 变化。
    - `void Dispose()`——释放行缓冲、清空画布专用字形缓存。
  - `internal static class StagePreviewLines`：`static IReadOnlyList<(string Text, string? Translation)> Samples { get; }`——3 句示例，第 2 句带翻译。
  - `StageView`（`UserControl`）：内部一个 `Image` + 一个 `WriteableBitmap`；`void Start()` / `void Stop()`；`void Refresh()`（配置变更时调用 `Rebuild`）；32ms `DispatcherTimer` 驱动 `RenderFrame`；窗口不可见或最小化时自动 `Stop`。舞台底色为中性深色渐变，参考线（工作区边框、边距框、最大宽度带、间距标记）用矢量元素叠在 `Image` 之上。

- [ ] **Step 1: 写失败测试**

`StageRendererTests`（`Xunit.StaFact`）：
① `new StageRenderer(640, 360)` + `Rebuild(AppConfig.CreateDefault())` 后 `RenderFrame(TimeSpan.Zero, 0, buffer, 640*4)` 返回 `true`，且缓冲里存在 alpha > 0 的像素；
② 所有像素满足 premultiplied 约束（每个像素的 B/G/R ≤ A）；
③ 连续两帧 `now` 不变且无活动动画时，第二帧返回 `false` 且缓冲内容不变；
④ `Rebuild` 把 `Appearance.FontSize` 改大后重新渲染，非透明像素数变化；
⑤ `Dispose` 后再 `RenderFrame` 抛 `ObjectDisposedException`；`Dispose` 两次不抛；
⑥ 画布使用独立字形缓存：断言 `StageRenderer` 没有引用 `OverlayManager`，且其缓存预算为 4MB（暴露一个 `internal long GlyphCacheBudgetBytes` 便于断言）。
Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~StageRendererTests"`
Expected: FAIL（类型不存在）。

- [ ] **Step 2: 实现 `StageRenderer`**

每行流程：`LinePreparation.Plan(...)`（`dpiScale = 1.0`、`workArea = (0,0,1280,720)`）→ `LinePreparation.SurfaceSize` → 每行一个 `LineCompositor(pixelWidth, pixelHeight)` → `LineAnimationTimeline(plan, animation, motionAllowed, seed, musicEnergy: null, musicReactive: new MusicReactiveOptions(false, 0, true, maxLineScale))` → `LineCompositor.Render(行缓冲, 行宽*4, plan, sample, 1.0, styleOpacity, offsetX, offsetY)` → 按 premultiplied source-over 合成进 1280×720 舞台缓冲 → 双线性等比缩放写进 `target`。行缓冲复用一份（按最大行尺寸分配）。3 句示例循环：逐字每 120ms `Pop`、停留、触发退场（从 `Animation.ExitEffects` 里按种子随机选一个）、下一句。dust 退场若无法复用 `OverlayManager` 的粒子实现，则跳过 dust 并在 `StageRenderer` 里用 `AppLog.Info` 记一次。

- [ ] **Step 3: 实现 `StageView` 并接入**

`StageView` 负责 `WriteableBitmap` 的创建/重建（尺寸随控件 `ActualWidth/ActualHeight` × DPI 变化）、`Lock()`/`AddDirtyRect()`/`Unlock()`、32ms 定时器、可见性判断。配置变更通过 `SettingsSession.Changed` 调 `Refresh()`。**不要**在 `StageView` 里访问 `OverlayManager`。

- [ ] **Step 4: 跑测试、构建并提交**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~StageRendererTests"` → PASS；`dotnet build FloatingLyrics.sln -c Release` → 通过。

```bash
git add src/FloatingLyrics.App/Settings/Stage tests/FloatingLyrics.App.Tests/Settings/StageRendererTests.cs
git commit -m "feat: add in-window stage renderer with real lyric compositing"
```

---

### Task 7: 新设置窗口外壳与开发入口

**Files:**
- Create: `src/FloatingLyrics.App/Settings/StageSettingsWindow.xaml`、`StageSettingsWindow.xaml.cs`
- Create: `src/FloatingLyrics.App/Settings/Panels/`（本任务只放三个空面板占位：`AppearancePanel`、`AnimationPanel`、`SystemPanel`，各自只有标题与「恢复本范围默认」按钮）
- Modify: `src/FloatingLyrics.App/App.xaml.cs`（`OpenSettings` 在环境变量 `FL_STAGE_SETTINGS=1` 时打开 `StageSettingsWindow`，否则仍打开旧 `SettingsWindow`）
- Create: `tests/FloatingLyrics.App.Tests/Settings/StageSettingsWindowTests.cs`

**Interfaces:**
- Consumes: Task 2 的 `SystemThemeController` 与令牌资源；Task 3 的 `SettingsSession`；Task 6 的 `StageView`。
- Produces:
  - `internal sealed partial class StageSettingsWindow : hc:Window, IDisposable`，构造签名 `(ConfigService config, OverlayManager overlay, MonitorService monitors, LyricEngine engine, HotkeyManager hotkeys)`——与旧 `SettingsWindow` 一致，方便 Task 14 直接替换。
  - `void ShowOrActivate()`——含现有的前置逻辑（`AttachThreadInput` + `SetForegroundWindow`，见 `SettingsWindow.xaml.cs:98-148`）。
  - 顶栏：应用名、歌曲胶囊占位、「实时预览」开关（调 `OverlayManager.ShowPreview/StopPreview`，文案在「实时预览」与「停止预览」之间切换）、`[⋯]` 菜单（打开配置目录、恢复默认设置、关于——本任务只放菜单项，内容在 Task 12/13 填）。
  - 左栏：`StageView` + 拓扑占位 + 布局参数占位；右栏：三段切换（`hc:TabControl` 或 `hc:ButtonGroup`，按 Task 1 结论）+ 三个面板占位；底栏：保存状态文本 + 版本/技术栈/配置路径。
  - 范围标题右侧「恢复本范围默认」按钮 → `SettingsSession.ResetScope(scope)` + 二次确认对话框（`hc:Dialog` 或兜底模态窗口），文案「将只恢复「X」设置为默认值，确定继续吗？」。
  - 订阅 `SettingsSession.Notified`，弹出约 2 秒的轻量通知（成功绿点 / 错误红点），用 Task 1 结论里的通知控件或底栏内联文字兜底。

- [ ] **Step 1: 写失败测试**

`StageSettingsWindowTests`（`Xunit.StaFact`）：① 用真实 `ConfigService(new ConfigStore(临时路径))` + `MonitorService` 等依赖构造窗口不抛异常；② 三段切换后可见面板的标题依次是「外观」「动效」「系统」；③ 触发某个范围的恢复默认并确认后，只有该范围字段回到默认（用 `SettingsScopes` 断言）；④ `Dispose` 后再 `ShowOrActivate()` 不抛异常。
Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~StageSettingsWindowTests"`
Expected: FAIL（类型不存在）。

- [ ] **Step 2: 实现外壳 XAML 与代码隐藏**

按设计文档 §6 的线框布局；所有颜色走 `{DynamicResource ThemeTokens.*}`；数值/颜色/热键控件本任务先留占位，后续任务填充。`Dispose` 要停掉 `StageView`、解除 `SettingsSession` 订阅、停掉桌面预览。

- [ ] **Step 3: 接开发入口并验证**

`App.xaml.cs` 的 `OpenSettings` 增加分支：`Environment.GetEnvironmentVariable("FL_STAGE_SETTINGS") == "1"` 时构造 `StageSettingsWindow`。旧窗口路径保持不变。
Run: `dotnet build FloatingLyrics.sln -c Release` → 通过；`dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~StageSettingsWindowTests"` → PASS。
人工验证：`$env:FL_STAGE_SETTINGS="1"; dotnet run --project src/FloatingLyrics.App/FloatingLyrics.App.csproj`，确认新窗口能打开、三段能切换、舞台有歌词在动、旧窗口仍可用（不设环境变量）。

- [ ] **Step 4: 提交**

```bash
git add src/FloatingLyrics.App/Settings/StageSettingsWindow.xaml src/FloatingLyrics.App/Settings/StageSettingsWindow.xaml.cs src/FloatingLyrics.App/Settings/Panels src/FloatingLyrics.App/App.xaml.cs tests/FloatingLyrics.App.Tests/Settings/StageSettingsWindowTests.cs
git commit -m "feat: add stage settings window shell behind a dev flag"
```

---

### Task 8: 显示器拓扑与布局参数

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Stage/MonitorTopology.cs`（纯计算）
- Create: `src/FloatingLyrics.App/Settings/Stage/MonitorTopologyView.xaml`、`MonitorTopologyView.xaml.cs`
- Create: `src/FloatingLyrics.App/Settings/Panels/LayoutBar.xaml`、`LayoutBar.xaml.cs`
- Create: `tests/FloatingLyrics.App.Tests/Settings/MonitorTopologyTests.cs`

**Interfaces:**
- Consumes: `MonitorService.GetMonitors()` / `Changed`；`SettingsSession`；Task 5 的 `NumericRow`；Task 6 的 `StageRenderer`（布局参数变化要 `Rebuild`）。
- Produces:
  - `internal static class MonitorTopology`：`static IReadOnlyList<MonitorBox> Layout(IReadOnlyList<MonitorInfo> monitors, double canvasWidth, double canvasHeight, double padding)`——返回每个显示器在画布上的矩形（保持真实比例、整体居中）；`internal sealed record MonitorBox(string Id, Rect Bounds, bool IsPrimary)`。
  - `MonitorTopologyView`：点击某个显示器切换 `Layout.Monitors` 里的启用状态（全不选 = 全部启用）；在启用的显示器上画当前落点示意框；`MonitorService.Changed` 时重算。
  - `LayoutBar`：同屏句数（1–5）、屏幕边距（0–200 px）、歌词间距（0–100 px）、最大宽度比例（30–100 %）、避免遮挡开关；每项「滑块 + 数字框 + 单位」；变更经 `SettingsSession.Update` 写回并触发 `StageRenderer.Rebuild`。

- [ ] **Step 1: 写失败测试**

`MonitorTopologyTests`：① 两个 1920×1080 并排的显示器在 600×200 画布上得到的两个矩形不重叠、宽高比与真实一致、整体在画布内；② 单显示器时矩形居中；③ `padding` 生效；④ 拓扑变化（模拟 `MonitorService.Changed` 后的新列表）重算结果正确；⑤ `Layout.Monitors` 为空时所有显示器都视为启用。
Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~MonitorTopologyTests"`
Expected: FAIL。

- [ ] **Step 2: 实现拓扑计算、视图与布局条**

`MonitorTopology` 是纯函数（无 WPF 依赖，用 `System.Windows.Rect`）。`MonitorTopologyView` 用 `ItemsControl` + `Border` 画矩形，点击切换启用。`LayoutBar` 用 `NumericRow.Wire` 接滑块与 `hc:NumericUpDown`。

- [ ] **Step 3: 跑测试、构建并提交**

Run: 上述测试 → PASS；`dotnet build FloatingLyrics.sln -c Release` → 通过。人工验证：新窗口里改同屏句数/边距/最大宽度，舞台立即变化。

```bash
git add src/FloatingLyrics.App/Settings/Stage/MonitorTopology.cs src/FloatingLyrics.App/Settings/Stage/MonitorTopologyView.xaml src/FloatingLyrics.App/Settings/Stage/MonitorTopologyView.xaml.cs src/FloatingLyrics.App/Settings/Panels/LayoutBar.xaml src/FloatingLyrics.App/Settings/Panels/LayoutBar.xaml.cs tests/FloatingLyrics.App.Tests/Settings/MonitorTopologyTests.cs
git commit -m "feat: add monitor topology and layout controls on the stage"
```

---

### Task 9: 外观面板

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml`、`AppearancePanel.xaml.cs`
- Create: `tests/FloatingLyrics.App.Tests/Settings/AppearancePanelTests.cs`

**Interfaces:**
- Consumes: `SettingsSession`；Task 5 的 `NumericRow` / `ColorField` / `ColorPresets`；`LineStyleFactory` 的调色板定义（`NeonPalette`/`CandyPalette`/`CoolPalette`/`WarmPalette`，`LineStyleFactory.cs:37-71`）。
- Produces: 面板覆盖设计文档 §7「外观」范围的全部条目——字体（系统字体下拉，复用现有 `Fonts.SystemFontFamilies` 枚举逻辑）、字号（20–160）、字重、整体透明度（20–100 %）、大小随机方式、字号随机幅度（0–30 %）、颜色模式、调色板、单色、启用描边、描边颜色、描边粗细（0–5）、光晕强度（0–100 %）、彩色光晕、拆分方式、翻译副行。自定义色板编辑器的挂载点留到 Task 10。

- [ ] **Step 1: 写失败测试**

`AppearancePanelTests`（`Xunit.StaFact`）：① 面板可构造；② 把 `Appearance.OutlineEnabled` 置 false 后，描边颜色/粗细行 `IsEnabled == false`，重新置 true 后恢复；③ 颜色模式切到「单色」时调色板行禁用、切到「随机彩色」时单色输入禁用；④ 改字号滑块后 `Config.Current.Appearance.FontSize` 同步且被钳制在 20–160；⑤ 输入非法 hex 时不写回配置且错误行可见。
Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~AppearancePanelTests"`
Expected: FAIL。

- [ ] **Step 2: 实现面板**

分组与顺序按设计文档 §7；每个数值项用 `NumericRow`；颜色项用 `ColorField`；所有开关用 Task 1 结论里的开关控件；联动禁用用 `IsEnabled` 绑定 + 45% 透明度 + 行尾提示。

- [ ] **Step 3: 跑测试、构建并提交**

Run: 上述测试 → PASS；`dotnet build FloatingLyrics.sln -c Release` → 通过。人工验证：改字体/字号/颜色/描边/光晕，舞台立即变化。

```bash
git add src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml.cs tests/FloatingLyrics.App.Tests/Settings/AppearancePanelTests.cs
git commit -m "feat: add appearance inspector panel"
```

---

### Task 10: 自定义色板编辑器

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Controls/PaletteEditor.cs`
- Create: `src/FloatingLyrics.App/Settings/Controls/PaletteEditorView.xaml`、`PaletteEditorView.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml(.cs)`（挂载编辑器，仅在调色板 = 自定义 时可见）
- Modify: `src/FloatingLyrics.Core/Config/AppConfig.cs`（`Normalize()` 里 `CustomPalette` 截断到前 16 项）
- Create: `tests/FloatingLyrics.App.Tests/Settings/PaletteEditorTests.cs`
- Modify: `tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs`（新增截断用例）

**Interfaces:**
- Consumes: `ColorHex`、`ColorPresets`、`SettingsSession`。
- Produces:
  - `internal sealed class PaletteEditor`：`IReadOnlyList<string> Colors { get; }`、`bool CanAdd { get; }`、`bool TryAdd(string hex)`、`bool TryUpdate(int index, string hex)`、`void RemoveAt(int index)`、`void Move(int fromIndex, int toIndex)`、`event EventHandler<IReadOnlyList<string>>? Changed`、`void Load(IReadOnlyList<string> colors)`。上限 16（`const int MaxColors = 16`）；非法 hex 返回 `false` 且不改状态。
  - `AppConfig.Normalize()` 对 `CustomPalette` 在去重后 `Take(16)`。

- [ ] **Step 1: 写失败测试**

`PaletteEditorTests`：① `TryAdd` 合法 hex 成功、非法 hex 失败且列表不变；② 加到 16 个后 `CanAdd == false` 且 `TryAdd` 失败；③ `RemoveAt` / `Move` 正确改变顺序；④ `TryUpdate` 非法值不改；⑤ 空列表时 `Colors` 为空（回退到霓虹由 `LineStyleFactory.ResolveCustomPalette` 负责）。`AppConfigTests` 新增：`CustomPalette` 给 20 个合法 hex 时 `Normalize()` 后只剩前 16 个且顺序不变；`Clone()` 保留截断后的列表。
Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~PaletteEditorTests"` 与 `dotnet test tests/FloatingLyrics.Core.Tests --filter "FullyQualifiedName~AppConfigTests"`
Expected: FAIL。

- [ ] **Step 2: 实现编辑器与模型截断**

色块 20×20、圆角 3；悬停出「×」删除；点击原地展开「色块 + `#RRGGBB` 文本框 + 12 个预设色」；末尾虚线「+」块添加；拖拽排序（用 `hc:` 或原生拖放实现）；空列表显示「自定义色板为空，将回退为霓虹色板」+「+ 添加颜色」；到上限时「+」禁用并提示。

- [ ] **Step 3: 跑测试、构建并提交**

Run: 上述两个测试命令 → PASS；`dotnet build FloatingLyrics.sln -c Release` → 通过。

```bash
git add src/FloatingLyrics.App/Settings/Controls/PaletteEditor.cs src/FloatingLyrics.App/Settings/Controls/PaletteEditorView.xaml src/FloatingLyrics.App/Settings/Controls/PaletteEditorView.xaml.cs src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml.cs src/FloatingLyrics.Core/Config/AppConfig.cs tests/FloatingLyrics.App.Tests/Settings/PaletteEditorTests.cs tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs
git commit -m "feat: add custom palette editor"
```

---

### Task 11: 动效面板

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Controls/ExitEffectSelection.cs`（纯逻辑）
- Create: `src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml`、`AnimationPanel.xaml.cs`
- Create: `tests/FloatingLyrics.App.Tests/Settings/ExitEffectSelectionTests.cs`
- Create: `tests/FloatingLyrics.App.Tests/Settings/AnimationPanelTests.cs`

**Interfaces:**
- Consumes: `SettingsSession`；Task 5 的 `NumericRow`。
- Produces:
  - `internal sealed class ExitEffectSelection`：`IReadOnlyList<ExitEffect> Selected { get; }`、`bool IsLocked(ExitEffect effect)`（仅剩 1 个已选时该选项被锁）、`bool TryToggle(ExitEffect effect, bool on)`（取消最后一个已选项返回 `false`）、`void Load(IReadOnlyList<ExitEffect> effects)`。
  - 面板覆盖设计文档 §7「动效」范围全部条目：入场 3 个开关、退场 9 项多选 chip + 旧句淡出时长、节奏 3 项、音乐律动 2 项、3D 透视折叠组 6 项、漂浮与抖动折叠组 4 项、故障特效折叠组 4 项；折叠组收起时标题右侧显示状态摘要。

- [ ] **Step 1: 写失败测试**

`ExitEffectSelectionTests`：① 取消最后一个已选项返回 `false` 且 `Selected` 不变；② 剩 1 个已选时 `IsLocked` 为真、其余项仍可勾选；③ `Load` 去重并保持顺序；④ 勾选/取消后 `Selected` 与 `Animation.ExitEffects` 一致。`AnimationPanelTests`（`Xunit.StaFact`）：① 面板可构造；② 关掉「音乐律动」后律动强度行 `IsEnabled == false`；③ 关掉「3D 透视」后 6 个子项禁用；④ 三个折叠组默认收起且摘要文本非空。
Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~ExitEffectSelectionTests|FullyQualifiedName~AnimationPanelTests"`
Expected: FAIL。

- [ ] **Step 2: 实现选择逻辑与面板**

退场 chip 用 `hc:ToggleButton`（或 Task 1 结论的等价控件）；锁定项保持选中但不可取消，悬停提示「至少保留一个退场效果」。折叠组用 `hc:Expander`（或兜底），摘要文本由代码隐藏/显示时更新。

- [ ] **Step 3: 跑测试、构建并提交**

Run: 上述测试 → PASS；`dotnet build FloatingLyrics.sln -c Release` → 通过。人工验证：改入场/退场/3D/漂浮/故障，舞台立即变化；退场只剩一项时无法取消。

```bash
git add src/FloatingLyrics.App/Settings/Controls/ExitEffectSelection.cs src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml.cs tests/FloatingLyrics.App.Tests/Settings/ExitEffectSelectionTests.cs tests/FloatingLyrics.App.Tests/Settings/AnimationPanelTests.cs
git commit -m "feat: add animation inspector panel"
```

---

### Task 12: 系统面板（热键 / 启动 / 维护 / 关于）

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Controls/HotkeySettingsController.cs`（纯逻辑 + 委托注入）
- Create: `src/FloatingLyrics.App/Settings/AboutInfo.cs`
- Create: `src/FloatingLyrics.App/Settings/Panels/SystemPanel.xaml`、`SystemPanel.xaml.cs`
- Create: `tests/FloatingLyrics.App.Tests/Settings/HotkeySettingsControllerTests.cs`
- Create: `tests/FloatingLyrics.App.Tests/Settings/AboutInfoTests.cs`

**Interfaces:**
- Consumes: `HotkeyField`（保留现有实现，构造签名 `(TextBox box, TextBlock errorText, string accessibleName)`，见 `HotkeyField.cs:22`）、`HotkeyFormat` / `HotkeyEditState` / `HotkeyLoadPolicy`（保留）、`AutoStart.SetEnabled(bool)` / `AutoStart.IsEnabled()`、`AppPaths.Root` / `AppPaths.ConfigFile`、`SettingsSession`。
- Produces:
  - `internal sealed class HotkeySettingsController`：构造接收 `(Func<string, string, string, HotkeyRegistrationResult> register, Action<AppConfig> persist)`；`HotkeySaveResult Save(string toggle, string pause, string settings)`——成功时 `persist` 写入三个字段并返回成功；任一失败时用**已保存**的组合重新 `register` 回滚，返回带失败明细的结果。`internal sealed record HotkeySaveResult(bool Succeeded, string Message, IReadOnlyList<HotkeyFailure> Failures)`。
  - `internal static class AboutInfo`：`static string Version()`（优先 `AssemblyInformationalVersionAttribute`，否则程序集版本 `ToString(3)`）、`static string ConfigPath()`、`static string TechStack()`（`.NET 10 · WPF · SMTC`）、`static string PrivacyNotice()`（设计文档 §7 的隐私文案）。
  - 面板覆盖设计文档 §7「系统」范围：开机自动启动、显示任务栏小组件、跟随任意播放器（实验性）、全屏置顶说明、三个热键捕获框 + 「保存热键」+ 状态行、打开配置目录、恢复默认设置（调 `SettingsScopes.ResetAll`，二次确认文案「将恢复全部设置为默认值，确定继续吗？」）、关于。

- [ ] **Step 1: 写失败测试**

`HotkeySettingsControllerTests`：① 三个组合全部注册成功 → `persist` 被调用且写入新值；② 第二个组合失败 → 用**旧**组合重新注册（断言 `register` 被调用两次，第二次参数等于旧值）、`persist` **不**被调用、结果带失败明细（Review Focus 5）；③ 空组合视为禁用且注册成功。`AboutInfoTests`：`Version()` 非空、`ConfigPath()` 以 `FloatingLyrics` 结尾、`TechStack()` 与 `PrivacyNotice()` 与设计文档文案一致。
Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~HotkeySettingsControllerTests|FullyQualifiedName~AboutInfoTests"`
Expected: FAIL。

- [ ] **Step 2: 实现控制器、`AboutInfo` 与面板**

热键保存流程严格照搬现有 `SystemPage.OnSaveHotkeysClick`（`SystemPage.xaml.cs:203-251`）的语义：先 `TryRegister` 新值，失败则用 `Config.Current.System` 的已保存值回滚并标红对应输入框，成功才 `Config.Update` 持久化。开机自启照搬 `OnAutoStartChanged`（`SystemPage.xaml.cs:160-201`）：写注册表后回读实际值，失败时把开关拨回实际值并提示「开机自启设置失败，请检查系统权限」。

- [ ] **Step 3: 跑测试、构建并提交**

Run: 上述测试 → PASS；`dotnet build FloatingLyrics.sln -c Release` → 通过。人工验证：设一个热键保存成功；设一个冲突热键确认整体回滚并提示。

```bash
git add src/FloatingLyrics.App/Settings/Controls/HotkeySettingsController.cs src/FloatingLyrics.App/Settings/AboutInfo.cs src/FloatingLyrics.App/Settings/Panels/SystemPanel.xaml src/FloatingLyrics.App/Settings/Panels/SystemPanel.xaml.cs tests/FloatingLyrics.App.Tests/Settings/HotkeySettingsControllerTests.cs tests/FloatingLyrics.App.Tests/Settings/AboutInfoTests.cs
git commit -m "feat: add system inspector panel with hotkey save and rollback"
```

---

### Task 13: 诊断胶囊与歌词源浮层

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Controls/DiagnosticsText.cs`（纯函数）
- Create: `src/FloatingLyrics.App/Settings/Panels/DiagnosticsFlyout.xaml`、`DiagnosticsFlyout.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/StageSettingsWindow.xaml(.cs)`（顶栏胶囊绑定浮层）
- Create: `tests/FloatingLyrics.App.Tests/Settings/DiagnosticsTextTests.cs`

**Interfaces:**
- Consumes: `LyricEngine.StatusChanged`（`Action<string>`）、`LyricEngine.Status`、`LyricEngine.CurrentSample`（`PlaybackSample?`）、`LyricEngine.RematchCurrentSong()`（`LyricEngine.cs:102-162`）；`SettingsSession`。
- Produces:
  - `internal static class DiagnosticsText`：`static string SongTitle(PlaybackSample? sample)`（无样本时「未检测到正在播放的歌曲」）、`static string SongArtist(PlaybackSample? sample)`、`static string CapsuleSummary(PlaybackSample? sample, string status)`、`static bool ShouldShowSmtcGuide(PlaybackSample? sample, string status, TimeSpan waiting)`（长时间无网易云会话时为真）。
  - `DiagnosticsFlyout`：来源 ID（只读可复制）、匹配状态全文、「重新匹配当前歌曲」主按钮、同步偏移（-5 ~ 5 s，滑块 + 数字框 + 单位）、可关闭的 SMTC 指引横幅（文案取设计文档 §7 第 59 项）。

- [ ] **Step 1: 写失败测试**

`DiagnosticsTextTests`：① `sample == null` 时标题为「未检测到正在播放的歌曲」；② 有样本时标题/歌手取自样本；③ `CapsuleSummary` 在无样本时包含状态文字；④ `ShouldShowSmtcGuide` 在「无样本 + 等待超过阈值」时为真、有样本时为假。
Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~DiagnosticsTextTests"`
Expected: FAIL。

- [ ] **Step 2: 实现文本函数与浮层，并接到顶栏胶囊**

订阅 `LyricEngine.StatusChanged` 刷新状态文字；`CurrentSample` 变化时刷新歌名/歌手（用现有轮询或事件，行为与旧 `PlaybackPage` 一致）。点击「重新匹配当前歌曲」调 `RematchCurrentSong()` 并发一条通知。浮层关闭时解除订阅。

- [ ] **Step 3: 跑测试、构建并提交**

Run: 上述测试 → PASS；`dotnet build FloatingLyrics.sln -c Release` → 通过。人工验证：网易云播放时胶囊显示歌名与状态；点开浮层能重新匹配；改同步偏移生效。

```bash
git add src/FloatingLyrics.App/Settings/Controls/DiagnosticsText.cs src/FloatingLyrics.App/Settings/Panels/DiagnosticsFlyout.xaml src/FloatingLyrics.App/Settings/Panels/DiagnosticsFlyout.xaml.cs src/FloatingLyrics.App/Settings/StageSettingsWindow.xaml src/FloatingLyrics.App/Settings/StageSettingsWindow.xaml.cs tests/FloatingLyrics.App.Tests/Settings/DiagnosticsTextTests.cs
git commit -m "feat: add song capsule and diagnostics flyout"
```

---

### Task 14: 切换入口、移除 WPF-UI、清理与全量验收

**Files:**
- Modify: `src/FloatingLyrics.App/App.xaml`（移除 `ui:ThemesDictionary` / `ui:ControlsDictionary`，只留 HandyControl + 令牌字典）
- Modify: `src/FloatingLyrics.App/App.xaml.cs`（移除 `Wpf.Ui.Appearance.ApplicationThemeManager.ApplySystemTheme()`，改用 `SystemThemeController`；`OpenSettings` 直接构造新窗口，去掉 `FL_STAGE_SETTINGS` 分支；`OnSettingsWindowClosed` / `Dispose` 跟随新类型）
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`（移除 `WPF-UI` PackageReference）
- Rename: `src/FloatingLyrics.App/Settings/StageSettingsWindow.xaml(.cs)` → `SettingsWindow.xaml(.cs)`（类名与 `x:Class` 同步改）
- Delete: `src/FloatingLyrics.App/Settings/Pages/`（5 个页面 + `SettingsResetScopes.cs`）、`src/FloatingLyrics.App/Settings/SettingsPageBase.cs`、`src/FloatingLyrics.App/Settings/SettingsPageProvider.cs`、`src/FloatingLyrics.App/Settings/Controls/NumericField.cs`
- Delete: `tests/FloatingLyrics.App.Tests/Settings/SettingsResetScopesTests.cs`、`tests/FloatingLyrics.App.Tests/Settings/NumericFieldTests.cs`（若仍存在）
- Modify: `tests/FloatingLyrics.App.Tests/FloatingLyrics.App.Tests.csproj`（确认不再传递依赖 WPF-UI）

**Interfaces:**
- Consumes: Task 2 的 `SystemThemeController`；Task 7 的窗口构造签名。
- Produces: 设置窗口正式切换为新版；仓库内不再有任何 `Wpf.Ui` / `lepo.co` 引用。

- [ ] **Step 1: 切换入口并移除 WPF-UI**

按上面的文件清单改完；`OpenSettings` 直接 `new SettingsWindow(...)`（新实现），去掉环境变量分支。`App.xaml.cs` 的主题初始化改为 `new SystemThemeController().Attach(window)`（在窗口创建后）。
Run: `dotnet build FloatingLyrics.sln -c Release`
Expected: 编译通过。

- [ ] **Step 2: 全库确认无 WPF-UI 残留**

Run: `grep -rn "Wpf.Ui\|lepo.co" src tests --include=*.cs --include=*.xaml --include=*.csproj`（用 Grep 工具）
Expected: 无匹配。

- [ ] **Step 3: 跑全量测试**

Run: `dotnet test FloatingLyrics.sln -c Debug`
Expected: 全部 PASS。若有测试仍引用已删除类型，按本计划对应任务的新测试替换。

- [ ] **Step 4: 功能与性能验收**

Run:
- `dotnet build FloatingLyrics.sln -c Release` → 通过
- `pwsh -File tools/measure-memory.ps1 -Minutes 10`（设置窗口关闭）→ 私有工作集最大值 ≤100MB
- 设置窗口打开并停留时再跑一次 → 同样 ≤100MB，且桌面歌词动画无卡顿（Review Focus 4）
- `dotnet run --project src/FloatingLyrics.App/FloatingLyrics.App.csproj -- --preview` → 20 秒示例循环正常退出

人工走查清单：66 个设置项逐项可调且自动保存；5 个范围的恢复默认只影响本范围；热键保存与冲突回滚；自定义色板增删改排序与 16 色上限；退场至少保留一个；舞台与桌面观感一致（字体、3D、描边、光晕、逐字与退场节奏）。

- [ ] **Step 5: 提交**

```bash
git add -A
git commit -m "refactor: switch settings window to HandyControl stage design and drop WPF-UI"
```
