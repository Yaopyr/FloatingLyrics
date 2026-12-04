# 2026-12-05 歌词故障特效设计

## 背景

- 歌词由软件合成器逐帧绘制：`LineCompositor` 把 `LineSample` 与 `LineLayoutPlan`
  合成到分层窗口的预乘 BGRA32 缓冲，不经过 WPF 文本/Effect。
- 动画是纯时间函数：`LineAnimationTimeline` 每帧产出逐字的
  `GlyphFrame`（缩放、旋转、位移、透明度），由种子保证确定性。
- 现有「可开关的多种特效」先例是退场特效：6 种，设置页多选，每次换句随机取一种，
  配置持久化在 JSON（`AnimationConfig.ExitEffects`）。
- 用户希望为歌词增加几种故障（glitch）特效，并且每种都能在设置里单独开关。

## 方案选择（已与用户确认）

用户确认三种形态都做，全部放进设置供用户独立开关：

- **退场故障**：换句时以故障方式退场（3 种样式，多选后每句随机一种）。
  复用现有退场机制，零新表面、零新窗口。
- **显示期故障抽动**：正常显示期间偶尔抽一下（短促的错位 + 色差闪烁），
  可调强度与间隔；抽动之外保持清晰。
- **常驻故障质感**：显示期间始终带一点故障质感（极轻的色差、扫描线、
  稀疏噪点），可独立开关。默认关闭，强度由滑块控制；
  代价是启用时每帧多一到两次全缓冲扫描，仅在用户主动开启时产生。

前两种是主体验，第三种是可选的氛围增强；三者互不依赖，可任意组合。

## 目标

- 新增 3 种退场故障，各自可开关，与现有退场特效共用「多选 + 每句随机一种」机制：
  - 故障色差（RGB 分离）：红/蓝通道水平错位，边缘出现彩色毛边。
  - 故障切片（横向撕裂）：整行被切成若干横条，横条随机水平错位。
  - 故障雪花（噪点消散）：随机像素被抹掉，歌词像信号丢失一样消失。
- 新增「显示期故障抽动」：可开关，可调强度与间隔；每次持续约 0.12–0.2 秒，
  短暂故障后立刻恢复清晰。
- 新增「常驻故障质感」：可开关，常驻极轻的色差 + 扫描线 + 稀疏噪点，
  强度跟随同一个强度滑块，默认关闭。
- 设置页可配置并持久化；旧配置文件加载后行为与当前完全一致。
- 故障关闭或未触发时，不执行任何后处理，不产生额外逐帧分配。

## 非目标

- 不做全屏覆盖层、外部 shader 或独立特效窗口：所有故障都在单行歌词缓冲内完成。
- 不改变入场动画、漂浮/抖动、3D 透视、尘埃退场的现有视觉与行为。
- 不改变歌词排版、字号、换行、翻译行逻辑。
- 不新增独立窗口、表面或线程。

## 反面目标

- 故障导致歌词长时间不可读。
- 故障关闭时出现任何像素差异、帧率变化或内存增长。
- 引入逐帧大数组分配，或破坏预乘 alpha 不变量导致叠色错误。

## 约束

- 缓冲是预乘 BGRA32：任何后处理必须保持「颜色分量 ≤ alpha」。
- 分层窗口按像素透明度命中，后处理不能产生全不透明的大块区域。
- 时间线必须确定性（种子驱动），单测可复现。
- 现有测试全绿；新增单测覆盖配置、时间线参数与合成器后处理。

## 设计

### 1. 配置（FloatingLyrics.Core）

`AppConfig.cs`：

- `enum ExitEffect` 追加 `GlitchRgbSplit, GlitchSlice, GlitchStatic`
  （追加在 `Dust` 之后，保持已有枚举值序号不变，JSON 兼容）。
- `AnimationConfig` 新增：

  | 属性 | 类型 | 默认值 | 含义 |
  | --- | --- | --- | --- |
  | `GlitchBurst` | bool | `false` | 显示期偶发故障开关 |
  | `GlitchPersistent` | bool | `false` | 常驻故障质感开关 |
  | `GlitchIntensity` | double | `0.5` | 故障强度 0–1（抽动与常驻质感共用） |
  | `GlitchIntervalSeconds` | double | `7` | 抽动间隔基准，3–15 秒 |

- 默认 `ExitEffects` 列表保持不变（不加故障退场），默认视觉与现在一致。
- `Clone()` 复制四个新字段；`Normalize()` 夹取
  `GlitchIntensity ∈ [0,1]`、`GlitchIntervalSeconds ∈ [3,15]`。
  现有 `Enum.IsDefined` 过滤会自动接受新枚举值。
- 设置分组重置若按整组替换 `AnimationConfig`，新字段自动包含；用现有重置测试确认。

### 2. AnimationSettings（App）

`Overlay/AnimationSettings.cs` 的 record 追加
`bool GlitchBurst, bool GlitchPersistent, double GlitchIntensity,
double GlitchIntervalSeconds`；`OverlayManager.CreateAnimationSettings` 同步映射。

### 3. 时间线输出：GlitchFrame

在 `Overlay/Rendering/LineSample.cs` 中新增（与 `GlyphFrame` 并列）：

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

- `LineSample` 增加 `public GlitchFrame Glitch { get; set; } = GlitchFrame.None;`。
- 单位统一为 DIP（不乘 `TextureScale`）：这是对合成结果的屏幕空间后处理，
  `LineCompositor` 用 `dpiScale` 换算设备像素，与 3D 纹理倍率无关。
- `LineShiftDip` 是整行横向跳变，不走 `sample.LineOffsetX`
  （后者是受 `TextureScale` 影响的平面单位，且会参与 3D 投影）；
  它由合成器在屏幕空间平移整行像素。
- **透明度所有权**：退场故障的淡出只写 `sample.Opacity`，沿用现有退场淡出
  经 `Present` 应用；`GlitchFrame.Opacity` 只用于显示期抽动的轻微亮度抖动，
  由合成器内部乘入。二者互斥，任何时刻只有一个生效，避免双重淡出。

### 4. LineAnimationTimeline

- 构造时：`_glitchEnabled = motionAllowed && (settings.GlitchBurst || settings.GlitchPersistent)`；
  仅当抽动开启时安排首个抽动，延迟 = `interval × random(0.5…1.0)` 秒。
- 构造时初始化 `_motionEnabled = motionAllowed`（当任一故障开关开启时），
  使没有漂浮/抖动的歌词也能自行开始抽动；`OverlayManager.ApplyMotion`
  随后的 `SetMotionEnabled(...)` 仍可覆盖为暂停/恢复。
- `SetMotionEnabled`：改为无条件记录启用状态（去掉 `!_motionControllable` 的提前返回），
  作为漂浮与故障共用的「动画时钟开关」；隐藏、全屏暂停、退场冻结时一并停止故障。
  `FrameVersion++` 仍只在有可动内容时执行。
- `Sample`：
  - 退出进行中（`_exit != null`）→ 只由退出逻辑产出 `Glitch`，
    抑制抽动与常驻质感（保证退场序列可预测、可测试）。
  - 否则先按需叠加常驻质感，再叠加抽动（两者可同时开启，参数相加后夹取上限）；
    两者都未触发 → `GlitchFrame.None`。
  - `_glitchClock` 只在 `_glitchEnabled && _motionEnabled` 时推进，
    单步上限沿用 `MaxMotionStepSeconds`（60ms）。
- 常驻故障质感（`GlitchPersistent`，强度 `i`）：
  - `RgbSplitDip = 1.2 × i`（高对比描边文字可见轻微红/蓝毛边）
  - `ScanlineAmount = 0.18 × i`（合成器把每第 3 个设备像素行整体压暗）
  - `StaticAmount = 0.02 × i`（极稀疏噪点）
  - `SliceShiftDip = 0`、`LineShiftDip = 0`、`Opacity = 1`
  - `Seed` 每约 120ms 变化一次，噪点缓慢闪烁而非逐帧乱跳。
- 显示期抽动（`GlitchBurst`）：
  - 每次触发后，下次触发时间 = 本次结束 + `interval × random(0.6…1.4)`。
  - 持续时长 0.12–0.2 秒；包络 `env = sin(π · p)`（p 为本次进度）。
  - 在常驻质感之上叠加（强度 `i`）：
    - `RgbSplitDip += 6 × i × env`
    - `SliceShiftDip += 10 × i × env`
    - `StaticAmount += 0.3 × i × env`
    - `LineShiftDip += ±(2…5) × i × env`（每 60ms 随机换向，形成短促错位）
    - `Opacity = 1 − 0.2 × i × env`（轻微亮度抖动）
    - `Seed` 每约 60ms 变化一次（burstSeed + 步号），让噪声/切片呈数字卡顿感。
  - 叠加后的坐标类参数以 `2 倍对应强度系数` 为上限；`StaticAmount` 夹取到 0–0.9。
- 退场故障（`BeginExit` 新增 3 个 case，均冻结漂浮，
  `lineDurationMs = endMs = max(100, FadeOutMs)`，`translationFadeMs` 同步）：
  - `GlitchRgbSplit`：`RgbSplitDip` 在前 40% 内以 QuadraticOut 升到 10，之后保持；
    `LineShiftDip` 每隔约 70ms 随机换向 ±(2…6 DIP)（种子驱动）；
    行透明度在后 60% 线性降到 0。
  - `GlitchSlice`：`SliceShiftDip = 16 × p` 线性增长；行透明度在 35% 前保持 1，
    之后线性降到 0；`Seed` 每 60ms 变化。
  - `GlitchStatic`：`StaticAmount = 0.85 × min(1, p / 0.7)`；
    行透明度全程线性 1→0；每 60ms 换种子。
  - 结束时 `ExitCompleted` 语义不变，仍由 `endMs` 判定。
- `ComputeActiveFrame`：`_glitchEnabled && _motionEnabled` 时返回 true，
  保持 16ms 帧循环以调度抽动（与默认漂浮动画同等代价；关闭时不额外唤醒）。
- 故障参数写入 `_sample.Glitch`；`Sample` 本身仍不修改 `FrameVersion`。

### 5. LineCompositor 后处理

在 `Render` 末尾、`ApplyLayerOpacity` 之前执行；仅当 `sample.Glitch.Active`：

1. `ApplyLineShift`：`shift = round(LineShiftDip × dpiScale)`，整行像素水平平移，
   越界补透明（复用行 scratch）。
2. `ApplySlice`：从 `Seed` 推导横条：条高 8–28 设备像素，
   每条水平偏移 ±`round(SliceShiftDip × dpiScale)`；逐行用 scratch 搬移，
   越界补透明。行 scratch 在构造时按 `width × 4` 分配一次，之后复用。
3. `ApplyRgbSplit`：`shift = round(RgbSplitDip × dpiScale)`；
   红通道取 `x − shift`，蓝通道取 `x + shift`，绿通道留在原位；
   `A = max(原 A, 红来源 A, 蓝来源 A)`，保证错位毛边可见且预乘不变量成立。
4. `ApplyStatic`：`hash(x, y, seed) < StaticAmount` 的像素四字节清零。
5. `ApplyScanlines`：`y % 3 == 0` 的设备像素行整体乘以
   `1 − (ScanlineAmount × 0.6)`（四字节一起乘，保持预乘不变量）。

- 顺序固定为 整行平移 → 切片 → 色差 → 静态噪点 → 扫描线。
- 最终层不透明度再乘 `Glitch.Opacity`，与现有 `ApplyLayerOpacity` 合并。
- `Glitch.Active == false` 时五个 pass 全部跳过，输出与改动前逐字节一致。
- 不新增逐帧分配；除构造时的一次行 scratch 外不保留额外缓冲。
- 常驻质感开启时每个可见帧都会执行色差/噪点/扫描线 pass，
  这是用户显式开启的可选开销；关闭时零成本。

### 6. 设置页（AnimationPage）

- 「退场效果」卡片追加三个开关（沿用现有 `ToggleSwitch` + 文字模式）：
  故障色差、故障切片、故障雪花；加入 `ExitOptionSwitches()`，
  `LoadExitEffects` 自动回显；保持「至少保留一个退场效果」规则。
- 新增 `Expander Header="故障特效"`（放在「漂浮与抖动」之后）：
  - 开关「显示期故障抽动」，默认关；
  - 开关「常驻故障质感」，默认关，提示「持续轻微色差/扫描线，可能影响可读性」；
  - 滑块「故障强度」0–100%，默认 50，影响抽动与常驻质感；
    两个故障开关都关闭时禁用；
  - 滑块「故障间隔」3–15 秒，默认 7，仅抽动开关开启时可用；
  - 说明文字：抽动只在瞬间出现，不遮挡整句阅读；关闭时完全不生效。
- 禁用状态由代码同步（加载与开关变化时更新 IsEnabled），
  单个滑块不再能通过单元素绑定表达「任一开关开启」。
- `ApplyFromControls` 写入四个新配置项；`LoadFromConfig` 回显。

### 7. 兼容与行为

- 旧配置无新字段 → 默认不抽动、无常驻质感、无故障退场，行为与当前版本一致。
- `FadeOutMs = 0` 时故障退场与现有退场一致：直接关闭表面，不播放。
- 系统关闭动画（`ClientAreaAnimation = false`）或歌词隐藏/暂停时，
  故障抽动随 `SetMotionEnabled(false)` 停止，恢复后按原节奏继续。
- 尘埃退场逻辑不变；故障退场不新增表面，不走尘埃快照路径。

## 测试

- Core `AppConfigTests`：新字段默认值、`Clone` 复制、`Normalize` 夹取、
  新枚举值可持久化、旧配置升级后 `ExitEffects` 不变。
- App `LineAnimationTimelineTests`：
  - 三种故障退出的参数随进度变化且结束时归零；
  - 抽动按间隔触发、包络起止接近 0、关闭开关时恒为 `None`；
  - 常驻质感在开启时每帧都有色差/扫描线/噪点参数，关闭时恒为 `None`；
  - 常驻质感与抽动同时开启时参数叠加；
  - `SetMotionEnabled(false)` 暂停抽动，恢复后继续；
  - 同种子两次运行参数一致。
- App `LineCompositorTests`：
  - `GlitchFrame.None` 输出与基线逐字节一致；
  - 整行平移：所有不透明像素水平移动预期距离；
  - 色差：通道偏移生效、`color ≤ alpha` 不变量成立；
  - 切片：不同横条出现水平位移；
  - 静态：被抹像素全零；
  - 扫描线：每第 3 行被压暗且不发生透明像素变不透明；
  - `Glitch.Opacity` 正确叠加。
- 全量 `dotnet build -c Release` 与 `dotnet test`。

## 验证

- 设置页逐个开关三种退场故障，观察换句时的故障表现；
- 开启抽动，分别用低/高强度和 3s/15s 间隔观察；关闭后确认画面无任何变化；
- 单独开启常驻质感，确认低强度下仍可顺畅读词，高强度下是预期内的故障感；
- 常驻质感与抽动同时开启，确认叠加自然、无渐变爆闪；
- 播放在后台/全屏隐藏再恢复，确认抽动不会突然爆发；
- 故障全部关闭时对比改动前后的帧耗时（应无可测差异）。

## 留给构建者的决定

- 噪点 hash 与横条分带的具体算法；
- 抽动包络用 sin 还是三角波；
- 各常量微调（偏移量、时长、条高、跳变步长）；
- 像素级测试的采样点构造方式。

## 考虑过但否决

- 用「三遍通道着色绘制」实现 RGB 分离：预乘 alpha 下无法表达每通道独立透明度，
  错位毛边会被 alpha 裁掉，看不到色差。
- 显示期抽动与退场故障共用开关：两类场景被耦合，用户无法单独控制。
- 常驻质感默认开启：持续后处理会损害可读性并增加空闲帧开销，
  因此做成默认关闭、强度可调的可选项，而不是默认体验。
