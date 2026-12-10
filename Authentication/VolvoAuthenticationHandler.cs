using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Options;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Authentication;

/// <summary>
/// Adds the headers every Volvo API requires (<c>vcc-api-key</c>, a bearer access token and
/// <c>accept</c>) and retries once with a refreshed token when the API answers 401 Unauthorized.
/// </summary>
internal sealed class VolvoAuthenticationHandler(
    IVolvoTokenSource tokenSource,
    IOptions<VolvoOptions> options) : DelegatingHandler
{
    private const string ApiKeyHeader = "vcc-api-key";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var apiKey = options.Value.ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new VolvoAuthenticationException("No Volvo API key is configured. Set Volvo:ApiKey to your application's VCC API key.");

        request.Headers.Remove(ApiKeyHeader);
        request.Headers.Add(ApiKeyHeader, apiKey);
        if (request.Headers.Accept.Count == 0)
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        // Buffer the body so the request can be sent a second time after a token refresh.
        if (request.Content is not null)
            await request.Content.LoadIntoBufferAsync(cancellationToken).ConfigureAwait(false);

        var token = await tokenSource.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode != HttpStatusCode.Unauthorized || !tokenSource.Invalidate(token))
            return response;

        response.Dispose();

        using var retry = await CloneAsync(request, cancellationToken).ConfigureAwait(false);
        retry.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", await tokenSource.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false));
        return await base.SendAsync(retry, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<HttpRequestMessage> CloneAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var clone = new HttpRequestMessage(request.Method, request.RequestUri) { Version = request.Version };
        foreach (var header in request.Headers)
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);

        if (request.Content is not null)
        {
            var body = await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            clone.Content = new ByteArrayContent(body);
            foreach (var header in request.Content.Headers)
                clone.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        return clone;
    }
}
