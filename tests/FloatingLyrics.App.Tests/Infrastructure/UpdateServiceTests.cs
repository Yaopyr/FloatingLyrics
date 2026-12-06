using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using FloatingLyrics.App.Infrastructure;

namespace FloatingLyrics.App.Tests.Infrastructure;

/// <summary>
/// A check must distinguish "no update" from "throttled" and "failed" so
/// manual checks can report a definite result, while background checks keep
/// their daily throttle and per-tag callback dedupe.
/// </summary>
public sealed class UpdateServiceTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "fl-update-" + Guid.NewGuid().ToString("N"));
    private readonly string _stateFile;

    public UpdateServiceTests()
    {
        Directory.CreateDirectory(_directory);
        _stateFile = Path.Combine(_directory, "update-state.json");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A leaked state file must not fail an otherwise passing test.
        }
    }

    [Fact]
    public async Task CheckAsync_NewerRelease_ReturnsUpdateAvailable()
    {
        using var service = CreateService(new StubHandler(() => ReleaseResponse("v2.4.0")));

        var result = await service.CheckAsync(manual: true);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal("v2.4.0", result.Update?.Tag);
    }

    [Fact]
    public async Task CheckAsync_SameVersion_ReturnsUpToDate()
    {
        using var service = CreateService(new StubHandler(() => ReleaseResponse("v2.3.0")));

        var result = await service.CheckAsync(manual: true);

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
    }

    [Fact]
    public async Task CheckAsync_NotFound_ReturnsUpToDate()
    {
        using var service = CreateService(new StubHandler(() => new HttpResponseMessage(HttpStatusCode.NotFound)));

        var result = await service.CheckAsync(manual: true);

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
    }

    [Fact]
    public async Task CheckAsync_ServerError_ReturnsFailed()
    {
        using var service = CreateService(
            new StubHandler(() => new HttpResponseMessage(HttpStatusCode.InternalServerError)));

        var result = await service.CheckAsync(manual: true);

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public async Task CheckAsync_NetworkError_ReturnsFailed()
    {
        using var service = CreateService(
            new StubHandler(() => throw new HttpRequestException("network down")));

        var result = await service.CheckAsync(manual: true);

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
    }

    [Fact]
    public async Task CheckAsync_Manual_IgnoresDailyThrottle()
    {
        WriteState(DateTimeOffset.UtcNow, lastNotifiedTag: null);
        var handler = new StubHandler(() => ReleaseResponse("v2.4.0"));
        using var service = CreateService(handler);

        var background = await service.CheckAsync();
        Assert.Equal(UpdateCheckStatus.UpToDate, background.Status);
        Assert.Equal(0, handler.Calls);

        var manual = await service.CheckAsync(manual: true);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, manual.Status);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task CheckAsync_Manual_DoesNotInvokeCallback()
    {
        var notifications = 0;
        using var service = CreateService(
            new StubHandler(() => ReleaseResponse("v2.4.0")),
            _ => notifications++);

        var result = await service.CheckAsync(manual: true);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal(0, notifications);
    }

    [Fact]
    public async Task CheckAsync_Background_NotifiesOncePerTag()
    {
        var handler = new StubHandler(() => ReleaseResponse("v2.4.0"));
        var notifications = 0;
        using var service = CreateService(handler, _ => notifications++);

        var first = await service.CheckAsync();
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, first.Status);
        Assert.Equal(1, notifications);

        WriteState(DateTimeOffset.UtcNow.AddDays(-1), lastNotifiedTag: "v2.4.0");
        var second = await service.CheckAsync();

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, second.Status);
        Assert.Equal(2, handler.Calls);
        Assert.Equal(1, notifications);
    }

    [Fact]
    public async Task CheckAsync_ManualWaitsForRunningCheck()
    {
        var handler = new BlockingFirstHandler(() => ReleaseResponse("v2.4.0"));
        using var service = CreateService(handler);

        var background = service.CheckAsync();
        await handler.FirstCallStarted;

        var manual = service.CheckAsync(manual: true);
        handler.ReleaseFirst(ReleaseResponse("v2.4.0"));

        var backgroundResult = await background;
        var manualResult = await manual;

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, backgroundResult.Status);
        Assert.NotEqual(UpdateCheckStatus.Busy, manualResult.Status);
    }

    private UpdateService CreateService(HttpMessageHandler handler, Action<UpdateInfo>? onUpdate = null) =>
        new("2.3.0", _stateFile, onUpdate ?? (_ => { }), handler);

    private static HttpResponseMessage ReleaseResponse(string tag) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            $$"""{"tag_name":"{{tag}}","html_url":"https://github.com/Yaopyr/FloatingLyrics/releases/tag/{{tag}}","name":"{{tag}}"}""",
            Encoding.UTF8,
            "application/json"),
    };

    private void WriteState(DateTimeOffset lastCheckUtc, string? lastNotifiedTag) =>
        File.WriteAllText(
            _stateFile,
            JsonSerializer.Serialize(
                new { lastCheckUtc, lastNotifiedTag, lastCheckedVersion = "2.3.0" },
                new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    private sealed class StubHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(respond());
        }
    }

    /// <summary>Holds the first request open so a second check has to wait for the gate.</summary>
    private sealed class BlockingFirstHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        private readonly TaskCompletionSource<bool> _firstStarted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<HttpResponseMessage> _firstResponse =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        public Task FirstCallStarted => _firstStarted.Task;

        public int Calls => Volatile.Read(ref _calls);

        public void ReleaseFirst(HttpResponseMessage response) => _firstResponse.SetResult(response);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                _firstStarted.TrySetResult(true);
                return await _firstResponse.Task.ConfigureAwait(false);
            }

            return respond();
        }
    }
}
