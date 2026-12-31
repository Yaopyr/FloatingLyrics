namespace FloatingLyrics.Core.Lyrics.Providers.Netease;

public class WeApiCryptoTests
{
    [Fact]
    public void Encrypt_ReturnsBase64Params_And256HexSecKey()
    {
        var (p, k) = WeApiCrypto.Encrypt("{\"type\":1}", secretKey: "0123456789abcdef");

        Assert.True(Convert.TryFromBase64String(p, new byte[p.Length], out _));
        Assert.Equal(256, k.Length);
        Assert.Matches("^[0-9a-f]{256}$", k);
    }

    [Fact]
    public void Encrypt_MatchesNeteaseCloudMusicApiReferenceVector()
    {
        // Reference values produced by the MIT-licensed NeteaseCloudMusicApi
        // util/crypto.js (weapi) with secretKey "0123456789abcdef".
        var (p, k) = WeApiCrypto.Encrypt("{\"type\":1}", secretKey: "0123456789abcdef");

        Assert.Equal("z5sGBHY0Krelbmok0FPLMuV1dcN70hNN27jD7i+wOqs=", p);
        Assert.Equal(
            "35701388baf89fed412e11269b9c76625d095ecaf17f03fa018abe19ea2d38b949debf242ee39a71ca1f6cda71b1b86a45aa909ee27f7e78e267d34e732f0de948206c3340a788d0003372183e2f753c1f78b66ac23d134ac1fc9b993156520ea826b8aa89a962d4491b4b8d7e08738e1da9b07aa39bf4a7ef0b1c210728cd52",
            k);
    }

    [Fact]
    public void Encrypt_HighBitSecretKey_StillReturns256HexChars()
    {
        // This secret key produces an RSA block whose most significant bit is set,
        // which used to make BigInteger hex formatting emit 257 characters.
        var (_, k) = WeApiCrypto.Encrypt("{\"type\":1}", secretKey: "Q2INboFgD1JYEy8A");

        Assert.Equal(256, k.Length);
        Assert.Equal(
            "af3c85ee1bfd8668468b5d811fe2bc981803dbc73fba54dc2c756db0ad6f43e70bdbf2d9899a1dcc5b0bef9d6bcea6c0100a5fc405fdaaac0f221729856f0139e31a8516675a1cb6a0dca666653c161ef7900606f546b20869952d33b4c4e3eef8d8d94c37f159a094fec9b7ed12aa9d01429186fc0a61471061ecebc56e07f7",
            k);
    }

    [Fact]
    public void Encrypt_WithoutSecretKey_GeneratesValidOutput()
    {
        for (var i = 0; i < 16; i++)
        {
            var (p, k) = WeApiCrypto.Encrypt("{\"key\":\"abc\",\"type\":1}");

            Assert.False(string.IsNullOrEmpty(p));
            Assert.Equal(256, k.Length);
            Assert.Matches("^[0-9a-f]{256}$", k);
        }
    }

    [Fact]
    public void Encrypt_RejectsWrongSecretKeyLength()
    {
        Assert.Throws<ArgumentException>(() => WeApiCrypto.Encrypt("{}", secretKey: "short"));
    }
}
