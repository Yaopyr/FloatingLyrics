# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 项目概览

FloatingLyrics 是一个仅支持 Windows 的桌面歌词层：通过 Windows SMTC 识别网易云音乐客户端的当前歌曲，播放进度以只读方式读取网易云客户端进程内存（只读进程内存时钟）；歌词来源可插拔，默认按本地文件 → 网易云 → 酷狗 → LRCLIB 的顺序并发查询并仲裁，获取逐字或行级歌词，再把逐字弹出的 3D 透视歌词随机放置在桌面工作区。附带任务栏 now-playing 小组件、系统托盘、Fluent 风格设置窗口与全局热键。

- .NET 10 SDK，x64（`PlatformTarget=x64`），使用 WPF + Win32 互操作，`AllowUnsafeBlocks` 开启。
- `FloatingLyrics.Core`（net10.0）：纯逻辑，不得引用 WPF/WinForms/Win32 P/Invoke，保证可单元测试。
- `FloatingLyrics.App`（net10.0-windows10.0.19041.0，程序集名 `FloatingLyrics`）：WPF、SMTC、分层窗口渲染、设置、托盘、小组件。
- 诊断/开发工具在 `tools/`：`FloatingLyrics.Probe`、`FloatingLyrics.RenderProbe`、`measure-memory.ps1`。

## 常用命令

```powershell
dotnet build FloatingLyrics.sln -c Release
dotnet test FloatingLyrics.sln -c Debug
```

运行单个测试类或方法（项目路径 + `--filter`）：

```powershell
dotnet test tests/FloatingLyrics.App.Tests --filter LineWrapTests
dotnet test tests/FloatingLyrics.Core.Tests --filter "FullyQualifiedName~PlaybackClockTests"
```

运行应用（需要桌面上有正在播放的网易云会话）：

```powershell
dotnet run --project src/FloatingLyrics.App/FloatingLyrics.App.csproj
dotnet run --project src/FloatingLyrics.App/FloatingLyrics.App.csproj -- --preview
```

`--preview` 使用临时默认配置循环播放示例歌词 20 秒后退出，不读写用户配置。

单文件自包含发布（产物只有一个 `artifacts/publish/FloatingLyrics.exe`，2027-01-02 实测 205,207,082 字节 ≈ 196MiB；首次启动会把 .NET/WPF 原生运行时与 Win2D 原生组件解压到 `%TEMP%\.net`）：

```powershell
dotnet publish src/FloatingLyrics.App/FloatingLyrics.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=false -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/publish
```

不要开启单文件压缩：会多占约 55MB 私有内存。发布体积约 196MB（含 Win2D 约 +3MB）是有意的内存取舍。GitHub Release 直接上传这个 exe，不打 zip、不附带原生 dll。

发布流程：修改 `src/FloatingLyrics.App/FloatingLyrics.App.csproj` 的 `<Version>` → 提交 `chore(release): X.Y.Z` → 打并推送 `vX.Y.Z` 标签 → `gh release create vX.Y.Z FloatingLyrics.exe --title "FloatingLyrics X.Y.Z"`。

开发期诊断工具：

```powershell
dotnet run --project tools/FloatingLyrics.Probe -- smtc
dotnet run --project tools/FloatingLyrics.Probe -- search "歌名 歌手"
dotnet run --project tools/FloatingLyrics.Probe -- lyric <songId>
dotnet run --project tools/FloatingLyrics.RenderProbe -- win32
pwsh -File tools/measure-memory.ps1 -Minutes 10
```

内存验收线（ADR-0014，2027-01-02 起）：关闭设置页后，播放时任务管理器私有工作集**峰值 ≤150MB**（`measure-memory.ps1` 的 `Task Manager private WS` max；脚本仍报告 avg 供记录，且不再打印旧的 100MB 占位阈值）。旧线「平均 ≤55MB、峰值 ≤60MB」（2026-12 内存优化）只适用于烘焙材质/标准路径，已被真实玻璃预算取代。完整应用的真实玻璃实测由用户在本机执行 `pwsh -File tools/measure-memory.ps1 -Minutes 10` 完成，记录见 `docs/acceptance/2027-01-02-real-glass-material.md`。

## 核心数据流

```
SMTC 轮询 (500ms, 后台线程) ─┐
内存采样循环 (233ms 播放 / 1.5s 暂停 / 2s 空闲) ─┴→ SmtcSessionHub 捕获/仲裁层 (PlaybackArbiter)
  → SmtcSessionHub 单次轮询 → SmtcPlaybackView.Emit(PlaybackSample)
  → LyricEngine (Dispatcher 上处理)
      → ILyricsProvider.SearchAsync (来源内 SongMatcher.Match + 私有曲目匹配缓存)
      → ILyricsProvider.FetchAsync (LRC + 翻译 + 逐字, 来源+曲目+schema 版本分键、分级 TTL 缓存：逐字 30 天 / 行级 24 小时)
      → LyricDocumentBuilder → LyricDocument (行 + 逐字 Unit + AppearAt)
      → LyricScheduler.Tick/Seek(position) → LyricEvent[]
      → OverlayManager.Handle(event)
          → LineLayoutBuilder.Build (测量/换行/3D 姿态/字号)
          → LineAnimationTimeline.Sample (纯时间函数)
          → LineCompositor.Render (标准/材质回退：软件合成，逐像素 3D 投影)
          → Win32LayerPresenter (DIB + UpdateLayeredWindow)
          → 玻璃：LineCompositor.RenderGlass (填充遮罩 + 外壳叠加层)
          → CompositionGlassPresenter (HostBackdropBrush + Win2D 效果图 + MaskBrush)
```

关键点：

- **播放时钟**：时钟来源由纯逻辑 `PlaybackArbiter` 把 SMTC 时间轴读数与最新的内存时钟快照合并裁决：新鲜内存快照（年龄 ≤ 2× 当前档位采样间隔的新鲜度窗口）胜出；两者同时有效取 as-of 时间较新的一方，同刻内存优先；内存过期或缺失才看 SMTC 时间轴：有可用时长 → SMTC 时间轴；网易云会话无时长 → 安全无进度模式（冻结在最后已知位置、从未有过时钟时即 0 秒，不 tick 推进、不外推、不做 seek 检测，`IsPlaying` 回退取 SMTC）；非网易云会话无时长 → 保留墙钟自由运行。内存时钟只附着在网易云会话上，非网易云视图永远不会混入过期的网易云快照。`PlaybackClock` 不能用无意义的样本位置把位置拉回 0。曲目身份用粘性指纹 `标题|歌手`（不含时长），由会话中心 `TrackFingerprint` 统一产出，引擎与小组件只消费；内存读出的歌曲 id 只进诊断与日志，不参与指纹、不做切歌判定（ADR-0004）。`LyricEngine` 在位置漂移超过 1.5s 时 `Seek`，否则 `Tick`；若 Seek 仍停留在当前可见行，则保留 overlay，避免整句重新随机落点。
- **内存时钟采样**：Core 纯算法在 `FloatingLyrics.Core/Netease/MemoryClock/`（快照、档位、新鲜度窗口、退避阶梯、特征码定位），Win32 访问在 `FloatingLyrics.App/Infrastructure/NeteaseMemory/`：`OpenProcess(PROCESS_VM_READ)` + `ReadProcessMemory` 只读 `cloudmusic.dll`，不写内存、不起远程线程、不注入 DLL。读取失败按退避阶梯 5s → 15s → 60s 重试，成功/进程重启/开关重开重置；32 位客户端只提示不读取。采样循环由独立后台线程驱动，空闲时 SMTC 发现网易云开播即唤醒；内存样本到达后与最近一次 SMTC 元数据合成样本。
- **开关与诊断**：`System.NeteaseMemoryClock` 默认开启；关闭后不打开网易云进程、完全不读取内存，网易云会话按无进度处理，不恢复墙钟自走。诊断浮层四行展示时钟来源、SMTC 时间轴、内存读取状态（命中/未找到进程/32 位/退避中）与 `CanSeek=false` 不变量；32 位检测在一次运行内只提示一次。
- **歌词来源**：可插拔多源，默认顺序 `local → netease → kugou → lrclib`（QQ 仅预留接口桩，不参与）；先按来源顺序取首个合格行级歌词作为基线，逐字候选须通过一致性校验才逐字升级，否则保留行级。逐字歌词（YRC/KRC）优先于 LRC 行级降级；任一来源失败或超时按无结果处理并隔离，不能丢掉其他来源的结果。本地歌词目录 `%APPDATA%\FloatingLyrics\local-lyrics\` 内同名 `.lrc/.yrc/.krc`（逐字优先）直接读取、不进缓存；其余网络来源都经共享 `LyricCacheStore`，缓存按「来源 + 曲目 + schema 版本」分键，含逐字保留 30 天、仅行级 24 小时、空结果不缓存。`Lyrics.Providers` 来源列表在启动时读取并组装，运行中修改配置需重启生效（暂无设置 UI 实时重建 resolver 的接缝）。
- **线程模型**：SMTC 轮询在后台线程；所有 overlay/窗口/配置变更必须回到 UI Dispatcher。后台事件通过 `Dispatcher.BeginInvoke` 编组，渲染与 surface 操作只在 UI 线程。
- **帧调度**：`OverlayFrameClock` 是共享的 16ms DispatcherTimer，只在有活动动画/淡出/preview/鼠标视差未收敛时运行；每行 `LineAnimationTimeline.HasActiveFrame`、`FrameVersion` 与 `ParallaxMotion.NeedsFrame` 决定是否需要合成新帧。动画是纯函数，输入相同则跳过合成。鼠标视差透视（`Animation.PerspectiveParallax`）开启且存在可见行时另有 60ms 轻量全局光标轮询负责从空闲态唤醒帧时钟；帧时钟运行期间由逐帧采样读取光标、轮询不重复读，姿态收敛且光标静止后停帧回落轮询，无可见行或隐藏时停止轮询。
- **渲染层禁止回退到 WPF 视觉树**：1.4 起标准与材质回退歌词直接合成到 Win32 分层窗口的 32bpp DIB（premultiplied BGRA，top-down），每行一个 `WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE` 窗口，经 `Win32LayerPresenter` + `UpdateLayeredWindow` 呈现。字形来自 `GlyphBitmapCache` 烘焙的原始像素（`byte[]`），不是 `BitmapSource`；这是 1.4 内存从 300MB 降到 ~80MB 的来源。亚克力/磨砂的真实玻璃行改走 `CompositionGlassPresenter`（每行一个 Composition 宿主窗口，见下），不再使用分层窗口。
- **字形材质策略与配方（Core，ADR-0014）**：`Core/Materials/` 为纯逻辑、无 Win2D/GPU 依赖。`GlyphMaterialCapabilities`（`GlassCompositorAvailable`、`TransparencyEffectsEnabled`、`PowerSaverEnabled`、`HighContrastEnabled`、`RemoteSession`、`Win2DActivationReady`、`SelfExtractReady`、`CanvasDeviceReady`；`CanUseRealGlass` 要求全部通过）；`GlyphMaterialPolicy.Resolve(material, strength, capabilities)` 输出 `GlyphMaterialResolution(RenderMode, Material, Strength, Recipe)`：Standard 或强度 ≤0 → `GlyphRenderMode.Standard`（零配方）；能力齐全 → `GlyphRenderMode.Glass`；任一能力缺失 → `GlyphRenderMode.MaterialFallback`（仍带同材质配方以保留亚克力/磨砂区别）。强度经 `NormalizeStrength`（NaN → 0.5，钳制 [0,1]），100% 无读性下限。`GlyphMaterialRecipe` 全部维度随强度线性（0→100%），100% 值：亚克力 `BlurAmount 3.0` DIP、`TintOpacity 0.44`、`LuminosityOpacity 0.50`、`SpecularHighlight 0.80`、`EdgeRefraction 0.60`、`Dispersion 0.30`、`NoiseOpacity 0.045`、`Translucency 0.72`、`Matte 0.08`；磨砂 `18.0 / 0.74 / 0.92 / 0.04 / 0.06 / 0.02 / 0.035 / 0.55 / 1.00`（#46 新增 `Matte`，控制填充的去饱和与对比压缩）。`GlassEffectParameters` 是唯一的配方→填充效果纯映射（4 个实际被消费的维度：`BlurAmount` 上限 24 DIP、`LuminosityLift = 0.30 × LuminosityOpacity` 上限 1、`Contrast = 1 − 0.55 × Matte`、`Saturation = 1 − 0.65 × Matte`，全部经 `FromRecipe` 钳制），并提供 `CreateTransfer()` 生成 `GlassFillTransfer`；Win2D 效果图、舞台填充与尘埃快照都消费这一次映射，不实例化设备。渲染模式与配方只在行准备时解析，不落盘。
- **Composition 玻璃呈现器与 Win2D 打包**：`CompositionGlassPresenter`（`Overlay/Rendering/`）为每条 Glass 行创建 `WS_POPUP` 窗口，扩展样式 `WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_NOREDIRECTIONBITMAP`（点击穿透、不抢焦点、不激活），设 `DWMWA_USE_HOSTBACKDROPBRUSH (17)`，挂 `DesktopWindowTarget`。视觉树自下而上：`Compositor.CreateHostBackdropBrush()`（DWM 实时模糊，实测等效 σ≈30px，桌面动画时自动更新、无需应用抓屏）经 `CompositionEffectBrush`（Win2D `GaussianBlurEffect` + `ColorMatrixEffect`，`GlassFillEffectFactory`）后由 `MaskBrush`（`CompositionSurfaceBrush` 上传的白色 `FillMask` 表面）限制在字形填充轮廓内；顶层是同一目标上的 `Shell` 叠加表面。两张表面都是预乘 BGRA、按物理像素/DPI 1:1 建面并铺满窗口（120 DPI 下已验证对齐）。`GlassCompositionHost` 在专用 `DispatcherQueue` 线程上懒创建并跨行/跨曲目共享 `CanvasDevice`、`Compositor`、`CompositionGraphicsDevice`（只有活动材质且全部廉价环境门通过时才创建；Standard 用户与已回退系统零开销）。`Reset()`（材质关闭/廉价门关闭/降级/服务 Dispose 时调用）与 `DeviceLost` 都会真正释放共享资源：解绑 `DeviceLost`、Dispose `CompositionGraphicsDevice`/`Compositor`、`ShutdownQueueAsync()` 关闭专用线程、Dispose `CanvasDevice`（Win2D 共享设备经弱引用缓存，下次 `GetSharedDevice()` 会重建），并递增 `Generation`，旧代际呈现器在 `Present` 抛错。`DeviceLost` 释放后还会在锁外触发静态 `Invalidated` 事件 → `MaterialCapabilityService` 立即降级（单次日志、`Changed` 触发 `OverlayManager.RefreshStyle()` 重建整层为回退），因此**空闲/静态玻璃行也会在设备丢失后主动回退**，不必等到下一次 `Present`。每行的表面、D2D 位图与窗口随行释放。Win2D 1.4.0 直接入库 `third_party/win2d/1.4.0/`（MIT，含 LICENSE/NOTICE）：`Microsoft.Graphics.Canvas.Interop.dll` 作托管 `Reference`（CsWinRT 投影），原生 `Microsoft.Graphics.Canvas.dll` 经 `ResolvedFileToPublish` + `AssetType=native` 打进单文件 bundle；**不用 NuGet `Microsoft.Graphics.Win2D`**（拖入 Windows App SDK 破坏 `PublishSingleFile`），**不需要 `app.manifest` 的 `activatableClass`**（依赖 CsWinRT 单文件无清单激活回退与 `IncludeNativeLibrariesForSelfExtract` 解压到 `%TEMP%\.net\FloatingLyrics\<hash>\`）；Debug/Release 构建输出由 `CopyWin2DNativeToBuildOutput` 复制原生 DLL 到 exe 旁以便本地运行，发布目录仍只有一个 exe。`AppearanceConfig.Material/MaterialStrength/CoverTint` 语义与校验不变。
- **玻璃软件层与材质回退（`GlyphBitmapCache`、`LineCompositor`）**：`GlyphBitmapLayer` 区分 `Composite`、`FillMask`、`Shell`，缓存键含材质、强度、图层与颜色等。Standard 保持原完整烘焙逐字节不变；`MaterialFallback` 是干净烘焙：alpha 只随覆盖率 × 配方不透明度（无 alpha 噪点、无针孔）、顶/左方向性微高光来自覆盖率梯度（无 360° 内倒角暗边、无脏内缘）、颗粒仅扰动 RGB（`MaterialHazeWhiteMix 0.45` 同时被玻璃尘埃快照复用），亚克力/磨砂在回退下仍可区分（磨砂哑光更重）。Glass 行的 `FillMask` 只含白色预乘填充覆盖率（无颜色/描边/光晕），`Shell` 含外半描边 + 光晕 + 字形色染色/雾感 + 顶/左清漆高光 + 内缘折光 + 很轻的色散 + RGB-only 颗粒 + **强度渐变的实色承托（fill carry）**：`ShellFillCarry(strength) = (1 − strength)^4`（`ShellFillCarryPower = 4`），以字形色预乘在染色/光学膜之下——强度刚过 0% 时承托近 1（贴着标准实色填充，2% 约 0.92、10% 约 0.66），默认 50% 只剩 6.25%（保留已调校的玻璃观感），100% 为 0（模糊背景完全透出）；因此填充有效不透明度随强度平滑下降、背景逐步透出，而不是 0%→任何正值时突跳。100% 时壳层内部（仅染色膜）alpha：亚克力 `0.44 × 0.70 ≈ 0.31`、磨砂 `0.74 × 0.70 ≈ 0.52`（不含高光/折光追加）。壳层常量见 `GlyphBitmapCache` 顶部（`ShellTintOpacityScale 0.70`、`ShellHazeWhiteMix 0.45`、`ShellSheenWhiteMix 0.60`、`ShellSheenAlphaScale 0.40`、`ShellEdgeSigmaFraction 0.09`、`ShellRefractionAlphaScale 0.55`、`ShellDispersionAlphaScale 0.55`、`ShellFillCarryPower 4`、共享方向光 `HighlightSigmaFraction 0.03`/`LeftLightShare 0.55`/`DirectionalStart 0.08`/`DirectionalFull 0.55`）；方向光采样由 `MeasureDirectionalLight` 统一计算（回退填充与壳层共用同一实现）。`LineCompositor.RenderGlass` 在**同一趟**投影中同时写遮罩与叠加层，共享逐字弹出、3D、鼠标视差、抖动、行/层透明度、故障后处理（色差/切片/雪花/移位/扫描线）与退场效果，因此两图层始终同形变同淡出；遮罩保持纯白预乘，叠加层像素与同计划 `Render` 逐字节一致。Glass 计划下 `Composite` 仍返回回退烘焙作防御，但玻璃路径不绘制它。`LinePreparation.Plan`/`LineStyleFactory.Create` 透传能力、解析模式与配方；封面取色在玻璃下进入 `BaseColor`/`Palette`/`RandomColor` 作染色与光晕色。
- **真实玻璃的光学切分（#46）**：Win2D 填充图是**中性、逐行、不含颜色**的：`HostBackdrop → GaussianBlur(BlurAmount 补充量，上限 24 DIP) → ColorMatrix`；`GlassEffectParameters.CreateTransfer()`（`GlassFillTransfer`）的转移为 `out = (1−L)·(k·(S·in) + 0.5·(1−k)) + L`，其中饱和 `s = 1 − 0.65·Matte`（Rec.709 亮度权重去饱和）、对比 `k = 1 − 0.55·Matte`（以 0.5 为中心压缩）、中性提白 `L = 0.30·LuminosityOpacity`，alpha 直通；`GlassFillEffectFactory.BuildColorMatrix` 把它逐项拷进 Win2D `Matrix5x4`，舞台填充用同一 `GlassFillTransfer.Apply`，三处共用这一份公式。磨砂的重模糊/去饱和/低对比/高提白全部在此生效，亚克力（`Matte≈0`）保持鲜明。逐字的光学层（字形色/封面色染色、雾感、方向性清漆高光、边缘折光、轻微色散、颗粒）全部烘焙在 `Shell` 并经 `RenderGlass` 叠加，所以染色只出现一次。边缘折光/色散是壳层近似（覆盖率减侵蚀得内缘带，受光侧提白、背光侧压暗，外圈冷色 (0.36,0.80,1.00)/内侧暖色 (1.00,0.76,0.40)），不是 `DisplacementMapEffect` 物理位移贴图。
- **能力检测与失败回退（`MaterialCapabilityService`）**：构造与 `Refresh` 只做廉价环境检查（`OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)`、`GetSystemMetrics(SM_REMOTESESSION)` 远程会话门（远程会话下 `RemoteSession`/`GlassCompositorAvailable` 均为 false）、HKCU `EnableTransparency`、`SystemParameters.HighContrast`、`GetSystemPowerStatus` 省电、`%TEMP%\.net` 可写探针）；`EnvironmentAllowsGlass(environment)` 是全部廉价门。昂贵的运行时探针（`GlassCompositionHost.EnsureCreated()`：Win2D 激活 + `CanvasDevice` + `Compositor` + `CompositionGraphicsDevice` + 专用线程）只在 `materialActive && 廉价门全开 && 未探测 && 未降级` 时懒跑一次——任何廉价门关闭都不会创建 GPU 设备/线程。`Evaluate(environment, runtime)` 纯函数合成 `GlyphMaterialCapabilities`，未探测或失败时所有运行时标志为 false。`Refresh` 在材质关闭或廉价门关闭时释放共享宿主（Dispose 设备/合成器/线程）并清空探针/降级状态，之后重新激活会重新探测、重建宿主；`Dispose` 同样释放宿主。`ReportGlassFailure` 在降级期内只记一条日志（`AppLog.Error`）、释放共享宿主与运行时探针、`Changed` 事件让 `OverlayManager` 经 `Dispatcher.BeginInvoke` 延迟 `RefreshStyle()` 把现有行重建为 MaterialFallback；`OverlayManager.CreateSurface` 中单行呈现器创建失败也会 `ReportGlassFailure` 并以 `GlyphMaterialCapabilities.Unavailable` 重规划该行为回退。共享宿主经 `IGlassHostLifetime` 接缝（生产实现 `GlassCompositionHostLifetime`）注入，`Invalidated`（设备丢失）在服务创建时的 `SynchronizationContext` 上转成一次 `ReportGlassFailure`（重复通知只生效一次）。降级在材质关回标准（或重启）后由 `Refresh` 清除，可重新探测。回退提示语义：设置窗口在打开时与每次配置变化时用 `GetCapabilities(IsMaterialActive(appearance))` 触发懒探针，只有廉价门关闭、探针失败或已降级（`Resolve` 得 `MaterialFallback`）时才显示提示；能力具备的机器在尚无歌词行时不会再误报回退。`StageRenderer` 始终以 `GlyphMaterialCapabilities.GlassReady` 解析，让舞台在桌面回退时仍能预览玻璃配方。
- **设置页舞台合成背景预览**：`StageRenderer`（`Settings/Stage/`）在活动材质下切换到玻璃预览：`StageBackdrop` 生成内置合成动态壁纸「极光」（紫/玫红/青/琥珀四角渐变 + 3 个大色团 + 6 枚散景光斑 + 2 条柔光带 + 约 117 颗按 64px 单元哈希散布的闪烁星尘，纯时间函数、可循环；无棋盘格/网格/硬边，通道下限 `MinimumChannel = 0.14` 故无暗块），锐利背景半分辨率评估、柔化背景四分之一分辨率求值并做三趟滑动窗口盒式模糊近似高斯（`StageRenderer.GlassBlurSigma(recipe) = sqrt(30² + BlurAmount²)` 虚拟像素：`DwmBackdropBlurSigma = 30` 代表桌面宿主背景的 DWM 模糊基线，叠加配方 DIP 补充量；盒宽按三盒方差匹配 σ²，每趟 O(1)/像素，基线 σ30 与旧 2px 同样便宜，亚克力/磨砂模糊比 ≈ `sqrt(900+3²)` vs `sqrt(900+18²)` ≈ 1.16× 而非被夸大的 6×；舞台不采样真实桌面）；`CompositeGlass` 的填充复用 `GlassEffectParameters.FromRecipe(recipe).CreateTransfer()` 同一套中性去饱和/对比压缩/提白（`GlassFillTransfer.Apply`）与遮罩，逐字光学层复用桌面同一份 `Shell` 与 `LineCompositor.RenderGlass`（因此实色承托等强度渐变与桌面逐像素同源）；有玻璃预览槽位时背景才按帧推进。`AppearancePanel` 的「材质」分组沿用原有下拉（标准/亚克力/磨砂）、材质强度滑杆+数值框、封面取色联动；`MaterialFallbackHint`（文案「当前环境不支持真实玻璃效果，已使用简化材质」）仅在材质活动且 `Resolve` 结果为 `MaterialFallback` 时可见，由 `SetMaterialCapabilities` 随能力变化刷新，设置窗口在打开与配置变化时触发懒探针（见上）。
- **玻璃行的退场（`OverlayManager.Fading`、`GlassDustSnapshot`）**：玻璃行不把尘埃退场偷换成淡出——`BeginFade` 不再对 `line.Surface.Glass is not null` 改效果。`TryStartDust` 对玻璃行用 `GlassDustSnapshot.Compose` 把最后一帧的白色 `Mask` 与 `Shell` 叠加层按原样合成到一个软件快照：壳层（染色/雾感/清漆/边缘光学/颗粒/外半描边/光晕）原像素放在最上层，其下是代表性的半透明实色填充（字形 `BaseColor` 按配方雾感 `LuminosityOpacity × MaterialHazeWhiteMix` 提白，alpha = 覆盖率 × `(1 − Translucency)`，即干净材质回退的填充观感）；合成结果是与普通行相同的预乘 BGRA 快照，交给同一个 `DustExit.Create`/粒子表面、同一墨迹裁剪与逐字 `glyphWidths` 映射，行 surface 随即关闭。真实宿主背景无法被软件抓取，这个半透明填充是**有文档记录的近似**（尘埃表面是分层窗口，粒子下仍能看到真实桌面）；其余墨迹范围、粒子、逐字跟随与关闭逻辑与标准行完全一致。
- **封面取色（ADR-0013，ADR-0014 保留其语义）**：`SmtcSessionHub` 在 `PlaybackSample.CoverBytes` 携带封面缩略图字节；`LyricEngine` 拥有当前曲目调色板与 `CoverPaletteSource`（`ICoverPaletteSource.Current` 为 null 表示无调色板），后台线程经 `CoverPaletteService` 调用 `CoverPixelDecoder`（App，短边 96px 上限）解码后交给 Core 纯算法 `CoverPaletteExtractor`（OKLab 聚类 + 可读性校正 + 同色相变体补足），结果按曲目指纹做容量 8 的 LRU 缓存。切歌时调色板任务与歌词加载并行启动，首句（含手动重匹配与静默重试）等待 `paletteReady` 后才上屏；停止播放或无样本立即清空。`LyricEngine.CoverPaletteSource` 同时供 `OverlayManager.SetCoverPalette`（仅 `CoverTint` 开启且有可见行/预览时走 `RefreshStyle` 重建）、`StageView.CoverPaletteSource`（重建设置舞台并保留播放进度）与 `AppearancePanel` 只读色块使用。`LineStyleFactory.Create(..., coverPalette)` 仅在 `CoverTint` 开启且有调色板时生效：单色取主色且不启用随机彩色，随机彩色用 5 色封面调色板替代预设/自定义调色板；否则走原手动颜色路径。在亚克力/磨砂真实玻璃下，该颜色作玻璃染色层（壳层）与光晕颜色，描边颜色不参与封面取色。`PreviewRunner`（`--preview`）用隔离临时配置并走真实 `MaterialCapabilityService`，所以活动材质的预览配置同样使用真实宿主背景玻璃与 `DemoCoverPalette.Default`。`DemoCoverPalette.Default` 是舞台、色块与 `PreviewRunner`（`--preview` 经 `OverlayManager.SetCoverPalette` 注入）在无真实封面时的回退；有封面的新曲在解析完成前保留上一份调色板（无封面曲目立即清空），避免设置页闪演示色。
- **落点与多显示器**：`PlacementEngine` 在显示器工作区内随机放置并避让已占用矩形；所有坐标是物理像素，DIP↔像素通过每显示器 `DpiScale` 转换。显示器拓扑/DPI 变化会重建受影响的 surface 并清空字形缓存。
- **全屏**：`FullscreenService`/`FullscreenDetector` 检测“前台窗口铺满所在显示器”。全屏时歌词不隐藏，而是每秒重压 topmost；任务栏小组件在全屏时隐藏。独占全屏无法覆盖。
- **任务栏小组件**：独立于歌词引擎，由共享的 `SmtcSessionHub` 拥有唯一的 session manager 与轮询，并向两个视图分发样本（歌词引擎按配置选择会话，小组件只跟随网易云）；小组件控制器不拥有也不释放该轮询。250ms 定位/自动隐藏/重定位 + 16ms topmost 复位。

## 配置

- 配置模型在 Core 的 `AppConfig`（Appearance/Animation/Layout/Lyrics/System 五组），`Normalize()` 负责所有范围钳制与旧字段迁移；新增配置项必须同时更新 `Clone()` 和 `Normalize()`。`System.NeteaseMemoryClock`（只读内存时钟）默认开启，关闭即不打开网易云进程。
- `AppearanceConfig` 的字形材质与封面取色：`Material`（`GlyphMaterial`：Standard / Acrylic / Frosted，默认 Standard）、`MaterialStrength`（0–1，默认 0.5，`AppearanceConfig.DefaultMaterialStrength` 与 `ClampMaterialStrength` 是唯一口径，`Normalize` 与渲染侧共用）、`CoverTint`（默认 false，纯开关）。三者已纳入 `Clone()`、`Normalize()`（未定义枚举回退 Standard、强度 NaN 回退 0.5 后钳制 [0,1]）、`SettingsScopes` 外观范围复制/恢复默认与 `AppConfigTests` / `SettingsScopesTests`；旧配置缺字段自然落默认值。配置只存材质类型与强度；Standard / Glass / MaterialFallback 与配方由 `GlyphMaterialPolicy.Resolve` 按当前能力即时解析，不落盘。
- App 的 `ConfigService` 负责 300ms 防抖保存、`FileSystemWatcher` 热重载、自保存抑制与“启动加载失败时不覆盖用户文件”的保护。设置页与外部编辑都通过 `Changed` 事件驱动，不要直接写 `config.json`。
- 文件位置：`%APPDATA%\FloatingLyrics\config.json`、`lyrics\`、`local-lyrics\`、`song-matches.json`、`update-state.json`、`logs\`（`AppPaths`）。
- 内存中 `Current` 是共享可变对象；设置修改走 `ConfigService.Update(mutate)`，消费方只读。

## 约定与约束

- Core 不引用任何 UI/平台库；平台相关逻辑放 App。App.Tests 通过 `InternalsVisibleTo` 访问 internal 类型。
- 测试用 xUnit；App.Tests 需要 STA 的用例使用 `Xunit.StaFact`。渲染/布局测试通过传入 seeded `Random` 保证确定性。`LyricEngine` 的调色板门控通过 internal 构造函数注入 `CoverPaletteService` 测试（`LyricEngineCoverPaletteTests`）；`OverlayManager`/SMTC 的真实封面流转仍走 Windows 实机验收。
- 材质测试接缝：Core `GlyphMaterialPolicyTests`/`GlassEffectParametersTests`（策略、能力 → 模式、配方单调/差异/确定性、配方→效果参数映射）；App `GlyphMaterialCacheTests`（Standard 逐字节回归、MaterialFallback 无 alpha 噪点/无脏暗边/方向性/预乘/确定性、Glass FillMask 与 Shell 不变量、折光/色散分离测量、低强度实色承托 `(1−s)^4` 与强度渐变）、`LineCompositorTests`（`RenderGlass` 遮罩/叠加层对逐字/3D/视差/抖动/淡出/故障/退场同形变）、`GlassFillEffectTests`（中性填充转移）、`GlassDustSnapshotTests`（玻璃尘埃快照的合成、预乘、确定性、墨迹/逐字映射）、`MaterialCapabilityServiceTests`（含远程会话在内的门控/廉价门失败不探针/懒探针/单次日志/宿主释放/设备丢失主动降级/降级重置）、`StageRendererTests`（合成壁纸、σ30 基线 + 补充量模糊模型、壁纸细节（星尘/散景局部对比）被模糊基线压平、低强度贴近标准与强度渐变、材质预览差异、封面取色）、`SettingsWindowTests`（能力具备机器懒探针不误报回退、能力注入与降级）、`AppearancePanelTests`（回退提示、控件禁用/恢复）。真实 `HostBackdropBrush`/Win2D 合成器与单文件自解压不在 xunit 中依赖桌面会话，走 Windows Session 1 冒烟 harness 与实机验收（`notes/ticket45-smoke.md`、`notes/ticket46-smoke.md`、`docs/acceptance/2027-01-02-real-glass-material.md`）。
- 环境变量 `FL_DETERMINISTIC_SEED` 可为 overlay 的随机源设定固定种子（视觉调试用）。
- 代码注释与日志用英文；面向用户的 UI 文案/托盘提示用中文。`AppLog` 写到 `%APPDATA%\FloatingLyrics\logs\`，WPF `Trace` 已桥接。
- WPF storyboard 帧率在启动时统一压到 60 FPS；高刷新率显示器不应让动画更快。
- 分层窗口按像素 alpha 做命中测试：需要点击的区域背景不能是纯 `Transparent`（小组件用 `#01000000`）。
- 长句优先换行（最多两行）而不是无限缩小字号；`LineFit` 的最小缩放有下限。
- 设计文档与任务计划按功能存放在 `docs/superpowers/specs/` 与 `docs/superpowers/plans/`；`.superpowers/` 是 agent 工作区，已 gitignore。

## 已知边界

- 仅 Windows 10 19041+ / Windows 11 x64；仅主显示器水平任务栏支持小组件。
- 真实玻璃（亚克力/磨砂）仅在 Windows 11 22000+ 且合成器/GPU 可用时启用；Windows 10、远程桌面会话（`SM_REMOTESESSION`）或不支持合成的虚拟机、透明效果关闭、省电模式、高对比度、自解压目录不可写，或 Win2D 激活/CanvasDevice/合成器失败时自动回退到干净烘焙半透字形（只记一次日志；设置页在廉价门关闭、探针失败或已降级时提示，能力具备的机器不会因尚未准备歌词行而误报），Standard 路径不受影响；共享 Win2D 设备/合成器/专用线程在材质关闭、廉价门关闭、降级与设备丢失时都会释放（设备丢失还会主动让空闲玻璃行回退）。玻璃路径在 120 DPI、单显示器（2560×1440）的 Windows 11 VM Session 1 冒烟验证过对齐；多显示器/混合 DPI、真实 RDP 会话与长时间稳定性未实机验证。
- 单 exe 发布仍成立：Win2D 1.4.0 两个 DLL 入库 `third_party/win2d/1.4.0/`（MIT），原生组件经 `IncludeNativeLibrariesForSelfExtract=true` 打进 exe 并在首次启动自解压到 `%TEMP%\.net`；发布目录不得出现旁置 DLL（`ResolvedFileToPublish`/`CopyWin2DNativeToBuildOutput` 的差异见上文）。
- 网易云客户端必须是 64 位；32 位客户端只弹出提示、不读取其进程内存。
- 内存特征码与字段偏移可能随网易云客户端更新失效；失效后按退避阶梯（5s → 15s → 60s）重试，仍失败则降级为无进度，歌词冻结在最后已知位置。
- 关闭内存时钟开关后，完全不读取进程内存；网易云歌词停住不滚动，也不会按墙钟自走。
- 内存读出的歌曲 id 只用于诊断与日志，不参与歌词匹配或切歌判定。
- 全屏覆盖仅限无边框/窗口化全屏；全屏检测基于前台窗口尺寸。
- 部分来源的逐字歌词需要登录才能获取；匿名获取不到逐字歌词时回退为行级，按句时长均匀分配每个字的出现时间。
- 歌词层只读：不接管播放、暂停、切歌或进度拖动；小组件的播放控制通过 SMTC 转发。
- 本工作区的目录可能带 Low 完整性标签，新构建的 exe 会被系统降权运行。症状：单文件 exe 首次启动报 `Failed to create directory ...\.net ... Error code: 5`，或 `dotnet test` 报 testhost `OpenProcess ... 拒绝访问`。解决：把 exe 发布/复制到仓库外的普通目录运行，测试在仓库外 `git worktree` 中执行；不要误判为杀毒软件拦截。

## Agent skills

### Issue tracker

问题与 spec 放在 GitHub Issues（用 `gh` CLI）。见 `docs/agents/issue-tracker.md`。

### Triage labels

沿用默认五角色词表（`needs-triage`、`needs-info`、`ready-for-agent`、`ready-for-human`、`wontfix`）。见 `docs/agents/triage-labels.md`。

### Domain docs

单上下文：仓库根目录的 `GLOSSARY.md` 与 `docs/adr/`。见 `docs/agents/domain.md`。
