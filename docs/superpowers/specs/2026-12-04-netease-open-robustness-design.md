# 网易云激活健壮性与日志回退 设计（短版）

日期：2026-12-04
状态：待确认

## 意图

用户点击小组件封面时，网易云主程序未能被带到前台。实测确认点击链路本身正常，根因是当前运行实例处于 **Low 完整性级别**：Windows UIPI 会拦截 Low 进程向 Medium 进程窗口发送的 `ShowWindow` / `SetWindowPos` / `BringWindowToTop` 等消息，导致窗口被设成“前台”却始终不可见；同一时期该实例也无法写入 `%APPDATA%` 日志，形成“无日志 + 无反应”的双重假象。

已实测：Medium 权限下现有激活序列 100ms 内正常显示窗口；`orpheus://` 协议由 shell 代理执行，不受 UIPI 限制，约 1s 可拉起隐藏的客户端窗口。

## 目标

1. 勾选“打开网易云”的任意入口（封面、托盘菜单）在 Low / Medium 两种完整性级别下都能真正把网易云主窗口显示出来并置前。
2. 不再出现“假成功”：只有窗口实际可见才返回成功；全部路径失败时显示原有托盘提示。
3. 日志在 Low 完整性级别下仍可落盘，保证后续可诊断。

## 非目标

- 不改变小组件外观、位置、尺寸与点击区域。
- 不新增设置项，不改变 `NeteaseLauncher.TryOpen(string?)` 的调用契约。
- 不追查“该实例为何以 Low 级别启动”这一环境问题。
- 不引入新的 NuGet 依赖。

## 约束

- 目标框架 `net10.0-windows10.0.19041.0`，Win32 P/Invoke 沿用现有 `NativeMethods` 模式。
- 代码注释沿用仓库英文风格；`dotnet build FloatingLyrics.sln -c Release` 必须无错误。
- 激活流程运行在后台线程，任何路径失败都只记录日志并返回 `false`，不抛异常。

## 方案（已选 A）

### 1. 完整性级别检测

`NeteaseLauncher` 启动时（或每次激活时，结果缓存）通过 `GetTokenInformation(TokenIntegrityLevel)` 读取当前进程完整性 SID 的 RID：

- RID `< 0x2000`（Medium）视为受限环境，跳过所有“直接操作网易云窗口”的步骤，因为 UIPI 必然拦截；
- RID `>= 0x2000` 正常执行直接操作。

### 2. 激活流程改为“结果导向”

`TryActivateRunning()` 找到主窗口（`OrpheusBrowserHost`）后：

- **可见**：仅 `SetForegroundWindow`（配合现有 `AttachThreadInput`），成功即返回；
- **最小化**：发送 `WM_SYSCOMMAND / SC_RESTORE`，轮询直到可见，再置前；
- **隐藏（收起到托盘）**：不先调 `ShowWindow`（在 Low 下必然失败，在 Medium 下也可能被客户端状态机吞掉），直接进入协议路径；
- 补一条通用兜底：任何直接展示尝试之后，都以“窗口真正 `IsWindowVisible` 且非最小化”为成功判据；不满足则继续下一路径。

### 3. 协议路径重写

`TryActivateViaProtocol()`：

- `Process.Start("orpheus://", UseShellExecute=true)`；
- 轮询主窗口（`FindWindow("OrpheusBrowserHost")`）是否真正可见，上限约 8 秒；
- 可见后再执行前台化（`SetForegroundWindow` + `AttachThreadInput`）；
- 只有可见并置前才返回 `true`。

约束细节：`SetForegroundWindow` 一律在窗口可见之后调用，避免“不可见窗口成为前台”的中间态。

### 4. 去除假成功

`TryStartFromExecutable()` / `TryStartFromAppId()` 启动后增加“主窗口在限定时间内可见”的校验；客户端已在运行但窗口没出来时不再返回 `true`。全部路径失败返回 `false`，由 `App.OpenNeteaseAsync` 弹出既有托盘提示。

### 5. 日志回退

`AppLog.Write` 捕获到 `UnauthorizedAccessException` / `IOException` 时：

- 回退到 Low 级别可写目录：`%USERPROFILE%\AppData\LocalLow\FloatingLyrics\logs\app-yyyyMMdd.log`；
- 首次回退成功后记住该目录，后续写入直接使用，不再每次尝试 `%APPDATA%`；
- 回退目录同样执行 7 天保留策略（与现有逻辑一致）。

正常（Medium）环境下日志路径与行为不变。

## 验证

1. Release 构建通过，现有测试全绿。
2. Medium 实例：网易云收起到托盘 → 点封面 → 2 秒内窗口可见并置前；日志出现激活路径记录。
3. Low 实例（用低完整性令牌启动的测试脚本，脚本不进入仓库）：同一操作同样成功；日志写入 `LocalLow` 回退目录。
4. 网易云未启动时点封面：应用被启动且窗口最终可见；若失败，出现既有托盘提示。
5. 连续快速点击封面：受现有 in-flight 守卫保护，不叠加协议启动。

## 实测补充（2026-12-04）

本机装有火绒安全软件，项目目录下的可执行文件（包括本应用与测试宿主）都会被以 Low 完整性沙箱运行，Medium 实例无法在本机复现。实测结论：

- Low + 客户端已可见：点封面 100ms 内切到前台，日志 `NetEase client window restored.`。
- Low + 客户端收起到托盘：`orpheus://` 协议在沙箱下无法拉起客户端进程，窗口保持隐藏。应用在约 5 秒后记录 `Restricted integrity` / `did not become visible` / `cannot be surfaced from a restricted process`，并弹出托盘提示，指引用户将 `FloatingLyrics.exe` 加入安全软件信任区（或关闭沙箱）后重启。
- 因此“Low 下也能真正显示隐藏窗口”在桌面沙箱环境中不可达；可交付的行为是：Medium 下正常工作，受限环境下给出可操作的明确提示，且不再留下“不可见窗口被设为前台”的状态。

若要恢复点击唤起功能，需要把 `FloatingLyrics.exe` 加入火绒信任区；这同时会修复 `%APPDATA%` 下配置/更新状态写入被拒的问题（日志已通过 LocalLow 回退兜底）。


## 留给实现者

- 完整性级别读取与协议轮询的具体超时/间隔（建议沿用 100–200ms 轮询、总时长 ≤8s）。
- `TryStartFromExecutable` 校验窗口的最长等待时间（建议 6s，避免无响应点击长时间挂起）。
- 是否为 `AppLog` 回退路径补充一个纯函数级单元测试；`NeteaseLauncher` 的 Win32 行为以手工验证为主。
