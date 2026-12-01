# FloatingLyrics

把网易云音乐正在播放的歌词，变成桌面上漂浮、发光、逐字跳出的动态歌词层。

FloatingLyrics 通过 Windows 系统媒体控制（SMTC）读取官方网易云音乐客户端的播放状态，不需要注入客户端、不需要管理员权限，也不会接管播放控制。每一句歌词独立随机落在屏幕内，逐字弹出，并带有 3D 透视、漂浮和抖动；任务栏通知区域左侧还会显示一个透明的当前播放小组件。

> 非官方项目，与网易云音乐没有关联。歌词来自公开接口，仅供个人学习与桌面美化使用。

## 功能

- **跟随网易云播放**：通过 SMTC 自动识别当前歌曲，无需手动搜索。
- **逐字弹出**：中文按字、英文按词切分；有逐字歌词时按逐字时间，没有时按句时长均匀铺开。
- **随机落点**：每句整句随机出现在当前显示器工作区，自动避让已显示歌词，永不越界。
- **3D 透视**：每句随机产生轻微的三维倾斜与近大远小，可在设置中调整偏航/俯仰/滚转上限与透视强度。
- **漂浮与抖动**：整句漂浮晃动或单字独立漂浮晃动，可在设置中切换。
- **可组合入场动画**：弹性缩放、旋转翻转、随机方向飞入、随机彩色与光晕。
- **可选退场动画**：淡出、逐字散开、整行上浮、缩小、逐字反向、化作尘埃飘散。
- **任务栏小组件**：封面、上一曲、播放/暂停、下一曲和只读进度；不抢焦点、不进 Alt+Tab、不覆盖通知区域。
- **Fluent 设置界面**：WinUI3 风格侧边栏与卡片分组、开关/滑杆/色板/热键录制；修改即时保存，支持实时预览，关闭设置后内存回落。
- **多显示器与 DPI**：按显示器工作区和 DPI 放置歌词。
- **全屏置顶**：无边框/窗口化全屏的视频、游戏或桌面之上歌词保持可见，全屏期间每秒重新压回置顶层，不抢焦点。
- **检查更新**：每天最多检查一次 GitHub Releases；发现新版时通过系统通知提示，点击通知打开 Release 页面。
- **绿色便携**：单个自包含 exe，无需安装 .NET 运行时。
- **无账号、无遥测**：不登录、不上传数据；歌词接口匿名访问失败时自动回退到普通歌词。

## 系统要求

- Windows 10 19041+ 或 Windows 11，x64。
- 官方网易云音乐客户端（用于播放和提供 SMTC 会话）。
- 从源码构建需要 .NET 10 SDK。

## 快速开始

1. 启动网易云音乐客户端并播放歌曲。
2. 运行 `FloatingLyrics.exe`，托盘会出现程序图标。
3. 歌词会自动出现在桌面上；在设置里调整字体、颜色、动效、3D 透视和布局。

全局热键默认不启用，避免占用用户已有的按键组合。可在“系统”页为以下动作分别录制快捷键：

| 动作 | 说明 |
| --- | --- |
| 显示 / 隐藏歌词 | 临时隐藏或恢复歌词 |
| 暂停 / 恢复歌词 | 暂停或恢复歌词推进 |
| 打开设置 | 打开设置窗口 |

未设置热键时，可用托盘菜单显示或隐藏歌词。热键冲突时程序会在托盘气泡中提示，可将输入框留空以禁用该快捷键。

## 从源码构建

```powershell
dotnet build FloatingLyrics.sln -c Release
dotnet test FloatingLyrics.sln -c Debug
```

生成单文件、自包含的 Windows x64 版本：

```powershell
dotnet publish src/FloatingLyrics.App/FloatingLyrics.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:EnableCompressionInSingleFile=false `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o artifacts/publish
```

产物位于 `artifacts/publish/FloatingLyrics.exe`。

单文件压缩关闭后，exe 体积约为 190MB（开启压缩时约 78MB）。这是有意的取舍：同一渲染负载的探针实测，开启压缩会多占约 55MB 私有内存；关闭压缩后运行时直接从可执行文件映射，内存更稳定。产物仍然是单个自包含 exe。

1.4 重写了歌词渲染层：不再使用 WPF 的逐行视觉树与 3D 视口，改为直接向 Win32 分层窗口的 DIB 合成。播放 3D 透视歌词时，任务管理器「内存」约为 80MB（1.3.x 约 300MB），CPU 占用也低于 1.3.x。`tools/measure-memory.ps1` 可复现该测量。

可以把发布目录里的 exe 复制到任意位置运行；配置和日志仍写入 `%APPDATA%\FloatingLyrics\`。

## 配置

配置保存在：

```text
%APPDATA%\FloatingLyrics\config.json
```

设置窗口会即时写回该文件；也可以手动编辑后让程序热重载。日志位于 `%APPDATA%\FloatingLyrics\logs\`。

## 项目结构

```text
FloatingLyrics.sln
src/
  FloatingLyrics.Core/       纯逻辑：歌词解析、切分、时轴、调度、落点、透视数学、配置
  FloatingLyrics.App/        WPF：SMTC、透明歌词窗、渲染动画、设置、托盘、任务栏小组件
tests/
  FloatingLyrics.Core.Tests/ xUnit 单元测试（核心逻辑）
  FloatingLyrics.App.Tests/  xUnit 单元测试（渲染、动画、设置重置）
tools/
  FloatingLyrics.Probe/      开发期诊断：SMTC / 搜索 / 歌词接口
  FloatingLyrics.RenderProbe/ 开发期原型：渲染内存与帧耗时测量
  measure-memory.ps1         播放时内存采样脚本
```

## 隐私

- 不要求登录，不保存账号 Cookie，不读取网易云客户端进程内存。
- 仅访问网易云公开接口用于搜索歌曲和获取歌词。
- 检查更新时只访问 GitHub Releases API，不上传任何本机信息。
- 不上传遥测、不收集使用数据。
- 所有配置与日志只保存在本机 `%APPDATA%\FloatingLyrics\`。

## 已知限制

- 全屏置顶仅支持无边框/窗口化全屏；独占全屏（DirectX exclusive fullscreen）无法被普通窗口覆盖。
- 全屏检测以“前台窗口铺满其所在显示器”为准；全屏时切到另一块显示器或打开设置会暂停每秒压顶，但歌词仍停留在置顶层，不会消失。
- 任务栏小组件只跟随网易云音乐会话；即使歌词开启了“跟随任意播放器”，小组件也不会显示浏览器等其他来源。
- 部分歌曲的逐字歌词需要登录才能获取；本项目匿名访问时若没有逐字歌词，会按句时长均匀分配每个字的出现时间。
- 任务栏小组件只支持主显示器水平任务栏，不支持副屏任务栏或垂直任务栏。
- 歌词是桌面装饰层，不接管播放、暂停、切歌或进度拖动。
- 仅支持 Windows。

## 许可证

MIT License，详见 [LICENSE](LICENSE)。
