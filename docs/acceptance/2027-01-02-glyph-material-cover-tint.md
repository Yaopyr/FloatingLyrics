# 工单 #41 验收记录：字形材质（标准/亚克力/磨砂）与封面取色 —— Windows 实机验收、内存与文档归档

- 验收日期：2027-01-02（UTC+8）
- 分支：`ticket/41-acceptance`（文档/验收切片）；验收基线 = 集成分支 `feat/glyph-material-cover-tint` tip `2f1f0fa`（`fix(review): address material glow, cover palette flow and cleanup findings (Refs #36)`）
- 对应 spec：GitHub Issue #36；实现工单：#37（亚克力字形材质：标准/亚克力 + 材质强度）、#38（封面取色入口、只读色块与舞台演示）、#39（磨砂字形材质）、#40（真实封面调色板提取与封面取色管线）、评审修复 `2f1f0fa`；本验收工单：#41
- 决策记录：`docs/adr/0013-baked-glyph-materials-and-cover-tinting.md`（ADR-0013）
- 验收人：自动化 implementer 子代理（Windows 实机构建 + 全量测试 + 代码/文档核对 + 归档）；最终桌面目视与内存实测由用户在 Windows 桌面完成（见 §7）
- 边界：本轮不启动 GUI、不读写 `%APPDATA%\FloatingLyrics\config.json`、不替换或关闭用户既有运行实例、不改动 `master`；未关闭或改写任何 GitHub issue（含父 issue #36）

## 1. 验收环境

| 项 | 值 |
|---|---|
| 主机 | Windows 11 专业版 10.0.26300，登录用户 `11355`；经 SSH `11355@10.0.2.2` 操作（SSH 会话位于 Session 0） |
| .NET SDK | 10.0.405（macOS 本机无 SDK，所有 dotnet 操作经 ssh 到 Windows） |
| 源码同步/构建目录 | `C:\Users\11355\Documents\MyPorjects\FloatingLyrics\.claude\worktrees\gm-41`（Windows 仓库内 worktree，位于本轮授权工作区内；按仓库惯例在独立 worktree 而非仓库根执行测试） |
| 权威仓库 | `C:\Users\11355\Documents\MyPorjects\FloatingLyrics`（`master` 未被改写） |
| 用户数据目录 | `%APPDATA%\FloatingLyrics`（本轮未启动 GUI、未读写用户配置） |
| 既有运行中实例 | 桌面既有 `FloatingLyrics.exe` 未被替换、未被关闭 |
| 本地验收 worktree | `/Users/yaopyr/WorkBuddy/2027-01-01-22-50-38/wt/t41`，分支 `ticket/41-acceptance`（基于 `2f1f0fa`；文档/验收提交另计） |

## 2. 验收结论总表（对应工单 #41 AC）

| # | 验收项 | 结论 | 关键数字 / 证据 |
|---|---|---|---|
| 1 | `dotnet build FloatingLyrics.sln -c Release` 与 `dotnet test FloatingLyrics.sln -c Debug` 全绿（仓库外/独立 worktree） | ✅ 通过 | Debug：Core 483/483、App 710/710，0 失败、0 跳过（共 1193）；Release：0 错误，仅 2 条既有 `WFO0003` 警告（§3） |
| 2 | 实机走查材质观感（标准与 0% 无回归；亚克力/磨砂可区分；0/50/100%；与描边/光晕/随机彩色/透明度/3D/视差叠加；译文行一致） | ⏳ 待用户在 Windows 桌面目测 | 不变量与接线已由测试锁定（§4.1–§4.4、§4.6）；目测步骤见 §7.1。本工单不启动 GUI、不代填目视结论 |
| 3 | 实机走查封面取色（单色/随机彩色、材质叠加、切歌首句、无封面回退、关闭恢复、停止清空、设置页禁用态与 1/5 只读色块、舞台真实/演示、预览模式） | ⏳ 待用户在 Windows 桌面目测 | 提取器、管线、UI 禁用态/色块/舞台与引擎门控由测试锁定（§4.1–§4.6）；真实 SMTC 封面字节流转按 spec 不新建单测接缝，由实机走查覆盖（§7.2） |
| 4 | 播放时私有工作集平均 ≤55MB、峰值 ≤60MB；评估 4MB 字形缓存命中，不达标在验收线内评估 6–8MB | ⏳ 待用户用新构建实测 | 本轮未启动 GUI、未实测；运行 `pwsh -File tools/measure-memory.ps1 -Minutes 10`（§7.3）。字形缓存预算未改（仍 4MB），缓存键增材质/强度后命中率会下降，评估口径见 §6.4 |
| 5 | 材质观感参数（不透明度曲线、颗粒、边缘高光）实机定稿并写入记录 | ⏳ 现阶段为实现的暂定取值，待目视确认后定稿 | §6 列出全部当前常量与调整位置；目视若需调参，按 §6.5 与 §8 处理 |
| 6 | 更新验收记录与 README（功能说明/设置项），文档术语与 `GLOSSARY.md` 一致；不改写/不关闭父 issue | ✅ 通过 | 更新 `README.md`、`CLAUDE.md`，新增本记录；`GLOSSARY.md` 逐条核对一致、无需改动（§5）；未触碰任何 issue |
| 7 | 无功能性源码/测试改动（纯文档/验收切片） | ✅ 通过 | 最终树相对 `2f1f0fa` 仅文档变更（§9） |

> 说明：结论为「⏳ 待用户…」的条目不是失败，而是按仓库先例留给桌面目测/内存实测的验收步骤；本记录不代填这些结果。

## 3. 构建与测试结果

在最终树（`2f1f0fa` + 本次文档提交）上经 helper 同步到 Windows worktree `gm-41` 后执行。

### 3.1 Debug 全量测试（`dotnet test FloatingLyrics.sln -c Debug --nologo`）

```
已通过! - 失败: 0，通过: 483，已跳过: 0，总计: 483，持续时间: 1 s - FloatingLyrics.Core.Tests.dll (net10.0)
已通过! - 失败: 0，通过: 710，已跳过: 0，总计: 710，持续时间: 9 s - FloatingLyrics.App.Tests.dll (net10.0)
```

- Core 483/483、App 710/710，0 失败、0 跳过，共 **1193** 条。
- 与上一基线对比：鼠标视差验收记录（#33）为 1060 条（Core 444 + App 616），本功能（#37–#40 + 评审修复）新增 133 条（Core +39、App +94）。
- 构建过程中仅输出 2 条既有 `WFO0003` 警告。

### 3.2 Release 构建（`dotnet build FloatingLyrics.sln -c Release --nologo`）

```
已成功生成。
    2 个警告
    0 个错误
```

- 0 错误；2 条警告均为既有 `WFO0003`（`app.manifest` 高 DPI 设置迁移到 `SetHighDpiMode`），属先例已知警告，与本功能无关。
- 产物：`FloatingLyrics.dll`（Release）、`FloatingLyrics.Probe.dll`、`FloatingLyrics.Core.dll`、测试程序集均生成成功。

## 4. 行为锁定（测试与代码取证）

以下为测试名或代码位置，均位于基线 `2f1f0fa`。

### 4.1 配置与恢复默认（`AppConfigTests`、`SettingsScopesTests`）

- 默认值：`Material = Standard`、`MaterialStrength = 0.5`（UI 50%）、`CoverTint = false`（`Defaults_UseStandardGlyphMaterialAtHalfStrength`、`Defaults_CoverTintIsOff`）。
- `Normalize()`：未定义枚举回退 Standard（`Normalize_FallsBackToStandardForUndefinedGlyphMaterial`）；强度钳制 `[0,1]`（`Normalize_ClampsMaterialStrengthToZeroOne`）；NaN 回退 0.5（`Normalize_NonFiniteMaterialStrength_FallsBackToHalf`）；磨砂被保留（`Normalize_KeepsFrostedGlyphMaterial`）；`CoverTint` 纯开关原样保留（`Normalize_KeepsCoverTintSwitch`）。
- `Clone()` 独立复制（`Clone_CopiesGlyphMaterialAndStrength`、`Clone_CopiesCoverTintIndependently`）。
- 旧 JSON 缺字段自然落默认（`LegacyJson_MissingGlyphMaterialFallsBackToStandardAtHalfStrength`、`LegacyJson_MissingCoverTintFallsBackToOff`）；枚举按名称、强度按值往返序列化（`GlyphMaterial_PersistsThroughConfigSerialization`、`CoverTint_PersistsThroughConfigSerialization`）。
- `SettingsScopes`：外观范围白名单与恢复默认覆盖新字段（`ResetAppearance_RestoresStandardMaterialAtHalfStrength`、`ResetAppearance_RestoresCoverTintOff`）。

### 4.2 字形材质烘焙（`GlyphBitmapCacheTests`，App.Tests）

| 关注点 | 测试 |
|---|---|
| 标准材质与强度 0% 逐字节等于材质前基线（亚克力/磨砂） | `StandardAndZeroStrengthAcrylic_MatchThePreMaterialBaseline`、`Frosted_AtZeroStrength_MatchesThePreMaterialBaseline` |
| 缓存键区分材质与强度 | `CacheKey_DistinguishesMaterialAndStrength` |
| 同输入确定性（亚克力/磨砂） | `Acrylic_IsDeterministicForTheSameTextAndStyle`、`Frosted_IsDeterministicForTheSameTextAndStyle` |
| 强度升高 → 填充平均不透明度下降 | `Acrylic_MeanFillAlpha_DecreasesAsStrengthRises`、`Frosted_MeanFillAlpha_DecreasesAsStrengthRises` |
| 预乘约束（每通道 ≤ 输出 alpha，强度 0/25/50/75/100%） | `Acrylic_KeepsEveryPixelPremultiplied`、`Frosted_KeepsEveryPixelPremultiplied` |
| 填充外像素（外侧描边与光晕）保持标准结果 | `Acrylic_LeavesPixelsOutsideTheFillUnchanged`、`Frosted_LeavesPixelsOutsideTheFillUnchanged` |
| 内侧描边不从半透明填充下透出 | `Acrylic_DoesNotLetTheOutlineBleedThroughTheTranslucentFill`、`Frosted_DoesNotLetTheOutlineBleedThroughTheTranslucentFill` |
| 深内部有颗粒（亚克力/磨砂） | `Acrylic_AddsGrainToTheDeepInterior`、`Frosted_AddsFineGrainToTheDeepInterior` |
| 亚克力内缘高光 + 外缘暗边 | `Acrylic_EdgeBandIsHighlightedAndOuterRimDarkened` |
| 亚克力与标准不同；磨砂与两者均不同；磨砂字心比同强度亚克力更透但轮廓更密实 | `Acrylic_DiffersFromStandard`、`Frosted_DiffersFromStandardAndAcrylicAtTheSameStrength`、`Frosted_ClearsTheCentreWhileKeepingACrisperContourThanAcrylic` |
| 与光晕连续（评审修复）：低强度接近标准；强度逐步削弱白热芯带 | `Material_AtLowStrength_StaysCloseToTheStandardBake`、`Material_StrengthDimsTheWhiteHotBandGradually` |

代码位置：`src/FloatingLyrics.App/Overlay/GlyphBitmapCache.cs`（烘焙入口 `Bake`、材质 pass 条件、`ApplyAcrylic`/`ApplyFrosted`/`CompositeMaterialFill`；缓存键 `Key(Text, Style)` 含 `GlyphStyle.Material/MaterialStrength`）。标准或强度 0 时整个材质 pass 被跳过，不分配额外缓冲；非零强度下也不改写填充覆盖以外的任何像素。

### 4.3 样式解析与行准备（`LineStyleFactoryTests`、`LinePreparationTests`）

- 材质与强度透传、默认值、钳制：`GlyphMaterial_DefaultsToStandardAtHalfStrength`、`GlyphMaterialAndStrength_PassThroughUnchanged`、`MaterialStrength_IsClampedToZeroOne`。
- 封面取色解析（`LineStyleFactory.Create(..., coverPalette)`）：
  - `CoverTint_SingleColor_UsesCoverPrimaryAndDisablesRandomColor`
  - `CoverTint_RandomColor_ReplacesThePaletteWithTheFiveCoverColours`
  - `CoverTint_RandomColor_PicksEveryLineFromTheCoverPaletteOnly`
  - `CoverTint_KeepsOutlineGlowAndMaterialUntouched`
  - `CoverTintOff_IgnoresTheCoverPaletteInBothModes`
  - `CoverTintOn_WithNullPalette_FallsBackToManualColours`
- 行准备（`LinePreparation.Plan(..., coverPalette)`，主行与译文行共用同一 `LineStyle`）：
  - `Plan_CarriesGlyphMaterialAndStrengthIntoTheStyle`
  - `Plan_BakesMainAndTranslationGlyphsWithTheMaterial`（Standard/Acrylic/Frosted 参数化）
  - `Plan_CoverTintSingleColor_BakesMainAndTranslationGlyphsWithTheCoverPrimary`
  - `Plan_CoverTintRandomColor_BakesEachUnitWithItsCoverPaletteColour`
  - `Plan_CoverTintOffOrMissingPalette_KeepsTheManualColourPathByteForByte`

### 4.4 封面调色板与管线（Core `CoverPaletteExtractorTests`/`CoverPaletteTests`；App `CoverPaletteServiceTests`/`CoverPixelDecoderTests`）

- 提取器（`src/FloatingLyrics.Core/Cover/CoverPaletteExtractor.cs`，纯 Core 算法）：
  - 5 个覆盖度不同的色区按覆盖度给出主色 + 4 辅助色（`Extract_FiveDistinctRegions_ReturnsOneColourPerRegionInCoverageOrder`）；重复相似区域先去重再补（`Extract_RepeatedSimilarRegion_IsDeduplicatedBeforeFillingVariants`）。
  - 少于 5 色用主色同色相变体补足（`Extract_FewerThanFiveColours_FillsWithReadableSameHueVariants`）；单色封面仍输出 5 色可区分（`Extract_SingleColourCover_StillReturnsFiveReadableDistinctColours`）。
  - 灰阶 / 黑白 / 极暗封面走可读中性明暗层次，不合成假色相（`Extract_GreyscaleCover_ReturnsNeutralLightnessScale`、`Extract_BlackOrWhiteCover_ReturnsReadableNeutralScale`、`Extract_VeryDarkCover_ReturnsNeutralScaleInsteadOfASyntheticHue`）。
  - 全色相、全灰阶扫描下 5 色始终可读且两两可区分（`Extract_AcrossTheHueWheel_AlwaysReturnsFiveReadableDistinctChromaticColours`、`Extract_AcrossGreyLevels_AlwaysReturnsReadableNeutralScale`）。
  - 透明像素忽略、全透明/空/非法输入返回 `null`、确定性、行主序 BGRA（`Extract_TransparentPixels_AreIgnored`、`Extract_AllTransparent_ReturnsNull`、`Extract_EmptyOrInvalidInput_ReturnsNull`、`Extract_IsDeterministicForIdenticalPixels`、`Extract_UsesRowMajorBgraOrder`）。
- 调色板值类型与演示调色板（`CoverPaletteTests`）：5 色可读且可区分、主色在首位、确定性常量（`#FF8A4C`、`#4CC9F0`、`#F25F8B`、`#8FD96A`、`#B28DFF`）、索引器与值相等、`#RRGGBB` 格式。
- 像素解码（`CoverPixelDecoderTests`，`src/FloatingLyrics.App/Cover/CoverPixelDecoder.cs`）：直通 alpha BGRA 行主序；大图短边封顶 96px；小图保持原尺寸；非法/空字节返回 `null`。任务栏小组件 `CoverDecode` 改为委托 `CoverPixelDecoder.DecodeBitmap`，共享同一 96px 上限（`CoverDecodeTests` 既有断言保持通过）。
- 管线服务（`CoverPaletteServiceTests`，`src/FloatingLyrics.App/Cover/CoverPaletteService.cs`）：真实封面图提取主色；非法字节/空数据安全返回 `null`；同曲目重复样本只解码提取一次；失败结果按曲目缓存；缺失字节不查缓存也不遮蔽后续封面；空曲目键返回 `null`；不同曲目各自调色板；缓存有界（容量 8）且 LRU 淘汰；后台线程调用安全。

### 4.5 设置面板、设置窗口与舞台

- `AppearancePanelTests`（新增 13 条）：材质选项为 标准/亚克力/磨砂 且默认 50%；选择材质写入配置并切换强度行启用、标准下禁用；磨砂写入与恢复默认；强度滑杆/数字框联动并钳制 0–100；外部重载刷新不写回；外观范围恢复默认回位；封面取色默认关并写入；开启后单色/调色板/自定义调色板全部禁用且模式提示被取色提示替代；关闭后恢复颜色模式启用规则；只读色块随颜色模式与演示调色板（1 个 / 5 个）；注入调色板并随其变化刷新；外部重载刷新封面取色控件与色块且不写回；恢复默认后封面取色关闭且手动控件恢复。
- `SettingsWindowTests`：`CoverTint_IsWiredToTheStageThroughAPaletteSource`（设置窗口把引擎的调色板源同时接入舞台与外观面板）。
- `StageRendererTests`（新增 5 条）：`BakedMaterial_RendersThroughTheSharedPathAndRebuildsOnConfigChange`（Standard/Acrylic/Frosted 参数化）；`CoverTint_RendersWithTheInjectedPaletteColours`；`CoverTint_DifferentPalettesRenderDifferentFrames_AndRebuildFollowsTheSource`；`CoverTintOff_IgnoresTheInjectedPalette`；`CoverTintWithoutPalette_FallsBackToTheDemoCoverPalette`。
- `StageViewTests`（新增 2 条）：`CoverPaletteSourceChanges_RebuildTheLiveStage_AndStopAfterDispose`、`SettingTheCoverPaletteSourceAfterTheRendererExists_IsLive`。

### 4.6 引擎调色板流转与评审修复（`LyricEngineCoverPaletteTests`，App.Tests）

`LyricEngine` 新增 internal 构造重载注入 `CoverPaletteService`（spec 允许的测试接缝，仅此一处），3 条 STA 测试：

- `TrackSwitchWithCover_KeepsThePreviousPaletteUntilTheNewOneResolves`：有封面的新曲在提取完成前保留上一份调色板（避免设置页色块/舞台闪演示色），解析完成后切换为新调色板并通知 overlay 与源；叠加的歌词加载会等调色板就绪后才上屏。
- `TrackWithoutCover_ClearsThePreviousPaletteAtOnce`：无封面新曲立即清空调色板。
- `RetriedLyricLoad_StillWaitsForTheTrackPaletteBeforeShowingItsFirstLine`：静默重试的歌词加载同样等待当前曲目调色板，首句不会先显示手动颜色或旧色。

代码位置：`src/FloatingLyrics.App/Engine/LyricEngine.cs`（`StartCoverPalette`、`ComputeCoverPaletteAsync`、`ApplyCoverPalette`、`LoadAsync` 中的 `paletteReady` 门控、`HandleNoPlayback` 清空）、`src/FloatingLyrics.App/Overlay/OverlayManager.cs`（`SetCoverPalette`：仅 `CoverTint` 开启且有可见行/预览时走 `RefreshStyle`；`Prepare` 透传 `_coverPalette`）、`src/FloatingLyrics.App/Preview/PreviewRunner.cs`（构造时 `SetCoverPalette(DemoCoverPalette.Default)`）。

### 4.7 未改动范围

- 相对 `2f1f0fa~5`（#37 之前）的改动仅涉及材质烘焙、封面取色管线、设置面板/舞台、配置与测试文件；任务栏仅 `Taskbar/CoverDecode.cs` 把解码实现抽到共享 `CoverPixelDecoder`（行为不变，`CoverDecodeTests` 通过）；托盘菜单、任务栏小组件外观、设置窗口自身主题无改动。
- 任务栏小组件、托盘菜单与设置界面在 `CoverTint` 开启时仍按原逻辑显示（只读色块与舞台属于「外观」面板的功能区，按 spec「不作为桌面歌词/舞台以外的生效范围」处理）。

## 5. 文档与领域模型一致性

| 文档 | 核对结论 |
|---|---|
| `GLOSSARY.md` | 7 个词条与实现逐项一致，本轮未改动：**字形材质**＝标准/亚克力/磨砂、只改字形自身观感、不采样/模糊桌面（`GlyphMaterial`，`GlyphBitmapCache` 只重写填充层）；**亚克力材质**＝半透明有色填充 + 细腻磨砂颗粒 + 内缘柔和高光 + 外缘暗边（`ApplyAcrylic`：`MaterialMinCoreAlpha`/`MaterialGrainAmplitude`/`MaterialHighlightMix`/`MaterialRimDarken`）；**磨砂材质**＝字心半透明、轮廓清晰、细颗粒与柔化过渡、不是整体虚化（`ApplyFrosted`：`FrostedMinCoreAlpha`/`FrostedContourAlpha`/`FrostedGrainAmplitude`/`FrostedHazeMix`）；**材质强度**＝0–100% 默认 50%、0 等同标准（测试锁定逐字节一致）、越高半透明/颗粒/边缘高光越显著、100% 字心可高度透明且无下限；**封面取色**＝独立开关、单色取主色、随机彩色取封面调色板、取不到回退手动颜色；**封面调色板**＝1 主色 + 4 辅助色的 5 色；**演示封面调色板**＝`DemoCoverPalette.Default`，用于舞台/色块/`--preview` 在无真实封面时的预览 |
| `docs/adr/0013-baked-glyph-materials-and-cover-tinting.md` | 与实现一致：烘焙模拟只改填充层、不采样桌面、不新增逐帧合成、强度无下限、封面取色仅作基础填充色、无封面/解码失败回退手动、描边不变、光晕跟随字色、按曲目缓存调色板、演示调色板回退、不足 5 色用主色同色系变体补足、设置页禁用编辑 + 只读 1/5 色块、4MB 缓存命中待实测再评估 6–8MB、液态玻璃本轮不做 |
| `README.md` | 新增两条功能条目（**字形材质**、**封面取色**）；「快速开始」第 3 步补充材质与封面取色；「已知限制」新增 2 条（烘焙模拟不做实时模糊/液态玻璃、100% 强度不保证可读性；封面取色仅用样本内 96px 缩略图且不重试拉取、生效范围不含任务栏/托盘/设置自身外观）。未宣称桌面采样、实时模糊、背景板或液态玻璃 |
| `CLAUDE.md` | 核心数据流新增「字形材质（烘焙，ADR-0013）」与「封面取色（ADR-0013）」两条关键点（烘焙 pass 条件、只改填充、合成规则、常量位置、调色板流转与门控、演示调色板回退、LRU 容量 8、96px 上限）；配置节补充 `Material`/`MaterialStrength`/`CoverTint` 与 `Clone()`/`Normalize()`/`SettingsScopes` 覆盖说明；测试约定补充 `LyricEngineCoverPaletteTests` 接缝与实机验收边界 |
| 设计记录 | 本功能未另落 `docs/superpowers/specs/` 设计文档，决策记录在 ADR-0013 与 issue #36；无需同步 |

## 6. 材质观感参数现状（暂定值，待实机目视定稿）

以下为基线 `2f1f0fa` 实现中的全部取值。ADR-0013 把不透明度曲线、颗粒强度与边缘高光幅度列为「实机对照观感调参项」，故这些值在用户目视确认前沿用实现默认。

### 6.1 亚克力（`GlyphBitmapCache`）

| 常量 | 值 | 含义 |
|---|---|---|
| `MaterialMinCoreAlpha` | 0.12 | 100% 强度时填充中心（满覆盖）alpha；`coreAlpha = 1 − (1 − 0.12) × strength` |
| `MaterialGrainAmplitude` | 0.16 | 满强度零均值颗粒幅度（线性 × 强度，只调制 alpha，色相由填充色决定） |
| `MaterialEdgeBandFraction` | 0.05 | 内缘高光/外缘暗边带的高斯带宽（× 字号，σ 取 /3，经 `GaussianBlur(fillCoverage)`） |
| `MaterialHighlightMix` | 0.38 | 高光峰值向白混合比例（× 强度） |
| `MaterialRimDarken` | 0.45 | 外缘暗边压暗比例（× 强度） |

带内曲线：`highlight = SmoothStep(0.60, 0.80, band) × (1 − SmoothStep(0.88, 0.97, band))`；`rim = (1 − SmoothStep(0.70, 1.0, band)) × rimDarken`。

### 6.2 磨砂（`GlyphBitmapCache`）

| 常量 | 值 | 含义 |
|---|---|---|
| `FrostedMinCoreAlpha` | 0.06 | 100% 强度时字心（低 `band`）alpha；`coreAlpha = 1 − (1 − 0.06) × strength` |
| `FrostedContourAlpha` | 0.78 | 100% 强度时轮廓 alpha；`contourAlpha = 1 − (1 − 0.78) × strength` |
| `FrostedTransitionFraction` | 0.06 | 轮廓→字心柔化过渡带宽度（× 字号，比亚克力带更宽更柔） |
| `FrostedGrainAmplitude` | 0.08 | 满强度细颗粒幅度（比亚克力更细） |
| `FrostedHazeMix` | 0.12 | 满强度柔和白雾混合（向轮廓略增厚，无高光峰、无暗边） |
| `FrostedSeedSalt` | `0x9E3779B9` | 折入颗粒种子，使同文本/同式样下磨砂颗粒与亚克力不同 |

带内曲线：`contour = 1 − SmoothStep(0.55, 0.90, band)`；`mist = haze × (0.5 + 0.5 × contour)`。

### 6.3 共享合成规则与封面取色常量

- 共享材质合成（`CompositeMaterialFill`）：填充覆盖像素（`fillCoverage > 0`）内，材质填充先与「仅位于填充外的描边份额」（`stroke × (1 − fillCoverage)`）合成，再按强度与标准（含光晕）像素线性混合（`1 − strength` / `strength`）；`fillCoverage ≤ 0` 的像素逐字节保持标准结果。颗粒种子 `MaterialSeed(text, style)` = FNV-1a(文本、字色 RGBA、字号、DpiScale、字体族) ^（磨砂再加盐）。
- 封面取色提取常量（`CoverPaletteExtractor`）：`MinOpaqueAlpha = 128`（透明忽略阈值）；带色相可读带 L 0.60–0.82、C 0.12–0.26；`NeutralChromaThreshold = 0.05`；中性灰可读带 L 0.58–0.86；候选最小感知距离 `CandidateMinDistance = 0.10`、中性候选 `NeutralCandidateMinDistance = 0.06`；OKLab 量化网格 16（L）×16（a）×16（b）；变体网格 `VariantSteps = 25` × `VariantChromaSteps = 16`。
- 缓存与解码：`CoverPaletteService.CacheCapacity = 8`（按曲目指纹 LRU）；`CoverPixelDecoder.MaxDecodePixels = 96`（短边封顶，与任务栏小组件共享）。

### 6.4 4MB 字形缓存与内存评估口径

- `GlyphBitmapCache.DefaultBudgetBytes` 仍为 4MB（未改动，符合 spec「不达标再在验收线内评估 6–8MB」）。缓存键 = 文本 + 完整 `GlyphStyle`（颜色、字号、字重、字体、描边、光晕、DPI、材质、强度）；材质与封面取色会按「字 × 颜色 × 材质 × 强度」分裂条目，单键复用率低于纯色基线，命中率预计下降、烘焙次数上升（烘焙在 UI 线程、按需一次/字形/键）。
- 新增常驻内存为常量级：调色板缓存最多 8 条（每条 1 个曲目指纹字符串 + 5 个 RGB 颜色）；封面字节复用 `PlaybackSample.CoverBytes`，不新增网络请求；像素解码缓冲为短边 ≤96px 的 BGRA（1:1 封面约 96×96×4 ≈ 36KB，宽幅图按短边上限等比放大），提取后即释放，不入缓存。
- 评估结论（是否将 4MB 提升到 6–8MB）以 §7.3 实测为准；若实测超线且排查指向字形缓存换入/换出，可先在 6–8MB 内试调并记录对比数据。

### 6.5 定稿口径

- 以上取值为 #37/#39/#40 实现默认（暂定）。用户目视确认即视为定稿；若需调整，属 follow-up：只改 `GlyphBitmapCache` / `CoverPaletteExtractor` 顶部常量，同步复核 `GlyphBitmapCacheTests` 中依赖具体阈值的断言（测试只断言不变量，无像素快照，但个别幅度断言可能随常量重标），重跑全量测试后把最终取值与本记录 §6 一并更新。

## 7. 待用户完成的桌面目测与内存实测步骤

自动化环节按惯例未启动新 GUI、未修改 `%APPDATA%\FloatingLyrics\config.json` 与桌面上运行的既有实例。新构建默认沿用同一份用户配置；旧配置缺少新字段时自动落默认值（材质＝标准、强度＝50%、封面取色＝关），因此升级后默认观感与旧版一致。若想完全保留现有配置，可先备份 `%APPDATA%\FloatingLyrics\config.json`。

### 7.0 运行新构建（不覆盖既有 exe）

在 Windows 桌面上任选其一（均不改动用户桌面上的旧 `FloatingLyrics.exe`）：

1. 直接从集成工作树运行（不产出独立 exe）：
   ```powershell
   cd C:\Users\11355\Documents\MyPorjects\FloatingLyrics\.claude\worktrees\gm-41
   dotnet run --project src\FloatingLyrics.App\FloatingLyrics.App.csproj -c Release
   ```
   注意：该 worktree 由自动化 helper 同步（`git reset --hard`），仅用于运行，勿在其中保存手工修改。
2. 或发布到仓库外的普通目录后运行（若仓库目录带 Low 完整性标签，见 `CLAUDE.md`「已知边界」）：
   ```powershell
   dotnet publish src\FloatingLyrics.App\FloatingLyrics.App.csproj -c Release -r win-x64 --self-contained true `
     -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=false -p:IncludeNativeLibrariesForSelfExtract=true `
     -o C:\Users\11355\Documents\fl-acceptance\glyph-material
   C:\Users\11355\Documents\fl-acceptance\glyph-material\FloatingLyrics.exe
   ```

### 7.1 材质观感走查（§2 #2、#5）

1. 托盘 → 打开设置 → 外观；在「颜色」下方的「材质」分组确认：材质类型下拉为 标准/亚克力/磨砂，材质强度滑杆 + 数值框为 0–100（默认 50）。
2. 材质选「标准」：强度行禁用并变淡；桌面歌词与升级前逐像素观感一致（标准与 0% 同一路径）。
3. 依次选「亚克力」「磨砂」，各在强度 0%、50%、100% 对照：
   - 0%：与标准观感相同（无回归）。
   - 50%（默认）：亚克力为半透明有色哑光填充、细颗粒、内缘柔和高光、外缘暗边；磨砂字心明显更透、轮廓仍清晰、细颗粒 + 柔化过渡；两者应明显可区分，且不是把整个字虚化。
   - 100%：字心高度透明、颗粒与边缘效果最显著；确认这是预期（无硬性可读性下限），可改用描边/光晕/调低强度找回可读性。
4. 叠加既有外观项逐项确认无冲突：描边开/关（内侧描边不得从半透明填充下透出）、光晕开/关（轮廓外光晕与外侧描边保持原样，光晕颜色仍跟随最终字色；低强度时白热芯应平滑过渡到材质，不出现突变）、随机彩色（逐字颜色与材质叠加）、整体透明度、字号随机、3D 透视与鼠标视差、入场/退场动画。
5. 打开译文副行（歌词文本 → 翻译副行）：确认译文行与主行使用相同材质与基础色规则。
6. 切换到「标准」或把强度拉到 0%，确认恢复原观感；结束前记录你认可的强度档位与（若需调参的）观感问题。

### 7.2 封面取色走查（§2 #3）

1. 设置 → 外观 → 颜色：确认新增「封面取色」开关默认关闭；关闭时颜色模式、单色、调色板与自定义调色板的启用规则与升级前一致。
2. 开启「封面取色」：单色色值行、调色板行与自定义调色板编辑区均禁用并变淡，显示提示「已开启封面取色，手动单色、调色板与自定义调色板暂不生效」；出现「取色色块」行。
3. 无播放或当前曲目无封面时：单色模式显示 1 个色块、随机彩色模式显示 5 个色块，均为内置演示封面调色板（`#FF8A4C`、`#4CC9F0`、`#F25F8B`、`#8FD96A`、`#B28DFF`）；设置页舞台在封面取色开启时用演示调色板预览材质/取色效果。
4. 播放一首有封面的歌（网易云）：色块应切换为该曲目的真实封面取色（主色 + 4 辅助色，色块悬停显示 `#RRGGBB`，色块只读不可编辑）；桌面歌词在单色模式下全部使用主色，在随机彩色模式下逐字从 5 色封面调色板取色；切换颜色模式时色块数量在 1 与 5 之间切换。
5. 切歌：新歌第一句可见歌词即使用新封面取色，不应先闪旧色或手动色；播放中设置页色块与舞台跟随新曲目更新（有封面的新曲在解析完成前保留上一份颜色，不闪演示色）。
6. 材质叠加：封面取色开启时分别搭配亚克力/磨砂与强度 0/50/100%，确认为封面颜色着色的材质。
7. 无封面/异常封面回退：播放一首没有封面（或封面读取/解码失败）的曲目，确认回退到原有手动单色/调色板颜色，不出现空白字或异常颜色；再播回有封面的歌应恢复取色。
8. 关闭「封面取色」：此前设置的单色、调色板、自定义调色板原样恢复生效；色块行隐藏；描边颜色全程不受封面取色影响（由「描边颜色」单独控制）。
9. 停止播放（关闭播放器或停止播放）：封面取色状态清空，不再残留上一首颜色；设置页色块回到演示调色板。
10. 预览模式（无真实播放）：`--preview` 使用隔离的临时配置 `%TEMP%\FloatingLyrics\preview-config.json`（不读写 `%APPDATA%` 用户配置）并循环播放示例歌词 20 秒。如需在预览中看到封面取色，可先在该临时文件写入如下最小配置（camelCase 属性与枚举名；不存在时预览按默认配置运行）：
    ```json
    { "appearance": { "material": "acrylic", "materialStrength": 0.5, "coverTint": true, "colorMode": "randomColor" } }
    ```
    然后执行 `dotnet run --project src\FloatingLyrics.App\FloatingLyrics.App.csproj -c Release -- --preview`：封面取色开启时预览歌词应使用内置演示封面调色板（1 主色 + 4 辅助色）着色于亚克力材质；删除该临时文件即恢复默认预览。
11. 任务栏小组件、托盘菜单与设置窗口自身外观不因本功能变化（小组件封面/按钮、托盘菜单、设置窗口配色与升级前一致）。

### 7.3 内存实测（§2 #4）

1. 用 §7.0 的新构建正常播放（网易云播放、歌词可见、建议覆盖有封面曲目并开启封面取色 + 亚克力/磨砂各一段；关闭设置窗口后开始采样，符合验收线口径「关闭设置页后」）。
2. 在新构建仍在运行时执行：
   ```powershell
   pwsh -File tools\measure-memory.ps1 -Minutes 10
   ```
3. 读取输出中 `Task Manager private WS` 的 `avg` 与 `max`：验收线为 **avg ≤ 55 MB、max（峰值）≤ 60 MB**。CSV 默认写到仓库下 `artifacts\memory-FloatingLyrics-<时间戳>.csv`。
   - 注：脚本末尾自带的 `Gate:` 行仍按旧口径 100MB 判定（脚本内注释与阈值未随 2026-12 内存验收线更新），以 `CLAUDE.md` 规定的 55/60MB 为准。
4. 记录采样时长、场景（是否开材质/封面取色/随机彩色）、avg/max 与 `CPU ms/s`；如超线，记录是「常态（标准材质、封面取色关）」还是「材质/取色组合」超线，并评估 §6.4 的 4MB → 6/8MB 或材质常量调整。

## 8. 备注、遗留与风险

- **未执行项**：桌面目测（§7.1、§7.2）与内存实测（§7.3）按自动化边界留给用户；本记录不代填结果。
- **材质参数定稿**：§6 为暂定值；目视后若需微调，按 §6.5 以 follow-up 处理并回写 §6 与 §2 #5。
- **缓存命中**：字形缓存预算维持 4MB；材质/强度进入缓存键会降低命中率，是否扩容取决于 §7.3 实测（ADR-0013 已记录评估上限 6–8MB）。
- **封面首次读取失败**：`SmtcSessionHub` 将某曲目封面读取结果（含 `null`）缓存在容量 4 的 LRU 中，引擎只在切歌时解析一次调色板；同一曲目首轮读取失败后即使后续封面可读，本次播放内也不会重试（与 spec「不为无封面曲目重试或二次拉取封面」一致），切歌或重播后恢复。属已知行为，非缺陷。
- **切歌颜色过渡**：spec 明确不做换歌颜色过渡动画；新歌首句直接以新调色板烘焙（由 `paletteReady` 门控保证）。
- **光晕与材质连续性**：评审修复后材质填充按强度叠加在标准（含光晕）像素上；强度从 0 到极小正值不再出现白热芯带跳变（`Material_AtLowStrength_StaysCloseToTheStandardBake`、`Material_StrengthDimsTheWhiteHotBandGradually` 锁定）。
- **脚本注释偏差**：`tools/measure-memory.ps1` 头部注释与末尾 Gate 行仍是旧的 100MB 口径，与本功能无关，本工单未改动脚本（纯文档切片）；以 `CLAUDE.md` 的 55/60MB 为准。
- **无代码改动**：本工单未修改任何功能性源码/测试；`GLOSSARY.md` 核对一致未改；ADR-0013 未改。

## 9. 复现步骤

1. 在 `ticket/41-acceptance` 分支（基于 `feat/glyph-material-cover-tint` tip `2f1f0fa`）确认仅文档变更：`git diff --stat 2f1f0fa..HEAD` 应只含 `README.md`、`CLAUDE.md`、`docs/acceptance/2027-01-02-glyph-material-cover-tint.md`。
2. 同步到 Windows worktree 并跑全量测试：`bin/win-sync.sh <wt/t41> gm-41`（等价 `dotnet test FloatingLyrics.sln -c Debug --nologo`），预期 Core 483 / App 710，0 失败、0 跳过。
3. Release 构建：`bin/win-sync.sh <wt/t41> gm-41 --build`（等价 `dotnet build FloatingLyrics.sln -c Release --nologo`），预期 0 错误、2 条 `WFO0003`。
4. 用户按 §7.0 运行新构建，完成 §7.1、§7.2 目测与 §7.3 内存实测，把结果补入本记录 §2 对应行（及 §6.5 若调参）。
