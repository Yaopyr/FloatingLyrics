# 歌词纵深、抖动、亚克力与任务栏小组件修正 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 修复实机反馈：设置/菜单亚克力不可见、歌词不抖不晃、小组件偏大且不透明、缺少整句“左远右近”的立体纵深。

**Architecture:** 保持每句一窗与烘焙字形；把随机字级深度改为按线位置的透视梯度（缩放/透明度/字距/垂直偏移），漂浮与抖动持续运行；降低设置/菜单 tint 让 DWM 亚克力透出；任务栏小组件改为紧凑的透明层叠窗。

**Tech Stack:** C#/.NET 10、WPF、Win32 P/Invoke、xUnit。

**Spec:** `docs/superpowers/specs/2026-11-29-lyrics-widget-polish-design.md`

## Global Constraints

- .NET 10 WPF；不引入新包；WinForms 仅用于 `NotifyIcon`。
- UI 文案中文；代码/注释/提交信息英文；Conventional Commits。
- 不改变播放控制、歌词来源、匿名策略；不做真 3D / `Viewport3D`。
- 纵深只动缩放/透明度/位置/字距，文字保持烘焙位图锐利。
- 漂浮/抖动只在用户隐藏、全屏隐藏、窗口不可见时停；播放暂停不再冻结。
- 小组件完全透明、无底色/描边/亚克力，约 120×32 DIP，不覆盖通知区域、不抢焦点。
- 设置/菜单深色 tint 约 35%；若 DWM 仍不可见，设置窗口改走已有 accent blur 分支。
- 每任务构建通过、测试通过并提交；不 push/合并，除非用户明确同意。
- `dotnet` 不在 PATH：使用 `& "C:\Users\11355\.dotnet\dotnet.exe"`。

## Review Focus

1. **纵深梯度越界/重叠**：最大强度、不同字数、翻译副行、窗口膨胀后仍完整可见，字距不被负值/重叠破坏。Owner: Task 1、Task 2。
2. **方向设置即时生效**：切换“左远右近/右远左近/随机”后已显示歌词重建且方向正确；旧配置回退默认。Owner: Task 2。
3. **抖动/漂浮仍不可见**：暂停播放、预览、不同字号下持续运动；隐藏/全屏时停止。Owner: Task 2、Task 4。
4. **亚克力依然像纯黑**：设置/菜单 tint 降低后能看到桌面模糊；失败时仍可读。Owner: Task 3、Task 4。
5. **透明小组件交互**：层叠透明窗仍可点击、不抢焦点、不覆盖托盘、DPI 下尺寸/位置正确。Owner: Task 3、Task 4。

---

### Task 1: 配置与纵深梯度数学

**Files:**
- Modify: `src/FloatingLyrics.Core/Config/AppConfig.cs`
- Modify: `src/FloatingLyrics.Core/Lyrics/DepthLayout.cs`
- Modify: `tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs`
- Modify: `tests/FloatingLyrics.Core.Tests/Lyrics/DepthLayoutTests.cs`

**Interfaces:**
- Produces: `enum DepthDirection { Random, LeftFarRightNear, RightFarLeftNear }` in `FloatingLyrics.Core.Config`.
- Produces `AnimationConfig.DepthDirection`（默认 `Random`）；`DepthStrength` 默认 `0.8`；`FloatAmplitude` 默认 `6`、范围 `[0,16]`；`ShakeAmplitude` 默认 `3`、范围 `[0,8]`；`FloatSpeed` 不变。
- Produces:
```csharp
public readonly record struct DepthPose(
    double YawDegrees, double PitchDegrees, double WidthInflation, double HeightInflation);
public readonly record struct DepthUnit(double Scale, double Opacity, double VerticalOffset);

public static class DepthLayout
{
    public static int ResolveDirection(DepthDirection mode, double randomUnit);
    public static DepthPose LinePose(double strength, int direction, double yawJitter, double pitchRandom);
    public static DepthUnit UnitDepth(double strength, double position, int direction);
    public static IReadOnlyList<double> ScaledWidths(
        IReadOnlyList<double> baseWidths, double strength, int direction);
}
```
- `ResolveDirection`: `LeftFarRightNear → +1`、`RightFarLeftNear → -1`、`Random → randomUnit >= 0 ? +1 : -1`。
- `LinePose`: strength/random 夹紧；`yaw = direction * 10 * strength + yawJitter * 2 * strength`；`pitch = pitchRandom * 3 * strength`；inflation `1 + 0.18*strength` / `1 + 0.12*strength`。`PerspectiveDistance` 字段删除。
- `UnitDepth`: `depth = direction * (2 * clamp(position,0,1) - 1)`；`scale = 1 + 0.15*strength*depth`；`opacity = 1 - 0.25*strength*Math.Max(0, -depth)`；`verticalOffset = -2*strength*depth`。
- `ScaledWidths`: 每个宽度按“基础累计中心位置”代入 `UnitDepth(position).Scale` 后乘回原宽；空列表返回空；不改变总数。

- [ ] **Step 1: 写失败测试**

在 `AppConfigTests.cs` 增加默认/夹紧/Clone/旧配置测试：`DepthStrength=0.8`、`FloatAmplitude=6`、`ShakeAmplitude=3`、`DepthDirection=Random`；`FloatAmplitude=20→16`、`ShakeAmplitude=9→8`、非法枚举→`Random`。

在 `DepthLayoutTests.cs` 替换为方向梯度测试：
```csharp
[Fact]
public void UnitDepth_LeftFarRightNear_ProducesGradient()
{
    var far = DepthLayout.UnitDepth(1, 0, +1);
    Assert.Equal(0.85, far.Scale, 6);
    Assert.Equal(0.75, far.Opacity, 6);
    Assert.Equal(2, far.VerticalOffset, 6);

    var center = DepthLayout.UnitDepth(1, 0.5, +1);
    Assert.Equal(1, center.Scale, 6);
    Assert.Equal(1, center.Opacity, 6);
    Assert.Equal(0, center.VerticalOffset, 6);

    var near = DepthLayout.UnitDepth(1, 1, +1);
    Assert.Equal(1.15, near.Scale, 6);
    Assert.Equal(1, near.Opacity, 6);
    Assert.Equal(-2, near.VerticalOffset, 6);
}

[Fact]
public void ResolveDirection_UsesModeAndRandom()
{
    Assert.Equal(1, DepthLayout.ResolveDirection(DepthDirection.LeftFarRightNear, -1));
    Assert.Equal(-1, DepthLayout.ResolveDirection(DepthDirection.RightFarLeftNear, 1));
    Assert.Equal(1, DepthLayout.ResolveDirection(DepthDirection.Random, 0.2));
    Assert.Equal(-1, DepthLayout.ResolveDirection(DepthDirection.Random, -0.2));
}

[Fact]
public void ScaledWidths_ShrinksFarSideAndExpandsNearSide()
{
    var widths = DepthLayout.ScaledWidths(new[] { 100d, 100d, 100d }, 1, +1);
    Assert.Equal(90, widths[0], 6);
    Assert.Equal(100, widths[1], 6);
    Assert.Equal(110, widths[2], 6);
}
```
另加 `LinePose`：strength 0 → 0/0/1/1；strength 1 direction +1 yawJitter 0 pitch 0 → 10/0/1.18/1.12；strength 1 direction -1 → -10。

- [ ] **Step 2: 运行确认失败**

```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj -c Debug --filter "FullyQualifiedName~DepthLayoutTests|FullyQualifiedName~AppConfigTests"
```
Expected: 编译失败/断言失败。

- [ ] **Step 3: 实现配置与 `DepthLayout`**

按 Interfaces 实现；`Normalize`/`Clone`/旧 JSON 默认同步；不保留 `PerspectiveDistance`。

- [ ] **Step 4: 运行测试通过**

同 Step 2，然后全量 Core 测试。Expected: PASS。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.Core/Config/AppConfig.cs src/FloatingLyrics.Core/Lyrics/DepthLayout.cs tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs tests/FloatingLyrics.Core.Tests/Lyrics/DepthLayoutTests.cs
git commit -m "feat(core): add directional 2.5d depth gradient"
```

---

### Task 2: 歌词梯度布局、持续漂浮/抖动与方向设置

**Files:**
- Modify: `src/FloatingLyrics.App/Overlay/AnimationSettings.cs`
- Modify: `src/FloatingLyrics.App/Overlay/LyricLineVisual.cs`
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs`
- Modify: `src/FloatingLyrics.App/Engine/LyricEngine.cs`
- Modify: `src/FloatingLyrics.App/Settings/AnimationTab.xaml`
- Modify: `src/FloatingLyrics.App/Settings/AnimationTab.xaml.cs`

**Interfaces:**
- Consumes: `DepthLayout.ResolveDirection/LinePose/UnitDepth/ScaledWidths`（Task 1）、`AnimationConfig` 新字段。
- Produces: `AnimationSettings(..., DepthDirection Direction)` 追加字段。
- Produces: `LyricLineVisual` 使用两遍布局：先按基础字宽算中心位置与 `DepthUnit`，再用 `ScaledWidths` 累计排布；每个字形宽度/高度按 scale 缩放，顶部按 `VerticalOffset` 调整；翻译行按缩放后的总宽居中。
- Produces: `OverlayManager.MotionAllowed => !_disposed && _userVisible && !_fullscreenHidden`；删除 `SetPlaybackActive` 及 `LyricEngine` 中的调用。
- Produces: `AnimationTab` 新控件 `DepthDirectionCombo`（随机/左远右近/右远左近），读写 `config.Animation.DepthDirection`；`DepthSlider`/`FloatAmplitudeSlider`/`ShakeAmplitudeSlider` 的范围/默认值同步设计（0–100 / 0–16 / 0–8）。
- 抖动 Storyboard 周期 `90–180ms`，幅度 `ShakeAmplitude`（0–8），随机关键帧与相位；漂浮幅度 0–16，默认 6；`SetMotionEnabled` 的 pause/resume 语义不变。

- [ ] **Step 1: 扩展 `AnimationSettings` 与 OverlayManager**

构造 `AnimationSettings` 增加 `config.Animation.DepthDirection`；删除 `_playbackActive`、`SetPlaybackActive` 与引擎调用；`MotionAllowed` 去掉播放条件。

- [ ] **Step 2: 重写 `LyricLineVisual` 布局与姿态**

按 Interfaces 实现两遍布局；方向由 `DepthLayout.ResolveDirection(config.Direction, random)` 解析一次并用于整句；`ApplyPose` 使用 `LinePose(strength, direction, randomYawJitter, randomPitch)`；`BuildMotion` 使用 90–180ms 抖动与 0–16/0–8 夹紧；运动留白按新上限计算。

- [ ] **Step 3: 设置页方向下拉**

在动效页深度滑杆下加 `DepthDirectionCombo`，选项标签“随机 / 左远右近 / 右远左近”，`LoadFromConfig`/`ApplyFromControls` 读写枚举；更新深度/漂浮/抖动滑杆的 Maximum 与数值标签。

- [ ] **Step 4: 构建与手测**

```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Debug
```
Expected: 0 错误。运行预览/正式应用（桌面可用时）确认：暂停播放时仍漂浮/抖动；切换方向后整句明显一侧远；无裁切。无法目视则标记 BLOCKED。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.App/Overlay src/FloatingLyrics.App/Engine/LyricEngine.cs src/FloatingLyrics.App/Settings/AnimationTab.xaml src/FloatingLyrics.App/Settings/AnimationTab.xaml.cs
git commit -m "feat(overlay): directional depth, stronger motion, and direction setting"
```

---

### Task 3: 亚克力 tint 与透明紧凑小组件

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Theme.xaml`
- Modify: `src/FloatingLyrics.App/UI/AcrylicMenuWindow.xaml.cs`
- Modify: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml`
- Modify: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml.cs`
- Modify: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetController.cs`

**Interfaces:**
- `BrushSurfaceAcrylic` 从 `#D9` 改为 `#59`；`BrushSurfaceFallback` 保持近不透明。
- 菜单成功 tint `#80 → #59`；失败 `#E6` 不变。
- 小组件：删除 `AcrylicBackdrop.Apply` 与 tint/底板/描边；`AllowsTransparency=true`、`Background=Transparent`；窗口约 `120×32` DIP，封面 `26×26`，按钮 `22×22`，进度 2px；控制器常量与定位同步；保留透明层叠窗的 `WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE`、Topmost、`WM_MOUSEACTIVATE` 处理。
- 悬停：封面 8% 白覆盖；按钮浅色高亮。无基础底色。

- [ ] **Step 1: 调整设置/菜单 tint**

修改 `Theme.xaml` 与 `AcrylicMenuWindow` 的成功 tint；保留回退色。

- [ ] **Step 2: 透明紧凑小组件**

修改 XAML 与窗口代码：去掉背景/描边/圆角底板与 `AcrylicBackdrop.Apply`；缩小封面/按钮/间距；更新控制器尺寸常量与进度线位置；保留右键菜单、按钮、封面点击与无焦点行为。

- [ ] **Step 3: 构建与手测**

```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Debug
```
Expected: 0 错误。桌面可用时确认：设置/菜单可见模糊；小组件透明且可点击；不覆盖托盘；DPI 下位置正确。无法目视则 BLOCKED。

- [ ] **Step 4: 提交**

```powershell
git add src/FloatingLyrics.App/Settings/Theme.xaml src/FloatingLyrics.App/UI/AcrylicMenuWindow.xaml.cs src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml.cs src/FloatingLyrics.App/Taskbar/TaskbarWidgetController.cs
git commit -m "feat(ui): lighten acrylic tints and make the taskbar widget transparent"
```

---

### Task 4: 发布与实机验收

**Files:**
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`（`Version` → `1.1.1`）
- Create: `artifacts/publish/FloatingLyrics.exe`（不提交）

- [ ] **Step 1: 版本、构建、测试**

`Version` 改为 `1.1.1`；运行 Release 构建与 Core 测试。

- [ ] **Step 2: 单文件发布**

使用既有发布命令输出到 `artifacts/publish`；确认 FileVersion 1.1.1.0。

- [ ] **Step 3: 逐项验收**

按设计文档第 7 节：亚克力可见、持续漂浮/抖动、方向梯度、透明小组件、DPI/TranslucentTB/自动隐藏。能自动验证的用截图/窗口探针；其余标记 BLOCKED，不冒充 PASS。

- [ ] **Step 4: 提交版本号**

```powershell
git add src/FloatingLyrics.App/FloatingLyrics.App.csproj
git commit -m "chore(release): bump version to 1.1.1"
```

---

## Self-Review

- **Spec coverage:** 纵方向/梯度（Task 1、2）、持续运动（2）、亚克力 tint（3）、透明紧凑小组件（3）、发布验收（4）。设计中的方向可配置、冻结条件、默认值均在任务中固定。
- **Step scan:** 每个任务有精确文件、接口、测试/验证与提交；Core 任务测试先行，UI 任务以构建+手测为准。
- **Type consistency:** `DepthDirection`、`DepthLayout` 新签名、`AnimationSettings.Direction`、`DepthDirectionCombo` 在后续任务中名称一致。
- **Review Focus:** 五个风险点均有归属任务与验证（1/2、2、2/4、3/4、3/4）。
- **Proportion:** 计划只固定决策与验证，不转录实现细节。
