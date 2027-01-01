using System.Net;
using System.Text;

namespace FloatingLyrics.Core.Lyrics.Providers.Lrclib;

internal sealed class LrclibStubHandler : HttpMessageHandler
{
    private readonly Queue<HttpResponseMessage> _responses = new();
    private readonly bool _throwNetworkError;

    public LrclibStubHandler(params string[] jsonResponses)
    {
        foreach (var json in jsonResponses)
        {
            Enqueue(HttpStatusCode.OK, json);
        }
    }

    private LrclibStubHandler(bool throwNetworkError)
    {
        _throwNetworkError = throwNetworkError;
    }

    public static LrclibStubHandler NetworkError() => new(throwNetworkError: true);

    public List<HttpRequestMessage> Requests { get; } = new();

    public void Enqueue(HttpStatusCode statusCode, string jsonBody) =>
        _responses.Enqueue(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json"),
        });

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Requests.Add(request);

        if (_throwNetworkError)
        {
            throw new HttpRequestException("Simulated network failure.");
        }

        if (_responses.Count == 0)
        {
            throw new InvalidOperationException("No stub response left.");
        }

        return Task.FromResult(_responses.Dequeue());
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
