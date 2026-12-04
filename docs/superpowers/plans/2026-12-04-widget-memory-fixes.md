# 小组件闪烁、内存增长与封面点击修复 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 字形缓存不再长期持有 WPF RenderTargetBitmap；小组件在被任务栏抬升时 1 帧内复位置顶；小组件整块可点击并把网易云真正带到前台。

**Architecture:** 字形缓存改为保存预乘 BGRA 原始像素，布局计划与软件合成器直接消费像素；任务栏小组件增加独立的轻量置顶定时器；用 alpha=1 的根背景让分层窗口全区域可命中；网易云激活复用设置窗口的 AttachThreadInput 前台方案。

**Tech Stack:** C# / .NET 10 / WPF / Win32 P-Invoke / xUnit

**Spec:** `docs/superpowers/specs/2026-12-04-widget-memory-fixes-design.md`

## Global Constraints

- 不改变小组件外观、位置、尺寸和现有交互语义。
- 不改变全屏时隐藏小组件的策略；不新增设置项。
- 目标框架 `net10.0-windows10.0.19041.0`；不新增 NuGet 依赖。
- 代码注释沿用仓库现有英文风格。
- 每个任务结束时 `dotnet build FloatingLyrics.sln -c Release` 必须无错误。

## Review Focus

- 无封面（只显示 ♪ 占位符）时点击封面区域必须仍能拉起网易云；整块 84×26 都要命中小组件窗口。
- 网易云最小化到托盘且其他应用在前台时，点击封面必须把网易云切到前台，而不只是 ShowWindow。
- 任务栏被点击/抬升后，小组件不得出现肉眼可见的消失；下一帧内必须回到任务栏上方。
- 整句随机字号/逐字随机字号下，改用原始像素后字形尺寸与布局必须与改造前一致（DIP 尺寸 = PixelWidth / DpiScale）。
- 3D 透视（textureScale=2）与 125%/150% DPI 下字形清晰度与位置不得回退。
- 每句换行后不得再出现 GDI 对象净增 30+ 的泄漏；私有内存 10 分钟采样 ≤100MB。

---

### Task 1: 字形缓存改存原始像素

**Files:**
- Create: `src/FloatingLyrics.App/Overlay/GlyphBitmap.cs`
- Modify: `src/FloatingLyrics.App/Overlay/GlyphBitmapCache.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineLayoutPlan.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineLayoutBuilder.cs`
- Modify: `src/FloatingLyrics.App/Overlay/Rendering/LineCompositor.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/GlyphBitmapCacheTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineCompositorTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineRenderSurfaceTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs`

**Interfaces:**
- Consumes: 现有 `GlyphStyle`、`TextMeasurer`、`LineLayoutPlan`。
- Produces:
  - `public sealed class GlyphBitmap`，构造函数 `GlyphBitmap(byte[] pixels, int pixelWidth, int pixelHeight, double width, double height)`；
    属性 `byte[] Pixels`、`int PixelWidth`、`int PixelHeight`、`double Width`、`double Height`。
  - `GlyphBitmapCache.Get(string text, GlyphStyle style)` 返回 `GlyphBitmap`（不再是 `BitmapSource`）。
  - `GlyphPlacement(int UnitIndex, GlyphBitmap Bitmap, double Left, double Top, double RestingRotation)`。
  - `LineLayoutPlan.Translation` 类型为 `GlyphBitmap?`。

- [ ] **Step 1: 更新缓存测试并新增像素断言（先失败）**

在 `GlyphBitmapCacheTests.cs` 中：
把 `ByteBudget_EvictsOldestEntriesUntilTheEstimateFits` 的 `Assert.True(bitmap.PixelWidth > 0)`、`PixelHeight` 保留（`GlyphBitmap` 同名属性）；
新增以下测试：

```csharp
[StaFact]
public void Get_ReturnsRawPremultipliedPixels()
{
    var cache = new GlyphBitmapCache();
    var style = CreateStyle();

    var bitmap = cache.Get("A", style);

    Assert.Equal(bitmap.PixelWidth * bitmap.PixelHeight * 4, bitmap.Pixels.Length);
    Assert.True(bitmap.Width > 0);
    Assert.True(bitmap.Height > 0);
    Assert.Contains(bitmap.Pixels.Where((_, index) => index % 4 == 3), alpha => alpha > 0);
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests -c Release --filter GlyphBitmapCacheTests`
Expected: 编译失败，`GlyphBitmap` 不存在（`BitmapSource` 不匹配）。

- [ ] **Step 3: 新增 `GlyphBitmap` 并改造 `GlyphBitmapCache`**

`GlyphBitmap.cs`：使用 `Pixels` 的上一行注释说明“保存原始像素以避免 RTB 原生资源滞留”，校验 `pixels.Length >= pixelWidth * pixelHeight * 4` 且宽高为正。

`GlyphBitmapCache.cs`：
- `Get` 返回 `GlyphBitmap`；
- `Render` 渲染 RTB 后 `var pixels = new byte[pixelWidth * pixelHeight * 4]; target.CopyPixels(pixels, pixelWidth * 4, 0);`
  返回 `new GlyphBitmap(pixels, pixelWidth, pixelHeight, pixelWidth / dpi, pixelHeight / dpi)`；
- 删除 `target.Freeze()`（RTB 不再被保留）；
- `EntryBytes(GlyphBitmap bitmap) => bitmap.Pixels.Length;`，`Entry` 的 Bitmap 字段改为 `GlyphBitmap`。

- [ ] **Step 4: 同步布局与合成器**

- `LineLayoutPlan.cs`：`GlyphPlacement.Bitmap` 与 `LineLayoutPlan.Translation` 改为 `GlyphBitmap` / `GlyphBitmap?`，删除 `System.Windows.Media.Imaging` using。
- `LineLayoutBuilder.cs`：`BitmapSource[]` → `GlyphBitmap[]`，`BitmapSource?` → `GlyphBitmap?`；其余逻辑不动；删除不再使用的 using。
- `LineCompositor.cs`：
  - 删除 `private readonly Dictionary<BitmapSource, CachedBitmap> _bitmaps`、`GetBitmap`、`CachedBitmap`；
  - `RenderBitmap`/`Draw`/`Blit`/`Sample` 的参数改为 `GlyphBitmap source`，像素用 `source.Pixels`、`source.PixelWidth`、`source.PixelHeight`；
  - `Render` 中 `glyph.Bitmap` 直接传入；
  - `LayerOpacity` 等逻辑不动。
- `OverlayManager.Fading.cs` 的 `glyph.Bitmap.Width` 无需修改。

- [ ] **Step 5: 更新测试辅助类型**

- `LineCompositorTests.CreateBitmap` 返回 `GlyphBitmap`：`return new GlyphBitmap(pixels, width, height, width, height);`，删除 `BitmapSource.Create`/`Freeze`；`CreateGlyphPlan(GlyphBitmap bitmap, ...)`。
- `LineRenderSurfaceTests.CreateWhiteBitmap` 返回 `GlyphBitmap`（同上），`CreatePlan(GlyphBitmap bitmap)`。
- `LineAnimationTimelineTests.CreatePlan` 中的 `BitmapSource.Create(...)` 替换为 `var bitmap = new GlyphBitmap(new byte[4], 1, 1, 1, 1);`。
- `LineLayoutTests` 不改（继续使用真实 `GlyphBitmapCache` 与 `glyph.Bitmap.PixelHeight/Height/Width`）。

- [ ] **Step 6: 运行全部 App 测试**

Run: `dotnet test tests/FloatingLyrics.App.Tests -c Release`
Expected: PASS（含 LineLayout/Compositor/RenderSurface/Timeline 全部用例）。

- [ ] **Step 7: 提交**

```bash
git add src/FloatingLyrics.App/Overlay/GlyphBitmap.cs src/FloatingLyrics.App/Overlay/GlyphBitmapCache.cs src/FloatingLyrics.App/Overlay/Rendering/LineLayoutPlan.cs src/FloatingLyrics.App/Overlay/Rendering/LineLayoutBuilder.cs src/FloatingLyrics.App/Overlay/Rendering/LineCompositor.cs tests/FloatingLyrics.App.Tests/Overlay/GlyphBitmapCacheTests.cs tests/FloatingLyrics.App.Tests/Overlay/LineCompositorTests.cs tests/FloatingLyrics.App.Tests/Overlay/LineRenderSurfaceTests.cs tests/FloatingLyrics.App.Tests/Overlay/LineAnimationTimelineTests.cs
git commit -m "perf(overlay): store baked glyphs as raw pixels"
```

---

### Task 2: 小组件快速置顶复位

**Files:**
- Modify: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml.cs`
- Modify: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetController.cs`

**Interfaces:**
- Consumes: 现有 `TaskbarWidgetWindow.PlaceAt(PixelRect)`、`TaskbarWidgetController.RefreshPosition()`。
- Produces: `public void TaskbarWidgetWindow.BringToTop()`；控制器内部 16ms 置顶定时器。

- [ ] **Step 1: 给窗口增加仅置顶的方法**

在 `TaskbarWidgetWindow` 中新增常量 `SwpNoMove = 0x0002`、`SwpNoSize = 0x0001`，并添加：

```csharp
/// <summary>Re-asserts topmost without moving, resizing or activating.</summary>
public void BringToTop()
{
    var handle = new WindowInteropHelper(this).Handle;
    if (handle == IntPtr.Zero || !IsVisible)
    {
        return;
    }

    NativeMethods.SetWindowPos(
        handle,
        HwndTopmost,
        0,
        0,
        0,
        0,
        SwpNoMove | SwpNoSize | SwpNoActivate);
}
```

- [ ] **Step 2: 控制器增加轻量置顶定时器**

在 `TaskbarWidgetController` 中：
- 字段：`private readonly DispatcherTimer _topmostTimer;`
- 构造函数：

```csharp
_topmostTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
{
    Interval = TimeSpan.FromMilliseconds(16),
};
_topmostTimer.Tick += OnTopmostTick;
```

- `Start()` 中 `_topmostTimer.Start();`
- `Dispose()` 中 `_topmostTimer.Stop(); _topmostTimer.Tick -= OnTopmostTick;`
- 新增：

```csharp
private void OnTopmostTick(object? sender, EventArgs e)
{
    if (_disposed || !_enabled || _fullscreenHidden || _autoHidden)
    {
        return;
    }

    _window?.BringToTop();
}
```

- [ ] **Step 3: 构建验证**

Run: `dotnet build FloatingLyrics.sln -c Release`
Expected: 0 errors（不引入新警告）。

- [ ] **Step 4: 提交**

```bash
git add src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml.cs src/FloatingLyrics.App/Taskbar/TaskbarWidgetController.cs
git commit -m "fix(widget): re-assert topmost every frame"
```

---

### Task 3: 整块可点击与网易云前台激活

**Files:**
- Modify: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml`
- Modify: `src/FloatingLyrics.App/Infrastructure/NeteaseLauncher.cs`

**Interfaces:**
- Consumes: 现有 `TaskbarWidgetWindow.OnCoverClick`、`NeteaseLauncher.TryActivateRunning()`。
- Produces: 根背景 `#04000000`；`private static void BringToForeground(IntPtr handle)`。

- [ ] **Step 1: 让整个小组件都可命中**

`TaskbarWidgetWindow.xaml` 中把

```xml
<Border x:Name="RootBorder" Background="Transparent">
```

改为

```xml
<Border x:Name="RootBorder" Background="#04000000">
```

（alpha=4 肉眼不可见；分层窗口只在 alpha>0 的像素接收鼠标，因此整块 84×26 都可点击。
无播放状态 `Opacity=0.4` 时 4 × 0.4 = 1.6 仍 ≥1，不会量化为 0。）

验收补充：spec 同节记录了 `orpheus://` 协议回退、跨进程两轮窗口选择与 `OpenNeteaseAsync`
in-flight 守卫三项 NetEase 扩展，实现以此为准。

- [ ] **Step 2: 网易云激活复用 AttachThreadInput 前台方案**

`NeteaseLauncher.cs`：
- 在 `TryActivateRunning` 中，把 `IsIconic`/`ShowWindow`/`SetForegroundWindow` 一段替换为：

```csharp
BringToForeground(handle);
return true;
```

- 新增常量：`HwndTopmost = -1`、`HwndNoTopmost = -2`、`SwpNoMove = 0x0002`、`SwpNoSize = 0x0001`、`SwpShowWindow = 0x0040`。
- 新增方法（与 `SettingsWindow.BringToFront` 同思路）：

```csharp
private static void BringToForeground(IntPtr handle)
{
    var foreground = NativeMethods.GetForegroundWindow();
    var foregroundThread = foreground == IntPtr.Zero
        ? 0
        : NativeMethods.GetWindowThreadProcessId(foreground, out _);
    var currentThread = NativeMethods.GetCurrentThreadId();
    var attached = foregroundThread != 0
        && foregroundThread != currentThread
        && NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);

    try
    {
        NativeMethods.ShowWindow(handle, NativeMethods.IsIconic(handle) ? SwRestore : SwShow);
        NativeMethods.SetWindowPos(handle, new IntPtr(HwndTopmost), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
        NativeMethods.SetWindowPos(handle, new IntPtr(HwndNoTopmost), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
        NativeMethods.BringWindowToTop(handle);
        NativeMethods.SetForegroundWindow(handle);
    }
    finally
    {
        if (attached)
        {
            NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
        }
    }
}
```

- `NativeMethods` 追加：`GetForegroundWindow`、`GetCurrentThreadId`（kernel32）、`AttachThreadInput`、`BringWindowToTop`、`SetWindowPos`。

- [ ] **Step 3: 构建验证**

Run: `dotnet build FloatingLyrics.sln -c Release`
Expected: 0 errors。

- [ ] **Step 4: 提交**

```bash
git add src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml src/FloatingLyrics.App/Infrastructure/NeteaseLauncher.cs
git commit -m "fix(widget): make the pill clickable and foreground NetEase"
```

---

### Task 4: 全量验证与内存复测

**Files:**
- Test: 无新增文件；使用 `tools/measure-memory.ps1` 与外部探针。

**Interfaces:**
- Consumes: 前三个任务的产物。
- Produces: 验收证据（构建、测试、内存、点击、置顶）。

- [ ] **Step 1: Release 构建与全量测试**

Run: `dotnet build FloatingLyrics.sln -c Release`
Then: `dotnet test FloatingLyrics.sln -c Release`
Expected: 0 errors；全部测试通过。

- [ ] **Step 2: 用新构建替换运行实例**

停止当前 `artifacts/publish` 实例，启动新构建（经 WMI 独立启动，避免工具会话误杀），保持用户配置不变。
Expected: 托盘/小组件正常出现，播放歌词正常。

- [ ] **Step 3: 点击命中探针**

在小组件可见时，用 `WindowFromPoint` 采样封面中心、播放按钮中心、封面与按钮之间的空隙：
Expected: 三点都返回小组件窗口（HwndWrapper...FloatingLyrics），不再返回 `Shell_TrayWnd`。

- [ ] **Step 4: 置顶复位探针**

把 `Shell_TrayWnd` 抬到最上层后每 50ms 采样封面像素命中：
Expected: 最迟 50ms 内命中恢复为小组件窗口（改造前约 185ms），肉眼无闪烁。

- [ ] **Step 5: 网易云前台验证**

Chrome 在前台时点击封面（分别在有封面与无封面歌曲下各一次）：
Expected: 网易云窗口切到前台；日志出现 `NetEase client window restored.` 且窗口可见。

- [ ] **Step 6: 10 分钟内存采样**

Run: `pwsh -File tools/measure-memory.ps1 -Minutes 10`
Expected: `WorkingSetPrivate` 峰值 ≤100MB；换句时 GDI 对象不再净增 30+（可从 `GetGuiResources` 采样确认）。
若超标，记录原因并回到 Task 1 调整（例如把缓存预算从 8MB 降到 6MB 或减少 Gen2 滞留）。
