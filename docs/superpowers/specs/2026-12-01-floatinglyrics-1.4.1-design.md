# FloatingLyrics 1.4.1 — 全屏置顶与遗留项修复 设计文档

- 日期：2026-12-01
- 状态：待用户确认
- 基础：1.4.0（`5ae0078`）
- 目标版本：1.4.1

## 1. 意图与目标

1.4.0 把内存从约 300MB 降到约 80MB，并重做了设置界面。1.4.1 做两件事：

1. **全屏时歌词继续显示并置顶**：无边框/窗口化全屏游戏、全屏视频、全屏桌面之上都保持歌词可见，并周期性把歌词窗口压回置顶层。
2. **清理 1.4 终审遗留项**：用户可见的交互缺陷 + 渲染层与设置层的内部打磨。

**非目标**

- 不支持独占全屏（DirectX exclusive fullscreen）。Windows 上非注入窗口无法覆盖独占全屏；这是系统限制，README 与设置页需说明。
- 不做“只对游戏生效”的进程识别。
- 不新增颜色透明度（配置仍是 `#RRGGBB`）。
- 不为了设置窗口关闭后的 WPF 缓存回落做强制 GC。

**反目标**

- 为了置顶而抢焦点、激活窗口或打断游戏输入。
- 为了省 CPU 而降低动画帧率或改变动效观感。
- 为了拆分类而改变外部行为。

## 2. 全屏置顶设计

**现状**：`FullscreenService` 每秒轮询前台窗口，`App` 在检测到全屏且 `HideOnFullscreen=true` 时隐藏歌词；歌词窗口创建时带 `WS_EX_TOPMOST`，但不重新压回置顶层。

**决策**

- 移除 `SystemConfig.HideOnFullscreen` 与设置页“全屏时自动隐藏”开关；旧配置里的该字段被 JSON 反序列化忽略，不需要迁移。
- `App.OnFullscreenChanged` 不再隐藏歌词，改为通知 `OverlayManager.SetFullscreenActive(bool)`。
- `OverlayManager` 在全屏激活期间启动 1 秒定时器，对每个可见歌词表面（含尘埃表面）调用 `BringToTop()`；进入/退出全屏时立即调用一次。
- `ILayerPresenter` 新增 `BringToTop()`；`Win32LayerPresenter` 用 `SetWindowPos(HWND_TOPMOST, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW)` 实现，隐藏时跳过。
- 用户仍可用显示/隐藏热键临时隐藏歌词；全屏不再自动隐藏。**热键默认保持为空**（不恢复 README 曾写的 Ctrl+Alt+S/L/P，避免抢占用户按键，也不迁移已有空值）；未设置热键时用托盘菜单隐藏。
- 全屏检测保持“前台窗口铺满其所在显示器”的现有口径，不扩展到多显示器逐屏压顶。若用户在游戏运行时切到另一块屏或打开设置，压顶暂停；歌词仍在置顶层，不会消失。该边界写入 README。
- 任务栏小组件继续在全屏时隐藏（全屏下任务栏本身不可见）。

**取舍**：全屏看视频也会显示歌词；用户可用热键隐藏。无边框全屏可靠；独占全屏不可覆盖。

## 3. 用户可见的设置修复

1. **滑杆取整**：`SliderRow` 新增 `Step`（默认 0=连续，单位与 `Minimum/Maximum/Value` 相同，即控件显示单位）。只有显示格式为整数的行（`ValueFormat="0"`，如字号、边距、间距、3D 角度/强度）设 `Step=1`；百分比行按“1 个百分点”取整；小数行保持连续。滑杆吸附、数值框提交与显示都按步长，存储值与显示值一致。
2. **非法颜色提示**：`ColorSwatchPicker` 在 `#RRGGBB` 非法时显示红色描边 + 错误提示，不提交、不覆盖当前颜色；输入合法后清除错误。
3. **开关拖拽误触**：`ToggleSwitch` 改为基于 `ToggleButton` 的模板控件（`IsOn` 映射 `IsChecked`），只在按下与释放都发生在控件内时切换；同时获得 `TogglePattern`、键盘切换与禁用态。
4. **热键输入被冲掉**：`HotkeyBox` 增加 `IsDirty`（用户编辑后置位，成功保存后清除）。`SystemPage` 在其它页触发的配置变更重载时跳过 dirty 的热键框；“恢复本页默认”“恢复全部默认”和热键注册失败回滚强制覆盖（`LoadFromConfig(force: true)`）。

## 4. 渲染层打磨

1. **每帧分配**：`LineAnimationTimeline` 复用 `GlyphFrame[]` 与 `LineSample`（改为可复用对象）；`GlyphQuad` 用四个 `Point` 字段替代 `Point[4]`；`OnFrameTick` 用复用的快照列表替代 `ToList()`。
2. **脏帧跳过**：时间线暴露 `FrameVersion`（Pop/ShowTranslation/SetMotionEnabled/BeginExit 时递增）与 `HasActiveFrame`（包含漂浮/抖动，因此默认配置下不会跳过）。表面记录已呈现的 version；无活动动画且 version 未变时跳过合成与 `UpdateLayeredWindow`。所有表面都静止时停止 16ms 帧钟；出现 Pop/退场/样式刷新/取消隐藏时重启帧钟。时间线仍用墙钟 `now`，停表只停渲染，不重置动画时间。
3. **呈现顺序**：首次显示先 `Present` 再 `Show`，避免显示空帧。
4. **尘埃隐藏**：用户已隐藏歌词时不再 `Show()` 尘埃表面。
5. **尘埃快照释放**：最后一次尘埃结束后立即置空 `_dustSnapshot`，不再等到整体空闲。
6. **超长行复查**：把字号缩放抽成纯函数 `FitScale(measuredWidth, maxWidth, minScale)`（单次计算、夹取到 `MinFontScale`），`Prepare` 按结果重建一次；重建后再检查一次，仍超宽则直接取 `MinFontScale`，不再重复随机重建。纯函数加单元测试。
7. **OverlayManager 拆分**：改为 `partial class`，把淡出/尘埃状态机（`FadingLine`、`BeginFade`、`CloseFading`、`TryRenderDust`、尘埃快照与计时）移到 `Overlay/Rendering/OverlayManager.Fading.cs`，把帧循环与行渲染（`OnFrameTick`、`RenderLine`、`TryRenderLine`）移到 `OverlayManager.Frames.cs`；主文件保留调度、放置、可见性与生命周期。纯搬移，外部 API 不变。
8. **减少动效测试**：把“是否播放尘埃”的判定抽成纯函数（输入 effect + reducedMotion），补测试。

## 5. 设置层打磨

1. **导航去重**：五个 `ListBoxItem` 改为数据驱动（`NavItems` + `ItemTemplate`），页头文案与导航共用同一份数据。
2. **令牌补齐**：新增 `Thickness` 间距令牌（4/8/12/16/24），把新控件与旧基础按钮的圆角统一到 6/12；旧样式里的 `CornerRadius="8"` 换成令牌。
3. **InfoBar**：模板可见性绑定 `IsOpen`，不再由代码直接改 `Visibility`。
4. **保留说明**：`ColorSwatchPicker` 不支持 alpha（配置无 alpha）；预设色板保留在控件内作为数据源。这两项作为明确取舍，不再视为缺陷。

## 6. 验收

1. **全屏**：无边框全屏游戏（或 `Win+Shift+Enter` 窗口化全屏视频）中歌词持续可见并位于游戏之上；切换全屏 1 秒内压回；独占全屏不承诺覆盖。热键仍可隐藏/恢复。
2. **设置**：整数滑杆显示与存储一致；非法颜色红框且不提交；开关拖拽不误触；其它页改动不冲掉未保存热键。
3. **回归**：234+ 测试全绿；1.4.0 的全部动效、3D、退场、尘埃、翻译、描边光晕不变。
4. **内存/CPU**：默认配置、非全屏桌面播放 10 分钟采样，任务管理器「内存」≤100MB；CPU 不高于 1.4.0（43ms/s 均值）。全屏场景只做可见性与置顶功能验证，不设 CPU 门槛（新功能本身会持续渲染）。
5. **发布**：v1.4.1，单个自包含 exe，GitHub Release 产物。

## 7. 风险

| 风险 | 对策 |
|---|---|
| 周期置顶导致抢焦点/闪烁 | 只用 `SWP_NOACTIVATE` + `HWND_TOPMOST`，不调用 `SetForegroundWindow`；仅在检测到全屏时 1 秒一次 |
| 独占全屏用户期望落空 | 设置页与 README 明确说明“仅支持无边框/窗口化全屏” |
| 多显示器前台切换导致压顶暂停 | 保持现有“前台窗口”检测；歌词仍在置顶层；README 说明该边界 |
| 热键默认为空，用户不知道如何隐藏 | 托盘菜单提供显示/隐藏；README 说明可自行设置热键 |
| 去除自动隐藏影响看视频 | 热键可随时隐藏；README 说明 |
| 脏帧跳过漏更新 | 所有状态变更递增 `FrameVersion`；位置/可见性单独标记；测试覆盖 |
| 拆分 FadingController 引入回归 | 纯搬移 + 现有测试 + 手工退场对照 |
| 滑杆取整改变已有值 | 仅在新拖动/编辑时取整；已有配置值原样加载 |

## 8. 实施顺序

1. 全屏置顶（配置、OverlayManager、presenter、设置页、README）。
2. 设置交互四项。
3. 渲染层打磨（分配、脏帧、顺序、尘埃、超长行、拆分）。
4. 设置层打磨（导航、令牌、InfoBar）。
5. 测试、10 分钟内存验收、v1.4.1 发布。
