# 2026-12-05 歌词音乐律动（逐字能量 + 整句节拍）设计

## 背景与意图

用户已有「整句随机 / 逐字随机」字号改动（`FontSizeVariationMode` + `FontSizeVariation`）。本次希望歌词进一步跟随音乐：

1. 每个字出现的那一刻，按当时的音乐能量决定这个字的大小；
2. 整句歌词的大小随节奏起伏；
3. 用户明确要「更明显、更有舞台感的律动」。

当前应用只通过 SMTC 读取曲名、播放位置和播放状态，**没有任何音频数据**；音频能量必须新增采集能力。渲染器已经支持逐帧的逐字缩放（`GlyphFrame.Scale`）和整行缩放（`LineSample.LineScale`），所以字号律动不需要每帧重建布局或重新烘焙字形。

## 目标

- 开启功能且能采集到声音时：
  - 逐字大小由出字瞬间的音乐能量决定（轻的字偏小、重的字偏大），出字后固定；
  - 整句随低频重拍做「快起慢落」的缩放脉冲，形成舞台感；
  - 与现有随机字号、逐字弹出、3D 透视、换行、退场效果共存。
- 采集不到声音时（播放器独占模式、受保护音频、采集失败）自动退回歌词节奏代理，功能不失效。
- 默认关闭；开启后默认强度克制，用户可在设置中调到明显。
- 采集只在「功能开启 + 歌词可见 + 正在播放」时运行，不落盘、不上传。
- 失败静默降级并记日志，不影响歌词主链路。

## 非目标

- 不做频谱可视化、BPM 显示、节拍网格或 DJ 类分析。
- 不改变播放时钟、歌词调度、匹配与缓存逻辑。
- 不逐帧重新布局或重新烘焙字形位图。
- 不支持麦克风输入；只采集系统正在播放的声音。
- 不让单个字持续跟拍缩放抖动；逐字只在出字瞬间定大小。
- 不新增设置页、不新增独立的音频设备选择器。

## 反向目标（anti-goals）

- 不能因整行放大导致窗口缓冲或 3D 纹理裁切、整行跳位。
- 不能引入可感知的音频线程 GC、UI 卡顿或歌词同步漂移。
- 不能在功能关闭、歌词隐藏、暂停或退出后仍保留采集线程与 COM 对象。
- 不能让默认值破坏可读性；剧烈效果只能由用户主动调高。

## 约束

- 保持零运行时 NuGet 依赖：WASAPI 回环采集用手写 COM 互操作，沿用项目既有的 P/Invoke/COM 风格。
- 目标框架 `net10.0-windows10.0.19041.0`，x64，WPF + WinForms 混合，启用 unsafe。
- 配置为 camelCase JSON、枚举字符串、缺失字段走属性初始值；`Normalize()` 负责范围修复。
- 音频回调/采集线程不得触碰 WPF Dispatcher；UI 线程只读取不可变快照。
- 采集内容不写日志；日志只记录状态与 HRESULT。
- 现有测试风格为 xUnit 纯逻辑单测；WPF 控件相关用 STA 测试。

## 已选方案（用户确认）

**方案 A：WASAPI 系统声音回环采集 + 低频能量/瞬态分析，歌词节奏代理兜底。**

- 采集默认渲染设备的共享模式回环流，得到实时 PCM。
- 分析出两个 0–1 的连续量：
  - `Level`：短期响度（自适应归一化，安静的歌也能看出起伏）；
  - `Punch`：低频能量的瞬态（重拍/鼓点），快起慢落。
- 渲染层把 `Level/Punch` 映射为逐字能量因子和整句缩放脉冲。
- 采集不可用时，用逐字歌词的出现时间产生脉冲（YRC 有逐字时间；LRC 为均匀分布，脉冲会偏粗）。

用户确认的行为细节：

- 整句：能量「快起慢落」，每一下鼓点整行放大再回落，这是舞台感的主体。
- 逐字：出字瞬间按能量决定该字大小，出现后固定。
- 控制：动画页新增「音乐律动」开关（默认关）+ 律动强度滑杆（默认 10%，上限 30%）。

## 备选与取舍

| 方案 | 取舍 | 结论 |
| --- | --- | --- |
| NAudio（`WasapiLoopbackCapture`） | 实现最快、边界处理成熟；但会引入项目首个运行时 NuGet 依赖，且单文件发布需多打包几个程序集 | 不选；若手写 COM 后续维护成本过高，可整体替换，接口保持不变 |
| 仅歌词时间代理 | 零依赖零开销；没有真实音量强弱，LRC 只能整句脉冲，舞台感机械 | 不单独使用；保留为 A 的兜底 |
| 系统音量滑块（`IAudioEndpointVolume`） | 实现简单；只反映音量设置，不随音乐起伏 | 排除 |
| 逐字持续跟拍缩放 | 视觉更活跃；与「出字时定大小」不符，持续缩放会降低可读性并放大 2D 位图模糊 | 排除，只做整句连续脉冲 |

## 详细设计

### 1. 配置模型（`FloatingLyrics.Core.Config.AnimationConfig`）

新增两个字段：

```csharp
public bool MusicReactiveEnabled { get; set; }          // 默认 false
public double MusicReactiveIntensity { get; set; } = 0.1; // 默认 10%
```

- `Normalize()`：`MusicReactiveIntensity = Math.Clamp(value, 0, 0.3)`。
- `Clone()`：复制两个字段。
- `SettingsResetScopes.ResetAnimation()` 已整体替换 `AnimationConfig`，无需额外改动；补测试断言。
- 旧配置缺少字段时走属性初始值（关闭 / 10%）；`ConfigStore` 的 JsonOptions 无需改动。
- 强度是唯一效果参数：它同时决定整句最大放大比例和逐字能量因子幅度，避免过多滑杆。

### 2. 音频采集适配器（`FloatingLyrics.App/Audio/WasapiLoopbackCapture.cs`）

- 手写 COM 互操作：`IMMDeviceEnumerator`、`IMMDevice`、`IAudioClient`、`IAudioCaptureClient`、`WAVEFORMATEX`。
- 通过 `CoCreateInstance`/`Marshal.GetTypeFromCLSID` 创建默认渲染设备（`eRender` + `eConsole`），
  `Activate(IID_IAudioClient)` 后：
  - `GetMixFormat`；只接受 32 位 IEEE float（共享模式混音格式的常态），否则视为不可用；
  - `Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_LOOPBACK, ...)`；
  - `GetService(IID_IAudioCaptureClient)`。
- 独立后台线程轮询（约 10 ms）：
  - `GetNextPacketSize` → `GetBuffer` → 把 `float*` 交给分析器（unsafe span，零拷贝、零分配）→ `ReleaseBuffer`；
  - `AUDCLNT_BUFFERFLAGS_SILENT` 的数据包按静音处理；
  - 线程 `IsBackground = true`，用事件/令牌停止，`Dispose` 时有限时 Join（≤ 500 ms）。
- 失败处理：
  - `HRESULT` 记录到日志（`Warn`，同一种错误最多每 30 秒一条）；
  - 设备失效（`AUDCLNT_E_DEVICE_INVALIDATED`）或初始化失败时，服务层在仍处于活动状态时每 5 秒重试一次；
  - 停止时释放全部 COM 对象。

### 3. 能量分析（`FloatingLyrics.Core/Audio/MusicEnergyAnalyzer.cs`）

纯逻辑、无平台依赖，输入为交错浮点样本，输出每个数据包的分析结果：

- 下混为单声道；一阶低通（约 150 Hz）得到低频分量。
- 每个数据包（约 20 ms）计算：
  - `fullRms`、`bassRms`；
  - `Level`：`reference` 为 `fullRms` 的慢 EMA（约 4 s，下限 0.002），`levelTarget = clamp(fullRms / reference, 0, 1)`；
  - `Punch`：`bassSlow` 为 `bassRms` 的慢 EMA（约 0.35 s），
    `punchTarget = clamp(max(0, bassRms - bassSlow) / max(bassSlow, 0.002) * 2.5, 0, 1)`；
  - 两者再各自做攻击/释放平滑。
- 输出再做轻量包络平滑：`Level` 攻击约 30 ms / 释放约 250 ms，`Punch` 释放约 120 ms。
- 静音判定：`fullRms` 低于约 -60 dB 时输出 0，并记录「静音」状态。

设计理由：自适应参考让安静的歌也有同样的相对起伏；低频瞬态比全频段更接近鼓点；不做 FFT/BPM 跟踪，避免复杂度和误判。

### 4. 能量服务与线程边界（`FloatingLyrics.App/Audio/MusicEnergyService.cs`）

- 实现 `IMusicEnergySource`（供渲染层读取），暴露不可变快照：`Level`、`Punch`、`IsAudioAvailable`。
- 线程安全：采集线程用 `Volatile.Write` 写两个 double 与可用标志；UI 线程读取，允许相邻字段短暂不同步（已平滑，不影响观感）。
- 生命周期（只由 `OverlayManager` 驱动）：

  ```
  采集活动 = 功能开启
          && 用户可见的歌词（真实句或预览句）存在
          && 播放状态为「正在播放」
  ```

  - `OverlayManager.SetPlaybackActive(bool)` 由歌词引擎在采样、暂停切换、无播放时调用；
  - 歌词显示/隐藏、预览开始/停止、配置刷新、退出时同步更新。

- **启停去抖（设计决定）**：换句时调度器会在同一 tick 内先 `LineHidden` 再 `LineShown`，跳转还会 `Reset` + `LineShown`。
  因此采集「满足条件立即启动」，但停止延迟约 2 秒去抖——换句/跳转不会销毁重建线程。停止请求只发信号，
  采集线程自行退出，**UI 线程不做 Join**；只有服务 `Dispose`（退出应用）时做 ≤500 ms 的有限等待。
  这样既避免换句时反复初始化，也不会因停止阻塞界面。
- 可用性判定：采集中连续 3 秒没有非静音数据 ⇒ `IsAudioAvailable = false`（退回歌词节奏）；任何非静音数据立即恢复 `true`。
  这样独占模式、受保护音频、设备被占用等情况都会自然退化。
- 日志：启动/停止（含采样率、声道数）、失败、回退/恢复各一条，不记录采样内容。

### 5. 渲染集成（`LineAnimationTimeline` / `OverlayManager`）

新增测试缝：

```csharp
public interface IMusicEnergySource
{
    MusicEnergySnapshot Read(); // Level, Punch, IsAudioAvailable
}

public readonly record struct MusicReactiveOptions(
    bool Enabled,
    double Intensity,
    bool SyntheticPreview,   // 预览句在无音频时使用合成节拍
    double MaxLineScale);    // 由版面余量计算
```

`LineAnimationTimeline` 构造参数增加可选的 `IMusicEnergySource?` 与 `MusicReactiveOptions`（默认关闭），现有测试无需改动。

**逐字（出字瞬间定大小）**

- 在 `Pop(unitIndex, animate: true, now)` 内读取当前能量：
  `energy = clamp(0.6 * Level + 0.4 * Punch, 0, 1)`；
  `factor = 1 + Intensity * (2 * energy - 1)`，即安静时偏小、重拍时偏大。
- 结果存入该字的 `GlyphState`，之后不再变化；`animate: false` 的静态出字（重建、跳转、预览恢复）不应用能量因子。
- 每帧采样时把该因子乘进 `GlyphFrame.Scale`，与弹出/退场缩放叠加；不需要重建布局或位图。
- 无音频可用时因子固定为 1（兜底只做整句脉冲）。

**整句（连续节拍脉冲）**

- 每帧读取能量，目标脉冲：
  - 有音频：`pulse = clamp(0.35 * Level + 0.65 * Punch, 0, 1)`；
  - 无音频：使用兜底脉冲（见下）。
- 平滑：攻击约 40 ms、释放约 180 ms，产生「快起慢落」的鼓点感。
- `musicScale = 1 + Intensity * pulse`，再与退场 `Shrink` 的缩放相乘后写入 `LineSample.LineScale`。
- **裁切保护**：`MaxLineScale` 在 `OverlayManager.Prepare` 中按窗口透明边距计算：
  `1 + 2 * 120 * 0.8 / max(ContentSize.Width, ContentSize.Height)`，上限 1.3。
  宽句自动少放大，保证 2D 缓冲和 3D 投影都不裁切。该上限随预编译的版面传入时间线。

**兜底脉冲**

- 真实歌词句：`Pop` 时把兜底脉冲置为 1，按约 180 ms 释放衰减；多个字依次出现时形成歌词节奏脉冲。
- 预览句（`SyntheticPreview = true`）：无音频时按约 500 ms 周期自动产生脉冲，方便在设置页直接看到舞台效果。
- 任何音频可用时刻立即忽略兜底脉冲。

**时钟活动**

- 功能开启且句中有字时，`HasActiveFrame` 保持 true，保证连续脉冲每帧刷新；这是用户主动开启的持续动画，CPU 代价与现有默认漂浮动画同级。
- 关闭功能时完全保持现状。
- **与系统「显示动画」设置的关系（设计决定）**：音乐律动是用户在设置中显式开启的功能，也是歌词内容本身的表现，
  因此不受 `SystemParameters.ClientAreaAnimation` 影响（现有 `motionAllowed` 仍只控制漂浮/抖动等环境动画）。
  否则系统关闭动画时用户会看到「开关打开了却没效果」。

### 6. 播放状态与生命周期接线

- `LyricEngine` 在以下位置调用 `_overlay.SetPlaybackActive(...)`：
  - `HandleSample` 收到采样后：`sample.IsPlaying && !_paused`；
  - `HandleNoPlayback`：`false`；
  - `TogglePause`：按新的暂停状态与当前采样计算。
- `OverlayManager` 在 `Handle`（显示/隐藏/清空）、`ShowPreview`、`StopPreview`、`RefreshStyle`、`SetUserVisible`、`SetPlaybackActive`、`Dispose` 中调用内部的
  `UpdateMusicReactiveState()`，统一决定采集启停。
- 预览句在主程序与设置窗口都走同一路径；设置页点击「实时预览」即可验证效果。

### 7. 设置界面（`AnimationPage`）

在「节奏」卡片之后新增一张「音乐律动」卡片：

- `ToggleSwitch`「音乐律动」
  - 提示：歌词会跟随系统正在播放的声音起伏；仅在歌词显示且音乐播放时采集系统声音，不保存内容。
- `SliderRow`「律动强度」，0–30%，默认 10%，步进 1%，单位 `%`；
  - 绑定开关的启用状态；
  - 提示：数值越大，鼓点与逐字大小的起伏越明显；独占模式或受保护音频下会自动改用歌词节奏。
- 代码后置沿现有 `LoadFromConfig` / `ApplyFromControls` 全量写回模式，不新增保存通道。
- 现有「字号随机幅度」保持不变；两种效果可叠加，极值下观感更夸张，由用户自行调节。

### 8. 与现有功能的交互

- **整句随机字号**：音乐脉冲在该句的基准字号上缩放，两者独立。
- **逐字随机字号**：位图按随机字号烘焙，能量因子再乘在显示缩放上；最大强度时两者叠加会明显重叠，属于用户主动选择。
- **逐字弹出**：能量因子与弹出 `Scale` 相乘，不改变弹出曲线。
- **3D 透视**：整行缩放在平面空间内完成，随后投影；裁切由 `MaxLineScale` 保护。
- **长句换行**：整行缩放作用于整个平面，行间相对布局不变。
- **退场**：`Shrink` 的缩放与音乐缩放相乘；其他退场效果不受影响。
- **翻译副行**：随整行一起缩放（它是同一平面的一部分）。

### 9. 测试计划

Core（纯逻辑）：

- `MusicEnergyAnalyzerTests`：静音输出 0；稳态音 `Level` 上升后稳定且 `Punch` 归零；瞬态爆发 `Punch` 明显大于 0 并衰减；安静信号经自适应参考后仍能得到可用 `Level`；异常/空数据不崩溃。
- `MusicReactiveMappingTests`：逐字因子在 `Intensity` 下的上下界与中点；整句目标脉冲的加权与钳制。

App：

- `LineAnimationTimelineTests` 增加假 `IMusicEnergySource`：
  - 逐字因子在 `Pop` 时捕获并跨帧保持；
  - 静态出字不应用能量因子；
  - 整句缩放随能量变化、受 `MaxLineScale` 钳制、平滑后不跳变；
  - 关闭时所有缩放为 1；
  - 音频不可用时使用兜底脉冲；恢复音频后立即切换；
  - 预览句在无音频时产生周期脉冲。
- `AppConfigTests` / `ConfigStoreTests`：默认值、范围钳制、Clone、旧 JSON 缺字段。
- `SettingsResetScopesTests`：动画页重置覆盖新字段。
- 采集器不写自动化测试（强依赖真实音频设备）；COM 适配层保持薄，失败路径靠手动验证与日志。

手动验证：

- 播放重低音明显的歌曲：整句随鼓点弹动、逐字大小有强弱差异；
- 设置页「实时预览」：有音乐时跟随真实音乐，无音乐时看到合成节拍脉冲；
- 播放器切到独占模式或受保护音频：3 秒内退回歌词节奏，日志有回退记录；
- 暂停、隐藏歌词、关闭功能：采集线程停止，CPU 回落；
- 切换默认音频设备：采集能恢复或安全退回；
- 3D 透视 + 长句换行 + 最大强度：无窗口/纹理裁切，无整行跳位。

## 风险与缓解

| 风险 | 缓解 |
| --- | --- |
| WASAPI COM 边界复杂（设备切换、格式、线程） | 采集器只做最小职责；失败重试 + 3 秒静音回退；错误限流日志；接口可整体替换为 NAudio |
| 整行放大裁切 | `MaxLineScale` 按窗口留白计算并钳制 |
| 2D 位图放大发虚 | 3D 模式已有 2x 纹理；2D 限制最大 30%，默认 10%；逐字放大仅 ±强度 |
| CPU/内存 | 仅开启+可见+播放时采集；10 ms 轮询；unsafe 零拷贝；无逐帧布局重建 |
| 隐私顾虑 | 默认关闭；设置页提示；不落盘不上传；不采集麦克风 |
| 独占模式/DRM 无声 | 自动退回歌词节奏，状态日志可见 |
| 与随机字号叠加过度 | 默认值克制；强度上限 30%；用户可单独关闭任一效果 |

## 验证命令

```powershell
dotnet build -c Release
dotnet test
```

## 留给实现者的决定

- COM 接口声明的具体顺序、`WAVEFORMATEXTENSIBLE` 处理方式、重试合并策略。
- 分析器的具体滤波系数、包络时间常数（在本文范围内）、数据包大小与静音阈值。
- 新文件的最终命名与是否将能量快照放进 Core。
- 测试替身与时间源的注入方式。
- 日志文案与是否需要一次性调试探针。
