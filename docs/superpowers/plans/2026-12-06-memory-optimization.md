# 内存与性能优化 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 在不改变任何用户可见效果的前提下，把设置关闭、持续播放时的任务管理器私有工作集从约 74MB 降到 55MB 以内，并消除随时间增长。

**Architecture:** 定点减量（小组件封面按显示尺寸解码、字形缓存预算下调、尘埃快照按墨迹裁剪、共享 SMTC 轮询）加事件式后台回收；所有改动以渲染输出等价为验收前提。

**Tech Stack:** .NET 10、WPF、Win32 分层窗口、WinRT SMTC、xUnit + Xunit.StaFact。

**Spec:** `docs/superpowers/specs/2026-12-06-memory-optimization-design.md`

## Global Constraints

- 不改变任何用户可见效果：渲染输出逐像素等价；封面 >96px 源图只允许低于目视阈值的重采样差；设置界面外观不变。
- 以用户当前 `config.json` 为基准：单行歌词、dust + glitch 退场、音乐响应开、任务栏小组件开、3D 透视开。不得修改用户配置文件或默认配置值。
- 内存口径：任务管理器私有工作集（`Win32_PerfRawData_PerfProc_Process.WorkingSetPrivate`）。验收：干净启动连续播放 10 分钟平均 ≤55MB、最大 ≤60MB；30 分钟首末 5 分钟均值差 ≤5MB；CPU 平均 ≤102ms/s。
- 注释与日志用英文；面向用户的 UI 文案用中文。
- Core 不引用 WPF/WinForms/Win32；App 相关逻辑留在 App。
- 测试：xUnit；需要 WPF 的用例用 `[StaFact]`；渲染确定性使用传入的 seeded `Random` 或 `FL_DETERMINISTIC_SEED`。
- 不得在动画进行中做阻塞 UI 线程的 GC；回收只在线程池执行，`TrimWorkingSet` 延迟执行。
- 每个任务结束独立提交。构建：`dotnet build FloatingLyrics.sln -c Release`；全部测试：`dotnet test FloatingLyrics.sln -c Debug`。
- 若 `dotnet test` 因仓库目录完整性标签报 testhost `OpenProcess ... 拒绝访问`，在仓库外 `git worktree` 中执行测试（见 CLAUDE.md）。

## Review Focus

- 非方图 / 超大封面源：解码后长边不超过 96px，小图不被放大，封面在小组件里无可见模糊。
- 墨迹贴边或全透明的尘埃帧：裁剪后无越界、无粒子丢失，退场位置与粒子轨迹不变。
- 音乐响应开启、连续播放时的回收：没有可见卡顿，设置关闭后 60 秒内内存回落。
- `followAnyPlayer` 动态切换且当前播放器不是网易云：小组件仍只跟随网易云，歌词跟随配置，传输按钮作用于正确会话。
- 播放中打开 / 关闭设置：界面与主题不变、无闪烁，关闭后内存回落。

---

### Task 0: 固定基线证据

**Files:**
- Create: `artifacts/memory-opt/`（本地产物目录，git 忽略）

**Interfaces:**
- Consumes: 已提交的 2.2.0 基线 exe `artifacts/publish/FloatingLyrics.exe`。
- Produces: `artifacts/memory-opt/before-preview.png`、`artifacts/memory-opt/before-widget.png`、`artifacts/memory-opt/before-settings.png` 与基线采样说明。

- [ ] **Step 1: 确认当前无 FloatingLyrics 进程且音乐在播放**

Run:
```powershell
Get-Process FloatingLyrics,FloatingLyrics-2.2.0 -ErrorAction SilentlyContinue
dotnet run --project tools/FloatingLyrics.Probe -- smtc
```
Expected: 无残留进程；Probe 输出 `IsPlaying=True` 且 source 为 `cloudmusic.exe`。若未播放，记录当前状态并在报告中注明。

- [ ] **Step 2: 用基线 exe 启动预览并截图**

把 `artifacts/publish/FloatingLyrics.exe` 复制到 `%TEMP%\fl-mem-opt-baseline\`，以 `--preview` 启动并设置 `FL_DETERMINISTIC_SEED=20261206`，等待 6 秒后截取主屏：

```powershell
$repo = (Get-Location).Path
$dir = Join-Path $env:TEMP 'fl-mem-opt-baseline'; New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item artifacts/publish/FloatingLyrics.exe (Join-Path $dir 'FloatingLyrics.exe') -Force
$env:FL_DETERMINISTIC_SEED = '20261206'
$p = Start-Process (Join-Path $dir 'FloatingLyrics.exe') -ArgumentList '--preview' -PassThru
Start-Sleep -Seconds 6
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
$out = Join-Path $repo 'artifacts/memory-opt'
New-Item -ItemType Directory -Force $out | Out-Null
$bmp.Save((Join-Path $out 'before-preview.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
Stop-Process -Id $p.Id
```

Expected: 生成预览截图；记录预览使用的临时默认配置不影响用户 `config.json`。

- [ ] **Step 3: 截取小组件与设置窗口**

启动同一基线 exe（不带 `--preview`，读取用户配置），等待小组件出现并稳定在同一首歌后，用 `EnumWindows` 找到 PID 的 `FloatingLyrics` 窗口 84×26 区域截图，保存 `before-widget.png`；再打开设置窗口，截图保存 `before-settings.png`，关闭设置并退出应用。

Expected: 三张基线图存在；应用退出，用户配置未被修改。

---

### Task 1: 小组件封面按显示尺寸解码

**Files:**
- Create: `src/FloatingLyrics.App/Taskbar/CoverDecode.cs`
- Modify: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetController.cs`（`TryDecodeCover` 改为委托）
- Test: `tests/FloatingLyrics.App.Tests/Taskbar/CoverDecodeTests.cs`

**Interfaces:**
- Consumes: `byte[]`（SMTC 缩略图原始字节）。
- Produces: `internal static class CoverDecode { internal const int MaxDecodePixels = 96; internal static System.Windows.Media.ImageSource? Decode(byte[] bytes); }`

- [ ] **Step 1: 写失败测试**

新建 `CoverDecodeTests`：

```csharp
[StaFact]
public void Decode_LargeSquare_IsCappedAt96()
{
    var bytes = Png(200, 200);
    var image = (BitmapSource)CoverDecode.Decode(bytes)!;
    Assert.Equal(96, image.PixelWidth);
    Assert.Equal(96, image.PixelHeight);
}

[StaFact]
public void Decode_SmallSquare_KeepsSourceSize()
{
    var image = (BitmapSource)CoverDecode.Decode(Png(32, 32))!;
    Assert.Equal(32, image.PixelWidth);
    Assert.Equal(32, image.PixelHeight);
}

[StaFact]
public void Decode_LargePortrait_CapsLongSide()
{
    var image = (BitmapSource)CoverDecode.Decode(Png(100, 300))!;
    Assert.Equal(96, image.PixelHeight);
    Assert.Equal(32, image.PixelWidth);
}

[Fact]
public void Decode_InvalidBytes_ReturnsNull() =>
    Assert.Null(CoverDecode.Decode([1, 2, 3]));
```

`Png(int w, int h)` 用 `WriteableBitmap` + `PngBitmapEncoder` 生成纯色 PNG 字节。

- [ ] **Step 2: 运行确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter CoverDecodeTests`
Expected: 编译失败（`CoverDecode` 不存在）。

- [ ] **Step 3: 实现 `CoverDecode` 并接入控制器**

`Decode` 用 `BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None)` 读取首帧 `PixelWidth/PixelHeight`；仅当长边 >96 时设置对应的 `DecodePixelWidth` 或 `DecodePixelHeight = 96`（不放大）；`CacheOption.OnLoad`、`Freeze()`；异常时记录 `Taskbar widget cover decode failed: ...` 并返回 null。

`TaskbarWidgetController.TryDecodeCover` 改为 `=> CoverDecode.Decode(bytes);`，删除原方法体。

- [ ] **Step 4: 运行测试**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter CoverDecodeTests`
Expected: 4 个用例通过。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Taskbar/CoverDecode.cs src/FloatingLyrics.App/Taskbar/TaskbarWidgetController.cs tests/FloatingLyrics.App.Tests/Taskbar/CoverDecodeTests.cs
git commit -m "perf: decode widget cover at display size"
```

---

### Task 2: 尘埃快照按墨迹包围盒裁剪

**Files:**
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/DustExit.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/OverlayManager.Fading.cs`
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/DustExitTests.cs`

**Interfaces:**
- Consumes: `LineRenderSurface.FrameBuffer`（`Span<byte>`，整行 DIB）。
- Produces: `DustExit.Create(ReadOnlySpan<byte> frame, int width, int height, double dpr, int paddingPixels, int seed, IReadOnlyList<double>? glyphWidths = null)`；`PixelWidth/Height/OffsetX/OffsetY` 语义不变（相对行 surface）；新增 `internal int SnapshotPixelWidth { get; }`、`internal int SnapshotPixelHeight { get; }`。

- [ ] **Step 1: 写失败测试**

在 `DustExitTests` 增加：

```csharp
[Fact]
public void Create_CopiesOnlyInkBoundsIntoSnapshot()
{
    var frame = new byte[16 * 8 * 4];
    FillOpaqueRed(frame, 16, 6, 2, 4, 4);
    using var dust = DustExit.Create(frame, 16, 8, dpr: 1, paddingPixels: 2, seed: 3);

    Assert.Equal(4, dust.SnapshotPixelWidth);
    Assert.Equal(4, dust.SnapshotPixelHeight);
    Assert.Equal(4, dust.OffsetX);
    Assert.Equal(0, dust.OffsetY);
}

[Fact]
public void Render_MatchesExistingPlacementForOffsetInk()
{
    var frame = new byte[16 * 8 * 4];
    FillOpaqueRed(frame, 16, 6, 2, 4, 4);
    using var dust = DustExit.Create(frame, 16, 8, dpr: 1, paddingPixels: 2, seed: 3);
    var target = new byte[dust.PixelWidth * dust.PixelHeight * 4];

    dust.Render(0, target, dust.PixelWidth, dust.PixelHeight);

    // 4x4 red block at frame (6,2); crop padding 2 -> buffer 8x8, content at (2,2).
    Assert.Equal(255, target[(2 * 8 + 2) * 4 + 3]);
    Assert.Equal(255, target[(5 * 8 + 5) * 4 + 3]);
    Assert.Equal(0, target[(0 * 8 + 0) * 4 + 3]);
}
```

（`FillOpaqueRed` 已存在于该测试文件。）

- [ ] **Step 2: 运行确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter DustExitTests`
Expected: 编译失败（`SnapshotPixelWidth` 不存在）。

- [ ] **Step 3: 实现裁剪**

在 `DustExit.Create(ReadOnlySpan<byte> frame, ...)` 中：

1. 用现有块大小 `block = max(2, ceil(sqrt((double)width * height / ParticleBudget)))` 扫描全帧，得到 `inkMinX/inkMaxX/inkMinY/inkMaxY` 与粒子（`SourceX/SourceY` 仍为帧坐标）。
2. 无墨迹时把包围盒退化为整帧，保持现有空帧行为。
3. 分配 `snapshot = new byte[(inkMaxX-inkMinX) * (inkMaxY-inkMinY) * 4]`，逐行复制该子矩形。
4. 粒子 `SourceX -= inkMinX; SourceY -= inkMinY`；`AssignParticleGlyphs` 在重映射前按原帧坐标执行。
5. `ComputeCrop` 在快照坐标（0..inkW/inkH）上执行；`OffsetX = inkMinX + cropX`，`OffsetY = inkMinY + cropY`。
6. 构造函数保存 `_originX/_originY`、快照尺寸；`Render` 的源索引直接使用重映射后的粒子坐标。

`TryStartDust` 删除快照分配/复制，改为：

```csharp
var dust = DustExit.Create(
    line.Surface.FrameBuffer,
    snapshotWidth,
    snapshotHeight,
    dpr,
    paddingPixels,
    _random.Next(),
    glyphWidths);
```

删除 `OverlayManager` 的 `_dustSnapshot` 字段及其在 `OverlayManager.cs` / `OverlayManager.Fading.cs` 的全部引用（`OnIdleTrimTick`、`Dispose`、失败分支）。

- [ ] **Step 4: 运行尘埃与合成相关测试**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "DustExitTests|LineCompositorTests"`
Expected: 全部通过，原有 `Create_OpaqueSnapshot_ProducesParticlesAndMarginSizedBuffer`、`Create_InkInsidePadding_CropsToInkBoundsWithOffset` 等不变。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/Rendering/DustExit.cs src/FloatingLyrics.App/Overlay/Rendering/OverlayManager.Fading.cs src/FloatingLyrics.App/Overlay/OverlayManager.cs tests/FloatingLyrics.App.Tests/Overlay/DustExitTests.cs
git commit -m "perf: crop dust snapshot to ink bounds"
```

---

### Task 3: 字形缓存预算下调

**Files:**
- Modify: `src/FloatingLyrics.App/Overlay/GlyphBitmapCache.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/GlyphBitmapCacheTests.cs`

**Interfaces:**
- Consumes: 现有 `GlyphBitmapCache(long budgetBytes = DefaultBudgetBytes)`。
- Produces: `DefaultBudgetBytes = 4MB`；烘焙输出不变。

- [ ] **Step 1: 更新失败测试**

把 `DefaultBudget_IsEightMegabytes` 改为：

```csharp
[Fact]
public void DefaultBudget_IsFourMegabytes()
{
    Assert.Equal(4 * OneMegabyte, new GlyphBitmapCache().BudgetBytes);
}
```

新增：

```csharp
[StaFact]
public void SameKey_SamePixels_AcrossBudgets()
{
    var style = CreateStyle();
    var a = new GlyphBitmapCache(4 * OneMegabyte).Get("A", style);
    var b = new GlyphBitmapCache(8 * OneMegabyte).Get("A", style);
    Assert.Equal(a.Pixels, b.Pixels);
}
```

- [ ] **Step 2: 运行确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter GlyphBitmapCacheTests`
Expected: `DefaultBudget_IsFourMegabytes` 失败（实际 8MB）。

- [ ] **Step 3: 改预算**

`public const long DefaultBudgetBytes = 4L * 1024 * 1024;`

- [ ] **Step 4: 运行测试**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter GlyphBitmapCacheTests`
Expected: 全部通过。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/GlyphBitmapCache.cs tests/FloatingLyrics.App.Tests/Overlay/GlyphBitmapCacheTests.cs
git commit -m "perf: lower glyph cache budget to 4 MB"
```

---

### Task 4: 事件式内存回收与诊断日志

**Files:**
- Create: `src/FloatingLyrics.App/Infrastructure/ProcessMemory.cs`
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/OverlayManager.Frames.cs`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs`
- Modify: `tools/measure-memory.ps1`

**Interfaces:**
- Consumes: `OverlayManager.ClearIdleGlyphCache()`、`ClearAll(bool)`、`CloseFading(...)`、`SettingsWindow.Cleanup()`。
- Produces: `public void OverlayManager.RequestMemoryReclaim(string reason)`；`internal static class ProcessMemory { internal static long GetPrivateWorkingSetBytes(); internal static long GetPrivateBytes(); internal static int GetHandleCount(); }`

- [ ] **Step 1: 实现 `ProcessMemory`**

`GetProcessMemoryInfo`（psapi）配合 `PROCESS_MEMORY_COUNTERS_EX` 返回 `PrivateWorkingSetSize` 与 `PrivateUsage`；`GetHandleCount` 用 `Process.GetCurrentProcess().HandleCount` 并在用后释放。无托管分配。

- [ ] **Step 2: 在 `OverlayManager` 加回收器**

- 新增 2 秒一次性 `DispatcherTimer _reclaimTimer`（`DispatcherPriority.Background`）与 `string? _reclaimReason`。
- `RequestMemoryReclaim(string reason)`：`_reclaimReason = reason; _reclaimTimer.Stop(); _reclaimTimer.Start();`。
- Tick：停止定时器，`var reason = _reclaimReason; _ = Task.Run(() => Reclaim(reason));`。
- `Reclaim`：记录前值 → `GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: false)` → `Thread.Sleep(2000)` → `NativeMethods.TrimWorkingSet()` → 记录后值与句柄，`AppLog.Info($"Memory reclaim after {reason}: private WS ... MB -> ... MB, handles ... -> ...")`。用 `Interlocked` 防止并发重入。
- 删除 `_idleTrimTimer` / `OnIdleTrimTick`；`ClearIdleGlyphCache` 在清缓存后调用 `RequestMemoryReclaim("overlay-idle")`。
- `ClearAll(animate:false)` 结束后若 `_lines.Count == 0 && _previewLine is null && _fading.Count == 0`，调用 `RequestMemoryReclaim("lyrics-reset")`。
- 淡出完成路径：`OverlayManager.Frames.cs` 中每次 `_fading.Remove(...)` + `CloseFading(...)` 之后，若 `_lines.Count == 0 && _previewLine is null && _fading.Count == 0`，调用 `RequestMemoryReclaim("overlay-idle")`；`HideFading()` 的 `_fading.Clear()` 之后同样检查。

- [ ] **Step 3: 设置关闭触发回收**

`SettingsWindow.Cleanup()` 中，`_overlay.ClearIdleGlyphCache();` 之后增加：

```csharp
_overlay.RequestMemoryReclaim("settings-closed");
```

- [ ] **Step 4: 扩展诊断日志**

在 `OverlayManager.Frames.cs` 的每分钟日志中追加：

```csharp
$" Private WS {ProcessMemory.GetPrivateWorkingSetBytes() / (1024.0 * 1024.0):F1} MB, "
+ $"private {ProcessMemory.GetPrivateBytes() / (1024.0 * 1024.0):F1} MB, "
+ $"handles {ProcessMemory.GetHandleCount()}, lines {_lines.Count}."
```

- [ ] **Step 5: 采样脚本增加句柄列**

`tools/measure-memory.ps1`：样本对象增加 `HandleCount = [int]$process.HandleCount`；CSV 与结束统计增加 `HandleCount` 的 min/avg/max（无阈值判定）。

- [ ] **Step 6: 构建并跑全部测试**

Run:
```powershell
dotnet build FloatingLyrics.sln -c Release
dotnet test FloatingLyrics.sln -c Debug
```
Expected: 全部通过。

- [ ] **Step 7: 手工验证回收日志**

启动新构建的应用，播放中打开再关闭设置；在 `%APPDATA%\FloatingLyrics\logs\` 中确认出现 `Settings window closed.` 与 `Memory reclaim after settings-closed: ...`，且 60 秒内任务管理器私有工作集回到打开前 +5MB 内。

- [ ] **Step 8: 提交**

```bash
git add src/FloatingLyrics.App/Infrastructure/ProcessMemory.cs src/FloatingLyrics.App/Overlay/OverlayManager.cs src/FloatingLyrics.App/Overlay/Rendering/OverlayManager.Frames.cs src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs tools/measure-memory.ps1
git commit -m "perf: reclaim memory on overlay and settings lifecycle events"
```

---

### Task 5: 共享 SMTC 会话轮询

**Files:**
- Create: `src/FloatingLyrics.Core/Playback/SmtcSessionSelection.cs`
- Create: `src/FloatingLyrics.App/Playback/SmtcSessionHub.cs`
- Create: `src/FloatingLyrics.App/Playback/SmtcPlaybackView.cs`
- Delete: `src/FloatingLyrics.App/Playback/SmtcPlaybackWatcher.cs`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`
- Modify: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetController.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Playback/SmtcSessionSelectionTests.cs`

**Interfaces:**
- Consumes: `IPlaybackWatcher`、`IPlaybackController`、`NeteaseSessionFilter`、`PlaybackSample`。
- Produces:
  - Core: `public readonly record struct SmtcSessionInfo(bool IsNetease, bool IsReadable, bool IsPlaying, DateTimeOffset LastUpdated);`、`public static class SmtcSessionSelection { public static int Select(IReadOnlyList<SmtcSessionInfo> sessions, bool followAnyPlayer); }`（返回索引或 -1；`IsReadable=false` 的会话跳过但不影响「是否存在网易云会话」的判定）。
  - App: `internal sealed class SmtcSessionHub : IAsyncDisposable { internal SmtcPlaybackView CreateView(bool followAnyPlayer); internal Task StartAsync(CancellationToken ct = default); internal Task<bool> TryControlAsync(SmtcPlaybackView view, Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> operation, string name, CancellationToken ct); }`
  - App: `internal sealed class SmtcPlaybackView : IPlaybackWatcher, IPlaybackController { public bool FollowAnyPlayer { get; set; } }`

- [ ] **Step 1: 写 Core 选择逻辑测试**

```csharp
[Fact]
public void Select_PrefersPlayingNetease()
{
    var sessions = new[]
    {
        new SmtcSessionInfo(true, true, false, DateTimeOffset.UnixEpoch),
        new SmtcSessionInfo(true, true, true, DateTimeOffset.UnixEpoch),
        new SmtcSessionInfo(false, true, true, DateTimeOffset.UnixEpoch.AddHours(1)),
    };
    Assert.Equal(1, SmtcSessionSelection.Select(sessions, followAnyPlayer: false));
}

[Fact]
public void Select_FollowAnyPlayer_AllowsOtherPlayers()
{
    var sessions = new[] { new SmtcSessionInfo(false, true, true, DateTimeOffset.UnixEpoch) };
    Assert.Equal(0, SmtcSessionSelection.Select(sessions, followAnyPlayer: true));
    Assert.Equal(-1, SmtcSessionSelection.Select(sessions, followAnyPlayer: false));
}

[Fact]
public void Select_FallsBackToMostRecentlyUpdatedPaused()
{
    var sessions = new[]
    {
        new SmtcSessionInfo(true, true, false, DateTimeOffset.UnixEpoch.AddMinutes(1)),
        new SmtcSessionInfo(true, true, false, DateTimeOffset.UnixEpoch.AddMinutes(5)),
    };
    Assert.Equal(1, SmtcSessionSelection.Select(sessions, followAnyPlayer: false));
}

[Fact]
public void Select_SkipsUnreadableSessions()
{
    var sessions = new[]
    {
        new SmtcSessionInfo(true, false, true, DateTimeOffset.UnixEpoch.AddHours(1)),
        new SmtcSessionInfo(true, true, false, DateTimeOffset.UnixEpoch),
    };
    Assert.Equal(1, SmtcSessionSelection.Select(sessions, followAnyPlayer: false));
}

[Fact]
public void Select_Empty_ReturnsMinusOne() =>
    Assert.Equal(-1, SmtcSessionSelection.Select(Array.Empty<SmtcSessionInfo>(), followAnyPlayer: true));
```

- [ ] **Step 2: 运行确认失败**

Run: `dotnet test tests/FloatingLyrics.Core.Tests --filter SmtcSessionSelectionTests`
Expected: 编译失败。

- [ ] **Step 3: 实现 Core 选择逻辑**

按现有 `SelectSession` 规则实现：跳过不匹配策略的会话；第一个 `IsPlaying` 返回；否则取 `LastUpdated` 最大者；空返回 -1。

- [ ] **Step 4: 实现 Hub 与 View**

`SmtcSessionHub`：

- 单个 `GlobalSystemMediaTransportControlsSessionManager`（失败时置空并重试）与 500ms 轮询。
- 每轮：`GetSessions` → 构造 `(session, SmtcSessionInfo)` 列表 → 分别按引擎视图的 `FollowAnyPlayer` 与 `false`（小组件）选择索引。
- 若两个索引相同且 ≥0：只 `CaptureAsync` 一次，把同一个 `PlaybackSample` 发给两个视图；否则分别 capture（选中的索引 ≥0 时）。
- `CaptureAsync` 保留现有逻辑：`TryGetMediaPropertiesAsync`、`GetTimelineProperties`、`GetPlaybackInfo`、位置解析、track 日志、缩略图缓存（按 `trackKey` 的 4 条 LRU）、`PlaybackSample`。
- 整个轮询异常：两个视图都 `Emit(null)`；单个 capture 失败：只对该视图 `Emit(null)`。
- 保留 `SMTC sessions without a NetEase match` 日志：引擎视图策略为仅网易云且没有匹配时输出。
- `StartAsync` 幂等；最后一个视图 `DisposeAsync` 时取消轮询。
- 视图的 `SampleReceived` 在轮询线程触发（与现状一致）；`Emit` 用 try/catch 隔离订阅者异常。
- 控制方法使用视图最近一次选中的会话（每次轮询写入视图内部 `Session`），保留现有 `Describe` 日志与失败返回 false。

`App.xaml.cs`：

```csharp
_sessionHub = new SmtcSessionHub();
_watcher = _sessionHub.CreateView(_config.Current.System.FollowAnyPlayer);
...
var widgetView = _sessionHub.CreateView(followAnyPlayer: false);
_taskbarWidget = new TaskbarWidgetController(widgetView, widgetView, _appMenu);
```

`OnExit` 中在 `_engine` 之后 `TryDispose("session hub", _sessionHub);`。

`TaskbarWidgetController`：不再拥有 watcher；`Dispose` 中删除 `_watcher.DisposeAsync()` 调用与相关注释，改为只解绑事件。

- [ ] **Step 5: 运行选择测试与全部测试**

Run:
```powershell
dotnet test tests/FloatingLyrics.Core.Tests --filter SmtcSessionSelectionTests
dotnet test FloatingLyrics.sln -c Debug
```
Expected: 全部通过。

- [ ] **Step 6: 手工行为回归**

- `dotnet run --project tools/FloatingLyrics.Probe -- smtc` 确认会话仍被识别。
- 播放网易云：歌词与小组件正常；暂停/播放/上一首/下一首按钮正常。
- 在设置中切换 `followAnyPlayer`：歌词跟随任意播放器/仅网易云；小组件始终只跟随网易云。
- 打开非网易云播放器播放：引擎按配置行为，小组件保持网易云或空态。

- [ ] **Step 7: 提交**

```bash
git add src/FloatingLyrics.Core/Playback/SmtcSessionSelection.cs src/FloatingLyrics.App/Playback/SmtcSessionHub.cs src/FloatingLyrics.App/Playback/SmtcPlaybackView.cs src/FloatingLyrics.App/App.xaml.cs src/FloatingLyrics.App/Taskbar/TaskbarWidgetController.cs tests/FloatingLyrics.Core.Tests/Playback/SmtcSessionSelectionTests.cs
git rm src/FloatingLyrics.App/Playback/SmtcPlaybackWatcher.cs
git commit -m "perf: share one SMTC session poll across overlay and widget"
```

---

### Task 6: 验收测量与回归

**Files:**
- Create: `artifacts/memory-opt/after-*.png`、`artifacts/memory-opt/*.csv`（本地产物，不提交）

**Interfaces:**
- Consumes: Task 0 基线图与 CSV、全部实现任务。
- Produces: 10 分钟 / 30 分钟测量报告与视觉对照结论。

- [ ] **Step 1: 构建发布产物并复制到临时目录**

```powershell
dotnet publish src/FloatingLyrics.App/FloatingLyrics.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=false -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/publish-after
```

复制到 `%TEMP%\fl-mem-opt-after\FloatingLyrics.exe` 后启动（不使用 `--preview`，读取用户配置）。

- [ ] **Step 2: 干净 10 分钟采样**

从未打开设置，连续播放当前配置 10 分钟：

```powershell
pwsh -File tools/measure-memory.ps1 -Minutes 10 -ProcessName FloatingLyrics
```

Expected: 任务管理器私有工作集平均 ≤55MB、最大 ≤60MB；CPU 平均 ≤102ms/s。记录 CSV 路径。

- [ ] **Step 3: 设置开关回落验证**

播放中打开设置，停留 10 秒后关闭；60 秒后读取内存并与打开前对比。

Expected: 私有工作集回到打开前 +5MB 以内；日志出现 `Memory reclaim after settings-closed`。

- [ ] **Step 4: 30 分钟长跑**

```powershell
pwsh -File tools/measure-memory.ps1 -Minutes 30 -ProcessName FloatingLyrics
```

Expected: 首末 5 分钟私有工作集均值差 ≤5MB；`HandleCount` 无单调增长；CSV 保留。

- [ ] **Step 5: 视觉对照**

- 用与 Task 0 相同的方式截取预览、小组件、设置窗口；与 `before-*.png` 做像素差统计。容差阈值：设置窗口静态截图逐像素一致；预览与小组件允许单通道差 ≤2/255 且差异像素比例 <1%（动画相位抖动）。若当前会话处于锁屏/黑屏，截图不可用：跳过像素比对，记录原因，以单元测试与代码等价性作为证据，并在报告中标注「需在解锁桌面手动复核」。
- 手工观察 3 分钟：逐字弹出、3D、尘埃、故障退场与优化前无差别。

Expected: 无可见差异；差异统计写入报告，或记录锁屏导致的手动复核遗留项。

- [ ] **Step 6: 决策门**

- 若 10 分钟平均 >55MB 或最大 >60MB：执行 Task 7。
- 若已达标：跳过 Task 7，进入 Task 8。

---

### Task 7: 条件任务——设置主题按需加载（仅当 Task 6 未达标）

**Files:**
- Modify: `src/FloatingLyrics.App/App.xaml`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Theme/SystemThemeController.cs`（如需要）
- Test: `tests/FloatingLyrics.App.Tests/Settings/SettingsWindowTests.cs`（新增主题资源用例）

**Interfaces:**
- Consumes: `SystemThemeController.ApplySystemTheme(bool)`、`ThemeTokens` 动态资源。
- Produces: 应用启动不加载 HandyControl 主题字典；设置窗口打开时加载，外观不变。

- [ ] **Step 1: 先测量主题常驻成本**

在改动前，用当前构建记录应用启动 60 秒稳定后的私有工作集（未打开设置）；将 `hc:ThemeResources`/`hc:Theme` 与 NumericUpDown 样式从 `App.xaml` 暂移到 `SettingsWindow.xaml` 的 `hc:Window.Resources` 后重新构建，重复测量。

Expected: 差值 <5MB 则放弃本任务并回退；≥5MB 继续。

- [ ] **Step 2: 实现按需加载**

- `App.xaml` 只保留自定义 `ThemeDictionary.Dark.xaml` 与必要基础资源；删除 `hc:ThemeResources`、`hc:Theme`、NumericUpDown 隐式样式。
- `SettingsWindow.xaml` 的 `hc:Window.Resources` 合并这两个 HandyControl 字典并保留 NumericUpDown 隐式样式。
- `SystemThemeController` 仍在设置窗口 `Attach` 时设置 `ThemeManager.Current.ApplicationTheme`；确认设置关闭后再次打开主题仍正确。

- [ ] **Step 3: 测试与视觉验证**

Run:
```powershell
dotnet build FloatingLyrics.sln -c Release
dotnet test FloatingLyrics.sln -c Debug
```
打开设置：截图与 `before-settings.png` 对比；切换 Windows 深/浅色主题，确认设置窗口与控件外观正确；关闭后重新打开确认主题仍正确。

- [ ] **Step 4: 复测 10 分钟内存**

同 Task 6 Step 2。Expected: 平均 ≤55MB、最大 ≤60MB。

- [ ] **Step 5: 提交（仅在达标且视觉无差异时）**

```bash
git add src/FloatingLyrics.App/App.xaml src/FloatingLyrics.App/Settings/SettingsWindow.xaml src/FloatingLyrics.App/Settings/Theme/SystemThemeController.cs tests/FloatingLyrics.App.Tests/Settings/SettingsWindowTests.cs
git commit -m "perf: load HandyControl theme only with the settings window"
```

若未达标或出现任何视觉差异：`git restore` 本任务改动，在报告中说明并停止自动扩展。

---

### Task 8: 最终整分支审查与报告

**Files:**
- Create: `artifacts/memory-opt/report.md`（本地，不提交）

**Interfaces:**
- Consumes: Task 1–7 的提交、CSV、截图、日志。
- Produces: 面向用户的最终报告。

- [ ] **Step 1: 运行完整构建与测试**

```powershell
dotnet build FloatingLyrics.sln -c Release
dotnet test FloatingLyrics.sln -c Debug
```
Expected: 全绿。

- [ ] **Step 2: 整分支代码审查**

派发 `sdd-final-reviewer` 审查 `master..HEAD` 的完整 diff，重点：回收触发、SMTC 所有权、尘埃坐标、封面解码、无可见效果回归风险。

- [ ] **Step 3: 汇总报告**

`artifacts/memory-opt/report.md` 包含：改动摘要、每项任务的提交、10/30 分钟内存与 CPU 数据、设置开关回落数据、句柄趋势、视觉对照结论、未达成项与原因、是否执行 Task 7、下一步建议。若 10 分钟平均仍 >55MB，明确说明并给出后续选项（不擅自重写应用壳）。

- [ ] **Step 4: 最终提交（如有报告或清理）**

报告在 `artifacts/`（git 忽略）时不提交；如有代码修正，按任务提交。

---

## Self-Review

- [x] 5.1 封面解码 → Task 1；5.2 字形预算 → Task 3；5.3 尘埃裁剪 → Task 2；5.4 共享轮询 → Task 5；5.5 回收 → Task 4；5.6 诊断 → Task 4；5.7 条件主题 → Task 7；验收 → Task 6；基线 → Task 0；最终审查 → Task 8。
- [x] 类型与命名一致：`CoverDecode.Decode`、`DustExit.Create(ReadOnlySpan<byte>, ...)`、`SnapshotPixelWidth/Height`、`SmtcSessionSelection.Select`、`SmtcSessionHub.CreateView`、`SmtcPlaybackView.FollowAnyPlayer`、`RequestMemoryReclaim`。
- [x] Review Focus 映射：1→Task 1；2→Task 2；3→Task 6 的设置开关与 10 分钟测量；4→Task 5 的选择测试与手工回归；5→Task 6 的设置截图与回落验证。
- [x] 比例：每个任务只给测试断言、签名与关键实现约束；未展开完整实现代码。
