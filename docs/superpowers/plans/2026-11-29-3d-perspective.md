# 歌词 3D 透视 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 用整行平面 3D 投影替换现有“逐字缩放 + 切变”的假纵深，并在设置中开放随机角度与透视范围。

**Architecture:** Core 负责配置字段与随机姿态解析；App 用 `Viewport3D + Viewport2DVisual3D + MatrixCamera` 承载内部 plane 容器（矩阵数学不变），再按投影包围盒确定歌词窗口尺寸；设置页暴露开关、四个上限滑杆与方向。

**Tech Stack:** C# / .NET 10 / WPF / xUnit / `Viewport3D` + `Viewport2DVisual3D` + `MatrixCamera`（矩阵数学沿用 `Matrix3D`，不变）

**Spec:** `docs/superpowers/specs/2026-11-29-3d-perspective-design.md`

## Execution notes (authoritative)

- WPF 没有 `Matrix3DProjection`；实际用 `Viewport3D + Viewport2DVisual3D + MatrixCamera`，矩阵数学与 `ProjectBounds` 保留。
- 方向符号：`LeftFarRightNear => -1`、`RightFarLeftNear => +1`；Task 1 代码块与测试中的旧符号以本节为准。
- 退出纹理留白 60 DIP，只进入 plane 纹理，不进入 `ContentSize`；透视距离按内容宽度；`CreateMatrix` 只保留 6 参版本。
- 视觉终验因用户在主屏工作而推迟；代码/测试/Release 构建已完成。

## Global Constraints

- 构建 SDK：`C:\Users\11355\.dotnet\dotnet.exe`（不在 PATH）。
- `FloatingLyrics.Core` 保持无 UI 依赖，不得引用 WPF。
- 3D 关闭时必须完全平铺，不应用任何投影。
- 可调范围：偏航 0–35°，俯仰 0–20°，滚转 0–10°，透视强度 0–1。
- 默认值：开启、18°、5°、2°、0.6、随机方向。
- 保留逐字弹出、漂浮、抖动、退场动画与现有配色。
- 每句随机系数固定在 0.35–1.0，不新增“随机下限”控件。

## Review Focus

- 把四个参数拉到最大（35°/20°/10°/100%）时歌词不被窗口裁切 —— Task 2/3 的视觉验证。
- “左远右近 / 右远左近”方向必须与文字实际远近一致 —— Task 3 的视觉验证。
- 关闭 3D 后必须没有残留倾斜或透视 —— Task 3 的视觉验证。
- 旧配置（含 `depthStrength` / `depthDirection`）升级后仍能加载并落到新默认值 —— Task 1/4 的配置测试。
- 3D 投影与逐字退场（散开、尘埃）叠加时不崩溃、不消失 —— Task 4 的视觉验证。

---

### Task 1: Core 透视配置与姿态解析

**Files:**
- Modify: `src/FloatingLyrics.Core/Config/AppConfig.cs`
- Create: `src/FloatingLyrics.Core/Lyrics/PerspectiveLayout.cs`
- Create: `tests/FloatingLyrics.Core.Tests/Lyrics/PerspectiveLayoutTests.cs`
- Modify: `tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs`

**Interfaces:**
- Consumes: 无。
- Produces:
  - `enum PerspectiveDirection { Random, LeftFarRightNear, RightFarLeftNear }`
  - `AppConfig.Animation` 新字段：`bool Perspective3D`、`double PerspectiveYawMax`、`double PerspectivePitchMax`、`double PerspectiveRollMax`、`double PerspectiveStrength`、`PerspectiveDirection PerspectiveDirection`
  - `readonly record struct PerspectivePose(double YawDegrees, double PitchDegrees, double RollDegrees, double PerspectiveStrength)`
  - `PerspectiveLayout.Resolve(double yawMax, double pitchMax, double rollMax, double strength, PerspectiveDirection direction, double intensity, double directionRandom, double rollRandom) -> PerspectivePose`
  - `PerspectiveLayout.PerspectiveDistanceFactor(double strength) -> double`

- [ ] **Step 1: 写失败的测试**

`tests/FloatingLyrics.Core.Tests/Lyrics/PerspectiveLayoutTests.cs`：

```csharp
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.Core.Lyrics;

public class PerspectiveLayoutTests
{
    [Fact]
    public void Resolve_ZeroCaps_ReturnsFlatPose()
    {
        var pose = PerspectiveLayout.Resolve(0, 0, 0, 0, PerspectiveDirection.Random, 1, 1, 1);
        Assert.Equal(0, pose.YawDegrees);
        Assert.Equal(0, pose.PitchDegrees);
        Assert.Equal(0, pose.RollDegrees);
        Assert.Equal(0, pose.PerspectiveStrength);
    }

    [Fact]
    public void Resolve_AppliesIntensityAndDirection()
    {
        var pose = PerspectiveLayout.Resolve(
            20, 10, 4, 0.8, PerspectiveDirection.LeftFarRightNear, 0.5, -1, 0.5);
        Assert.Equal(-10, pose.YawDegrees, 6);
        Assert.Equal(-5, pose.PitchDegrees, 6);
        Assert.Equal(1, pose.RollDegrees, 6);
        Assert.Equal(0.4, pose.PerspectiveStrength, 6);
    }

    [Fact]
    public void Resolve_RightFarLeftNear_MirrorsYaw()
    {
        var pose = PerspectiveLayout.Resolve(
            20, 0, 0, 0.5, PerspectiveDirection.RightFarLeftNear, 1, 1, 0);
        Assert.Equal(20, pose.YawDegrees, 6);
    }

    [Fact]
    public void Resolve_RandomDirection_UsesRandomSign()
    {
        var left = PerspectiveLayout.Resolve(
            20, 0, 0, 0.5, PerspectiveDirection.Random, 1, 0.4, 0);
        var right = PerspectiveLayout.Resolve(
            20, 0, 0, 0.5, PerspectiveDirection.Random, 1, -0.4, 0);
        Assert.Equal(20, left.YawDegrees, 6);
        Assert.Equal(-20, right.YawDegrees, 6);
    }

    [Fact]
    public void Resolve_ClampsIntensity()
    {
        var pose = PerspectiveLayout.Resolve(
            20, 10, 4, 1, PerspectiveDirection.LeftFarRightNear, 5, 0, -5);
        Assert.Equal(-20, pose.YawDegrees, 6);
        Assert.Equal(-10, pose.PitchDegrees, 6);
        Assert.Equal(-4, pose.RollDegrees, 6);
        Assert.Equal(1, pose.PerspectiveStrength, 6);
    }

    [Fact]
    public void PerspectiveDistanceFactor_MapsStrengthToRange()
    {
        Assert.Equal(3.0, PerspectiveLayout.PerspectiveDistanceFactor(0), 6);
        Assert.Equal(1.8, PerspectiveLayout.PerspectiveDistanceFactor(0.6), 6);
        Assert.Equal(1.0, PerspectiveLayout.PerspectiveDistanceFactor(1), 6);
    }
}
```

在 `AppConfigTests.cs` 追加：

```csharp
[Fact]
public void Defaults_IncludePerspectiveSettings()
{
    var config = AppConfig.CreateDefault();
    Assert.True(config.Animation.Perspective3D);
    Assert.Equal(18, config.Animation.PerspectiveYawMax);
    Assert.Equal(5, config.Animation.PerspectivePitchMax);
    Assert.Equal(2, config.Animation.PerspectiveRollMax);
    Assert.Equal(0.6, config.Animation.PerspectiveStrength);
    Assert.Equal(PerspectiveDirection.Random, config.Animation.PerspectiveDirection);
}

[Fact]
public void Normalize_ClampsPerspectiveSettings()
{
    var config = AppConfig.CreateDefault();
    config.Animation.PerspectiveYawMax = 99;
    config.Animation.PerspectivePitchMax = -1;
    config.Animation.PerspectiveRollMax = 99;
    config.Animation.PerspectiveStrength = 2;
    config.Animation.PerspectiveDirection = (PerspectiveDirection)99;

    config.Normalize();

    Assert.Equal(35, config.Animation.PerspectiveYawMax);
    Assert.Equal(0, config.Animation.PerspectivePitchMax);
    Assert.Equal(10, config.Animation.PerspectiveRollMax);
    Assert.Equal(1, config.Animation.PerspectiveStrength);
    Assert.Equal(PerspectiveDirection.Random, config.Animation.PerspectiveDirection);
}

[Fact]
public void Clone_CopiesPerspectiveSettings()
{
    var config = new AppConfig();
    config.Animation.Perspective3D = false;
    config.Animation.PerspectiveYawMax = 12;
    config.Animation.PerspectivePitchMax = 7;
    config.Animation.PerspectiveRollMax = 3;
    config.Animation.PerspectiveStrength = 0.4;
    config.Animation.PerspectiveDirection = PerspectiveDirection.RightFarLeftNear;

    var clone = config.Clone();

    Assert.False(clone.Animation.Perspective3D);
    Assert.Equal(12, clone.Animation.PerspectiveYawMax);
    Assert.Equal(7, clone.Animation.PerspectivePitchMax);
    Assert.Equal(3, clone.Animation.PerspectiveRollMax);
    Assert.Equal(0.4, clone.Animation.PerspectiveStrength);
    Assert.Equal(PerspectiveDirection.RightFarLeftNear, clone.Animation.PerspectiveDirection);
}

[Fact]
public void LegacyJson_OldDepthFields_KeepPerspectiveDefaults()
{
    const string json = """
        { "animation": { "depthStrength": 0.2, "depthDirection": "leftFarRightNear" } }
        """;
    var config = JsonSerializer.Deserialize<AppConfig>(
        json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    config.Normalize();

    Assert.True(config.Animation.Perspective3D);
    Assert.Equal(18, config.Animation.PerspectiveYawMax);
    Assert.Equal(0.6, config.Animation.PerspectiveStrength);
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `& "C:\Users\11355\.dotnet\dotnet.exe" test tests\FloatingLyrics.Core.Tests\FloatingLyrics.Core.Tests.csproj -c Debug`
Expected: 编译失败，提示 `PerspectiveDirection` / `PerspectiveLayout` / 新属性不存在。

- [ ] **Step 3: 实现配置字段**

在 `AppConfig.cs` 的 `DepthDirection` 旁新增：

```csharp
public enum PerspectiveDirection
{
    Random,
    LeftFarRightNear,
    RightFarLeftNear,
}
```

在 `AnimationConfig` 中新增（保留旧 `DepthStrength` / `DepthDirection`，Task 4 再删）：

```csharp
public bool Perspective3D { get; set; } = true;

public double PerspectiveYawMax { get; set; } = 18;

public double PerspectivePitchMax { get; set; } = 5;

public double PerspectiveRollMax { get; set; } = 2;

public double PerspectiveStrength { get; set; } = 0.6;

public PerspectiveDirection PerspectiveDirection { get; set; } = PerspectiveDirection.Random;
```

在 `Clone()` 的 `Animation` 初始化器中复制以上六个字段；在 `Normalize()` 的 animation 段追加：

```csharp
animation.PerspectiveYawMax = Math.Clamp(animation.PerspectiveYawMax, 0, 35);
animation.PerspectivePitchMax = Math.Clamp(animation.PerspectivePitchMax, 0, 20);
animation.PerspectiveRollMax = Math.Clamp(animation.PerspectiveRollMax, 0, 10);
animation.PerspectiveStrength = Math.Clamp(animation.PerspectiveStrength, 0, 1);
if (!Enum.IsDefined(animation.PerspectiveDirection))
{
    animation.PerspectiveDirection = PerspectiveDirection.Random;
}
```

- [ ] **Step 4: 实现 `PerspectiveLayout`**

`src/FloatingLyrics.Core/Lyrics/PerspectiveLayout.cs`：

```csharp
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.Core.Lyrics;

public readonly record struct PerspectivePose(
    double YawDegrees,
    double PitchDegrees,
    double RollDegrees,
    double PerspectiveStrength);

public static class PerspectiveLayout
{
    public static PerspectivePose Resolve(
        double yawMax,
        double pitchMax,
        double rollMax,
        double strength,
        PerspectiveDirection direction,
        double intensity,
        double directionRandom,
        double rollRandom)
    {
        var t = Math.Clamp(intensity, 0, 1);
        var sign = direction switch
        {
            PerspectiveDirection.LeftFarRightNear => -1,
            PerspectiveDirection.RightFarLeftNear => 1,
            _ => directionRandom >= 0 ? 1 : -1,
        };

        return new PerspectivePose(
            Math.Max(0, yawMax) * t * sign,
            -Math.Max(0, pitchMax) * t,
            Math.Max(0, rollMax) * t * Math.Clamp(rollRandom, -1, 1),
            Math.Clamp(strength, 0, 1) * t);
    }

    public static double PerspectiveDistanceFactor(double strength) =>
        3.0 - 2.0 * Math.Clamp(strength, 0, 1);
}
```

- [ ] **Step 5: 运行测试确认通过**

Run: `& "C:\Users\11355\.dotnet\dotnet.exe" test tests\FloatingLyrics.Core.Tests\FloatingLyrics.Core.Tests.csproj -c Debug`
Expected: 全部通过。

- [ ] **Step 6: 提交**

```bash
git add src/FloatingLyrics.Core/Config/AppConfig.cs src/FloatingLyrics.Core/Lyrics/PerspectiveLayout.cs tests/FloatingLyrics.Core.Tests/Lyrics/PerspectiveLayoutTests.cs tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs
git commit -m "feat(config): add adjustable 3d perspective settings"
```

---

### Task 2: 渲染层把整行投影到 3D 平面

**Files:**
- Create: `src/FloatingLyrics.App/Overlay/PerspectiveProjection.cs`
- Modify: `src/FloatingLyrics.App/Overlay/AnimationSettings.cs`
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs:512-525`
- Modify: `src/FloatingLyrics.App/Overlay/LyricLineVisual.cs`

**Interfaces:**
- Consumes: Task 1 的配置字段、`PerspectiveLayout.Resolve`、`PerspectiveLayout.PerspectiveDistanceFactor`、`PerspectivePose`。
- Produces:
  - `PerspectiveProjection.CreateMatrix(double width, double height, PerspectivePose pose) -> Matrix3D`
  - `PerspectiveProjection.ProjectBounds(Matrix3D matrix, Rect bounds) -> Rect`

- [ ] **Step 1: 更新动画设置快照**

用五个新字段替换 `double DepthStrength`，并把原来的 `DepthDirection Direction` 改为 `PerspectiveDirection Direction`；`Direction` 保持在 `ShakeAmplitude` 之后的原位置。最终参数顺序必须为：

```csharp
bool Elastic,
bool Rotate,
bool FlyIn,
bool ColorGlow,
double Speed,
double JitterPixels,
double JitterDegrees,
int FadeOutMs,
bool Perspective3D,
double PerspectiveYawMax,
double PerspectivePitchMax,
double PerspectiveRollMax,
double PerspectiveStrength,
double FloatAmplitude,
double FloatSpeed,
double ShakeAmplitude,
PerspectiveDirection Direction,
MotionMode Mode,
ExitEffect Exit
```

同步修改 `OverlayManager.Prepare` 中的构造调用，把 `config.Animation` 的新字段按同一顺序传入。

- [ ] **Step 2: 新建 `PerspectiveProjection`**

`src/FloatingLyrics.App/Overlay/PerspectiveProjection.cs`：

```csharp
using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.Core.Lyrics;

namespace FloatingLyrics.App.Overlay;

internal static class PerspectiveProjection
{
    public static Matrix3D CreateMatrix(double width, double height, PerspectivePose pose)
    {
        var cx = width / 2;
        var cy = height / 2;
        var distance = Math.Max(1, width * PerspectiveLayout.PerspectiveDistanceFactor(pose.PerspectiveStrength));

        var matrix = Matrix3D.Identity;
        matrix.Append(Translation(-cx, -cy, 0));
        matrix.Append(Rotation(new Vector3D(1, 0, 0), pose.PitchDegrees));
        matrix.Append(Rotation(new Vector3D(0, 1, 0), pose.YawDegrees));
        matrix.Append(Rotation(new Vector3D(0, 0, 1), pose.RollDegrees));
        matrix.Append(Translation(cx, cy, 0));

        // Perspective must be composed after the rotations: a flat plane at
        // z = 0 only gains foreshortening once the rotation gives it depth.
        var perspective = Matrix3D.Identity;
        perspective.M34 = -1.0 / distance;
        matrix.Append(perspective);
        return matrix;
    }

    public static Rect ProjectBounds(Matrix3D matrix, Rect bounds)
    {
        var topLeft = Project(matrix, bounds.Left, bounds.Top);
        var topRight = Project(matrix, bounds.Right, bounds.Top);
        var bottomLeft = Project(matrix, bounds.Left, bounds.Bottom);
        var bottomRight = Project(matrix, bounds.Right, bounds.Bottom);

        var minX = Math.Min(Math.Min(topLeft.X, topRight.X), Math.Min(bottomLeft.X, bottomRight.X));
        var minY = Math.Min(Math.Min(topLeft.Y, topRight.Y), Math.Min(bottomLeft.Y, bottomRight.Y));
        var maxX = Math.Max(Math.Max(topLeft.X, topRight.X), Math.Max(bottomLeft.X, bottomRight.X));
        var maxY = Math.Max(Math.Max(topLeft.Y, topRight.Y), Math.Max(bottomLeft.Y, bottomRight.Y));
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    private static Point Project(Matrix3D matrix, double x, double y)
    {
        var p = matrix.Transform(new Point4D(x, y, 0, 1));
        var w = Math.Abs(p.W) < 1e-6 ? 1 : p.W;
        return new Point(p.X / w, p.Y / w);
    }

    private static Matrix3D Translation(double x, double y, double z)
    {
        var matrix = Matrix3D.Identity;
        matrix.Translate(new Vector3D(x, y, z));
        return matrix;
    }

    private static Matrix3D Rotation(Vector3D axis, double degrees)
    {
        var matrix = Matrix3D.Identity;
        matrix.Rotate(new Quaternion(axis, degrees));
        return matrix;
    }
}
```

- [ ] **Step 3: 重写 `LyricLineVisual` 的布局**

在构造函数中：

1. 删除 `DepthLayout` 的 `ResolveDirection`、`LinePose`、`UnitDepth`、`ScaledWidths` 调用，以及 `poseEnabled` / `widthInflation` / `heightInflation` / `ApplyPose`。
2. 保留 `motionAllowed` 对漂浮/抖动的门控；3D 透视不受系统动画开关影响。
3. 在测量循环后生成随机姿态：

```csharp
var pose = _animation.Perspective3D
    ? PerspectiveLayout.Resolve(
        _animation.PerspectiveYawMax,
        _animation.PerspectivePitchMax,
        _animation.PerspectiveRollMax,
        _animation.PerspectiveStrength,
        _animation.Direction,
        0.35 + _random.NextDouble() * 0.65,
        NextRandomUnit(),
        NextRandomUnit())
    : default;
```

4. 布局不再按深度缩放。每个字使用固定尺寸：
   - `image.Width = metrics.Width + padding * 2`，`image.Height = baseHeights[i]`。
   - `host.Width = image.Width`，`host.Height = baseHeights[i]`，`host.Opacity = 1`。
   - `Canvas.SetLeft(image, spaceWidths[i])`，`Canvas.SetTop(image, 0)`。
   - 记录 `(host, cursor + jitterX, jitterY)`；`cursor += advanceWidths[i]`。
   - 不再计算 `depth`、`scaledAdvance`、`scaledHeight`、`scaledPadding`。
5. 平面坐标：
   - `layoutWidth = Math.Max(totalAdvance + padding * 2, translationWidth)`；`layoutHeight` 为字形与译文的总高。
   - 创建 `plane = new Canvas { Width = layoutWidth, Height = layoutHeight, ClipToBounds = false, IsHitTestVisible = false }`。
   - `_motionLayer.Width = layoutWidth; _motionLayer.Height = layoutHeight;`，把 `_motionLayer` 加入 `plane`。
   - host 左坐标直接使用 `cursor + jitterX`（左辉光从 0 开始）；译文 x = `Math.Max(0, (layoutWidth - image.Width) / 2)`，y = 字样总高 + `TranslationGap`。
6. 计算投影与外框：

```csharp
var motionMarginX = motionAllowed ? floatMargin * 0.6 + shakeMargin + 4 + layoutWidth * 0.012 : 0;
var motionMarginY = motionAllowed ? floatMargin + shakeMargin + 4 + layoutHeight * 0.012 : 0;
var projection = _animation.Perspective3D
    ? PerspectiveProjection.CreateMatrix(layoutWidth, layoutHeight, pose)
    : Matrix3D.Identity;
var projected = PerspectiveProjection.ProjectBounds(
    projection,
    new Rect(-motionMarginX, -motionMarginY,
             layoutWidth + motionMarginX * 2, layoutHeight + motionMarginY * 2));
const double safety = 4;
var contentSize = new Size(projected.Width + safety * 2, projected.Height + safety * 2);

// Execution note: WPF has no Matrix3DProjection. Shipped code hosts `plane`
// on a Viewport3D + Viewport2DVisual3D and applies this matrix through
// MatrixCamera. The matrix math and projected bounds below are unchanged.
if (_animation.Perspective3D)
{
    // Attach `plane` to the 3D viewport here (see shipped LyricLineVisual).
}

Canvas.SetLeft(plane, safety - projected.Left);
Canvas.SetTop(plane, safety - projected.Top);
Children.Add(plane);
ContentSize = contentSize;
Width = contentSize.Width;
Height = contentSize.Height;
```

7. 删除 `ApplyPose` 方法及所有 `DepthLayout` 引用；保留 `using FloatingLyrics.Core.Lyrics;`（`LyricLine` 仍需要），并新增 `using System.Windows.Media.Media3D;` 以使用 `Matrix3D`。
8. 确保 `ClipToBounds = false`，且 `_motionLayer` 仍承载漂浮/抖动/退场变换。

- [ ] **Step 4: 编译**

Run: `& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Debug`
Expected: 0 错误。

- [ ] **Step 5: 实机检查**

停止正在运行的 `FloatingLyrics`，启动 Debug 产物；播放网易云音乐，打开设置里的“实时预览”，截图确认：

- 整行出现梯形透视（近大远小），不再是逐字缩放。
- 歌词没有被窗口裁切。
- 逐字弹出、漂浮、抖动仍正常。

- [ ] **Step 6: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/PerspectiveProjection.cs src/FloatingLyrics.App/Overlay/AnimationSettings.cs src/FloatingLyrics.App/Overlay/OverlayManager.cs src/FloatingLyrics.App/Overlay/LyricLineVisual.cs
git commit -m "feat(overlay): project lyric lines onto a 3d plane"
```

---

### Task 3: 设置页开放 3D 参数

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/AnimationTab.xaml:99-132`
- Modify: `src/FloatingLyrics.App/Settings/AnimationTab.xaml.cs`

**Interfaces:**
- Consumes: Task 1 的 `AnimationConfig` 新字段；Task 2 的即时刷新链路（`ConfigService.Update` → `OverlayManager` rebuild）。
- Produces: 设置页控件 `Perspective3DCheck`、`PerspectiveYawSlider`、`PerspectivePitchSlider`、`PerspectiveRollSlider`、`PerspectiveStrengthSlider`、`PerspectiveDirectionCombo`。

- [ ] **Step 1: 替换 XAML 控件**

把“2.5D 立体与漂浮”标题改为“3D 透视与漂浮”，把原来的“立体纵深”滑杆和“纵深方向”下拉替换为：

```xml
<CheckBox x:Name="Perspective3DCheck" Content="3D 透视（每句随机角度）"
          Style="{DynamicResource DarkCheckBox}" Margin="0,0,0,10"
          Checked="OnControlChanged" Unchecked="OnControlChanged" />

<Grid Margin="0,0,0,6">
    <Grid.ColumnDefinitions>
        <ColumnDefinition Width="140" />
        <ColumnDefinition Width="*" />
        <ColumnDefinition Width="70" />
    </Grid.ColumnDefinitions>
    <TextBlock Text="偏航角上限" Style="{DynamicResource SettingLabel}" />
    <Slider x:Name="PerspectiveYawSlider" Grid.Column="1"
            Style="{DynamicResource DarkSlider}"
            Minimum="0" Maximum="35"
            TickFrequency="1" IsSnapToTickEnabled="True" VerticalAlignment="Center"
            ValueChanged="OnSliderChanged" />
    <TextBlock x:Name="PerspectiveYawValue" Grid.Column="2"
               VerticalAlignment="Center" HorizontalAlignment="Right"
               Foreground="{DynamicResource BrushMuted}" FontSize="12" />
</Grid>

<Grid Margin="0,0,0,6">
    <Grid.ColumnDefinitions>
        <ColumnDefinition Width="140" />
        <ColumnDefinition Width="*" />
        <ColumnDefinition Width="70" />
    </Grid.ColumnDefinitions>
    <TextBlock Text="俯仰角上限" Style="{DynamicResource SettingLabel}" />
    <Slider x:Name="PerspectivePitchSlider" Grid.Column="1"
            Style="{DynamicResource DarkSlider}"
            Minimum="0" Maximum="20"
            TickFrequency="1" IsSnapToTickEnabled="True" VerticalAlignment="Center"
            ValueChanged="OnSliderChanged" />
    <TextBlock x:Name="PerspectivePitchValue" Grid.Column="2"
               VerticalAlignment="Center" HorizontalAlignment="Right"
               Foreground="{DynamicResource BrushMuted}" FontSize="12" />
</Grid>

<Grid Margin="0,0,0,6">
    <Grid.ColumnDefinitions>
        <ColumnDefinition Width="140" />
        <ColumnDefinition Width="*" />
        <ColumnDefinition Width="70" />
    </Grid.ColumnDefinitions>
    <TextBlock Text="滚转角上限" Style="{DynamicResource SettingLabel}" />
    <Slider x:Name="PerspectiveRollSlider" Grid.Column="1"
            Style="{DynamicResource DarkSlider}"
            Minimum="0" Maximum="10"
            TickFrequency="0.5" VerticalAlignment="Center"
            ValueChanged="OnSliderChanged" />
    <TextBlock x:Name="PerspectiveRollValue" Grid.Column="2"
               VerticalAlignment="Center" HorizontalAlignment="Right"
               Foreground="{DynamicResource BrushMuted}" FontSize="12" />
</Grid>

<Grid Margin="0,0,0,6">
    <Grid.ColumnDefinitions>
        <ColumnDefinition Width="140" />
        <ColumnDefinition Width="*" />
        <ColumnDefinition Width="70" />
    </Grid.ColumnDefinitions>
    <TextBlock Text="透视强度" Style="{DynamicResource SettingLabel}" />
    <Slider x:Name="PerspectiveStrengthSlider" Grid.Column="1"
            Style="{DynamicResource DarkSlider}"
            Minimum="0" Maximum="100"
            TickFrequency="1" IsSnapToTickEnabled="True" VerticalAlignment="Center"
            ValueChanged="OnSliderChanged" />
    <TextBlock x:Name="PerspectiveStrengthValue" Grid.Column="2"
               VerticalAlignment="Center" HorizontalAlignment="Right"
               Foreground="{DynamicResource BrushMuted}" FontSize="12" />
</Grid>

<Grid Margin="0,0,0,6">
    <Grid.ColumnDefinitions>
        <ColumnDefinition Width="140" />
        <ColumnDefinition Width="*" />
        <ColumnDefinition Width="70" />
    </Grid.ColumnDefinitions>
    <TextBlock Text="透视方向" Style="{DynamicResource SettingLabel}" />
    <ComboBox x:Name="PerspectiveDirectionCombo" Grid.Column="1"
              Style="{DynamicResource DarkComboBox}"
              SelectionChanged="OnSelectionChanged" />
</Grid>
<TextBlock Text="每句在设定上限的 35%–100% 之间随机倾斜；默认值以可读性优先，关闭后完全平铺。"
           Style="{DynamicResource SettingHint}"
           Margin="0,0,0,14" />
```

- [ ] **Step 2: 更新代码隐藏**

在 `AnimationTab.xaml.cs`：

1. `DepthDirectionOptions` 改为 `PerspectiveDirectionOptions`，使用 `PerspectiveDirection`，标签仍为“随机 / 左远右近 / 右远左近”。
2. `LoadFromConfig`：
   ```csharp
   Perspective3DCheck.IsChecked = animation.Perspective3D;
   PerspectiveYawSlider.Value = animation.PerspectiveYawMax;
   PerspectivePitchSlider.Value = animation.PerspectivePitchMax;
   PerspectiveRollSlider.Value = animation.PerspectiveRollMax;
   PerspectiveStrengthSlider.Value = animation.PerspectiveStrength * 100.0;
   SelectByTag(PerspectiveDirectionCombo, animation.PerspectiveDirection);
   ```
   删除 `DepthSlider` / `DepthDirectionCombo` 的加载。
3. `ApplyFromControls`：
   ```csharp
   animation.Perspective3D = Perspective3DCheck.IsChecked == true;
   animation.PerspectiveYawMax = PerspectiveYawSlider.Value;
   animation.PerspectivePitchMax = PerspectivePitchSlider.Value;
   animation.PerspectiveRollMax = PerspectiveRollSlider.Value;
   animation.PerspectiveStrength = PerspectiveStrengthSlider.Value / 100.0;
   animation.PerspectiveDirection = SelectedDirection();
   ```
   删除旧的 `DepthStrength` / `DepthDirection` 写入。
4. `LoadOptions` 使用 `PerspectiveDirectionOptions` 填充 `PerspectiveDirectionCombo`。
5. `SelectedDirection()` 返回 `PerspectiveDirection`，默认 `PerspectiveDirection.Random`。
6. `UpdateValueLabels`：
   ```csharp
   PerspectiveYawValue.Text = $"{PerspectiveYawSlider.Value:0}°";
   PerspectivePitchValue.Text = $"{PerspectivePitchSlider.Value:0}°";
   PerspectiveRollValue.Text = $"{PerspectiveRollSlider.Value:0.#}°";
   PerspectiveStrengthValue.Text = $"{PerspectiveStrengthSlider.Value:0}%";
   ```
   删除 `DepthValue`。

- [ ] **Step 3: 编译**

Run: `& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Debug`
Expected: 0 错误。

- [ ] **Step 4: 实机检查**

启动 Debug 产物，打开设置 → 动效页：

- 拖动四个滑杆，预览即时变化。
- 把偏航/俯仰/滚转/强度拉到最大，确认歌词仍完整可见。
- 切换“左远右近 / 右远左近”，确认远侧与标签一致。
- 关闭“3D 透视”，确认完全平铺且其它动效不变。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Settings/AnimationTab.xaml src/FloatingLyrics.App/Settings/AnimationTab.xaml.cs
git commit -m "feat(settings): expose 3d perspective controls"
```

---

### Task 4: 移除旧纵深实现、更新文档并终验

**Files:**
- Modify: `src/FloatingLyrics.Core/Config/AppConfig.cs`
- Delete: `src/FloatingLyrics.Core/Lyrics/DepthLayout.cs`
- Delete: `tests/FloatingLyrics.Core.Tests/Lyrics/DepthLayoutTests.cs`
- Modify: `tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs`
- Modify: `README.md`

**Interfaces:**
- Consumes: Task 1–3 的完成状态。
- Produces: 无新增接口；删除 `DepthStrength`、`DepthDirection`、`DepthLayout`、`DepthPose`、`DepthUnit`。

- [ ] **Step 1: 删除旧配置与实现**

1. 从 `AnimationConfig` 删除 `DepthStrength`、`DepthDirection`。
2. 从 `Clone()` 与 `Normalize()` 删除对应行。
3. 删除 `enum DepthDirection`。
4. 删除 `src/FloatingLyrics.Core/Lyrics/DepthLayout.cs`。
5. 删除 `tests/FloatingLyrics.Core.Tests/Lyrics/DepthLayoutTests.cs`。

- [ ] **Step 2: 清理旧测试断言**

在 `AppConfigTests.cs`：

- `Defaults_IncludeDepthAndTaskbarFields` 删除 `DepthStrength` / `DepthDirection` 断言，重命名为 `Defaults_IncludeMotionAndTaskbarFields`。
- `Normalize_ClampsDepthAndMotionFields` 删除深度相关代码与断言，重命名为 `Normalize_ClampsMotionFields`。
- `Clone_CopiesTaskbarAndMotionFields` 删除深度字段。
- `LegacyJson_MissingMotionAndTaskbarFields_FallBackToDefaults` 删除深度断言，并追加：
  ```csharp
  Assert.True(config.Animation.Perspective3D);
  Assert.Equal(18, config.Animation.PerspectiveYawMax);
  ```

- [ ] **Step 3: 更新 README**

把简介中的“2.5D 倾斜、逐字纵深”改为“3D 透视”；把“2.5D 纵深”条目替换为：

```markdown
- **3D 透视**：每句随机产生轻微的三维倾斜与近大远小，可在设置中调整偏航/俯仰/滚转上限与透视强度。
```

并把使用步骤里的“调整字体、颜色、动效、纵深和布局”改为“调整字体、颜色、动效、3D 透视和布局”。

- [ ] **Step 4: 运行全部测试与 Release 构建**

Run: `& "C:\Users\11355\.dotnet\dotnet.exe" test tests\FloatingLyrics.Core.Tests\FloatingLyrics.Core.Tests.csproj -c Debug`
Expected: 全部通过。

Run: `& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Release`
Expected: 0 错误。

- [ ] **Step 5: 最终实机验证**

启动 Release 产物，检查：

- 默认配置下每句有轻微但可辨的梯形透视。
- 最大参数下不裁切；3D 关闭时完全平铺。
- 逐字弹出、漂浮、抖动、散开/尘埃退场正常。
- 重启应用后设置保持。

- [ ] **Step 6: 提交**

```bash
git add -A
git commit -m "refactor(overlay): remove legacy depth gradient"
```

---

## Self-Review

- **Spec coverage:** 配置字段与默认值（Task 1）、随机姿态与可调范围（Task 1/3）、整行投影与包围盒（Task 2）、设置控件（Task 3）、删除旧纵深与文档（Task 4）、视觉验收（Task 2/3/4）。
- **Type consistency:** `PerspectiveDirection`、`PerspectivePose`、`PerspectiveLayout.Resolve`、`PerspectiveDistanceFactor`、`PerspectiveProjection.CreateMatrix`、`ProjectBounds` 在各任务中名称与签名一致。
- **Review Focus coverage:** 最大角度裁切（Task 3 Step 4）、方向映射（Task 3 Step 4）、关闭平铺（Task 3 Step 4）、旧配置迁移（Task 1 Step 1 / Task 4 Step 2）、退场叠加（Task 4 Step 5）。
- **Proportion:** 计划只固定接口、配置值与验证方式；具体渲染细节由执行者按现有 `LyricLineVisual` 结构落地。
