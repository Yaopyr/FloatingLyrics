# 2026-12-06 设置问题修复与设置项清理设计

- 日期：2026-12-06
- 状态：待批准
- 基础：`docs/superpowers/specs/2026-12-05-handycontrol-settings-redesign-design.md`、`docs/superpowers/specs/2026-12-05-lyric-glitch-effects-design.md`

## 1. 背景与结论

用户报告了 10 项问题。调研与实测后分为三类：

### 1.1 环境根因：Low 完整性（影响保存、托盘、更新状态）

正在运行的 `C:\Users\11355\Desktop\FloatingLyrics.exe` 带 Low 完整性标签（实测进程 token IL=0x1000 Low）。后果：

- 无权写 `%APPDATA%\FloatingLyrics\config.json`：日志反复出现
  `UnauthorizedAccessException ... config.json.tmp`（13:13–13:38），设置底栏显示“保存失败”，重启后自然回退。
- `Shell_NotifyIcon` 被 UIPI 静默拒绝：`NotifyIcon.Visible = true` 不抛异常，日志仍打印
  “Tray icon created.”，但托盘里没有图标。
- `update-state.json` 同样写不进去（13:26:31 被拒绝），检查更新的状态无法持久化。
- 日志因此从 Roaming 回退到 `AppData\LocalLow\FloatingLyrics\logs\`。

这与最近的性能/内存优化提交无关（ConfigService、TrayIcon 均未被这些提交改动）。

**已执行修复**：用户选择就地清除标签，已执行
`icacls "C:\Users\11355\Desktop\FloatingLyrics.exe" /setintegritylevel Medium`。
从同一 exe 启动的验证进程实测为 Medium；当前正在运行的旧实例仍是 Low，
**需要重启应用**后保存、托盘图标与更新状态才会恢复。

### 1.2 真实交互 bug：设置窗口最小化后任务栏点击无效

已用真实鼠标点击任务栏按钮复现：设置窗口最小化后，点击任务栏按钮仍保持最小化。
实测结果：

- 直接发送 `WM_SYSCOMMAND SC_RESTORE` 被窗口忽略；
- `ShowWindow(SW_RESTORE)`、`WindowState = Normal`、UIA `SetWindowVisualState(Normal)` 都能恢复；
- 普通 WPF 窗口、带 WindowChrome 的 WPF 窗口、Low 完整性进程的 WinForms 窗口都能被
  `SC_RESTORE` 正常恢复，因此这是设置窗口自身的问题，与 Low 完整性无关。

修复方式：设置窗口拦截 `WM_SYSCOMMAND SC_RESTORE`，改走 WPF 的恢复路径。

### 1.3 设置项清理与增强

删除两个无效设置（拆分方式、3D 透视方向），故障特效改为可按组件多选，
更新检查进入系统页并给出可见结果，关于页加仓库链接，两个“抖动”改名并说明。

## 2. 目标

1. 设置窗口最小化后，点击任务栏按钮能恢复。
2. 设置保存失败时给出可定位的原因（环境根因已修复，此处只改善提示）。
3. 系统页提供“检查更新”按钮，结果在窗口内可见；错误不再被当作“已是最新”。
4. 删除“拆分方式”和“3D 透视方向”两个设置及配置字段。
5. 故障特效的抽动与常驻质感都支持按组件多选，交互与入场/退场 chip 一致。
6. “位置抖动/旋转抖动”改名并加说明，避免与随时间变化的抖动混淆。
7. 关于页显示可点击的 GitHub 仓库地址。
8. 旧配置（包括 `glitchBurst: true`）加载后行为与现在一致。

## 3. 非目标

- 不重做设置窗口布局、主题或导航结构。
- 不改歌词拆分算法：仍是中文逐字、英文按词、标点独立。
- 不做应用内自动下载/安装更新；只检查版本并打开发布页。
- 不改故障特效的视觉参数、默认值或渲染顺序。
- 不改内存/性能策略，不新增逐帧分配。
- 不改托盘菜单与小组件菜单的现有入口（检查更新仍保留）。

## 4. 反目标

- 旧配置丢失故障特效选择，或选中全部组件时画面与现在不同。
- 任务栏修复导致正常的最小化/恢复、或其它窗口行为变化。
- 检查更新阻塞 UI 线程，或网络失败时仍显示“已是最新版本”。
- 删除设置时误删仍然生效的配置或渲染逻辑。

## 5. 方案选择（已与用户确认）

| 决策点 | 备选 | 选择与理由 |
| --- | --- | --- |
| Low 完整性修复 | A 复制新 exe；B 就地 `icacls` 设 Medium；C 只改代码 | **B**。用户选择；已验证同一 exe 启动为 Medium，路径与固定到任务栏的快捷方式不变。 |
| 任务栏恢复 | A 拦截 `SC_RESTORE`；B 最小化即隐藏并用托盘恢复；C 重建窗口 | **A**。已实测 `SC_RESTORE` 被忽略而 WPF 路径有效；B 改变窗口行为且依赖托盘；C 无法拦截任务栏按钮。 |
| 故障特效粒度 | A 全拆（抽动 5 项、常驻 3 项）；B 只拆主效果；C 合并成一个总列表 | **A**。用户选择；与入场/退场 chip 一致，且能一一映射现有参数。 |
| 英文拆分 | A 保持按词；B 英文也逐字母 | **A**。用户选择；逐字母可读性明显下降，且删除的只是一个从未生效的设置。 |
| 抖动命名 | A 改名+提示；B 只加提示；C 不变 | **A**。用户选择；两个设置实际是静态排版随机化，原名称容易被理解为动画。 |
| 更新检查入口 | A 系统页“维护”卡片内联状态；B 仅托盘菜单；C 新开一个更新页 | **A**。用户要求系统页有按钮；内联状态不需要新增页面或托盘依赖。 |
| 更新服务错误 | A 返回结果类型；B 继续返回 null + 单独错误回调 | **A**。现在 null 同时表示“无更新/跳过/失败”，无法给出正确反馈。 |

## 6. 逐项设计

### 6.1 保存失败提示

文件：`src/FloatingLyrics.App/Settings/SettingsSession.cs`（保存状态映射）、
`src/FloatingLyrics.App/Configuration/ConfigService.cs`（`SaveFailed` 事件）。

- 环境根因已修复；代码侧只做可定位性改进。
- `SettingsSession` 在收到 `UnauthorizedAccessException` 时，底栏文案由“保存失败”改为
  “保存失败：没有写入权限”。其余异常保持原文案。
- 不新增弹窗、不自动重试、不改保存时机。

### 6.2 删除“拆分方式”

- 删除 `FloatingLyrics.Core.Config.LyricSplitMode` 枚举（`AppConfig.cs:19`）及
  `LyricConfig.SplitMode`（`:177`）、`Clone()`（`:276`）、`Normalize()`（`:376-379`）中的处理。
- 删除 `AppearancePanel.xaml:449-456` 的下拉行、`AppearancePanel.xaml.cs` 的
  `SplitModeOptions`（`:66-70`）、事件订阅、读写（`:230`、`:353-358`）、`LoadOptions`（`:424`）。
- 删除 `SettingsScopes.cs:85` 的重置赋值与相关测试断言。
- `LyricUnitSplitter` **不改**：中文逐字、英文按词、标点独立。旧 JSON 的 `splitMode` 被忽略。

### 6.3 设置窗口任务栏恢复

文件：`src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs`。

在 `OnWindowSourceInitialized` 中**子类化窗口过程**，而不是使用 `HwndSource` 钩子：

```csharp
private IntPtr WindowProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam)
{
    if (msg == WmSysCommand && TryRestoreFromTaskbar(wParam.ToInt64()))
    {
        return IntPtr.Zero;
    }

    return NativeMethods.CallWindowProc(_originalWindowProc, hwnd, msg, wParam, lParam);
}

internal bool TryRestoreFromTaskbar(long wParam)
{
    if ((wParam & ScCommandMask) != ScRestore
        || WindowState != WindowState.Minimized)
    {
        return false;
    }

    WindowState = WindowState.Normal;
    ShowOrActivate();
    return true;
}
```

- 背景（验收发现）：`HwndSource` 钩子能收到 `SC_MINIMIZE`，但收不到任务栏恢复产生的
  `SC_RESTORE`——WPF/WindowChrome 更早的消息链路会消费它。因此用 `SetWindowLongPtr`
  在 WNDPROC 链最前端拦截，处理后再交给原过程。
- 仅处理最小化状态下的 `SC_RESTORE`；其它消息原样转发给原窗口过程。
- `ShowOrActivate()` 已包含 `Show()`、`Activate()` 与 `BringToFront()`（内部调用
  `ShowWindow(SW_RESTORE)`），实测可恢复；真实任务栏点击已在验收中验证。
- 关闭窗口时恢复原 WNDPROC，避免委托悬挂。
- 不做 `ShowInTaskbar=false` / 隐藏到托盘之类的行为改变。
- 回归测试通过 `SendMessage(WM_SYSCOMMAND, SC_RESTORE)` 走真实消息路径，而不仅测试提取的方法。

### 6.4 检查更新

#### 6.4.1 UpdateService 返回明确结果

文件：`src/FloatingLyrics.App/Infrastructure/UpdateService.cs`。

新增结果类型（命名可在实现时微调）：

```csharp
public enum UpdateCheckStatus { UpToDate, UpdateAvailable, Busy, Failed }

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    UpdateInfo? Update,
    string? ErrorMessage);
```

`CheckAsync(bool manual)` 的变化：

- `manual == true` 时等待 `_checkGate`（`await _checkGate.WaitAsync(_cts.Token)`），
  不立即返回；后台检查仍用 `WaitAsync(0)`，抢不到锁返回 `Busy`。
- 404 / 没有发布版本 / 解析失败 / 版本不更新 → `UpToDate`。
- 发现新版本 → `UpdateAvailable` + `UpdateInfo`。
- 网络、超时、JSON 等异常 → `Failed`，附用户可读文案（“无法连接到 GitHub，请检查网络后重试。”），
  技术细节只写日志。
- 去重规则：后台检查发现新版本且 `LastNotifiedTag` 不同时，才调用 `_onUpdateAvailable`；
  手动检查不触发回调（由调用方展示结果），但仍保存 `LastNotifiedTag`。
- 状态文件写入失败只记日志，不影响检查结果。

#### 6.4.2 App 接线

文件：`src/FloatingLyrics.App/App.xaml.cs`。

- 把 `_updates` 的创建移到 `_appMenu` / `_tray` / `_hotkeys` 之前，消除“启动早期打开设置时
  `_updates` 仍为 null”的竞态。
- `CheckForUpdatesAsync(bool manual)` 改为返回 `Task<UpdateCheckResult>`，只调用服务、不显示 UI。
- 新增 `CheckForUpdatesFromMenuAsync()`：调用上面的方法后按结果展示托盘气泡
  （最新 / 发现新版本 / 失败原因），供托盘与小组件菜单使用。
- 启动时的后台检查继续走 `manual: false`，由服务回调通知。
- `OpenSettings()` 把 `() => CheckForUpdatesAsync(manual: true)` 传给 `SettingsWindow`。

#### 6.4.3 系统页按钮与内联状态

文件：`src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs`（构造参数传递）、
`src/FloatingLyrics.App/Settings/Panels/SystemPanel.xaml(.cs)`。

- 在“维护”卡片加入：
  - `CheckUpdatesButton`（“检查更新”，`SecondaryButtonStyle`）；
  - `UpdateStatusText`（11px 次要色；失败用危险色）；
  - `OpenReleaseButton`（“打开发布页”，默认隐藏）。
- `SystemPanel.Initialize` 增加 `Func<Task<UpdateCheckResult>> checkUpdates` 参数。
- 点击流程（`internal async Task CheckUpdatesAsync()`，便于测试直接 await）：
  1. 禁用按钮，状态“正在检查…”，隐藏发布页按钮；
  2. `await _checkUpdates()`；
  3. `UpToDate` → “已是最新版本”；
     `UpdateAvailable` → “发现新版本 {Tag}”，显示“打开发布页”（打开 `ReleaseUrl`）；
     `Failed` → “检查失败：{ErrorMessage}”；
     `Busy` → “正在检查，请稍后重试”；
  4. `finally` 恢复按钮。
- 发布页与 GitHub 链接共用同一 `OpenUrl` 辅助方法（`Process.Start` + `UseShellExecute`，
  异常写日志并在状态行提示）。

### 6.5 关于页 GitHub 链接

文件：`src/FloatingLyrics.App/Settings/AboutInfo.cs`、`SystemPanel.xaml(.cs)`。

- `AboutInfo` 增加常量 `RepositoryUrl = "https://github.com/Yaopyr/FloatingLyrics"`。
- 关于卡片增加一行“GitHub 仓库”，显示可点击的仓库地址；
  点击用默认浏览器打开，失败时日志记录并在状态行提示。
- 不改更新检查使用的 API 地址。

### 6.6 删除“3D 透视方向”

- 删除 `PerspectiveDirection` 枚举与 `AnimationConfig.PerspectiveDirection`
  （`AppConfig.cs:26-31`、`:123`），以及 `Clone()`（`:249`）、`Normalize()`（`:333-336`）。
- `PerspectiveLayout.Resolve`（`Core/Lyrics/PerspectiveLayout.cs`）去掉 `direction` 参数，
  偏航符号始终由 `directionRandom` 决定（等价于原来的“随机”）。
- `AnimationSettings` 去掉 `Direction`；`LinePreparation.cs:63` 与 `LineLayoutBuilder.cs` 的调用同步更新。
- 删除 `AnimationPanel.xaml:459-474` 的方向行、`PerspectiveDirectionOptions`、
  事件订阅、读写与 `UpdateEnabledStates` 中的引用；`SettingsScopes.cs:110` 删除。
- 旧 JSON 的 `perspectiveDirection` 被忽略；默认行为与现在“随机”一致。

### 6.7 故障特效按组件多选

#### 6.7.1 配置模型（Core）

`AppConfig.cs` 新增：

```csharp
public enum GlitchBurstEffect
{
    RgbSplit,
    Slice,
    Static,
    LineShift,
    OpacityDip,
}

public enum GlitchPersistentEffect
{
    RgbSplit,
    Scanline,
    Static,
}
```

`AnimationConfig`：

- 新增 `List<GlitchBurstEffect> GlitchBurstEffects { get; set; } = [];`
- 新增 `List<GlitchPersistentEffect> GlitchPersistentEffects { get; set; } = [];`
- 保留 `bool GlitchBurst` / `bool GlitchPersistent` **仅用于旧配置迁移**，并加注释说明；
  `Normalize()` 结束前把它们置为 `false`，避免用户清空列表后又被重新迁移。
- `Normalize()`：
  - 若列表为空且旧开关为 `true`，用 `Enum.GetValues<T>()` 填充全部组件；
  - 两个列表按枚举顺序去重、过滤非法值（`Enum.GetValues<T>().Where(list.Contains)`）；
  - `GlitchIntensity`、`GlitchIntervalSeconds` 的夹取保持不变。
- `Clone()` 深拷贝两个列表，并复制旧开关字段。
- `SettingsScopes.ResetAnimation` 重置两个列表（以及旧开关）。

#### 6.7.2 App 侧映射

- `AnimationSettings`：把 `bool GlitchBurst, bool GlitchPersistent` 替换为
  `IReadOnlyList<GlitchBurstEffect> GlitchBurstEffects,
  IReadOnlyList<GlitchPersistentEffect> GlitchPersistentEffects`。
- `LinePreparation.cs:66-67` 同步传参。

#### 6.7.3 时间线

文件：`src/FloatingLyrics.App/Overlay/Rendering/LineAnimationTimeline.cs`。

- 构造：
  - `_glitchBurstEffects` / `_glitchPersistentEffects` 保存选择（可转为集合）；
  - `_glitchEnabled = motionAllowed && intensity > 0 && (burst.Count > 0 || persistent.Count > 0)`；
  - 只有 `burst.Count > 0` 时才安排抽动与推进抽动随机流。
- `EvaluateGlitch`：
  - 常驻：仅累加被选中的组件（色差 1.2×i、扫描线 0.18×i、雪花 0.02×i）；
  - 抽动：仅累加被选中的组件（色差 6×i×env、切片 10×i×env、雪花 0.3×i×env、
    横移 ±(2…5)×i×env、亮度 1−0.2×i×env）；
  - 全选时输出与当前实现逐值一致；两个列表都为空时恒为 `GlitchFrame.None`。
- 退出故障（`GlitchRgbSplit` / `GlitchSlice` / `GlitchStatic`）不变。

#### 6.7.4 设置界面

文件：`src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml(.cs)`。

- 删除两个 `ToggleButton` 开关键，改为：

  ```
  显示期故障抽动  [色差] [切片] [雪花] [横移] [亮度抖动]
  常驻故障质感    [色差] [扫描线] [雪花]
  故障强度        ──●── [ 50 ] %
  故障间隔        ──●── [ 7 ] s
  ```

- chip 使用现有 `ChipToggleStyle`，在代码中按 `ExitEffectChips` 的方式创建；
  `Click` 时读取 `IsChecked`，把选中的组件按枚举顺序写回配置列表。
- `ApplyConfig` 根据列表回显 chip。
- 联动：
  - 强度行在两个列表都为空时禁用，提示“需至少选择一个抽动或常驻特效”；
  - 间隔行在抽动列表为空时禁用，提示“需至少选择一个抽动特效”。
- 允许全部取消（等价于关闭），没有“至少保留一个”的限制（与入场一致）。

### 6.8 “位置抖动 / 旋转抖动”改名与说明

- 仅改 UI 文案，不改配置字段与渲染：
  - “位置抖动” → “字形位置随机偏移”；提示：“每句排版时每个字随机偏移一次，生成后固定”。
  - “旋转抖动” → “字形角度随机倾斜”；提示：“每个字随机倾斜一次，生成后固定，不随时间抖动”。
- 同步更新 `AutomationProperties.Name` 与相关 UI 测试断言。

## 7. 配置兼容

| 字段 | 变化 | 默认值 | 旧配置处理 |
| --- | --- | --- | --- |
| `lyrics.splitMode` | 删除 | — | 忽略；拆分行为不变 |
| `animation.perspectiveDirection` | 删除 | — | 忽略；偏航符号随机 |
| `animation.glitchBurst` | 仅迁移用 | `false` | `true` 且新列表为空 → 全选抽动组件，随后置 `false` |
| `animation.glitchPersistent` | 仅迁移用 | `false` | 同上，常驻组件 |
| `animation.glitchBurstEffects` | 新增 | `[]` | 新字段 |
| `animation.glitchPersistentEffects` | 新增 | `[]` | 新字段 |

- 现有 `AppConfig.Clone()` / `Normalize()` 的约定继续遵守；新增字段必须同时更新两处。
- 旧 JSON 的未知字段由现有反序列化忽略。
- 故障组件列表的 JSON 形态：camelCase 字符串数组（沿用 `ExitEffects` 的转换方式）。

## 8. 测试与验收

### 8.1 自动化

在仓库外普通目录执行：

```powershell
dotnet build FloatingLyrics.sln -c Release
dotnet test FloatingLyrics.sln -c Debug
```

新增/更新：

- Core `AppConfigTests`：
  - 新列表默认空、`Clone` 深拷贝、`Normalize` 过滤/去重/排序；
  - `glitchBurst: true` / `glitchPersistent: true` 迁移为全选，迁移后旧开关为 `false`；
  - 列表非空时不迁移；清空列表后再次 `Normalize` 不会恢复；
  - 删除 `SplitMode`、`PerspectiveDirection` 相关用例。
- App `LineAnimationTimelineTests`：
  - 每个组件单独选中时只产生对应参数；
  - 全选时与现有故障参数逐值一致；
  - 空列表恒为 `GlitchFrame.None`；仅常驻时不调度抽动；仅抽动时不产生常驻参数；
  - 暂停/恢复、随机流不受影响（现有用例保留）。
- App `AnimationPanelTests`：
  - chip 回显与点击写回列表；
  - 全部取消后强度行禁用、抽动为空时间隔行禁用；
  - 联动与重置用例更新。
- App `SettingsScopesTests`：重置动效范围恢复默认列表；删除被删字段的断言。
- App `SettingsWindowTests`：删除 `SplitMode` 断言；补一条 `SC_RESTORE` 处理路径的测试
  （可直接调用内部消息处理方法，或以 STA 构造窗口后发送消息）。
- App `UpdateServiceTests`（新/扩展）：
  - 最新版本 / 发现新版本 / 404 / 网络错误 / 超时分别返回对应状态；
  - 手动检查绕过 24 小时节流、等待检查锁；后台检查在锁占用时返回 `Busy`；
  - 手动检查不触发 `_onUpdateAvailable`，后台检查按 `LastNotifiedTag` 去重。
- App `SystemPanelTests`：按钮点击后“正在检查…”→ 三种结果的文案与发布页按钮显隐；
  检查期间按钮禁用。

### 8.2 手动验收

1. 重启应用（使用已修复为 Medium 的 exe）：
   - 托盘图标出现；
   - 修改设置后重启不丢失；日志不再出现 `config.json.tmp` 拒绝访问；
   - `update-state.json` 能写入。
2. 任务栏：打开设置，用标题栏最小化，真实点击任务栏按钮 → 窗口恢复。
3. 系统页“检查更新”：断网时显示失败原因；联网时显示最新或新版本；
   打开发布页按钮可用；托盘菜单的检查更新仍有气泡反馈。
4. 关于页 GitHub 地址可点击并打开默认浏览器。
5. 故障特效：分别只选“色差”“切片”“雪花”“横移”“亮度抖动”/“扫描线”，
   观察只出现对应效果；全选时与改动前一致；全部取消后画面无故障。
6. 拆分设置已消失；中文逐字、英文按词的排版不变。
7. 3D 透视方向设置已消失；每句偏航左右随机。
8. 两个抖动项显示新名称与提示；行为不变。

## 9. 风险与回退

| 风险 | 应对 |
| --- | --- |
| 任务栏实际不是通过 `SC_RESTORE` 恢复，钩子无效 | 手动验收第 2 项是硬门槛；若仍无效，记录实际消息后再调整，不盲目扩大改动 |
| 故障列表迁移误伤旧配置 | 迁移规则单测覆盖；列表非空时不迁移；迁移后清空不会复发 |
| 用户清空故障列表后旧开关再次生效 | `Normalize()` 迁移后强制旧开关为 `false`，并有回归测试 |
| 手动检查等待检查锁导致按钮长时间“正在检查” | 操作异步、按钮禁用、HTTP 超时 10 秒；失败有明确文案 |
| 删除配置字段影响旧 JSON | 未知字段忽略；不迁移、不重命名其它字段 |
| 改名影响 UI 测试或自动化名称 | 同步更新测试与 `AutomationProperties.Name` |

## 10. 实施顺序（供 writing-plans 拆解）

1. Core 配置：删除拆分/透视方向字段，新增故障列表与迁移，更新 Clone/Normalize 与 Core 测试。
2. UpdateService：结果类型、手动/后台语义、错误区分，补 App.Tests。
3. 设置窗口：`SC_RESTORE` 钩子与恢复测试。
4. App 接线：`UpdateService` 创建顺序、菜单回调、`SettingsWindow` 构造参数。
5. UI：系统页检查更新与关于链接、保存失败文案、故障 chip、抖动改名、删除拆分/透视方向控件。
6. 构建、全量测试、手动验收（含任务栏真实点击与重启后的托盘/保存验证）。

## 11. 留给实现者

- `UpdateCheckResult` 的最终命名、工厂方法与文案。
- `SC_RESTORE` 的窗口过程子类化写法与关闭时的恢复时机。
- 故障 chip 的标签与提示措辞、列表写回顺序的实现细节。
- 测试文件拆分与命名。
