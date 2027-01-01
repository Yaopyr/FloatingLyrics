using System.Globalization;
using FloatingLyrics.App;
using FloatingLyrics.App.Audio;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Infrastructure.NeteaseMemory;
using FloatingLyrics.App.Playback;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Lyrics.Providers.Netease;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Probe;

// Development diagnostics entry point: not a shipped UI.
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 1;
        }

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        try
        {
            return args[0].ToLowerInvariant() switch
            {
                "smtc" => await RunSmtcAsync(args, cancellation.Token),
                "search" => await RunSearchAsync(args, cancellation.Token),
                "lyric" => await RunLyricAsync(args, cancellation.Token),
                "audio" => await RunAudioAsync(cancellation.Token),
                "netease-memory" => await RunNeteaseMemoryAsync(args, cancellation.Token),
                _ => PrintUnknownCommand(args[0]),
            };
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("已取消。");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"失败: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> RunSmtcAsync(string[] args, CancellationToken cancellationToken)
    {
        var followAnyPlayer = args.Skip(1).Any(argument =>
            string.Equals(argument, "--any", StringComparison.OrdinalIgnoreCase));
        var coverPath = GetOption(args, "--cover");

        var hub = new SmtcSessionHub();
        var watcher = hub.CreateView(followAnyPlayer);
        var missingReported = false;
        var coverHandled = false;

        using var window = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        window.CancelAfter(TimeSpan.FromSeconds(10));

        watcher.SampleReceived += sample =>
        {
            if (sample is null)
            {
                if (!missingReported)
                {
                    missingReported = true;
                    Console.WriteLine(followAnyPlayer ? "未检测到可用的 SMTC 会话" : "未检测到网易云会话");
                }

                return;
            }

            missingReported = false;
            Console.WriteLine(
                $"Title={sample.Title} | Artist={sample.Artist} | "
                + $"Position={FormatTime(sample.Position)} | Duration={FormatTime(sample.Duration)} | "
                + $"IsPlaying={sample.IsPlaying} | SourceId={sample.SourceId} | "
                + $"Prev={sample.Capabilities.CanSkipPrevious} | "
                + $"Pause={sample.Capabilities.CanTogglePlayPause} | "
                + $"Next={sample.Capabilities.CanSkipNext} | "
                + $"Cover={sample.CoverBytes is not null}");

            if (coverPath is null || coverHandled)
            {
                return;
            }

            coverHandled = true;
            try
            {
                if (sample.CoverBytes is { Length: > 0 } cover)
                {
                    File.WriteAllBytes(coverPath, cover);
                    Console.WriteLine($"封面已保存: {coverPath} ({cover.Length} 字节)");
                }
                else
                {
                    Console.WriteLine("封面: 无");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"封面写入失败: {ex.GetType().Name}: {ex.Message}");
            }

            window.Cancel();
        };

        Console.WriteLine(followAnyPlayer
            ? "监听任意播放器 10 秒..."
            : "监听网易云会话 10 秒...");

        try
        {
            await watcher.StartAsync(cancellationToken);

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, window.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The 10-second diagnostics window elapsed or the first sample was handled.
            }

            if (coverPath is not null && !coverHandled)
            {
                Console.WriteLine("10 秒内未获取到采样，未生成封面。");
            }
        }
        finally
        {
            await watcher.DisposeAsync();
            await hub.DisposeAsync();
        }

        Console.WriteLine("监听结束。");
        return 0;
    }

    private static async Task<int> RunSearchAsync(string[] args, CancellationToken cancellationToken)
    {
        var title = GetOption(args, "--title");
        var artist = GetOption(args, "--artist");
        var durationText = GetOption(args, "--duration");

        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(artist))
        {
            Console.WriteLine("用法: search --title <标题> --artist <歌手> --duration <秒>");
            return 1;
        }

        var duration = TimeSpan.Zero;
        if (!string.IsNullOrWhiteSpace(durationText))
        {
            if (!double.TryParse(durationText, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
            {
                Console.WriteLine($"无法解析 --duration: {durationText}");
                return 1;
            }

            duration = TimeSpan.FromSeconds(seconds);
        }

        var query = string.Join(' ', new[] { title, artist }.Where(value => !string.IsNullOrWhiteSpace(value)));
        using var provider = new NeteaseLyricsProvider();

        Console.WriteLine($"搜索: {query}");
        var candidates = await provider.SearchAsync(
            new NowPlayingSong(title ?? string.Empty, artist ?? string.Empty, duration),
            cancellationToken);
        if (candidates.Count == 0)
        {
            Console.WriteLine("没有搜索结果。");
            return 1;
        }

        foreach (var song in candidates)
        {
            Console.WriteLine($"{song.TrackKey}\t{song.Title}\t{song.Artist}\t{FormatTime(song.Duration)}");
        }

        var match = candidates[0];
        Console.WriteLine($"匹配: {match.TrackKey} {match.Title} - {match.Artist}");
        return 0;
    }

    private static async Task<int> RunLyricAsync(string[] args, CancellationToken cancellationToken)
    {
        var idText = GetOption(args, "--id");
        if (!long.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var songId))
        {
            Console.WriteLine("用法: lyric --id <歌曲 ID>");
            return 1;
        }

        AppPaths.EnsureCreated();
        using var provider = new NeteaseLyricsProvider(
            lyricCache: new LyricCacheStore(AppPaths.LyricsDirectory));

        Console.WriteLine($"拉取歌词: {songId}");
        var candidate = new LyricsTrackCandidate(
            songId.ToString(CultureInfo.InvariantCulture),
            string.Empty,
            string.Empty,
            TimeSpan.Zero);
        var payload = await provider.FetchAsync(candidate, cancellationToken);
        if (payload is null)
        {
            Console.WriteLine("没有歌词。");
            return 1;
        }

        PrintLyric("LRC", payload.Lrc);
        PrintLyric("翻译", payload.TranslationLrc);
        PrintLyric("逐字 YRC", payload.WordLyrics);
        return 0;
    }

    private static async Task<int> RunAudioAsync(CancellationToken cancellationToken)
    {
        using var service = new MusicEnergyService();

        try
        {
            service.SetActive(true);
            Console.WriteLine("监听系统声音 10 秒（Ctrl+C 提前退出）...");

            var deadline = Environment.TickCount64 + 10_000;
            while (Environment.TickCount64 < deadline)
            {
                var snapshot = service.Read();
                Console.WriteLine(
                    $"Level={snapshot.Level.ToString("F2", CultureInfo.InvariantCulture)} "
                    + $"Punch={snapshot.Punch.ToString("F2", CultureInfo.InvariantCulture)} "
                    + $"Available={snapshot.IsAudioAvailable}");

                await Task.Delay(100, cancellationToken);
            }

            Console.WriteLine("监听结束。");
            return 0;
        }
        finally
        {
            service.SetActive(false);
        }
    }

    private static async Task<int> RunNeteaseMemoryAsync(string[] args, CancellationToken cancellationToken)
    {
        var secondsOption = GetOption(args, "--seconds");
        TimeSpan? limit = null;
        if (!string.IsNullOrWhiteSpace(secondsOption)
            && int.TryParse(secondsOption, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
        {
            limit = TimeSpan.FromSeconds(seconds);
        }

        int? fixedProcessId = null;
        var pidOption = GetOption(args, "--pid");
        if (!string.IsNullOrWhiteSpace(pidOption)
            && int.TryParse(pidOption, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid))
        {
            fixedProcessId = pid;
        }

        using var session = new NeteaseMemorySession(fixedProcessId);
        Console.WriteLine(fixedProcessId is { } pidValue
            ? $"网易云内存时钟探针（PID {pidValue}，Ctrl+C 退出），逐拍打印原始读数与分类..."
            : "网易云内存时钟探针（Ctrl+C 退出），逐拍打印原始读数与分类...");

        var startedAt = Environment.TickCount64;
        while (!cancellationToken.IsCancellationRequested)
        {
            var result = session.ReadOnce();
            PrintNeteaseMemoryResult(result, session);

            var delay = result.Status switch
            {
                NeteaseMemoryStatus.Hit => session.CurrentCadence,
                NeteaseMemoryStatus.ScanFailed => session.BackoffDelay,
                NeteaseMemoryStatus.AttachFailed => session.BackoffDelay,
                NeteaseMemoryStatus.ThirtyTwoBit => TimeSpan.FromSeconds(2),
                _ => TimeSpan.FromSeconds(1),
            };

            var elapsed = TimeSpan.FromMilliseconds(Environment.TickCount64 - startedAt);
            if (limit is { } && elapsed + delay >= limit)
            {
                break;
            }

            await Task.Delay(delay, cancellationToken);
        }

        Console.WriteLine("探针结束。");
        return 0;
    }

    private static void PrintNeteaseMemoryResult(NeteaseMemoryReadResult result, NeteaseMemorySession session)
    {
        switch (result.Status)
        {
            case NeteaseMemoryStatus.Hit when result.Snapshot is not null:
                var snapshot = result.Snapshot;
                Console.WriteLine(
                    $"[命中] 进度={FormatTime(TimeSpan.FromSeconds(snapshot.PositionSeconds))} "
                    + $"时长={FormatTime(TimeSpan.FromSeconds(snapshot.DurationSeconds))} "
                    + $"状态={StatusLabel(snapshot.Status)} 歌曲id={(string.IsNullOrEmpty(snapshot.SongId) ? "—" : snapshot.SongId)}");
                break;

            case NeteaseMemoryStatus.ThirtyTwoBit:
                Console.WriteLine($"[32 位客户端] {result.Detail}（未读取）");
                break;

            case NeteaseMemoryStatus.ProcessNotFound:
                Console.WriteLine("[未找到进程] 未检测到 cloudmusic 进程");
                break;

            case NeteaseMemoryStatus.AttachFailed:
                Console.WriteLine($"[附加失败] {result.Detail}{ReasonSuffix(result.Reason)}");
                break;

            default:
                Console.WriteLine($"[扫描失败] {result.Detail}{ReasonSuffix(result.Reason)}；退避档位下次重试 {session.BackoffDelay.TotalSeconds:0}s");
                break;
        }
    }

    private static string StatusLabel(int status) => status switch
    {
        1 => "播放",
        2 => "暂停",
        _ => $"其他({status})",
    };

    private static string ReasonSuffix(string? reason) =>
        string.IsNullOrWhiteSpace(reason) ? string.Empty : $" ({reason})";

    private static void PrintLyric(string label, string? lyric)
    {
        Console.WriteLine($"{label}: {(string.IsNullOrWhiteSpace(lyric) ? "无" : $"{lyric.Length} 字符")}");
        if (string.IsNullOrWhiteSpace(lyric))
        {
            return;
        }

        foreach (var line in lyric
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Take(5))
        {
            Console.WriteLine($"  {line.TrimEnd('\r')}");
        }
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var index = 1; index < args.Length - 1; index++)
        {
            if (string.Equals(args[index], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[index + 1];
            }
        }

        return null;
    }

    private static string FormatTime(TimeSpan value) =>
        value.TotalHours >= 1
            ? value.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : value.ToString(@"m\:ss\.fff", CultureInfo.InvariantCulture);

    private static int PrintUnknownCommand(string command)
    {
        Console.WriteLine($"未知命令: {command}");
        PrintUsage();
        return 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("FloatingLyrics 诊断工具");
        Console.WriteLine("  smtc [--any] [--cover <path>]                    监听 SMTC 会话（--cover 在首个采样后保存封面并退出）");
        Console.WriteLine("  search --title <t> --artist <a> --duration <秒>  搜索歌曲并显示匹配结果");
        Console.WriteLine("  lyric --id <id>                                  拉取并显示歌词");
        Console.WriteLine("  audio                                            监听系统声音 10 秒，打印 Level/Punch/Available");
        Console.WriteLine("  netease-memory [--seconds <n>] [--pid <n>]        逐拍打印网易云内存时钟原始读数与分类；--pid 固定目标进程");
    }
}
