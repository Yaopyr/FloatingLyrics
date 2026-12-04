# 网易云激活健壮性与日志回退 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 点击小组件封面在 Low / Medium 完整性级别下都能把网易云主窗口真正显示并置前；日志在受限环境下回退到 LocalLow，消除“点了没反应且无日志”。

**Architecture:** `NeteaseLauncher` 先读取当前进程完整性级别；Low 时跳过会被 UIPI 拦截的直接窗口操作，隐藏窗口统一走 shell 代理的 `orpheus://` 协议并以“窗口真正可见”为成功判据；日志写入抽成可测试的 `LogFileWriter`，主目录不可写时一次性切换到 LocalLow。

**Tech Stack:** C# / .NET 10 / WPF / Win32 P-Invoke / xUnit

**Spec:** `docs/superpowers/specs/2026-12-04-netease-open-robustness-design.md`

## Global Constraints

- 目标框架 `net10.0-windows10.0.19041.0`；不新增 NuGet 依赖。
- 不改变 `NeteaseLauncher.TryOpen(string? sourceId = null)` 的公开签名；失败只返回 `false` 并记录日志，不抛异常。
- 不改变小组件外观、位置、尺寸、点击区域和设置项。
- 代码注释沿用仓库现有英文风格；每个任务结束 `dotnet build FloatingLyrics.sln -c Release` 必须无错误。
- 日志保留策略仍为 7 天；正常（Medium）环境下日志路径与行为不变。

## Review Focus

- **Low 完整性实例点封面**：必须经协议路径真正显示并置前，而不是仅把隐藏窗口设成前台（UIPI 下 `ShowWindow` / `SetWindowPos` 会被静默丢弃）。
- **网易云收起到托盘（隐藏且非最小化）**：不得走 `ShowWindow` 快速路径；协议路径需在 8 秒内使窗口可见并置前。
- **客户端已在运行但窗口无法出现**：不得返回成功假象，否则托盘失败提示永远不会出现。
- **主日志目录正常可写**：日志仍写 `%APPDATA%\FloatingLyrics\logs`，不得创建或写入 LocalLow 目录。
- **最小化客户端与连续点击**：最小化时 1.5 秒内恢复可见并置前；连续快速点击受现有 in-flight 守卫保护，只触发一次协议启动。

---

### Task 1: 日志回退到 LocalLow

**Files:**
- Modify: `src/FloatingLyrics.App/AppPaths.cs`
- Create: `src/FloatingLyrics.App/Infrastructure/LogFileWriter.cs`
- Modify: `src/FloatingLyrics.App/Infrastructure/AppLog.cs`
- Test: `tests/FloatingLyrics.App.Tests/Infrastructure/LogFileWriterTests.cs`

**Interfaces:**
- Consumes: `AppPaths.Root`（现有）。
- Produces:
  - `public static string AppPaths.LocalLowLogsDirectory { get; }`
  - `internal sealed class LogFileWriter`，构造函数 `LogFileWriter(string primaryDirectory, string fallbackDirectory)`；
    属性 `string ActiveDirectory { get; }`；方法 `bool TryAppend(string fileName, string line)`。
  - `AppLog` 的公开 API（`Info` / `Warn` / `Error` / `Write`）保持不变。

- [ ] **Step 1: 新增失败测试**

新建 `tests/FloatingLyrics.App.Tests/Infrastructure/LogFileWriterTests.cs`：

```csharp
using FloatingLyrics.App.Infrastructure;

namespace FloatingLyrics.App.Tests.Infrastructure;

/// <summary>
/// The log writer must keep diagnostics in restricted launch contexts, where
/// %APPDATA%\Roaming is not writable, without changing the normal path.
/// </summary>
public class LogFileWriterTests
{
    [Fact]
    public void TryAppend_WhenPrimaryIsNotWritable_FallsBackAndSticks()
    {
        var root = CreateRoot();
        try
        {
            var primary = Path.Combine(root, "primary");
            File.WriteAllText(primary, "a file, not a directory");
            var fallback = Path.Combine(root, "fallback");
            var writer = new LogFileWriter(primary, fallback);

            Assert.True(writer.TryAppend("app-test.log", "first\n"));
            Assert.Equal(fallback, writer.ActiveDirectory);
            Assert.True(writer.TryAppend("app-test.log", "second\n"));

            var content = File.ReadAllText(Path.Combine(fallback, "app-test.log"));
            Assert.Contains("first", content);
            Assert.Contains("second", content);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TryAppend_WhenPrimaryIsWritable_KeepsPrimary()
    {
        var root = CreateRoot();
        try
        {
            var primary = Path.Combine(root, "primary");
            var fallback = Path.Combine(root, "fallback");
            var writer = new LogFileWriter(primary, fallback);

            Assert.True(writer.TryAppend("app-test.log", "line\n"));

            Assert.Equal(primary, writer.ActiveDirectory);
            Assert.True(File.Exists(Path.Combine(primary, "app-test.log")));
            Assert.False(Directory.Exists(fallback));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "fl-log-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests -c Release --filter "FullyQualifiedName~LogFileWriterTests"`
Expected: 编译失败，`LogFileWriter` 与 `LogFileWriterTests` 引用的类型不存在。

- [ ] **Step 3: 实现 `AppPaths.LocalLowLogsDirectory` 与 `LogFileWriter`**

`AppPaths.cs` 追加：

```csharp
/// <summary>
/// Low-integrity processes cannot write under Roaming AppData. LocalLow stays
/// writable and is where the log writer falls back.
/// </summary>
public static string LocalLowLogsDirectory { get; } = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
    "AppData",
    "LocalLow",
    "FloatingLyrics",
    "logs");
```

`LogFileWriter.cs`：按以下要点实现（调用方负责串行化）：

- 字段：`_primaryDirectory`、`_fallbackDirectory`、`_activeDirectory`（初始为 primary）、
  `HashSet<string> _prunedDirectories`（`StringComparer.OrdinalIgnoreCase`）。
- `ActiveDirectory => _activeDirectory`。
- `TryAppend(fileName, line)`：先 `TryAppendTo(_activeDirectory, ...)`；失败且当前不是 fallback 时尝试 fallback，
  成功则把 `_activeDirectory` 永久切到 fallback 并返回 `true`；否则返回 `false`。
- `TryAppendTo`：`Directory.CreateDirectory` → 每个目录只执行一次 `PruneOldLogs` → `File.AppendAllText(..., Encoding.UTF8)`；
  捕获 `IOException` / `UnauthorizedAccessException` 返回 `false`。
- `PruneOldLogs`：沿用原逻辑（`app-*.log` 超过 7 天删除，删除异常吞掉）。

- [ ] **Step 4: 改造 `AppLog`**

`AppLog` 保留静态 `Gate`、`Info/Warn/Error/Write`，内部改为：

```csharp
private static readonly LogFileWriter Writer =
    new(AppPaths.LogsDirectory, AppPaths.LocalLowLogsDirectory);
```

`Write` 内构造 `line` 与 `fileName = $"app-{DateTime.Now:yyyyMMdd}.log"`，在 `lock (Gate)` 中调用
`Writer.TryAppend(fileName, line)`；删除原 `PruneOldLogs`、`_oldLogsPruned`、`Retention` 与直接文件写入代码。
`AppLogTraceListener` 不动。

- [ ] **Step 5: 运行测试确认通过**

Run: `dotnet test tests/FloatingLyrics.App.Tests -c Release --filter "FullyQualifiedName~LogFileWriterTests"`
Expected: PASS（2 个用例）。

- [ ] **Step 6: 构建并提交**

Run: `dotnet build FloatingLyrics.sln -c Release`
Expected: 0 errors。

```bash
git add src/FloatingLyrics.App/AppPaths.cs src/FloatingLyrics.App/Infrastructure/LogFileWriter.cs src/FloatingLyrics.App/Infrastructure/AppLog.cs tests/FloatingLyrics.App.Tests/Infrastructure/LogFileWriterTests.cs
git commit -m "fix(logging): fall back to LocalLow when Roaming is not writable"
```

---

### Task 2: 完整性检测与“结果导向”的激活流程

**Files:**
- Modify: `src/FloatingLyrics.App/Infrastructure/NeteaseLauncher.cs`
- Test: `tests/FloatingLyrics.App.Tests/Infrastructure/NeteaseLauncherTests.cs`

**Interfaces:**
- Consumes: 现有常量与 `NativeMethods`；`FindWindowByClass`、`FindFallbackWindow`、`TryStartFromExecutable`、`TryStartFromAppId`。
- Produces:
  - `internal static bool NeteaseLauncher.CanControlWindows()`：当前进程完整性 RID ≥ `0x2000`（Medium）时为 `true`；查询失败时按 `true` 处理（保守回退到原有行为）。
  - 私有辅助：`IntPtr FindVisibleMainWindow()`、`bool WaitForMainWindowVisible(TimeSpan)`、`bool WaitForVisible(IntPtr, TimeSpan)`。

- [ ] **Step 1: 新增失败测试**

新建 `tests/FloatingLyrics.App.Tests/Infrastructure/NeteaseLauncherTests.cs`：

```csharp
using FloatingLyrics.App.Infrastructure;

namespace FloatingLyrics.App.Tests.Infrastructure;

/// <summary>
/// Locks the integrity probe: the test host runs at medium integrity, where
/// direct window control is allowed. A Low-integrity runner must report false.
/// </summary>
public class NeteaseLauncherTests
{
    [Fact]
    public void CanControlWindows_IsTrueForTheMediumIntegrityTestHost()
    {
        Assert.True(NeteaseLauncher.CanControlWindows());
    }
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests -c Release --filter "FullyQualifiedName~NeteaseLauncherTests"`
Expected: 编译失败，`NeteaseLauncher.CanControlWindows` 不存在。

- [ ] **Step 3: 实现完整性检测**

在 `NeteaseLauncher` 中新增常量 `SecurityMandatoryMediumRid = 0x2000`、`TokenQuery = 0x0008`、
`TokenIntegrityLevel = 25`，以及：

```csharp
/// <summary>
/// Processes below medium integrity cannot send window messages to the client
/// (UIPI); only the shell-brokered protocol path remains available.
/// </summary>
internal static bool CanControlWindows()
```

实现要点：`OpenProcessToken(GetCurrentProcess(), TokenQuery, out token)`；
`GetTokenInformation(token, TokenIntegrityLevel, byte[128], ..., out _)`；
从返回缓冲区偏移 0 读出 SID 指针，读 `SubAuthorityCount`，取最后一个子权威值作为 RID；
返回 `rid >= SecurityMandatoryMediumRid`。任何一步失败（含 `DllNotFoundException` / `EntryPointNotFoundException`）返回 `true`；
token 用 `finally { CloseHandle(token); }` 释放。`NativeMethods` 追加：

```csharp
[DllImport("advapi32.dll", SetLastError = true)]
[return: MarshalAs(UnmanagedType.Bool)]
internal static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

[DllImport("advapi32.dll", SetLastError = true)]
[return: MarshalAs(UnmanagedType.Bool)]
internal static extern bool GetTokenInformation(
    IntPtr token, int infoClass, byte[] info, int length, out int returned);

[DllImport("kernel32.dll")]
internal static extern IntPtr GetCurrentProcess();

[DllImport("kernel32.dll", SetLastError = true)]
[return: MarshalAs(UnmanagedType.Bool)]
internal static extern bool CloseHandle(IntPtr handle);
```

- [ ] **Step 4: 运行测试确认通过**

Run: `dotnet test tests/FloatingLyrics.App.Tests -c Release --filter "FullyQualifiedName~NeteaseLauncherTests"`
Expected: PASS。

- [ ] **Step 5: 重构激活流程**

在 `NeteaseLauncher.cs` 中按以下行为改造（保留 `TryOpen` 的调用顺序：激活 → 协议 → 启动 exe → AppId）：

`TryActivateRunning()`：
- 先对全局 `FindWindow(MainWindowClass)` 调用 `TryActivateWindow`；
- 再按进程枚举主窗口（跳过与全局相同的句柄）与可见兜底窗口，逐个 `TryActivateWindow`；
- 进程对象在 `finally` 中释放（沿用现有代码）。

`TryActivateWindow(IntPtr handle)`：
- `IsWindowVisible && !IsIconic` → `BringToForeground(handle)`，返回 `true`；
- `!CanControlWindows()` → 返回 `false`（UIPI 会拦截后续操作，交给协议路径）；
- `IsIconic` → `SendMessageTimeout(WM_SYSCOMMAND, SC_RESTORE, SmtoAbortIfHung, 2000)`，
  然后 `WaitForVisible(handle, 1.5s)`；
- 隐藏且非最小化 → 直接返回 `false`（交给协议路径，不再调用 `ShowWindow`）。

`BringToForeground(IntPtr handle)`：删除 `ShowWindow` 与 `SC_RESTORE`（已移到 `TryActivateWindow`），
保留 `AttachThreadInput` + 两次 `SetWindowPos`（topmost 脉冲）+ `BringWindowToTop` + `SetForegroundWindow`。
**该函数只允许对已确认可见的窗口调用。**

新增辅助：

```csharp
private static IntPtr FindVisibleMainWindow()   // FindWindow 且 IsWindowVisible 且 !IsIconic
private static bool WaitForVisible(IntPtr handle, TimeSpan timeout)      // 100ms 轮询；可见后 BringToForeground 并返回 true
private static bool WaitForMainWindowVisible(TimeSpan timeout)           // 200ms 轮询 FindVisibleMainWindow；可见后 BringToForeground 并返回 true
```

`TryActivateViaProtocol()`：保持 `Process.Start("orpheus://", UseShellExecute = true)` 与异常捕获；
启动后改为 `WaitForMainWindowVisible(TimeSpan.FromSeconds(8))`，不再在轮询里调用 `TryActivateRunning`。

`TryStartFromExecutable()` / `TryStartFromAppId()`：启动成功后返回
`WaitForMainWindowVisible(TimeSpan.FromSeconds(6))`；窗口未出现时记录警告并返回 `false`，
使 `App.OpenNeteaseAsync` 的失败提示能够生效。

日志文案：可见恢复保留 `NetEase client window restored.`；协议恢复使用
`NetEase client window restored through the orpheus protocol.`；超时使用
`NetEase client window did not become visible.`（`Warn`）。

- [ ] **Step 6: 构建并提交**

Run: `dotnet build FloatingLyrics.sln -c Release`
Expected: 0 errors。

```bash
git add src/FloatingLyrics.App/Infrastructure/NeteaseLauncher.cs tests/FloatingLyrics.App.Tests/Infrastructure/NeteaseLauncherTests.cs
git commit -m "fix(netease): verify window visibility and surface tray-hidden clients through the protocol"
```

---

### Task 3: 端到端验证与文档提交

**Files:**
- Test: 无新增仓库文件；验证脚本写到 `$env:TEMP\fl-verify\`（不入库）。
- Docs: `docs/superpowers/specs/2026-12-04-netease-open-robustness-design.md`、
  `docs/superpowers/plans/2026-12-04-netease-open-robustness.md`。

**Interfaces:**
- Consumes: Task 1 / Task 2 的产物；`artifacts\publish` 无需重新发布，直接运行
  `src\FloatingLyrics.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\FloatingLyrics.exe`。

- [ ] **Step 1: 全量构建与测试**

Run: `dotnet build FloatingLyrics.sln -c Release`
Then: `dotnet test FloatingLyrics.sln -c Release`
Expected: 0 errors；全部测试通过。

- [ ] **Step 2: 准备验证脚本**

写入 `$env:TEMP\fl-verify\launch-low.ps1`（低完整性令牌启动器，验证后可删除）：

```powershell
param([Parameter(Mandatory=$true)][string]$Exe)
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class LowLauncher {
  [DllImport("advapi32.dll", SetLastError=true)] static extern bool OpenProcessToken(IntPtr p, uint a, out IntPtr t);
  [DllImport("advapi32.dll", SetLastError=true)] static extern bool CreateRestrictedToken(IntPtr t, uint f, uint dc, IntPtr d, uint xc, IntPtr x, uint rc, IntPtr r, out IntPtr rt);
  [DllImport("advapi32.dll", SetLastError=true)] static extern bool ConvertStringSidToSidW(string s, out IntPtr sid);
  [DllImport("advapi32.dll", SetLastError=true)] static extern bool SetTokenInformation(IntPtr t, int cls, byte[] info, int len);
  [DllImport("advapi32.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern bool CreateProcessAsUser(IntPtr t, string app, string cmd, IntPtr pa, IntPtr ta, bool ih, uint f, IntPtr env, string cwd, ref SI si, out PI pi);
  [DllImport("advapi32.dll", SetLastError=true)] static extern bool GetTokenInformation(IntPtr t, int cls, byte[] info, int len, out int ret);
  [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
  [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint a, bool i, int pid);
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] public struct SI { public int cb; public string r, d, t; public int x, y, xs, ys, xc, yc, fill, flags; public short show, cb2; public IntPtr r2, i, o, e; }
  [StructLayout(LayoutKind.Sequential)] public struct PI { public IntPtr p, t; public int pid, tid; }
  public static IntPtr Launch(string exe) {
    IntPtr token; OpenProcessToken(GetCurrentProcess(), 0xF01FF, out token);
    IntPtr restricted; CreateRestrictedToken(token, 0x4, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, IntPtr.Zero, out restricted);
    IntPtr sid; ConvertStringSidToSidW("S-1-16-4096", out sid);
    int sidLen = 8 + Marshal.ReadByte(sid, 1) * 4;
    var info = new byte[16 + sidLen];
    BitConverter.GetBytes(sid.ToInt64()).CopyTo(info, 0);
    BitConverter.GetBytes(0x20u).CopyTo(info, 8);
    for (int i = 0; i < sidLen; i++) info[16 + i] = Marshal.ReadByte(new IntPtr(sid.ToInt64() + i));
    SetTokenInformation(restricted, 25, info, info.Length);
    var si = new SI { cb = Marshal.SizeOf(typeof(SI)) };
    PI pi; CreateProcessAsUser(restricted, null, exe, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref si, out pi);
    return new IntPtr(pi.pid);
  }
  public static int Level(int pid) {
    IntPtr p = OpenProcess(0x0400, false, pid); IntPtr t;
    if (!OpenProcessToken(p, 0x0008, out t)) return -1;
    var buf = new byte[128]; int ret;
    if (!GetTokenInformation(t, 25, buf, buf.Length, out ret)) return -1;
    long sidPtr = BitConverter.ToInt64(buf, 0);
    int count = Marshal.ReadByte(new IntPtr(sidPtr), 1);
    return Marshal.ReadInt32(new IntPtr(sidPtr + 8 + (count - 1) * 4));
  }
}
"@
$pidValue = [LowLauncher]::Launch($Exe)
Start-Sleep -Seconds 2
$rid = [LowLauncher]::Level($pidValue.ToInt32())
"pid=$pidValue integrity=0x{0:X}" -f $rid
```

Note: `TOKEN_MANDATORY_LABEL` 的 SID 内容必须放在结构之后的缓冲区里（`info[16..]`），`BitConverter` 写入的指针指向该缓冲区。
Expected: 输出 `integrity=0x1000`（Low）。若脚本报权限错误，改为在任务管理器中以“低完整性”方式启动，或跳过本步并在报告里注明。

- [ ] **Step 3: Medium 实例验证**

1. 结束当前 `FloatingLyrics` 进程（任务管理器或 `Stop-Process`）。
2. 启动新构建：`Start-Process explorer.exe -ArgumentList "`"<repo>\src\FloatingLyrics.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\FloatingLyrics.exe`""`
   （经 explorer 启动可脱离工具会话的作业对象，避免命令结束后被回收）。
3. 另起一次命令：枚举该进程的顶层窗口，取 class 以 `HwndWrapper` 开头、标题为 `FloatingLyrics` 的可见窗口作为小组件，
   用 `OpenProcessToken` + `GetTokenInformation(TokenIntegrityLevel)` 确认进程为 Medium。
4. 将网易云主窗口 `OrpheusBrowserHost` 隐藏（`ShowWindow(SW_HIDE)`），用真实鼠标点击小组件封面中心
   （`x = 窗口左边 + 高度/2`，`y = 窗口垂直中心`）。
5. 点击后每 100ms 采样 `IsWindowVisible` 与 `GetForegroundWindow`，持续 3 秒。

Expected: 2 秒内窗口可见且成为前台；`%APPDATA%\FloatingLyrics\logs\app-*.log` 出现
`restored through the orpheus protocol`，且无 `did not become visible`。

- [ ] **Step 4: Low 实例验证**

1. 结束 Medium 实例。
2. **在同一次 shell 调用中**完成：运行 Task 3 Step 2 的脚本启动同一 exe → 确认输出 `integrity=0x1000` →
   等待 3 秒 → 按 Step 3 第 4–5 步隐藏网易云、点击封面、采样 → 结束时 `Stop-Process` 回收该 Low 实例。
   （低权限进程由工具 shell 直接创建，必须在同一会话内完成测试，避免作业对象在命令结束时回收它。）

Expected: 2 秒内窗口可见且成为前台；日志写入
`%USERPROFILE%\AppData\LocalLow\FloatingLyrics\logs\app-*.log`（Roaming 目录无新增行）。

- [ ] **Step 5: 最小化与冷启动验证**

1. 网易云最小化（`SC_MINIMIZE`）→ 点封面：1.5 秒内恢复可见并置前。
2. 完全退出网易云 → 点封面：客户端启动后窗口可见（≤10 秒），日志无失败警告。
3. 快速连续点击封面 3 次：只出现一条协议启动记录。

- [ ] **Step 6: 提交文档**

```bash
git add docs/superpowers/specs/2026-12-04-netease-open-robustness-design.md docs/superpowers/plans/2026-12-04-netease-open-robustness.md
git commit -m "docs: record NetEase activation robustness design and plan"
```
