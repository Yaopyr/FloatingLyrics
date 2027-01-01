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

单文件自包含发布（产物只有一个 `artifacts/publish/FloatingLyrics.exe`，约 193MB；首次启动会把原生运行时解压到 `%TEMP%\.net`）：

```powershell
dotnet publish src/FloatingLyrics.App/FloatingLyrics.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=false -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/publish
```

不要开启单文件压缩：会多占约 55MB 私有内存。发布体积约 190MB 是有意的内存取舍。GitHub Release 直接上传这个 exe，不打 zip、不附带原生 dll。

发布流程：修改 `src/FloatingLyrics.App/FloatingLyrics.App.csproj` 的 `<Version>` → 提交 `chore(release): X.Y.Z` → 打并推送 `vX.Y.Z` 标签 → `gh release create vX.Y.Z FloatingLyrics.exe --title "FloatingLyrics X.Y.Z"`。

开发期诊断工具：

```powershell
dotnet run --project tools/FloatingLyrics.Probe -- smtc
dotnet run --project tools/FloatingLyrics.Probe -- search "歌名 歌手"
dotnet run --project tools/FloatingLyrics.Probe -- lyric <songId>
dotnet run --project tools/FloatingLyrics.RenderProbe -- win32
pwsh -File tools/measure-memory.ps1 -Minutes 10
```

内存验收线（2026-12 内存优化）：关闭设置页后，播放时任务管理器私有工作集平均值 ≤55MB、最大值 ≤60MB（`measure-memory.ps1` 的最大值）。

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
          → LineCompositor.Render (软件合成，逐像素 3D 投影)
          → Win32LayerPresenter (DIB + UpdateLayeredWindow)
```

关键点：

- **播放时钟**：时钟来源由纯逻辑 `PlaybackArbiter` 把 SMTC 时间轴读数与最新的内存时钟快照合并裁决：新鲜内存快照（年龄 ≤ 2× 当前档位采样间隔的新鲜度窗口）胜出；两者同时有效取 as-of 时间较新的一方，同刻内存优先；内存过期或缺失才看 SMTC 时间轴：有可用时长 → SMTC 时间轴；网易云会话无时长 → 安全无进度模式（冻结在最后已知位置、从未有过时钟时即 0 秒，不 tick 推进、不外推、不做 seek 检测，`IsPlaying` 回退取 SMTC）；非网易云会话无时长 → 保留墙钟自由运行。内存时钟只附着在网易云会话上，非网易云视图永远不会混入过期的网易云快照。`PlaybackClock` 不能用无意义的样本位置把位置拉回 0。曲目身份用粘性指纹 `标题|歌手`（不含时长），由会话中心 `TrackFingerprint` 统一产出，引擎与小组件只消费；内存读出的歌曲 id 只进诊断与日志，不参与指纹、不做切歌判定（ADR-0004）。`LyricEngine` 在位置漂移超过 1.5s 时 `Seek`，否则 `Tick`；若 Seek 仍停留在当前可见行，则保留 overlay，避免整句重新随机落点。
- **内存时钟采样**：Core 纯算法在 `FloatingLyrics.Core/Netease/MemoryClock/`（快照、档位、新鲜度窗口、退避阶梯、特征码定位），Win32 访问在 `FloatingLyrics.App/Infrastructure/NeteaseMemory/`：`OpenProcess(PROCESS_VM_READ)` + `ReadProcessMemory` 只读 `cloudmusic.dll`，不写内存、不起远程线程、不注入 DLL。读取失败按退避阶梯 5s → 15s → 60s 重试，成功/进程重启/开关重开重置；32 位客户端只提示不读取。采样循环由独立后台线程驱动，空闲时 SMTC 发现网易云开播即唤醒；内存样本到达后与最近一次 SMTC 元数据合成样本。
- **开关与诊断**：`System.NeteaseMemoryClock` 默认开启；关闭后不打开网易云进程、完全不读取内存，网易云会话按无进度处理，不恢复墙钟自走。诊断浮层四行展示时钟来源、SMTC 时间轴、内存读取状态（命中/未找到进程/32 位/退避中）与 `CanSeek=false` 不变量；32 位检测在一次运行内只提示一次。
- **歌词来源**：可插拔多源，默认顺序 `local → netease → kugou → lrclib`（QQ 仅预留接口桩，不参与）；先按来源顺序取首个合格行级歌词作为基线，逐字候选须通过一致性校验才逐字升级，否则保留行级。逐字歌词（YRC/KRC）优先于 LRC 行级降级；任一来源失败或超时按无结果处理并隔离，不能丢掉其他来源的结果。本地歌词目录 `%APPDATA%\FloatingLyrics\local-lyrics\` 内同名 `.lrc/.yrc/.krc`（逐字优先）直接读取、不进缓存；其余网络来源都经共享 `LyricCacheStore`，缓存按「来源 + 曲目 + schema 版本」分键，含逐字保留 30 天、仅行级 24 小时、空结果不缓存。`Lyrics.Providers` 来源列表在启动时读取并组装，运行中修改配置需重启生效（暂无设置 UI 实时重建 resolver 的接缝）。
- **线程模型**：SMTC 轮询在后台线程；所有 overlay/窗口/配置变更必须回到 UI Dispatcher。后台事件通过 `Dispatcher.BeginInvoke` 编组，渲染与 surface 操作只在 UI 线程。
- **帧调度**：`OverlayFrameClock` 是共享的 16ms DispatcherTimer，只在有活动动画/淡出/preview/鼠标视差未收敛时运行；每行 `LineAnimationTimeline.HasActiveFrame`、`FrameVersion` 与 `ParallaxMotion.NeedsFrame` 决定是否需要合成新帧。动画是纯函数，输入相同则跳过合成。鼠标视差透视（`Animation.PerspectiveParallax`）开启且存在可见行时另有 60ms 轻量全局光标轮询负责从空闲态唤醒帧时钟；帧时钟运行期间由逐帧采样读取光标、轮询不重复读，姿态收敛且光标静止后停帧回落轮询，无可见行或隐藏时停止轮询。
- **渲染层禁止回退到 WPF 视觉树**：1.4 起歌词直接合成到 Win32 分层窗口的 32bpp DIB（premultiplied BGRA，top-down），每行一个 `WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE` 窗口。字形来自 `GlyphBitmapCache` 烘焙的原始像素（`byte[]`），不是 `BitmapSource`。这是 80MB vs 300MB 内存差异的来源。
- **字形材质（烘焙，ADR-0013）**：`LineStyleFactory` 把 `Appearance.Material` / `MaterialStrength` 带入 `LineStyle` / `GlyphStyle`，两者都进入 `GlyphBitmapCache` 缓存键。`GlyphBitmapCache.Bake` 只在非标准材质且强度 > 0 时追加一次材质 pass：`CompositeMaterialFill` 只重写填充覆盖的像素，把材质填充按强度叠加在标准（含光晕）结果上，填充外像素（外侧描边与光晕）逐字节不变；标准材质或强度 0 跳过 pass，与基线逐字节一致。填充内只保留描边位于填充外的份额（`stroke × (1 − fillCoverage)`），内侧描边不会透出；颗粒由文本与样式确定性哈希，无随机源、无逐帧材质计算。常量集中在 `GlyphBitmapCache` 顶部：亚克力 `MaterialMinCoreAlpha 0.12`、颗粒 0.16、边带 5% 字号、高光 0.38、外缘暗边 0.45；磨砂 `FrostedMinCoreAlpha 0.06`、`FrostedContourAlpha 0.78`、过渡带 6% 字号、颗粒 0.08、雾 0.12。描边颜色规则不变，光晕继续跟随最终字色。
- **封面取色（ADR-0013）**：`SmtcSessionHub` 在 `PlaybackSample.CoverBytes` 携带封面缩略图字节；`LyricEngine` 拥有当前曲目调色板与 `CoverPaletteSource`（`ICoverPaletteSource.Current` 为 null 表示无调色板），后台线程经 `CoverPaletteService` 调用 `CoverPixelDecoder`（App，短边 96px 上限）解码后交给 Core 纯算法 `CoverPaletteExtractor`（OKLab 聚类 + 可读性校正 + 同色相变体补足），结果按曲目指纹做容量 8 的 LRU 缓存。切歌时调色板任务与歌词加载并行启动，首句（含手动重匹配与静默重试）等待 `paletteReady` 后才上屏；停止播放或无样本立即清空。`LyricEngine.CoverPaletteSource` 同时供 `OverlayManager.SetCoverPalette`（仅 `CoverTint` 开启且有可见行/预览时走 `RefreshStyle` 重建）、`StageView.CoverPaletteSource`（重建设置舞台并保留播放进度）与 `AppearancePanel` 只读色块使用。`LineStyleFactory.Create(..., coverPalette)` 仅在 `CoverTint` 开启且有调色板时生效：单色取主色且不启用随机彩色，随机彩色用 5 色封面调色板替代预设/自定义调色板；否则走原手动颜色路径。描边颜色不参与封面取色。`DemoCoverPalette.Default` 是舞台、色块与 `PreviewRunner`（`--preview` 经 `OverlayManager.SetCoverPalette` 注入）在无真实封面时的回退；有封面的新曲在解析完成前保留上一份调色板（无封面曲目立即清空），避免设置页闪演示色。
- **落点与多显示器**：`PlacementEngine` 在显示器工作区内随机放置并避让已占用矩形；所有坐标是物理像素，DIP↔像素通过每显示器 `DpiScale` 转换。显示器拓扑/DPI 变化会重建受影响的 surface 并清空字形缓存。
- **全屏**：`FullscreenService`/`FullscreenDetector` 检测“前台窗口铺满所在显示器”。全屏时歌词不隐藏，而是每秒重压 topmost；任务栏小组件在全屏时隐藏。独占全屏无法覆盖。
- **任务栏小组件**：独立于歌词引擎，由共享的 `SmtcSessionHub` 拥有唯一的 session manager 与轮询，并向两个视图分发样本（歌词引擎按配置选择会话，小组件只跟随网易云）；小组件控制器不拥有也不释放该轮询。250ms 定位/自动隐藏/重定位 + 16ms topmost 复位。

## 配置

- 配置模型在 Core 的 `AppConfig`（Appearance/Animation/Layout/Lyrics/System 五组），`Normalize()` 负责所有范围钳制与旧字段迁移；新增配置项必须同时更新 `Clone()` 和 `Normalize()`。`System.NeteaseMemoryClock`（只读内存时钟）默认开启，关闭即不打开网易云进程。
- `AppearanceConfig` 的字形材质与封面取色：`Material`（`GlyphMaterial`：Standard / Acrylic / Frosted，默认 Standard）、`MaterialStrength`（0–1，默认 0.5，`AppearanceConfig.DefaultMaterialStrength` 与 `ClampMaterialStrength` 是唯一口径，`Normalize` 与渲染侧共用）、`CoverTint`（默认 false，纯开关）。三者已纳入 `Clone()`、`Normalize()`（未定义枚举回退 Standard、强度 NaN 回退 0.5 后钳制 [0,1]）、`SettingsScopes` 外观范围复制/恢复默认与 `AppConfigTests` / `SettingsScopesTests`；旧配置缺字段自然落默认值。
- App 的 `ConfigService` 负责 300ms 防抖保存、`FileSystemWatcher` 热重载、自保存抑制与“启动加载失败时不覆盖用户文件”的保护。设置页与外部编辑都通过 `Changed` 事件驱动，不要直接写 `config.json`。
- 文件位置：`%APPDATA%\FloatingLyrics\config.json`、`lyrics\`、`local-lyrics\`、`song-matches.json`、`update-state.json`、`logs\`（`AppPaths`）。
- 内存中 `Current` 是共享可变对象；设置修改走 `ConfigService.Update(mutate)`，消费方只读。

## 约定与约束

- Core 不引用任何 UI/平台库；平台相关逻辑放 App。App.Tests 通过 `InternalsVisibleTo` 访问 internal 类型。
- 测试用 xUnit；App.Tests 需要 STA 的用例使用 `Xunit.StaFact`。渲染/布局测试通过传入 seeded `Random` 保证确定性。`LyricEngine` 的调色板门控通过 internal 构造函数注入 `CoverPaletteService` 测试（`LyricEngineCoverPaletteTests`）；`OverlayManager`/SMTC 的真实封面流转仍走 Windows 实机验收。
- 环境变量 `FL_DETERMINISTIC_SEED` 可为 overlay 的随机源设定固定种子（视觉调试用）。
- 代码注释与日志用英文；面向用户的 UI 文案/托盘提示用中文。`AppLog` 写到 `%APPDATA%\FloatingLyrics\logs\`，WPF `Trace` 已桥接。
- WPF storyboard 帧率在启动时统一压到 60 FPS；高刷新率显示器不应让动画更快。
- 分层窗口按像素 alpha 做命中测试：需要点击的区域背景不能是纯 `Transparent`（小组件用 `#01000000`）。
- 长句优先换行（最多两行）而不是无限缩小字号；`LineFit` 的最小缩放有下限。
- 设计文档与任务计划按功能存放在 `docs/superpowers/specs/` 与 `docs/superpowers/plans/`；`.superpowers/` 是 agent 工作区，已 gitignore。

## 已知边界

- 仅 Windows 10 19041+ / Windows 11 x64；仅主显示器水平任务栏支持小组件。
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
