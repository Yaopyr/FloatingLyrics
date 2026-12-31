using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace FloatingLyrics.Core.Lyrics.Providers.Netease;

/// <summary>
/// Encrypts NetEase weapi request payloads.
/// The AES keys, IV, RSA public key and algorithm follow the MIT-licensed
/// NeteaseCloudMusicApi project: https://github.com/Binaryify/NeteaseCloudMusicApi (util/crypto.js).
/// The RSA step is raw modular exponentiation, matching the reference's forge "NONE" padding.
/// </summary>
public static class WeApiCrypto
{
    private const string PresetKey = "0CoJUm6Qyw8W8jud";
    private const string Iv = "0102030405060708";
    private const string Base62 = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
    private const int SecretKeyLength = 16;
    private const int RsaByteLength = 128;

    private const string PublicKeyPem = """
        -----BEGIN PUBLIC KEY-----
        MIGfMA0GCSqGSIb3DQEBAQUAA4GNADCBiQKBgQDgtQn2JZ34ZC28NWYpAUd98iZ37BUrX/aKzmFbt7clFSs6sXqHauqKWqdtLkF2KexO40H1YTX8z2lSgBBOAxLsvaklV8k4cBFK9snQXE9/DDaFt6Rr7iVZMldczhC0JNgTz+SHXT6CBHuX3e9SdB1Ua44oncaTWz7OBGLbCiK45wIDAQAB
        -----END PUBLIC KEY-----
        """;

    public static (string Params, string EncSecKey) Encrypt(string jsonPayload, string? secretKey = null)
    {
        ArgumentNullException.ThrowIfNull(jsonPayload);

        var key = secretKey ?? CreateSecretKey();
        if (Encoding.UTF8.GetByteCount(key) != SecretKeyLength)
        {
            throw new ArgumentException("Secret key must be 16 bytes long.", nameof(secretKey));
        }

        var firstPass = AesEncrypt(jsonPayload, PresetKey);
        var parameters = AesEncrypt(firstPass, key);
        var encSecKey = RsaEncrypt(Reverse(key));
        return (parameters, encSecKey);
    }

    private static string AesEncrypt(string plainText, string key)
    {
        using var aes = Aes.Create();
        aes.KeySize = 128;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = Encoding.UTF8.GetBytes(key);
        aes.IV = Encoding.UTF8.GetBytes(Iv);

        using var encryptor = aes.CreateEncryptor();
        var plainBytes = Encoding.UTF8.GetBytes(plainText);
        var cipherBytes = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);
        return Convert.ToBase64String(cipherBytes);
    }

    private static string RsaEncrypt(string text)
    {
        var message = new BigInteger(Encoding.UTF8.GetBytes(text), isUnsigned: true, isBigEndian: true);

        using var rsa = RSA.Create();
        rsa.ImportFromPem(PublicKeyPem);
        var publicParameters = rsa.ExportParameters(includePrivateParameters: false);
        var modulus = new BigInteger(publicParameters.Modulus!, isUnsigned: true, isBigEndian: true);
        var exponent = new BigInteger(publicParameters.Exponent!, isUnsigned: true, isBigEndian: true);

        var encrypted = BigInteger.ModPow(message, exponent, modulus);

        // BigInteger hex formatting can add a leading zero for the sign; format the
        // fixed-width big-endian payload instead so the result is always 256 hex chars.
        var encryptedBytes = encrypted.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (encryptedBytes.Length < RsaByteLength)
        {
            var padded = new byte[RsaByteLength];
            Buffer.BlockCopy(encryptedBytes, 0, padded, RsaByteLength - encryptedBytes.Length, encryptedBytes.Length);
            encryptedBytes = padded;
        }

        return Convert.ToHexString(encryptedBytes).ToLowerInvariant();
    }

    private static string CreateSecretKey()
    {
        var chars = new char[SecretKeyLength];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = Base62[RandomNumberGenerator.GetInt32(Base62.Length)];
        }

        return new string(chars);
    }

    private static string Reverse(string value)
    {
        var chars = value.ToCharArray();
        Array.Reverse(chars);
        return new string(chars);
    }
}
