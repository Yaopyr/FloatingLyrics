# 内存时钟在会话中心合并，采样按 233ms/1.5s/2s 独立循环

歌词引擎与任务栏小组件是 `SmtcSessionHub` 的两个视图，共享同一次捕获。**网易云内存时钟**在 `SmtcSessionHub` 的捕获/仲裁层与 SMTC 样本合并：**内存时钟快照**在**新鲜度窗口**内（年龄 ≤ 2×当前档位采样间隔）即视为有效并胜出，过期才看 SMTC 时间轴（有可用时长退回 SMTC，否则**无进度**）；两者同时有效时取 as-of 时间较新的一方（内存 `SampledAt` 对 SMTC 时间轴 `LastUpdatedTime`，默认值视为最旧），同刻内存优先；内存时钟生效且状态为 1 或 2 时 `IsPlaying` 取内存状态，其他状态或时钟未生效时退回 SMTC。采样只输出瞬时快照，外推仍由引擎与渲染层按 `Position + elapsed` 完成。内存采样由独立循环按 233ms（播放中）/1.5s（暂停）/2s（空闲）执行，SMTC 轮询保持 500ms 不动；空闲时 SMTC 发现网易云开播立即唤醒内存循环，内存样本到达即与最近一次 SMTC 元数据合成 `PlaybackSample` 发给两个视图。**曲目指纹**由 hub 统一产出为 `标题|歌手`（不含时长），引擎与小组件都改用它，时长只做匹配打分与诊断。

**Considered Options**: 把 hub 单循环的间隔改成动态 233ms/1.5s/2s（暂停/空闲时 SMTC 元数据刷新与恢复播放检测也被拖慢）；只给歌词引擎包一层 watcher（任务栏小组件拿不到真实进度，两套规则）；逐拍严格比较采样时间戳（暂停档下内存 1.5s 一拍对 SMTC 500ms 一拍，会在内存与无进度间每拍翻转）。

**Consequences**: 播放样本模型需要能表达「无进度」与时钟来源；内存循环与 SMTC 循环之间需要同步最近元数据与唤醒信号；`LyricEngine.BuildSongKey` 与 `TaskbarWidgetController.BuildTrackKey` 改为使用曲目指纹。
