# 票 #26 验收记录：新高斯字形光晕样张重出、验收记录更新与 Windows 实机验收

- 验收日期：2027-01-01（UTC+8，约 18:55–19:05 本地时间）
- 分支：`ticket/26-samples-acceptance`，验收基线 = 集成分支 `feat/gaussian-glyph-glow` tip `2116e90`（merge: 字形光晕改为真高斯多级衰减并局部化白热芯 (#25)）
- 对应 spec：`docs/superpowers/specs/2027-01-01-glyph-glow-and-menu-design.md`；实现工单：#25（两级真高斯光晕 + 局部白热芯）；本验收工单：#26（样张重出、记录更新、Windows 实机验收、发布物准备）
- 验收人：自动化 implementer 子代理（Windows 实机构建/全量测试 + 离线烘焙像素取证 + Release 发布物准备）
- 沿用说明：菜单/设置面板/配置链路取证来自 #24 实机验收记录（本轮代码未改动这些链路，结论沿用 §6、§7）；光晕部分已按 #25 的新高斯实现全部重出，旧单次盒式模糊的样张与结论已从附件与本记录中移除（见 §5）。

## 1. 验收环境

| 项 | 值 |
|---|---|
| 主机 | Windows 11 专业版，10.0.26300；登录用户 `11355`；ssh 别名 `win-powershell`（PowerShell 5.1；采样脚本用 pwsh 7） |
| .NET SDK | 10.0.405（Windows 上 `dotnet`；macOS 本机无 SDK，所有 dotnet 操作经 ssh 到 Windows） |
| 仓库根（Windows） | `C:\Users\11355\Documents\MyPorjects\FloatingLyrics`（目录名拼写 `MyPorjects`） |
| 验收 worktree | `.superpowers\worktrees\t26-samples-acceptance`（分支 `ticket/26-samples-acceptance`，tip `362a764`，merge 基线 `2116e90`） |
| 验收产物目录 | `.superpowers\acceptance\`（gitignore 内，不进仓库；证据已回收到本目录 `attachments/2027-01-01/`） |
| 被测发布 exe | `.superpowers\acceptance\publish\FloatingLyrics.exe`（单文件自包含 Release，win-x64，版本 2.4.0） |
| exe 大小 | 202,148,315 字节（约 192.8 MiB）；同目录另有 `FloatingLyrics.Core.pdb`（57,888 B）、`FloatingLyrics.pdb`（201,388 B），仅符号文件 |
| exe SHA256 | `1B0139E8E974E9CC1B2DBA8400A656342E1EE5C40CE0C697F6DAAB3D98707286` |
| 用户数据目录 | `%APPDATA%\FloatingLyrics`（本轮未启动 GUI、未读写用户配置；历史备份/还原记录见 #24 验收记录 §9） |

> 本轮按工作手册约束：不启动 GUI 进程、不碰 `%APPDATA%`、不改 ACL、不越出仓库目录；最终桌面目视验收由 Main 启动发布物后由用户在桌面完成（见 §8.3）。

## 2. 验收结论总表（对应票面 AC）

| # | 验收项 | 结论 | 关键数字 / 证据 |
|---|---|---|---|
| 1 | 离线探针以新实现重新烘焙多强度（0 / 25 / 50 / 100%）多字色样张 PNG 与像素统计并纳入验收附件 | ✅ 通过 | 4 张高斯样张 PNG + 逐字形统计 CSV + 衰减距离剖面 CSV（§5.1、§5.2）；旧盒式样张/统计已删除 |
| 2 | 验收记录不再保留旧单次盒式模糊结论，如实记录新高斯光晕的可见扩散半径、平滑衰减与局部白热芯取证 | ✅ 通过 | §5：理论半径口径（45%/30%/22.5%，单测锁定）、≥8 阈值实测尾部、单调衰减剖面、白热芯/描边保色统计 |
| 3 | `GLOSSARY.md`、ADR-0012 与设计定案文档和最终实现一致（45%/30% 口径、光晕衰减、局部白热芯） | ✅ 通过 | §3：术语、ADR、设计文档与 `GlyphBitmapCache` 常量/逻辑逐项核对一致，仅状态行做最小修正 |
| 4 | Windows 实机 `dotnet build FloatingLyrics.sln -c Release` 与 `dotnet test FloatingLyrics.sln -c Debug` 全绿 | ✅ 通过 | Release：0 错误、2 条既有 WFO0003 警告；Debug：Core 399/399、App 550/550，0 失败、0 跳过（共 949）（§4） |
| 5 | 启动最新构建供用户在 Windows 桌面目视验收光晕圆润度、过渡柔和度与白热芯 | ⚠️ 发布物已备，桌面目视交由 Main/用户 | 最新 Release exe 已发布到 `.superpowers\acceptance\publish\`（§8.1）；本工单不启动 GUI，桌面目视由 Main 启动后用户在桌面完成（§8.3） |

## 3. 领域文档一致性核对

### 3.1 已入库文档

| 文档 | 路径 | 与实现核对结论 |
|---|---|---|
| 术语表 | `GLOSSARY.md` | 「字形光晕」「光晕衰减」「光晕强度」「任务栏小组件」「任务栏小组件开关」词条在库；光晕强度 100%≈45% 字号、50%≈30%、随字号等比缩放、默认 0.5，与 `GlyphBitmapCache.HaloRadius` 一致 |
| ADR | `docs/adr/0012-baked-multilayer-glyph-glow.md` | 两级真高斯叠加、贴边热线 + 大半径柔光、局部内缘白热芯（5–8% 字宽窄带）、描边保色、外圈柔光跟字色、删除 `Animation.ColorGlow`、默认 0.5、4MB 字形缓存预算等描述与代码一致；「单次盒式模糊已弃用」作为 Considered Option 保留 |
| 设计定案 | `docs/superpowers/specs/2027-01-01-glyph-glow-and-menu-design.md` | 视觉目标、实现路线、菜单结构、验收口径与 #20–#26 实现一致；状态行由旧轮次标注最小修正为「已实施（高斯返工轮 #25 合入集成分支；实机验收记录见本文件）」 |

### 3.2 代码侧一致性核对（离线）

- 光晕半径：`GlyphBitmapCache.HaloRadius = fontSize × 0.45 × √strength`（`HaloRadiusFraction = 0.45`，强度钳制 `[0,1]`）；100% = 45% 字号，50% = 0.45×√0.5 ≈ 0.318（文档口径「约 30%」），25% = 0.45×√0.25 = 0.225，0 = 0。与单测 `HaloRadius_IsFortyFivePercentOfFontSizeAtFullStrength`、`HaloRadius_AtHalfStrength_IsAboutThirtyPercentOfFontSize`、`HaloRadius_IsZeroWhenGlowIsOff`、`HaloRadius_ScalesProportionallyWithFontSize` 锁定一致。
- 两级高斯：`GaussianBlur` 为可分离高斯核，截断在 3σ（`SigmaExtent = 3.0`），边界复制采样；贴边热线层 `HotRadiusFraction = 0.09`、大半径柔光层 `HaloRadiusFraction = 0.45`，加色份额 `RimShare = 0.6` / `HaloShare = 0.4`，与 ADR「贴边小半径高亮热线 + 大半径柔和光晕」一致。
- 局部白热芯：`InnerBandFraction = 0.065`（6.5%，落在 ADR 5–8% 区间）；以填充-only 遮罩测量内缘窄带，smoothstep 向字心回原字色；描边笔画按颜色容差判定并保持原色，不被洗白。
- 配置：`Appearance.GlowStrength` 默认 0.5，`Normalize()` 钳制 `[0,1]`；`Animation.ColorGlow` 字段已删除，旧 JSON `colorGlow` 按未知字段忽略（沿用 #24 取证与 `AppConfigTests`）。
- 字形缓存预算：`GlyphBitmapCache.DefaultBudgetBytes = 4MB`，与 ADR-0012 一致。
- 历史 `docs/superpowers/plans/`、早期 spec 中出现的旧光晕表述为实施前历史记录，按惯例保留未改。

## 4. 构建与测试结果

### 4.1 Debug 全量测试（`dotnet test FloatingLyrics.sln -c Debug --nologo -v:minimal`）

附件：`attachments/2027-01-01/test-debug-t26.txt`

```
已通过! - 失败: 0，通过: 399，已跳过: 0，总计: 399，持续时间: 1 s - FloatingLyrics.Core.Tests.dll (net10.0)
已通过! - 失败: 0，通过: 550，已跳过: 0，总计: 550，持续时间: 5 s - FloatingLyrics.App.Tests.dll (net10.0)
```

- Core：399/399；App：550/550；0 失败、0 跳过，共 949。

### 4.2 Release 构建（`dotnet build FloatingLyrics.sln -c Release --nologo`）

附件：`attachments/2027-01-01/build-release-t26.txt`

```
已成功生成。
    2 个警告
    0 个错误
```

- 0 错误；2 条警告均为既有 `WFO0003`（app.manifest 高 DPI 设置迁移到 `SetHighDpiMode`），与本轮功能无关，同先例已知警告。

### 4.3 定向覆盖的关键用例（光晕）

| 关注点 | 测试类 / 方法 |
|---|---|
| 强度 0 时轮廓外无残留像素 | `GlyphBitmapCacheTests.GlowStrength_Zero_LeavesNoPixelsOutsideTheGlyph` |
| 外圈光晕保持字色（红/蓝字形） | `GlyphBitmapCacheTests.GlowStrength_Positive_BakesOuterHaloInTheGlyphHue` |
| 强度越大辉光越远且外圈更亮 | `GlyphBitmapCacheTests.GlowStrength_Higher_ExpandsTheHaloFartherOutAndMakesItBrighter` |
| 半径口径：100% = 45%、50% ≈ 30%、0 关闭、随字号等比翻倍 | `HaloRadius_IsFortyFivePercentOfFontSizeAtFullStrength`、`HaloRadius_AtHalfStrength_IsAboutThirtyPercentOfFontSize`、`HaloRadius_IsZeroWhenGlowIsOff`、`HaloRadius_ScalesProportionallyWithFontSize` |
| 光晕留白撑大位图 | `GlyphBitmapCacheTests.GlowPadding_GrowsTheBitmapDimensions` |
| 外圈 alpha 连续衰减、边框保留弱尾 | `HaloAlpha_DecaysContinuouslyAwayFromTheGlyph`、`HaloTail_StaysFaintAtTheBitmapBorder` |
| 白热芯：内缘窄带提亮、字心保留原色、深色填充仍提亮且描边保持深色 | `WhiteHotCore_BrightensTheInnerEdgeBandTowardWhite`、`WhiteHotCore_LeavesDeepInteriorAtTheOriginalFillColor`、`WhiteHotCore_BrightensDarkFill_WhileKeepingOutlineStrokeDark` |
| 开/关光晕不改变字形步进宽度 | `LineLayoutTests.GlowStrength_DoesNotChangeGlyphAdvanceWidths` |
| 随机彩色按调色板逐字取色、强度独立透传 | `LineStyleFactoryTests.RandomColor_EnablesPerGlyphPaletteColor`、`SingleColor_UsesConfiguredColorAndNoRandomColor`、`GlowStrength_PassesThroughUnchanged` |

## 5. 光晕观感与渲染取证（离线烘焙，新高斯实现）

### 5.1 取证方式

仓库内既有 `tools/FloatingLyrics.RenderProbe` 字形为自绘、不走产品 `GlyphBitmapCache`，不能代表光晕。本轮复用一次性离线控制台探针（Windows 侧 `.superpowers/acceptance/glow-probe/`，未进仓库），直接引用 `FloatingLyrics.App` 项目、调用产品同一 `GlyphBitmapCache` 烘焙字形。

- 烘焙参数：字号 28px、DpiScale 2、黑色描边 2px、微软雅黑 SemiBold；6 个逐字彩色字形「你笑着说把爱」（`#FF4040` / `#4884FF` / `#40E080` / `#FFD840` / `#C460FF` / `#FF78C8`）。
- 强度档位：`0.00`（对照）、`0.25`、`0.50`、`1.00`；逐档各烤一组，合成到深色画布（`#101010`）输出 PNG。
- 附件样张：
  - `glow-line-gaussian-strength00.png`（0% 对照：仅描边，无辉光层）
  - `glow-line-gaussian-strength25.png`（25%）
  - `glow-line-gaussian-strength50.png`（50%，默认档）
  - `glow-line-gaussian-strength100.png`（100%）
- 统计附件：`glow-stats-gaussian.csv`（逐字形、逐强度像素统计）、`glow-falloff-profile-gaussian.csv`（按距字框边界距离分档的 pooled alpha 剖面）。
- 统计口径：实心核取 alpha ≥128 的包围盒；辉光像素分两档阈值记录——`a32`（alpha ≥32，主证据）与 `a8`（alpha ≥8，捕捉弱尾）；半径为到实心核包围盒边界的欧氏距离，换算回 DIP 后除以字号；边框像素取位图 1px 边框行/列的最大 alpha；白热芯统计对象为 alpha ≥200 的实心像素，描边像素按近黑色容差单列。

### 5.2 扩散半径口径

代码定义的光晕半径（单位测试锁定，见 §3.2）：

| 强度 | 理论半径（字号占比） | 理论半径（28px，DPI 2） |
|---|---|---|
| 100% | 0.45 × 1.00 = **45%** | 12.6 DIP ≈ 25.2 px |
| 50% | 0.45 × √0.5 ≈ **0.318（文档口径约 30%）** | 8.9 DIP ≈ 17.8 px |
| 25% | 0.45 × √0.25 = **22.5%** | 6.3 DIP ≈ 12.6 px |
| 0% | 0（关闭） | 0 |

离线探针实测（≥8 阈值可见尾部，28px / DPI 2 / 黑描边 2px）：

| 强度 | 实测尾部最大半径（px，a8） | 换算 DIP | 占字号比（a8） | a32 阈值最大半径（px） |
|---|---|---|---|---|
| 100% | 10–11 | 5.0–5.5 | 0.179–0.196 | 3–4 |
| 50% | 5–6 | 2.5–3.0 | 0.089–0.107 | 1 |
| 25% | 2 | 1.0 | 0.036 | 0 |
| 0% | 1（描边抗锯齿 fringe） | 0.5 | 0.018 | 1 |

> 口径说明：45%/30% 是高斯核 3σ 的设计半径（核截止范围，单测锁定）；≥8 阈值捕捉的是人眼可辨的可见尾部，高斯在 3σ 处质量已衰减到约 1.1%，弱尾在到达 3σ 前就跌破阈值，因此实测可见半径短于核截止半径属预期，不构成口径偏差。单测 `HaloTail_StaysFaintAtTheBitmapBorder` 保证边框处只保留弱尾、无辉光被裁切。

### 5.3 逐字形统计（摘要，100% 强度）

| 字 | 字色 | 位图 w×h | 辉光像素 a32 / a8 | 主导通道 | 通道跟随字色 | 边框最大 alpha | 衰减单调 | 描边像素 | 描边保色 | 填充提亮占比 | 字心保留原色占比 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 你 | `#FF4040` | 120×138 | 260 / 1778 | R | 100.0% | 0 | yes | 1338 | 100.0% | 28.3% | 65.0% |
| 笑 | `#4884FF` | 120×138 | 222 / 1927 | B | 100.0% | 0 | yes | 1371 | 100.0% | 15.9% | 64.3% |
| 着 | `#40E080` | 120×138 | 337 / 1987 | G | 100.0% | 0 | yes | 1294 | 100.0% | 26.6% | 64.4% |
| 说 | `#FFD840` | 120×138 | 193 / 1870 | R | 100.0% | 0 | yes | 1426 | 100.0% | 11.7% | 68.4% |
| 把 | `#C460FF` | 120×138 | 414 / 2248 | B | 100.0% | 0 | yes | 1354 | 100.0% | 5.1% | 71.4% |
| 爱 | `#FF78C8` | 120×138 | 382 / 2228 | R | 100.0% | 0 | yes | 1298 | 100.0% | 3.3% | 67.9% |

- 50% 强度：辉光 a32 像素 17–52、a8 505–800；通道跟随字色 100.0%；边框最大 alpha 0；衰减单调 yes；描边保色 100.0%；填充提亮 0.8–4.4%，字心保留原色 66.9–73.8%。
- 25% 强度：a32 辉光像素 0，a8 51–142；边框 alpha 0；衰减单调 yes；描边保色 100.0%；填充提亮 0%。
- 0% 对照：a32 1–26、a8 2–29，均为描边抗锯齿 fringe；填充提亮 0%；描边保色 100.0%；2 个字形边框 fringe alpha 116/124（复杂汉字描边贴近位图框，属描边 fringe，非辉光裁切；与 `GlowStrength_Zero_LeavesNoPixelsOutsideTheGlyph` 的 ≤16 边框断言针对拉丁字形不冲突）。

### 5.4 平滑衰减剖面（pooled ≥8 像素，按距字框边界距离分档）

| 强度 | 0–2 DIP：均值 α（n） | 2–4 DIP：均值 α（n） | 4–6 DIP：均值 α（n） | ≥6 DIP |
|---|---|---|---|---|
| 0.00 | 38.9（94，描边 fringe） | — | — | — |
| 0.25 | 12.5（584） | — | — | — |
| 0.50 | 15.6（3054） | 9.4（725） | — | — |
| 1.00 | 32.0（4560） | 16.1（5295） | 10.2（2183） | — |

- 同一档内 alpha 均值随距离单调下降（100%：32.0 → 16.1 → 10.2），未出现尾部回弹；逐字形中心行/列向外扫描 `falloff_monotonic` 全部 yes（§5.3）。
- 剖面只统计 ≥8 阈值像素；跌破阈值的弱尾不显示在表内，边框处保留极淡连续尾部（`HaloTail_StaysFaintAtTheBitmapBorder` 锁定）。

### 5.5 色相跟随字色

- 50% 与 100% 强度下，全部 6 个字形辉光像素的主导通道与该字字色主导通道一致（`matches_color_pct_a32 = 100.0%`）；外圈柔光使用字自身颜色（加色累积，未拉向白色）。
- 随机彩色模式由 `LineStyleFactory` / `LineLayoutBuilder.GetUnitColor` 逐字取调色板色，每个字形用自身颜色烘焙，辉光跟随字色；翻译副行经同一 `cache.Get(...)` 与同一 `GlowStrength`（沿用 #24 链路取证）。

### 5.6 局部白热芯与描边保色

- 白热芯为紧贴填充轮廓内侧的窄带（`InnerBandFraction = 6.5%` 字宽），smoothstep 向字心回原字色：100% 强度下填充像素中仅 3.3–28.3% 被提亮向白，64.3–71.4% 的填充像素仍保留原字色（±14 容差内）；0% 强度填充提亮为 0%。
- 描边笔画按近黑色容差单列判定，各强度描边保色 100.0%，未被洗白；深色填充的提亮与描边保色另由单测 `WhiteHotCore_BrightensDarkFill_WhileKeepingOutlineStrokeDark` 覆盖。

### 5.7 位图边缘无裁切

- 正强度（25/50/100%）下位图 1px 边框最大 alpha 全部为 0；光晕留白计入字形位图（`ComputePadding = ceil(haloRadius + outlineThickness + 1)` DIP），位图随半径增大，辉光不在边缘被切断；字形步进宽度不变（`LineLayoutTests.GlowStrength_DoesNotChangeGlyphAdvanceWidths`）。

### 5.8 观感局限

- 离线探针烤的是静态字形位图，未覆盖运行时 3D 透视、入场/退场动画与透明度叠加后的最终观感；session 1 实机窗口截图本轮仍未取得（§8.3）。
- ≥8 阈值可见尾部短于 3σ 核截止半径（§5.2 口径说明）；实际桌面观感（圆润度、柔和过渡、白热芯观感）以 Main 启动发布物后用户在桌面目视为准。

## 6. 外观面板与配置取证（沿用 #24，本轮未改链路）

- 面板源码：`AppearancePanel.xaml`「描边与光晕」分组下仅「光晕强度」`Slider` + `NumericUpDown`（0–100），无「彩色光晕」开关；自动化属性名 `光晕强度`（`GlowRow_SliderAndBoxExist_AndMapZeroToHundredToZeroOne`、`Panel_DoesNotExposeLegacyColorGlowToggle`）。
- 配置链路：滑杆/数字框经 `_session.Update(config => config.Appearance.GlowStrength = value)` 写入；`SettingsScopes` 外观范围白名单含 `Appearance.GlowStrength`，不含已删除的 `Animation.ColorGlow`。
- 恢复默认：`SettingsScopes.Reset(SettingsScope.Appearance, config)` 后 `GlowStrength == 0.5`（`ResetAppearance_RestoresGlowStrengthToDefaultHalf`）；全新配置默认 0.5，旧配置已保存的 0 不迁移。

## 7. 托盘 / 小组件菜单取证（沿用 #24，本轮未改链路）

- 菜单结构（`AppMenu.Build()`，托盘与小组件共用）：显示/隐藏歌词、暂停/恢复歌词、任务栏小组件（勾选态 = `System.ShowTaskbarWidget`）→ 分隔符 → 打开设置、检查更新 → 分隔符 → 退出；无任何「歌词偏移」条目。
- 「任务栏小组件」行首 `✓` 由 `AcrylicMenuWindow` 在 `item.IsChecked` 时渲染；切换经 `ConfigService.Update` 取反 `System.ShowTaskbarWidget`，同步到 `TaskbarWidgetController.SetEnabled` 与设置页开关；翻转不动 `SyncOffsetSeconds`（`AppMenuTests` 系列）。
- 局限：未在 session 1 对托盘/小组件右键菜单做 UI 自动化或截图；菜单结构、勾选态与配置翻转由单元测试 + 源码核对覆盖。

## 8. 发布构建与桌面验收

### 8.1 发布物

- 路径（仓库目录内）：`.superpowers\acceptance\publish\FloatingLyrics.exe`（win-x64 单文件自包含 Release，版本 2.4.0）。
- 大小 202,148,315 字节（约 192.8 MiB）；SHA256 `1B0139E8E974E9CC1B2DBA8400A656342E1EE5C40CE0C697F6DAAB3D98707286`；同目录两个 pdb 仅符号文件。
- 发布命令（与 `CLAUDE.md` 一致）：
  ```
  dotnet publish src/FloatingLyrics.App/FloatingLyrics.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=false -p:IncludeNativeLibrariesForSelfExtract=true -o .superpowers/acceptance/publish
  ```

### 8.2 启动方式（供 Main 执行）

- 在 Windows 桌面双击运行 `.superpowers\acceptance\publish\FloatingLyrics.exe`；首次启动会把原生运行时解压到 `%TEMP%\.net`（既有单文件发布行为）。
- 目视验收点：光晕圆润度（拐角/细缝是否融成柔光）、由轮廓向外的柔和过渡、局部白热芯（内缘窄带提亮、字心不泛白）、随机彩色逐字各自发光；可在设置面板把「光晕强度」在 0–100% 间调整对照 25/50/100% 样张。

### 8.3 分工与边界

- 本轮（#26）只在仓库目录内完成构建、测试与发布物准备；**未启动 GUI 进程、未读写 `%APPDATA%`、未改 ACL、未越出仓库目录**。
- 桌面目视验收（AC #5）由 Main 负责启动发布物后，由用户在 Windows 桌面完成；本记录不代填 GUI 目视结论。

## 9. 内存实测（沿用 #24 历史基线，本轮未重测）

- 本轮工单不要求重测内存；历史 #24 两轮实测：TM 私有 WS 均值 90.0 / 88.4 MB、峰值 103.0 / 101.9 MB，对照门禁均值 ≤55 MB、峰值 ≤60 MB **未达标**，但与先例新版（90.5 / 89.7，峰值 112.5 / 109.8）及旧版 2.3.2 基线（96.5，峰值 110.3）同水平，属既有基线、非本 spec 回归；字形缓存占用仅约 0.2 MB / 4MB 预算（附件 `memory-t24-run1.csv`、`memory-t24-run2.csv`、`app-telemetry-t24.txt`）。
- 本轮未改动内存相关代码，未据此调整 4MB 缓存预算；后续内存专项需先排查自包含 .NET 10 + WPF 常驻、音频采集与基线堆占用，而非单纯扩字形缓存。

## 10. 复现步骤

1. 同步分支到 Windows worktree：`win_sync.py --branch ticket/26-samples-acceptance --worktree .superpowers/worktrees/t26-samples-acceptance`。
2. `dotnet build FloatingLyrics.sln -c Release --nologo`（预期 0 错误、2 条 WFO0003）。
3. `dotnet test FloatingLyrics.sln -c Debug --nologo -v:minimal`（预期 Core 399 / App 550，0 失败、0 跳过）。
4. 按 §8.1 命令发布到 `.superpowers/acceptance/publish`，记录 exe 大小与 SHA256。
5. 离线烘焙取证：`.superpowers/acceptance/glow-probe` 引用 `FloatingLyrics.App`，调用 `GlyphBitmapCache` 按 0/25/50/100% 烤多色字形，输出 4 张 PNG 与两份统计 CSV（§5.1），回收至 `attachments/2027-01-01/`。
6. 桌面目视由 Main 启动发布物后交用户完成（§8.3）。

## 11. 已知偏差 / 遗留

- GUI 目视未取得：session 0 无法截 session 1 画面，托盘/小组件菜单、设置面板与最终光晕观感以单元测试、源码核对、离线烘焙像素统计替代；桌面目视待 Main 启动后由用户确认。
- 可见尾部（≥8 阈值）短于高斯核 3σ 截止半径，属阈值口径现象；45%/30% 设计半径与连续性由单测锁定。
- 内存门禁未达标为既有基线（§9），本轮未重测、未改预算。
- 一次性探针工程 `glow-probe` 位于 gitignore 的 `.superpowers/` 目录，不进仓库；如需复现 §5 统计，按 §10.5 重建。
