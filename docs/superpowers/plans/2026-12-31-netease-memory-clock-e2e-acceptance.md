# 2026-12-31 网易云内存时钟 Windows 实机端到端验收（Issue #7）

- 工单：GitHub Issue #7「Windows 实机端到端验收」
- 分支：`ticket/7-e2e-windows`，基线 `feat/netease-memory-clock` tip `58da3b3`（#2～#6 实现已并入）
- 验收时间：2026-12-31 21:11～21:24（Asia/Shanghai）
- 验收方式：macOS 本机无 dotnet，编译/测试/探针全部经 ssh 别名 `win-powershell` 在 Windows 主机执行；无头会话（session 0）与桌面会话（session 1）分别取证。
- 结论摘要：全量单测全绿（Core 278 + App 504，站点 115）；SMTC 会话识别、内存时钟真实命中、SMTC 0/0 下由内存快照合并仲裁、播放中进度单调前进、暂停后读数冻结、降级到**安全无进度模式**均取得实机证据；GUI 歌词层/进度线的秒级时序、拖动与开关关闭的实机交互在无头环境下不可测量，按未实测记录并附复跑步骤；发现 1 处退避阶梯推进缺陷（D1）与 1 条待观察项（D2），未在本票修改产品代码。

## 1. 验收环境事实

| 项 | 事实 |
|---|---|
| Windows 主机 | `.NET SDK 10.0.405`，PowerShell 7.6.11，账号 `power_2024\11355`（High Mandatory Level，Administrators） |
| 会话拓扑 | ssh 会话落在 session 0（services，不可见桌面）；用户桌面在 session 1（console，已登录 11355）。SMTC 会话按会话隔离，session 0 看不到 session 1 的媒体会话 |
| 网易云客户端 | `C:\Program Files\NetEase\CloudMusic\cloudmusic.exe`，ProductVersion 3.1.46.205697；验收期间 3 个 `cloudmusic` 子进程（PID 1112 / 83032 / 86096，均 10:47 启动），均加载 `cloudmusic.dll` |
| 构建目录 | `C:\Users\11355\fl-build\ticket-7`（仓库外；源码由 macOS worktree 经 tar 同步） |
| 用户配置 | `%APPDATA%\FloatingLyrics\`（`config.json` / `song-matches.json` / `update-state.json`）；验收前已备份到构建目录 `config-backup\`，验收结束后比对一致 |
| 关键限制 | 从 ssh 直接启动的 GUI 进程落在 session 0 不可见桌面；session 1 的只读探针经计划任务（Interactive principal，11355）投递执行，可读取 SMTC 会话与进程内存 |

环境约束取证：session 0 内 `Probe smtc` 与 `Probe smtc --any` 均报「未检测到可用的 SMTC 会话」；应用日志 21:11:34 / 21:11:48 记录 `SMTC poll failed: session manager request failed (COMException)`。这是 session 隔离所致，不是产品缺陷。

## 2. 全量测试结果

### 2.1 .NET 全量（Windows，Debug）

命令：`dotnet test FloatingLyrics.sln -c Debug`（同步到 `C:\Users\11355\fl-build\ticket-7` 后执行）。

尾部原文（UTF-8 回读，中文保持原样）：

```
已通过! - 失败:     0，通过:   278，已跳过:     0，总计:   278，持续时间: 207 ms - FloatingLyrics.Core.Tests.dll (net10.0)
已通过! - 失败:     0，通过:   504，已跳过:     0，总计:   504，持续时间: 2 s - FloatingLyrics.App.Tests.dll (net10.0)
```

- Core 278/278，App 504/504，失败 0。
- 构建仅有既有告警 `WFO0003`（app.manifest 高 DPI 设置由 API 配置），与本次改动无关。

### 2.2 站点内容测试（macOS 本机）

命令：`cd site && node --test tests/*.test.mjs`

```
# tests 115
# pass 115
# fail 0
# skipped 0
# duration_ms 484.035145
```

站点 115/115 全过。

## 3. 实机矩阵逐项

> 读数口径：`Probe netease-memory` 直接打印**内存时钟快照**（采样瞬间值，不外推）；`Probe smtc` 打印会话中心仲裁后的 `PlaybackSample`（SMTC 元数据 + 最新内存快照经 `PlaybackArbiter` 合并）。时间为 Windows 本机墙钟。

| # | 验收项 | 实测读数 / 日志证据 | 结论 |
|---|---|---|---|
| M1 | SMTC 识别网易云会话（session 1） | `Probe smtc`（session 1）输出 `SourceId=cloudmusic.exe`，`Prev=True / Pause=True / Next=True / Cover=True`；先后观察到三首曲目：`The Fox (What Does the Fox Say?) - Ylvis`（Paused）、`Alive - ReoNa`（Playing）、`Where Do We Go! - Ayumu Imazu`。应用日志：21:15:23 `SMTC track: 'The Fox ...' - 'Ylvis' (duration 0s, Paused, source=cloudmusic.exe)`；21:16:58 `SMTC track: 'Alive' - 'ReoNa' (duration 0s, Playing, source=cloudmusic.exe)` | 通过。session 1 内 SMTC 会话稳定可见；暂停状态下也注册会话，并非仅播放时可见 |
| M2 | 内存时钟只读命中真实客户端 | `Probe netease-memory`（session 0）首段：`[命中] 进度=1:04.179 时长=3:33.762 状态=暂停 歌曲id=27706564`，连续多拍一致。命中来自 `OpenProcess(PROCESS_VM_READ|PROCESS_QUERY_LIMITED_INFORMATION)` + `ReadProcessMemory`，产品代码无写内存/远程线程/注入调用（见 `Win32ProcessMemory.cs`、ADR-0001） | 通过。读到了真实客户端的进度、总时长、播放状态与歌曲 id |
| M3 | SMTC 时间轴 0/0 下由内存时钟驱动 | session 1 `Probe smtc`（Alive，Playing）：首拍 `Position=0:00.000 Duration=0:00.000`（原始 SMTC 0/0 时间轴），后续拍次为 `Position=0:25.400 … 0:34.530 Duration=4:18.517`——位置/时长与 `Probe netease-memory` 的内存快照一致（歌曲 id 1991006588）。应用日志 21:16:59 `NetEase memory clock read succeeded.`，随后 `Clock source: NoProgress` → `Clock source: NetEaseMemory` | 通过。会话中心把新鲜内存快照合并进样本，仲裁后时钟来源为**网易云内存时钟**；0/0 的原始 SMTC 时间轴不被当作有效进度 |
| M4 | 播放中进度实时前进 | Alive 期间内存快照：0:06.660 → 0:07.340 → 0:08.020 → 0:08.700 → 0:09.490 → 0:10.360 → 0:11.289 → 0:12.140 → 0:12.920 → 0:13.790 → 0:14.660，状态=播放，单调递增、无回跳；session 1 仲裁样本 25.400 → 34.530 同步前进 | 通过（内存层与合并样本单调前进）。未对照客户端界面秒差（见 M7） |
| M5 | 暂停后 2s 内不漂移 | The Fox 暂停基线：4 拍快照均为 `1:04.179 / 3:33.762 / 暂停`，跨约 6 秒位置不变；仲裁样本在暂停期间位置恒定 | 通过（读数层冻结）。界面对照未实测（见 M7） |
| M6 | 切歌后 ≤2s 识别新歌、清掉旧歌词 | 媒体键驱使下 SMTC 会话标题逐拍变为新曲目（The Fox → Alive → Where Do We Go!），会话中心识别新会话来源；应用日志每首各有一条 `SMTC track` 记录 | 部分通过。歌曲身份由 SMTC 标题/歌手进入会话中心（**曲目指纹**）；「旧歌词清除、新歌词加载」属于引擎层无头不可见，未直接观测（见 M8） |
| M7 | 播放/暂停/切歌/拖动进度读数与客户端界面差 ≤1s | 无头环境看不到桌面歌词层与客户端窗口，无法逐帧对照客户端界面；内存快照是客户端自身 AudioPlayer 读数，仲裁/外推由引擎与渲染层完成 | 未实测。复跑步骤见第 7 节 |
| M8 | 拖动后 ≤1.5s 歌词与进度线跟上 | 网易云会话**不可拖动**（`CanSeek=false` 不变量，ADR-0002），产品不提供拖动入口；无头环境也无法操作客户端进度条 | 未实测（受不变量与无头环境双重限制）。仲裁/位置重试由 `PlaybackArbiterTests`、`PlaybackClockTests`、`LyricSchedulerTests` 覆盖 |
| M9 | 关闭开关后 ≤1.5s 进入安全无进度模式（进度线隐藏、歌词停住） | 无头环境无法操作设置页开关；代码路径：`NeteaseMemorySampler.SetEnabled(false)` 立即释放进程句柄，仲裁层对网易云会话落到 `NoProgress`，歌词冻结、不按墙钟自走 | 未实测（GUI 交互）。单测覆盖：`SystemPanelTests.MemoryClockSwitch_ToggleOff_PersistsToConfig`、`AppConfigTests` 开关默认值/迁移、`PlaybackArbiterTests` 网易云无快照无时长 → `NoProgress` |
| M10 | SMTC 0/0 与内存缺失时降级安全无进度 | 应用日志 21:18:23（Where Do We Go!，内存扫描失败）：`Clock source: NoProgress`；21:14:05 首轮运行在内存命中前后出现 `NoProgress ↔ NetEaseMemory` 来源切换。仲裁单测：`Arbitrate_StaleMemory_NoSmtcDuration_Netease_IsNoProgress`、`Arbitrate_NoMemory_Netease_NoTimeline_IsNoProgress` | 通过（降级裁决与日志路径实机可见；冻结/隐藏进度线的 GUI 表现未实测） |

### 3.1 实机观察到的应用日志关键行（`%APPDATA%\FloatingLyrics\logs\app-20261231.log`）

```
21:14:04.835 [INFO] SMTC track: 'The Fox (What Does the Fox Say?)' - 'Ylvis' (duration 0s, Paused, source=cloudmusic.exe).
21:14:05.311 [INFO] NetEase memory clock read succeeded.
21:14:05.312 [INFO] Clock source: NoProgress.
21:14:05.312 [INFO] Clock source: NetEaseMemory.
21:14:05.710 [INFO] Lyrics loaded: song 27706564 (The Fox (What Does the Fox Say?) - Ylvis).
21:16:58.714 [INFO] SMTC track: 'Alive' - 'ReoNa' (duration 0s, Playing, source=cloudmusic.exe).
21:16:59.163 [INFO] NetEase memory clock read succeeded.
21:16:59.164 [INFO] Clock source: NetEaseMemory.
21:18:22.704 [INFO] SMTC track: 'Where Do We Go!' - 'Ayumu Imazu' (duration 0s, Playing, source=cloudmusic.exe).
21:18:23.153 [WARN] NetEase memory clock read failed: 特征码唯一匹配失败; backoff tier 2, next retry in 15s.
21:18:23.154 [INFO] Clock source: NoProgress.
```

## 4. 降级演练（故障注入与退避阶梯）

故障注入环境变量：`FL_NETEASE_MEMORY_FAULT`，取值 `pattern-miss` / `attach-fail`（读取于 `NeteaseMemorySession` 构造函数，`src/FloatingLyrics.App/Infrastructure/NeteaseMemory/NeteaseMemorySession.cs:22`）。

### 4.1 `pattern-miss`（会话 0，探针 25s 窗口）

原文输出：

```
网易云内存时钟探针（Ctrl+C 退出），逐拍打印原始读数与分类...
[扫描失败] 故障注入: pattern-miss；退避档位下次重试 5s
[扫描失败] 故障注入: pattern-miss；退避档位下次重试 5s
[扫描失败] 故障注入: pattern-miss；退避档位下次重试 5s
[扫描失败] 故障注入: pattern-miss；退避档位下次重试 5s
[扫描失败] 故障注入: pattern-miss；退避档位下次重试 5s
探针结束。
```

### 4.2 `attach-fail`（会话 0，探针 20s 窗口）

原文输出：

```
网易云内存时钟探针（Ctrl+C 退出），逐拍打印原始读数与分类...
[附加失败] 故障注入: attach-fail
[附加失败] 故障注入: attach-fail
（共 20 拍，均为附加失败，探针循环按 1s 间隔重试）
探针结束。
```

### 4.3 退避阶梯与恢复对照

| 预期（ADR-0003 / GLOSSARY 退避阶梯） | 实机观察 | 结论 |
|---|---|---|
| 失败按 5s → 15s → 60s 阶梯推进，到顶后每 60s 重试 | 故障注入下探针始终停在首档 5s（pattern-miss）；attach-fail 探针循环按 1s 重试，阶梯未前进。阶梯本身的推进/到顶/重置由 Core 单测 `MemoryClockBackoffTests` 覆盖（5→15→60 持顶、成功重置、进程重启/开关重开重置） | 部分未达预期，见缺陷 D1 |
| 持续失败最终降级安全无进度 | 实机：内存扫描失败后仲裁样本时钟来源为 `NoProgress`（日志见 3.1）；仲裁层 `NoProgress` 裁决由 `PlaybackArbiterTests` 覆盖 | 通过（裁决与日志），GUI 冻结/进度线隐藏未实测 |
| 撤销环境变量后自动恢复 | 撤销 `FL_NETEASE_MEMORY_FAULT` 后探针以新会话重新读取。注意：撤销后当前真实客户端仍返回 `特征码唯一匹配失败`（见 D2），未能在验收窗口内观察到自然恢复 | 撤销路径机制成立；真实恢复未复现 |

### 4.4 真实（非注入）退避样本

21:18:23 应用日志：`NetEase memory clock read failed: 特征码唯一匹配失败; backoff tier 2, next retry in 15s.`（探针/采样器在连续失败后按阶梯上报档位与下次重试间隔；诊断浮层文案由 `DiagnosticsText.MemoryReadLabel` 输出「退避中（下次重试 Ns）」）。

## 5. 32 位客户端提示

- 实机：本机仅装有 64 位网易云客户端（3.1.46.205697），无 32 位客户端可部署/实测；未在本票安装或替换官方客户端。
- 单测覆盖：
  - Core：`NeteaseMemoryReaderTests` 以机器类型 `0x14C`（I386）构造内存镜像，断言结果为 `MemoryClockReadOutcome.ThirtyTwoBit`（`tests/FloatingLyrics.Core.Tests/Netease/MemoryClock/NeteaseMemoryReaderTests.cs:37,41`）。
  - App：`DiagnosticsTextTests.MemoryReadLabel_OnThirtyTwoBit_ShowsTheBitnessNote` 断言诊断文案「32 位客户端（未读取）」。
- 代码路径：`NeteaseMemorySession` 经 `IsWow64Process2` 判定，32 位走 `ThirtyTwoBit` 状态、不打开进程内存读取；32 位提示在一次运行内只通知一次（`NeteaseMemorySampler.ThirtyTwoBitDetected`）。

## 6. 发现的缺陷与待观察项

### D1（缺陷，需后续工单跟进）：附加失败/部分扫描失败不推进退避阶梯

**位置**：`src/FloatingLyrics.App/Infrastructure/NeteaseMemory/NeteaseMemorySession.cs`

`ReadOnce()` 中以下分支直接返回 `Miss(...)`，未调用 `_backoff.RecordFailure()`，因此退避阶梯停在首档：

- `attach-fail` 注入：第 51–54 行；
- `OpenProcess` 失败（`_memory is null`）：第 63–66 行；
- 无法判定进程位数：第 70–72 行；
- 未知进程机器类型：第 81–84 行；
- 未定位到 `cloudmusic.dll` 模块：第 92–95 行；
- `pattern-miss` 故障注入：第 100–103 行。

只有 Core 读取器返回 `PatternMiss` / `InvalidModule` 的分支（第 115–121 行）调用了 `RecordFailure()`。采样器对 `AttachFailed` 与 `ScanFailed` 都按 `session.BackoffDelay` 等待（`NeteaseMemorySampler.cs:151–157`），但阶梯不前进时该间隔恒为 5s。这与验收口径「attach-fail 按 5s→15s→60s 退避」不符；真实场景如网易云进程短暂不可用、OpenProcess 被拒绝时，会以 5s 固定频率重试，不到顶。

建议（后续工单）：把上述 `Miss` 分支按失败类型统一计入阶梯——附加失败/扫描失败推进阶梯，`ThirtyTwoBit` 不计入；并补 App 层采样器退避推进与重置的单测。本票未改动代码。

### D2（待观察项）：快速切歌后内存读数持续扫描失败，窗口内未自然恢复

21:18:22 切到 Where Do We Go! 后，session 0 与 session 1 的探针均返回 `特征码唯一匹配失败`，直至验收结束（约 6 分钟）未恢复；期间仲裁落到 `NoProgress`。未能在无头环境定位根因：候选因素包括——网易云多进程（3 个 `cloudmusic`）下播放器对象不在当前选中进程、切歌瞬时 AudioPlayer 对象/字段未就绪、或字段偏移在该曲目状态下越界触发 `ReadSnapshot` 空值。会话选择在 session 0 看不到 OrpheusBrowserHost 窗口（`EnumWindows` 跨会话不可见），退化为最早启动进程；session 1 内同样失败，故暂不能归因于会话选择。建议在可见桌面复跑，对照任务管理器/进程模块与探针候选 PID 进一步定位。

### D3（环境约束，非产品缺陷）

ssh session 0 看不到 session 1 的 SMTC 会话；`GetBrowserHostProcessIds()` 在 session 0 拿不到浏览器宿主窗口，进程选择退化为最早启动进程。产品在真实桌面（session 1）运行时该路径正常。

## 7. 复跑步骤（桌面可见环境）

1. 同步源码到 Windows 构建目录，运行 `dotnet test FloatingLyrics.sln -c Debug`，确认 Core 278 + App 504 全绿；macOS 站点测试 `cd site && node --test tests/*.test.mjs` 应为 115 全过。
2. 在桌面会话启动网易云桌面版，播放任意曲目；确认 Win+A 音量浮层可见网易云播放卡片。
3. 编译探针：`dotnet build tools/FloatingLyrics.Probe/FloatingLyrics.Probe.csproj -c Debug`。
4. 桌面会话运行：
   - `FloatingLyrics.Probe.exe smtc` —— 核对标题/歌手/SourceId/控件；
   - `FloatingLyrics.Probe.exe netease-memory --seconds 15` —— 核对进度、时长、状态、歌曲 id 与客户端界面显示的秒差（阈值 ≤1s）。
5. 实机驱动矩阵：播放/暂停/切歌时对照桌面歌词层与任务栏小组件：暂停后 2s 内位置不漂移；拖动（若产品后续开放）≤1.5s 跟上；切歌 ≤2s 识别新歌并清掉旧歌词。
6. 开关关闭：设置页关闭「只读内存时钟」，观察 ≤1.5s 内小组件进度线隐藏、歌词停住不前滚；重新开启后采样恢复、阶梯回到首档。
7. 降级演练：分别设置 `FL_NETEASE_MEMORY_FAULT=pattern-miss` / `attach-fail` 后启动探针，观察日志退避档位 5→15→60 与到顶 60s 循环；撤销环境变量后确认恢复。注意 D1 未修复前 attach-fail/注入路径不会走完阶梯。
8. 32 位场景（如有 x86 客户端）：启动后应只出现一次「32 位客户端（未读取）」提示，不读取其进程内存。

## 8. 环境清理确认

- 探针/辅助进程：验收结束后无残留 `FloatingLyrics` / `FloatingLyrics.Probe` 进程（session 0 与 session 1 均已核对）。
- 计划任务：`FLTicket7Probe`、`FLTicket7Smtc`、`FLTicket7Mem`、`FLTicket7Key` 验收结束后已注销；投递用的临时 `.ps1`、日志、`keycode.txt` 已从构建目录删除（见第 8 节清理记录）。
- 用户配置：`config.json`、`song-matches.json`、`update-state.json` 与验收前备份哈希一致；未改动账号、歌单或客户端安装文件。
- 网易云客户端：验收结束时已置于暂停状态（原始状态为暂停；曲目在驱动过程中被媒体键切换，无法还原到原曲目 The Fox）。
- 构建目录 `C:\Users\11355\fl-build\ticket-7` 的 `bin/obj` 构建产物按工单约定保留；仓库外其他目录未改动。
- 未 push 远端、未关闭 Issue、未改动主仓库工作区与其他 ticket 的 worktree。
