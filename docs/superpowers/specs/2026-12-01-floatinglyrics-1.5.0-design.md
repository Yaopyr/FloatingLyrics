# FloatingLyrics 1.5.0 — 歌词字号随机、3D 随机透视中心与播放同步 设计文档

- 日期：2026-12-01
- 状态：待用户确认
- 基础：1.4.2
- 目标版本：1.5.0

## 1. 意图与目标

1. **字号随机可配置**：用户可以在设置里选择关闭随机、整句随机或逐字随机；逐字模式让每个字在设定范围内拥有独立字号。
2. **播放进度实时同步**：修正歌词引擎最多约 500ms 的采样滞后，让歌词与正在播放的进度一致；新配置默认不再需要 0.5s 手动偏移。
3. **3D 偏航随机中心**：每句歌词使用一个随机旋转中心，而不是固定绕内容中心旋转，让透视倾斜更自然、每次不同。

## 2. 非目标与反目标

**非目标**

- 不做随音乐节奏/音量变化（按用户要求先搁置）；不新增音频采集、节拍检测或音量分析。
- 不做逐帧随机字号抖动；每句的字号模式在整句生命周期内固定。
- 不拆英文字母：逐字作用于现有渲染单元（中文单字、英文单词，沿用现有 splitter）；不改动 `Lyrics.SplitMode` 的现有行为。
- 不改现有 0.5s 偏移配置的迁移；已有配置保留原值，新配置默认 0。
- 不新增“随机透视中心”开关；3D 开启时直接生效。

**反目标**

- 逐字随机不能靠拉伸位图实现，避免放大后模糊。
- 不能为了同步而让歌词位置每帧回跳或抖动。
- 不能让随机字号/透视把长句推出窗口或明显增加缓存抖动。

## 3. 方案取舍

### 3.1 逐字字号

- **A. 按字烘焙不同字号（采用）**：`LineLayoutBuilder` 为每个字单独计算字号、测量 advance、烘焙位图；字形清晰，排版随字号变化。成本是布局循环和 glyph cache 条目增加。
- B. 共用一张位图，在合成时用 `GlyphFrame.Scale` 拉伸：实现小，但放大模糊，且 advance 不变会重叠/空隙，与“每个字大小不同”不符。

采用 A；缓存键的随机字号量化到 0.05 步长，限制唯一字号数量。

### 3.2 播放同步

- **A. 只修正采样时刻（最小）**：歌词引擎改用 `sample.SampledAt` 锚定，消除最多 500ms 的处理延迟。
- **B. A + SMTC 时间线投影 + 非对称漂移修正（采用）**：再使用 `TimelineProperties.LastUpdatedTime` 把播放器上报的位置补到采样时刻，并把漂移修正从 800ms 改为非对称：向前 250ms、向后 600ms。前向快速追上慢时钟，后向留出 500ms 轮询/取整噪声的容差，避免每 500ms 回拨造成锯齿。
- C. 音频/节拍对齐：已按用户要求搁置。

采用 B。

### 3.3 3D 随机透视中心

- A. 只对偏航使用随机中心，俯仰/滚转仍绕内容中心：最贴合字面，但矩阵需要两套 pivot，复杂。
- **B. 整个 3D 姿态使用每句一个随机 pivot（采用）**：复用现有单一 pivot 的矩阵结构，偏航的视觉效果最明显；实现和行为更简单。
- C. 每帧随机 pivot：会抖动，否决。

采用 B，pivot 在整句内固定。

## 4. 详细设计

### 4.1 配置

`FloatingLyrics.Core.Config`：

```csharp
public enum FontSizeVariationMode
{
    Off,
    WholeLine,
    PerCharacter,
}
```

- `AppearanceConfig.FontSizeVariationMode`，默认 `WholeLine`，保持 1.4.2 行为。
- `FontSizeVariation` 仍是 0–0.3 的随机范围，两种模式共用。
- `Clone()` 复制新字段；`Normalize()` 对未知枚举值回退 `WholeLine`。
- `LyricConfig.SyncOffsetSeconds` 默认从 `0.5` 改为 `0`；旧 JSON 中已有的 0.5 保留，不迁移。
- 不新增透视中心配置项。

### 4.2 逐字字号

`LineStyle` 增加两个 init 属性（不改变现有构造函数）：

```csharp
public double GlyphSizeVariation { get; init; }
public int GlyphSizeSeed { get; init; }
```

`LineStyleFactory.Create`：

- `Off`：不应用任何随机，`GlyphSizeVariation = 0`。
- `WholeLine`：保持现有整句随机逻辑，`GlyphSizeVariation = 0`。
- `PerCharacter`：不再应用整句随机；`GlyphSizeVariation = FontSizeVariation`。`GlyphSizeSeed` 不在这里随机，而由 `Prepare` 用 `HashCode.Combine(lineIndex, line.Start.Ticks)` 设置，保证同一句在样式刷新、fit 重建后保持同一逐字大小模式。

`LineLayoutBuilder.Build`：

- 对第 `i` 个渲染单元（中文单字、英文单词），用 `GlyphSizeSeed` 与 `i` 生成确定性随机 `u ∈ [-1,1]`（简单 splitmix 哈希，不分配 `Random`）；`factor = 1 + u * GlyphSizeVariation`。
- 先夹 DIP 字号：`dipFont = Clamp(style.FontSize * factor, 8, 200)`；再把最终 DIP 字号量化到 0.05 步长（glyph cache 键以最终字号为准）。烘焙字号 = `dipFont * textureScale`。夹取发生在乘纹理倍率之前，与 `LineStyleFactory` 的整句模式一致，避免 3D 下把 160 号字压到 100。
- 行高取所有字形 bitmap 高度的最大值；仅在逐字随机模式（variation > 0）下，每个字形在行高内**垂直居中**（`top = planeMarginY + jitterY[i] + (maxHeight - height[i]) / 2`）；整句/关闭模式保持原来的顶对齐，避免改变 1.4.2 的垂直位置。
- 译文仍使用基础字号，不参与逐字随机。
- 随机字号模式在整句生命周期内固定；`Prepare` 的二次缩放只改 `style.FontSize`，保留 `GlyphSizeSeed`，因此重建后逐字大小模式不变。
- 长句适配继续使用 `LineFit`；`ContentSize` 由逐字排版结果决定。

缓存：字号量化到 0.05 步长后，0.3 范围最多约 13 个字号档；glyph cache 仍按 8MB 预算淘汰。

### 4.3 设置界面

`AppearancePage` 增加一行 `ComboBoxRow`：

- 标签：“大小随机方式”
- 选项：关闭 / 整句随机 / 逐字随机
- 提示：“整句：每句一个随机字号；逐字：每个字独立随机，按字重新排版。”
- 现有“随机范围”滑杆保留；模式为“关闭”时禁用滑杆。
- 读取/写入映射到 `FontSizeVariationMode`；未知值回退整句。

### 4.4 播放进度同步

**根因**：`LyricEngine` 调用 `PlaybackClock.Update(snapshot, DateTimeOffset.Now)`，把采样到的位置锚在“处理时刻”，而不是 `sample.SampledAt`。SMTC 每 500ms 采样一次，因此歌词最多慢 500ms；任务栏进度已经使用 `sample.SampledAt`，所以进度准、歌词慢。

修复：

1. `LyricEngine` 两处 `_clock.Update(...)` 的第二个参数改为 `sample.SampledAt`（初始化换歌时用新歌采样时刻）。
2. 新增纯函数 `PlaybackPosition.Project(reported, isPlaying, lastUpdated, sampledAt)`：
   - 非播放、`lastUpdated` 为默认值、或采样时刻早于更新时间时，返回 `reported`；
   - 时间差在 `(0, 3s]` 内时返回 `reported + (sampledAt - lastUpdated)`；
   - 超过 3s 视为陈旧数据，返回 `reported`。
3. `SmtcPlaybackWatcher.CaptureAsync` 在读取 timeline 后，用 `PlaybackPosition.Project(timeline.Position, playing, timeline.LastUpdatedTime, sampledAt)` 修正位置，并让 `PlaybackSample.Position` 使用该值、`SampledAt` 使用同一个采样时刻。
4. `PlaybackClock` 改为非对称修正：前向偏差 >250ms 时重锚，后向偏差 >600ms 时重锚；`SeekThreshold` 保持 1.5s。这样不会对 500ms 采样/取整噪声每拍回拨，同时仍能追赶慢时钟。
5. 新配置 `SyncOffsetSeconds` 默认 0；设置页保留现有符号语义（**正数 = 歌词提前、负数 = 延后**），提示改为“默认自动同步；如仍提前/滞后，正数提前、负数延后”。已有配置里的 0.5 会保留，因此修复后这 0.5 会让歌词提前约 0.5s；想完全自动可把偏移调到 0。

这样歌词与任务栏进度共用同一套“采样时刻 + 时间线投影”的时钟；暂停、恢复、拖动进度继续走现有 seek 判定。

### 4.5 3D 随机透视中心

`LineLayoutBuilder.Build` 在 3D 开启时，用与逐字字号相同的稳定 `GlyphSizeSeed` 生成每句固定的归一化 pivot：

- `pivotX = 0.2 + random.NextDouble() * 0.6`（layout 宽度的 20%–80%）
- `pivotY = 0.2 + random.NextDouble() * 0.6`（layout 高度的 20%–80%）
- 上述归一化比例在 `Build` 内乘以 `layoutWidth/layoutHeight`，得到**纹理空间 layout 坐标**，再传给 `CreateMatrix`；`CreateMatrix` 的 `width/height` 与 pivot 使用同一坐标系（内容原点在 layout 左上角，`planeMargin` 已在调用前平移掉）。
- pivot 由 `PerspectiveProjection.ResolvePivot(seed, width, height)` 从 `style.GlyphSizeSeed` 派生；同一句重建后 pivot 不变，不逐帧变化。

`PerspectiveProjection.CreateMatrix` 增加 `pivotX/pivotY`（内容 DIP）：

- 当前矩阵绕内容中心 `(width/2, height/2)` 旋转；改为绕 `(pivotX, pivotY)` 执行 pitch/yaw/roll。
- 3D 关闭或 yaw/pitch/roll 全为 0 时，pivot 不影响结果。

边界：

- 随机 pivot 让投影后的内容相对中心偏移，但**不需要额外扩大 plane/content 边距**：`contentBounds` 矩形已经包含所有字形，投影其四角得到的包围盒覆盖旋转后的全部内部点；窗口尺寸继续由该投影包围盒计算。额外加 pivot margin 只会放大 `ContentSize`、经 `FitScale` 缩小宽行字号并稀释透视。
- 新增测试：随机 pivot 下所有投影角点仍在 `ContentSize` 内；中心 pivot 与旧行为一致；相同 seed 产生相同 pivot。

### 4.6 版本

- `FloatingLyrics.App.csproj` 升到 `1.5.0`。
- README 功能列表补充“逐字/整句随机字号”和“随机透视中心”；同步说明改为默认自动同步。

## 5. 验收

1. 设置页可以在关闭/整句/逐字之间切换；整句模式与 1.4.2 观感一致；逐字模式每个字大小不同、清晰、不重叠、不超出窗口。
2. 长句在逐字模式下仍按最大宽度缩放，不溢出。
3. 同一首歌中歌词与任务栏进度基本一致（目标误差 ≤250ms）；暂停/恢复/拖动进度后不出现持续错位。
4. 3D 歌词每次的倾斜中心不同，旋转后不裁切；关闭 3D 时行为不变。
5. 现有 275 项测试继续通过；新增测试覆盖配置枚举、逐字排版、随机 pivot、同步投影与时钟阈值。
6. 默认配置 10 分钟内存 ≤100MB；CPU 不高于 1.4.2 同曲热态基线。

## 6. 风险

| 风险 | 对策 |
|---|---|
| 逐字字号增加 glyph cache 条目 | 字号量化到 0.05 步长；保留 8MB 预算与淘汰 |
| 逐字随机让长句排版不稳定 | 使用固定 seed；`Prepare` 缩放保留 seed；测试逐字模式下的 fit |
| 随机 pivot 把内容推出窗口 | 投影包围盒 + 实际字形角点测试；不额外加 pivot margin |
| 漂移修正导致回跳 | 前向 250ms / 后向 600ms 非对称修正；逐曲手工验证 |
| 旧 0.5s 偏移用户仍觉得不同步 | 保留手动偏移；设置页说明正数提前；想自动可调到 0 |
| 任务栏进度与歌词时钟不一致 | 两者共用 `SampledAt` 锚定；watcher 统一投影 |

## 7. 实施顺序

1. 播放同步修复（`PlaybackPosition`、watcher、LyricEngine、PlaybackClock 阈值、默认偏移）。
2. 配置枚举与 `LineStyle`/`LineStyleFactory` 逐字字号数据。
3. `LineLayoutBuilder` 逐字排版、最终字号量化与逐字居中。
4. 设置页模式选择与滑杆禁用。
5. `PerspectiveProjection` 随机 pivot 与边界处理。
6. 测试、10 分钟验收、1.5.0 发布。
