# FloatingLyrics 1.5.0 实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 增加可选的逐字/整句随机字号、修正歌词播放同步，并让 3D 透视每句使用随机旋转中心。

**Architecture:** 配置层新增 `FontSizeVariationMode`；`LineStyle` 携带逐字随机种子，`LineLayoutBuilder` 按渲染单元烘焙不同字号并在逐字模式居中；`SmtcPlaybackWatcher` 用 `LastUpdatedTime` 投影位置，歌词引擎改用采样时刻锚定；`PerspectiveProjection` 接受随机 pivot，窗口尺寸继续由投影包围盒计算。

**Tech Stack:** .NET 10 / WPF / Win32 / xUnit

**Spec:** `docs/superpowers/specs/2026-12-01-floatinglyrics-1.5.0-design.md`

## Global Constraints

- 目标 `net10.0-windows10.0.19041.0`，x64，单个自包含 exe（关闭压缩）。
- 不新增依赖、不做音频采集/节拍分析。
- 动效、3D、退场、尘埃、翻译、描边光晕除本计划的字号与 pivot 变化外不得改变。
- 逐字作用于现有渲染单元：中文单字、英文单词；不拆英文字母。
- 字号随机范围 0–0.3；最终 DIP 字号量化到 0.05 步长；DIP 字号先夹取 8–200 再乘 3D 纹理倍率。
- 同步偏移保留现有符号：正数 = 歌词提前，负数 = 延后；新配置默认 0，已有配置不迁移。
- 随机 pivot 仅 3D 开启时生效，每句固定，归一化范围 0.2–0.8。
- 现有 275 项测试必须继续通过；新增测试覆盖纯逻辑。
- 中文文案、英文注释、Conventional Commits、每任务独立提交。

## Review Focus

- NetEase 常见 `duration=0`、`position=0` 时，同步修复不得把时钟拉回 0；`LastUpdatedTime` 缺失/过旧/超前时退回上报位置。
- 播放器暂停、恢复、拖动进度后，歌词与任务栏进度不得持续错位或回跳。
- 已有 +0.5s 偏移的用户：符号不得反转；新默认 0 只影响新配置。
- 逐字随机下长句仍按最大宽度缩放，不溢出；逐字模式与译文/长句 fit 组合不崩溃。
- 逐字字号在重建（样式刷新、窗口移动、fit 二次缩放）后保持同一随机模式。
- 随机 pivot 在最大偏航/俯仰/滚转下不裁切内容，且旋转中心在整句内固定。

---

### Task 1: 播放进度实时同步

**Files:**
- Create: `src/FloatingLyrics.Core/Playback/PlaybackPosition.cs`
- Modify: `src/FloatingLyrics.App/Playback/SmtcPlaybackWatcher.cs`
- Modify: `src/FloatingLyrics.App/Engine/LyricEngine.cs`
- Modify: `src/FloatingLyrics.Core/Playback/PlaybackClock.cs`
- Modify: `src/FloatingLyrics.Core/Config/AppConfig.cs:50`
- Modify: `src/FloatingLyrics.App/Settings/Pages/PlaybackPage.xaml:64-65`
- Test: `tests/FloatingLyrics.Core.Tests/Playback/PlaybackPositionTests.cs`、`PlaybackClockTests.cs`、`tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs:49`、`tests/FloatingLyrics.App.Tests/Settings/SettingsResetScopesTests.cs:34`

**Interfaces:**
- Produces：`PlaybackPosition.Project(TimeSpan reportedPosition, bool isPlaying, DateTimeOffset lastUpdatedTime, DateTimeOffset sampledAt) -> TimeSpan`
- Consumes：现有 `PlaybackClock.Update(PlaybackSnapshot, DateTimeOffset)`；`PlaybackSample.SampledAt`。

- [ ] **Step 1: 写失败测试**

`PlaybackPositionTests`：
```csharp
[Fact] Project_Playing_AddsTheAgeSinceLastUpdate()
    // reported=10s, lastUpdated=Start, sampledAt=Start+1s -> 11s
[Fact] Project_Paused_KeepsReported()
[Fact] Project_MissingUpdateTime_KeepsReported()
[Fact] Project_FutureUpdateTime_KeepsReported()
[Fact] Project_StaleUpdate_KeepsReported() // age 5s
```
`PlaybackClockTests` 新增：
```csharp
[Fact] Clock_CorrectsSmallForwardDriftAfterTightenedThreshold()
    // Update(10s, Start); Update(11.3s, Start+1s) -> GetPosition(Start+1s)=11.3s, Update=false
[Fact] Clock_IgnoresSmallBackwardDrift()
    // Update(10s, Start); Update(10.7s, Start+1s) -> GetPosition(Start+1s)=11s (no re-anchor)
[Fact] Clock_CorrectsBackwardDriftAboveTheBackwardThreshold()
    // Update(10s, Start); Update(10.3s, Start+1s) -> GetPosition(Start+1s)=10.3s, Update=false
```
更新 `AppConfigTests`：`Assert.Equal(0, c.Lyrics.SyncOffsetSeconds)`。
更新 `SettingsResetScopesTests:34`：重置后偏移为 `0`。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.Core.Tests --filter "PlaybackPositionTests|PlaybackClockTests|AppConfigTests"` 与 `dotnet test tests/FloatingLyrics.App.Tests --filter SettingsResetScopesTests`
Expected: FAIL（类型不存在 / 默认值仍为 0.5）。

- [ ] **Step 3: 实现投影与调用点**

`PlaybackPosition.Project`：非播放、`lastUpdatedTime == default`、`sampledAt <= lastUpdatedTime` 或年龄 >3s 时返回 `reportedPosition`；否则返回 `reportedPosition + (sampledAt - lastUpdatedTime)`。

`PlaybackClock` 改为非对称修正：前向偏差 >250ms 时重锚，后向偏差 >600ms 时重锚；`SeekThreshold` 保持 1.5s。

`SmtcPlaybackWatcher.CaptureAsync`：
- 读取 timeline/playback 后记录 `var sampledAt = DateTimeOffset.Now;`。
- 若 `timeline.Position == TimeSpan.Zero && timeline.EndTime == TimeSpan.Zero`，保持 `position = TimeSpan.Zero`，不投影，让 `PlaybackClock` 继续自由运行。
- 否则用 `lastUpdated = timeline.LastUpdatedTime.Kind == DateTimeKind.Utc ? new DateTimeOffset(timeline.LastUpdatedTime, TimeSpan.Zero) : new DateTimeOffset(timeline.LastUpdatedTime.ToUniversalTime(), TimeSpan.Zero)`；`LastUpdatedTime == default` 时不投影。
- `position = PlaybackPosition.Project(Clamp(timeline.Position), playing, lastUpdated, sampledAt)`；`PlaybackSample.Position = position`、`SampledAt = sampledAt`。

`LyricEngine` 两处 `_clock.Update(...)` 的第二个参数改为 `sample.SampledAt`（`PrepareSongChange` 与 `UpdatePlayback`）。任务栏已正确使用 `SampledAt`，不改。

`AppConfig.LyricConfig.SyncOffsetSeconds` 默认改为 `0`。`PlaybackPage.xaml` 提示改为“默认自动同步；偏移为正值时歌词提前，负值时延后。”

- [ ] **Step 4: 运行测试并手工验证**

Run: `dotnet test`；Expected: 全部通过。
手工：同一首歌中歌词与任务栏进度基本一致；暂停/恢复/拖动进度后不持续错位；把偏移调 0 后自动对齐。

- [ ] **Step 5: 提交**

```bash
git add -A
git commit -m "fix(playback): anchor lyrics at the SMTC sample time"
```

---

### Task 2: 字号随机模式与逐字随机种子

**Files:**
- Modify: `src/FloatingLyrics.Core/Config/AppConfig.cs`（枚举、字段、Clone、Normalize）
- Modify: `src/FloatingLyrics.App/Overlay/LineStyleFactory.cs`（`LineStyle` init 属性与模式分支）
- Create: `src/FloatingLyrics.App/Overlay/Rendering/GlyphSizeRandom.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs`、`tests/FloatingLyrics.App.Tests/Overlay/GlyphSizeRandomTests.cs`、`tests/FloatingLyrics.App.Tests/Overlay/LineStyleFactoryTests.cs`

**Interfaces:**
- Produces：
  - `enum FontSizeVariationMode { Off, WholeLine, PerCharacter }`
  - `AppearanceConfig.FontSizeVariationMode`（默认 `WholeLine`）
  - `LineStyle.GlyphSizeVariation`（double init）、`LineStyle.GlyphSizeSeed`（int init）
  - `GlyphSizeRandom.Factor(int seed, int index, double variation) -> double`
- Consumes：现有 `AppearanceConfig.FontSizeVariation`。

- [ ] **Step 1: 写失败测试**

`AppConfigTests`：
- 默认 `FontSizeVariationMode.WholeLine`。
- Clone 保留自定义 `PerCharacter`。
- 非法枚举值 `Normalize()` 后回退 `WholeLine`。

`GlyphSizeRandomTests`：
- `Factor(1234, 0, 0.3)` 在 `[0.7, 1.3]` 内；相同输入返回相同值；`variation=0` 返回 1。
- 相同 `(seed,index,variation)` 返回相同值。
- `Factor(..., 0)` 返回 1。
- 同一 seed 的不同 index 至少有两个不同值。

`LineStyleFactoryTests`：
- `WholeLine`：使用固定 `Random(1)` 和 `FontSizeVariation=0.2`，`GlyphSizeVariation == 0`，字号与基础字号不同。
- `PerCharacter`：字号等于基础字号（不再叠加整句随机），`GlyphSizeVariation == 0.2`。
- `Off`：字号等于基础字号，`GlyphSizeVariation == 0`。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.Core.Tests --filter AppConfigTests`、`dotnet test tests/FloatingLyrics.App.Tests --filter "GlyphSizeRandomTests|LineStyleFactoryTests"`
Expected: FAIL（类型/属性不存在）。

- [ ] **Step 3: 实现配置、种子与工厂**

`AppConfig.cs` 增加枚举与字段；`Clone` 复制；`Normalize` 用 `Enum.IsDefined` 回退 `WholeLine`。

`GlyphSizeRandom.Factor`：`variation <= 0` 返回 1；用 splitmix 哈希从 `(seed,index)` 得到 `u ∈ [-1,1]`，`factor = Clamp(1 + u*variation, 1-variation, 1+variation)`；不在这里量化，最终 DIP 字号由 `QuantizeFontSize` 量化。

`LineStyleFactory`：
- `PerCharacter`：不应用整句字号因子，`GlyphSizeVariation = Clamp(FontSizeVariation,0,0.3)`；`GlyphSizeSeed` 由 `Prepare` 设置，工厂保持 0。
- `WholeLine`：保留现有整句随机，`GlyphSizeVariation = 0`。
- `Off`：两者都不应用。

- [ ] **Step 4: 运行测试**

Run: `dotnet test tests/FloatingLyrics.Core.Tests --filter AppConfigTests`、`dotnet test tests/FloatingLyrics.App.Tests --filter "GlyphSizeRandomTests|LineStyleFactoryTests"`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add -A
git commit -m "feat(appearance): add whole-line and per-unit size variation modes"
```

---

### Task 3: 逐字排版与居中

**Files:**
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs:657-680`（`Prepare` 设置稳定 seed）
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineLayoutBuilder.cs:80-101,128-132,209-220`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/GlyphSizeRandom.cs`（新增最终字号量化）
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineLayoutTests.cs`、`tests/FloatingLyrics.App.Tests/Overlay/GlyphSizeRandomTests.cs`

**Interfaces:**
- Consumes：`LineStyle.GlyphSizeVariation`、`LineStyle.GlyphSizeSeed`、`GlyphSizeRandom.Factor`。
- Produces：`GlyphSizeRandom.QuantizeFontSize(double fontSize) -> double`（夹取 8–200 后量化到 0.05）；`LineLayoutPlan` 中每个字形的 bitmap 按自己的字号烘焙，逐字模式下 `GlyphPlacement.Top` 垂直居中；同一句重建后逐字大小模式稳定。

- [ ] **Step 1: 写失败测试**

`LineLayoutTests`（`[StaFact]`）：
- `PerUnitSizes_AreDeterministicAndVary`：用 `CreateStyle() with { GlyphSizeVariation = 0.3, GlyphSizeSeed = 1234 }` 构建 8 个字的行两次；两次的 `plan.Glyphs[i].Bitmap.PixelHeight` 序列相同，且至少两个不同高度。
- `PerUnitSizes_AreVerticallyCentered`：所有 `glyph.Top + glyph.Bitmap.Height / 2` 相等（容差 0.01）。
- `PerUnitSizes_KeepLongLineInsideContent`：长行 + `GlyphSizeVariation=0.3` 构建后 `AssertContentCornersInside(plan)`。
- `WholeLineMode_DoesNotVaryGlyphHeights`：`GlyphSizeVariation=0` 时所有 `Bitmap.PixelHeight` 相同。

`GlyphSizeRandomTests` 新增：
- `QuantizeFontSize_RoundsToFiveHundredths`：`28.123 -> 28.1`（或最近 0.05）、`7 -> 8`、`201 -> 200`。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter LineLayoutTests`
Expected: FAIL（高度未变化/未居中）。

- [ ] **Step 3: 实现逐字烘焙、稳定 seed 与居中**

`OverlayManager.Prepare` 在 `_styleFactory.Create(...)` 之后设置：
```csharp
style = style with { GlyphSizeSeed = HashCode.Combine(lineIndex, line.Start.Ticks) };
```
同一句的 `lineIndex/line.Start` 稳定，因此样式刷新与 fit 重建不会改变逐字大小模式。

`LineLayoutBuilder.Build` 的字形循环：
- `factor = variation > 0 ? GlyphSizeRandom.Factor(style.GlyphSizeSeed, i, variation) : 1`。
- `dipFont = GlyphSizeRandom.QuantizeFontSize(style.FontSize * factor)`；`glyphStyle` 使用 `dipFont * textureScale`。
- 保留现有 `spaceWidth/advance/bitmap` 计算与 `baseHeights[i] = bitmap.Height`。
- 循环后 `glyphHeight = max(padding*2, max(baseHeights))`；仅在 `variation > 0` 时填充 `top = planeMarginY + jitterY[i] + (glyphHeight - baseHeights[i]) / 2`，否则保持 `planeMarginY + jitterY[i]`（整句/关闭模式与 1.4.2 顶对齐一致）。
- 译文仍使用基础字号。

- [ ] **Step 4: 运行测试**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter LineLayoutTests`
Expected: PASS；`dotnet test` 全绿。

- [ ] **Step 5: 提交**

```bash
git add -A
git commit -m "feat(overlay): lay out each unit at its own random size"
```

---

### Task 4: 设置页大小随机方式

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Pages/AppearancePage.xaml:103-112`
- Modify: `src/FloatingLyrics.App/Settings/Pages/AppearancePage.xaml.cs:41-52,118-124,126-156,158-219`

**Interfaces:**
- Consumes：`FontSizeVariationMode`。
- Produces：设置页可在关闭/整句随机/逐字随机间切换；模式为关闭时随机范围滑杆禁用。

- [ ] **Step 1: 增加选项数据与控件**

`AppearancePage.xaml` 在“字号随机幅度”行上方增加：
```xml
<controls:SettingRow Label="大小随机方式"
                     Hint="整句：每句一个随机字号；逐字：每个字独立随机，按字重新排版。"
                     Margin="0,0,0,10">
    <controls:ComboBoxRow x:Name="FontSizeVariationModeRow"
                          AccessibleName="大小随机方式"
                          SelectionChanged="OnSelectionChanged" />
</controls:SettingRow>
```
把原标签“逐句字号随机幅度”改为“字号随机幅度”，`AccessibleName` 同步。

- [ ] **Step 2: 映射加载与保存**

`AppearancePage.xaml.cs`：
- `FontSizeVariationModeOptions`：`("关闭", Off)`、`("整句随机", WholeLine)`、`("逐字随机", PerCharacter)`。
- `LoadOptions` 设置 `FontSizeVariationModeRow.Items`。
- `LoadFromConfig`：`FontSizeVariationModeRow.SelectedValue = appearance.FontSizeVariationMode; VariationRow.IsEnabled = appearance.FontSizeVariationMode != Off;`
- `ApplyFromControls`：若 `SelectedValue is FontSizeVariationMode mode` 写入 `appearance.FontSizeVariationMode = mode`；写入后同步 `VariationRow.IsEnabled = mode != Off`。

- [ ] **Step 3: 构建与手工验证**

Run: `dotnet build FloatingLyrics.sln -c Release`、`dotnet test`
手工：三种模式切换；关闭时滑杆禁用；整句模式与旧观感一致；逐字模式字号明显不同；切换后长句不溢出。

- [ ] **Step 4: 提交**

```bash
git add -A
git commit -m "feat(settings): choose whole-line or per-unit size variation"
```

---

### Task 5: 3D 随机透视中心

**Files:**
- Modify: `src/FloatingLyrics.App/Overlay/PerspectiveProjection.cs:19-51`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineLayoutBuilder.cs:103-207`
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`（`InternalsVisibleTo`）
- Test: `tests/FloatingLyrics.App.Tests/Overlay/PerspectiveProjectionTests.cs`、`tests/FloatingLyrics.App.Tests/Overlay/LineLayoutTests.cs`

**Interfaces:**
- Produces：
  - `PerspectiveProjection.CreateMatrix(double width, double height, double perspectiveWidth, double depthWidth, double depthHeight, PerspectivePose pose, double pivotX, double pivotY) -> Matrix3D`
  - `PerspectiveProjection.ResolvePivot(int seed, double width, double height) -> (double X, double Y)`
- Consumes：`LineLayoutBuilder` 的 `style.GlyphSizeSeed`、`layoutWidth/layoutHeight`、`pose`。

- [ ] **Step 1: 写失败测试**

`PerspectiveProjectionTests`：
- `Matrix_KeepsThePivotFixed`：任意 pose 下，`matrix.Transform(new Point4D(pivotX,pivotY,0,1))` 的 xy 约等于 pivot。
- `OffCenterPivot_MovesAProjectedCorner`：同一 pose，中心 pivot 与偏中心 pivot 投影同一角点坐标不同。
- `ZeroPose_IsIdentity`：pose 全 0 时投影点不变。
- `ResolvePivot_IsStableAndInsideTheCentralBand`：同一 seed/尺寸返回同一 pivot；x/y 在 20%–80% 内；不同 seed 至少一个坐标不同。

`LineLayoutTests`（`[StaFact]`）：
- `RandomPivot_KeepsProjectedContentInside`：3D + 最大偏航/俯仰/滚转 + 多个固定 seed 构建；把每个实际字形位图的四角经 `PlaneToWindow` 投影，断言 `W>0` 且落在 `[0, ContentSize]` 内（不依赖 `AssertContentCornersInside`）。
- `RandomPivot_ReachesTheProjectionMatrix`：同一行、同一 pose/抖动（两次 `new Random(1234)`），仅 `GlyphSizeSeed` 不同，比较四个布局角的投影，至少一个不同。

- [ ] **Step 2: 运行并确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "PerspectiveProjectionTests|LineLayoutTests"`
Expected: FAIL（签名不存在/编译失败）。

- [ ] **Step 3: 实现随机 pivot 与边界**

`PerspectiveProjection.CreateMatrix` 用 `pivotX/pivotY` 替代 `width/2,height/2` 作为旋转平移中心；保持现有 rotation 顺序与 perspective 计算。

`LineLayoutBuilder`：
- 3D 时 `var (pivotX, pivotY) = PerspectiveProjection.ResolvePivot(style.GlyphSizeSeed, layoutWidth, layoutHeight)`；否则为中心。
- `ResolvePivot` 复用 `GlyphSizeRandom.Unit(seed, 0/1)` 的确定性哈希，返回 `layoutWidth * (0.2 + u*0.6), layoutHeight * (0.2 + u*0.6)`；同一 seed 稳定且不分配 `Random`。
- **不要**为随机 pivot 增加 `pivotMargin` 或扩大 `planeMargin`/`contentBounds`：`contentBounds` 已包含所有字形，其投影包围盒覆盖旋转后的内部点；额外余量只会放大 `ContentSize`、缩小宽行字号并稀释透视。
- `CreateMatrix` 传入随机 pivot；`ProjectBounds` 继续使用原 `contentBounds`。
- `FloatingLyrics.App.csproj` 增加：
```xml
<ItemGroup>
  <InternalsVisibleTo Include="FloatingLyrics.App.Tests" />
</ItemGroup>
```

- [ ] **Step 4: 运行测试与手工验证**

Run: `dotnet test`；Expected: 全部通过。
手工：3D 歌词每次倾斜中心不同、旋转后不裁切；关闭 3D 时行为不变。

- [ ] **Step 5: 提交**

```bash
git add -A
git commit -m "feat(overlay): rotate 3D lines around a random pivot"
```

---

### Task 6: 1.5.0 验收与发布

**Files:**
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`（`<Version>1.5.0</Version>`）
- Modify: `README.md`

- [ ] **Step 1: 全量验证**

Run: `dotnet build FloatingLyrics.sln -c Release`、`dotnet test FloatingLyrics.sln -c Release`、`pwsh -File tools/measure-memory.ps1 -Minutes 10`
Expected: 0 错误；全部测试通过；默认配置非全屏播放 10 分钟任务管理器「内存」≤100MB；CPU 不高于 1.4.2 同曲热态基线。

- [ ] **Step 2: 功能清单**

逐项打勾：三种字号模式、逐字清晰/居中/长句不溢出、整句模式回归、随机 pivot 不裁切、同曲歌词与进度误差 ≤250ms、暂停/恢复/拖动进度、任务栏进度一致、旧 +0.5s 偏移符号未反转、设置关闭后内存回落。

- [ ] **Step 3: 版本与 README**

版本 1.5.0；README 功能列表补“逐字/整句随机字号”“随机透视中心”，同步说明改为默认自动同步（旧配置可手动调偏移）。

- [ ] **Step 4: 发布提交与标签**

```bash
git add -A
git commit -m "chore(release): 1.5.0"
git tag v1.5.0
git push origin master --tags
```

- [ ] **Step 5: 发布产物**

`dotnet publish`（关闭压缩）；确认单个 exe；`gh release create v1.5.0 <exe> --title "FloatingLyrics 1.5.0" --notes-file <notes>`；核对更新检查识别 v1.5.0。
