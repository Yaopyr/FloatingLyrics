using System.Net;

namespace FloatingLyrics.Core.Netease;

public class NeteaseLoginTests
{
    [Fact]
    public async Task QrLogin_Maps801ToWaiting_And803PersistsCookies()
    {
        var store = new MemoryCredentialStore();
        var handler = new StubHandler(
            """{"unikey":"KEY","code":200}""",
            """{"code":801,"message":"等待扫码"}""",
            """{"code":803,"cookie":"MUSIC_U=abc; __csrf=def; Max-Age=1296000"}""");
        using var client = new NeteaseClient(store, handler, TimeSpan.Zero);

        var session = await client.CreateQrLoginAsync(default);
        Assert.NotNull(session);

        var waiting = await client.PollQrLoginAsync(session!, default);
        Assert.Equal(QrLoginState.Waiting, waiting.State);
        Assert.False(client.IsLoggedIn);
        Assert.Equal(0, store.SaveCount);

        var confirmed = await client.PollQrLoginAsync(session!, default);
        Assert.Equal(QrLoginState.Confirmed, confirmed.State);
        Assert.True(client.IsLoggedIn);

        var cookies = store.Load();
        Assert.NotNull(cookies);
        Assert.Equal("abc", cookies!["MUSIC_U"]);
        Assert.Equal("def", cookies["__csrf"]);
        Assert.DoesNotContain("Max-Age", cookies.Keys);
    }

    [Fact]
    public async Task QrLogin_Maps800ToExpired()
    {
        var store = new MemoryCredentialStore();
        var handler = new StubHandler(
            """{"unikey":"KEY","code":200}""",
            """{"code":800,"message":"二维码已过期"}""");
        using var client = new NeteaseClient(store, handler, TimeSpan.Zero);

        var session = await client.CreateQrLoginAsync(default);
        var status = await client.PollQrLoginAsync(session!, default);

        Assert.Equal(QrLoginState.Expired, status.State);
    }

    [Fact]
    public async Task QrLogin_Maps802ToScanned_AndUnknownCodeToFailed()
    {
        var store = new MemoryCredentialStore();
        var handler = new StubHandler(
            """{"unikey":"KEY","code":200}""",
            """{"code":802}""",
            """{"code":502}""");
        using var client = new NeteaseClient(store, handler, TimeSpan.Zero);

        var session = await client.CreateQrLoginAsync(default);
        var scanned = await client.PollQrLoginAsync(session!, default);
        var failed = await client.PollQrLoginAsync(session!, default);

        Assert.Equal(QrLoginState.Scanned, scanned.State);
        Assert.Equal(QrLoginState.Failed, failed.State);
        Assert.False(client.IsLoggedIn);
    }

    [Fact]
    public async Task QrLogin_NetworkError_ReturnsFailed()
    {
        var store = new MemoryCredentialStore();
        using var client = new NeteaseClient(store, StubHandler.NetworkError(), TimeSpan.Zero);

        var session = new QrLoginSession("KEY", "https://music.163.com/login?codekey=KEY");
        var status = await client.PollQrLoginAsync(session, default);

        Assert.Equal(QrLoginState.Failed, status.State);
        Assert.False(client.IsLoggedIn);
    }

    [Fact]
    public async Task CreateQrLogin_PostsToUnikeyEndpoint()
    {
        var store = new MemoryCredentialStore();
        var handler = new StubHandler("""{"unikey":"KEY","code":200}""");
        using var client = new NeteaseClient(store, handler, TimeSpan.Zero);

        var session = await client.CreateQrLoginAsync(default);

        Assert.NotNull(session);
        Assert.Equal("KEY", session!.Key);
        Assert.Equal("https://music.163.com/login?codekey=KEY", session.QrContent);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("music.163.com", request.RequestUri!.Host);
        Assert.Equal("/weapi/login/qrcode/unikey", request.RequestUri.AbsolutePath);
        Assert.Contains("params=", handler.RequestBodies[0]);
        Assert.Contains("encSecKey=", handler.RequestBodies[0]);
    }

    [Fact]
    public async Task CreateQrLogin_SendsBrowserHeaders()
    {
        var store = new MemoryCredentialStore();
        var handler = new StubHandler("""{"unikey":"KEY","code":200}""");
        using var client = new NeteaseClient(store, handler, TimeSpan.Zero);

        await client.CreateQrLoginAsync(default);

        var request = Assert.Single(handler.Requests);
        Assert.Contains("Mozilla/5.0", request.Headers.UserAgent.ToString());
        Assert.Equal(new Uri("https://music.163.com/"), request.Headers.Referrer);
    }

    [Fact]
    public async Task PollQrLogin_PostsToClientLoginEndpoint()
    {
        var store = new MemoryCredentialStore();
        var handler = new StubHandler("""{"code":801}""");
        using var client = new NeteaseClient(store, handler, TimeSpan.Zero);

        await client.PollQrLoginAsync(new QrLoginSession("KEY", "url"), default);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/weapi/login/qrcode/client/login", request.RequestUri!.AbsolutePath);
        Assert.Contains("params=", handler.RequestBodies[0]);
    }

    [Fact]
    public async Task CreateQrLogin_ServerError_ReturnsNull()
    {
        var store = new MemoryCredentialStore();
        var handler = new StubHandler("""{"code":400,"message":"bad request"}""");
        using var client = new NeteaseClient(store, handler, TimeSpan.Zero);

        var session = await client.CreateQrLoginAsync(default);

        Assert.Null(session);
    }

    [Fact]
    public async Task CreateQrLogin_Http500_RetriesThreeTimes_AndReturnsNull()
    {
        var store = new MemoryCredentialStore();
        var handler = new StubHandler();
        handler.Enqueue(HttpStatusCode.InternalServerError, """{"code":500}""", count: 3);
        using var client = new NeteaseClient(store, handler, TimeSpan.Zero);

        var session = await client.CreateQrLoginAsync(default);

        Assert.Null(session);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task PollQrLogin_PersistenceFailure_DoesNotThrow_AndStaysConfirmed()
    {
        var handler = new StubHandler(
            """{"unikey":"KEY","code":200}""",
            """{"code":803,"cookie":"MUSIC_U=abc"}""");
        using var client = new NeteaseClient(new ThrowingCredentialStore(), handler, TimeSpan.Zero);
        var session = await client.CreateQrLoginAsync(default);

        var status = await client.PollQrLoginAsync(session!, default);

        Assert.Equal(QrLoginState.Confirmed, status.State);
        Assert.True(client.IsLoggedIn);
        Assert.Contains("保存", status.Message);
    }

    [Fact]
    public async Task PollQrLogin_PersistenceFailureWithoutLoginCookie_ReturnsFailed()
    {
        var handler = new StubHandler(
            """{"unikey":"KEY","code":200}""",
            """{"code":803,"cookie":"__csrf=def"}""");
        using var client = new NeteaseClient(new ThrowingCredentialStore(), handler, TimeSpan.Zero);
        var session = await client.CreateQrLoginAsync(default);

        var status = await client.PollQrLoginAsync(session!, default);

        Assert.Equal(QrLoginState.Failed, status.State);
        Assert.False(client.IsLoggedIn);
    }

    [Fact]
    public async Task Logout_ClearsCookies()
    {
        var store = new MemoryCredentialStore();
        store.Save(new Dictionary<string, string> { ["MUSIC_U"] = "abc" });
        using var client = new NeteaseClient(store, new StubHandler(), TimeSpan.Zero);
        Assert.True(client.IsLoggedIn);

        await client.LogoutAsync();

        Assert.False(client.IsLoggedIn);
        Assert.Null(store.Load());
        Assert.Equal(1, store.ClearCount);
    }

    [Fact]
    public async Task Logout_WithNoStoredCookies_StillClears()
    {
        var store = new MemoryCredentialStore();
        using var client = new NeteaseClient(store, new StubHandler(), TimeSpan.Zero);
        Assert.False(client.IsLoggedIn);

        await client.LogoutAsync();

        Assert.False(client.IsLoggedIn);
        Assert.Equal(1, store.ClearCount);
    }
}
