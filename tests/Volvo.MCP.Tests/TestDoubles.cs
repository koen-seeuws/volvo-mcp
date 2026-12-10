using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Volvo.MCP.Authentication;

namespace Volvo.MCP.Tests;

/// <summary>A request as it was sent, captured before the caller disposes it.</summary>
internal sealed record SentRequest(
    HttpMethod Method,
    Uri? Uri,
    AuthenticationHeaderValue? Authorization,
    HttpRequestHeaders Headers,
    string? Body);

/// <summary>Answers requests with a callback and records what was sent.</summary>
internal sealed class StubHttpMessageHandler(Func<SentRequest, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<SentRequest> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var sent = new SentRequest(request.Method, request.RequestUri, request.Headers.Authorization, request.Headers, body);
        Requests.Add(sent);
        return respond(sent);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

/// <summary>Hands out clients that all send through the same handler.</summary>
internal sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
}

/// <summary>A token source that hands out a fixed sequence of tokens.</summary>
internal sealed class FakeTokenSource(bool canReplace, params string[] tokens) : IVolvoTokenSource
{
    private int _index;

    public List<string> Invalidated { get; } = [];

    public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(tokens[Math.Min(_index, tokens.Length - 1)]);

    public bool Invalidate(string rejectedToken)
    {
        Invalidated.Add(rejectedToken);
        if (canReplace)
            _index++;
        return canReplace;
    }
}
