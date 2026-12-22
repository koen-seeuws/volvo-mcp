using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Volvo.MCP.Authentication;

namespace Volvo.MCP.Core.Tests;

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
        var response = respond(sent);
        response.RequestMessage = request; // as a real handler does
        return response;
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

/// <summary>A token source that hands out a fixed sequence of tokens, moving on when one is rejected.</summary>
internal sealed class FakeTokenSource(params string[] tokens) : IVolvoTokenSource
{
    private int _index;

    public List<string> Invalidated { get; } = [];

    public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default) => _index < tokens.Length
        ? Task.FromResult(tokens[_index])
        : throw new VolvoAuthenticationException("No token left.");

    public void Invalidate(string rejectedToken)
    {
        Invalidated.Add(rejectedToken);
        _index++;
    }
}

/// <summary>A signed-in user, with or without a default vehicle.</summary>
internal sealed class FakeUserContext(string? defaultVin) : IVolvoUserContext
{
    public string UserId => "user-1";

    public string? DefaultVin => defaultVin;
}
