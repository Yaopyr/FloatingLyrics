# 设置问题修复与设置项清理 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 修复设置窗口任务栏无法恢复的 bug，让检查更新在系统页可见，删除两个无效设置，把故障特效改为按组件多选，重命名两个静态抖动设置，并在关于页加入仓库链接。

**Architecture:** Core 配置模型先完成字段删除与故障组件列表迁移；App 层更新动画设置映射、更新检查结果类型与设置面板；设置窗口用一条 `HwndSource` 消息钩子修复任务栏恢复。所有行为变化都有对应单测，旧 `config.json` 保持可加载。

**Tech Stack:** .NET 10 / WPF / HandyControl 3.5.2 / xUnit + Xunit.StaFact

**Spec:** `docs/superpowers/specs/2026-12-06-settings-fixes-and-cleanup-design.md`

## Global Constraints

- 目标框架 .NET 10，x64；`FloatingLyrics.Core` 不得引用 WPF/WinForms/Win32 P/Invoke。
- 配置字段变更必须同时更新 `AppConfig.Clone()` 与 `AppConfig.Normalize()`。
- 旧 `config.json` 必须能加载；未知字段忽略；`glitchBurst` / `glitchPersistent` 迁移为组件列表后行为不变。
- 面向用户的 UI 文案用中文；代码注释与日志用英文。
- 不新增 NuGet 依赖；沿用现有 HandyControl 控件与 `ChipToggleStyle`。
- 测试用 xUnit；需要 STA 的用例使用 `StaFact` 并通过 `WpfTestHost.Run`。
- 提交信息末尾带 `Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>`。
- 每个提交前先 `git status` 核对暂存内容；不要用 `git add -A`。
- 构建/测试：`dotnet build FloatingLyrics.sln -c Release`、`dotnet test FloatingLyrics.sln -c Debug`。若 testhost 在仓库内被拒绝访问（Low 完整性工作区），在仓库外的普通 `git worktree` 中执行测试。
- 环境修复已就地完成：桌面 exe 现在是 Medium。手动验收前重启应用；当前运行中的旧实例仍是 Low。

## Review Focus

- 旧配置 `glitchBurst/glitchPersistent: true`：迁移后视觉必须与现在一致；用户清空所有 chip 后，重新加载不得复活故障。
- 任务栏真实点击（非测试消息）必须能让最小化的设置窗口恢复。
- 手动检查更新在断网、GitHub 404、后台检查正占用检查锁时不得误报“已是最新”，也不得阻塞 UI。
- 设置窗口在检查更新途中关闭：异步回调不得写入已销毁的控件。
- 从旧 `config.json` 删除 `splitMode` / `perspectiveDirection` 后，配置仍能加载且歌词渲染不变。

---

### Task 1: 删除两个无效设置（拆分方式、3D 透视方向）

**Files:**
- Modify: `src/FloatingLyrics.Core/Config/AppConfig.cs`
- Modify: `src/FloatingLyrics.Core/Lyrics/PerspectiveLayout.cs`
- Modify: `src/FloatingLyrics.App/Overlay/AnimationSettings.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LinePreparation.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineLayoutBuilder.cs`
- Modify: `src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/SettingsScopes.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Lyrics/PerspectiveLayoutTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/AnimationPanelTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/SettingsScopesTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/SettingsWindowTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineLayoutTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineRenderSurfaceTests.cs`

**Interfaces:**
- Consumes: 无。
- Produces:
  - `PerspectiveLayout.Resolve(double yawMax, double pitchMax, double rollMax, double strength, double intensity, double directionRandom, double rollRandom) -> PerspectivePose`（去掉 `PerspectiveDirection direction`）。
  - `AnimationSettings` 不再包含 `PerspectiveDirection Direction`。
  - `PerspectiveDirection` 与 `LyricSplitMode` 枚举、`AnimationConfig.PerspectiveDirection`、`LyricConfig.SplitMode` 全部删除。

- [ ] **Step 1: 改写 Core 测试（先失败）**

`PerspectiveLayoutTests` 删除所有传 `PerspectiveDirection` 的用例，改为：

```csharp
[Fact]
public void Resolve_RandomSignFollowsDirectionRandom()
{
    var positive = PerspectiveLayout.Resolve(
        20, 0, 0, 0.5, intensity: 0.5, directionRandom: 0.4, rollRandom: 0);
    var negative = PerspectiveLayout.Resolve(
        20, 0, 0, 0.5, intensity: 0.5, directionRandom: -0.4, rollRandom: 0);

    Assert.Equal(10, positive.YawDegrees, 9);
    Assert.Equal(-10, negative.YawDegrees, 9);
}
```

`AppConfigTests` 删除 `Defaults_...PerspectiveDirection`、`Normalize_...PerspectiveDirection`、`Clone_...PerspectiveDirection` 与 `Lyrics.SplitMode` 的默认值/非法值用例，并新增一条旧字段兼容用例：

```csharp
[Fact]
public void OldConfigWithRemovedFields_StillLoads()
{
    const string json = """
        {"lyrics":{"splitMode":"word"},"animation":{"perspectiveDirection":"leftFarRightNear","elastic":false}}
        """;
    var config = JsonSerializer.Deserialize<AppConfig>(
        json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    config.Normalize();

    Assert.False(config.Animation.Elastic);
}
```

- [ ] **Step 2: 运行 Core 测试确认失败**

Run: `dotnet test tests/FloatingLyrics.Core.Tests --filter "FullyQualifiedName~PerspectiveLayoutTests|FullyQualifiedName~AppConfigTests"`
Expected: 编译失败，提示 `PerspectiveDirection` / `SplitMode` 不存在或参数数量不匹配。

- [ ] **Step 3: 删除 Core 字段并改签名**

- `AppConfig.cs`：删除 `LyricSplitMode`、`PerspectiveDirection` 枚举、`AnimationConfig.PerspectiveDirection`、`LyricConfig.SplitMode`，以及 `Clone()` 对应行与 `Normalize()` 对应分支。
- `PerspectiveLayout.cs`：去掉 `direction` 参数与 `using FloatingLyrics.Core.Config;`；符号固定为 `directionRandom >= 0 ? 1 : -1`。

- [ ] **Step 4: 更新 App 调用点与 UI**

- `AnimationSettings` 删除 `Direction` 参数；`LinePreparation.CreateAnimationSettings` 删除对应实参；`LineLayoutBuilder` 调用 `PerspectiveLayout.Resolve` 时去掉 direction 实参。
- `AppearancePanel.xaml` 删除“拆分方式”整行（原 444–457 行）；`.xaml.cs` 删除 `SplitModeOptions`、订阅、`ApplyConfig` 回显、`OnSelectionChanged` 分支与 `LoadOptions` 赋值。
- `AnimationPanel.xaml` 删除“透视方向”整行（原 459–474 行）；`.xaml.cs` 删除 `PerspectiveDirectionOptions`、订阅、回显、`UpdateEnabledStates` 引用、`OnSelectionChanged` 分支与 `LoadOptions` 赋值。
- `SettingsScopes.cs` 删除 `Lyrics.SplitMode` 与 `PerspectiveDirection` 的复位行，并更新第 153 行注释为只提 `ShowTranslation`。
- 测试 helper：`LineAnimationTimelineTests.CreateAnimation`、`LineLayoutTests`、`LineRenderSurfaceTests` 删除 `Direction: PerspectiveDirection.Random` 实参。

- [ ] **Step 5: 更新设置测试**

- `AnimationPanelTests.PerspectiveOff_...` 删除 `PerspectiveDirectionRow` 断言。
- `SettingsScopesTests.Whitelist` 删除 `Lyrics.SplitMode` 与 `Animation.PerspectiveDirection`；`SettingsWindowTests` 删除 `SplitMode` 断言。

- [ ] **Step 6: 运行目标测试并构建**

Run:
`dotnet test tests/FloatingLyrics.Core.Tests --filter "FullyQualifiedName~PerspectiveLayoutTests|FullyQualifiedName~AppConfigTests"`
`dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~AnimationPanelTests|FullyQualifiedName~SettingsScopesTests|FullyQualifiedName~SettingsWindowTests|FullyQualifiedName~LineAnimationTimelineTests|FullyQualifiedName~LineLayoutTests|FullyQualifiedName~LineRenderSurfaceTests"`
`dotnet build FloatingLyrics.sln -c Release`
Expected: 全部通过。

- [ ] **Step 7: 提交**

```bash
git add src/FloatingLyrics.Core/Config/AppConfig.cs src/FloatingLyrics.Core/Lyrics/PerspectiveLayout.cs src/FloatingLyrics.App/Overlay src/FloatingLyrics.App/Settings tests/FloatingLyrics.Core.Tests tests/FloatingLyrics.App.Tests
git commit -m "refactor: remove dead split mode and perspective direction settings" -m "Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>"
```

---

### Task 2: 故障特效按组件多选

**Files:**
- Modify: `src/FloatingLyrics.Core/Config/AppConfig.cs`
- Modify: `src/FloatingLyrics.App/Overlay/AnimationSettings.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LinePreparation.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineAnimationTimeline.cs`
- Modify: `src/FloatingLyrics.App/Settings/SettingsScopes.cs`
- Modify: `src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineLayoutTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineRenderSurfaceTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/AnimationPanelTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/SettingsScopesTests.cs`

**Interfaces:**
- Consumes: Task 1 的 `AnimationSettings`（已无 `Direction`）。
- Produces:
  - `enum GlitchBurstEffect { RgbSplit, Slice, Static, LineShift, OpacityDip }`
  - `enum GlitchPersistentEffect { RgbSplit, Scanline, Static }`
  - `AnimationConfig.GlitchBurstEffects: List<GlitchBurstEffect>`、`AnimationConfig.GlitchPersistentEffects: List<GlitchPersistentEffect>`
  - `AnimationSettings(..., IReadOnlyList<GlitchBurstEffect> GlitchBurstEffects, IReadOnlyList<GlitchPersistentEffect> GlitchPersistentEffects, double GlitchIntensity, double GlitchIntervalSeconds)`
  - `AnimationPanel.GlitchBurstChip(GlitchBurstEffect) -> ToggleButton`、`AnimationPanel.GlitchPersistentChip(GlitchPersistentEffect) -> ToggleButton`
  - XAML：`GlitchBurstChips`、`GlitchPersistentChips`（`WrapPanel`）

- [ ] **Step 1: 写 Core 配置测试（先失败）**

在 `AppConfigTests` 增加：

```csharp
[Fact]
public void Defaults_HaveNoGlitchComponents()
{
    var c = AppConfig.CreateDefault();
    Assert.Empty(c.Animation.GlitchBurstEffects);
    Assert.Empty(c.Animation.GlitchPersistentEffects);
}

[Fact]
public void Normalize_FiltersDedupesAndOrdersGlitchComponents()
{
    var c = AppConfig.CreateDefault();
    c.Animation.GlitchBurstEffects =
        [GlitchBurstEffect.Slice, (GlitchBurstEffect)99, GlitchBurstEffect.Slice, GlitchBurstEffect.RgbSplit];

    c.Normalize();

    Assert.Equal(
        new[] { GlitchBurstEffect.RgbSplit, GlitchBurstEffect.Slice },
        c.Animation.GlitchBurstEffects);
}

[Fact]
public void Normalize_MigratesLegacyGlitchSwitchesToAllComponents()
{
    const string json = """
        {"animation":{"glitchBurst":true,"glitchPersistent":true}}
        """;
    var config = JsonSerializer.Deserialize<AppConfig>(
        json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    config.Normalize();

    Assert.Equal(Enum.GetValues<GlitchBurstEffect>(), config.Animation.GlitchBurstEffects);
    Assert.Equal(Enum.GetValues<GlitchPersistentEffect>(), config.Animation.GlitchPersistentEffects);
    Assert.False(config.Animation.GlitchBurst);
    Assert.False(config.Animation.GlitchPersistent);
}

[Fact]
public void Normalize_DoesNotReviveLegacySwitchesAfterTheListWasCleared()
{
    var c = AppConfig.CreateDefault();
    c.Animation.GlitchBurst = true;
    c.Normalize();
    c.Animation.GlitchBurstEffects.Clear();

    c.Normalize();

    Assert.Empty(c.Animation.GlitchBurstEffects);
}

[Fact]
public void Clone_DeepCopiesGlitchComponentLists()
{
    var c = AppConfig.CreateDefault();
    c.Animation.GlitchBurstEffects = [GlitchBurstEffect.RgbSplit];

    var clone = c.Clone();
    clone.Animation.GlitchBurstEffects.Add(GlitchBurstEffect.Slice);

    Assert.Single(c.Animation.GlitchBurstEffects);
}
```

- [ ] **Step 2: 运行 Core 测试确认失败**

Run: `dotnet test tests/FloatingLyrics.Core.Tests --filter "FullyQualifiedName~AppConfigTests"`
Expected: 编译失败，`GlitchBurstEffects` 不存在。

- [ ] **Step 3: 实现 Core 配置**

- 增加两个枚举（放在 `AppConfig.cs` 现有枚举区）。
- `AnimationConfig` 增加两个列表，默认 `[]`；保留旧 `GlitchBurst` / `GlitchPersistent` 并加一行注释说明仅用于迁移。
- `Clone()` 复制两个列表与旧开关。
- `Normalize()`：先按 `Enum.GetValues<T>().Where(list.Contains)` 过滤、去重、按枚举顺序排序；若结果为空且旧开关为 `true`，填入全部组件；最后把旧开关置 `false`。

- [ ] **Step 4: 运行 Core 测试确认通过**

Run: `dotnet test tests/FloatingLyrics.Core.Tests --filter "FullyQualifiedName~AppConfigTests"`
Expected: PASS。

- [ ] **Step 5: 写时间线测试（先失败）**

在 `LineAnimationTimelineTests` 中把 helper 改为：

```csharp
private static readonly GlitchBurstEffect[] AllBurst = Enum.GetValues<GlitchBurstEffect>();
private static readonly GlitchPersistentEffect[] AllPersistent = Enum.GetValues<GlitchPersistentEffect>();

private static AnimationSettings CreateAnimation(
    double speed = 1,
    double floatAmplitude = 0,
    double shakeAmplitude = 0,
    MotionMode mode = MotionMode.WholeLine,
    GlitchBurstEffect[]? glitchBurst = null,
    GlitchPersistentEffect[]? glitchPersistent = null,
    double glitchIntensity = 0.5,
    double glitchIntervalSeconds = 7) => new(
        ...,
        GlitchBurstEffects: glitchBurst ?? [],
        GlitchPersistentEffects: glitchPersistent ?? [],
        GlitchIntensity: glitchIntensity,
        GlitchIntervalSeconds: glitchIntervalSeconds);
```

现有 `glitchBurst: true` 的用例改为 `glitchBurst: AllBurst`。`LineLayoutTests` 与 `LineRenderSurfaceTests` 的 `AnimationSettings` 构造实参改为 `GlitchBurstEffects: []`、`GlitchPersistentEffects: []`。新增：

```csharp
[StaFact]
public void GlitchBurst_OnlySelectedComponentAppears()
{
    var animation = CreateAnimation(
        glitchBurst: [GlitchBurstEffect.Slice], glitchIntensity: 1, glitchIntervalSeconds: 3);
    var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 7);

    var now = Zero;
    for (var i = 0; i < 260; i++)
    {
        now += TimeSpan.FromMilliseconds(16);
        var glitch = timeline.Sample(now, 0.016).Glitch;
        if (!glitch.Active)
        {
            continue;
        }

        Assert.True(glitch.SliceShiftDip > 0);
        Assert.Equal(0, glitch.RgbSplitDip);
        Assert.Equal(0, glitch.StaticAmount);
        Assert.Equal(0, glitch.LineShiftDip);
        Assert.Equal(1, glitch.Opacity);
        return;
    }

    Assert.Fail("no burst observed");
}

[StaFact]
public void GlitchPersistent_OnlySelectedComponentAppears()
{
    var animation = CreateAnimation(
        glitchPersistent: [GlitchPersistentEffect.Scanline], glitchIntensity: 1);
    var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 7);

    var glitch = timeline.Sample(TimeSpan.FromMilliseconds(16), 0.016).Glitch;

    Assert.True(glitch.ScanlineAmount > 0);
    Assert.Equal(0, glitch.RgbSplitDip);
    Assert.Equal(0, glitch.StaticAmount);
}

[StaFact]
public void Glitch_EmptySelectionProducesNoFrame()
{
    var timeline = CreateTimeline(CreatePlan(2), CreateAnimation(), motionAllowed: true, seed: 7);

    Assert.Equal(GlitchFrame.None, timeline.Sample(TimeSpan.FromSeconds(1), 0).Glitch);
}
```

- [ ] **Step 6: 实现 App 侧时间线**

- `AnimationSettings`：两个 bool 换成两个列表。
- `LinePreparation.CreateAnimationSettings`：传两个列表。
- `LineAnimationTimeline`：字段改为 `IReadOnlyCollection<GlitchBurstEffect>` / `IReadOnlyCollection<GlitchPersistentEffect>`；`_glitchEnabled = motionAllowed && intensity > 0 && (burst.Count > 0 || persistent.Count > 0)`；只有 burst 列表非空才初始化 `_burstRandom` 与首个抽动时间；`EvaluateGlitch` 按 `Contains` 逐项累加现有常量，全选时输出与改动前一致。

- [ ] **Step 7: 运行时间线测试确认通过**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~LineAnimationTimelineTests"`
Expected: PASS。

- [ ] **Step 8: 写面板测试（先失败）**

在 `AnimationPanelTests` 增加：

```csharp
[StaFact]
public void GlitchChips_ReflectConfigAndWriteSelection()
{
    using var fixture = new PanelFixture();
    fixture.Session.Update(c => c.Animation.GlitchBurstEffects =
        [GlitchBurstEffect.RgbSplit, GlitchBurstEffect.Slice]);

    Assert.True(fixture.Panel.GlitchBurstChip(GlitchBurstEffect.RgbSplit).IsChecked);
    Assert.False(fixture.Panel.GlitchBurstChip(GlitchBurstEffect.Static).IsChecked);

    var chip = fixture.Panel.GlitchBurstChip(GlitchBurstEffect.Static);
    chip.IsChecked = true;
    chip.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, chip));

    Assert.Equal(
        new[] { GlitchBurstEffect.RgbSplit, GlitchBurstEffect.Slice, GlitchBurstEffect.Static },
        fixture.Config.Current.Animation.GlitchBurstEffects);
}

[StaFact]
public void GlitchAllOff_DisablesIntensityAndIntervalRows()
{
    using var fixture = new PanelFixture();
    fixture.Session.Update(c =>
    {
        c.Animation.GlitchBurstEffects = [];
        c.Animation.GlitchPersistentEffects = [];
    });

    Assert.False(fixture.Panel.GlitchIntensityRow.IsEnabled);
    Assert.False(fixture.Panel.GlitchIntervalRow.IsEnabled);

    fixture.Session.Update(c => c.Animation.GlitchBurstEffects = [GlitchBurstEffect.Slice]);

    Assert.True(fixture.Panel.GlitchIntensityRow.IsEnabled);
    Assert.True(fixture.Panel.GlitchIntervalRow.IsEnabled);
}
```

- [ ] **Step 9: 实现面板 UI**

- `AnimationPanel.xaml` 故障卡片：删除两个开关行，改为两行“标签 + `WrapPanel`”：
  `GlitchBurstChips`、`GlitchPersistentChips`；保留强度/间隔行，提示文案改为“需至少选择一个抽动或常驻特效” / “需至少选择一个抽动特效”。
- `.xaml.cs`：按 `CreateExitEffectChips` 的方式创建两组 chip（`ChipToggleStyle`），标签：
  - 抽动：色差、切片、雪花、横移、亮度抖动；
  - 常驻：色差、扫描线、雪花。
- `Click` 按枚举顺序收集选中项写回配置；`ApplyConfig` 回显；`UpdateEnabledStates` 用列表是否为空；删除旧开关的订阅与处理。
- `SettingsScopes.ResetAnimation` 重置两个列表（以及旧开关），`SettingsScopesTests` 白名单加入 `Animation.GlitchBurstEffects`、`Animation.GlitchPersistentEffects`，保留旧开关项。

- [ ] **Step 10: 运行目标测试并提交**

Run:
`dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~AnimationPanelTests|FullyQualifiedName~SettingsScopesTests|FullyQualifiedName~LineAnimationTimelineTests"`
`dotnet build FloatingLyrics.sln -c Release`
Expected: PASS。

```bash
git add src/FloatingLyrics.Core/Config/AppConfig.cs src/FloatingLyrics.App/Overlay src/FloatingLyrics.App/Settings tests/FloatingLyrics.Core.Tests tests/FloatingLyrics.App.Tests
git commit -m "feat: select individual glitch effects" -m "Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>"
```

---

### Task 3: UpdateService 返回明确结果并修正 App 接线

**Files:**
- Modify: `src/FloatingLyrics.App/Infrastructure/UpdateService.cs`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`
- Test: `tests/FloatingLyrics.App.Tests/Infrastructure/UpdateServiceTests.cs`（新建）

**Interfaces:**
- Consumes: 无。
- Produces:
  - `enum UpdateCheckStatus { UpToDate, UpdateAvailable, Busy, Failed }`
  - `record UpdateCheckResult(UpdateCheckStatus Status, UpdateInfo? Update, string? ErrorMessage)`
  - `Task<UpdateCheckResult> UpdateService.CheckAsync(bool manual = false)`
  - `Task<UpdateCheckResult> App.CheckForUpdatesAsync(bool manual = false)`（private）
  - `Task App.CheckForUpdatesFromMenuAsync()`（private）

- [ ] **Step 1: 写 UpdateService 测试（先失败）**

新建文件，包含一个可计数的 `HttpMessageHandler`：

```csharp
private sealed class StubHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
{
    public int Calls { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(respond());
    }
}
```

测试用例（状态与断言）：

- `CheckAsync_NewerRelease_ReturnsUpdateAvailable`：`tag_name: "v2.4.0"` → `UpdateAvailable`，`Update.Tag == "v2.4.0"`。
- `CheckAsync_SameVersion_ReturnsUpToDate`：`tag_name: "v2.3.0"` → `UpToDate`。
- `CheckAsync_NotFound_ReturnsUpToDate`：404 → `UpToDate`。
- `CheckAsync_ServerError_ReturnsFailed`：500 → `Failed`，`ErrorMessage` 非空。
- `CheckAsync_NetworkError_ReturnsFailed`：handler 抛 `HttpRequestException` → `Failed`。
- `CheckAsync_Manual_IgnoresDailyThrottle`：测试用 `File.WriteAllText` 写入状态文件 camelCase JSON `{"lastCheckUtc":"<now>","lastNotifiedTag":null,"lastCheckedVersion":"2.3.0"}`；后台检查不打网络（`Calls == 0`），手动检查打网络（`Calls == 1`）。
- `CheckAsync_Manual_DoesNotInvokeCallback`：更新可用，回调计数为 0。
- `CheckAsync_Background_NotifiesOncePerTag`：第一次后台检查回调计数 1；随后把状态文件的 `lastCheckUtc` 改到一天前、`lastNotifiedTag` 设为 `v2.4.0`，第二次后台检查仍请求网络但回调计数保持 1。
- `CheckAsync_ManualWaitsForRunningCheck`：后台检查用只阻塞第一次请求的异步 handler（`TaskCompletionSource<HttpResponseMessage>`），再启动手动检查；完成 TCS 后两者都应完成，手动结果的 `Status != Busy`。

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~UpdateServiceTests"`
Expected: 编译失败，结果类型不存在。

- [ ] **Step 3: 实现 UpdateService**

- 新增结果类型与状态枚举（放在 `UpdateService.cs` 顶部）。
- `CheckAsync`：
  - 手动检查 `await _checkGate.WaitAsync(_cts.Token)`；后台检查 `WaitAsync(0)` 失败返回 `Busy`。
  - 404 / 无更新 / 版本解析失败 → `UpToDate`。
  - 更新可用 → `UpdateAvailable`；仅后台检查且 `LastNotifiedTag` 不同才回调；手动检查不回调，但保存 `LastNotifiedTag`。
  - 异常 → `Failed("无法连接到 GitHub，请检查网络后重试。")`，技术细节写日志。
- 状态文件读写失败仍只记日志。

- [ ] **Step 4: 更新 App 接线**

- 把 `_updates` 的创建移到 `_appMenu` / `_tray` / `_hotkeys` 之前（原 `App.xaml.cs:149-153`）。
- `CheckForUpdatesAsync(bool manual = false)` 改为返回 `Task<UpdateCheckResult>`，只调用服务，不显示 UI。
- 新增 `CheckForUpdatesFromMenuAsync()`：按结果调用 `_tray.ShowInfo` / `_tray.ShowUpdate` / `_tray.ShowWarning`。
- `AppMenu` 的检查更新委托改为 `() => _ = CheckForUpdatesFromMenuAsync()`；启动后台检查仍为 `_ = CheckForUpdatesAsync()`。

- [ ] **Step 5: 运行测试并提交**

Run:
`dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~UpdateServiceTests"`
`dotnet build FloatingLyrics.sln -c Release`
Expected: PASS。

```bash
git add src/FloatingLyrics.App/Infrastructure/UpdateService.cs src/FloatingLyrics.App/App.xaml.cs tests/FloatingLyrics.App.Tests/Infrastructure/UpdateServiceTests.cs
git commit -m "fix: report update check failures and manual results" -m "Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>"
```

---

### Task 4: 系统页检查更新按钮与关于页仓库链接

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Panels/SystemPanel.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Panels/SystemPanel.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/AboutInfo.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/SystemPanelTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/SettingsWindowTests.cs`

**Interfaces:**
- Consumes: Task 3 的 `UpdateCheckResult` / `UpdateCheckStatus` / `App.CheckForUpdatesAsync`。
- Produces:
  - `AboutInfo.RepositoryUrl = "https://github.com/Yaopyr/FloatingLyrics"`
  - `SystemPanel.Initialize(SettingsSession session, HotkeyManager hotkeys, Func<bool> confirmResetAll, Func<Task<UpdateCheckResult>> checkUpdates)`
  - `internal Task SystemPanel.CheckUpdatesAsync()`
  - `internal void SystemPanel.ApplyUpdateResult(UpdateCheckResult result)`
  - XAML 控件：`CheckUpdatesButton`、`UpdateStatusText`、`OpenReleaseButton`、`RepositoryButton`

- [ ] **Step 1: 写系统面板测试（先失败）**

在 `SystemPanelTests` 增加一个 fixture（临时 `ConfigService` + `SettingsSession` + `HotkeyManager` + 面板，模式同 `AnimationPanelTests.PanelFixture`）。测试：

```csharp
[StaFact]
public void CheckUpdates_ShowsUpToDate()
{
    using var fixture = new SystemPanelFixture(
        () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, null)));

    fixture.Panel.CheckUpdatesAsync().GetAwaiter().GetResult();

    Assert.Equal("已是最新版本", fixture.Panel.UpdateStatusText.Text);
    Assert.Equal(Visibility.Collapsed, fixture.Panel.OpenReleaseButton.Visibility);
    Assert.True(fixture.Panel.CheckUpdatesButton.IsEnabled);
}

[StaFact]
public void CheckUpdates_AvailableShowsReleaseLink()
{
    UpdateVersion.TryParse("2.4.0", out var version);
    var info = new UpdateInfo(version, "v2.4.0", "https://github.com/Yaopyr/FloatingLyrics/releases/tag/v2.4.0", null);
    using var fixture = new SystemPanelFixture(
        () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, info, null)));

    fixture.Panel.CheckUpdatesAsync().GetAwaiter().GetResult();

    Assert.Contains("v2.4.0", fixture.Panel.UpdateStatusText.Text);
    Assert.Equal(Visibility.Visible, fixture.Panel.OpenReleaseButton.Visibility);
}

[StaFact]
public void CheckUpdates_FailureShowsReason()
{
    using var fixture = new SystemPanelFixture(
        () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.Failed, null, "无法连接到 GitHub")));

    fixture.Panel.CheckUpdatesAsync().GetAwaiter().GetResult();

    Assert.Equal("检查失败：无法连接到 GitHub", fixture.Panel.UpdateStatusText.Text);
}

[StaFact]
public void ApplyUpdateResult_AfterDispose_DoesNotTouchControls()
{
    using var fixture = new SystemPanelFixture(
        () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, null)));
    fixture.Panel.Dispose();

    fixture.Panel.ApplyUpdateResult(
        new UpdateCheckResult(UpdateCheckStatus.Failed, null, "x"));

    Assert.Equal(string.Empty, fixture.Panel.UpdateStatusText.Text);
}

[StaFact]
public void About_ShowsRepositoryLink()
{
    using var fixture = new SystemPanelFixture(
        () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, null)));

    Assert.Equal(AboutInfo.RepositoryUrl, fixture.Panel.RepositoryButton.Content);
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~SystemPanelTests"`
Expected: 编译失败，控件/参数不存在。

- [ ] **Step 3: 实现面板与接线**

- `SystemPanel.xaml`：
  - “维护”卡片在“恢复默认设置”后加 `CheckUpdatesButton`；下方加 `UpdateStatusText`（11px）与 `OpenReleaseButton`（默认 `Collapsed`，`SecondaryButtonStyle`）。
  - “关于”卡片加“GitHub 仓库”标签与 `RepositoryButton`（`SecondaryButtonStyle`，内容在 `ApplyAbout` 里设为 `AboutInfo.RepositoryUrl`）。
- `SystemPanel.xaml.cs`：
  - `Initialize` 增加 `checkUpdates` 参数并保存；`Dispose` 清空。
  - `CheckUpdatesAsync`：禁用按钮、状态“正在检查…”、隐藏发布按钮；`await _checkUpdates()`；调用 `ApplyUpdateResult`；`finally` 恢复按钮（`_disposed` 时跳过）。
  - `ApplyUpdateResult`：`_disposed` 直接返回；按状态设置文案、颜色（成功/次要/危险）与发布按钮；保存 `_releaseUrl`。
  - `OpenReleaseButton` / `RepositoryButton` 点击调用 `OpenUrl(url)`；`OpenUrl` 返回 `bool`，失败时按钮处理器把“无法打开链接”写入 `UpdateStatusText`（危险色），成功不写。
- `AboutInfo.cs`：增加 `public const string RepositoryUrl = "https://github.com/Yaopyr/FloatingLyrics";`。
- `SettingsWindow`：构造函数增加 `Func<Task<UpdateCheckResult>> checkUpdates` 参数，传给 `SystemSection.Initialize`。
- `App.OpenSettings`：传 `() => CheckForUpdatesAsync(manual: true)`。
- `SettingsWindowTests.WindowFixture.CreateWindow`：传 `() => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, null))`。

- [ ] **Step 4: 运行测试并提交**

Run:
`dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~SystemPanelTests|FullyQualifiedName~SettingsWindowTests"`
`dotnet build FloatingLyrics.sln -c Release`
Expected: PASS。

```bash
git add src/FloatingLyrics.App/Settings src/FloatingLyrics.App/App.xaml.cs tests/FloatingLyrics.App.Tests/Settings/SystemPanelTests.cs tests/FloatingLyrics.App.Tests/Settings/SettingsWindowTests.cs
git commit -m "feat: check updates from the system page and link the repository" -m "Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>"
```

---

### Task 5: 设置窗口任务栏恢复

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/SettingsWindowTests.cs`

**Interfaces:**
- Consumes: 现有 `ShowOrActivate()`、`BringToFront()`。
- Produces: `internal bool SettingsWindow.TryRestoreFromTaskbar(int msg, int wParam)`。

- [ ] **Step 1: 写测试（先失败）**

在 `SettingsWindowTests` 增加：

```csharp
[StaFact]
public void TryRestoreFromTaskbar_RestoresAMinimizedWindow()
{
    WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.Left = -20000;
        window.Top = -20000;
        window.Show();
        try
        {
            window.WindowState = WindowState.Minimized;
            PumpDispatcher(window.Dispatcher);
            Assert.Equal(WindowState.Minimized, window.WindowState);

            var handled = window.TryRestoreFromTaskbar(0x0112, 0xF120);

            Assert.True(handled);
            Assert.Equal(WindowState.Normal, window.WindowState);
        }
        finally
        {
            window.Close();
        }
    });
}

[StaFact]
public void TryRestoreFromTaskbar_IgnoresOtherCommands()
{
    WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        Assert.False(window.TryRestoreFromTaskbar(0x0112, 0xF020));
        Assert.False(window.TryRestoreFromTaskbar(0x0010, 0));
    });
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~SettingsWindowTests"`
Expected: 编译失败，`TryRestoreFromTaskbar` 不存在。

- [ ] **Step 3: 实现钩子**

- `OnWindowSourceInitialized` 里取 `new WindowInteropHelper(this).Handle`，`HwndSource.FromHwnd(handle)?.AddHook(OnWindowMessage)`。
- `OnWindowMessage` 调用 `TryRestoreFromTaskbar(msg, wParam.ToInt32())`，返回 true 时置 `handled = true`。
- `TryRestoreFromTaskbar`：仅当 `msg == 0x0112`、`(wParam & 0xFFF0) == 0xF120`、`WindowState == Minimized` 时，设置 `WindowState = Normal` 并调用 `ShowOrActivate()`，返回 true；否则 false。
- 注释说明：DefWindowProc 对该窗口的 `SC_RESTORE` 不生效（任务栏点击后仍最小化），必须走 WPF 路径。

- [ ] **Step 4: 运行测试并手动验收**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~SettingsWindowTests"`
Expected: PASS。

手动验收（硬门槛）：重启应用，打开设置，用标题栏最小化，真实点击任务栏按钮，窗口恢复。若未恢复，不要提交，先记录实际消息再调整。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs tests/FloatingLyrics.App.Tests/Settings/SettingsWindowTests.cs
git commit -m "fix: restore the settings window from the taskbar" -m "Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>"
```

---

### Task 6: 保存失败原因与抖动设置改名

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/SettingsSession.cs`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/SettingsSessionTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/SettingsWindowTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/AnimationPanelTests.cs`

**Interfaces:**
- Consumes: 现有 `SettingsSession`、`UpdateSaveStatus`、`AnimationPanel`。
- Produces:
  - `SettingsSession.SaveFailedDueToPermission: bool`（public getter）
  - `internal void SettingsSession.OnSaveFailed(Exception ex)`（原本 private，改为 internal 以便测试）
  - `SettingsWindow.SaveStatusText.Text == "保存失败：没有写入权限"`（仅无权限失败）
  - `AnimationProperties.Name`：`JitterPixelsSlider` = “字形位置随机偏移”，`JitterDegreesSlider` = “字形角度随机倾斜”

- [ ] **Step 1: 写测试（先失败）**

`SettingsSessionTests`：

```csharp
[StaFact]
public void SaveFailure_WithUnauthorizedAccess_MarksPermissionFailure()
{
    using var workspace = new TempWorkspace();
    using var configService = CreateConfigService(workspace.ConfigPath);
    using var session = new SettingsSession(configService);

    session.OnSaveFailed(new UnauthorizedAccessException());

    Assert.Equal(SaveStatus.Failed, session.SaveStatus);
    Assert.True(session.SaveFailedDueToPermission);
}

[StaFact]
public void SuccessfulSave_ClearsPermissionFailure()
{
    using var workspace = new TempWorkspace();
    using var configService = CreateConfigService(workspace.ConfigPath);
    using var session = new SettingsSession(configService);
    session.OnSaveFailed(new UnauthorizedAccessException());

    session.Update(config => config.Appearance.FontSize = 40);
    PumpUntil(() => session.SaveStatus == SaveStatus.Saved);

    Assert.False(session.SaveFailedDueToPermission);
}
```

`SettingsWindowTests`：

```csharp
[StaFact]
public void SaveFailure_ShowsPermissionReason()
{
    WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        window.Session.OnSaveFailed(new UnauthorizedAccessException());

        Assert.Equal("保存失败：没有写入权限", window.SaveStatusText.Text);
    });
}
```

`AnimationPanelTests`（测试文件增加 `using System.Windows.Automation;`）：

```csharp
[StaFact]
public void JitterRows_UseDescriptiveNamesAndHints()
{
    using var fixture = new PanelFixture();

    Assert.Equal("字形位置随机偏移", AutomationProperties.GetName(fixture.Panel.JitterPixelsSlider));
    Assert.Equal("字形角度随机倾斜", AutomationProperties.GetName(fixture.Panel.JitterDegreesSlider));
    Assert.Equal("字形位置随机偏移", fixture.Panel.JitterPixelsLabel.Text);
    Assert.Equal("字形角度随机倾斜", fixture.Panel.JitterDegreesLabel.Text);
    Assert.Equal(
        "每句排版时每个字随机偏移一次，生成后固定",
        fixture.Panel.JitterPixelsHint.Text);
    Assert.Equal(
        "每个字随机倾斜一次，生成后固定，不随时间抖动",
        fixture.Panel.JitterDegreesHint.Text);
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~SettingsSessionTests|FullyQualifiedName~SettingsWindowTests|FullyQualifiedName~AnimationPanelTests"`
Expected: 编译失败或断言失败（新属性/控件名不存在）。

- [ ] **Step 3: 实现保存失败原因**

- `SettingsSession`：`OnSaveFailed` 改为 internal 并接收异常；在 `MarkSaveFailed` 前设置 `SaveFailedDueToPermission = ex is UnauthorizedAccessException`；`SetSaveStatus` 在状态不是 `Failed` 时清除该标志。
- `SettingsWindow.UpdateSaveStatus`：Failed 分支按 `_session.SaveFailedDueToPermission` 选择“保存失败：没有写入权限”或“保存失败”。

- [ ] **Step 4: 实现抖动改名与提示**

- `AnimationPanel.xaml`：两个标签 `TextBlock` 加 `x:Name`（`JitterPixelsLabel` / `JitterDegreesLabel`），文案改为“字形位置随机偏移”“字形角度随机倾斜”；两个 Slider 的 `AutomationProperties.Name` 同步；每个数值行下加 `x:Name="JitterPixelsHint"` / `JitterDegreesHint` 的提示（`Style="{StaticResource HintStyle}"`），文案：
  - “每句排版时每个字随机偏移一次，生成后固定”；
  - “每个字随机倾斜一次，生成后固定，不随时间抖动”。
- 不改配置字段与渲染逻辑。

- [ ] **Step 5: 运行测试并提交**

Run:
`dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~SettingsSessionTests|FullyQualifiedName~SettingsWindowTests|FullyQualifiedName~AnimationPanelTests"`
`dotnet build FloatingLyrics.sln -c Release`
Expected: PASS。

```bash
git add src/FloatingLyrics.App/Settings tests/FloatingLyrics.App.Tests/Settings
git commit -m "fix: clarify save failures and rename jitter settings" -m "Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>"
```

---

## 最终验收

- [ ] `dotnet build FloatingLyrics.sln -c Release` 成功。
- [ ] `dotnet test FloatingLyrics.sln -c Debug` 全绿。
- [ ] 重启应用（Medium 完整性）后：托盘图标存在；设置修改重启后保留；`update-state.json` 可写。
- [ ] 设置窗口最小化后真实点击任务栏按钮可恢复。
- [ ] 系统页检查更新：断网显示失败原因；联网显示最新或新版本；发布页链接可打开。
- [ ] 关于页仓库链接可点击。
- [ ] 故障 chip 分别选中时只出现对应效果；全选与改动前一致；全不选无故障。
- [ ] “拆分方式”“透视方向”不再出现；歌词排版与随机偏航不变。
- [ ] 两个抖动项显示新名称与提示，行为不变。
