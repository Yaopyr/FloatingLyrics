using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Lyrics.Providers.Local;

/// <summary>
/// Local lyric file provider. It scans the top level of a local directory for
/// <c>.lrc</c>/<c>.yrc</c>/<c>.krc</c> files and matches the normalized file
/// name against the now-playing title (and artist when present). On equal
/// match strength, word-timed files (<c>.yrc</c>/<c>.krc</c>) outrank plain
/// <c>.lrc</c>. Files are read directly on every fetch; nothing is cached, so
/// editing a file on disk is picked up on the next lookup. Missing directories,
/// unreadable files and undecodable content degrade to no result instead of
/// throwing.
/// </summary>
public sealed class LocalLyricsProvider : ILyricsProvider
{
    private static readonly char[] NameSeparators = ['-', '—', '–', '_'];

    private static readonly Regex KrcTimedLinePattern = new(
        @"^\[\d+,\d+\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly string _directory;

    public LocalLyricsProvider(string directory)
    {
        _directory = directory;
    }

    public string Id => LyricsProviderIds.Local;

    public string DisplayName => "本地歌词";

    public LyricsCapabilities Capabilities =>
        LyricsCapabilities.LineTimed | LyricsCapabilities.WordTimed | LyricsCapabilities.Local;

    public Task<IReadOnlyList<LyricsTrackCandidate>> SearchAsync(
        NowPlayingSong song,
        CancellationToken cancellationToken)
    {
        string[] files;
        try
        {
            if (!Directory.Exists(_directory))
            {
                return Task.FromResult<IReadOnlyList<LyricsTrackCandidate>>([]);
            }

            files = Directory.GetFiles(_directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Local lyrics scan failed: {ex.GetType().Name}: {ex.Message}");
            return Task.FromResult<IReadOnlyList<LyricsTrackCandidate>>([]);
        }

        var matches = new List<FileMatch>();
        foreach (var file in files)
        {
            var extension = Path.GetExtension(file);
            var isWord = IsWordExtension(extension);
            if (!isWord && !extension.Equals(".lrc", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var baseName = Path.GetFileNameWithoutExtension(file);
            if (!TryMatch(baseName, song, out var score, out var title, out var artist))
            {
                continue;
            }

            matches.Add(new FileMatch(file, score, isWord, title, artist));
        }

        // Strongest match first; word-timed outranks plain LRC on equal score;
        // file name breaks ties deterministically.
        var ordered = matches
            .OrderByDescending(match => match.Score)
            .ThenByDescending(match => match.IsWordTimed)
            .ThenBy(match => Path.GetFileName(match.Path), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var candidates = ordered
            .Select(match => new LyricsTrackCandidate(match.Path, match.Title, match.Artist, TimeSpan.Zero))
            .ToList();

        return Task.FromResult<IReadOnlyList<LyricsTrackCandidate>>(candidates);
    }

    public Task<LyricPayload?> FetchAsync(
        LyricsTrackCandidate track,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(track.TrackKey))
            {
                return Task.FromResult<LyricPayload?>(null);
            }

            var text = File.ReadAllText(track.TrackKey, Encoding.UTF8);
            var extension = Path.GetExtension(track.TrackKey).ToLowerInvariant();

            LyricPayload? payload = extension switch
            {
                ".lrc" => new LyricPayload(text, null, null, WordFormat.Yrc),
                ".yrc" => BuildWordPayload(text, WordFormat.Yrc, YrcParser.TryParse(text)),
                ".krc" => BuildKrcPayload(text),
                _ => null,
            };

            return Task.FromResult(payload);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Local lyric read failed: {ex.GetType().Name}: {ex.Message}");
            return Task.FromResult<LyricPayload?>(null);
        }
    }

    private static bool IsWordExtension(string extension) =>
        extension.Equals(".yrc", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".krc", StringComparison.OrdinalIgnoreCase);

    private static bool TryMatch(
        string baseName,
        NowPlayingSong song,
        out int score,
        out string title,
        out string artist)
    {
        var (fileTitle, fileArtist) = SplitName(baseName);
        var songTitle = Normalize(song.Title);
        var songArtist = Normalize(song.Artist);

        var titleMatches = fileTitle.Equals(songTitle, StringComparison.OrdinalIgnoreCase);
        var artistMatches = fileArtist.Length > 0
            && fileArtist.Equals(songArtist, StringComparison.OrdinalIgnoreCase);
        var artistAbsent = fileArtist.Length == 0;

        if (titleMatches && artistMatches)
        {
            score = 100;
        }
        else if (titleMatches && (artistAbsent || artistMatches))
        {
            score = 80;
        }
        else if (songTitle.Length > 0
            && (fileTitle.Contains(songTitle, StringComparison.OrdinalIgnoreCase)
                || songTitle.Contains(fileTitle, StringComparison.OrdinalIgnoreCase)))
        {
            score = 50;
        }
        else
        {
            score = 0;
        }

        title = fileTitle;
        artist = fileArtist;
        return score >= 50;
    }

    private static (string Title, string Artist) SplitName(string baseName)
    {
        var separatorIndex = baseName.IndexOfAny(NameSeparators);
        if (separatorIndex < 0)
        {
            return (Normalize(baseName), string.Empty);
        }

        var title = Normalize(baseName[..separatorIndex]);
        var artist = Normalize(baseName[(separatorIndex + 1)..]);
        return (title, artist);
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var replaced = string.Create(value.Length, value, (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                span[i] = NameSeparators.Contains(source[i]) ? ' ' : source[i];
            }
        });

        return Regex.Replace(replaced.Trim(), @"\s+", " ").ToLowerInvariant();
    }

    private static LyricPayload? BuildWordPayload(
        string text,
        WordFormat format,
        IReadOnlyList<YrcLine>? lines)
    {
        if (lines is null || lines.Count == 0)
        {
            return null;
        }

        return new LyricPayload(DeriveLrc(lines), null, text, format);
    }

    private static LyricPayload? BuildKrcPayload(string raw)
    {
        var plainText = IsPlaintextKrc(raw) ? raw : KrcCodec.Decrypt(raw);
        if (string.IsNullOrWhiteSpace(plainText))
        {
            return null;
        }

        var lines = KrcParser.TryParse(plainText);
        if (lines is null || lines.Count == 0)
        {
            return null;
        }

        return new LyricPayload(DeriveLrc(lines), null, plainText, WordFormat.Krc);
    }

    /// <summary>
    /// A plaintext KRC document starts with a metadata entry (<c>[ti:…]</c>,
    /// <c>[ar:…]</c>, …) or a timed line (<c>[start,duration]&lt;…&gt;…</c>);
    /// an encrypted file is a base64 blob that starts with a non-bracket
    /// character.
    /// </summary>
    private static bool IsPlaintextKrc(string text)
    {
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line[0] != '[')
            {
                return false;
            }

            return KrcTimedLinePattern.IsMatch(line) || line.Contains(':');
        }

        return false;
    }

    private static string DeriveLrc(IReadOnlyList<YrcLine> lines)
    {
        var builder = new StringBuilder();
        foreach (var line in lines.OrderBy(entry => entry.Start))
        {
            var minutes = (int)line.Start.TotalMinutes;
            var seconds = line.Start.Seconds;
            var hundredths = line.Start.Milliseconds / 10;
            builder
                .Append($"[{minutes:00}:{seconds:00}.{hundredths:00}] {line.Text}")
                .Append('\n');
        }

        return builder.ToString();
    }

    private sealed record FileMatch(string Path, int Score, bool IsWordTimed, string Title, string Artist);
}
