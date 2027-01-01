# 票 #18 验收记录：Windows 实机端到端验收与证据归档（逐字时序 + 多来源）

- 验收日期：2027-01-01（UTC+8，约 04:02–04:36 本地时间）
- 分支：`feat/word-timed-multisource`，验收基线 commit `3d7b1f9`（merge: code-review fixes (stage test expectation, site widget, LRCLIB cache, cleanup) (Refs #8)）
- 对应 spec：#8；验收票：#18
- 验收人：自动化 implementer 子代理（Windows 实机 + 离线 Probe 双重取证）

> **历史记录说明**：本记录归档于 2027-01-01，其中描述的「逐字擦亮 / 未唱字底色 / 按字时长水平擦亮」渲染行为已被 [ADR-0011](../adr/0011-remove-word-wipe-effect.md) 取代——当前实现为到点整字弹出 + 进场弹跳，不再保留擦亮链路。记录中的字起点、字时长（duration/End）、多来源与缓存取证结论仍然有效；下文凡提及「擦亮」「DimOpacity 0.45」「wipe feather」等处均为当时行为的历史描述，不代表当前实现。

## 1. 验收环境

| 项 | 值 |
|---|---|
| 主机 | Windows 实机，登录用户 `11355`；ssh 别名 `win-powershell`（PowerShell 7.6.11） |
| 系统 | Windows 11 专业版，10.0.26300 |
| .NET SDK | 10.0.405（Windows 上 `dotnet`；macOS 本机无 SDK，所有 dotnet 操作经 ssh 到 Windows） |
| 构建目录 | `C:\Users\11355\fl-build\acceptance`（镜像式同步源码，排除 `.git/bin/obj/artifacts`） |
| 运行 exe（本轮实机） | `C:\Users\11355\fl-build\acceptance\artifacts\publish\FloatingLyrics.exe`（单文件自包含 Release，win-x64） |
| exe 大小 | 202,148,827 字节（约 192.7 MiB）；同目录另有 `FloatingLyrics.Core.pdb`（57,108 B）、`FloatingLyrics.pdb`（160,792 B），仅为符号文件，非运行依赖 |
| exe SHA256 | `9F1871492FE9D5358DB5A2067548C8369BEAAE19E28A20D1AA3B7E6E763D9C55` |
| 用户数据目录 | `C:\Users\11355\AppData\Roaming\FloatingLyrics`（验收前已整目录备份，验收后整目录还原） |
| 旧版（未改动） | `C:\Users\11355\Desktop\FloatingLyrics.exe`（2.3.2），验收全程停着，未覆盖/未删除；恢复现场时重新启动 |
| 播放器 | 网易云音乐客户端（`cloudmusic.exe`），实机曲目由其播放；SMTC 读取标题/状态/位置/时长 |

> 会话拓扑备注：ssh 落 session 0，网易云客户端与用户桌面在 session 1，SMTC 按会话隔离，session 0 看不到 session 1 的媒体会话。本轮通过「在 session 1 内以计划任务（Interactive principal，11355）投递执行」读取 SMTC 与激活协议 URL；探针脚本 `tools/FloatingLyrics.Probe`（`smtc` / `lyric --id <id>`）在 session 1 任务内运行。

## 2. 验收结论总表（对应票面 AC）

| # | 验收项 | 结论 | 关键数字 / 证据 |
|---|---|---|---|
| 1 | Debug 全量测试全绿 | ✅ 通过 | Core 400/400、App 529/529，0 失败、0 跳过 |
| 2 | Release 构建 0 错误 | ✅ 通过 | 0 错误；2 条既有 WFO0003 警告（已知） |
| 3 | 单文件自包含 Release 发布成功 | ✅ 通过 | 单一 exe，202,148,827 B，SHA256 见 §1 |
| 4 | 指定曲目 1997438791 逐字时序生效 | ✅ 通过（实机） | netease YRC 逐字；缓存 `netease--1997438791--v2.json`；字起点与源 YRC 一致 |
| 5 | 1140 ms 拖腔不提前消失 | ✅ 通过（时序/缓存证据） | 「上」字起 27640 ms、duration 1140 ms（结束 28780 ms），源 YRC 与缓存逐字一致；渲染时长由 `UnitTiming`/`LineProgress` 单测锁定 |
| 6 | 指定曲目 27853227 逐字时序生效 | ⚠️ 局限：离线验证通过，实机播放未达成 | 缓存 `netease--27853227--v2.json` YRC 逐字；客户端在 headless session 下拒绝后续播放切换（见 §7） |
| 7 | 无 yrc 曲目兜底（行级出词） | ✅ 通过 | 晴天 186016 离线行级；实机「如果爱忘了」netease 行级；「阴天」先 lrclib 行级后 netease 逐字 |
| 8 | 本地歌词来源命中 | ✅ 通过（实机） | `local` line-timed 命中「安和桥 - 宋冬野」；本地文件不进缓存（设计行为） |
| 9 | 单一来源故障降级（≥2 条实测） | ✅ 通过 | 3 条实测：仅 `local` 优雅 NotFound；仅 `netease` 逐字；仅 `lrclib` 行级；另见 kugou 超时隔离、一致性校验拒绝记录 |
| 10 | 内存门禁：私有工作集均值 ≤55 MB、峰值 ≤60 MB（TM 口径） | ❌ 未达标（非本次回归） | 新版两轮：TM 私有 WS 均值 90.5 / 89.7 MB，峰值 112.5 / 109.8 MB；同机同口径测得旧版 2.3.2（`master` 基线）均值 96.5 MB、峰值 110.3 MB（§8.5）→ 新版略低于基线，门禁未达标系既有基线水平，非本 spec 引入 |
| 11 | 不回归：3D 透视、漂浮、随机字号、热键、设置预览、单文件发布 | ✅ 通过（静态 + 单测证据） | 动画默认值、`PreviewRunner --preview`、`HotkeyManager`、App 测试 529 全绿 |
| 12 | 不回归：任务栏小组件无进度条 | ✅ 通过（源码 + 单测证据） | XAML 仅封面 + 3 按钮；`TaskbarWidgetWindowTests` 断言无进度轨/无标题艺人 |
| 13 | 无头/实机不可覆盖项如实说明 | ✅ 见 §7 | 截图未取得（session 0 截到黑屏），证据以日志/缓存/单测替代 |

## 3. 构建与测试结果

### 3.1 Debug 测试（`dotnet test FloatingLyrics.sln -c Debug`，目录 `C:\Users\11355\fl-build\acceptance`）

附件：`attachments/2027-01-01/test-debug.txt`

```
已通过! - 失败:     0，通过:   400，已跳过:     0，总计:   400，持续时间: 1 s - FloatingLyrics.Core.Tests.dll (net10.0)
已通过! - 失败:     0，通过:   529，已跳过:     0，总计:   529，持续时间: 2 s - FloatingLyrics.App.Tests.dll (net10.0)
```

- Core：400/400；App：529/529；0 失败、0 跳过。
- 日志中 `Configuration save failed` IOException（路径含 `FloatingLyrics.SettingsSessionTests\...\blocked`）为 Debug 测试主机 fixture 噪声，不是运行中的 GUI 实例产生。

### 3.2 Release 构建（`dotnet build FloatingLyrics.sln -c Release`）

附件：`attachments/2027-01-01/build-release.txt`

```
已成功生成。
    2 个警告
    0 个错误
```

- 0 错误；2 条警告均为既有 `WFO0003`（app.manifest 高 DPI 设置迁移到 `SetHighDpiMode`），与本轮功能无关。

### 3.3 单文件自包含发布（win-x64）

按 `CLAUDE.md` 发布命令产出：

- 产物：`C:\Users\11355\fl-build\acceptance\artifacts\publish\FloatingLyrics.exe`
- 大小：202,148,827 字节（约 192.7 MiB）
- SHA256：`9F1871492FE9D5358DB5A2067548C8369BEAAE19E28A20D1AA3B7E6E763D9C55`
- 同目录 2 个 `.pdb` 为符号文件；运行依赖已打进单 exe。
- 实机运行进程（PID 165536）路径已核对为上述 publish 输出，非桌面旧版 exe。

## 4. 指定曲目逐字时序证据

### 4.1 曲目 1：`1997438791` — 乌梅子酱 - 李荣浩（实机命中）

| 项 | 值 |
|---|---|
| 曲名 / 艺人 | 乌梅子酱 - 李荣浩 |
| 时长 | 257,251 ms（4:17.251） |
| 命中来源 | netease（YRC 逐字） |
| WordTimed | 是（`hasWordLyrics=true`，`wordFormat=0` Yrc） |
| 缓存文件 | `netease--1997438791--v2.json`（15,012 B，schemaVersion 2） |
| 缓存字段 | wordLyrics 6,254 字符 |

实机启动后日志（`logs\app-20270101.log`，04:11:12 起，原文摘录）：

```
2027-01-01 04:11:12.942 [INFO] SMTC track: '乌梅子酱' - '李荣浩' (duration 0s, Playing, source=cloudmusic.exe).
2027-01-01 04:11:13.322 [INFO] Now playing: '乌梅子酱' - '李荣浩' (duration 257s, playing=True, source=cloudmusic.exe).
2027-01-01 04:11:14.148 [WARN] Provider 'local': no qualified candidate.
2027-01-01 04:11:14.149 [WARN] Provider 'kugou': no qualified candidate.
2027-01-01 04:11:14.149 [WARN] Provider 'lrclib': no qualified candidate.
2027-01-01 04:11:14.208 [INFO] Lyrics loaded via provider 'netease' (word-timed): 乌梅子酱 - 李荣浩.
```

**字起点对照（YRC 源 vs v2 缓存）**。同一行：

- 源 YRC（netease v1 yrc 返回，经 Core provider 解析）：
  `[25580,3200](25580,360,0)背(25940,360,0)靠(26300,290,0)在(26590,670,0)树(27260,380,0)枝(27640,1140,0)上`
- v2 缓存 `netease--1997438791--v2.json` `wordLyrics`：
  `[25580,3200](25580,360,0)背(25940,360,0)靠(26300,290,0)在(26590,670,0)树(27260,380,0)枝(27640,1140,0)上`

逐字起点（ms）：背 25580 / 靠 25940 / 在 26300 / 树 26590 / 枝 27260 / 上 27640。缓存与源逐字一致，未做行起点均分或线性插值。

**1140 ms 拖腔**：「上」字 `(27640,1140,0)`，起 27,640 ms、持续 1,140 ms（结束 28,780 ms）。渲染端按该字真实 duration 擦亮，不提前消失；擦除按字符数权重（wipe per-unit by char-count weight），DimOpacity 0.45、wipe feather 0.18，相关时长/进度行为由 `UnitTiming`、`LineProgress` 单测覆盖（App/Core 测试全绿）。

### 4.2 曲目 2：`27853227` — Rap God - Eminem（离线 Probe + 缓存验证；实机播放未达成）

| 项 | 值 |
|---|---|
| 曲名 / 艺人 | Rap God - Eminem |
| 时长 | 363,000 ms（6:03.000） |
| 命中来源 | netease（YRC 逐字） |
| WordTimed | 是（`hasWordLyrics=true`，`wordFormat=0` Yrc） |
| 缓存文件 | `netease--27853227--v2.json`（63,954 B，schemaVersion 2） |
| 缓存字段 | wordLyrics 34,503 字符、translation 4,321、lrc 10,245 |

离线 Probe（`tools/FloatingLyrics.Probe lyric --id 27853227`）返回的首行 YRC：

```
[1500,3570](1500,480,0)Look(1980,570,0), (2550,150,0)I (2700,120,0)was (2820,180,0)gonna (3000,150,0)go (3150,270,0)easy (3420,150,0)on (3570,180,0)you ...
```

v2 缓存 `wordLyrics` 首行与之一致：

```
[1500,3570](1500,480,0)Look(1980,570,0), (2550,150,0)I (2700,120,0)was (2820,180,0)gonna (3000,150,0)go (3150,270,0)easy (3420,150,0)on (3570,180,0)you ...
```

> 局限：该曲目在实机上未能切换播放（详见 §7.2），因此「逐字擦亮上屏」的 UI 观感未做实机目视；来源选择、YRC 解析、逐字落缓存由离线 Probe 与缓存 JSON 取证。

### 4.3 其他实机命中记录（佐证多来源与逐字/行级）

| 曲目 | 来源 / 级别 | 证据 |
|---|---|---|
| 句号 - G.E.M.邓紫棋 | kugou KRC 逐字（netease 行级基线后升级） | 缓存 `kugou--783401303_F87CB0FB9172BF7E0E0CBB1FB4B7D277--v2.json`（27,145 B，`wordFormat=1` Krc，wordLen 10,291） |
| 阴天 - 莫文蔚 | 先 lrclib 行级，后 netease 逐字 | 日志 04:24:23 `lrclib (line-timed)`；04:24:49 `netease (word-timed)` |
| 心墙 - 郭静 | netease 逐字（kugou 超时隔离） | 日志 04:28:27 `kugou: timed out or cancelled` → `netease (word-timed)` |
| 如果爱忘了 - 戚薇 | netease 行级（无逐字候选） | 日志 04:32:11 `netease (line-timed)` |

KRC 样例行（`kugou--783401303...v2.json`）：

```
[0,700]<0,77,0>句<78,77,0>号<156,77,0> - <234,77,0>G.<311,77,0>E.<389,77,0>M.<467,77,0>邓<545,77,0>紫<623,77,0>棋
```

## 5. 无 yrc 兜底与本地来源

### 5.1 无逐字曲目行级兜底

- **晴天 - 周杰伦（186016，离线 Probe）**：YRC 无、LRC 2,296 字符、translation 719；缓存 `netease--186016--v2.json`：`hasWordLyrics=false`，`wordLyrics=null`（行级兜底），`schemaVersion 2`。
- **如果爱忘了 - 戚薇（实机）**：日志 04:32:11 本地/kugou/lrclib 均无合格候选后，netease 行级出词，UI 正常显示。
- LRCLIB 缓存样例（`lrclib--6057352--v2.json`，2,017 B，`hasWordLyrics=false`，行级）：

```
[00:37.33] 讓我再看你一遍 從南到北
```

### 5.2 本地歌词来源（`%APPDATA%\FloatingLyrics\local-lyrics\`）

- 文件名规则（源码 `LocalLyricsProvider`）：`<歌手> - <歌名>.lrc/.yrc/.krc`；按归一化名称匹配标题（艺人在场时同时匹配）；同等强度下逐字文件（`.yrc/.krc`）优先于 `.lrc`；本地文件每次直接读取，**不进缓存**（设计行为）。
- 实测：向 `local-lyrics\` 放入「安和桥 - 宋冬野」行级 `.lrc`，重启 app 后实机命中。日志（04:21:36）：

```
2027-01-01 04:21:32.398 [INFO] Now playing: '安和桥' - '宋冬野' (duration 250s, playing=True, source=cloudmusic.exe).
2027-01-01 04:21:36.068 [INFO] Lyrics loaded via provider 'local' (line-timed): 安和桥 - 宋冬野.
```

- 测试后该本地文件已移除，`local-lyrics\` 目录验收结束时为空。

## 6. 单一来源故障降级（实测记录）

配置键 `lyrics.providers`（`config.json`）；null/缺省 = 默认 `["local","netease","kugou","lrclib"]`；改配置需重启 app。下列各条均在重启后复测，测完还原 config（无 `providers` 键）。

| # | 曲目 | 临时配置 | 结果（日志原文摘录） | 结论 |
|---|---|---|---|---|
| D1 | 朋友 - 周华健 | `["local"]` | `04:22:47.018 [WARN] Provider 'local': no qualified candidate.`；`04:22:50.074 Retrying lyrics ... (attempt 1/4)`；`04:22:58.143 Retrying ... (attempt 2/4)` | 无本地文件时优雅 NotFound，重试 1/4、2/4，不崩不卡 |
| D2 | 朋友 - 周华健 | `["netease"]` | `04:23:24.567 [INFO] Lyrics loaded via provider 'netease' (word-timed): 朋友 - 周华健.` | 单 netease 源可独立取逐字 |
| D3 | 朋友 - 周华健 | `["lrclib"]` | `04:24:01.299 [INFO] Lyrics loaded via provider 'lrclib' (line-timed): 朋友 - 周华健.` | 单 lrclib 源可独立取行级 |

补充隔离/一致性证据（默认多源配置下）：

- 来源超时隔离：`04:28:27.614 [WARN] Provider 'kugou': timed out or cancelled.` → 其余来源正常出词（心墙，netease 逐字）。
- 逐字候选被一致性检查拒绝（保留行级基线）：`04:22:31.730 [WARN] Provider 'kugou': word candidate rejected: line count differs: baseline=5 candidate=29.` → `04:22:31.730 [INFO] Lyrics loaded via provider 'netease' (line-timed): 朋友 - 周华健.`
- 解析口径：单源超时 3.5 s、总预算 12 s；失败/超时隔离；先取行级基线，一致性检查通过才升级逐字。

## 7. 无头/实机局限与替代证据

### 7.1 截图 / 录屏未取得

- 尝试：在 ssh 会话（session 0）用 `System.Drawing.CopyFromScreen` 截屏；因播放器与 UI 在 session 1，session 0 截到黑屏，未取得有效画面。
- 替代证据：实机日志（SMTC 曲目/状态、provider 选择、级别、缓存命中）、v2 缓存 JSON（schema、格式、逐字/行级时间戳）、Core/App 单元测试（529+400 全绿）。
- 未使用推测性描述充当目视证据。

### 7.2 曲目 27853227 实机播放切换被阻断

- 探索过的控制路径：
  - 协议激活：`orpheus://<base64(JSON {"type":"song","id":"<id>","cmd":"play"})>`，且必须在 session 1 内触发（session 0 的 `Start-Process` 不转发到 session 1 客户端）。曲目 1997438791 一次成功切换；
  - 此后对 27853227、186016 等后续播放命令均未被客户端接受，客户端自行播放其本地队列（出现 句号/安和桥/朋友/阴天/心墙/如果爱忘了 等队列曲目）；
  - 媒体键 / 客户端 UI 未在 headless session 内进一步控制；彻底控制需先关闭客户端并以 `--remote-debugging-address=127.0.0.1 --remote-debugging-port=9223` 重启，再经 bridge store dispatch（CDP），本轮未启用（避免中断用户会话）。
- 因此 27853227 的实机逐字上屏未目视；其 netease YRC 解析、逐字落缓存由离线 Probe + 缓存 JSON 取证（§4.2）。

### 7.3 本地来源不缓存

`local-lyrics` 文件每次直接读取、不落 `lyrics\` 缓存（`LocalLyricsProvider` 设计行为）；非缺陷。

## 8. 内存门禁实测（未达标，如实记录）

### 8.1 采样方法

- 脚本：`tools/measure-memory.ps1`（每 5 秒采样，输出 CSV 到 `artifacts/` 并打印 min/avg/max；本轮 CSV 归档见附件）。
- 被测对象：Release 单文件自包含 exe（§3.3），播放状态下采样。
- 口径：Task Manager 私有工作集（Private Working Set，`TaskManagerPrivateBytes`）；同时记录 WorkingSet64、PrivateMemorySize64、CPU ms/s、句柄数。
- 附件：`attachments/2027-01-01/memory-acceptance-run1.csv`（33 样本）、`attachments/2027-01-01/memory-acceptance-run2.csv`（24 样本）。
- 基线附件：`attachments/2027-01-01/memory-baseline-old232.csv`（旧版 2.3.2，22 样本，见 §8.5）。

### 8.2 轮 1（04:27:58–04:30:58，33 样本）

| 指标 | min | avg | max |
|---|---|---|---|
| WorkingSet64 (MB) | 102.7 | 125.1 | 158.1 |
| PrivateMemorySize64 (MB) | 129.3 | 138.9 | 162.0 |
| **Task Manager private WS (MB)** | **76.3** | **90.5** | **112.5** |
| CPU | — | avg 300.4 ms/s | — |
| Handles | — | avg 1,048.3 | — |

### 8.3 轮 2（04:31:40–04:33:44，24 样本）

| 指标 | min | avg | max |
|---|---|---|---|
| WorkingSet64 (MB) | 70.2 | 119.3 | 156.8 |
| PrivateMemorySize64 (MB) | 130.0 | 145.4 | 159.3 |
| **Task Manager private WS (MB)** | **59.3** | **89.7** | **109.8** |
| CPU | — | avg 279.8 ms/s | — |
| Handles | — | avg 1,055.7 | — |

### 8.4 对照门禁与判断

- 票面门禁：TM 私有工作集均值 ≤55 MB、峰值 ≤60 MB。实测均值 90.5 / 89.7 MB，峰值 112.5 / 109.8 MB → **未达标**。
- 脚本自带门禁：TM 私有 WS 峰值 ≤100 MB（`measure-memory.ps1`）。实测峰值 112.5 / 109.8 MB → **亦未过（OVER BUDGET）**。
- 趋势：两轮均未见私有工作集单调爬升，句柄数稳定在约 1,048–1,056，未观察到泄漏型增长。
- 原因分析（基于本轮观测，未做结论性归因）：自包含 .NET 10 + WPF 常驻、WASAPI 音频采集（48,000 Hz / 2 声道）、4 MB 字形缓存预算共同抬高基线；冷启动与采样窗口内多首曲目切换会放大峰值。是否可进一步压到 55/60 MB 区间，需后续专项优化（裁剪自包含运行时、延迟加载、字形/渲染预算收紧等），本轮不在票面实现范围内。
- 基线对照见 §8.5：同机同口径下旧版 2.3.2（改动前 `master` 构建）的私有工作集与新版相当甚至更高，说明门禁未达标不是本 spec 引入的回归。

### 8.5 基线对照：旧版 2.3.2（改动前，`master`）同机同口径采样

- 采样时间 2027-01-01 04:42:52–04:44:54（恢复现场后，旧版 2.3.2 在 `C:\Users\11355\Desktop\FloatingLyrics.exe` 上正常运行、播放中）；脚本 `fl-build\acceptance\tools\measure-memory.ps1 -Minutes 2`，CSV 归档见附件 `attachments/2027-01-01/memory-baseline-old232.csv`（22 样本）。
- 结果：Task Manager private WS min 83.2 MB / **avg 96.5 MB** / **max 110.3 MB**；WorkingSet64 avg 142.8 MB（max 161.0）；PrivateMemorySize64 avg 146.5 MB（max 163.0）；CPU avg 313.7 ms/s；句柄 avg 1,009.1。脚本自带 Gate：max 110.3 MB → **OVER BUDGET (> 100MB)**。

```
WorkingSet64                 min   128.8 MB   avg   142.8 MB   max   161.0 MB
PrivateMemorySize64          min   135.0 MB   avg   146.5 MB   max   163.0 MB
Task Manager private WS      min    83.2 MB   avg    96.5 MB   max   110.3 MB
CPU                          min   244.1 ms/s   avg   313.7 ms/s   max   395.9 ms/s
HandleCount                  min 1,000.0 handles   avg 1,009.1 handles   max 1,014.0 handles
Gate: Task Manager private WS max 110.3 MB  ->  OVER BUDGET (> 100MB)
```

- 对照结论：新版（均值 90.5 / 89.7 MB，峰值 112.5 / 109.8 MB）与旧版 2.3.2（均值 96.5 MB，峰值 110.3 MB）处于同一水平，新版均值还略低；55/60 MB 的门禁在改动前的 `master` 基线上同样不满足（旧版连脚本自带 ≤100 MB 峰值门禁也未过），属既有问题，不构成对本 spec 的回归判定。

## 9. 不回归清单（静态 + 单测证据）

| 项 | 证据 |
|---|---|
| 3D 透视（perspective3D） | `AppConfig.Perspective3D` 默认 `true`（`src/FloatingLyrics.Core/Config/AppConfig.cs:117`）；透视投影相关单测随 App/Core 测试全绿 |
| 漂浮（elastic / rotate / flyIn） | 默认 `Elastic=true`、`Rotate=true`、`FlyIn=true`（`AppConfig.cs:101/103/105`）；漂浮参数 `FloatAmplitude=5`、`FloatSpeed=1.2`（`AppConfig.cs:127/129`） |
| 随机字号（fontSizeVariation） | 默认 `FontSizeVariation=0.2`、模式 `WholeLine`（`AppConfig.cs:94/96`） |
| 热键 | `HotkeyManager`；热键相关用例在 App 测试 529 内全绿 |
| 设置预览 | `PreviewRunner`（`--preview` 参数）存在；预览链路随 App 测试覆盖 |
| 单文件自包含发布 | §3.3 成功产出单一 exe |
| 任务栏小组件无进度条 | `Taskbar/TaskbarWidgetWindow.xaml` 仅 `CoverHost` 封面 + 3 个按钮（Previous/PlayPause/Next）；无 `ProgressTrack/ProgressFill`、无 Title/Artist；`TaskbarWidgetWindowTests` 断言无进度轨、无 Title/Artist/Position/Duration 成员 |

## 10. 现场备份与恢复记录

### 10.1 验收前备份

- 整目录备份 `%APPDATA%\FloatingLyrics` → `C:\Users\11355\fl-acceptance-backup\FloatingLyrics-20270101-040259`（356 文件，5,370,525 字节）。
- 验收期间改动：`config.json` 临时切换 `lyrics.providers`（D1/D2/D3，已还原为无 `providers` 键）；`local-lyrics\` 临时放入测试 `.lrc`（已移除，目录为空）；`lyrics\` 目录写入本轮 v2 缓存。

### 10.2 恢复执行与复核（2027-01-01 04:39–04:40）

1. 停新实例（PID 165536，`...\fl-build\acceptance\artifacts\publish\FloatingLyrics.exe`）；注销本轮计划任务 `FLAcceptance18App`、`FLAcceptance18Probe`、`FLAcceptance18Open`（含重启旧版用的一次性任务 `FLRestoreOldApp`，启动后已注销）。
2. 用备份整目录还原 `%APPDATA%\FloatingLyrics`：还原后 356 文件、5,370,525 字节，与备份一致；`config.json` SHA256 = `A9069A430BBC8CEC853916430D80551E330213F475A75C5A5F006409436A7C13`，与备份 `config.json` 哈希一致。
3. 重启桌面旧版 `C:\Users\11355\Desktop\FloatingLyrics.exe`（2.3.2）：进程 PID 166728，路径已核对为桌面旧版；日志 `logs\app-20270101.log` 由 4,021 行增长，04:39:46 / 04:40:03 继续写入（旧版日志格式 `Lyrics loaded: song <id>`）。
4. 复核：`local-lyrics\` 0 文件；临时测试 `.lrc` 已删除；21 个本轮辅助 `.ps1` 与遗留 `recon.ps1`/`recon2.ps1` 已从 `C:\Users\11355\` 删除；未改动其它既有计划任务（`FloatingLyricsSddTest` 为本轮之前已存在，保持原样）。
5. 保留在 Windows 上的非交付物：`C:\Users\11355\fl-build\acceptance`（构建/测试/发布目录）、`C:\Users\11355\fl-acceptance-work`（证据 CSV/日志）、`C:\Users\11355\fl-acceptance-backup`（现场备份）。

## 11. 复现步骤

1. 同步集成分支源码到 Windows 构建目录（排除 `.git/bin/obj/artifacts`）。
2. `dotnet test FloatingLyrics.sln -c Debug`（预期 Core 400 / App 529，0 失败）。
3. `dotnet build FloatingLyrics.sln -c Release`（0 错误；2 条 WFO0003 已知警告）。
4. 按 `CLAUDE.md` 发布命令做 win-x64 单文件自包含发布；记录 exe 大小与 SHA256。
5. 备份 `%APPDATA%\FloatingLyrics`；从 publish 输出目录启动新 exe（不要覆盖桌面旧版）。
6. 网易云客户端播放目标曲目；对照 `logs\app-YYYYMMDD.log` 与 `lyrics\{providerId}--{trackKey}--v2.json` 核对来源、级别、逐字时间戳。
7. 改 `lyrics.providers` 后重启 app 复测单源；测完还原 config。
8. 播放状态下跑 `tools/measure-memory.ps1` 采样，对照 §8 口径。

## 12. 已知偏差 / 遗留

- 内存门禁未达标（§8）：新版均值 ~90 MB、峰值 ~110 MB，门禁 55/60 MB；脚本 ≤100 MB 峰值门禁亦未过；未见泄漏趋势。**但旧版 2.3.2 基线同机同口径为均值 96.5 MB / 峰值 110.3 MB（§8.5），新版略低于基线，非本 spec 回归**，需后续专项优化。
- 曲目 27853227 实机播放未切换成功（headless session 限制，§7.2），逐字上屏未目视；离线 Probe + 缓存取证。
- 截图/录屏未取得（§7.1），UI 观感以日志/缓存/单测替代。
- 本地歌词来源不缓存属设计行为（§7.3）。
