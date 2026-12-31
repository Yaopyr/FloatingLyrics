using System.IO.Compression;
using System.Text;

namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Decodes the anonymous KuGou KRC lyric payload: base64 → verify the 4-byte
/// <c>krc1</c> magic → strip it → cycle the 16-byte XOR key over the body →
/// zlib inflate → UTF-8 text. Any malformed stage (bad base64, wrong magic,
/// un-inflatable body) resolves to null so the provider can fall back to the
/// line-level LRC instead of throwing. Pure function, no HTTP dependency.
/// </summary>
public static class KrcCodec
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("krc1");

    private static readonly byte[] XorKey =
    [
        64, 71, 97, 119, 94, 50, 116, 71, 81, 54, 49, 45, 206, 210, 110, 105,
    ];

    public static string? Decrypt(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
        {
            return null;
        }

        byte[] raw;
        try
        {
            raw = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }

        if (raw.Length < Magic.Length || !raw.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            return null;
        }

        var body = raw[Magic.Length..];
        for (var i = 0; i < body.Length; i++)
        {
            body[i] ^= XorKey[i & (XorKey.Length - 1)];
        }

        try
        {
            using var input = new MemoryStream(body);
            using var inflater = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            inflater.CopyTo(output);

            var text = Encoding.UTF8.GetString(output.ToArray());
            if (text.Length > 0 && text[0] == '\uFEFF')
            {
                text = text[1..];
            }

            return text;
        }
        catch (InvalidDataException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
