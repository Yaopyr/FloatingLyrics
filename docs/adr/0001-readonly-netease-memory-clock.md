# 网易云播放进度改用只读进程内存时钟

网易云客户端注册到 SMTC 的会话时间轴恒为 0/0，只依赖 SMTC 的读取方拿不到播放进度与总时长。FloatingLyrics 为**网易云会话**增加**网易云内存时钟**：以 `OpenProcess(PROCESS_VM_READ)` + `ReadProcessMemory` 只读读取 `cloudmusic.dll` 模块内的 AudioPlayer 与 Scheduler 数据，不写内存、不起远程线程、不注入 DLL（也不向 Explorer 注入）；32 位客户端只提示不读取。实现按清洁室方式重写：只把 AOB 特征码字节序列与字段偏移（`+0x50` 歌曲 id、`+0x60` 播放状态、`+0xa8` 总时长、Scheduler 处进度）当互操作事实使用，不复制任何参考实现源码；纯算法放 `FloatingLyrics.Core`，Win32 访问留 `FloatingLyrics.App`。

**Considered Options**: 引导用户安装 BetterNCM + InfLink-rs 插件（零代码但依赖第三方插件）；UIA/MSAA 读进度条（脆弱、最小化不更新）；CDP/Redux（需要改启动方式与注入）；只改进墙钟估算（无法感知拖动与切歌）。

**Consequences**: README、官网隐私说明与 `AboutInfo.PrivacyNotice()` 必须如实披露以只读方式读取网易云客户端进程内存；客户端更新可能让特征码失效，失效时按退避阶梯重试并降级。
