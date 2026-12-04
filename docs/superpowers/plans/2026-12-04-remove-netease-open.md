# 移除“打开网易云”功能 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 删除“点击封面打开网易云”与托盘菜单“打开网易云”整条链路，点击封面不再有任何动作。

**Architecture:** 纯删除：移除小组件封面事件、控制器/菜单里的注入与回调、`App` 的打开网易云协程，删除 `NeteaseLauncher` 与 `Core/NeteaseInstall` 及其测试；保留播放控制、SMTC、歌词与日志回退。

**Tech Stack:** C# / .NET 10 / WPF / xUnit

**Spec:** `docs/superpowers/specs/2026-12-04-remove-netease-open-design.md`

## Global Constraints

- `dotnet build FloatingLyrics.sln -c Release` 0 错误；现有测试全绿。
- 不新增依赖；不改设置项与配置文件结构。
- 保留：小组件播放控制、进度、封面显示、SMTC、歌词链路、`LogFileWriter`/LocalLow 回退。
- 历史设计/计划文档不删除；`README.md` 无需修改。
- 删除后 `src/` 与 `tests/` 中不得残留 `OpenNetease|CoverActivated|NeteaseLauncher|NeteaseInstall`。

## Review Focus

- 点击封面（有封面图与只有 ♪ 占位符两种）都无任何动作：不切前台、不启动客户端、不写 “NetEase client open requested” 日志。
- 封面悬停不再出现手型光标与高亮，但封面图/占位符与圆角裁剪仍正常。
- 托盘与小组件右键菜单都没有“打开网易云”，且其余菜单项之间不出现连续分隔符。
- 小组件上一曲/播放暂停/下一曲、进度仍工作（事件订阅删干净后无空引用或失效回调）。
- 全仓（`src/`、`tests/`）无被删符号残留，构建与测试全绿。

---

### Task 1: 删除功能代码并修正接线

**Files:**
- Delete: `src/FloatingLyrics.App/Infrastructure/NeteaseLauncher.cs`
- Delete: `tests/FloatingLyrics.App.Tests/Infrastructure/NeteaseLauncherTests.cs`
- Delete: `src/FloatingLyrics.Core/Windows/NeteaseInstall.cs`
- Delete: `tests/FloatingLyrics.Core.Tests/Windows/NeteaseInstallTests.cs`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`
- Modify: `src/FloatingLyrics.App/Infrastructure/AppMenu.cs`
- Modify: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetController.cs`
- Modify: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml.cs`
- Modify: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml`

**Interfaces:**
- Consumes: 现有 `AppMenu`、`TaskbarWidgetController`、`TaskbarWidgetWindow`。
- Produces:
  - `public AppMenu(ConfigService config, LyricEngine engine, OverlayManager overlay, Action openSettings, Action exit, Action checkForUpdates)`
  - `public TaskbarWidgetController(IPlaybackWatcher watcher, IPlaybackController playback, AppMenu menu)`
  - `TaskbarWidgetWindow` 不再有 `CoverActivated` 事件。

- [ ] **Step 1: 删除四个文件**

删除 `NeteaseLauncher.cs`、`NeteaseLauncherTests.cs`、`NeteaseInstall.cs`、`NeteaseInstallTests.cs`。

- [ ] **Step 2: `App.xaml.cs` 去掉注入与协程**

- `new AppMenu(...)` 参数表中删除 `OpenNetease,` 一行；
- `new TaskbarWidgetController(widgetWatcher, widgetWatcher, _appMenu, OpenNetease);` 改为
  `new TaskbarWidgetController(widgetWatcher, widgetWatcher, _appMenu);`
- 删除字段 `_neteaseWarningShown`、`_neteaseOpenInFlight`；
- 删除 `private void OpenNetease(string? sourceId)` 与 `private async Task OpenNeteaseAsync(string? sourceId)` 整个方法；
- 若 `using System.Diagnostics;` 等 using 因此不再使用，一并删除（以编译器/IDE 提示为准，不影响构建则保留）。

- [ ] **Step 3: `AppMenu.cs` 删除菜单项与回调**

- 删除字段 `_openNetease`、构造参数 `Action<string?> openNetease` 及其空值校验与赋值；
- `Build()` 中删除 `new AppMenuItem("打开网易云", OpenNetease),`；
- 删除方法 `private void OpenNetease()`；
- 最终菜单顺序：显示/隐藏歌词、暂停/恢复歌词、分隔、偏移 −0.5s、偏移 +0.5s、分隔、打开设置、检查更新、分隔、退出。

- [ ] **Step 4: `TaskbarWidgetController.cs` 删除封面回调**

- 删除字段 `_openNetease`、构造参数 `Action<string?> openNetease` 及赋值；
- `EnsureWindow` 中删除 `_window.CoverActivated += (_, _) => OpenNetease();`；
- 删除 `private void OpenNetease()` 方法；
- 确认 `_sample` 仍被状态刷新使用；若已无其它引用则一并删除（用全局搜索确认）。

- [ ] **Step 5: `TaskbarWidgetWindow.xaml.cs` 删除事件**

- 删除 `public event EventHandler? CoverActivated;`；
- 构造函数中删除 `CoverHost.MouseLeftButtonUp += OnCoverClick;`；
- 删除 `private void OnCoverClick(object sender, MouseButtonEventArgs e)` 方法（`using System.Windows.Input` 若因此不再使用则删除）。

- [ ] **Step 6: `TaskbarWidgetWindow.xaml` 去掉可点击暗示**

- `CoverHost` 删除 `Cursor="Hand"`；
- `CoverChrome` 样式删除 `Style.Triggers` 中的 `IsMouseOver` 触发器，保留 `Background=Transparent`、`CornerRadius=5`。

- [ ] **Step 7: 构建**

Run: `dotnet build FloatingLyrics.sln -c Release`
Expected: 0 errors（允许既有的 `WFO0003` DPI 警告）。

- [ ] **Step 8: 确认无残留引用**

用 Grep 工具在 `src/` 与 `tests/` 搜索 `OpenNetease|CoverActivated|NeteaseLauncher|NeteaseInstall`。
Expected: 0 命中（`docs/` 下的历史文档不计）。

- [ ] **Step 9: 运行全部测试**

Run（本机需低权限运行器，见上一轮环境说明）:
`dotnet test FloatingLyrics.sln -c Release --no-build`
Expected: 全部通过；App 由 191 降为 184（删除 7 个用例），Core 由 183 降为 180（删除 3 个用例），无失败。

- [ ] **Step 10: 提交**

```bash
git add -u src tests
git commit -m "refactor(widget): remove the open-NetEase action"
```

---

### Task 2: 界面实测与文档提交

**Files:**
- Docs: `docs/superpowers/specs/2026-12-04-remove-netease-open-design.md`、`docs/superpowers/plans/2026-12-04-remove-netease-open.md`

**Interfaces:**
- Consumes: Task 1 的产物；运行 `src/FloatingLyrics.App/bin/Release/net10.0-windows10.0.19041.0/FloatingLyrics.exe`。

- [ ] **Step 1: 启动应用并点击封面**

启动新构建，分别在“有封面图”和“无封面（♪ 占位符）”两种状态下点击封面中心。
Expected: 无任何反应；日志不出现 “NetEase client open requested”；网易云窗口状态不变。

- [ ] **Step 2: 悬停检查**

鼠标移入封面。
Expected: 光标仍为箭头（无手型），封面无高亮背景；封面图/占位符与圆角正常。

- [ ] **Step 3: 菜单检查**

分别右键托盘图标与小组件。
Expected: 两个菜单都只有：显示/隐藏歌词、暂停/恢复歌词、分隔、偏移 −0.5s、偏移 +0.5s、分隔、打开设置、检查更新、分隔、退出；无“打开网易云”，无连续分隔符。

- [ ] **Step 4: 播放控制回归**

点上一曲/播放暂停/下一曲。
Expected: 对网易云播放会话生效（与改动前一致）。

- [ ] **Step 5: 提交文档**

```bash
git add docs/superpowers/specs/2026-12-04-remove-netease-open-design.md docs/superpowers/plans/2026-12-04-remove-netease-open.md
git commit -m "docs: record the open-NetEase removal design and plan"
```
