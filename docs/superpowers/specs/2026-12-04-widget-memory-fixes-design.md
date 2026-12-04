# 2026-12-04 小组件闪烁、内存增长与封面点击修复设计

## 背景与证据

1. **内存随播放时间增长**：运行中的 v1.5.1 进程托管堆仅 13.8 MB，但私有内存约 150 MB（验收线 100 MB）。
   实测每换一句歌词 GDI 对象增加 30~40 个，旧句窗口只释放约 3 个，只有 GC 终结器批处理时才批量回落。
   `GlyphBitmapCache` 长期持有 WPF `RenderTargetBitmap`：托管对象很小、GC 不急于回收，但每个 RTB 都挂着原生位图/字体资源；
   用户配置为整句随机字号（`fontSizeVariation=0.2` / `wholeLine`），每句都要重烘全部字形，淘汰的 RTB 在 gen2 滞留，原生内存持续上涨。
2. **小组件短暂消失**：实测把任务栏抬到最上层后，任务栏会盖住小组件约 120~185 ms，直到 250 ms 的
   `SetWindowPos(HWND_TOPMOST)` 复位才恢复。用户反馈的“随机消失后自己回来”“点任务栏后短暂消失”与此一致。
3. **点击封面偶尔打不开网易云**：
   - 分层窗口（AllowsTransparency）按像素透明度做命中测试：只有不透明像素接收鼠标。实测小组件按钮空隙、
     无封面时的占位符 ♪ 区域命中到 `Shell_TrayWnd`，点击直接落到任务栏，应用根本没收到点击（日志也没有记录）。
   - 收到点击时，`NeteaseLauncher` 只调用 `ShowWindow` + `SetForegroundWindow`。小组件是 `WS_EX_NOACTIVATE`
     窗口，后台进程的前台权可能被系统拒绝，网易云被恢复到其他窗口后面，用户看起来“没反应”（日志却显示 restored）。

## 目标

- 播放 10 分钟后私有内存回到 ≤100 MB，且不再随播放时长缓慢上涨。
- 小组件在任务栏被激活/抬升时不再出现可见的消失闪烁。
- 小组件整块区域（封面、按钮、间隙）都可点击；点击封面能把网易云真正带到前台。

## 非目标

- 不改变小组件外观、位置、尺寸和现有交互语义。
- 不改变全屏时隐藏小组件的策略。
- 不新增设置项或高级参数。

## 方案

### 1. 字形缓存改存原始像素（用户已选）

- 新增 `GlyphBitmap`（`byte[] Pixels` 预乘 BGRA、`PixelWidth/PixelHeight`、`Width/Height` DIP）。
- `GlyphBitmapCache.Get` 返回 `GlyphBitmap`；烘焙仍用 `RenderTargetBitmap`，但渲染后立刻 `CopyPixels` 到
  `byte[]` 并丢弃 RTB。缓存预算按 `Pixels.Length` 计算，内存对 GC 可见（大数组进入 LOH，天然推动 gen2 回收）。
- `LineLayoutPlan` / `LineLayoutBuilder` / `LineCompositor` / `OverlayManager.Fading` 改用 `GlyphBitmap`；
  `LineCompositor` 删除按 `BitmapSource` 复制像素的 `_bitmaps` 字典，直接读缓存像素。
- 同步更新相关测试。

### 2. 小组件顶层级快速复位

- `TaskbarWidgetController` 保留 250 ms 状态定时器；新增独立的轻量顶层级定时器（约 16 ms），
  只在窗口可见时调用 `TaskbarWidgetWindow.BringToTop()`（`SetWindowPos(HWND_TOPMOST, SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE)`）。
- 任务栏抬升后最多 1 帧即可把小组件压回其上方，肉眼不可见。

### 3. 整块可点击 + 网易云前台激活

- `TaskbarWidgetWindow.xaml` 的 `RootBorder.Background` 由 `Transparent` 改为 `#04000000`：
  alpha=4 在全不透明时仍肉眼不可见，整个 84×26 区域都能接收鼠标，封面缺失/按钮间隙不再穿透。
  之所以不用更小的 alpha=1：无播放状态会把 `RootBorder.Opacity` 调到 0.4，4 × 0.4 = 1.6
  取整后仍 ≥1，分层窗口在变暗时也保持整块可点击，而 alpha=1 会被量化为 0 导致点击穿透。
- `NeteaseLauncher.TryActivateRunning` 复用设置窗口的前台方案：`AttachThreadInput` 到当前前台线程后
  `ShowWindow` + topmost/非 topmost 脉冲 + `BringWindowToTop` + `SetForegroundWindow`，最后解除 attach。
  不把网易云永久设为 topmost。
- 验收阶段补充的 NetEase 扩展：
  - 3.x 客户端收起到托盘时可能没有任何顶层窗口，此时通过 `orpheus://` 协议唤起 UI，再按上面的前台方案激活；
    协议窗口可能需数秒出现，因此轮询约 6 秒。
  - 窗口选择改为跨全部 cloudmusic 进程的两轮：优先 `OrpheusBrowserHost`（隐藏也可），否则只接受可见且
    尺寸非零的兜底窗口，并排除 `MiniPlayer`/`DesktopLyrics`/`IME`/`MSCTFIME UI`，避免误选 GPU/渲染进程的
    0×0 或消息窗口。
  - `App.OpenNeteaseAsync` 增加 in-flight 守卫，避免连续点击叠加多次协议启动。

## 验证

- `dotnet build -c Release`、`dotnet test` 全绿。
- 采样脚本复测 GDI：换句不再净增 30+；10 分钟 `tools/measure-memory.ps1` 私有内存 ≤100 MB。
- 手工/探针：`WindowFromPoint` 在封面、按钮、间隙均返回小组件窗口；抬升任务栏后 1 帧内小组件保持在上层。
- 手工：有/无封面点击都能拉起网易云到前台；Chrome 前台时点击也能切过去。
