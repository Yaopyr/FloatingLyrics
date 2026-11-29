# 歌词纵深、抖动、亚克力与任务栏小组件修正 — 设计文档

- 日期：2026-11-29
- 状态：已确认（用户选择逐字透视梯度 A 方案）
- 基础：`docs/superpowers/specs/2026-11-28-taskbar-widget-acrylic-3d-lyrics-design.md`
- 目标：修复实机反馈的四点：界面无亚克力、歌词不抖/不晃、小组件不够紧凑且不透明、缺少整句“左远右近”的立体纵深。

## 1. 目标 / 非目标

**目标**

1. 设置窗口与菜单能看到明显亚克力背景；小组件改为完全透明。
2. 歌词持续可见的漂浮与快速抖动，不再因播放暂停而冻结。
3. 任务栏小组件更紧凑（约 120×32 DIP），无底色/描边/亚克力底板。
4. 整句按线上位置形成明确的“左远右近 / 右远左近”透视梯度；方向可配置。

**非目标**

- 不做真 3D/`Viewport3D`；保持文字锐利。
- 不改播放控制、搜索、歌词来源、登录策略。
- 不为小组件做悬停展开、标题/歌手文字或可拖动进度。

## 2. 已确认决策

| 决策点 | 选择 |
|---|---|
| 纵深实现 | 逐字透视梯度（缩放 + 透明度 + 字距 + 轻微垂直偏移），不是真 3D |
| 纵深方向 | 每句可选：随机 / 左远右近 / 右远左近；默认随机 |
| 纵深强度 | 默认 0.8，范围 0–1；最大时远侧约 0.78、近侧约 1.22 |
| 抖动 | 90–180ms 快速随机位移；默认 3px，范围 0–8 |
| 漂浮晃动模式 | 整句 / 单字；默认整句，可在设置页切换 |
| 消失效果 | 淡出 / 散开 / 上浮 / 缩小 / 逐字反向 / 尘埃；默认散开，时长复用“淡出时长” |
| 漂浮 | 默认 6px，范围 0–16；周期仍为 6–12s / 速度 |
| 运动驱动 | `DispatcherTimer` 30fps 直接更新变换，不依赖 Storyboard 的 Begin/Pause |
| 冻结条件 | 只在歌词被用户隐藏、全屏隐藏、窗口不可见时停；播放暂停不再冻结 |
| 亚克力 | 设置/菜单深色 tint 降到约 35%，保留 DWM；小组件完全透明 |
| 小组件尺寸 | 约 120×32 DIP；封面 26、按钮 22、进度 2px |

## 3. 纵深梯度

- 每句先解析方向 `direction = +1` 表示左远右近（左端 depth=-1，右端 +1），`-1` 表示反向。
- 单元位置 `t ∈ [0,1]`（按基础字宽累计的中心位置），`depth = direction * (2t - 1)`。
- 强度 `s ∈ [0,1]`：
  - `scale = 1 + 0.22 * s * depth`（远 0.78、近 1.22）。
  - `opacity = 1 - 0.35 * s * max(0, -depth)`（远 0.65、中心与近侧 1.0）。
  - `verticalOffset = -3 * s * depth`（远侧下移、近侧上移，强化倾斜平面）。
- 布局改为两遍：先按原始字宽计算每个单元的中心位置与深度/缩放，再按 `width * scale` 累计排布；字距随远侧收紧、近侧拉开。
- 整句仍叠加居中 `ScaleTransform(cos(yaw), cos(pitch))` + `SkewTransform`，yaw = `direction * 14° * s + jitter`，符号与方向一致；窗口膨胀 1.25 / 1.15，现有运动留白继续覆盖投影/漂浮/抖动。
- `DepthPose` 去掉未使用的 `PerspectiveDistance`；`LinePose` 增加 `direction` 与轻微随机 yaw 抖动。

## 4. 漂浮与抖动

- `OverlayManager.MotionAllowed` 移除 `_playbackActive` 条件；删除 `SetPlaybackActive` 及引擎调用。
- 抖动由 `DispatcherTimer`（约 30fps）直接更新变换：90–180ms 周期，两个不整除的正弦频率叠加成快速颤动，幅度 `ShakeAmplitude`（0–8）。
- 漂浮晃动模式（`MotionMode`）：
  - `WholeLine`（默认）：整行作为一个整体漂浮、倾斜并快速抖动；字形相对位置不变。
  - `PerCharacter`：整行保持静止，每个字有自己的漂浮周期/相位与快速抖动，逐字独立晃动。
- 漂浮同样由该计时器更新：6–12s 周期、±FloatAmplitude 上下（0–16）、±60% 横移、±0.6° 旋转；默认幅度 6。
- 不使用 Storyboard 驱动环境动画，避免 `Begin/Pause` 在透明置顶小窗上的不可靠行为；暂停/隐藏时停表但保留相位。
- 用户隐藏、全屏隐藏、窗口不可见时停；恢复可见时从原相位继续。

## 4.1 消失动画

- `ExitEffect` 六种：
  - `Fade`：沿用整窗透明度淡出。
  - `Scatter`（默认）：每个字随机方向飞散、轻微旋转、缩小并淡出，带 0–80ms 随机延迟。
  - `FloatUp`：整行向上飘 48px 并淡出。
  - `Shrink`：整行向中心缩到 0.15 并淡出。
  - `ReversePerCharacter`：从最后一个字开始逐字缩小/淡出。
  - `Dust`：每个字向上/向外飘散、缩小并淡出，同时生成 22 个细小白点尘埃，随机方向飘散。
- 逐字类效果不整体淡出窗口，由 `PlayExitAnimation` 返回总时长，`OverlayManager` 用一次性计时器在该时长后关闭窗口；`Fade` 仍走原来的窗口透明度动画。
- 时长沿用 `AnimationConfig.FadeOutMs`（默认 350ms）；逐字反向/尘埃会额外叠加字间延迟。

## 5. 亚克力与小组件

- `Theme.xaml`：`BrushSurfaceAcrylic` 从 `#D9` 降到 `#59`（35% 深色）；回退色保持近不透明；卡片/侧栏仍用现有半透明层保证可读。
- `AcrylicMenuWindow`：成功 tint 从 `#80` 降到 `#59`；失败回退保持 `#E6`。
- 若实机仍完全看不到模糊，设置窗口改走已有的 `SetWindowCompositionAttribute` 分支（代码已具备），不新增依赖。
- 小组件：去掉 `AcrylicBackdrop.Apply`、深色底板、描边与圆角底板；改为 `AllowsTransparency=true` + 透明背景的层叠窗口，只保留封面/按钮/进度。尺寸约 120×32 DIP，封面 26、按钮 22、进度 2px；位置仍锚定通知区域左侧，不覆盖托盘，不抢焦点。

## 6. 配置变更

```text
AnimationConfig:
  DepthStrength   默认 0.8   [0,1]      （原 0.6）
  FloatAmplitude  默认 6     [0,16]     （原 4 / [0,12]）
  ShakeAmplitude  默认 3     [0,8]      （原 1.2 / [0,4]）
  DepthDirection  默认 Random（Random / LeftFarRightNear / RightFarLeftNear）
  MotionMode      默认 WholeLine（WholeLine / PerCharacter）
  ExitEffect      默认 Scatter（Fade / Scatter / FloatUp / Shrink / ReversePerCharacter / Dust）
```

- `Clone()`、`Normalize()`、旧配置回退同步更新。
- 设置页“动效”新增“纵深方向”下拉；滑杆范围/默认值更新。
- 现有 `DepthStrength`/`FloatAmplitude`/`FloatSpeed`/`ShakeAmplitude` 控件名称保留。

## 7. 验收

**自动**

- Core 测试：新默认/夹紧/Clone/旧配置；方向解析；梯度缩放/透明度/偏移的边界值；两遍布局的累计宽度（纯函数）。
- 全解决方案构建 0 错误；发布单文件 exe。

**手动**

1. 设置窗口与右键菜单能透出桌面/壁纸模糊；不是纯黑面板。
2. 歌词可见时持续缓慢漂浮 + 快速抖动；暂停播放仍动；隐藏/全屏时停。
3. 整句明显一侧远、一侧近：远侧字小/暗/字距紧，近侧大/亮/字距松；切换方向设置立即生效。
4. 小组件约 120×32 DIP、无底色，只有封面/按钮/进度；位于托盘左侧，不覆盖通知区域。
5. 125%/150% DPI、TranslucentTB clear、任务栏自动隐藏下正常。

## 8. 方案取舍

- 逐字透视梯度（选中）：文字锐利、实现可控、能明确表达左远右近；没有真实灭点与遮挡。
- 真 3D 平面（Viewport2DVisual3D）：透视最真实，但文字可能软化、实现与性能风险高；用户明确选择 A。
