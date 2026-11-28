# 任务栏小组件、2.5D 歌词与亚克力界面 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 把 FloatingLyrics 升级为 DangoMusic 观感的桌面歌词：2.5D 漂浮发光歌词、任务栏托盘左侧迷你播放组件、全亚克力现代化设置界面，并彻底移除登录。

**Architecture:** 保留 v1 的“每句一个透明置顶窗 + 烘焙字形”架构，在句内加入 2.5D 投影、字级纵深、漂浮与抖动；新增独立的无焦点置顶任务栏小窗，锚定 `TrayNotifyWnd` 左侧；SMTC 会话同时提供采样、封面与传输控制；托盘与任务栏小组件共用一套亚克力菜单；设置窗口重写为深色亚克力侧边栏；删除网易云登录/凭据/二维码链路，保留匿名搜索与歌词。

**Tech Stack:** C# / .NET 10 LTS、WPF、Win32 P/Invoke（DWM、SetWindowPos、Shell_TrayWnd）、Windows SMTC（CsWinRT）、xUnit。

**Spec:** `docs/superpowers/specs/2026-11-28-taskbar-widget-acrylic-3d-lyrics-design.md`

## Global Constraints

- 技术栈不变：.NET 10 WPF + `UseWindowsForms`（仅托盘 `NotifyIcon`）；不引入任何新的第三方包或 UI 框架；本计划会移除 `QRCoder`。
- App 目标框架必须保持 `net10.0-windows10.0.19041.0`；Core 保持 `net10.0` 且不引用 WPF/WinForms。
- UI 文案中文；代码标识符、注释、提交信息英文；提交遵循 Conventional Commits。
- 所有持久化仍在 `%APPDATA%\FloatingLyrics\`；不再读写 `auth.dat`，也不主动删除用户已有的该文件。
- 不得注入、`SetParent` 进 explorer、读客户端内存、要求管理员权限或上传遥测。
- 任务栏小组件固定宽度、锚定通知区域左侧，**永远不覆盖通知区域**；允许覆盖任务栏应用按钮；进度条只读，不做 seek。
- 小组件跟随任务栏可见性（自动隐藏/全屏时一起消失），不钉住任务栏；只支持水平任务栏（底/顶），垂直任务栏隐藏并记录日志；不支持副屏任务栏。
- 2.5D 只动变换与透明度；不引入运行时 `DropShadowEffect` 或逐帧位图重烘焙；Windows“动画效果”关闭时关闭投影/漂浮/抖动。
- 每个任务结束必须构建通过、测试通过并提交；不 push、不合并，除非用户明确同意。
- 本机 `dotnet` 不在 PATH：一律用 `& "C:\Users\11355\.dotnet\dotnet.exe"`；测试命令在仓库根目录执行。
- 发布产物为单个自包含 exe；`artifacts/` 不提交。

## Review Focus

1. **任务栏几何与可见性**：DPI 缩放、任务栏自动隐藏、explorer 重启、顶部任务栏、分辨率变化时，小组件不得错位、残影或盖住通知区域。Owner: Task 3、Task 9。
2. **SMTC 会话与控制**：开启“跟随任意播放器”、没有网易云会话、客户端不支持某个控制时，小组件不得控制错误会话或显示错误封面。Owner: Task 5、Task 9。
3. **2.5D 越界与裁切**：倾斜、字级纵深、漂浮、抖动叠加后，整句必须仍完整可见且不糊；放置必须使用放大后的窗口尺寸。Owner: Task 4、Task 7。
4. **亚克力窗口行为**：亚克力失败时不得黑屏/白底不可读；小组件不得抢焦点、进 Alt+Tab、挡托盘；菜单点外部必须关闭。Owner: Task 8、Task 9、Task 10。
5. **移除登录的回归**：匿名搜索与歌词仍可用；不再残留 `auth.dat`/DPAPI/二维码/`IsLoggedIn` 引用；托盘不再有“重新登录”。Owner: Task 1。

---

### Task 1: 移除网易云登录与凭据链路

**Files:**
- Delete: `src/FloatingLyrics.App/Settings/AccountTab.xaml`
- Delete: `src/FloatingLyrics.App/Settings/AccountTab.xaml.cs`
- Delete: `src/FloatingLyrics.App/Infrastructure/DpapiCredentialStore.cs`
- Delete: `src/FloatingLyrics.Core/Netease/ICredentialStore.cs`
- Delete: `src/FloatingLyrics.Core/Netease/QrModels.cs`
- Delete: `tests/FloatingLyrics.Core.Tests/Netease/NeteaseLoginTests.cs`
- Create: `src/FloatingLyrics.App/Settings/PlaybackTab.xaml`
- Create: `src/FloatingLyrics.App/Settings/PlaybackTab.xaml.cs`
- Modify: `src/FloatingLyrics.Core/Netease/NeteaseClient.cs`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`
- Modify: `src/FloatingLyrics.App/AppPaths.cs`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/SystemTab.xaml`
- Modify: `src/FloatingLyrics.App/Infrastructure/TrayIcon.cs`
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`
- Modify: `tools/FloatingLyrics.Probe/Program.cs`
- Modify: `tests/FloatingLyrics.Core.Tests/Netease/NeteaseSearchLyricTests.cs`
- Modify: `tests/FloatingLyrics.Core.Tests/Netease/TestHelpers.cs`

**Interfaces:**
- Produces: `NeteaseClient(HttpMessageHandler? handler = null, TimeSpan? retryDelay = null, LyricCacheStore? lyricCache = null)`
- Keeps: `Task<IReadOnlyList<SongCandidate>> SearchAsync(string query, CancellationToken cancellationToken)`, `Task<LyricPayload?> GetLyricsAsync(long songId, CancellationToken cancellationToken)`
- Removes: `ICredentialStore`, `DpapiCredentialStore`, `QrLoginSession`, `QrLoginStatus`, `QrLoginState`, `NeteaseClient.IsLoggedIn`, `CreateQrLoginAsync`, `PollQrLoginAsync`, `LogoutAsync`, `AppPaths.AuthFile`
- Produces: `PlaybackTab(ConfigService config, LyricEngine engine, Action onSaved)`，含当前歌曲、匹配状态、来源、重新匹配、同步偏移、跟随任意播放器；无登录控件。
- Produces: `SettingsWindow(ConfigService config, OverlayManager overlay, MonitorService monitors, LyricEngine engine, HotkeyManager hotkeys, FullscreenService fullscreen)`（去掉 `NeteaseClient` 参数）。

- [ ] **Step 1: 先改测试，确认失败**

在 `NeteaseSearchLyricTests.cs` 中把所有 `new NeteaseClient(new MemoryCredentialStore(), handler, TimeSpan.Zero)` 改为 `new NeteaseClient(handler, TimeSpan.Zero)`，带 `lyricCache` 的调用保持命名参数。删除 `NeteaseLoginTests.cs`，从 `TestHelpers.cs` 删除 `MemoryCredentialStore` 与 `ThrowingCredentialStore`。

Run:
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj -c Debug
```
Expected: 编译失败，`ICredentialStore` / 构造函数不匹配。

- [ ] **Step 2: 实现客户端与调用方移除**

`NeteaseClient`：删除 `_store`、`_cookies`、`SeedCookies`、`IsLoggedIn`、二维码相关常量与方法、`LogoutAsync`、`MergeResponseCookies`、`MergeContainerCookies`；保留 `HttpClient`/`CookieContainer` 以维持匿名请求会话。构造签名按 Interfaces 修改。

`App.xaml.cs`：删除 `DpapiCredentialStore` 创建，改为 `_netease = new NeteaseClient(lyricCache: lyricCache);`；`SettingsWindow` 调用去掉 `_netease`。`AppPaths` 删除 `AuthFile`。`TrayIcon` 删除“重新登录”菜单项。`SystemTab.xaml` 的“恢复默认”说明去掉“登录状态”。

`Probe`：删除 `login` 命令、`RunLoginAsync`、帮助文本中的 login；`search`/`lyric` 改为 `new NeteaseClient()` / `new NeteaseClient(lyricCache: ...)`。

`FloatingLyrics.App.csproj`：删除 `QRCoder` PackageReference。

新建 `PlaybackTab`：把 `AccountTab` 中“当前歌曲 / 播放同步”两块 UI 与逻辑搬过来（去掉所有登录、二维码、注销代码与控件），构造函数按 Interfaces。`SettingsWindow` 用它替换 `AccountTab`，把页签标题从“账号与播放”改为“播放”，并删除不再使用的 `NeteaseClient` 字段/构造参数。

- [ ] **Step 3: 跑测试与构建**

Run:
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj -c Debug
& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Debug
```
Expected: 测试全 PASS（数量比之前少登录用例）；构建 0 错误，仅既有 WFO0003 警告。

- [ ] **Step 4: 匿名接口冒烟**

Run（需联网；无网易云播放也可）：
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" run --project tools/FloatingLyrics.Probe -- search --title 晴天 --artist 周杰伦 --duration 269
& "C:\Users\11355\.dotnet\dotnet.exe" run --project tools/FloatingLyrics.Probe -- lyric --id 186016
```
Expected: 搜索有结果并给出匹配；歌词命令输出 LRC/翻译/YRC 字符数。失败时记录为验收 BLOCKED，不得加回登录。

- [ ] **Step 5: 提交**

```powershell
git add src tests tools
git commit -m "refactor: remove netease login and credential storage"
```

---

### Task 2: 配置模型新增 2.5D 与任务栏字段

**Files:**
- Modify: `src/FloatingLyrics.Core/Config/AppConfig.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs`

**Interfaces:**
- Produces: `AnimationConfig.DepthStrength`（默认 0.6）、`FloatAmplitude`（默认 4）、`FloatSpeed`（默认 1）、`ShakeAmplitude`（默认 1.2）
- Produces: `SystemConfig.ShowTaskbarWidget`（默认 `true`）
- All four animation fields clamp in `Normalize()`: depth `[0,1]`、float amplitude `[0,12]`、float speed `[0.2,2.5]`、shake `[0,4]`；`Clone()` 复制全部新字段。

- [ ] **Step 1: 写失败测试**

在 `AppConfigTests.cs` 增加：
```csharp
[Fact]
public void Defaults_IncludeDepthAndTaskbarFields()
{
    var config = AppConfig.CreateDefault();
    Assert.Equal(0.6, config.Animation.DepthStrength);
    Assert.Equal(4, config.Animation.FloatAmplitude);
    Assert.Equal(1, config.Animation.FloatSpeed);
    Assert.Equal(1.2, config.Animation.ShakeAmplitude);
    Assert.True(config.System.ShowTaskbarWidget);
}

[Fact]
public void Normalize_ClampsDepthAndMotionFields()
{
    var config = new AppConfig();
    config.Animation.DepthStrength = 2;
    config.Animation.FloatAmplitude = 20;
    config.Animation.FloatSpeed = 0;
    config.Animation.ShakeAmplitude = 9;

    config.Normalize();

    Assert.Equal(1, config.Animation.DepthStrength);
    Assert.Equal(12, config.Animation.FloatAmplitude);
    Assert.Equal(0.2, config.Animation.FloatSpeed);
    Assert.Equal(4, config.Animation.ShakeAmplitude);
}

[Fact]
public void Clone_CopiesTaskbarAndMotionFields()
{
    var config = new AppConfig();
    config.Animation.DepthStrength = 0.3;
    config.System.ShowTaskbarWidget = false;

    var clone = config.Clone();

    Assert.Equal(0.3, clone.Animation.DepthStrength);
    Assert.False(clone.System.ShowTaskbarWidget);
}
```
另加一条旧 JSON 缺字段时使用默认值的测试（用现有 `ConfigStore.Load` 测试模式或 `JsonSerializer` 反序列化后 `Normalize()`）。

- [ ] **Step 2: 运行确认失败**

Run:
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj -c Debug --filter "FullyQualifiedName~AppConfigTests"
```
Expected: 编译失败，属性不存在。

- [ ] **Step 3: 实现字段、Clone 与 Normalize**

在 `AnimationConfig` 加四个属性与默认值；在 `SystemConfig` 加 `ShowTaskbarWidget`；在 `AppConfig.Clone()` 复制；在 `Normalize()` 中夹紧。不要改 `Lyrics.SplitMode`。

- [ ] **Step 4: 运行测试通过**

Run 同 Step 2。Expected: PASS。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.Core/Config/AppConfig.cs tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs
git commit -m "feat(config): add 2.5d motion and taskbar widget settings"
```

---

### Task 3: 任务栏几何（纯逻辑）

**Files:**
- Create: `src/FloatingLyrics.Core/Windows/TaskbarLayout.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Windows/TaskbarLayoutTests.cs`

**Interfaces:**
- Consumes: `PixelRect`（`Core/Placement/PixelRect.cs`，含 `X/Y/Width/Height/Right/Bottom`）
- Produces:
```csharp
public static class TaskbarLayout
{
    public const double DefaultGapDip = 6;
    public static bool IsHorizontal(PixelRect taskbar);
    public static PixelRect? PlaceWidget(
        PixelRect taskbar, PixelRect trayNotify,
        double widgetWidthDip, double widgetHeightDip,
        double dpiScale, double gapDip = DefaultGapDip);
    public static double VisibleRatio(PixelRect taskbar, PixelRect screen);
}
```
- `PlaceWidget`：垂直任务栏、尺寸≤0、DPI≤0 返回 `null`；水平时右边缘 = `trayNotify.X - gap*scale`，垂直居中于任务栏；宽高 = DIP × scale 四舍五入。
- `VisibleRatio`：任务栏与屏幕矩形交集面积 / 任务栏面积；任务栏面积 0 返回 0。

- [ ] **Step 1: 写失败测试**

```csharp
[Fact]
public void PlaceWidget_BottomTaskbar_SitsLeftOfTray()
{
    var taskbar = new PixelRect(0, 1104, 2048, 48);
    var tray = new PixelRect(1603, 1104, 445, 48);

    var rect = TaskbarLayout.PlaceWidget(taskbar, tray, 152, 36, 1.0);

    Assert.Equal(new PixelRect(1445, 1110, 152, 36), rect);
}

[Fact]
public void PlaceWidget_ScalesWithDpi_AndCentersVertically()
{
    var rect = TaskbarLayout.PlaceWidget(
        new PixelRect(0, 0, 1920, 72), new PixelRect(1600, 0, 320, 72), 152, 36, 1.5);
    Assert.NotNull(rect);
    Assert.Equal(1600 - 9 - 228, rect!.Value.X);
    Assert.Equal((72 - 54) / 2.0, rect.Value.Y);
    Assert.Equal(228, rect.Value.Width);
    Assert.Equal(54, rect.Value.Height);
}

[Fact]
public void PlaceWidget_VerticalTaskbar_ReturnsNull()
{
    Assert.Null(TaskbarLayout.PlaceWidget(
        new PixelRect(0, 0, 48, 1080), new PixelRect(0, 900, 48, 180), 152, 36, 1.0));
}

[Fact]
public void VisibleRatio_UsesIntersectionArea()
{
    var taskbar = new PixelRect(0, 1104, 2048, 48);
    Assert.Equal(1.0, TaskbarLayout.VisibleRatio(taskbar, new PixelRect(0, 0, 2048, 1152)), 3);
    Assert.Equal(0.25, TaskbarLayout.VisibleRatio(taskbar, new PixelRect(0, 0, 2048, 1116)), 3);
    Assert.Equal(0, TaskbarLayout.VisibleRatio(new PixelRect(0, 0, 0, 0), new PixelRect(0, 0, 2048, 1152)));
}
```

- [ ] **Step 2: 运行确认失败**

Run:
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj -c Debug --filter "FullyQualifiedName~TaskbarLayoutTests"
```
Expected: 类型不存在。

- [ ] **Step 3: 实现 `TaskbarLayout`**

按 Interfaces 实现；不引入 WPF 或 P/Invoke。

- [ ] **Step 4: 运行测试通过**

Run 同 Step 2。Expected: PASS。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.Core/Windows/TaskbarLayout.cs tests/FloatingLyrics.Core.Tests/Windows/TaskbarLayoutTests.cs
git commit -m "feat(core): add taskbar widget geometry"
```

---

### Task 4: 2.5D 深度数学（纯逻辑）

**Files:**
- Create: `src/FloatingLyrics.Core/Lyrics/DepthLayout.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Lyrics/DepthLayoutTests.cs`

**Interfaces:**
- Produces:
```csharp
public readonly record struct DepthPose(
    double YawDegrees, double PitchDegrees, double PerspectiveDistance,
    double WidthInflation, double HeightInflation);

public readonly record struct DepthUnit(double Scale, double Opacity, double VerticalOffset);

public static class DepthLayout
{
    public static DepthPose LinePose(double strength, double yawRandom, double pitchRandom);
    public static DepthUnit UnitDepth(double strength, double depthRandom);
}
```
- `strength`、`yawRandom`、`pitchRandom`、`depthRandom` 先夹紧：strength `[0,1]`，其余 `[-1,1]`。
- `LinePose`：yaw = `yawRandom * 7 * strength`，pitch = `pitchRandom * 5 * strength`，distance = `4000 - 3100 * strength`，width inflation = `1 + 0.18 * strength`，height inflation = `1 + 0.12 * strength`。
- `UnitDepth`：depth = `depthRandom * strength`；scale = `1 + 0.06 * depth`，opacity = `1 - 0.12 * |depth|`，vertical offset = `1.5 * depth`。

- [ ] **Step 1: 写失败测试**

```csharp
[Fact]
public void LinePose_ZeroStrength_IsFlat()
{
    var pose = DepthLayout.LinePose(0, 1, -1);
    Assert.Equal(0, pose.YawDegrees);
    Assert.Equal(0, pose.PitchDegrees);
    Assert.Equal(4000, pose.PerspectiveDistance);
    Assert.Equal(1, pose.WidthInflation);
    Assert.Equal(1, pose.HeightInflation);
}

[Fact]
public void LinePose_FullStrength_UsesSpecifiedRanges()
{
    var pose = DepthLayout.LinePose(1, 1, -1);
    Assert.Equal(7, pose.YawDegrees, 6);
    Assert.Equal(-5, pose.PitchDegrees, 6);
    Assert.Equal(900, pose.PerspectiveDistance, 6);
    Assert.Equal(1.18, pose.WidthInflation, 6);
    Assert.Equal(1.12, pose.HeightInflation, 6);
}

[Fact]
public void UnitDepth_FullStrength_CoversNearAndFar()
{
    var near = DepthLayout.UnitDepth(1, 1);
    Assert.Equal(1.06, near.Scale, 6);
    Assert.Equal(0.88, near.Opacity, 6);
    Assert.Equal(1.5, near.VerticalOffset, 6);

    var far = DepthLayout.UnitDepth(1, -1);
    Assert.Equal(0.94, far.Scale, 6);
    Assert.Equal(0.88, far.Opacity, 6);
    Assert.Equal(-1.5, far.VerticalOffset, 6);
}

[Fact]
public void RandomInputs_AreClamped()
{
    Assert.Equal(DepthLayout.LinePose(1, 1, 1), DepthLayout.LinePose(1, 4, 4));
}
```

- [ ] **Step 2: 运行确认失败**

Run:
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj -c Debug --filter "FullyQualifiedName~DepthLayoutTests"
```
Expected: 类型不存在。

- [ ] **Step 3: 实现 `DepthLayout`**

按公式实现，提供确定性输出，不引用 `Random`。

- [ ] **Step 4: 运行测试通过**

Run 同 Step 2。Expected: PASS。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.Core/Lyrics/DepthLayout.cs tests/FloatingLyrics.Core.Tests/Lyrics/DepthLayoutTests.cs
git commit -m "feat(core): add 2.5d depth math"
```

---

### Task 5: SMTC 传输控制、能力标志与封面

**Files:**
- Modify: `src/FloatingLyrics.App/Playback/PlaybackSample.cs`
- Create: `src/FloatingLyrics.App/Playback/IPlaybackController.cs`
- Modify: `src/FloatingLyrics.App/Playback/SmtcPlaybackWatcher.cs`
- Modify: `tools/FloatingLyrics.Probe/Program.cs`

**Interfaces:**
- Produces:
```csharp
public readonly record struct PlaybackCapabilities(
    bool CanSkipPrevious, bool CanTogglePlayPause, bool CanSkipNext);

public sealed record PlaybackSample(
    string Title, string Artist, TimeSpan Duration, TimeSpan Position,
    bool IsPlaying, DateTimeOffset SampledAt, string SourceId,
    PlaybackCapabilities Capabilities,
    byte[]? CoverBytes = null);

public interface IPlaybackController
{
    Task<bool> TryTogglePlayPauseAsync(CancellationToken cancellationToken = default);
    Task<bool> TrySkipNextAsync(CancellationToken cancellationToken = default);
    Task<bool> TrySkipPreviousAsync(CancellationToken cancellationToken = default);
}
```
- `SmtcPlaybackWatcher` 实现 `IPlaybackWatcher` 与 `IPlaybackController`；保留当前选中会话；三个控制方法调用对应 `Try*Async` 并返回成功与否，异常返回 `false`。
- 封面：曲目键（Title|Artist|Duration|SourceId）变化时读取 `media.Thumbnail`，复制为 `byte[]` 缓存；读取失败为 `null`；同一曲目后续采样复用缓存。
- 能力：从 `session.GetPlaybackInfo().Controls` 读取 `IsPreviousEnabled/IsPlayPauseToggleEnabled/IsNextEnabled`，`null` 视为 `false`。
- Probe `smtc` 输出追加 `Prev=... Pause=... Next=... Cover=...`，并支持 `smtc --cover <path>` 把封面写到文件后退出。

- [ ] **Step 1: 扩展模型与接口**

按 Interfaces 修改；更新 `SmtcPlaybackWatcher` 内部 `new PlaybackSample(...)`。

- [ ] **Step 2: 构建**

Run:
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Debug
```
Expected: 0 错误。

- [ ] **Step 3: 真机能力验证（需播放网易云）**

Run（用户播放一首网易云歌曲时）：
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" run --project tools/FloatingLyrics.Probe -- smtc --cover "$env:TEMP\fl-cover.jpg"
```
Expected: 输出 `Prev`/`Pause`/`Next` 能力（应为 True）与 `Cover=True`；生成封面文件。若能力为 False，记录到 ledger，Task 9 按钮将置灰，不改用注入。

- [ ] **Step 4: 提交**

```powershell
git add src/FloatingLyrics.App/Playback tools/FloatingLyrics.Probe/Program.cs
git commit -m "feat(playback): expose smtc controls, capabilities, and cover art"
```

---

### Task 6: 打开网易云主程序（路径定位 + 激活）

**Files:**
- Create: `src/FloatingLyrics.Core/Windows/NeteaseInstall.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Windows/NeteaseInstallTests.cs`
- Create: `src/FloatingLyrics.App/Infrastructure/NeteaseLauncher.cs`

**Interfaces:**
- Produces:
```csharp
public static class NeteaseInstall
{
    public static string? Locate(
        string? registryPath,
        IReadOnlyList<string> fallbackPaths,
        Func<string, bool> fileExists);
}
```
- 规则：`registryPath` 非空白且文件存在 → 返回；否则返回第一个存在的 fallback；都不存在 → `null`。
- Produces: `NeteaseLauncher.TryOpen(string? sourceId = null) : bool`，注入默认构造；行为：进程存在 → 恢复并前置主窗口；否则 `Locate` → `Process.Start`；否则 `sourceId` 非空 → `explorer.exe shell:AppsFolder\<sourceId>`；全部失败返回 false 并写 `AppLog`。

- [ ] **Step 1: 写失败测试**

```csharp
[Fact]
public void Locate_PrefersExistingRegistryPath()
{
    var existing = new HashSet<string> { @"C:\A\cloudmusic.exe", @"C:\B\cloudmusic.exe" };
    Assert.Equal(
        @"C:\A\cloudmusic.exe",
        NeteaseInstall.Locate(@"C:\A\cloudmusic.exe", [@"C:\B\cloudmusic.exe"], existing.Contains));
}

[Fact]
public void Locate_FallsBackToFirstExistingPath()
{
    Assert.Equal(
        @"C:\B\cloudmusic.exe",
        NeteaseInstall.Locate(null, [@"C:\A\cloudmusic.exe", @"C:\B\cloudmusic.exe"], p => p == @"C:\B\cloudmusic.exe"));
}

[Fact]
public void Locate_ReturnsNull_WhenNothingExists()
{
    Assert.Null(NeteaseInstall.Locate(null, [@"C:\A\cloudmusic.exe"], _ => false));
}
```

- [ ] **Step 2: 运行确认失败**

Run:
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj -c Debug --filter "FullyQualifiedName~NeteaseInstallTests"
```
Expected: 类型不存在。

- [ ] **Step 3: 实现定位与启动**

`NeteaseInstall` 按规则实现，不碰文件系统。`NeteaseLauncher`：
- 进程：`Process.GetProcessesByName("cloudmusic")`，用 `MainWindowHandle` 或 `EnumWindows` 找到该 PID 的可见顶层窗，`ShowWindow(SW_RESTORE)` + `SetForegroundWindow`。
- 路径：读 `HKCU`/`HKLM` 的 `App Paths\cloudmusic.exe`，fallback `C:\Program Files\NetEase\CloudMusic\cloudmusic.exe`、`C:\Program Files (x86)\NetEase\CloudMusic\cloudmusic.exe`、`%LOCALAPPDATA%\NetEase\CloudMusic\cloudmusic.exe`。
- 兜底：`Process.Start("explorer.exe", $"shell:AppsFolder\\{sourceId}")`。
- 全部异常捕获并 `AppLog.Error`，返回 false。

- [ ] **Step 4: 运行测试通过 + 构建**

Run 同 Step 2，然后：
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Debug
```
Expected: 测试 PASS；构建 0 错误。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.Core/Windows/NeteaseInstall.cs tests/FloatingLyrics.Core.Tests/Windows/NeteaseInstallTests.cs src/FloatingLyrics.App/Infrastructure/NeteaseLauncher.cs
git commit -m "feat: open the netease client from the app"
```

---

### Task 7: 歌词 2.5D 渲染、漂浮、抖动与冻结

**Files:**
- Modify: `src/FloatingLyrics.App/Overlay/AnimationSettings.cs`
- Modify: `src/FloatingLyrics.App/Overlay/LyricLineVisual.cs`
- Modify: `src/FloatingLyrics.App/Overlay/AnimationCatalog.cs`（仅在需要组合弹入时）
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs`
- Modify: `src/FloatingLyrics.App/Engine/LyricEngine.cs`

**Interfaces:**
- Produces: `AnimationSettings(bool Elastic, bool Rotate, bool FlyIn, double Speed, double JitterPixels, double JitterDegrees, double DepthStrength, double FloatAmplitude, double FloatSpeed, double ShakeAmplitude)`
- Produces: `LyricLineVisual.SetMotionEnabled(bool enabled)`
- Produces: `OverlayManager.SetPlaybackActive(bool active)`
- Consumes: `DepthLayout.LinePose` / `DepthLayout.UnitDepth`（Task 4）、`AnimationConfig` 新字段（Task 2）

- [ ] **Step 1: 扩展现有设置与构造**

`AnimationSettings` 追加四个字段；`OverlayManager.Prepare` 从 `config.Animation` 传入。构建一次确认无编译错误。

Run:
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Debug
```
Expected: 0 错误。

- [ ] **Step 2: 在 `LyricLineVisual` 中实现 2.5D 层**

要求：
- 用 `DepthLayout.LinePose(DepthStrength, random, random)` 生成姿态；`DepthStrength=0` 或 `SystemParameters.ClientAreaAnimation=false` 时不施加姿态。
- 2.5D 姿态：WPF 的 2D 元素没有投影矩阵（不存在 `Matrix3DProjection`/`UIElement.Projection`），且用户选择 A 而不是 Viewport3D。改用居中的 `ScaleTransform(cos(yaw), cos(pitch))` + `SkewTransform(yaw*0.5, -pitch*0.5)` 近似倾斜平面；`PerspectiveDistance` 暂不参与渲染（保留给后续透视增强）。投影/姿态加在整句根元素上。
- 宽度/高度按 `WidthInflation` / `HeightInflation` 放大，内容居中；`ContentSize` 返回放大后的尺寸。
- 每个单元用 `DepthLayout.UnitDepth` 调整 `Width/Height`（Scale）、`Opacity` 与 `SetTop`（VerticalOffset）；不改动 `AnimationCatalog.Pop` 的缩放终点。
- 漂浮层：一条 `Storyboard` 驱动内部 `TranslateTransform`（X ±60% FloatAmplitude、Y ±FloatAmplitude）与 ±0.6° 旋转，周期 6–12s / FloatSpeed，随机相位，`RepeatBehavior.Forever`。
- 抖动层：每个单元外包一个宿主元素，`Storyboard` 驱动其 `TranslateTransform`，幅度 `ShakeAmplitude`，周期 300–700ms，随机相位，`RepeatBehavior.Forever`；弹入仍作用于内部 `Image`。
- `SetMotionEnabled(false)` 暂停两个 Storyboard；`true` 恢复。`SystemParameters.ClientAreaAnimation=false` 时永不启动。

- [ ] **Step 3: 接入可见性与播放暂停**

`OverlayManager` 增加 `_playbackActive` 与 `SetPlaybackActive(bool)`；在 `ApplyVisibility`、`ShowLine`、`Rebuild`、`ClearAll` 中按“可见且播放中”调用 `SetMotionEnabled`。`LyricEngine` 在 `HandleSample`、`TogglePause`、`HandleNoPlayback` 中同步 `_overlay.SetPlaybackActive(!_paused && sample.IsPlaying)`。

- [ ] **Step 4: 构建并目测**

Run:
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Debug
& "C:\Users\11355\.dotnet\dotnet.exe" run --project src/FloatingLyrics.App -- --preview
```
Expected：预览句倾斜漂浮、逐字轻抖、字有远近差；四角不裁切；关闭动画效果后不漂浮。再运行正式应用听一首歌，确认暂停时漂浮/抖动停止，恢复播放后继续。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.App/Overlay src/FloatingLyrics.App/Engine/LyricEngine.cs
git commit -m "feat(overlay): add 2.5d depth, float, and shake to lyrics"
```

---

### Task 8: 亚克力基础、共享菜单与托盘改造

**Files:**
- Create: `src/FloatingLyrics.App/Infrastructure/AcrylicBackdrop.cs`
- Create: `src/FloatingLyrics.App/Infrastructure/AppMenu.cs`
- Create: `src/FloatingLyrics.App/UI/AcrylicMenuWindow.xaml`
- Create: `src/FloatingLyrics.App/UI/AcrylicMenuWindow.xaml.cs`
- Modify: `src/FloatingLyrics.App/Infrastructure/TrayIcon.cs`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`

**Interfaces:**
- Produces: `AcrylicBackdrop.Apply(Window window)`；Win11 22621+ 使用 `DWMWA_SYSTEMBACKDROP_TYPE=TransientWindow`、圆角、沉浸深色；旧版用 `SetWindowCompositionAttribute(ACCENT_ENABLE_ACRYLICBLURBEHIND)`；失败保留深色 tint。
- Produces: `AppMenuItem(string Text, Action? Invoke, bool IsSeparator = false)` 与 `AppMenu.Build() : IReadOnlyList<AppMenuItem>`。
- Produces: `AcrylicMenuWindow.ShowAt(double screenLeft, double screenTop)`；菜单项顺序：显示/隐藏歌词、暂停/恢复歌词、分隔、歌词偏移 −0.5s、+0.5s、分隔、打开网易云、打开设置、分隔、退出。
- 修改 `TrayIcon`：删除 `ContextMenuStrip` 与“重新登录”；右键 `MouseUp` 显示共享菜单；双击仍打开设置；`ShowWarning` 不变。

- [ ] **Step 1: 实现亚克力助手与菜单窗口**

无自动化测试（UI），以构建 + 手测为准。菜单窗口：无边框、Topmost、`ShowInTaskbar=false`、深色亚克力、圆角 12、宽 260 DIP、行高 34、hover 高亮、失焦/Esc/点击外部关闭。`ShowAt` 按屏幕工作区夹紧。

- [ ] **Step 2: 托盘改用共享菜单**

`App.xaml.cs` 构造 `AppMenu`（包含 `_overlay`、`_engine`、`_config`、打开设置、`NeteaseLauncher`、退出）；把 `AppMenu` 传入 `TrayIcon`。`TrayIcon` 右键时先 `SetForegroundWindow` 菜单宿主，再按光标位置弹出；删除 `_menu` 与登录项。

- [ ] **Step 3: 构建与手测**

Run:
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Debug
```
Expected: 0 错误。启动应用后右键托盘：出现深色亚克力菜单，无“重新登录”；每一项行为与旧版一致；点菜单外关闭；双击托盘打开设置。任务栏右键不在本任务验证（Task 9）。

- [ ] **Step 4: 提交**

```powershell
git add src/FloatingLyrics.App/Infrastructure src/FloatingLyrics.App/UI src/FloatingLyrics.App/App.xaml.cs
git commit -m "feat(ui): add acrylic backdrop and shared app menu"
```

---

### Task 9: 任务栏小组件

**Files:**
- Create: `src/FloatingLyrics.App/Taskbar/TaskbarLocator.cs`
- Create: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml`
- Create: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetWindow.xaml.cs`
- Create: `src/FloatingLyrics.App/Taskbar/TaskbarWidgetController.cs`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`

**Interfaces:**
- Consumes: `TaskbarLayout`（Task 3）、`PlaybackSample`/`IPlaybackController`（Task 5）、`NeteaseLauncher`（Task 6）、`AcrylicBackdrop`/`AppMenu`（Task 8）、`FullscreenService`、`ConfigService.System.ShowTaskbarWidget`（Task 2）
- Produces:
```csharp
public sealed record TaskbarWidgetState(
    string Title, string Artist, TimeSpan Position, TimeSpan Duration,
    bool IsPlaying, bool CanSkipPrevious, bool CanTogglePlayPause, bool CanSkipNext,
    System.Windows.Media.ImageSource? Cover);

public sealed class TaskbarWidgetController : IDisposable
{
    public void Start();
    public void SetEnabled(bool enabled);
    public void SetFullscreenHidden(bool hidden);
    public void RefreshPosition();
}
```
- `TaskbarLocator.TryGet(out TaskbarSnapshot snapshot)`：`FindWindow("Shell_TrayWnd")`、`FindWindowEx(..., "TrayNotifyWnd")`、`GetWindowRect`、`GetDpiForWindow`；返回任务栏/通知区域矩形、所在屏幕矩形、DPI；失败返回 false。
- 小组件窗口：无边框、Topmost、`ShowInTaskbar=false`、`ShowActivated=false`、`WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE`、`WM_MOUSEACTIVATE` 返回 `MA_NOACTIVATE`；`Apply(TaskbarWidgetState)` 更新封面/按钮/进度；事件：封面点击、上一曲、播放暂停、下一曲、右键菜单。
- 控制器：250ms 定时器定位，`TaskbarLayout` 计算位置并用 `SetWindowPos` 物理像素设置；任务栏可见比例 < 0.6 或全屏 → 隐藏；恢复 → 显示；explorer 重启重新查找；用独立 `PlaybackClock` 插值进度；订阅 `IPlaybackWatcher.SampleReceived`；按钮调用 `IPlaybackController`；右键显示 `AppMenu`；封面点击 `NeteaseLauncher.TryOpen(sample.SourceId)`。
- `App.xaml.cs`：创建/启动/释放控制器；`OnConfigChanged` 调 `SetEnabled(config.System.ShowTaskbarWidget)`；`OnFullscreenChanged` 调 `SetFullscreenHidden`；`ShowTaskbarWidget` 默认 true。

- [ ] **Step 1: 实现定位器与窗口**

按 Interfaces 实现 P/Invoke 与 WPF 窗口。窗口宽度 152 DIP；高度 = `max(32, 任务栏物理高度 / dpi − 12)` DIP；封面 32×32 圆角 8，三个 26×26 图标按钮，底部 2px 进度线；无会话时整体 40% 不透明度、按钮禁用、封面占位；播放/暂停图标随状态切换；悬停高亮。

- [ ] **Step 2: 实现控制器与接线**

定时器只做定位与状态刷新；采样回调经 Dispatcher 到 UI；封面解码缓存最近 8 首；所有控制调用 try/catch，失败只记录一次；任务栏不存在/垂直时隐藏。`App` 在退出时释放控制器。

- [ ] **Step 3: 构建与真机验证**

Run:
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Debug
```
手动验证（播放网易云时）：
- 小组件出现在托盘箭头左侧，显示封面/上一曲/暂停/下一曲/细进度。
- 三个按钮分别生效；暂停图标切换；进度与客户端一致。
- 点封面把网易云带到前台；右键出现与托盘相同的菜单。
- 任务栏自动隐藏（临时开启）时小组件一起消失/恢复；全屏视频时隐藏。
- 125%/150% 缩放、重启 explorer 后位置正确。
- 无网易云会话时占位、按钮禁用。
记录每一项 PASS/BLOCKED。

- [ ] **Step 4: 提交**

```powershell
git add src/FloatingLyrics.App/Taskbar src/FloatingLyrics.App/App.xaml.cs
git commit -m "feat(taskbar): add now-playing widget"
```

---

### Task 10: 设置外壳、主题、播放页与系统页

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Theme.xaml`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/PlaybackTab.xaml`
- Modify: `src/FloatingLyrics.App/Settings/PlaybackTab.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/SystemTab.xaml`
- Modify: `src/FloatingLyrics.App/Settings/SystemTab.xaml.cs`
- Delete: `src/FloatingLyrics.App/Settings/AboutTab.xaml`
- Delete: `src/FloatingLyrics.App/Settings/AboutTab.xaml.cs`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`（如构造参数不变则不动）

**Interfaces:**
- 主题 token：`BrushBackground #0F1115`、`BrushGlass #14FFFFFF`、`BrushCard #0DFFFFFF`、`BrushStroke #1FFFFFFF`、`BrushText #F2F5F9`、`BrushMuted #9AA4B2`、`BrushAccent #FF6B9A`；样式键：`CardBorder`、`SectionTitle`、`SettingLabel`、`SettingHint`、`PrimaryButton`、`GhostButton`、`NavItem`、`DarkSlider`、`DarkComboBox`、`DarkTextBox`、`DarkCheckBox`、`DarkScrollBar`。
- 窗口：1000×680，最小 840×560；`WindowStyle=None`、`Background=Transparent`、`WindowChrome`（`CaptionHeight=0`、`ResizeBorderThickness=6`、`GlassFrameThickness=-1`）；`SourceInitialized` 调 `AcrylicBackdrop.Apply(this)`。
- 结构：左 200px 侧边栏（播放/歌词/动效/布局/系统 + 底部版本与配置路径），顶 44px 自定义标题栏（标题、实时预览、最小化、关闭），底部 32px 状态栏；内容用 `Grid` + `Visibility` 切换，不再用 `TabControl`。
- `PlaybackTab`：当前歌曲标题/歌手/匹配状态/来源、打开网易云、重新匹配、同步偏移、跟随任意播放器；无登录。
- `SystemTab`：全屏隐藏、开机自启、任务栏小组件开关、全局热键、打开配置目录、恢复默认、关于卡片（版本、技术栈、隐私说明，去掉登录/DPAPI/QRCoder）；删除独立 `AboutTab`。

- [ ] **Step 1: 建主题资源**

创建 `Theme.xaml`，只放颜色/字体/控件样式；在 `SettingsWindow.Resources` 合并。控件必须使用模板样式，避免硬编码白色背景与深色文字。

- [ ] **Step 2: 重写设置窗口外壳**

实现侧边栏导航、自定义标题栏、实时预览按钮、状态栏、亚克力；关闭仍只隐藏（沿用现有 `OnWindowClosing`）；`Dispose` 逻辑保持。把五个页签改成内容控件切换。

- [ ] **Step 3: 重做播放页与系统页**

`PlaybackTab` 套用主题并按 Interfaces 去掉登录；`SystemTab` 套用主题、加入任务栏开关、加入关于卡片；删除 `AboutTab` 及引用；更新版本读取逻辑（`AssemblyInformationalVersion`）。

- [ ] **Step 4: 构建与手测**

Run:
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Debug
```
Expected: 0 错误。启动设置：深色亚克力、圆角、侧边栏五区、无账号页；拖动/缩放/最小化/关闭正常；实时预览可用；任务栏开关即时生效；系统页关于信息正确。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.App/Settings
git commit -m "feat(settings): acrylic shell with sidebar navigation"
```

---

### Task 11: 歌词、动效、布局页重做与 2.5D 控件

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/AppearanceTab.xaml`
- Modify: `src/FloatingLyrics.App/Settings/AppearanceTab.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/AnimationTab.xaml`
- Modify: `src/FloatingLyrics.App/Settings/AnimationTab.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/LayoutTab.xaml`
- Modify: `src/FloatingLyrics.App/Settings/LayoutTab.xaml.cs`

**Interfaces:**
- Consumes: `AnimationConfig.DepthStrength/FloatAmplitude/FloatSpeed/ShakeAmplitude`（Task 2）
- Produces controls:
  - `DepthSlider` 0–100 → `DepthStrength` 0–1
  - `FloatAmplitudeSlider` 0–12 → `FloatAmplitude`
  - `FloatSpeedSlider` 0.2–2.5 → `FloatSpeed`
  - `ShakeAmplitudeSlider` 0–4 → `ShakeAmplitude`
- 所有控件修改后写入 `ConfigService.Update`，由 App 的防抖 `RefreshStyle` 即时应用到已显示歌词。

- [ ] **Step 1: 歌词页套用主题**

把 `AppearanceTab` 的硬编码颜色/白色背景改为主题 token；分组改为“字体 / 颜色 / 描边与光晕 / 文字内容”；保留字体、字号、字重、透明度、颜色模式、调色板、单色、描边、光晕、字号随机幅度、翻译副行。确保与代码绑定名称不变。

- [ ] **Step 2: 动效页套用主题并加四个控件**

保留弹性/旋转/飞入/速度；新增 `DepthSlider`、`FloatAmplitudeSlider`、`FloatSpeedSlider`、`ShakeAmplitudeSlider`，数值实时显示；在 `ApplyFromControls` 中写入配置（深度除以 100）。提示文案说明“立体纵深/漂浮/抖动”。

- [ ] **Step 3: 布局页套用主题**

保留同屏句数、边距、间距、最大宽度比例、避免重叠、显示器、全屏隐藏；按主题分组，说明文字统一。

- [ ] **Step 4: 构建与手测**

Run:
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Debug
```
Expected: 0 错误。打开设置逐项拖动：已显示歌词即时刷新；深度 0 时文字不倾斜；深度 100 时倾斜但不裁切；漂浮/抖动/速度变化可见；恢复默认后回到默认值。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.App/Settings
git commit -m "feat(settings): restyle lyric, motion, and layout pages"
```

---

### Task 12: 发布与整体验收

**Files:**
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`（`Version` → `1.1.0`）
- Create: `artifacts/publish/FloatingLyrics.exe`（构建产物，不提交）

**Interfaces:**
- Consumes: 完整应用。

- [ ] **Step 1: 版本号与构建**

把 `<Version>1.0.0</Version>` 改为 `1.1.0`；运行：
```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" build FloatingLyrics.sln -c Release
& "C:\Users\11355\.dotnet\dotnet.exe" test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj -c Debug
```
Expected: 构建 0 错误；测试全 PASS。

- [ ] **Step 2: 单文件发布**

```powershell
& "C:\Users\11355\.dotnet\dotnet.exe" publish src/FloatingLyrics.App/FloatingLyrics.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o artifacts/publish
```
Expected: `artifacts/publish/FloatingLyrics.exe` 存在，FileVersion 1.1.0.0。

- [ ] **Step 3: 按 Spec §8 逐项验收**

逐条执行设计文档第 8 节 11 项，记录 PASS/BLOCKED。重点：
- TranslucentTB 若本机未安装：记录 BLOCKED 并请用户安装/手动验证，不得声称 PASS。
- 任务栏自动隐藏：临时开启后验证小组件跟随，验证完恢复用户原设置。
- 暂停/隐藏/全屏时动画冻结；长时间播放无 CPU 飙升。
- 匿名搜索/歌词；确认不再读写 `auth.dat`。

- [ ] **Step 4: 提交版本号**

```powershell
git add src/FloatingLyrics.App/FloatingLyrics.App.csproj
git commit -m "chore(release): bump version to 1.1.0"
```

- [ ] **Step 5: 汇报**

汇总：构建/测试结果、发布产物大小与版本、验收 PASS/BLOCKED/FAIL、仍存在的限制（副屏/垂直任务栏不支持、进度不可拖动、Win10 降级）。不 push、不合并，除非用户明确要求。

---

## Self-Review

- **Spec coverage:** 登录删除（Task 1）、配置（2）、任务栏几何（3）、深度数学（4）、SMTC 控制/封面/能力（5）、打开网易云（6）、2.5D 歌词（7）、亚克力/菜单（8）、任务栏小组件（9）、设置外壳/播放/系统（10）、歌词/动效/布局页（11）、发布验收（12）。设计中的“固定显示、不覆盖通知区域”“跟随任务栏隐藏”“进度只读”“无副屏/垂直任务栏”均写入约束与验收。
- **Step scan:** 每个任务有明确文件、接口、验证命令与提交；UI 任务以手测为准，Core 任务先写失败测试。
- **Type consistency:** `TaskbarLayout`、`DepthLayout`、`PlaybackCapabilities`、`IPlaybackController`、`TaskbarWidgetState`、`AppMenuItem` 在后续任务中的名称与签名一致。
- **Review Focus:** 五个高风险输入均有对应任务的测试或手测（3/9、5/9、4/7、8/9/10、1）。
- **Proportion:** 计划按任务给出接口与关键断言，不转录实现细节；参数与视觉 token 固定为可验收的值。
