# 工单 #47 验收记录：真实玻璃字形材质（亚克力/磨砂）—— Windows 实机验收、单 exe 发布冒烟、内存/帧率与文档归档

- 验收日期：2027-01-02（UTC+8）
- 分支：`ticket/47-acceptance`（文档/脚本/验收提交切片）；验收基线 = 集成分支 `feat/real-glass-material` tip `45677a4`（`feat(material): complete acrylic/frosted glass optics with stage parity (Refs #46)`）
- 对应 spec：GitHub Issue #42；实现工单：#43（材质策略/配方/干净回退）、#44（玻璃软件层与舞台合成背景）、#45（Composition 玻璃呈现、Win2D 单文件打包与能力回退）、#46（磨砂与完整光学质感/舞台一致）、本验收工单 #47
- 决策记录：`docs/adr/0014-real-host-backdrop-glyph-material.md`（ADR-0014；取代 ADR-0013 的字形材质路线，保留封面取色语义）
- 验收人：自动化 implementer 子代理（Windows 实机 Release 构建 + 全量 Debug 测试 + 单 exe 发布 + Session 1 冒烟复跑 + 脚本/文档核对 + 归档）；完整应用桌面目视、`--preview` 与完整应用内存/帧率实测按仓库先例留给用户在 Windows 桌面完成（见 §7）
- 边界：自动化**未启动完整应用 GUI**（不读写 `%APPDATA%\FloatingLyrics` 配置/日志）；仅运行自有的冒烟 harness，输出写在仓库内 `.claude\tmp`；未替换、未关闭用户既有运行实例（`FloatingLyrics` PID 74060，Session 1，启动于 11:11:34）；不改动 `master` 或集成分支；未关闭/改写任何 GitHub issue（含父 issue #42）；相对 `45677a4` 仅改动 `tools/measure-memory.ps1` 与文档，未改功能性源码/测试

## 1. 验收环境

| 项 | 值 |
|---|---|
| 主机 | Windows 11 专业版 10.0.26300，登录用户 `11355`；经 SSH `11355@10.0.2.2` 操作（SSH 会话位于 Session 0；冒烟用交互 Session 1 计划任务） |
| 显示 | 主屏 2560×1440、虚拟屏 (0,0)-(2560,2520)、系统 DPI 120（125%）、`EnableTransparency=1`、无高对比度、非省电。（#45 记录时主屏曾为 1024×768@120 DPI；#46 起目标机屏幕配置为 2560×1440，属环境变化而非代码变化。） |
| .NET SDK | 10.0.405（macOS 本机无 SDK，所有 dotnet 与 Windows 冒烟经 ssh 到 Windows） |
| 源码同步/构建目录 | `C:\Users\11355\Documents\MyPorjects\FloatingLyrics\.claude\worktrees\gm-47`（仓库内独立 worktree，由 `bin/win-sync.sh` 以 `git reset --hard FETCH_HEAD` 同步；位于本轮授权工作区内） |
| 冒烟 harness | `C:\Users\11355\Documents\MyPorjects\FloatingLyrics\.claude\tmp\t46smoke\`（引用 `gm-46`；`gm-46` WIP `8e53467` 的树哈希 `d882f37db05b8a10b71d716ac912a1803a3d228b` 与 `45677a4`/`gm-47` 完全一致）；`t45smoke-final\` 为 #45 harness 副本，csproj 指向 `gm-47`。输出均在 `.claude\tmp\t47smoke-out`、`.claude\tmp\t45final-out` 等自有目录 |
| 权威仓库 | `C:\Users\11355\Documents\MyPorjects\FloatingLyrics`（`master` 未被改写） |
| 用户数据目录 | `%APPDATA%\FloatingLyrics`（本轮自动化未启动完整应用，未读写用户配置与日志；`measure-memory.ps1` 自检只读取既有进程计数器，CSV 写到 `.claude\tmp`） |
| 既有运行中实例 | `FloatingLyrics` PID 74060（Session 1，早于本轮）未被替换或关闭；冒烟 harness 把其它进程的置顶窗口视为障碍并避让 |
| 本地验收 worktree | `/Users/yaopyr/WorkBuddy/2027-01-01-22-50-38/wt/t47`，分支 `ticket/47-acceptance`（基于 `45677a4`；本记录的文档/脚本提交见该分支 `git log`） |
| 冒烟归档 | 工作区 `notes/ticket47-smoke/`（`log.txt` 32/32、14 张截图、`t45final-log.txt`），与 `notes/ticket46-smoke/`、`notes/ticket45-smoke/`、`notes/composition-probe-results.md`；大体积二进制不复制进仓库文档 |

## 2. 验收结论总表（对应工单 #47 AC）

| # | 验收项 | 结论 | 关键数字 / 证据 |
|---|---|---|---|
| 1 | `dotnet build FloatingLyrics.sln -c Release` 与 `dotnet test FloatingLyrics.sln -c Debug` 全绿（在独立 worktree 执行） | ✅ 通过 | Debug：Core 509/509、App 785/785，0 失败、0 跳过（共 **1294**）；Release：**0 错误**、仅 2 条既有 `WFO0003` 警告（§3） |
| 2 | 单 exe 发布验证：产物仅一个 exe、无旁置 DLL；单 exe 激活 Win2D/CanvasDevice/Composition；自解压/CanvasDevice 失败路径回退安全 | ✅ 发布产物与单文件激活通过；完整 exe 本体启动由用户复核 | 发布目录 `.claude\tmp\t47publish`：`FloatingLyrics.exe` **205,207,082 字节**（约 195.7 MiB），SHA256 `A0658FC0D550A663B4365FA67B3A970A2D52FBEB0E72079D3AB3AB8751BB95C5`，版本 `2.6.0+45677a4ad90fc3d7f134de821edcfdeefac9f4f7`；旁仅 `FloatingLyrics.pdb`（229,116 字节）与 `FloatingLyrics.Core.pdb`（67,084 字节），**DLL 数量 0**（无 `Microsoft.Graphics.Canvas*.dll` 或其它 DLL）（§4.1）。同一最终树以相同单文件打包方式构建的 harness（`FloatingLyrics.Probe.exe` 204,876,074 字节，单独复制到空目录运行）在 Session 1 实跑：`win2d=True selfExtract=True canvasDevice=True`、真实 HostBackdrop + Win2D 效果图，32/32 通过（§4.2），并在 #45 harness 复跑中 `win2d=True canvasDevice=True`（§4.3）。完整 `FloatingLyrics.exe` 未由自动化启动（会触碰用户配置/日志），其单 exe 启动见 §7.1 用户步骤。失败回退由 `MaterialCapabilityServiceTests`/`GlyphMaterialPolicyTests`/`GlyphMaterialCacheTests` 锁定，强制失败实跑见 §4.3（`ReportGlassFailure` → `MaterialFallback`，仅 1 条日志，玻璃窗释放，回退预览仍可见） |
| 3 | 实机走查记录覆盖：真桌面模糊与动态背景实时跟随；亚克力/磨砂对比；强度 0/50/100；描边/光晕/随机彩色/封面取色；译文行；逐字/3D/视差/抖动/退场/故障对齐；120 DPI；置顶/不抢焦点/点击穿透；`--preview`；设置舞台合成背景预览与不可用提示；强制回退的干净回退外观 | 🟡 自动化可验证部分通过；完整应用桌面目视 ⏳ 待用户 | **最终树 Session 1 实跑**（§4.2）：8 用例全部 `GlyphRenderMode.Glass`、真实 HostBackdrop + Win2D 填充图 + 软件 Shell 叠加层、120 DPI、遮罩外像素与原始桌面逐像素一致、墨迹包围盒对齐、玻璃窗口全部释放；亚克力 vs 磨砂数值区分（50% 平均彩度 54.9 vs 21.9、细节保留 0.212 vs 0.125；100% 亮度 180.2 vs 209.6、彩度 38.9 vs 3.1）；50→100 单调；封面取色逐单元暖/冷偏移；深浅底可见与透出明暗。**#45 harness 在最终树复跑（§4.3）**：能力检测真玻璃、120 DPI、点击穿透/不激活/无重定向位图/置顶工具窗/不抢焦点、遮罩与叠加像素对齐（洋红边框 4px 于 37,37）、遮罩外原始桌面、遮罩内模糊着色玻璃、**背景切换后玻璃内部跟随变化**、平移/移动对齐、0.35 不透明度、隐藏/释放、OverlayManager 预览建玻璃窗、强制失败降级 MaterialFallback（单次日志、玻璃窗释放、回退行仍可见）、透明效果关闭门控→MaterialFallback。**单元测试锁定**：强度 0% 与标准逐字节一致、Standard 回归、MaterialFallback 干净外观（无 alpha 噪点/针孔/脏暗边）、描边/光晕/随机彩色/封面取色、译文行共用样式、逐字/3D/视差/抖动/淡出/故障/退场两图层同形变、舞台合成背景预览与回退提示（§5.2）。**待用户**：完整应用在真实桌面上的全部组合目视、`--preview` 实跑、强制回退（关闭系统透明效果/高对比度/省电/Win10 等）的完整应用观感（§7.2–§7.6） |
| 4 | 播放时私有工作集峰值 ≤150MB（记录均值/峰值）且播放/切歌/动画保持 60fps 不卡；`measure-memory.ps1` 口径/阈值与文档一致 | ⏳ 完整应用实测待用户；脚本与文档已一致 | `tools/measure-memory.ps1` 已改为 ADR-0014 口径：`Task Manager private WS max ≤150MB`（仍报告 min/avg/max 与 CPU ms/s；旧 55/60MB 与 100MB 占位均标注退役/被取代）（§6）。pwsh 7 解析 0 错误；1 分钟只读采样既有用户进程验证 Gate 文案与阈值正常（该进程是用户旧实例，其数值**不**作为本次验收数据，不在此引用）。自动化无法启动完整应用，**不声称**完整应用内存或帧率结果；唯一参考是探针最小进程峰值约 **132.1MB**（`notes/composition-probe-results.md`，单文件 Composition+Win2D 探针，**不是完整应用**，100% 真实玻璃后完整应用余量需实测）。用户实测命令与步骤见 §7.7。 |
| 5 | 更新 `docs/acceptance/` 验收记录、README、CLAUDE.md，核对 GLOSSARY 与 ADR-0014 术语一致；未关闭/改写父 issue #42；未改范围外功能 | ✅ 通过 | 更新 `README.md`（字形材质/封面取色/系统要求/绿色便携/发布与内存/已知限制/许可证 Win2D MIT）、`CLAUDE.md`（数据流、渲染层、Core 策略配方、Composition 玻璃呈现与 Win2D 打包、玻璃软件层与回退、光学切分、能力服务、舞台预览、测试接缝、内存线、已知边界）、`tools/measure-memory.ps1`、新增本记录；`GLOSSARY.md` 6 个词条逐项与实现一致，**无需改动**；`docs/adr/0014` 与实现一致，未改；未触碰任何 GitHub issue；相对 `45677a4` 仅 `README.md`、`CLAUDE.md`、`tools/measure-memory.ps1` 与本文件（§9） |

> 说明：结论为「⏳ 待用户…」的条目不是失败，而是按仓库先例留给桌面目测/内存实测的验收步骤；本记录不代填这些结果。

## 3. 构建与测试结果

在验收基线 `45677a4` 与最终文档/脚本树（`45677a4` + 本次提交）上分别经 `bin/win-sync.sh` 同步到 Windows worktree `gm-47` 后执行；两次结果一致。

### 3.1 Debug 全量测试（`dotnet test FloatingLyrics.sln -c Debug --nologo`）

```
已通过! - 失败: 0，通过: 509，已跳过: 0，总计: 509 - FloatingLyrics.Core.Tests.dll (net10.0)
已通过! - 失败: 0，通过: 785，已跳过: 0，总计: 785 - FloatingLyrics.App.Tests.dll (net10.0)
```

- Core 509/509、App 785/785，0 失败、0 跳过，共 **1294** 条。
- 与上一验收基线对比：字形材质/封面取色验收记录（#41）为 1193 条（Core 483 + App 710）；本轮（#43–#46 与 #46 光学扩展）净增 101 条（Core +26、App +75）。
- 构建过程仅 2 条既有 `WFO0003` 警告（`app.manifest` 高 DPI 设置迁移）。

### 3.2 Release 构建（`dotnet build FloatingLyrics.sln -c Release --nologo`）

```
已成功生成。
    2 个警告
    0 个错误
```

- 0 错误；2 条警告均为既有 `WFO0003`（同时出现在 WPF 临时项目与 App 项目），与本功能无关。
- 产物：`FloatingLyrics.dll`、`FloatingLyrics.Probe.dll`、`FloatingLyrics.Core.dll`、测试程序集均生成成功；App 构建输出目录另由 `CopyWin2DNativeToBuildOutput` 复制 `Microsoft.Graphics.Canvas.dll` 供本地运行（发布时不再旁置，见 §4.1）。

## 4. 单 exe 发布与 Session 1 实机冒烟

### 4.1 单 exe 发布（最终树 `45677a4`）

在 `gm-47` 上执行与 `CLAUDE.md`/spec #42 一致的命令：

```powershell
dotnet publish src\FloatingLyrics.App\FloatingLyrics.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=false `
  -p:IncludeNativeLibrariesForSelfExtract=true -o .claude\tmp\t47publish
```

输出目录（`.claude\tmp\t47publish`）：

| 文件 | 字节 | 说明 |
|---|---:|---|
| `FloatingLyrics.exe` | **205,207,082** | 唯一可执行产物（约 195.7 MiB）；`FileVersion 2.6.0.0`，`ProductVersion 2.6.0+45677a4ad90fc3d7f134de821edcfdeefac9f4f7` |
| `FloatingLyrics.pdb` | 229,116 | 调试符号，分发时可省略 |
| `FloatingLyrics.Core.pdb` | 67,084 | 调试符号，分发时可省略 |

- **DLL 数量：0**（无 `Microsoft.Graphics.Canvas.dll`、`Microsoft.Graphics.Canvas.Interop.dll` 或任何 .NET/WPF 运行时 DLL）。
- SHA256：`A0658FC0D550A663B4365FA67B3A970A2D52FBEB0E72079D3AB3AB8751BB95C5`。
- 打包方式：Win2D 1.4.0 两个 DLL 固定入库 `third_party/win2d/1.4.0/`（含 `LICENSE.txt`/`NOTICE.txt`，MIT）；`Microsoft.Graphics.Canvas.Interop.dll` 为托管 `Reference`，原生 `Microsoft.Graphics.Canvas.dll` 为 `ResolvedFileToPublish` + `AssetType=native`，经 `IncludeNativeLibrariesForSelfExtract=true` 进入单文件 bundle（首次启动自解压到 `%TEMP%\.net\FloatingLyrics\<hash>\`）。未使用 NuGet `Microsoft.Graphics.Win2D`；`app.manifest` 无需 `activatableClass`（依赖 CsWinRT 单文件无清单激活回退）。
- 体积：#45 记录为 205,202,986 字节；最终树为 205,207,082 字节（与 #45 基本一致，符合「约 +3MB 相对无 Win2D 的 202MB」量级）。
- 未由自动化启动该完整 `FloatingLyrics.exe`（启动会读写用户 `%APPDATA%` 配置/日志）；单 exe 内嵌 Win2D 的激活与自解压由 §4.2/§4.3 的同构单文件 harness 实跑验证，完整 exe 启动由用户在 §7.1 复核。

### 4.2 最终树 Session 1 冒烟复跑（#46 harness，32/32 通过）

- `gm-46` 的 WIP `8e53467` 与 `gm-47`/`45677a4` 的树哈希同为 `d882f37db05b8a10b71d716ac912a1803a3d228b`，即复跑所用 `t46smoke` 引用的就是最终代码。
- 复跑方式：`t46smoke\t46smoke.csproj` 以与 App 相同的单文件参数发布到 `.claude\tmp\t47smoke-pub`（`FloatingLyrics.Probe.exe` **204,876,074** 字节），仅把该 exe 复制到空目录 `.claude\tmp\t47smoke-run`（目录内只有这一个文件），用 `t46smoke\run-task.ps1` 注册交互 Session 1 计划任务 `T47SmokeRun` 运行，输出 `.claude\tmp\t47smoke-out`。
- 结果：任务 `lastResult=0`、耗时 14.8 s；`log.txt` 末行 `SUMMARY pass=32 fail=0`；`GlassCompositionHost.Generation` 前/后均为 0（真实路径未降级）；8 个用例全部 `PASS ... resolves to real glass`。任务已注销，无残留进程。
- 归档：`notes/ticket47-smoke/log.txt` 与 14 张截图（`acrylic_50|frosted_50|acrylic_100|frosted_100`、`*_cover`、`*_lightdark`、`*_zoom4x`、`00/01_bg_ref_*`）；完整 16 文件输出保留在 Windows `.claude\tmp\t47smoke-out`。
- 像素统计（与 #46 记录一致；「内部」= 4px 腐蚀后的满覆盖填充像素，并剔除其它进程置顶窗口覆盖的像素）：

| 用例 | 内部均值亮度 | 内部均值彩度 | 背景细节保留率 | 顶缘亮度 | 底缘亮度 |
|---|---:|---:|---:|---:|---:|
| acrylic_50 | 156.1 | 54.9 | 0.212 | 174.9 | 153.2 |
| frosted_50 | 173.6 | 21.9 | 0.125 | 172.9 | 171.1 |
| acrylic_100 | 180.2 | 38.9 | 0.155 | 209.3 | 172.0 |
| frosted_100 | 209.6 | 3.1 | 0.039 | 210.5 | 207.5 |
| acrylic_50_cover | 141.0 | 61.8 | 0.198 | 153.8 | 139.7 |
| frosted_50_cover | 150.5 | 40.4 | 0.105 | 150.1 | 148.9 |
| acrylic_50_lightdark | 177.8 | 4.9 | 0.380 | 204.4 | 168.8 |
| frosted_50_lightdark | 186.8 | 2.1 | 0.225 | 196.0 | 181.2 |

- 关键判定（`notes/ticket47-smoke/log.txt` 逐条 PASS）：亚克力 vs 磨砂同强度可区分（50% 彩度 54.9 vs 21.9、细节保留 0.212 vs 0.125；100% 亮度 180.2 vs 209.6、彩度 38.9 vs 3.1；顶-底缘亮度差 Acrylic 50% +21.7 vs Frosted +1.8）；强度 50→100 单调（Acrylic 更糊更亮、Frosted 更乳白低彩）；封面取色逐单元：相对白字，橙色单元内部 R−B +23.7（Acrylic）/+35.8（Frosted），青色单元 −17.6/−26.5，同帧两单元 R−B 65.0 vs −2.2；深浅棋盘格：Acrylic 50% 浅格 218.1、深格 154.2，Frosted 50% 深格抬到 172.8、浅格 210.8，对比保留 0.380 vs 0.225；对齐：变化像素全部落在墨迹包围盒内（±2px）、起点距墨迹左上 ≤8px（仅光晕淡出尾部），**墨迹外（遮罩与叠加层 alpha 均为 0）像素与原始桌面逐像素一致（0 mismatch）**；8 用例后**全部玻璃窗口释放**。
- 截图：`notes/ticket47-smoke/` 下 `acrylic_50.png`/`frosted_50.png`/`acrylic_100.png`/`frosted_100.png`/`*_cover.png`/`*_lightdark.png`/`*_zoom4x.png`。观感结论沿用 #46：默认 50% 亚克力清楚透出并糊化背后色块、可见顶/左柔和亮边与底/右细暗边，1–2px 棱边彩边仅在 4× 放大可辨；同强度磨砂为明显乳白低彩、近乎无高光与彩边的哑光字，轮廓靠外描边保持清晰；100% 亚克力更亮更糊仍通透，100% 磨砂接近乳白（最强磨砂、非透明取向）。

### 4.3 最终树 Session 1 复跑 #45 能力/交互/强制回退 harness（26/28，通过项覆盖动态跟随、穿透与回退）

- 把 `.claude\tmp\t45smoke` 复制为 `.claude\tmp\t45smoke-final`，仅将 csproj 的 `gm-45` 引用改为 `gm-47`（最终树），以相同单文件参数发布（`FloatingLyrics.Probe.exe`，`.claude\tmp\t45final-pub`），只复制 exe 到空目录 `.claude\tmp\t45final-run`，以计划任务 `T47LegacySmoke` 在 Session 1 运行，输出 `.claude\tmp\t45final-out`（日志归档 `notes/ticket47-smoke/t45final-log.txt`）；任务已注销，无残留进程。
- 结果：`SUMMARY pass=26 fail=2`。**通过项**（最终树上重新实跑）：
  - 真实能力检测：`glass=True win11/compositor=True transparency=True highContrast=False powerSaver=False win2d=True selfExtract=True canvasDevice=True degraded=False`；活动亚克力解析为 `Glass`。
  - 呈现器窗口：`GetDpiForWindow=120`、`exStyle=0x82000A8`，`WS_EX_TRANSPARENT`（点击穿透）、`WS_EX_NOACTIVATE`（不激活）、`WS_EX_NOREDIRECTIONBITMAP`、置顶工具窗；`GetForegroundWindow != hwnd`（不抢焦点）。
  - 120 DPI 对齐：洋红 4px 边框首像素 (37,37) 与遮罩几何重合、边框恰好 4px；遮罩外 = 原始桌面、遮罩内 = 模糊+染色玻璃（`(116,132,138)`）；遮罩边框与叠加染色像素精确重合。
  - **动态背景跟随**：切换到第 2 套背景图案后 `glass interior changed with the desktop` PASS（真实 HostBackdrop 由 DWM 自动更新）。
  - 平移帧 (+100,+20) 首像素 (137,57)、移动窗口 (+20,+10) 对齐保持 (137,57)；不透明度 0.35 整层变淡；`Hide()` 后玻璃内容消失；`Dispose()` 后玻璃窗口计数归零。
  - `OverlayManager` 端到端：玻璃模式下预览行创建 1 个 `FloatingLyrics.Overlay.Glass` 窗口（`glassWindows=1 canUseRealGlass=True degraded=False serviceLogs=0`）；强制 `ReportGlassFailure` → `glassWindows=0 previewVisible=True canUseRealGlass=False resolution=MaterialFallback logs=1`（**恰好 1 条日志**），玻璃窗释放、预览行以软件回退呈现器继续可见；再次上报不重复刷日志；透明效果关闭门控解析为 `MaterialFallback`。
- **2 条失败项**（均与玻璃产品逻辑无关，是既有环境采集伪影）：
  1. `outer pixels show the new desktop pattern`（期望 ~(240,240,240)，实测 (0,32,44)）与
  2. `previous mask area shows the raw desktop again`（期望 ~(150,0,200)，实测 (0,48,56)）。
  这两条断言检查的是 harness 自己的 **WPF 背景窗**在 GDI BitBlt 截图中可见；`notes/ticket46-smoke.md` §6 已记录：该目标机计划任务会话中纯 WPF 背景窗不再出现在 BitBlt 截图里（#46 因此改用 WinForms/GDI 背景窗 + 障碍物避让并稳定 32/32）。玻璃内部跟随变化的判定（`glass interior changed with the desktop`）仍为 PASS。属已知采集环境限制，不是玻璃/回退逻辑缺陷；最终树上的背景内像素级判定以 §4.2 的 WinForms/GDI 受控背景为准。

### 4.4 冒烟覆盖与完整应用目视的边界

- 自动化已实跑覆盖：单文件 exe 内 Win2D 激活、真实 HostBackdrop + Win2D 中性填充图 + 软件 Shell、120 DPI 对齐、遮罩外桌面逐像素不变、亚克力/磨砂 50/100 区分、逐单元封面染色、深浅底、静态与动态背景跟随（#45 复跑）、窗口样式/不抢焦点/点击穿透、不透明度/平移/移动/隐藏/释放、OverlayManager 玻璃预览与强制失败单次降级回退。
- 仅由单元测试/代码锁定、完整应用实跑留给用户：强度 0/50/100 在完整应用的观感与 0%=标准一致、描边/光晕/随机彩色/封面取色/译文行在完整应用的组合、逐字/3D/视差/抖动/退场/故障对齐的完整应用动态观感、`--preview`、设置页舞台的实时预览与提示、关闭系统透明效果/高对比度/省电/Win10 时完整应用自动回退与恢复。

## 5. 最终配方、架构与行为锁定

> 2027-01-02 代码复核修订（见 §10）更新了部分行为/常量：壳层 100% 内部 alpha（亚克力 ≈0.31、磨砂 ≈0.52）、新增强度渐变填充承托 `(1−s)^4`、`GlassEffectParameters` 合并为唯一填充映射、远程会话门、玻璃行保留尘埃退场、舞台模糊基线 σ30、回退提示懒探针语义与共享宿主释放。本节其余实测数据为 #47 验收当时记录；与 §10 冲突处以后者为准。

### 5.1 最终材质配方（`GlyphMaterialPolicy`，100% 强度；0→100% 线性，50% = 一半）

| 维度 | Acrylic (100%) | Frosted (100%) | 说明 |
|---|---:|---:|---|
| `BlurAmount`（DIP） | 3.0 | 18.0 | 叠加在 DWM 宿主背景模糊（探针实测等效 σ≈30px）之上的 Win2D 高斯补充量 |
| `TintOpacity` | 0.44 | 0.74 | 壳层染色（字形色/封面取色）透明度，壳内再乘 `ShellTintOpacityScale=0.70` |
| `LuminosityOpacity` | 0.50 | 0.92 | 填充图取 `×0.30` 作中性提白 `LuminosityLift`，壳层取 `×0.45` 作染色提白 |
| `SpecularHighlight` | 0.80 | 0.04 | 顶/左上方向性清漆高光（壳层 `×0.60` 白化 + `×0.40` 追加 alpha） |
| `EdgeRefraction` | 0.60 | 0.06 | 内缘折光带：受光侧提白（`×0.55` alpha）、背光侧加深（`×0.30`） |
| `Dispersion` | 0.30 | 0.02 | 内缘色散：外圈冷色 (0.36,0.80,1.00)、内侧暖色 (1.00,0.76,0.40)，alpha=色散×0.55×band |
| `NoiseOpacity` | 0.045 | 0.035 | 仅 RGB 的静态低幅颗粒（壳层 ×0.6，不碰 alpha） |
| `Translucency` | 0.72 | 0.55 | 回退填充的透明语义（`SurfaceOpacity = 1 − Translucency`）；真实玻璃体现为轻染色/低雾度 |
| `Matte` | 0.08 | 1.00 | 哑光转移：填充图去饱和（`s=1−0.65·Matte`）与对比压缩（`k=1−0.55·Matte`，以 0.5 为中心） |

默认 50% 时：Acrylic Blur 1.5 / Tint 0.22 / Lum 0.25 / Spec 0.40 / Refr 0.30 / Disp 0.15 / Noise 0.0225 / Matte 0.04；Frosted Blur 9 / Tint 0.37 / Lum 0.46 / Spec 0.02 / Refr 0.03 / Disp 0.01 / Noise 0.0175 / Matte 0.50。

### 5.2 架构与实现要点（与最终代码核对）

- **Core 纯策略/配方**（`src/FloatingLyrics.Core/Materials/`）：`GlyphMaterialCapabilities`（7 个门）：`GlassCompositorAvailable`（Win11 22000+ 且合成器可用）、`TransparencyEffectsEnabled`、`PowerSaverEnabled`、`HighContrastEnabled`、`Win2DActivationReady`、`SelfExtractReady`、`CanvasDeviceReady`；`CanUseRealGlass` 全部通过。`GlyphMaterialPolicy.Resolve`：Standard 或强度 ≤0 → `Standard`（零配方）；能力齐全 → `Glass`；任一缺失 → `MaterialFallback`（仍带同材质配方）。强度 NaN→0.5、钳制 [0,1]，100% 无读性下限。`GlyphRenderMode` = `Standard`/`Glass`/`MaterialFallback`；`GlyphMaterialRecipe`、`GlassEffectParameters`（`FromRecipe` 纯映射，含 `Matte`）。渲染模式/配方即时解析，不落盘。
- **Composition 玻璃呈现器**（`CompositionGlassPresenter` + `GlassCompositionHost` + `GlassFillEffect`）：每条 Glass 行一个 `WS_POPUP` + `WS_EX_TOPMOST|TRANSPARENT|TOOLWINDOW|NOACTIVATE|NOREDIRECTIONBITMAP` 窗口，`DWMWA_USE_HOSTBACKDROPBRUSH(17)`，`DesktopWindowTarget`；视觉树底部为 `HostBackdropBrush → GaussianBlurEffect(补充模糊) → ColorMatrixEffect` 经 `MaskBrush` 限制在白色 `FillMask` 表面内，顶部为 `Shell` 叠加表面；两张表面按物理像素/DPI 1:1 上传（`BeginDraw` 的 `updateOffset` 平移后绘制），共用预乘 BGRA 设备像素网格。`GlassCompositionHost` 在专用 `DispatcherQueue` 线程懒创建并跨行共享 `CanvasDevice`/`Compositor`/`CompositionGraphicsDevice`；订阅 `CanvasDevice.DeviceLost`：设备丢失时重置共享宿主并递增 `Generation`，旧代际呈现器 `Present` 抛错 → `OverlayManager` 经 `ReportGlassFailure` 一次性降级并重建整层为回退；每行表面/D2D 位图/窗口随 `Dispose` 释放。
- **软件层与回退**（`GlyphBitmapCache` + `LineCompositor`）：`GlyphBitmapLayer` = `Composite`/`FillMask`/`Shell`；Standard 逐字节回归；`MaterialFallback` 干净烘焙（alpha 仅覆盖率×配方不透明度，无噪点/针孔；顶/左方向性微高光；无 360° 暗边；RGB-only 轻颗粒；亚克力/磨砂仍可区分）；`FillMask` 只含白色预乘覆盖率；`Shell` = 外半描边 + 光晕 + 染色/雾感 + 清漆高光 + 内缘折光 + 轻色散 + RGB-only 颗粒、不含不透明填充。`LineCompositor.RenderGlass` 同趟写两层，共享逐字弹出、3D、视差、抖动、透明度/淡出、故障后处理与退场；遮罩保持纯白预乘；叠加层与同计划 `Render` 逐字节一致。
- **光学切分**：真实 Win2D 图 = `HostBackdrop → GaussianBlur → ColorMatrix`（中性、不含颜色）：`out = (1−L)·(k·(S·in) + 0.5·(1−k)) + L`（`s=1−0.65·Matte`，`k=1−0.55·Matte`，`L=0.30·LuminosityOpacity`，alpha 直通）。染色/雾感/方向性高光/折光/色散/颗粒全部在 Shell 叠加层近似（不是 `DisplacementMapEffect` 物理位移），因此染色只出现一次。
- **能力检测与回退**（`MaterialCapabilityService`）：构造与 `Refresh` 做廉价环境检查（`IsWindowsVersionAtLeast(10,0,22000)`、`EnableTransparency` 注册表（缺省视为开启）、`SystemParameters.HighContrast`、`GetSystemPowerStatus` 省电、`%TEMP%\.net` 可写探针）；运行时探针（`GlassCompositionHost.EnsureCreated`）只在首次活动材质准备时懒跑一次；失败只记一条 `AppLog.Error` 并降级，`Changed` → 延迟 `RefreshStyle()` 重建；材质关回标准（或重启）后清除降级可重试；`OverlayManager.CreateSurface` 单行创建失败也会上报并以 `Unavailable` 重规划该行为回退。运行中系统透明效果变化在下一次配置/样式刷新触发的 `Refresh` 被重检（切换材质或任意外观设置即触发）。
- **设置页舞台**（`StageRenderer` + `StageBackdrop`）：内置合成动态壁纸「极光」（紫/玫红/青/琥珀四角渐变 + 3 个大色团 + 6 枚散景光斑 + 2 条柔光带 + 约 117 颗闪烁星尘，纯时间函数可循环，无棋盘格/硬边/暗块；旧 24px 棋盘格测试背景已按验收反馈替换，见 §10.5）；锐利背景 1/2 评估 + 最近邻 2× 放大，柔化背景 1/4 评估 + 三趟滑动窗口盒式模糊（`GlassBlurSigma(recipe) = sqrt(30² + BlurAmount²)` 虚拟像素，`DwmBackdropBlurSigma = 30` 代表 DWM 宿主模糊基线）；填充复用 `GlassEffectParameters.FromRecipe(recipe).CreateTransfer()`（`GlassFillTransfer`）同一中性转移；逐字光学层复用桌面同一份 Shell 与 `RenderGlass`；仅当有玻璃预览槽位时逐帧推进。舞台始终以 `GlassReady` 解析，可在桌面回退时预览玻璃配方。
- **设置面板提示**：`AppearancePanel` 沿用「材质」下拉（标准/亚克力/磨砂）、材质强度滑杆+数值框（0–100，默认 50，标准下禁用）、封面取色开关与只读色块；`MaterialFallbackHint` 文案「当前环境不支持真实玻璃效果，已使用简化材质」，仅在材质活动且解析为 `MaterialFallback` 时可见。
- **封面取色**：单色取主色、随机彩色取 5 色封面调色板；玻璃下为染色层与光晕色，描边色不变；无封面回退手动颜色；舞台/色块/`--preview` 无真实封面时用 `DemoCoverPalette.Default`；`--preview` 用隔离临时配置 `%TEMP%\FloatingLyrics\preview-config.json` 并走真实 `MaterialCapabilityService`。

### 5.3 测试锁定（本轮新增/改写，最终树全绿）

- Core：`GlyphMaterialPolicyTests`（Standard/0% → Standard、默认能力不可玻璃、7 门逐一缺失 → MaterialFallback、亚克力/磨砂配方明确不同、强度单调、100% 允许高透明无下限、默认 50% 为满配方一半、确定性与文化无关）、`GlassEffectParametersTests`（全维映射、`Matte` 映射/钳制、单调、差异）。
- App：`GlyphMaterialCacheTests`（Standard/0% 与旧基线逐字节一致；Fallback 无噪点/针孔、仅顶/左高光无暗边、RGB-only 颗粒、预乘、确定性、填充外不变、内侧描边不透出、亚克力/磨砂差异；`FillMask` 纯白覆盖、`Shell` 保外描边/光晕/染色/高光且无不透明填充、折光/色散分离测量、光晕跟随字色）、`LineCompositorTests`（`RenderGlass` 遮罩/叠加层在变换、淡出、切片/雪花、色差下同形变、遮罩保持纯白、叠加层内部无不透明填充、拒绝非法计划/缓冲）、`GlassFillEffectTests`（中性填充矩阵：模糊/提白/Matte 对比与饱和、精确转移公式、alpha 直通、钳制）、`MaterialCapabilityServiceTests`（门控、懒探针、只探一次、失败只记一次且不抛、降级后材质关回可恢复、环境切换触发 Changed）、`StageRendererTests`（合成壁纸仅在活动材质显示、随渲染时间动画、材质/强度/封面取色差异、壁纸细节（星尘/散景局部对比）被 σ30 模糊基线压平、磨砂乳白哑光 vs 亚克力鲜明、重建保留进度）、`AppearancePanelTests`（回退提示仅在活动材质且玻璃不可用时显示、随能力/外部重载/重置刷新；材质控件与强度联动、封面取色禁用规则）。
- 真实 HostBackdrop/Win2D 合成器与单文件自解压不依赖 xunit 桌面会话，由 §4 的 Session 1 冒烟与实机验收覆盖。

## 6. `tools/measure-memory.ps1` 口径/阈值更新

相对 `45677a4` 的精确改动（仅此脚本的逻辑改动，其余为文档）：

1. 头部 `.DESCRIPTION`：`Memory acceptance gate: Task Manager private working set max <= 100MB.` 改为 ADR-0014 真实玻璃口径——播放时 `Task Manager private working set max <= 150MB`；仍报告平均值但仅对峰值设门；注明取代 2026-12 内存优化的 55/60MB 旧线并退役脚本原先打印的 100MB 占位阈值。
2. 新增常量 `$PrivateWorkingSetBudgetMB = 150`。
3. 末尾 Gate 块：对 `TaskManagerPrivateBytes` 用 `Measure-Object -Minimum -Maximum -Average` 统计，输出
   `Gate: Task Manager private WS max X MB (avg Y MB)  ->  PASS (<= 150MB)` 或 `OVER BUDGET (> 150MB)`，并追加一行 `Budget: peak private working set <= 150MB while playing (ADR-0014 real-glass acceptance line).`；无样本时不打印 Gate。
4. 其余采样（每 5 秒 `WorkingSet64`/`PrivateMemorySize64`/`Task Manager private WS`/CPU ms/s/句柄数）、CSV 导出与默认参数（`-Minutes 10`、`-ProcessName FloatingLyrics`、默认输出路径）均未变，用法不变。

验证：Windows 上 `pwsh 7` 语法解析 0 错误；以 `-Minutes 1` 对既有进程做 1 分钟只读采样，Gate 行按新口径输出 `OVER BUDGET (> 150MB)` 并打印 Budget 说明（该次仅为脚本自检，采样对象是用户既有旧实例，不作为本次验收数据）。`CLAUDE.md` 与 `README.md` 已同步为 150MB 峰值口径，并注明旧 55/60MB 只适用于标准/烘焙路径。

## 7. 待用户完成的桌面目视与内存实测步骤

自动化按惯例未启动完整应用、未改动用户 `%APPDATA%\FloatingLyrics\config.json`，也未替换桌面既有运行实例。新构建沿用同一份用户配置；旧配置缺少新字段时自然落默认（材质＝标准、强度＝50%、封面取色＝关），升级后默认观感不变。建议先备份 `%APPDATA%\FloatingLyrics\config.json`。

### 7.0 运行新构建（不覆盖既有 exe）

任选其一：

1. 直接运行发布到普通目录的单 exe（推荐，也顺便验证 §7.1 单 exe 项）：
   ```powershell
   cd C:\Users\11355\Documents\MyPorjects\FloatingLyrics\.claude\worktrees\gm-47
   dotnet publish src\FloatingLyrics.App\FloatingLyrics.App.csproj -c Release -r win-x64 --self-contained true `
     -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=false -p:IncludeNativeLibrariesForSelfExtract=true `
     -o C:\Users\11355\Documents\fl-acceptance\real-glass
   C:\Users\11355\Documents\fl-acceptance\real-glass\FloatingLyrics.exe
   ```
   （发布到仓库外的普通目录；若仓库目录带 Low 完整性标签，见 `CLAUDE.md`「已知边界」——自解压可能报错误码 5，单文件 exe 应放在普通目录运行。）
2. 或从 worktree 运行（不产出独立 exe；该 worktree 会被自动化 helper `git reset --hard` 同步，勿在其中保存手工修改）：
   ```powershell
   cd C:\Users\11355\Documents\MyPorjects\FloatingLyrics\.claude\worktrees\gm-47
   dotnet run --project src\FloatingLyrics.App\FloatingLyrics.App.csproj -c Release
   ```

> 说明：`gm-47` 是自动化同步用的 worktree，可能停在验收基线或 WIP；最终交付以集成分支 `feat/real-glass-material` 的 `45677a4` 与 `ticket/47-acceptance` 文档提交为准。运行前可先 `git -C <worktree> log --oneline -1` 核对。

### 7.1 单 exe 与启动检查（对应 AC 2）

1. 把发布目录中的 `FloatingLyrics.exe` 单独复制到一个空目录（不带 `.pdb`，不带任何 DLL），运行它；确认目录里只有这 1 个 exe，程序正常启动并在托盘出现图标。
2. 首次启动会在 `%TEMP%\.net\FloatingLyrics\<hash>\` 自解压原生库（含 `Microsoft.Graphics.Canvas.dll`）；可查看该目录确认 Win2D 原生组件来自 exe 内嵌。
3. 在设置 → 外观选择「亚克力」播放一首歌，确认亚克力生效（说明 Win2D/CanvasDevice/Composition 激活成功）；若当前环境被判定不可用，设置页会提示并走回退（见 §7.5）。

### 7.2 真实桌面玻璃走查（亚克力/磨砂 × 0/50/100，动态背景）

1. 播放网易云歌曲（建议用带封面、有逐字歌词的曲目），并让桌面背景处于动态状态（播放 MV、滚动网页、动态壁纸或拖动窗口经过歌词后方）。
2. 托盘 → 打开设置 → 外观 →「材质」：
   - 选「标准」：强度行禁用变淡；桌面歌词与升级前一致。
   - 选「亚克力」：强度 0% 应与标准完全一致；50%（默认）时字形笔画内部应实时透出被模糊的桌面颜色/明暗，背景变化时字内模糊画面实时跟随；可见顶/左柔和清漆亮边、底/右细暗边；放大看边缘可有极轻的 1–2px 冷暖彩边。字外与笔画之间仍显示正常桌面，没有整块矩形或背景板。
   - 选「磨砂」：同强度下比亚克力明显更乳白、低彩、低对比、更糊；无明显镜面高光；外描边/光晕保持清晰轮廓。100% 接近乳白低对比属预期。
   - 0% / 50% / 100% 逐档对照：越高背景模糊透出、染色与光学质感越强；100% 字心可高度透明（不设可读性下限），可配合描边/光晕/降低强度保持可读。
3. 检查动态跟随：歌词存在期间背景画面变化（切 MV 画面、滚动网页），玻璃字形内应实时变化，无需重启或重出歌词。

### 7.3 外观叠加与动画对齐

1. 叠加检查：描边开/关（内侧描边不应从玻璃下透出）、光晕开/关（外侧描边与光晕仍清晰、光晕颜色跟随最终字色）、随机彩色（逐字/逐行颜色与玻璃染色叠加）、整体透明度、字号随机（整句/逐字）、随机 3D 透视、鼠标视差透视、漂浮/抖动。
2. 打开译文副行（设置 → 歌词文本 → 翻译副行）：确认译文行与主行使用同一套玻璃材质与颜色规则。
3. 观察逐字弹出、整句随机字号、3D 投影、鼠标视差、抖动、入场（弹性/旋转/飞入/彩色）、退场（淡出/散开/上浮/缩小/反向/尘埃/故障色差/切片/雪花）与显示期故障抽动：玻璃区域应始终与填充像素精确重合，无错位/残影/残框；退场时玻璃随字形一起移动/淡出/消失。
4. 若在 120 DPI（125%）或其它每显示器 DPI 下使用：玻璃与描边/光晕/排版仍像素对齐、不放大不裁切（自动化仅在单显示器 120 DPI 的 VM 上验证过）。

### 7.4 封面取色与 `--preview`

1. 设置 → 外观 → 颜色：开启「封面取色」（默认关）。单色模式取封面主色、随机彩色用 5 色封面调色板；玻璃下该颜色作为玻璃染色层与光晕颜色，描边颜色仍由描边设置决定；色块显示真实取色（无播放/无封面显示演示调色板），舞台同步演示。
2. 播放有封面的歌确认取色生效；再播放无封面曲目确认回退手动颜色；切歌首句使用新歌取色；关闭封面取色后手动颜色原样恢复。
3. `--preview`（使用隔离临时配置 `%TEMP%\FloatingLyrics\preview-config.json`，不读写 `%APPDATA%` 用户配置，循环播放示例歌词 20 秒后退出）：在临时配置写入包含活动材质的最小配置后运行，例如：
   ```json
   { "appearance": { "material": "acrylic", "materialStrength": 0.5, "coverTint": true, "colorMode": "randomColor" } }
   ```
   ```powershell
   dotnet run --project src\FloatingLyrics.App\FloatingLyrics.App.csproj -c Release -- --preview
   ```
   确认预览歌词同样显示真实宿主背景玻璃（封面取色用演示封面调色板）；将 `material` 改为 `frosted` 可对比；删除临时文件恢复默认预览。
4. 任务栏小组件、托盘菜单与设置窗口自身外观不应因本功能变化。

### 7.5 设置舞台、不可用提示与强制回退

1. 设置 → 外观：舞台在选中亚克力/磨砂时应显示内置合成动态壁纸（极光：四角渐变 + 流动色团 + 柔光带 + 散景光斑 + 星尘微光，不含棋盘格或暗块）与玻璃预览，随材质/强度/封面取色实时变化；标准材质下舞台与旧版一致（无合成背景）。确认舞台预览为合成背景近似，不采样真实桌面。
2. 强制回退（任选其一，验证完整应用）：
   - 在 Windows「设置 → 个性化 → 颜色」关闭「透明效果」，然后切换一次材质或任意外观设置触发重检：桌面歌词应切换为干净的烘焙半透字形（无改变透明度的噪点/针孔与脏暗边，仅柔和染色、顶/左微高光与轻噪点），设置 → 外观「材质」下出现提示「当前环境不支持真实玻璃效果，已使用简化材质」；重新开启透明效果并再次切换设置后应恢复真实玻璃。
   - 或在开启省电模式 / 高对比度后触发重检，同样应回退并显示提示。
   - Windows 10 或不支持合成的虚拟机/远程桌面环境天然走回退；Win2D 激活/自解压/CanvasDevice 失败路径由单测与 harness 强制失败覆盖（§4.3），日常无需手工制造。
3. 回退状态下确认：亚克力与磨砂仍有可区分观感、描边/光晕/随机彩色/封面取色/动画仍正常、不崩溃；标准材质不受影响。

### 7.6 设置面板回归

确认「材质」分组（标准/亚克力/磨砂）、材质强度滑杆+数值框（0–100，默认 50，步进/钳制正常）、封面取色开关与只读色块等控件与升级前一致，不需要重新学习操作；「恢复默认」回到标准/50%/封面取色关；重启后材质、强度、封面取色设置保留。

### 7.7 完整应用内存与帧率实测（对应 AC 4）

1. 用 §7.0 的新构建正常播放网易云歌曲（歌词可见），覆盖典型使用场景：标准材质一段，亚克力 50% + 封面取色一段，磨砂 50% 或 100% 一段；**关闭设置窗口后**开始采样（符合验收线口径）。
2. 在完整应用仍在运行时执行：
   ```powershell
   pwsh -File tools\measure-memory.ps1 -Minutes 10
   ```
   读取 `Task Manager private WS` 的 `avg` 与 `max` 与 `Gate:` 行：验收线为**峰值 max ≤ 150MB**（avg 记录留档，不单独设门）。CSV 默认写到仓库 `artifacts\memory-FloatingLyrics-<时间戳>.csv`。
3. 记录采样时长、场景（标准/亚克力/磨砂、强度、是否封面取色/随机彩色）、avg/max、CPU ms/s 与主观帧率（播放/切歌/动画是否稳定流畅、保持 60fps 不卡）。如超线：说明是「标准」还是「真实玻璃」场景超线，并记录峰值出现时机（切歌、进出场、打开/关闭设置页、多行同时显示等），以便评估优化（参考风险：探针最小进程峰值约 132MB，完整应用余量有限；每行玻璃呈现器另持有两张行大小的托管层缓冲）。
4. 把结果补入本记录 §2 #4 与 §7.7 即可定稿。

## 8. 备注、遗留与风险

- **未执行/待用户**：完整应用桌面目视（§7.1–§7.6）、完整应用内存与帧率实测（§7.7）；本记录不代填。
- **环境与采集限制**：#45 harness 在最终树复跑 26/28，2 条失败是既有目标机 `WPF 背景窗不出现在 GDI BitBlt 截图` 的采集伪影（`notes/ticket46-smoke.md` §6 已记录）；玻璃内部跟随桌面变化的判定仍通过，最终树的像素级背景判定以 #46 harness 的 WinForms/GDI 受控背景 32/32 为准。
- **120 DPI 与多显示器**：仅在单显示器 2560×1440、系统 DPI 120（125%）的 Windows 11 VM 上验证；多显示器/混合 DPI、其它 GPU/驱动、远程桌面与长时间稳定性未实机验证。
- **DWM 模糊 vs Win2D 补充模糊**：桌面亚克力的主体模糊来自 DWM 宿主背景（约 σ≈30px），recipe 的 `BlurAmount`（3 vs 18 DIP）是叠加补充量；桌面亚克力 vs 磨砂的主要可辨差异来自哑光转移（去饱和/对比压缩）、雾面染色与清漆/边缘光学。舞台是软件模糊近似（2px 基准代表 DWM 模糊），模糊绝对量不与桌面逐像素等同，但使用同一配方与同一 Shell 光学层。
- **边缘折光/色散**：为壳层叠加近似，不是 `DisplacementMapEffect` 物理位移；边缘彩边很轻（100% 亚克力外圈 alpha ≤~0.17、50% 约 0.08），4× 放大可见、1:1 下克制。
- **磨砂 100%**：接近乳白低对比，属「最强磨砂」而非透明取向，为设计预期；材质强度 100% 不保证可读性。
- **设备丢失（DeviceLost）**：仅做逻辑接线与编译/单元验证，未在实机强制触发驱动重置；预期路径为当前帧 `Present` 抛错 → `ReportGlassFailure` 一次性降级 → 整层重建为干净回退（与 §4.3 强制失败同一代码路径）。
- **内存与 LOH**：探针最小进程峰值约 132.1MB（`notes/composition-probe-results.md`，是探针不是完整应用），完整应用预算 ≤150MB 余量有限；每行 `CompositionGlassPresenter` 持有 `_maskBuffer`/`_overlayBuffer` 两张行大小托管缓冲（冒烟 384×235 约 360KB/张，超过 85KB 进入 LOH），随行 `Dispose` 释放；`GlyphBitmapCache` 预算仍为 4MB。完整应用内存需按 §7.7 实测；若超线优先排查切片与材质组合场景。
- **单 exe 自解压**：`%TEMP%\.net` 不可写（Low 完整性目录、受限环境）时依赖能力检测回退到材质回退；Win11 正常环境下单 exe 内嵌 Win2D 已由同构 harness 验证。
- **GLOSSARY 与 ADR**：6 个相关词条（字形材质/亚克力材质/磨砂材质/材质强度/材质回退/封面取色）逐条与最终实现一致，本轮未改；ADR-0014 与实现一致，未改；ADR-0013 已在 #43 标注字形材质部分被 ADR-0014 取代、封面取色语义保留。
- **仓库文档修正**：`README.md` 原先的「平铺发布 5 个原生 DLL + zip」与当前 `FloatingLyrics.App.csproj`（`IncludeNativeLibrariesForSelfExtract=true`、单 exe）及 `CLAUDE.md` 不一致，本轮按单 exe 现状重写发布说明；`tools/measure-memory.ps1` 旧 100MB 占位阈值已一并更新。
- **未改功能性源码/测试**：相对 `45677a4` 仅 `README.md`、`CLAUDE.md`、`tools/measure-memory.ps1` 与本记录。

## 9. 复现步骤

1. 在 `ticket/47-acceptance` 分支（基于 `feat/real-glass-material` tip `45677a4`）确认相对基线只含文档与 `tools/measure-memory.ps1`：`git diff --stat 45677a4..HEAD`。
2. 全量测试：`bin/win-sync.sh <wt/t47> gm-47`（等价 `dotnet test FloatingLyrics.sln -c Debug --nologo`），预期 Core 509 / App 785，0 失败、0 跳过（共 1294）。
3. Release 构建：`bin/win-sync.sh <wt/t47> gm-47 --build`，预期 0 错误、2 条 `WFO0003`。
4. 单 exe 发布：在 `gm-47` 执行 §4.1 命令到 `.claude\tmp\t47publish`，预期仅 `FloatingLyrics.exe`（205,207,082 字节，SHA256 见 §4.1）与两个 `.pdb`，DLL 数 0。
5. Session 1 冒烟：`t46smoke` 以单文件参数发布、仅复制 `FloatingLyrics.Probe.exe` 到空目录、用 `run-task.ps1` 注册交互任务运行，输出到自有目录，预期 `SUMMARY pass=32 fail=0`；`t45smoke-final` 同理，预期 `pass=26 fail=2`（2 条为 WPF 背景窗 BitBlt 采集伪影）。
6. 用户按 §7.0 运行新构建（或单 exe），完成 §7.1–§7.6 目视与 §7.7 内存/帧率实测，把结果补入 §2 对应行。


## 10. 2027-01-02 代码复核修订（`fix/glass-review`，基线 `d2d0a45`）

针对 #42 双轴代码复核结论做的单次修复（`fix(review): address glass material review findings (Refs #42)`）。本轮只改源码/测试/文档，不改 ADR 决策与配置语义；单 exe、Win2D 无 NuGet、Standard 逐字节一致、无 alpha 针孔等既有约束保持不变。

### 10.1 复核项与落地

| # | 复核项 | 落地 |
|---|---|---|
| 1 | 远程会话门缺失 | `MaterialEnvironment.RemoteSession` + `GlyphMaterialCapabilities.RemoteSession`；`DetectEnvironment` 用 `GetSystemMetrics(SM_REMOTESESSION)`；远程会话下 `GlassCompositorAvailable`/`CanUseRealGlass` 均为 false；`MaterialCapabilityServiceTests` 增 `remote` 门用例。 |
| 2 | 玻璃行尘埃退场被静默换成淡出 | 移除 `BeginFade` 的 `Glass → Fade` 替换；`TryStartDust` 对玻璃行用 `GlassDustSnapshot.Compose` 把最后一帧白色 `Mask` + `Shell` 叠加层合成到预乘 BGRA 快照（壳层原像素在上，其下为代表性半透明实色填充：字形 `BaseColor` 经配方雾感 `LuminosityOpacity × MaterialHazeWhiteMix(0.45)` 提白、alpha = 覆盖率 × `(1 − Translucency)`），交给同一个 `DustExit.Create`/粒子表面、墨迹裁剪与逐字 `glyphWidths`。真实宿主背景不可软件抓取，该填充为**有文档记录的近似**（尘埃表面是分层窗口，粒子下可见真实桌面）。新增 `GlassDustSnapshotTests`（合成/预乘/确定性/越界/喂给 `DustExit` 的墨迹与逐字映射）。 |
| 3 | 回退提示误报（有能力机器尚未准备歌词行） | `SettingsWindow` 在打开时与每次配置变化时调用 `GetCapabilities(IsMaterialActive(appearance))` 触发懒探针；只有廉价门关闭、探针失败或已降级时 `Resolve` 才得 `MaterialFallback` 而显示提示。`SettingsWindowTests` 增两个用例（Standard 打开→选亚克力触发一次探针且不显示提示；打开时已是活动材质先探针再判断提示），实际降级仍立即显示提示。 |
| 4 | 材质强度缺少渐变填充不透明度 | `Shell` 新增实色承托：`ShellFillCarry(strength) = (1 − strength)^4`（`ShellFillCarryPower = 4`），以字形色预乘在染色/光学膜之下。2% ≈0.92、10% ≈0.66、50% = 6.25%、100% = 0：刚过 0% 贴近标准实色，随强度升高背景逐步透出；100% 不含承托，无读性下限。`GlassEffectParameters` 合并后删除了未被消费的 `SurfaceOpacity`。测试：`GlyphMaterialCacheTests.GlassShell_LowStrengthCarriesTheOpaqueGlyphFill_AndRevealsTheBackdropGradually`（2% 近不透明且直色≈`#2E86C1`、2%→10%→25%→50% 递减、50%→75%→100% 染色膜回升、预乘）；`StageRendererTests.MaterialPreview_LowStrength_StartsCloseToStandardAndRevealsTheBackdropGradually`（舞台 2% 贴近标准填充色、25%/100% 逐步远离）。 |
| 5 | 运行时探针未被廉价门控且永不释放 | `MaterialCapabilityService.EnvironmentAllowsGlass(environment)`（Win11、非远程、透明效果开、非高对比、非省电、自解压目录可写）；`GetCapabilities` 仅在 `materialActive && 廉价门全开 && 未探测 && 未降级` 时探针。`GlassCompositionHost.Reset()` 真正释放：解绑 `DeviceLost`、Dispose `CompositionGraphicsDevice`/`Compositor`、`ShutdownQueueAsync()` 关闭专用线程、Dispose `CanvasDevice`（Win2D 共享设备弱引用缓存，下次 `GetSharedDevice()` 重建），并递增 `Generation`；`Refresh` 在材质关闭或廉价门关闭时释放宿主并清空探针/降级状态，`Dispose` 同样释放；`Create()` 失败时清理已建的设备/合成器/线程。通过 `IGlassHostLifetime` 接缝注入测试替身。测试：任一廉价门关闭 `0` 次探针；材质关闭 / 廉价门关闭 / `Dispose` 释放宿主且重新激活重新探测；探测失败也释放。 |
| 6 | DeviceLost 清理与空闲回退 | `OnDeviceLost` 在锁外释放旧宿主资源（设备/合成器/线程）并触发静态 `Invalidated`；`MaterialCapabilityService` 订阅 `Invalidated`（在服务构造时的 `SynchronizationContext` 上）→ 单次 `ReportGlassFailure`（重复通知只生效一次）→ `Changed` → `OverlayManager.RefreshStyle()` 重建所有玻璃行为回退，因此**空闲/静态行**在设备丢失后也会主动回退，不再依赖下一次 `Present`。测试：`HostInvalidated_DegradesOnceProactively_EvenWithNoPresentingLine`、`Dispose_ReleasesTheHostWhenGlassHadBeenProbed`。 |
| 7 | 舞台模糊与桌面不一致 | 模型改为 `StageRenderer.GlassBlurSigma(recipe) = sqrt(30² + BlurAmount²)` 虚拟像素（`DwmBackdropBlurSigma = 30`，与原探针 DWM 等效 σ≈30px 及 Win2D 高斯补充量一致）：亚克力 100% = √909 ≈ 30.15、磨砂 100% = √1224 ≈ 34.99（比 ≈1.16，而非旧 `2 + 3×DIP` 封顶 28 的夸大比例）；实现由可分离高斯改为三趟滑动窗口盒式模糊（三盒方差匹配 σ²，O(1)/像素，基线 σ30 与旧 2px 同样便宜）。舞台测试改为锁定 σ 模型、24px 棋盘格被 σ30 基线压平（残余 < 2/116）、低强度贴近标准与强度渐变。 |
| 8 | 舞台重复手写转移公式 | `CompositeGlass` 改用 `GlassEffectParameters.CreateTransfer()` 返回的 `GlassFillTransfer.Apply`；Win2D `Matrix5x4` 由 `GlassFillEffectFactory.BuildColorMatrix` 从同一转移拷贝。 |
| 9 | `RenderGlass` 与 `DrawGlyphs` 重复字形循环 | 抽出 `LineCompositor` 内部 `ProjectedQuadEnumerator`（`ProjectQuads`），统一跳过不可见帧、构造平面 bounds、投影与译文合成帧；`Render` 与 `RenderGlass` 两层都走它。 |
| 10 | `OverlayManager` 重复 11 参 `LinePreparation.Plan` 调用 | 抽出私有 `PlanLine(line, lineIndex, config, dpiScale, monitor, capabilities)`，初始准备与玻璃呈现器失败回退共用。 |
| 11 | 重复方向光公式与 `Fallback*` 常量命名 | `GlyphBitmapCache.MeasureDirectionalLight` + 共享常量 `HighlightSigmaFraction 0.03`、`LeftLightShare 0.55`、`DirectionalStart 0.08`、`DirectionalFull 0.55`（回退填充与玻璃壳层共用）；回退专用的仅剩 `FallbackSheenWhiteMix`、`FallbackGrainScale`；清理填充雾感常量改名 `MaterialHazeWhiteMix`（被尘埃快照复用）。 |
| 12 | 投机/死 API | `GlassEffectParameters` 合并为唯一的配方→填充效果映射（`BlurAmount` 上限 24、`LuminosityLift = 0.30×LuminosityOpacity`、`Contrast = 1−0.55×Matte`、`Saturation = 1−0.65×Matte`，`FromRecipe` 钳制，`CreateTransfer()`），删除 App 侧重复的 `GlassFillEffectPlan` 与 `GlassEffectParameters.FromMaterial`；删除未用的 `GlyphMaterialResolution.IsStandard/IsGlass/IsFallback`。Core/App 测试同步改写。 |
| 13 | 其他 | `MaterialCapabilityService.IsMaterialActive` 去掉冗余 `Material != 0`；探针失败日志合并为同一常量文案；更新 `AppearancePanel`/`LinePreparation` 过时注释；`CLAUDE.md`/`README.md` 中壳层内部 alpha 更新为当前常量（100% 亚克力 ≈0.31、磨砂 ≈0.52），并补充承托曲线、远程门、尘埃及舞台 σ 模型说明。 |

### 10.2 测试与构建（最终树）

- `dotnet test FloatingLyrics.sln -c Debug --nologo`（Windows，helper `gm-fix`）：Core 515 / App 804，共 1319，0 失败、0 跳过（#47 时为 1294；新增/改写见 §10.1）。
- `dotnet build FloatingLyrics.sln -c Release --nologo`：0 错误、2 条既有 `WFO0003` 警告。

### 10.3 Session 1 冒烟复跑（现有 t46 harness，针对最终代码）

同一份 `work/t46smoke` 源码（仅把工程引用路径指向最终 worktree）以同样的单文件方式发布后在 Session 1 交互任务运行，产物存 `notes/fix-glass-review-smoke/`（`log.txt` + 16 张截图）。结果 **31/32 通过**：

- 100% 用例与 #47 / #46 记录**逐项一致**（carry=0，光学未变）：`acrylic_100` 亮度 180.2 / 彩度 38.9 / 细节保留 0.155 / 顶缘 209.3 / 底缘 172.0；`frosted_100` 209.6 / 3.1 / 0.039 / 210.5 / 207.5。
- 50% 用例按预期的承托变化小幅移动（50% 承托 6.25% 字形色提亮并略压细节）：`acrylic_50` 162.3 / 51.4 / 0.198（原 156.1 / 54.9 / 0.212）；`frosted_50` 178.6 / 20.5 / 0.116（原 173.6 / 21.9 / 0.125）；封面染色的逐单元色偏、亚克力清漆顶缘、磨砂哑光/去饱和、对齐/墨迹外逐像素一致、窗释放等断言全部通过。
- 唯一失败：`light/dark background: acrylic keeps the dark checker much darker than the light checker` —— 该 harness 硬阈值要求 50% 亚克力浅格−深格亮度差 `> 60`，本次实测 `220.3 − 160.4 = 59.9`（#46 时为 218.1 − 154.2 = 63.9）。原因是新增的 50% 实色承托（白色字色 6.25%）把深色半区略微提亮（154.2 → 160.4），属于强度渐变承托的预期效果，不是光学/对齐回归；未修改该临时 harness 的阈值来“凑通过”。

### 10.4 遗留风险

- **真实设备丢失 / 真实 RDP 会话**未实机触发：设备丢失路径（释放共享宿主 + `Invalidated` 主动降级）由 `IGlassHostLifetime` 替身单测锁定，真实 `CanvasDevice.DeviceLost` 与远程会话检测（`GetSystemMetrics(SM_REMOTESESSION)`）仅编译与逻辑验证。
- **玻璃尘埃快照**是软件近似：快照不含真实模糊桌面，用半透明字形色填充替代（50% 亚克力总 alpha ≈ 0.7×覆盖率）；未在实机目视 0.4–0.6s 的尘埃过程，仅单测锁定合成与 `DustExit` 输入。
- **50% 承托**带来上述细微亮度/细节偏移（§10.3），默认观感仍以 50% 为基准；若用户偏好更贴近旧 50% 数值可调低 `ShellFillCarryPower` 的常数（当前 4）。
- **舞台模糊**为 σ 匹配的三盒近似，绝对核形状与 Win2D 高斯略有差异；壁纸的星尘/散景细节在 σ30 下被压平属与桌面一致的预期（§10.5 起背景已由 24px 棋盘格换为极光壁纸）。

### 10.5 验收反馈修订：舞台合成背景由棋盘格改为极光壁纸（`fix/stage-backdrop`，基线 `7acd653`）

验收反馈：设置 → 外观的亚克力/磨砂舞台预览出现「密密麻麻的黑色方块」。#44/#46 为让模糊有可见的高频纹理，在合成背景上叠了一层 24px 硬棋盘格（暗格 ×0.45、覆盖整个 1280×720 舞台）。它是有意的测试背景，但观感被读作渲染缺陷，故整体替换（不改变任何桌面合成/玻璃光学逻辑，不改变舞台模糊模型）：

- **背景**（`StageBackdrop`，重写）：合成「极光壁纸」——紫/玫红/青/琥珀四角渐变（缓慢漂移）+ 3 个大色团 + 6 枚柔边散景光斑 + 2 条丝状柔光带（薰衣草白横扫下半、天蓝弧过左上，随时间缓移）+ 约 117 颗按 64px 单元哈希散布的闪烁星尘（暖白/浅金/浅青，半径 4–8.5px，缓慢明灭）。无棋盘格、无平铺网格、无硬边；输出通道钳制在 `[MinimumChannel = 0.14, 1]`，不再有暗块（实测整幅平均亮度约 0.45–0.51、最低像素亮度约 56–75，色调以饱和紫/玫红/青/琥珀为主，色度均值约 75–100/255，远高于旧棋盘格的 ~15）。光斑与光带多分布在四角与上下，初始 0–6 s 的歌词带保持中间调，文字更易读，也让磨砂的乳白提亮在默认 50% 下仍可辨（`MaterialPreview_FrostedIsMilkyAndMatteWhileAcrylicStaysVivid`：磨砂 50% 亮度 180.6 vs 亚克力 167.7、100% 210.5 vs 185.0；彩度 21.2 vs 49.6、4.5 vs 39.2）。仍为纯时间函数（`Create(seconds)` / `Evaluate(frame, x, y)`），逐像素无三角函数、无除法、无分配；`StageRenderer` 仅更新注释（锐利背景 1/2 评估 + 最近邻 2×，柔化背景 1/4 评估 + `GlassBlurSigma(recipe) = sqrt(30² + BlurAmount²)` 三趟盒式模糊，玻璃合成未动）。
- **测试**（`StageRendererTests`）：`MaterialPreview_CheckerBackdrop_IsFlattenedByTheDesktopBlurBaseline` + `MeasureCheckerContrast`（依赖棋盘格亮/暗格亮度分组：亮格 ≥130、暗格 ≤90）改写为 `MaterialPreview_BackdropDetail_IsFlattenedByTheDesktopBlurBaseline` + `MeasureBackdropDetail`：按**裸背景**自身的局部高通（中心亮度 − 轴向 2px 处四邻域均值；背景处处锐利故分类唯一）把玻璃填充内部像素（3×3 全为玻璃）分成「细节峰」（`detail ≥ 2.5` luma，来自星尘与散景边缘）与「平缓」（`|detail| ≤ 0.6`）两组，比较玻璃帧与裸背景两组均值的亮度反差。实测（fontSize 96，Acrylic/Frosted × 0.5/1.0）：裸背景反差 47.62 / 47.61 / 46.97 / 46.91 luma（填充内部约 7850px，其中细节峰 52–54、平缓约 7600），玻璃帧反差 1.87 / 1.37 / 1.22 / −0.23 luma，即 ≥96% 的壁纸细节被 σ30 基线压平（断言：反差 < 背景反差 25% 且绝对值 < 8 luma；背景反差 > 20、细节峰 ≥ 12、平缓 ≥ 200、内部 > 500）。其余舞台测试未改阈值全部通过；测试总数不变。
- **验证**（`gm-stage` Windows worktree，提交 `fix(stage): replace checkerboard stage backdrop with aurora demo wallpaper`，Refs #42）：`dotnet test FloatingLyrics.sln -c Debug --nologo` → Core 515 / App 804，共 1319，0 失败、0 跳过；`dotnet build FloatingLyrics.sln -c Release --nologo` → 0 错误、2 条既有 `WFO0003` 警告。
- **文档**：`README.md`、`CLAUDE.md`、本记录 §5.2/§5.3/§7.5/§10.4 的舞台背景描述改为极光壁纸；ADR-0014 为决策记录未改（其中「渐变/棋盘/动态图案」是当时的举例）。
- **遗留**：新壁纸的 `Evaluate` 比旧 3 色块版重（9 个光斑 + 2 条光带 + 1 次星尘格查询）；同机临时基准（已移除，Release、Windows VM）：1280×720 玻璃预览帧约 13.7 ms（亚克力首帧含 JIT 约 22 ms），其中 `StageBackdrop.Evaluate` 两趟共 288k 像素约 11 ms；旧版估计约 8.5 ms/帧。玻璃预览在旧版已超过舞台 8 ms 单帧预算（降级策略只减少槽位重绘、背景仍每帧重建），本次约增 +5 ms/帧，仅存在于设置页活动材质预览；未在低配机/真实用户桌面机实测帧时间。
