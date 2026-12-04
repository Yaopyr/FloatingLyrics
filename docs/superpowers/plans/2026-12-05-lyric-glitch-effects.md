# 歌词故障特效实现计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 为歌词加入三种可独立开关的故障效果：故障式退场（色差/切片/雪花）、显示期偶发抽动、常驻故障质感。

**Architecture:** 配置层新增开关与枚举；时间线按帧产出新增的 `GlitchFrame`（屏幕空间 DIP 参数）；软件合成器在绘制完字形后按参数执行整行平移、切片、RGB 通道错位、噪点清除与扫描线后处理。所有故障默认关闭，关闭时合成器零额外工作。

**Tech Stack:** C# / .NET 10 / WPF / xUnit / 自绘预乘 BGRA32 软件合成

**Spec:** `docs/superpowers/specs/2026-12-05-lyric-glitch-effects-design.md`

## Global Constraints

- 缓冲是预乘 BGRA32：任何后处理之后必须满足 `B ≤ A`、`G ≤ A`、`R ≤ A`。
- 原本全透明的像素不得在后处理后变得可见（分层窗口按像素透明度做命中测试）。
- 时间线必须确定性：所有随机量来自构造时注入的 seed。
- 所有故障默认关闭；旧配置（无新字段）加载后行为与当前版本完全一致。
- 故障关闭或未触发时不执行任何后处理，不新增逐帧堆分配。
- 不新增 NuGet 依赖；目标框架保持 `net10.0-windows10.0.19041.0`。
- 代码注释沿用仓库现有英文风格。
- 每个任务结束时 `dotnet build FloatingLyrics.sln -c Release` 必须无错误。

## Review Focus

- 旧配置 JSON（没有新字段）加载后必须故障全关、动画行为与当前完全一致；由 Task 1 的旧配置反序列化测试覆盖。
- 故障全部关闭时合成输出必须逐字节不变，静止歌词不得被重新唤醒出帧；由 Task 3 的关闭测试与 Task 4 的 `GlitchFrame.None` 测试覆盖。
- 色差/切片/噪点之后预乘不变量必须成立，且未被字形覆盖的透明像素必须保持透明；由 Task 4 的不变量与透明角测试覆盖。
- 仅开启常驻质感（漂浮/抖动为 0）时也必须持续出帧；隐藏/暂停/退场时必须停止，恢复后不得爆发式补帧；由 Task 3 的常驻与暂停测试覆盖。
- 负强度、超长间隔、重复或失效的退场枚举归一化后必须安全且不丢失新增的故障退场；由 Task 1 的归一化测试覆盖。

---

### Task 1: 配置与设置数据管道

**Files:**
- Modify: `src/FloatingLyrics.Core/Config/AppConfig.cs`（`ExitEffect` 枚举约 46-54 行；`AnimationConfig` 约 92-139 行；`Clone` 约 219-241 行；`Normalize` 约 302-340 行）
- Modify: `src/FloatingLyrics.App/Overlay/AnimationSettings.cs`
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs:1159-1182`
- Test: `tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs`（仅更新 `CreateAnimation` 辅助方法）

**Interfaces:**
- Consumes: 现有 `AppConfig` / `AnimationConfig` / `ConfigStore` 持久化。
- Produces:
  - `ExitEffect.GlitchRgbSplit`、`ExitEffect.GlitchSlice`、`ExitEffect.GlitchStatic`（追加在 `Dust` 之后）。
  - `AnimationConfig.GlitchBurst: bool`、`GlitchPersistent: bool`、`GlitchIntensity: double`、`GlitchIntervalSeconds: double`。
  - `AnimationSettings` 在 `ExitEffect Exit` 之后追加四个参数，最终签名：
    ```csharp
    public sealed record AnimationSettings(
        bool Elastic, bool Rotate, bool FlyIn, bool ColorGlow, double Speed,
        double JitterPixels, double JitterDegrees, int FadeOutMs,
        bool Perspective3D, double PerspectiveYawMax, double PerspectivePitchMax,
        double PerspectiveRollMax, double PerspectiveStrength,
        double FloatAmplitude, double FloatSpeed, double ShakeAmplitude,
        PerspectiveDirection Direction, MotionMode Mode, ExitEffect Exit,
        bool GlitchBurst, bool GlitchPersistent,
        double GlitchIntensity, double GlitchIntervalSeconds);
    ```
  - 测试辅助 `CreateAnimation` 追加可选参数
    `bool glitchBurst = false, bool glitchPersistent = false, double glitchIntensity = 0.5, double glitchIntervalSeconds = 7`。

- [ ] **Step 1: 写失败的配置测试**

在 `AppConfigTests.cs` 新增（顶部补 `using System.Text.Json;`）：

```csharp
[Fact]
public void Defaults_IncludeGlitchSettings()
{
    var c = AppConfig.CreateDefault();

    Assert.False(c.Animation.GlitchBurst);
    Assert.False(c.Animation.GlitchPersistent);
    Assert.Equal(0.5, c.Animation.GlitchIntensity);
    Assert.Equal(7, c.Animation.GlitchIntervalSeconds);
    Assert.DoesNotContain(ExitEffect.GlitchRgbSplit, c.Animation.ExitEffects);
    Assert.DoesNotContain(ExitEffect.GlitchSlice, c.Animation.ExitEffects);
    Assert.DoesNotContain(ExitEffect.GlitchStatic, c.Animation.ExitEffects);
}

[Fact]
public void Normalize_ClampsGlitchSettingsAndKeepsGlitchExits()
{
    var c = AppConfig.CreateDefault();
    c.Animation.GlitchIntensity = 5;
    c.Animation.GlitchIntervalSeconds = 0;
    c.Animation.ExitEffects =
        [ExitEffect.GlitchRgbSplit, ExitEffect.GlitchRgbSplit, ExitEffect.GlitchStatic];

    c.Normalize();

    Assert.Equal(1, c.Animation.GlitchIntensity);
    Assert.Equal(3, c.Animation.GlitchIntervalSeconds);
    Assert.Equal(
        new[] { ExitEffect.GlitchRgbSplit, ExitEffect.GlitchStatic },
        c.Animation.ExitEffects);
    Assert.Equal(ExitEffect.GlitchRgbSplit, c.Animation.ExitEffect);
}

[Fact]
public void Clone_CopiesGlitchSettings()
{
    var config = new AppConfig();
    config.Animation.GlitchBurst = true;
    config.Animation.GlitchPersistent = true;
    config.Animation.GlitchIntensity = 0.8;
    config.Animation.GlitchIntervalSeconds = 12;

    var clone = config.Clone();

    Assert.True(clone.Animation.GlitchBurst);
    Assert.True(clone.Animation.GlitchPersistent);
    Assert.Equal(0.8, clone.Animation.GlitchIntensity);
    Assert.Equal(12, clone.Animation.GlitchIntervalSeconds);
}

[Fact]
public void DeserializedLegacyConfig_GetsGlitchDefaults()
{
    const string json = """{"Animation":{"Elastic":false},"Lyrics":{"ShowTranslation":true}}""";

    var config = JsonSerializer.Deserialize<AppConfig>(json)!;
    config.Normalize();

    Assert.False(config.Animation.Elastic);
    Assert.False(config.Animation.GlitchBurst);
    Assert.False(config.Animation.GlitchPersistent);
    Assert.Equal(0.5, config.Animation.GlitchIntensity);
    Assert.Equal(7, config.Animation.GlitchIntervalSeconds);
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.Core.Tests -c Release --filter "FullyQualifiedName~AppConfigTests"`

Expected: 编译失败，`GlitchBurst` 等属性不存在。

- [ ] **Step 3: 实现配置字段、Clone、Normalize**

- `ExitEffect` 末尾追加三个枚举值，不改变已有值顺序。
- `AnimationConfig` 追加四个属性，默认值按上表：`false`、`false`、`0.5`、`7`。
  默认 `ExitEffects` 列表保持 `[Scatter, ReversePerCharacter, Dust]` 不变。
- `Clone()` 中复制四个字段。
- `Normalize()` 中追加：
  `animation.GlitchIntensity = Math.Clamp(animation.GlitchIntensity, 0, 1);`
  `animation.GlitchIntervalSeconds = Math.Clamp(animation.GlitchIntervalSeconds, 3, 15);`
  已有 `Enum.IsDefined` 去重逻辑会保留新枚举值。
- 更新 `AnimationSettings` record 与 `OverlayManager.CreateAnimationSettings`
  的四个实参（`animation.GlitchBurst`、`animation.GlitchPersistent`、
  `animation.GlitchIntensity`、`animation.GlitchIntervalSeconds`）。
- 更新 `LineAnimationTimelineTests.CreateAnimation`，在 `Exit: ExitEffect.Fade` 之后
  补四个命名实参。

- [ ] **Step 4: 运行测试确认通过**

Run: `dotnet test tests/FloatingLyrics.Core.Tests -c Release --filter "FullyQualifiedName~AppConfigTests"`

Expected: PASS。

- [ ] **Step 5: 构建全解决方案**

Run: `dotnet build FloatingLyrics.sln -c Release`

Expected: 0 errors。

- [ ] **Step 6: 提交**

```bash
git add src/FloatingLyrics.Core/Config/AppConfig.cs src/FloatingLyrics.App/Overlay/AnimationSettings.cs src/FloatingLyrics.App/Overlay/OverlayManager.cs tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs
git commit -m "feat(config): add glitch effect settings"
```

---

### Task 2: GlitchFrame 与三种故障退场

**Files:**
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineSample.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineAnimationTimeline.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs`

**Interfaces:**
- Consumes: `ExitEffect.GlitchRgbSplit/GlitchSlice/GlitchStatic`（Task 1）。
- Produces:
  ```csharp
  public readonly record struct GlitchFrame(
      double RgbSplitDip,
      double SliceShiftDip,
      double StaticAmount,
      double LineShiftDip,
      double ScanlineAmount,
      double Opacity,
      int Seed)
  {
      public static readonly GlitchFrame None = new(0, 0, 0, 0, 0, 1, 0);
      public bool Active =>
          RgbSplitDip > 0 || SliceShiftDip > 0 || StaticAmount > 0
          || LineShiftDip != 0 || ScanlineAmount > 0 || Opacity < 1;
  }
  ```
  `LineSample.Glitch` 为可读写属性，默认 `GlitchFrame.None`。
  `LineAnimationTimeline.BeginExit` 接受三个新枚举值，进度 `p = elapsedMs / duration`：
  - `GlitchRgbSplit`：`RgbSplitDip = 10 × QuadraticOut(min(1, p / 0.4))`；
    `LineShiftDip` 每 70ms 用种子随机取 `±(2…6)`（活跃期间不为 0）；
    `sample.Opacity = p <= 0.4 ? 1 : 1 − (p − 0.4) / 0.6`。
  - `GlitchSlice`：`SliceShiftDip = 16 × p`；`Seed` 每 60ms 变化；
    `sample.Opacity = p <= 0.35 ? 1 : 1 − (p − 0.35) / 0.65`。
  - `GlitchStatic`：`StaticAmount = 0.85 × min(1, p / 0.7)`；`Seed` 每 60ms 变化；
    `sample.Opacity = 1 − p`。
  - 三者时长 `max(100, FadeOutMs)`，冻结漂浮，`translationFadeMs` 等于时长；
    `ExitCompleted` 后 `Sample` 返回 `GlitchFrame.None`。

- [ ] **Step 1: 写失败的时间线测试**

在 `LineAnimationTimelineTests.cs` 新增：

```csharp
[StaFact]
public void GlitchRgbSplitExit_RampsSplitAndJoltsTheLine()
{
    var timeline = CreateTimeline(CreatePlan(2));

    timeline.BeginExit(ExitEffect.GlitchRgbSplit, 200, Zero);
    Assert.Equal(0, timeline.Sample(Zero, 0).Glitch.RgbSplitDip, 9);

    var mid = timeline.Sample(TimeSpan.FromMilliseconds(100), 0);
    Assert.Equal(10, mid.Glitch.RgbSplitDip, 9);
    Assert.Equal(0, mid.Glitch.SliceShiftDip, 9);
    Assert.Equal(0, mid.Glitch.StaticAmount, 9);
    Assert.InRange(Math.Abs(mid.Glitch.LineShiftDip), 2, 6);
    Assert.Equal(1 - 0.1 / 0.6, mid.Opacity, 6);

    timeline.Sample(TimeSpan.FromMilliseconds(201), 0);
    Assert.True(timeline.ExitCompleted(TimeSpan.FromMilliseconds(201)));
    Assert.False(timeline.Sample(TimeSpan.FromMilliseconds(201), 0).Glitch.Active);
}

[StaFact]
public void GlitchSliceExit_GrowsSliceShiftAndHoldsOpacityThenFades()
{
    var timeline = CreateTimeline(CreatePlan(2));

    timeline.BeginExit(ExitEffect.GlitchSlice, 200, Zero);

    var quarter = timeline.Sample(TimeSpan.FromMilliseconds(50), 0);
    Assert.Equal(4, quarter.Glitch.SliceShiftDip, 9);
    Assert.Equal(1, quarter.Opacity, 9);

    var end = timeline.Sample(TimeSpan.FromMilliseconds(200), 0);
    Assert.Equal(0, end.Opacity, 9);
    Assert.True(timeline.ExitCompleted(TimeSpan.FromMilliseconds(200)));
}

[StaFact]
public void GlitchStaticExit_RampsNoiseAndFadesTheWholeLine()
{
    var timeline = CreateTimeline(CreatePlan(2));

    timeline.BeginExit(ExitEffect.GlitchStatic, 200, Zero);

    var mid = timeline.Sample(TimeSpan.FromMilliseconds(70), 0);
    Assert.Equal(0.85 * 0.5, mid.Glitch.StaticAmount, 6);
    Assert.Equal(0.65, mid.Opacity, 6);

    var end = timeline.Sample(TimeSpan.FromMilliseconds(200), 0);
    Assert.Equal(0, end.Opacity, 9);
    Assert.Equal(0.85, end.Glitch.StaticAmount, 6);
}

[StaFact]
public void FadeExit_LeavesGlitchInactive()
{
    var timeline = CreateTimeline(CreatePlan(2));

    timeline.BeginExit(ExitEffect.Fade, 200, Zero);

    Assert.False(timeline.Sample(TimeSpan.FromMilliseconds(100), 0).Glitch.Active);
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests -c Release --filter "FullyQualifiedName~LineAnimationTimelineTests"`

Expected: 编译失败，`GlitchFrame` / `.Glitch` 不存在。

- [ ] **Step 3: 实现 GlitchFrame 与退场故障**

- 在 `LineSample.cs` 中 `GlyphFrame` 旁新增 `GlitchFrame`，并给 `LineSample` 加
  `public GlitchFrame Glitch { get; set; } = GlitchFrame.None;`。
- `BeginExit` 增加三个 case：`endMs = lineDurationMs = max(100, durationMs)`，
  `translationFadeMs = lineDurationMs`；`glyphExits` 数组保持默认值。
- 在 `Sample` 中，退出进行时按上面的公式写入 `_sample.Glitch`；
  非故障退场写 `GlitchFrame.None`；`ExitCompleted` 后写 `GlitchFrame.None`。
- 整行跳变使用种子驱动：`step = (int)(elapsedMs / 70)`，
  由 `seed + step` 生成幅度 `2 + hash % 5` 与随机符号，活跃期间不得为 0。
- 切片/雪花 `Seed = burstSeed + (int)(elapsedMs / 60)`；`burstSeed` 在
  `BeginExit` 时从 `_random` 取得。
- `sample.Opacity` 按各 case 的公式写入（沿用现有退出淡出字段）。

- [ ] **Step 4: 运行测试确认通过**

Run: `dotnet test tests/FloatingLyrics.App.Tests -c Release --filter "FullyQualifiedName~LineAnimationTimelineTests"`

Expected: PASS，包括原有六种退场与漂浮测试。

- [ ] **Step 5: 构建全解决方案**

Run: `dotnet build FloatingLyrics.sln -c Release`

Expected: 0 errors。

- [ ] **Step 6: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/Rendering/LineSample.cs src/FloatingLyrics.App/Overlay/Rendering/LineAnimationTimeline.cs tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs
git commit -m "feat(overlay): add glitch exit effects"
```

---

### Task 3: 显示期抽动与常驻质感

**Files:**
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineAnimationTimeline.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs`

**Interfaces:**
- Consumes: `GlitchFrame`（Task 2）、`AnimationSettings.GlitchBurst/GlitchPersistent/GlitchIntensity/GlitchIntervalSeconds`（Task 1）。
- Produces:
  - `SetMotionEnabled(bool)` 无条件记录启用状态；`FrameVersion++` 条件为
    `_motionControllable || _glitchEnabled`。
  - 任一故障开关开启且构造时 `motionAllowed` 为 true 时，构造后 `_motionEnabled = true`。
  - `_glitchEnabled = motionAllowed && (GlitchBurst || GlitchPersistent)`；
    `ComputeActiveFrame` 在 `_glitchEnabled && _motionEnabled` 时返回 true。
  - 常驻质感（强度 `i`）：`RgbSplitDip = 1.2 × i`、
    `ScanlineAmount = 0.18 × i`、`StaticAmount = 0.02 × i`、
    `SliceShiftDip = 0`、`LineShiftDip = 0`、`Opacity = 1`；
    `Seed` 每 120ms 变化。
  - 抽动：首个触发在 `interval × random(0.5…1.0)` 秒后；持续 0.12–0.2 秒；
    `env = sin(π × p)`；下次触发 = 本次结束 + `interval × random(0.6…1.4)`；
    叠加值：`RgbSplitDip += 6 × i × env`、`SliceShiftDip += 10 × i × env`、
    `StaticAmount += 0.3 × i × env`、`LineShiftDip += ±(2…5) × i × env`（每 60ms 换向）、
    `Opacity = 1 − 0.2 × i × env`；叠加上限
    `RgbSplitDip ≤ 12 × i`、`StaticAmount ≤ 0.9`。

- [ ] **Step 1: 写失败的时间线测试**

在 `LineAnimationTimelineTests.cs` 新增：

```csharp
[StaFact]
public void PersistentGlitch_ProvidesLightParametersEveryFrame()
{
    var animation = CreateAnimation(glitchPersistent: true, glitchIntensity: 1);
    var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 42);

    var sample = timeline.Sample(Zero, 0.016);

    Assert.Equal(1.2, sample.Glitch.RgbSplitDip, 9);
    Assert.Equal(0.18, sample.Glitch.ScanlineAmount, 9);
    Assert.Equal(0.02, sample.Glitch.StaticAmount, 9);
    Assert.Equal(0, sample.Glitch.SliceShiftDip, 9);
    Assert.Equal(1, sample.Glitch.Opacity, 9);
    Assert.True(timeline.HasActiveFrame);
}

[StaFact]
public void GlitchDisabled_StaysInactiveAndDoesNotKeepTheFrameLoopAlive()
{
    var timeline = CreateTimeline(CreatePlan(2), CreateAnimation(), motionAllowed: true, seed: 42);

    var sample = timeline.Sample(TimeSpan.FromMilliseconds(500), 0.016);

    Assert.False(sample.Glitch.Active);
    Assert.False(timeline.HasActiveFrame);
}

[StaFact]
public void BurstGlitch_FiresWithinTheIntervalAndClearsAfterwards()
{
    var animation = CreateAnimation(
        glitchBurst: true,
        glitchIntensity: 1,
        glitchIntervalSeconds: 3);
    var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 7);

    var now = Zero;
    var sawBurst = false;
    for (var i = 0; i < 400; i++)
    {
        now += TimeSpan.FromMilliseconds(16);
        var glitch = timeline.Sample(now, 0.016).Glitch;
        if (glitch.SliceShiftDip > 0 || Math.Abs(glitch.LineShiftDip) > 0)
        {
            sawBurst = true;
            break;
        }
    }

    Assert.True(sawBurst);

    now += TimeSpan.FromMilliseconds(400);
    Assert.False(timeline.Sample(now, 0.016).Glitch.Active);
}

[StaFact]
public void BurstGlitch_PausesWithMotion()
{
    var animation = CreateAnimation(
        glitchBurst: true,
        glitchIntensity: 1,
        glitchIntervalSeconds: 3);
    var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 7);

    timeline.SetMotionEnabled(false);

    for (var i = 0; i < 400; i++)
    {
        var sample = timeline.Sample(TimeSpan.FromMilliseconds(i * 16), 0.016);
        Assert.False(sample.Glitch.Active);
    }
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests -c Release --filter "FullyQualifiedName~LineAnimationTimelineTests"`

Expected: FAIL，常驻参数为 0 / 抽动从不触发。

- [ ] **Step 3: 实现常驻质感、抽动与帧循环唤醒**

- 构造函数：计算 `_glitchEnabled`；任一故障开关开启时把 `_motionEnabled` 置为
  `motionAllowed`；仅在 `GlitchBurst` 开启时安排首个抽动。
- `SetMotionEnabled`：去掉 `!_motionControllable` 的提前返回，
  无条件更新 `_motionEnabled`；`FrameVersion++` 条件改为
  `_motionControllable || _glitchEnabled`。
- `Sample`：`_glitchClock` 在 `_glitchEnabled && _motionEnabled` 时按上限 60ms 推进；
  退出进行时跳过常驻/抽动；否则先写常驻参数、再叠加抽动参数；
  都未触发时写 `GlitchFrame.None`。`_sample.Glitch` 每次采样都必须重新赋值。
- 抽动随机量全部来自 `_random`；抽动步进种子用 `_glitchClock` 量化到 60ms，
  常驻噪点种子量化到 120ms。
- `ComputeActiveFrame`：在原有判断之前加入
  `if (_glitchEnabled && _motionEnabled) return true;`。

- [ ] **Step 4: 运行测试确认通过**

Run: `dotnet test tests/FloatingLyrics.App.Tests -c Release --filter "FullyQualifiedName~LineAnimationTimelineTests"`

Expected: PASS，包括原有漂浮/暂停/退场测试。

- [ ] **Step 5: 构建全解决方案**

Run: `dotnet build FloatingLyrics.sln -c Release`

Expected: 0 errors。

- [ ] **Step 6: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/Rendering/LineAnimationTimeline.cs tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs
git commit -m "feat(overlay): add ambient glitch bursts and texture"
```

---

### Task 4: 合成器故障后处理

**Files:**
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineCompositor.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineCompositorTests.cs`

**Interfaces:**
- Consumes: `GlitchFrame`、`LineSample.Glitch`（Task 2）。
- Produces: `LineCompositor.Render` 签名不变；`Glitch.Active` 时在
  `ApplyLayerOpacity` 之前依次执行：
  1. 整行平移 `round(LineShiftDip × dpiScale)`；
  2. 切片：横条高 8–28 设备像素，每条偏移 `±round(SliceShiftDip × dpiScale)`，
     偏移量在活跃时必须非 0；
  3. 色差：`round(RgbSplitDip × dpiScale)`，R 取 `x − shift`、B 取 `x + shift`、
     G 原位，`A = max(原 A, R 来源 A, B 来源 A)`；
  4. 噪点：`hash(x, y, seed) < StaticAmount` 的像素四字节清零；
  5. 扫描线：`y % 3 == 0` 的行四字节乘以 `1 − ScanlineAmount × 0.6`。
  最终层不透明度乘 `Glitch.Opacity`。构造函数分配一次 `_rowScratch = new byte[_width * 4]`。

- [ ] **Step 1: 写失败的合成器测试**

在 `LineCompositorTests.cs` 新增辅助与测试：

```csharp
private static LineSample CreateGlitchSample(GlitchFrame glitch)
{
    var sample = CreateGlyphSample();
    sample.Glitch = glitch;
    return sample;
}

[StaFact]
public void GlitchNone_ProducesTheSamePixelsAsNoGlitch()
{
    var bitmap = CreateBitmap(4, 4, white: true);
    var plan = CreateGlyphPlan(bitmap);
    var baseline = new LineCompositor(16, 16);
    var glitched = new LineCompositor(16, 16);
    var expected = new byte[16 * 16 * 4];
    var actual = new byte[16 * 16 * 4];

    baseline.Render(expected, 16 * 4, plan, CreateGlyphSample(), 1, 1);
    glitched.Render(actual, 16 * 4, plan, CreateGlitchSample(GlitchFrame.None), 1, 1);

    Assert.Equal(expected, actual);
}

[StaFact]
public void LineShift_MovesTheWholeLine()
{
    var bitmap = CreateBitmap(4, 4, white: true);
    var compositor = new LineCompositor(16, 16);
    var pixels = new byte[16 * 16 * 4];

    compositor.Render(
        pixels,
        16 * 4,
        CreateGlyphPlan(bitmap),
        CreateGlitchSample(new GlitchFrame(0, 0, 0, 2, 0, 1, 0)),
        dpiScale: 1,
        surfaceOpacity: 1);

    AssertPixel(pixels, 16, 0, 0, 0, 0, 0, 0);
    AssertPixel(pixels, 16, 2, 0, 255, 255, 255, 255);
    AssertPixel(pixels, 16, 5, 0, 255, 255, 255, 255);
    AssertPixel(pixels, 16, 6, 0, 0, 0, 0, 0);
}

[StaFact]
public void RgbSplit_ShiftsChannelsAndKeepsPremultipliedAlpha()
{
    var bitmap = CreateBitmap(4, 4, white: true);
    var compositor = new LineCompositor(16, 16);
    var pixels = new byte[16 * 16 * 4];

    compositor.Render(
        pixels,
        16 * 4,
        CreateGlyphPlan(bitmap),
        CreateGlitchSample(new GlitchFrame(2, 0, 0, 0, 0, 1, 0)),
        dpiScale: 1,
        surfaceOpacity: 1);

    AssertPixel(pixels, 16, 0, 0, 255, 255, 0, 255); // 黄：蓝通道来自右侧
    AssertPixel(pixels, 16, 2, 0, 0, 255, 255, 255); // 青：红通道来自左侧
    AssertPixel(pixels, 16, 5, 0, 0, 0, 255, 255);   // 红色毛边
    AssertPixel(pixels, 16, 6, 0, 0, 0, 0, 0);

    for (var i = 0; i < pixels.Length; i += 4)
    {
        Assert.True(pixels[i] <= pixels[i + 3]);
        Assert.True(pixels[i + 1] <= pixels[i + 3]);
        Assert.True(pixels[i + 2] <= pixels[i + 3]);
    }
}

[StaFact]
public void Slice_ShiftsEveryBandHorizontally()
{
    var bitmap = CreateBitmap(4, 24, white: true);
    var plan = CreateGlyphPlan(bitmap);
    var baseline = new LineCompositor(32, 32);
    var sliced = new LineCompositor(32, 32);
    var expected = new byte[32 * 32 * 4];
    var actual = new byte[32 * 32 * 4];

    baseline.Render(expected, 32 * 4, plan, CreateGlyphSample(), 1, 1);
    sliced.Render(
        actual,
        32 * 4,
        plan,
        CreateGlitchSample(new GlitchFrame(0, 4, 0, 0, 0, 1, 1234)),
        1,
        1);

    var changed = 0;
    for (var y = 0; y < 24; y++)
    {
        var shift = DetectRowShift(expected, actual, 32, y);
        Assert.NotNull(shift);
        Assert.True(shift is >= -4 and <= 4);
        if (shift != 0)
        {
            changed++;
        }
    }

    Assert.True(changed > 0);
}

[StaFact]
public void Static_ClearsEveryPixelAtFullAmount()
{
    var bitmap = CreateBitmap(4, 4, white: true);
    var compositor = new LineCompositor(16, 16);
    var pixels = new byte[16 * 16 * 4];

    compositor.Render(
        pixels,
        16 * 4,
        CreateGlyphPlan(bitmap),
        CreateGlitchSample(new GlitchFrame(0, 0, 1, 0, 0, 1, 99)),
        dpiScale: 1,
        surfaceOpacity: 1);

    Assert.All(pixels, value => Assert.Equal(0, value));
}

[StaFact]
public void Scanlines_DarkenEveryThirdRowOnly()
{
    var bitmap = CreateBitmap(4, 4, white: true);
    var compositor = new LineCompositor(16, 16);
    var pixels = new byte[16 * 16 * 4];

    compositor.Render(
        pixels,
        16 * 4,
        CreateGlyphPlan(bitmap),
        CreateGlitchSample(new GlitchFrame(0, 0, 0, 0, 1, 1, 0)),
        dpiScale: 1,
        surfaceOpacity: 1);

    AssertPixel(pixels, 16, 0, 0, 102, 102, 102, 102);
    AssertPixel(pixels, 16, 0, 1, 255, 255, 255, 255);
    AssertPixel(pixels, 16, 10, 10, 0, 0, 0, 0);
}

[StaFact]
public void GlitchOpacity_IsAppliedToTheWholeLayer()
{
    var bitmap = CreateBitmap(4, 4, white: true);
    var compositor = new LineCompositor(16, 16);
    var pixels = new byte[16 * 16 * 4];

    compositor.Render(
        pixels,
        16 * 4,
        CreateGlyphPlan(bitmap),
        CreateGlitchSample(new GlitchFrame(0, 0, 0, 0, 0, 0.5, 0)),
        dpiScale: 1,
        surfaceOpacity: 1);

    var index = (1 * 16 + 1) * 4;
    for (var channel = 0; channel < 4; channel++)
    {
        Assert.InRange(pixels[index + channel], (byte)127, (byte)128);
    }
}

[StaFact]
public void GlitchPasses_KeepTransparentPixelsTransparent()
{
    var bitmap = CreateBitmap(4, 4, white: true);
    var compositor = new LineCompositor(16, 16);
    var pixels = new byte[16 * 16 * 4];

    compositor.Render(
        pixels,
        16 * 4,
        CreateGlyphPlan(bitmap),
        CreateGlitchSample(new GlitchFrame(4, 4, 0.5, 0, 1, 1, 5)),
        dpiScale: 1,
        surfaceOpacity: 1);

    Assert.Equal(0, pixels[(15 * 16 + 15) * 4 + 3]);
}
```

`DetectRowShift` 辅助（逐行比较 alpha，找出与基线一致的整数位移）：

```csharp
private static int? DetectRowShift(byte[] baseline, byte[] candidate, int width, int y)
{
    for (var shift = -4; shift <= 4; shift++)
    {
        var matches = true;
        for (var x = 0; x < width && matches; x++)
        {
            var sourceX = x - shift;
            var expectedAlpha = sourceX is >= 0 and < width
                ? baseline[(y * width + sourceX) * 4 + 3]
                : (byte)0;
            matches = candidate[(y * width + x) * 4 + 3] == expectedAlpha;
        }

        if (matches)
        {
            return shift;
        }
    }

    return null;
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests -c Release --filter "FullyQualifiedName~LineCompositorTests"`

Expected: FAIL，故障图形未生效。

- [ ] **Step 3: 实现五个后处理 pass**

- `LineCompositor` 构造时分配 `private readonly byte[] _rowScratch = new byte[_width * 4];`。
- `Render` 末尾、`ApplyLayerOpacity` 之前读取 `sample.Glitch`：
  - 仅当 `Glitch.Active` 时按顺序执行整行平移、切片、色差、噪点、扫描线。
  - 整行平移与切片共用行 scratch：整行拷贝到 scratch 后按偏移写回，越界补 0。
  - 切片横条由 `Seed` 推导：条高 `8 + hash % 21`，偏移幅度
    `1 + hash % maxShift`、符号由 hash 决定（保证活跃时非 0）。
  - 色差按上面的通道公式，透明来源视为 0；`A` 取三者最大值。
  - 噪点与切片使用整数 hash（如 xorshift 混合 `x、y、seed`），归一化到 `[0,1)`。
  - 扫描线在噪点之后执行。
- 最终 `layerOpacity` 乘 `Math.Clamp(Glitch.Opacity, 0, 1)`；
  `Glitch.Active == false` 时完全不进入后处理。

- [ ] **Step 4: 运行测试确认通过**

Run: `dotnet test tests/FloatingLyrics.App.Tests -c Release --filter "FullyQualifiedName~LineCompositorTests"`

Expected: PASS，原有合成测试保持通过。

- [ ] **Step 5: 构建全解决方案**

Run: `dotnet build FloatingLyrics.sln -c Release`

Expected: 0 errors。

- [ ] **Step 6: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/Rendering/LineCompositor.cs tests/FloatingLyrics.App.Tests/Overlay/LineCompositorTests.cs
git commit -m "feat(overlay): render glitch passes in compositor"
```

---

### Task 5: 设置页开关与最终验证

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml.cs`

**Interfaces:**
- Consumes: Task 1 的四个配置字段与三个退场枚举值。
- Produces:
  - 退场卡片新增开关：`ExitGlitchRgbSplitSwitch`、`ExitGlitchSliceSwitch`、`ExitGlitchStaticSwitch`。
  - 新 `Expander Header="故障特效"`：`GlitchBurstSwitch`、`GlitchPersistentSwitch`、
    `GlitchIntensityRow`（0–100%）、`GlitchIntervalRow`（3–15s）。
  - `ExitOptionSwitches()` 追加三个元组；`ApplyFromControls` 写入四个配置字段。

- [ ] **Step 1: 扩展退场卡片 XAML**

在现有「退场效果」`WrapPanel` 末尾、`ExitDustSwitch` 之后追加三项，
沿用现有结构（`ToggleSwitch` + `TextBlock`，`IsOnChanged="OnToggleChanged"`）：

```xml
<StackPanel Orientation="Horizontal" Margin="0,0,24,10">
    <controls:ToggleSwitch x:Name="ExitGlitchRgbSplitSwitch"
                           AccessibleName="故障色差"
                           IsOnChanged="OnToggleChanged"
                           VerticalAlignment="Center" />
    <TextBlock Text="故障色差" Margin="8,0,0,0" VerticalAlignment="Center"
               Foreground="{DynamicResource BrushText}" FontSize="13" />
</StackPanel>
<StackPanel Orientation="Horizontal" Margin="0,0,24,10">
    <controls:ToggleSwitch x:Name="ExitGlitchSliceSwitch"
                           AccessibleName="故障切片"
                           IsOnChanged="OnToggleChanged"
                           VerticalAlignment="Center" />
    <TextBlock Text="故障切片" Margin="8,0,0,0" VerticalAlignment="Center"
               Foreground="{DynamicResource BrushText}" FontSize="13" />
</StackPanel>
<StackPanel Orientation="Horizontal" Margin="0,0,24,10">
    <controls:ToggleSwitch x:Name="ExitGlitchStaticSwitch"
                           AccessibleName="故障雪花"
                           IsOnChanged="OnToggleChanged"
                           VerticalAlignment="Center" />
    <TextBlock Text="故障雪花" Margin="8,0,0,0" VerticalAlignment="Center"
               Foreground="{DynamicResource BrushText}" FontSize="13" />
</StackPanel>
```

- [ ] **Step 2: 新增故障特效 Expander**

在「漂浮与抖动」Expander 之后、根 `StackPanel` 结束之前追加：

```xml
<controls:Expander Header="故障特效">
    <StackPanel>
        <controls:SettingRow Label="显示期故障抽动"
                             Hint="歌词显示时偶尔抽一下，随即恢复清晰"
                             Margin="0,0,0,10">
            <controls:ToggleSwitch x:Name="GlitchBurstSwitch"
                                   AccessibleName="显示期故障抽动"
                                   IsOnChanged="OnToggleChanged" />
        </controls:SettingRow>
        <controls:SettingRow Label="常驻故障质感"
                             Hint="持续轻微色差与扫描线，可能影响可读性"
                             Margin="0,0,0,10">
            <controls:ToggleSwitch x:Name="GlitchPersistentSwitch"
                                   AccessibleName="常驻故障质感"
                                   IsOnChanged="OnToggleChanged" />
        </controls:SettingRow>
        <controls:SettingRow Label="故障强度" Margin="0,0,0,10">
            <controls:SliderRow x:Name="GlitchIntensityRow"
                                Minimum="0" Maximum="100" Unit="%"
                                ValueFormat="0" Step="1"
                                AccessibleName="故障强度"
                                ValueChanged="OnSliderChanged" />
        </controls:SettingRow>
        <controls:SettingRow Label="故障间隔">
            <controls:SliderRow x:Name="GlitchIntervalRow"
                                Minimum="3" Maximum="15" Unit="s"
                                ValueFormat="0" Step="1"
                                AccessibleName="故障间隔"
                                ValueChanged="OnSliderChanged" />
        </controls:SettingRow>
        <TextBlock Text="抽动只在瞬间出现，不遮挡整句阅读；关闭时完全不生效。常驻质感会持续占用少量渲染开销。"
                   Style="{DynamicResource SettingHint}" />
    </StackPanel>
</controls:Expander>
```

- [ ] **Step 3: 接入加载、应用与控件启用状态**

`AnimationPage.xaml.cs`：

- `LoadFromConfig()` 在 `LoadExitEffects(animation)` 之前追加：
  ```csharp
  GlitchBurstSwitch.IsOn = animation.GlitchBurst;
  GlitchPersistentSwitch.IsOn = animation.GlitchPersistent;
  GlitchIntensityRow.Value = animation.GlitchIntensity * 100.0;
  GlitchIntervalRow.Value = animation.GlitchIntervalSeconds;
  ```
  并在 `finally` 之前调用 `UpdateGlitchControlState()`。
- `ApplyFromControls()` 的 `_config.Update` 内追加：
  ```csharp
  animation.GlitchBurst = GlitchBurstSwitch.IsOn;
  animation.GlitchPersistent = GlitchPersistentSwitch.IsOn;
  animation.GlitchIntensity = GlitchIntensityRow.Value / 100.0;
  animation.GlitchIntervalSeconds = GlitchIntervalRow.Value;
  ```
  在 `_onSaved()` 之前调用 `UpdateGlitchControlState()`。
- `ExitOptionSwitches()` 追加：
  ```csharp
  yield return (ExitGlitchRgbSplitSwitch, ExitEffect.GlitchRgbSplit);
  yield return (ExitGlitchSliceSwitch, ExitEffect.GlitchSlice);
  yield return (ExitGlitchStaticSwitch, ExitEffect.GlitchStatic);
  ```
- 新增私有方法：
  ```csharp
  private void UpdateGlitchControlState()
  {
      var anyGlitch = GlitchBurstSwitch.IsOn || GlitchPersistentSwitch.IsOn;
      GlitchIntensityRow.IsEnabled = anyGlitch;
      GlitchIntervalRow.IsEnabled = GlitchBurstSwitch.IsOn;
  }
  ```
- 复用现有 `OnToggleChanged` / `OnSliderChanged` 处理器，不新增事件。

- [ ] **Step 4: 构建并跑全量测试**

Run: `dotnet build FloatingLyrics.sln -c Release`

Expected: 0 errors。

Run: `dotnet test FloatingLyrics.sln -c Release`

Expected: 全部 PASS。

- [ ] **Step 5: 手工验证**

启动 `src/FloatingLyrics.App/bin/Release/net10.0-windows10.0.19041.0/FloatingLyrics.exe`：

1. 设置 → 动画 → 退场效果：只勾「故障色差」，换句时观察红蓝毛边与整行跳动；
   只勾「故障切片」观察横条撕裂；只勾「故障雪花」观察噪点消散。
2. 故障特效：只开「显示期故障抽动」，强度 50%、间隔 3s，
   确认每分钟内多次短促抽动且随即恢复清晰。
3. 只开「常驻故障质感」，确认低强度下仍可顺畅读词；
   两个开关都关闭时，滑块禁用且画面与改动前无差异。
4. 隐藏歌词（全屏或热键）再恢复，确认抽动不会在恢复瞬间爆发。

- [ ] **Step 6: 提交**

```bash
git add src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml.cs
git commit -m "feat(settings): expose glitch effect toggles"
```
