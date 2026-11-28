using System.Net;
using System.Text;

namespace FloatingLyrics.Core.Netease;

internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Queue<HttpResponseMessage> _responses = new();
    private readonly bool _throwNetworkError;

    public StubHandler(params string[] jsonResponses)
    {
        foreach (var json in jsonResponses)
        {
            _responses.Enqueue(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }

    private StubHandler(bool throwNetworkError)
    {
        _throwNetworkError = throwNetworkError;
    }

    public static StubHandler NetworkError() => new(throwNetworkError: true);

    public List<HttpRequestMessage> Requests { get; } = new();

    public List<string> RequestBodies { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Requests.Add(request);
        RequestBodies.Add(request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken));

        if (_throwNetworkError)
        {
            throw new HttpRequestException("Simulated network failure.");
        }

        if (_responses.Count == 0)
        {
            throw new InvalidOperationException("No stub response left.");
        }

        return _responses.Dequeue();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            while (_responses.Count > 0)
            {
                _responses.Dequeue().Dispose();
            }
        }

        base.Dispose(disposing);
    }
}

internal sealed class MemoryCredentialStore : ICredentialStore
{
    private Dictionary<string, string>? _cookies;

    public int SaveCount { get; private set; }

    public int ClearCount { get; private set; }

    public IReadOnlyDictionary<string, string>? Load() =>
        _cookies is null ? null : new Dictionary<string, string>(_cookies);

    public void Save(IReadOnlyDictionary<string, string> cookies)
    {
        _cookies = new Dictionary<string, string>(cookies);
        SaveCount++;
    }

    public void Clear()
    {
        _cookies = null;
        ClearCount++;
    }
}
