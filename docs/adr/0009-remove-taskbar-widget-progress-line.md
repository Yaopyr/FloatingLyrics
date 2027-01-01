# 移除任务栏小组件进度线

任务栏小组件此前在胶囊底部绘制一条只读进度线，由控制器里的 `PlaybackClock` 每 250 ms 插值刷新。现整体删除：小组件只保留封面与上一曲/播放暂停/下一曲三个按钮；`TaskbarWidgetState` 去掉位置、时长与进度能力字段，小组件控制器不再持有播放时钟，250 ms 定时器只负责任务栏定位、自动隐藏与重定位。

**Considered Options**: 只删视觉进度线而保留播放时钟插值（留下只为进度存在的状态与计算）；保留一条不插值的静态进度线（既无实时性又占位）。

**Consequences**: `TaskbarWidgetWindow.xaml` 去掉 `ProgressTrack`/`ProgressFill`，`Apply` 不再计算进度；`TaskbarWidgetState` 删除 `Position`、`Duration`、`HasProgress`；安全无进度模式不再涉及小组件；README 中「只读进度」的小组件描述同步删除。
