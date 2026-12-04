# 歌词音乐律动实现计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 让歌词字号跟随系统正在播放的音乐：逐字按出字瞬间的能量定大小，整句随低频重拍做舞台感脉冲，并在采集不可用时退回歌词节奏。

**Architecture:** 新增 WASAPI 回环采集（手写 COM 互操作）→ 纯逻辑低频/响度分析 → `MusicEnergyService` 线程安全快照 → `LineAnimationTimeline` 把能量映射为逐字 `GlyphFrame.Scale` 与整行 `LineSample.LineScale`。逐帧缩放复用现有软件合成器，不重建布局或字形位图；`OverlayManager` 统一决定采集启停，`LyricEngine` 提供播放状态。

**Tech Stack:** C# / .NET 10 / WPF / Win32 COM（WASAPI）/ xUnit / StaFact

**Spec:** `docs/superpowers/specs/2026-12-05-music-reactive-lyric-size-design.md`

## Global Constraints

- 运行时零 NuGet 依赖；音频采集手写 COM 互操作。
- 目标 `net10.0-windows10.0.19041.0`，x64，允许 unsafe。
- 新配置默认关闭；`MusicReactiveIntensity` 默认 `0.1`，范围 `[0, 0.3]`。
- 采集条件必须同时满足：功能开启、用户可见、存在歌词（真实句或预览句）、播放中。
- 采集不得落盘、不得写日志内容；只记录状态与 HRESULT。
- 不做逐帧重新布局、不重新烘焙字形位图。
- 不新增设置页；控件放在动画页。
- 每个任务一个 conventional commit；提交前该任务的测试必须全绿。
- 全量验证命令：`dotnet build -c Release`、`dotnet test`。

## Review Focus

1. **独占模式 / DRM / 无音频**：用户应看到歌词退回歌词节奏脉冲，程序不报错、不卡顿。测试见 Task 2（静音/瞬态）与 Task 4（兜底脉冲）。
2. **换句/跳转**：采集线程不得在同一 tick 的 `LineHidden` + `LineShown` 中反复销毁重建。测试见 Task 6（停止去抖 gate）。
3. **最大强度 + 宽句/3D 透视**：整行放大不得超出窗口缓冲或纹理导致裁切。测试见 Task 3（`ScaleLimit`）。
4. **暂停 / 隐藏歌词 / 关闭功能**：必须停止采集。测试见 Task 3（`ShouldCapture`）与 Task 6（服务状态）。
5. **预览且无音乐**：用户仍应看到周期律动，否则无法判断效果。测试见 Task 4（合成预览脉冲）。

---

### Task 1: 配置字段

**Files:**
- Modify: `src/FloatingLyrics.Core/Config/AppConfig.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Config/ConfigStoreTests.cs`

**Interfaces:**
- Consumes: 现有 `AnimationConfig`、`Normalize()`、`Clone()`。
- Produces:
  - `AnimationConfig.MusicReactiveEnabled : bool`（默认 `false`）
  - `AnimationConfig.MusicReactiveIntensity : double`（默认 `0.1`，Normalize 后 `0..0.3`）

- [ ] **Step 1: 写失败测试**

在 `AppConfigTests` 追加：

```csharp
[Fact]
public void Defaults_MusicReactiveIsOffAtTenPercent()
{
    var c = AppConfig.CreateDefault();
    Assert.False(c.Animation.MusicReactiveEnabled);
    Assert.Equal(0.1, c.Animation.MusicReactiveIntensity);
}

[Fact]
public void Normalize_ClampsMusicReactiveIntensityToThirtyPercent()
{
    var c = AppConfig.CreateDefault();
    c.Animation.MusicReactiveIntensity = 5;
    c.Normalize();
    Assert.Equal(0.3, c.Animation.MusicReactiveIntensity);

    c.Animation.MusicReactiveIntensity = -1;
    c.Normalize();
    Assert.Equal(0, c.Animation.MusicReactiveIntensity);
}

[Fact]
public void Clone_CopiesMusicReactiveFields()
{
    var c = AppConfig.CreateDefault();
    c.Animation.MusicReactiveEnabled = true;
    c.Animation.MusicReactiveIntensity = 0.22;

    var clone = c.Clone();

    Assert.True(clone.Animation.MusicReactiveEnabled);
    Assert.Equal(0.22, clone.Animation.MusicReactiveIntensity);
}
```

在 `ConfigStoreTests` 追加（复用现有临时目录写法）：

```csharp
[Fact]
public void Store_LegacyJsonMissingMusicReactive_DefaultsToOff()
{
    var dir = Directory.CreateTempSubdirectory("fl-config-");
    var path = Path.Combine(dir.FullName, "config.json");
    var store = new ConfigStore(path);
    File.WriteAllText(path, """{ "animation": { "elastic": false } }""");

    var loaded = store.Load();

    Assert.False(loaded.Animation.MusicReactiveEnabled);
    Assert.Equal(0.1, loaded.Animation.MusicReactiveIntensity);
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj --filter "FullyQualifiedName~AppConfigTests|FullyQualifiedName~ConfigStoreTests"`
Expected: 编译失败，提示 `MusicReactiveEnabled` / `MusicReactiveIntensity` 不存在。

- [ ] **Step 3: 实现**

在 `AnimationConfig` 末尾新增两个属性（默认值如上）。在 `AppConfig.Clone()` 的 `Animation = new AnimationConfig { ... }` 中复制两个字段。在 `Normalize()` 的 animation 段追加：

```csharp
animation.MusicReactiveIntensity = Math.Clamp(animation.MusicReactiveIntensity, 0, 0.3);
```

- [ ] **Step 4: 运行测试确认通过**

Run: 同 Step 2
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.Core/Config/AppConfig.cs tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs tests/FloatingLyrics.Core.Tests/Config/ConfigStoreTests.cs
git commit -m "feat(config): add music-reactive lyric animation settings"
```

---

### Task 2: 能量分析器

**Files:**
- Create: `src/FloatingLyrics.Core/Audio/MusicEnergyAnalyzer.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Audio/MusicEnergyAnalyzerTests.cs`

**Interfaces:**
- Consumes: 无。
- Produces:

```csharp
namespace FloatingLyrics.Core.Audio;

public readonly record struct MusicEnergyFrame(double Level, double Punch, bool IsSilent);

public sealed class MusicEnergyAnalyzer
{
    public MusicEnergyAnalyzer(int sampleRate, int channels);
    public MusicEnergyFrame Analyze(ReadOnlySpan<float> interleavedSamples);
    public MusicEnergyFrame Decay(int frameCount);
    public void Reset();
}
```

- [ ] **Step 1: 写失败测试**

```csharp
using FloatingLyrics.Core.Audio;

namespace FloatingLyrics.Core.Audio;

public class MusicEnergyAnalyzerTests
{
    private const int SampleRate = 48000;
    private const int Channels = 2;

    [Fact]
    public void Silence_StartsAtZeroAndIsSilent()
    {
        var analyzer = new MusicEnergyAnalyzer(SampleRate, Channels);

        var frame = analyzer.Analyze(new float[2048]);

        Assert.True(frame.IsSilent);
        Assert.Equal(0, frame.Level);
        Assert.Equal(0, frame.Punch);
    }

    [Fact]
    public void SteadyBassTone_RaisesLevelAndSettlesPunch()
    {
        var analyzer = new MusicEnergyAnalyzer(SampleRate, Channels);

        var frame = Feed(analyzer, hz: 60, amplitude: 0.5, seconds: 2.0);

        Assert.False(frame.IsSilent);
        Assert.True(frame.Level > 0.8, $"Level was {frame.Level}");
        Assert.True(frame.Punch < 0.05, $"Punch was {frame.Punch}");
    }

    [Fact]
    public void BassBurst_ProducesPunchThatDecays()
    {
        var analyzer = new MusicEnergyAnalyzer(SampleRate, Channels);
        Feed(analyzer, hz: 60, amplitude: 0.02, seconds: 1.0);

        var burst = Feed(analyzer, hz: 60, amplitude: 0.5, seconds: 0.1);
        Assert.True(burst.Punch > 0.5, $"Burst punch was {burst.Punch}");

        var after = Feed(analyzer, hz: 60, amplitude: 0.02, seconds: 1.0);
        Assert.True(after.Punch < 0.05, $"Punch after decay was {after.Punch}");
    }

    [Fact]
    public void QuietSignal_IsNormalizedLikeLoudSignal()
    {
        var quiet = new MusicEnergyAnalyzer(SampleRate, Channels);
        var loud = new MusicEnergyAnalyzer(SampleRate, Channels);

        var quietFrame = Feed(quiet, hz: 60, amplitude: 0.01, seconds: 2.0);
        var loudFrame = Feed(loud, hz: 60, amplitude: 0.5, seconds: 2.0);

        Assert.True(quietFrame.Level > 0.8, $"Quiet level was {quietFrame.Level}");
        Assert.True(loudFrame.Level > 0.8, $"Loud level was {loudFrame.Level}");
    }

    [Fact]
    public void EmptyInput_DoesNotThrow()
    {
        var analyzer = new MusicEnergyAnalyzer(SampleRate, Channels);

        var frame = analyzer.Analyze(ReadOnlySpan<float>.Empty);

        Assert.True(frame.IsSilent);
        Assert.Equal(0, frame.Level);
    }

    [Fact]
    public void Decay_AdvancesTheEnvelopeWithoutSamples()
    {
        var analyzer = new MusicEnergyAnalyzer(SampleRate, Channels);
        Feed(analyzer, hz: 60, amplitude: 0.5, seconds: 2.0);

        var decayed = analyzer.Decay(SampleRate / 2);

        Assert.True(decayed.Level < 0.9);
        Assert.True(analyzer.Decay(SampleRate * 2).Level < 0.1);
    }

    private static MusicEnergyFrame Feed(
        MusicEnergyAnalyzer analyzer,
        double hz,
        double amplitude,
        double seconds)
    {
        const int frames = 1024;
        var samples = new float[frames * Channels];
        var totalFrames = (int)(seconds * SampleRate);
        var step = 2 * Math.PI * hz / SampleRate;
        var frame = default(MusicEnergyFrame);

        for (var offset = 0; offset < totalFrames; offset += frames)
        {
            var count = Math.Min(frames, totalFrames - offset);
            for (var i = 0; i < count; i++)
            {
                var value = (float)(Math.Sin(step * (offset + i)) * amplitude);
                for (var c = 0; c < Channels; c++)
                {
                    samples[i * Channels + c] = value;
                }
            }

            frame = analyzer.Analyze(samples.AsSpan(0, count * Channels));
        }

        return frame;
    }
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj --filter "FullyQualifiedName~MusicEnergyAnalyzerTests"`
Expected: 编译失败，`MusicEnergyAnalyzer` / `MusicEnergyFrame` 不存在。

- [ ] **Step 3: 实现分析器**

实现要点（数值在本任务固定）：

- 构造校验 `sampleRate > 0`、`channels > 0`，否则 `ArgumentOutOfRangeException`。
- 每个数据包：下混为 mono（各声道平均）；一阶低通 `alpha = 1 - Math.Exp(-2 * Math.PI * 150 / sampleRate)`，状态 `low += alpha * (mono - low)`。
- 计算 `fullRms`、`bassRms`（double 累加）。
- `packetSeconds = frameCount / sampleRate`。
- `Level`：
  - `reference += (fullRms - reference) * (1 - Math.Exp(-packetSeconds / 4.0))`，下限 `0.002`；
  - `levelTarget = Math.Clamp(fullRms / reference, 0, 1)`；
  - 平滑：`target > current` 时用攻击 `0.03s`，否则释放 `0.25s`。
- `Punch`：
  - `bassSlow += (bassRms - bassSlow) * (1 - Math.Exp(-packetSeconds / 0.35))`；
  - `punchTarget = Math.Clamp(Math.Max(0, bassRms - bassSlow) / Math.Max(bassSlow, 0.002) * 2.5, 0, 1)`；
  - 平滑：攻击 `0.005s`，释放 `0.12s`。
- `IsSilent = fullRms < 0.001`。
- 平滑统一用 `current += (target - current) * (1 - Math.Exp(-packetSeconds / tau))`。
- `Decay(frameCount)` 与 `Analyze` 相同时间步长，但目标 `Level/Punch` 为 0、`IsSilent = true`。
- `Analyze` 对空输入返回当前平滑值并标记 `IsSilent`，不抛异常。
- `Reset()` 清零滤波与包络状态。

- [ ] **Step 4: 运行测试确认通过**

Run: 同 Step 2
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.Core/Audio/MusicEnergyAnalyzer.cs tests/FloatingLyrics.Core.Tests/Audio/MusicEnergyAnalyzerTests.cs
git commit -m "feat(core): add music energy analyzer"
```

---

### Task 3: 渲染映射、能量接口与采集策略

**Files:**
- Create: `src/FloatingLyrics.App/Overlay/Rendering/IMusicEnergySource.cs`
- Create: `src/FloatingLyrics.App/Overlay/Rendering/MusicReactiveMapping.cs`
- Create: `src/FloatingLyrics.App/Audio/MusicReactivePolicy.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/MusicReactiveMappingTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Audio/MusicReactivePolicyTests.cs`

**Interfaces:**
- Consumes: 无。
- Produces:

```csharp
namespace FloatingLyrics.App.Overlay.Rendering;

public readonly record struct MusicEnergySnapshot(double Level, double Punch, bool IsAudioAvailable)
{
    public static MusicEnergySnapshot Unavailable { get; } // (0, 0, false)
}

public interface IMusicEnergySource
{
    MusicEnergySnapshot Read();
}

public readonly record struct MusicReactiveOptions(
    bool Enabled,
    double Intensity,
    bool SyntheticPreview,
    double MaxLineScale)
{
    public static MusicReactiveOptions Disabled { get; } // (false, 0, false, 1)
}

public static class MusicReactiveMapping
{
    public const double MaxIntensity = 0.3;
    public static double GlyphEnergy(double level, double punch);
    public static double GlyphScaleFactor(double energy, double intensity);
    public static double LinePulse(double level, double punch);
    public static double LineScale(double pulse, double intensity, double maxLineScale);
    public static double ScaleLimit(double contentWidthDip, double contentHeightDip, double windowPaddingDip);
}
```

```csharp
namespace FloatingLyrics.App.Audio;

public static class MusicReactivePolicy
{
    public static bool ShouldCapture(bool enabled, bool userVisible, bool hasVisibleLyrics, bool playbackActive);
}
```

- [ ] **Step 1: 写失败测试**

`tests/FloatingLyrics.App.Tests/Overlay/MusicReactiveMappingTests.cs`：

```csharp
using FloatingLyrics.App.Overlay.Rendering;

namespace FloatingLyrics.App.Tests.Overlay;

public class MusicReactiveMappingTests
{
    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 0.6)]
    [InlineData(0, 1, 0.4)]
    public void GlyphEnergy_WeighsLevelAndPunch(double level, double punch, double expected) =>
        Assert.Equal(expected, MusicReactiveMapping.GlyphEnergy(level, punch), 9);

    [Theory]
    [InlineData(0.5, 0.3, 1.0)]
    [InlineData(1, 0.3, 1.3)]
    [InlineData(0, 0.3, 0.7)]
    [InlineData(1, 1.0, 1.3)]
    public void GlyphScaleFactor_MapsEnergyAndClampsIntensity(
        double energy,
        double intensity,
        double expected) =>
        Assert.Equal(expected, MusicReactiveMapping.GlyphScaleFactor(energy, intensity), 9);

    [Theory]
    [InlineData(1, 0, 0.35)]
    [InlineData(0, 1, 0.65)]
    [InlineData(1, 1, 1)]
    public void LinePulse_WeighsLevelAndPunch(double level, double punch, double expected) =>
        Assert.Equal(expected, MusicReactiveMapping.LinePulse(level, punch), 9);

    [Fact]
    public void LineScale_ClampsToOneAndMax()
    {
        Assert.Equal(1.1, MusicReactiveMapping.LineScale(1, 0.3, 1.1), 9);
        Assert.Equal(1.3, MusicReactiveMapping.LineScale(1, 0.3, 2), 9);
        Assert.Equal(1.0, MusicReactiveMapping.LineScale(0, 0.3, 2), 9);
    }

    [Fact]
    public void ScaleLimit_ReservesWindowPaddingAndCapsAt130Percent()
    {
        Assert.Equal(1.3, MusicReactiveMapping.ScaleLimit(600, 200, 120), 9);
        Assert.Equal(1.064, MusicReactiveMapping.ScaleLimit(3000, 200, 120), 3);
    }
}
```

`tests/FloatingLyrics.App.Tests/Audio/MusicReactivePolicyTests.cs`：

```csharp
using FloatingLyrics.App.Audio;

namespace FloatingLyrics.App.Tests.Audio;

public class MusicReactivePolicyTests
{
    [Theory]
    [InlineData(true, true, true, true, true)]
    [InlineData(true, true, true, false, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, false, true, true, false)]
    [InlineData(false, true, true, true, false)]
    public void ShouldCapture_RequiresAllConditions(
        bool enabled,
        bool userVisible,
        bool hasVisibleLyrics,
        bool playbackActive,
        bool expected) =>
        Assert.Equal(
            expected,
            MusicReactivePolicy.ShouldCapture(enabled, userVisible, hasVisibleLyrics, playbackActive));
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests/FloatingLyrics.App.Tests.csproj --filter "FullyQualifiedName~MusicReactiveMappingTests|FullyQualifiedName~MusicReactivePolicyTests"`
Expected: 编译失败，类型不存在。

- [ ] **Step 3: 实现**

- `MusicReactiveMapping.GlyphEnergy`：`Clamp(level * 0.6 + punch * 0.4, 0, 1)`。
- `GlyphScaleFactor`：`1 + Clamp(intensity, 0, MaxIntensity) * (2 * Clamp(energy, 0, 1) - 1)`。
- `LinePulse`：`Clamp(level * 0.35 + punch * 0.65, 0, 1)`。
- `LineScale`：`Clamp(1 + Clamp(intensity, 0, MaxIntensity) * Clamp(pulse, 0, 1), 1, Math.Max(1, maxLineScale))`。
- `ScaleLimit`：`Clamp(1 + 2 * windowPaddingDip * 0.8 / Math.Max(1, Math.Max(contentWidthDip, contentHeightDip)), 1, 1.3)`。
- `ShouldCapture`：四个条件全部为 true。

- [ ] **Step 4: 运行测试确认通过**

Run: 同 Step 2
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/Rendering/IMusicEnergySource.cs src/FloatingLyrics.App/Overlay/Rendering/MusicReactiveMapping.cs src/FloatingLyrics.App/Audio/MusicReactivePolicy.cs tests/FloatingLyrics.App.Tests/Overlay/MusicReactiveMappingTests.cs tests/FloatingLyrics.App.Tests/Audio/MusicReactivePolicyTests.cs
git commit -m "feat(overlay): add music-reactive scaling math and capture policy"
```

---

### Task 4: 时间线集成（逐字 + 整句 + 兜底）

**Files:**
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineAnimationTimeline.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs`

**Interfaces:**
- Consumes: `IMusicEnergySource`、`MusicEnergySnapshot`、`MusicReactiveOptions`、`MusicReactiveMapping`。
- Produces（构造函数新增可选参数，现有调用保持不变）：

```csharp
public LineAnimationTimeline(
    LineLayoutPlan plan,
    AnimationSettings settings,
    bool motionAllowed,
    int seed,
    IMusicEnergySource? musicEnergy = null,
    MusicReactiveOptions musicReactive = default)
```

- [ ] **Step 1: 写失败测试**

在 `LineAnimationTimelineTests` 类内追加测试与测试替身：

```csharp
private sealed class FakeEnergySource : IMusicEnergySource
{
    public MusicEnergySnapshot Snapshot { get; set; }

    public MusicEnergySnapshot Read() => Snapshot;
}

private static LineAnimationTimeline CreateMusicTimeline(
    LineLayoutPlan plan,
    FakeEnergySource source,
    bool enabled = true,
    double intensity = 0.2,
    double maxLineScale = 1.3,
    bool syntheticPreview = false) =>
    new(
        plan,
        CreateAnimation(),
        motionAllowed: false,
        seed: 1234,
        source,
        new MusicReactiveOptions(enabled, intensity, syntheticPreview, maxLineScale));

[StaFact]
public void Pop_WithAudioEnergy_AppliesAndKeepsGlyphScale()
{
    var source = new FakeEnergySource { Snapshot = new(1, 1, true) };
    var timeline = CreateMusicTimeline(CreatePlan(1), source, intensity: 0.2);

    timeline.Pop(0, true, Zero);
    var first = timeline.Sample(TimeSpan.FromMilliseconds(420), 0).Glyphs[0].Scale;
    source.Snapshot = new(0, 0, true);
    var later = timeline.Sample(TimeSpan.FromMilliseconds(1000), 0).Glyphs[0].Scale;

    Assert.Equal(1.2, first, 9);
    Assert.Equal(1.2, later, 9);
}

[StaFact]
public void StaticPop_DoesNotApplyAudioEnergy()
{
    var source = new FakeEnergySource { Snapshot = new(1, 1, true) };
    var timeline = CreateMusicTimeline(CreatePlan(1), source, intensity: 0.2);

    timeline.Pop(0, false, Zero);

    Assert.Equal(1, timeline.Sample(Zero, 0).Glyphs[0].Scale, 9);
}

[StaFact]
public void LineScale_FollowsPunchAndClampsToMax()
{
    var source = new FakeEnergySource { Snapshot = new(1, 1, true) };
    var timeline = CreateMusicTimeline(CreatePlan(1), source, intensity: 0.3, maxLineScale: 1.1);
    timeline.Pop(0, false, Zero);

    for (var i = 0; i < 20; i++)
    {
        timeline.Sample(TimeSpan.FromMilliseconds(i * 60), 0.06);
    }

    var loud = timeline.Sample(TimeSpan.FromMilliseconds(1200), 0.06).LineScale;
    Assert.Equal(1.1, loud, 3);

    source.Snapshot = new(0, 0, true);
    for (var i = 0; i < 30; i++)
    {
        timeline.Sample(TimeSpan.FromMilliseconds(1260 + i * 60), 0.06);
    }

    var quiet = timeline.Sample(TimeSpan.FromMilliseconds(3500), 0.06).LineScale;
    Assert.Equal(1.0, quiet, 3);
}

[StaFact]
public void MusicReactiveDisabled_KeepsBaseScales()
{
    var source = new FakeEnergySource { Snapshot = new(1, 1, true) };
    var timeline = CreateMusicTimeline(
        CreatePlan(1),
        source,
        enabled: false,
        intensity: 0.3,
        maxLineScale: 1.3);
    timeline.Pop(0, true, Zero);

    var sample = timeline.Sample(TimeSpan.FromMilliseconds(420), 0);

    Assert.Equal(1, sample.Glyphs[0].Scale, 9);
    Assert.Equal(1, sample.LineScale, 9);
}

[StaFact]
public void NoAudio_UsesFallbackPulseOnPopAndDecays()
{
    var source = new FakeEnergySource { Snapshot = MusicEnergySnapshot.Unavailable };
    var timeline = CreateMusicTimeline(CreatePlan(1), source, intensity: 0.3);
    timeline.Pop(0, true, Zero);

    var peak = 0.0;
    for (var i = 0; i < 10; i++)
    {
        peak = Math.Max(
            peak,
            timeline.Sample(TimeSpan.FromMilliseconds(i * 60), 0.06).LineScale);
    }

    Assert.True(peak > 1.05, $"Peak was {peak}");

    for (var i = 0; i < 40; i++)
    {
        timeline.Sample(TimeSpan.FromMilliseconds(600 + i * 60), 0.06);
    }

    Assert.Equal(1.0, timeline.Sample(TimeSpan.FromMilliseconds(3100), 0.06).LineScale, 3);
}

[StaFact]
public void SyntheticPreview_WithoutAudio_ProducesPeriodicPulse()
{
    var source = new FakeEnergySource { Snapshot = MusicEnergySnapshot.Unavailable };
    var timeline = CreateMusicTimeline(
        CreatePlan(1),
        source,
        intensity: 0.2,
        syntheticPreview: true);
    timeline.Pop(0, false, Zero);

    var before = 0.0;
    for (var i = 0; i < 8; i++)
    {
        before = Math.Max(
            before,
            timeline.Sample(TimeSpan.FromMilliseconds(i * 50), 0.05).LineScale);
    }

    var after = 0.0;
    for (var i = 8; i < 20; i++)
    {
        after = Math.Max(
            after,
            timeline.Sample(TimeSpan.FromMilliseconds(i * 50), 0.05).LineScale);
    }

    Assert.True(before < 1.01, $"Before pulse was {before}");
    Assert.True(after > 1.1, $"After pulse was {after}");
}

[StaFact]
public void AudioReturning_ReplacesFallbackPulse()
{
    var source = new FakeEnergySource { Snapshot = MusicEnergySnapshot.Unavailable };
    var timeline = CreateMusicTimeline(CreatePlan(1), source, intensity: 0.3);
    timeline.Pop(0, true, Zero);
    for (var i = 0; i < 5; i++)
    {
        timeline.Sample(TimeSpan.FromMilliseconds(i * 60), 0.06);
    }

    source.Snapshot = new(0, 0, true);
    for (var i = 0; i < 30; i++)
    {
        timeline.Sample(TimeSpan.FromMilliseconds(300 + i * 60), 0.06);
    }

    Assert.Equal(1.0, timeline.Sample(TimeSpan.FromMilliseconds(2200), 0.06).LineScale, 3);
}

[StaFact]
public void HasActiveFrame_StaysTrueWhileMusicReactiveEnabled()
{
    var source = new FakeEnergySource { Snapshot = new(0, 0, true) };
    var timeline = CreateMusicTimeline(CreatePlan(1), source, intensity: 0.1);
    timeline.Pop(0, false, Zero);

    timeline.Sample(Zero, 0);

    Assert.True(timeline.HasActiveFrame);
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests/FloatingLyrics.App.Tests.csproj --filter "FullyQualifiedName~LineAnimationTimelineTests"`
Expected: 编译失败，构造函数参数不存在。

- [ ] **Step 3: 实现**

- 构造函数保存 `IMusicEnergySource? _musicEnergy` 和 `MusicReactiveOptions _musicReactive`；新增 `double[] _glyphEnergyScale`（初值 1）、`double _linePulse`、`double _fallbackPulse`、`double _previewBeatClock`；`GlyphState` 增加 `EnergyScale`（初值 1）。
- `Pop`：在现有 “首次弹出” 判断之后、创建 `PopAnimation` 之前：
  - 若 `animate && _musicReactive.Enabled` 且 `_musicEnergy?.Read()` 返回 `IsAudioAvailable`：
    `var energy = MusicReactiveMapping.GlyphEnergy(snapshot.Level, snapshot.Punch);`
    `state.EnergyScale = MusicReactiveMapping.GlyphScaleFactor(energy, _musicReactive.Intensity);`
  - 否则 `state.EnergyScale = 1`。
  - 若 `animate && _musicReactive.Enabled` 且音频不可用且非 `SyntheticPreview`：`_fallbackPulse = 1`。
- `Sample`：
  - 逐字帧：`frame = frame with { Scale = frame.Scale * _glyphs[i].EnergyScale };` 放在 `EvaluatePop` 之后、运动/退场之前。
  - 整句：计算 `musicScale`（见下），最终 `lineScale = musicScale * (Shrink 的 lineScale)`。
  - `musicScale`：
    - 关闭时 1。
    - 读取快照；有音频时 `pulse = MusicReactiveMapping.LinePulse(Level, Punch)`。
    - 无音频时：若 `SyntheticPreview`，`_previewBeatClock += delta`，每满 `0.5s` 触发一次 `_fallbackPulse = 1`；`pulse = _fallbackPulse`。
    - `_fallbackPulse = Math.Max(0, _fallbackPulse - delta / 0.18)`。
    - 平滑：`tau = pulse > _linePulse ? 0.04 : 0.18`；`_linePulse += (pulse - _linePulse) * (1 - Math.Exp(-delta / tau))`；`delta` 先钳制到 `[0, 0.06]`。
    - `musicScale = MusicReactiveMapping.LineScale(_linePulse, Intensity, MaxLineScale)`。
  - `ComputeActiveFrame`：在现有逻辑最前面加入 `if (_musicReactive.Enabled && _glyphCount > 0) return true;`。
- 静态弹出（`animate: false`）不设置能量因子、不触发兜底脉冲。

- [ ] **Step 4: 运行测试确认通过**

Run: 同 Step 2
Expected: PASS（含原有测试）。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/Rendering/LineAnimationTimeline.cs tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs
git commit -m "feat(overlay): drive glyph and line scale from music energy"
```

---

### Task 5: WASAPI 回环采集器与探针

**Files:**
- Create: `src/FloatingLyrics.App/Audio/WasapiLoopbackCapture.cs`
- Modify: `tools/FloatingLyrics.Probe/Program.cs`

**Interfaces:**
- Consumes: `FloatingLyrics.Core.Audio.MusicEnergyAnalyzer`。
- Produces:

```csharp
namespace FloatingLyrics.App.Audio;

public interface ILoopbackPacketSink
{
    void OnSamples(ReadOnlySpan<float> interleaved);
    void OnSilence(int frameCount);
}

public sealed class WasapiLoopbackCaptureException : Exception
{
    public int ErrorCode { get; }
}

public sealed class WasapiLoopbackCapture : IDisposable
{
    public WasapiLoopbackCapture(ILoopbackPacketSink sink);
    public int SampleRate { get; }
    public int Channels { get; }
    public bool IsRunning { get; }
    public void Start();
    public void Stop();
    public void Dispose();
}
```

- [ ] **Step 1: 实现采集器**

要求：

- 手写 COM 接口声明（vtable 顺序必须完整）：`IMMDeviceEnumerator`、`IMMDevice`、`IAudioClient`、`IAudioCaptureClient`；
  用 `[ComImport, Guid(...), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]`；
  `MMDeviceEnumerator` 用 `[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class` 的经典写法创建。
- 流程：默认渲染设备（`eRender=0`、`eConsole=0`）→ `Activate(IID_IAudioClient)` → `GetMixFormat` →
  校验 32 位 IEEE float（`wFormatTag == 3`，或 extensible 的 SubFormat 为 IEEE float）→
  `Initialize(Shared, AUDCLNT_STREAMFLAGS_LOOPBACK=0x00020000, 0, 0, format, IntPtr.Zero)` →
  `GetService(IID_IAudioCaptureClient)` → 启动后台线程（`IsBackground = true`）。
- 线程循环（轮询约 10 ms）：
  - `GetNextPacketSize`；为 0 时用 `ManualResetEventSlim.Wait(10)` 等待停止信号；
  - `GetBuffer`；`AUDCLNT_S_BUFFER_EMPTY` 时等待后继续；
  - `AUDCLNT_BUFFERFLAGS_SILENT` → `sink.OnSilence(frames)`；否则 `sink.OnSamples(new ReadOnlySpan<float>((void*)data, frames * Channels))`；
  - `ReleaseBuffer(frames)`，再取下一个包。
- 不使用 `Marshal.Copy`，不为每个包分配数组。
- 任何 `HRESULT < 0` 用 `WasapiLoopbackCaptureException` 包装（`ErrorCode = hr`），线程内捕获后记录 `IsRunning = false` 并退出；不要抛出到进程。
- `Stop()`：置停止信号，`Join(500)`，`client.Stop()`，释放 COM 对象，`IsRunning = false`；`Dispose()` 调 `Stop()`。
- `Start()` 抛出的初始化异常由调用方处理；构造后 `SampleRate`/`Channels` 可用。

- [ ] **Step 2: 给 Probe 加 `audio` 命令**

在 `Main` 的 switch 增加 `"audio" => await RunAudioAsync(cancellation.Token),`，实现：

- 创建 `MusicEnergyAnalyzer(48000, 2)`？不——采样率/声道必须来自采集器；用 sink 在第一次 `OnSamples` 后惰性创建分析器，或由 capture 暴露属性后创建。
- 每 100 ms 打印一次：`Level=0.42 Punch=0.71 Silent=False`；10 秒后退出，Ctrl+C 可提前退出。
- 采集失败时打印 `采集失败: 0xXXXXXXXX` 并返回 1。

- [ ] **Step 3: 构建并人工验证**

Run:
```powershell
dotnet build -c Release
dotnet run --project tools/FloatingLyrics.Probe -c Release -- audio
```

Expected: 播歌时 `Level`/`Punch` 持续变化，鼓点处 `Punch` 明显上升；无声音时 `Silent=True`；Ctrl+C 正常退出，进程无残留。

- [ ] **Step 4: 提交**

```bash
git add src/FloatingLyrics.App/Audio/WasapiLoopbackCapture.cs tools/FloatingLyrics.Probe/Program.cs
git commit -m "feat(audio): add WASAPI loopback capture and probe command"
```

---

### Task 6: 能量服务与可用性跟踪

**Files:**
- Create: `src/FloatingLyrics.App/Audio/MusicAvailabilityTracker.cs`
- Create: `src/FloatingLyrics.App/Audio/MusicCaptureGate.cs`
- Create: `src/FloatingLyrics.App/Audio/MusicEnergyService.cs`
- Modify: `tools/FloatingLyrics.Probe/Program.cs`（`audio` 命令改用服务）
- Test: `tests/FloatingLyrics.App.Tests/Audio/MusicAvailabilityTrackerTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Audio/MusicCaptureGateTests.cs`

**Interfaces:**
- Consumes: `WasapiLoopbackCapture`、`ILoopbackPacketSink`、`MusicEnergyAnalyzer`、`IMusicEnergySource`、`MusicEnergySnapshot`。
- Produces:

```csharp
namespace FloatingLyrics.App.Audio;

public sealed class MusicAvailabilityTracker
{
    public MusicAvailabilityTracker(TimeSpan fallbackDelay);
    public void ReportAudible(long nowMilliseconds);
    public bool IsAvailable(long nowMilliseconds);
    public void Reset();
}

public sealed class MusicCaptureGate
{
    public MusicCaptureGate(TimeSpan stopDelay);
    public void SetDesired(bool desired, long nowMilliseconds);
    public bool IsOpen(long nowMilliseconds);
}

public sealed class MusicEnergyService : IMusicEnergySource, IDisposable
{
    public MusicEnergyService();
    public void SetActive(bool active);
    public MusicEnergySnapshot Read();
    public void Dispose();
}
```

- [ ] **Step 1: 写失败测试**

`MusicAvailabilityTrackerTests`：

```csharp
using FloatingLyrics.App.Audio;

namespace FloatingLyrics.App.Tests.Audio;

public class MusicAvailabilityTrackerTests
{
    [Fact]
    public void IsUnavailable_UntilAudibleThenExpiresAfterThreeSeconds()
    {
        var tracker = new MusicAvailabilityTracker(TimeSpan.FromSeconds(3));

        Assert.False(tracker.IsAvailable(0));

        tracker.ReportAudible(1000);
        Assert.True(tracker.IsAvailable(1000));
        Assert.True(tracker.IsAvailable(3999));
        Assert.False(tracker.IsAvailable(4000));

        tracker.ReportAudible(5000);
        Assert.True(tracker.IsAvailable(5000));

        tracker.Reset();
        Assert.False(tracker.IsAvailable(5000));
    }
}
```

`MusicCaptureGateTests`：

```csharp
using FloatingLyrics.App.Audio;

namespace FloatingLyrics.App.Tests.Audio;

public class MusicCaptureGateTests
{
    [Fact]
    public void OpensImmediatelyAndClosesAfterStopDelay()
    {
        var gate = new MusicCaptureGate(TimeSpan.FromSeconds(2));

        Assert.False(gate.IsOpen(0));

        gate.SetDesired(true, 0);
        Assert.True(gate.IsOpen(0));

        gate.SetDesired(false, 1000);
        Assert.True(gate.IsOpen(2999));
        Assert.False(gate.IsOpen(3000));

        gate.SetDesired(true, 2500);
        Assert.True(gate.IsOpen(2500));

        gate.SetDesired(false, 2600);
        gate.SetDesired(true, 3000);
        Assert.True(gate.IsOpen(5000));
    }
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests/FloatingLyrics.App.Tests.csproj --filter "FullyQualifiedName~MusicAvailabilityTrackerTests|FullyQualifiedName~MusicCaptureGateTests"`
Expected: 编译失败。

- [ ] **Step 3: 实现纯逻辑**

- `MusicAvailabilityTracker`：
  - 保存 `_fallbackDelayMs`、`_lastAudibleMs`（`long.MinValue` 表示从未有声）。
  - `ReportAudible(now)` 写入 `_lastAudibleMs`。
  - `IsAvailable(now)`：`_lastAudibleMs != long.MinValue && now - _lastAudibleMs < _fallbackDelayMs`。
  - `Reset()` 回到 `long.MinValue`。
  - 负数/时间倒流时按不可用处理（`now - last < 0` 视为过期）。
- `MusicCaptureGate`：
  - `SetDesired(true, now)`：`_desired=true`，`_stopAtMs = long.MaxValue`。
  - `SetDesired(false, now)`：`_desired=false`，`_stopAtMs = now + stopDelayMs`。
  - `IsOpen(now)`：`_desired || now < _stopAtMs`。
  - 重复 `SetDesired(false)` 不延长停止时间（保持最早的停止点）。

- [ ] **Step 4: 运行测试确认通过**

Run: 同 Step 2
Expected: PASS。

- [ ] **Step 5: 实现 `MusicEnergyService` 并更新 Probe**

- 字段：`WasapiLoopbackCapture? _capture`、`MusicEnergyAnalyzer? _analyzer`、`MusicAvailabilityTracker _availability`（3s）、`MusicCaptureGate _gate`（2s）、`System.Threading.Timer _housekeeping`（250 ms）、`double _level`、`double _punch`、`long _lastAudibleTick`、`bool _disposed`、`long _retryAfterTick`。
- `SetActive(bool)`：
  - `_gate.SetDesired(active, Environment.TickCount64)`；
  - `active` 时立即 `EnsureRunning()`；
  - 启动/停止 housekeeping 定时器（`Change(250, 250)`），空闲且 gate 关闭时停止定时器。
- `EnsureRunning()`：若 `_capture?.IsRunning == true` 直接返回；否则创建 capture + analyzer，`Start()`；
  成功记一条 `AppLog.Info`（采样率、声道），失败记 `AppLog.Warn`（HRESULT，30 秒限流）并设 `_retryAfterTick = now + 5000`。
- housekeeping：
  - 若 `_gate.IsOpen(now)` 且未运行且 `now >= _retryAfterTick` → `EnsureRunning()`；
  - 若 `!gate.IsOpen(now)` 且运行 → `StopCapture()`。
- `ILoopbackPacketSink` 实现（服务内部）：
  - `OnSamples`：`_analyzer.Analyze(span)`，`Volatile.Write` 写 `_level`/`_punch`；若无静音则 `ReportAudible` 并写 `_lastAudibleTick`。
  - `OnSilence`：`_analyzer.Decay(frames)`，写快照。
- `Read()`：`available = _capture?.IsRunning == true && _availability.IsAvailable(Environment.TickCount64)`；返回 `new MusicEnergySnapshot(Volatile.Read(ref _level), Volatile.Read(ref _punch), available)`。
- `StopCapture()`：`_capture.Stop()`；`Dispose`；清空引用；`_level=_punch=0`；`_availability.Reset()`。
- `Dispose()`：停定时器、`StopCapture()`，置 `_disposed`；不得阻塞超过 500ms。
- 所有启动/停止失败都不得抛出到 UI 线程。
- 更新 Probe 的 `audio` 命令：改用 `MusicEnergyService`；每 100ms 打印 `Level/Punch/Available`；`SetActive(true)` 开始，Ctrl+C 或 10 秒后 `SetActive(false)` 并 `Dispose`。

- [ ] **Step 6: 构建并人工验证**

Run:
```powershell
dotnet build -c Release
dotnet run --project tools/FloatingLyrics.Probe -c Release -- audio
```

Expected: `Available=True`，`Level/Punch` 随音乐变化；暂停音乐 3 秒后 `Available=False`；再次播放恢复 `True`。

- [ ] **Step 7: 提交**

```bash
git add src/FloatingLyrics.App/Audio/MusicAvailabilityTracker.cs src/FloatingLyrics.App/Audio/MusicCaptureGate.cs src/FloatingLyrics.App/Audio/MusicEnergyService.cs tools/FloatingLyrics.Probe/Program.cs tests/FloatingLyrics.App.Tests/Audio/MusicAvailabilityTrackerTests.cs tests/FloatingLyrics.App.Tests/Audio/MusicCaptureGateTests.cs
git commit -m "feat(audio): add music energy service lifecycle"
```

---

### Task 7: OverlayManager 与播放状态接线

**Files:**
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs`
- Modify: `src/FloatingLyrics.App/Engine/LyricEngine.cs`

**Interfaces:**
- Consumes: `MusicEnergyService`、`MusicReactivePolicy`、`MusicReactiveMapping.ScaleLimit`、`MusicReactiveOptions`、`LineAnimationTimeline` 新构造函数。
- Produces:
  - `OverlayManager.SetPlaybackActive(bool active) : void`
  - `OverlayManager.Prepare(..., bool syntheticPreview = false)`

- [ ] **Step 1: 接入采集生命周期**

- 新增字段：`private readonly MusicEnergyService _musicEnergy = new();`、`private bool _playbackActive;`。
- 新增方法：

```csharp
public void SetPlaybackActive(bool active)
{
    if (_disposed || _playbackActive == active)
    {
        return;
    }

    _playbackActive = active;
    UpdateMusicReactiveState();
}

private void UpdateMusicReactiveState()
{
    if (_disposed)
    {
        return;
    }

    var animation = _config.Current.Animation;
    var hasLyrics = _lines.Count > 0 || _previewLine is not null;
    _musicEnergy.SetActive(MusicReactivePolicy.ShouldCapture(
        animation.MusicReactiveEnabled,
        _userVisible,
        hasLyrics,
        _playbackActive));
}
```

- 在以下位置调用 `UpdateMusicReactiveState()`：
  - `Handle` switch 结束后；
  - `ClearAll` 末尾；
  - `ShowPreview` 在 `_previewLine` 赋值/清除后（含提前返回前先调用一次）；
  - `StopPreview` 末尾；
  - `SetUserVisible` 末尾；
  - `RefreshStyle` 末尾；
  - `SetPlaybackActive` 内；
  - `Dispose` 中 `_musicEnergy.Dispose()` 前。
- `Dispose` 增加 `_musicEnergy.Dispose();`（放在清理窗口表面之后）。

- [ ] **Step 2: 把能量与选项传入时间线**

- `Prepare` 增加参数 `bool syntheticPreview = false`，并修改调用：
  - `ShowPreview` / `RebuildPreview` 传 `syntheticPreview: true`；
  - `ShowLine` / `Rebuild` 使用默认 `false`。
- 在最终 `plan` 确定后（宽度二次适配之后）：

```csharp
var maxLineScale = MusicReactiveMapping.ScaleLimit(
    plan.ContentSize.Width,
    plan.ContentSize.Height,
    WindowPadding);
var musicReactive = new MusicReactiveOptions(
    config.Animation.MusicReactiveEnabled,
    config.Animation.MusicReactiveIntensity,
    syntheticPreview,
    maxLineScale);
```

- 时间线构造改为：

```csharp
var timeline = new LineAnimationTimeline(
    plan,
    animation,
    SystemParameters.ClientAreaAnimation,
    _random.Next(),
    _musicEnergy,
    musicReactive);
```

- [ ] **Step 3: 接入歌词引擎的播放状态**

在 `LyricEngine`：

- `HandleSample`：在 `_currentSample = sample;` 之后调用
  `_overlay.SetPlaybackActive(sample.IsPlaying && !_paused);`
- `HandleNoPlayback`：在 `_overlay.ClearAll();` 前调用 `_overlay.SetPlaybackActive(false);`
- `TogglePause`：在 `_paused = !_paused;` 之后调用
  `_overlay.SetPlaybackActive(!_paused && _currentSample is { IsPlaying: true });`

- [ ] **Step 4: 构建并运行现有测试**

Run:
```powershell
dotnet build -c Release
dotnet test
```
Expected: 全绿。

- [ ] **Step 5: 人工验证**

1. 打开设置 → 动画 → 开启「音乐律动」，强度调至 20%，点击「实时预览」，播歌：预览句整行随鼓点弹动。
2. 关闭功能：预览句不再弹动，采集线程停止（日志有 stop 记录）。
3. 暂停歌曲：下一句不再跟随（暂停后采集停止）。
4. 换句：日志中不出现采集 start/stop 抖动（2 秒去抖生效）。
5. 长句 + 3D 透视 + 30% 强度：歌词不被裁切、不跳位。

- [ ] **Step 6: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/OverlayManager.cs src/FloatingLyrics.App/Engine/LyricEngine.cs
git commit -m "feat(overlay): wire music reactivity into overlay and playback"
```

---

### Task 8: 设置页控件

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/SettingsResetScopesTests.cs`

**Interfaces:**
- Consumes: `AnimationConfig.MusicReactiveEnabled`、`AnimationConfig.MusicReactiveIntensity`。
- Produces: 控件 `MusicReactiveSwitch`、`MusicReactiveIntensityRow`（XAML name）。

- [ ] **Step 1: 补重置测试**

在 `ResetAnimation_RestoresOnlyTheAnimationSection` 的初始化器里加入：

```csharp
MusicReactiveEnabled = true,
MusicReactiveIntensity = 0.25,
```

在 `ResetAnimation` 调用后的断言里加入：

```csharp
Assert.False(config.Animation.MusicReactiveEnabled);
Assert.Equal(0.1, config.Animation.MusicReactiveIntensity);
```

Run: `dotnet test tests/FloatingLyrics.App.Tests/FloatingLyrics.App.Tests.csproj --filter "FullyQualifiedName~SettingsResetScopesTests"`
Expected: PASS（配置重置已整体替换 `AnimationConfig`，此步只锁行为）。

- [ ] **Step 2: 添加 XAML 卡片**

在 `AnimationPage.xaml` 的「节奏」卡片之后、3D Expander 之前插入：

```xml
<controls:SettingCard Header="音乐律动" Margin="0,0,0,12">
    <StackPanel>
        <controls:SettingRow Label="音乐律动"
                             Hint="歌词随系统正在播放的声音起伏；仅在歌词显示且音乐播放时采集系统声音，不保存内容。"
                             Margin="0,0,0,10">
            <controls:ToggleSwitch x:Name="MusicReactiveSwitch"
                                   AccessibleName="音乐律动"
                                   IsOnChanged="OnToggleChanged" />
        </controls:SettingRow>

        <controls:SettingRow Label="律动强度"
                             Hint="数值越大，鼓点与逐字大小的起伏越明显；独占模式或受保护音频下会自动改用歌词节奏。">
            <controls:SliderRow x:Name="MusicReactiveIntensityRow"
                                Minimum="0"
                                Maximum="30"
                                Unit="%"
                                ValueFormat="0"
                                Step="1"
                                AccessibleName="律动强度"
                                IsEnabled="{Binding IsOn, ElementName=MusicReactiveSwitch}"
                                ValueChanged="OnSliderChanged" />
        </controls:SettingRow>
    </StackPanel>
</controls:SettingCard>
```

- [ ] **Step 3: 接入加载与保存**

在 `AnimationPage.LoadFromConfig()` 中加入：

```csharp
MusicReactiveSwitch.IsOn = animation.MusicReactiveEnabled;
MusicReactiveIntensityRow.Value = animation.MusicReactiveIntensity * 100.0;
```

在 `ApplyFromControls()` 的 `_config.Update(...)` 内加入：

```csharp
animation.MusicReactiveEnabled = MusicReactiveSwitch.IsOn;
animation.MusicReactiveIntensity = MusicReactiveIntensityRow.Value / 100.0;
```

- [ ] **Step 4: 构建并人工验证**

Run:
```powershell
dotnet build -c Release
dotnet test
```

Expected: 全绿；设置页出现「音乐律动」卡片，开关可禁用强度滑杆，修改后写回 `config.json`（`musicReactiveEnabled` / `musicReactiveIntensity`）。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml.cs tests/FloatingLyrics.App.Tests/Settings/SettingsResetScopesTests.cs
git commit -m "feat(settings): expose music-reactive animation controls"
```

---

### Task 9: 全量验证

**Files:** 无新增；仅在发现问题时修改对应任务的文件并补测试。

- [ ] **Step 1: 全量构建与测试**

Run:
```powershell
dotnet build -c Release
dotnet test
```

Expected: 0 warning / 0 error（允许仓库既有告警），全部测试通过。

- [ ] **Step 2: 手工验收清单**

- 播重低音歌曲：整句随鼓点「快起慢落」，逐字出现时大小有明显强弱差异。
- 设置页实时预览：
  - 有音乐时跟随真实音乐；
  - 无音乐时看到约 500ms 的合成节拍脉冲。
- 播放器独占模式 / 受保护音频：3 秒内退回歌词节奏，日志记录回退，无异常。
- 暂停、隐藏歌词、关闭功能：采集停止（日志 stop），CPU 回落。
- 连续换句、拖动进度：日志无采集 start/stop 抖动。
- 切换默认音频设备：能恢复或安全退回。
- 3D 透视 + 长句换行 + 30% 强度：无裁切、无整行跳位。
- 关闭功能 + 重启应用：配置保留，默认不采集。
- 旧配置文件（无新字段）：启动正常，默认关闭。

- [ ] **Step 3: 记录验证结果**

在任务评论或最终总结中记录：构建结果、测试数量、手工验证项逐条结论。若发现问题，回到对应任务补测试并修复，再重跑本任务。

---

## 自查记录

- **规格覆盖**：配置、采集、分析、服务、渲染、播放接线、设置、兜底、裁切保护、测试与手工验收均有对应任务。
- **类型一致性**：`MusicEnergyFrame`（分析器输出）与 `MusicEnergySnapshot`（渲染读取）分开命名；`MusicReactiveOptions` 仅出现在 Task 3 之后；时间线构造函数与 Task 7 调用一致。
- **Review Focus 对应**：五项均指向具体任务与测试。
- **比例**：计划描述接口与测试，实现细节留给实现者；分析器算法给到可测伪代码级，但未写完整文件。
