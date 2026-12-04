# 移除“打开网易云”功能 设计（短版）

日期：2026-12-04
状态：待确认

## 意图

产品不再需要“点击小组件封面打开网易云”，也不需要托盘菜单里的“打开网易云”入口。用户选择方案 A：整条链路删除，点击封面不再有任何动作。

## 目标

1. 点击小组件封面无任何动作（不切前台、不启动客户端、不弹提示）。
2. 托盘与小组件右键菜单不再出现“打开网易云”。
3. 删除该功能涉及的全部代码与测试，包括 `NeteaseLauncher`（完整性检测、协议回退、启动兜底）与 `Core/NeteaseInstall`。
4. 封面不再显示手型光标与悬停高亮（没有动作就不保留可点击暗示）。

## 非目标

- 不改变小组件显示、播放控制（上一曲/播放暂停/下一曲）、进度、右键菜单的其他项。
- 不改变 SMTC 播放识别、歌词搜索/匹配、日志回退（`LogFileWriter` / LocalLow）等既有能力。
- 不删除历史设计/计划文档；它们作为当时的记录保留。
- README 未描述该功能，无需修改。

## 约束

- `dotnet build FloatingLyrics.sln -c Release` 0 错误；现有测试全绿。
- 不新增依赖；不改设置项与配置文件结构。

## 方案（已选 A：整条链路删除）

### 删除文件

- `src/FloatingLyrics.App/Infrastructure/NeteaseLauncher.cs`
- `tests/FloatingLyrics.App.Tests/Infrastructure/NeteaseLauncherTests.cs`
- `src/FloatingLyrics.Core/Windows/NeteaseInstall.cs`
- `tests/FloatingLyrics.Core.Tests/Windows/NeteaseInstallTests.cs`

### 修改文件

- `src/FloatingLyrics.App/App.xaml.cs`
  - 删除 `OpenNetease` / `OpenNeteaseAsync`、字段 `_neteaseOpenInFlight` / `_neteaseWarningShown`；
  - `AppMenu` 构造去掉 `OpenNetease` 参数；
  - `TaskbarWidgetController` 构造去掉 `OpenNetease` 参数。
- `src/FloatingLyrics.App/Infrastructure/AppMenu.cs`
  - 删除字段与构造参数 `_openNetease`、菜单项 `"打开网易云"`、方法 `OpenNetease()`；
  - 保留其分隔符布局的其余部分（菜单仍为：显隐歌词、暂停/恢复、分隔、偏移两项、分隔、打开设置、检查更新、分隔、退出）。
- `src/FloatingLyrics.App/Taskbar/TaskbarWidgetController.cs`
  - 删除字段与构造参数 `_openNetease`、`CoverActivated` 订阅、`OpenNetease()` 方法；
  - `_sample` 仍用于状态刷新，保留。
- `src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml.cs`
  - 删除 `CoverActivated` 事件、`OnCoverClick` 方法、`CoverHost.MouseLeftButtonUp += OnCoverClick` 订阅。
- `src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml`
  - 删除 `CoverHost` 的 `Cursor="Hand"`；
  - `CoverChrome` 样式删除 `IsMouseOver` 触发器（保留透明背景与圆角）。

## 验证

1. Release 构建 0 错误，全部测试通过（App 测试数减少 5 个、Core 减少 5 个左右）。
2. 启动应用：点击封面区域无任何反应；鼠标移入封面不出现手型与高亮。
3. 托盘右键与小组件右键菜单均无“打开网易云”，其余菜单项行为不变。
4. 小组件播放控制、进度显示、封面显示正常。

## 留给实现者

- 删除后全局搜索 `OpenNetease|CoverActivated|NeteaseLauncher|NeteaseInstall` 必须为零命中（历史 md 文档除外）。
- 若删除菜单项导致相邻分隔符重复或悬空，按最终菜单文本顺序微调分隔符即可。
