using System.Globalization;
using FloatingLyrics.App;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Playback;
using FloatingLyrics.Core.Matching;
using FloatingLyrics.Core.Netease;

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
                "login" => await RunLoginAsync(cancellation.Token),
                "search" => await RunSearchAsync(args, cancellation.Token),
                "lyric" => await RunLyricAsync(args, cancellation.Token),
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

        var watcher = new SmtcPlaybackWatcher(followAnyPlayer);
        var missingReported = false;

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
                + $"IsPlaying={sample.IsPlaying} | SourceId={sample.SourceId}");
        };

        Console.WriteLine(followAnyPlayer
            ? "监听任意播放器 10 秒..."
            : "监听网易云会话 10 秒...");

        try
        {
            await watcher.StartAsync(cancellationToken);

            using var window = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            window.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, window.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The 10-second diagnostics window elapsed.
            }
        }
        finally
        {
            await watcher.DisposeAsync();
        }

        Console.WriteLine("监听结束。");
        return 0;
    }

    private static async Task<int> RunLoginAsync(CancellationToken cancellationToken)
    {
        AppPaths.EnsureCreated();
        var store = new DpapiCredentialStore(AppPaths.AuthFile);
        using var client = new NeteaseClient(store);

        if (client.IsLoggedIn)
        {
            Console.WriteLine($"已使用本地凭据登录: {AppPaths.AuthFile}");
            return 0;
        }

        var session = await client.CreateQrLoginAsync(cancellationToken);
        if (session is null)
        {
            Console.WriteLine("无法获取登录二维码（网络或接口异常）。");
            return 1;
        }

        Console.WriteLine("请用网易云音乐 App 扫码登录：");
        Console.WriteLine(session.QrContent);
        Console.WriteLine("等待扫码...");

        while (true)
        {
            var status = await client.PollQrLoginAsync(session, cancellationToken);
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {status.State}: {status.Message}");

            switch (status.State)
            {
                case QrLoginState.Confirmed:
                    Console.WriteLine($"登录成功，凭据已保存: {AppPaths.AuthFile}");
                    return 0;
                case QrLoginState.Expired:
                case QrLoginState.Failed:
                    Console.WriteLine("登录未完成。");
                    return 1;
            }

            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        }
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
        AppPaths.EnsureCreated();
        var store = new DpapiCredentialStore(AppPaths.AuthFile);
        using var client = new NeteaseClient(store);

        Console.WriteLine($"搜索: {query}");
        var songs = await client.SearchAsync(query, cancellationToken);
        if (songs.Count == 0)
        {
            Console.WriteLine("没有搜索结果。");
            return 1;
        }

        foreach (var song in songs)
        {
            Console.WriteLine($"{song.Id}\t{song.Title}\t{song.Artist}\t{FormatTime(song.Duration)}");
        }

        var match = SongMatcher.Match(
            new NowPlayingSong(title ?? string.Empty, artist ?? string.Empty, duration),
            songs);
        Console.WriteLine(match is null
            ? "匹配: 无"
            : $"匹配: {match.Id} {match.Title} - {match.Artist}");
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
        var store = new DpapiCredentialStore(AppPaths.AuthFile);
        using var client = new NeteaseClient(
            store,
            lyricCache: new LyricCacheStore(AppPaths.LyricsDirectory));

        Console.WriteLine($"拉取歌词: {songId}");
        var payload = await client.GetLyricsAsync(songId, cancellationToken);
        if (payload is null)
        {
            Console.WriteLine("没有歌词。");
            return 1;
        }

        PrintLyric("LRC", payload.Lrc);
        PrintLyric("翻译", payload.TranslationLrc);
        PrintLyric("逐字 YRC", payload.Yrc);
        return 0;
    }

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
        Console.WriteLine("  smtc [--any]                                     监听 SMTC 会话 10 秒（--any 监听任意播放器）");
        Console.WriteLine("  login                                            二维码登录网易云音乐");
        Console.WriteLine("  search --title <t> --artist <a> --duration <秒>  搜索歌曲并显示匹配结果");
        Console.WriteLine("  lyric --id <id>                                  拉取并显示歌词");
    }
}
