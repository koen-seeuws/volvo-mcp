using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Authentication;

/// <summary>
/// Adds the headers every Volvo API requires (<c>vcc-api-key</c>, a bearer access token and <c>accept</c>),
/// and reports a token the API answers 401 Unauthorized to as rejected.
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

        var token = await tokenSource.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
            tokenSource.Invalidate(token);
        return response;
    }
}

internal static class VolvoAuthenticationExtensions
{
    /// <summary>
    /// Authenticates the client's requests to the Volvo APIs, and sends a request the API answers 401 Unauthorized
    /// once more, with a refreshed token. Nothing else is retried: commands such as unlock must not run twice.
    /// </summary>
    public static IHttpClientBuilder AddVolvoAuthentication(this IHttpClientBuilder builder)
    {
        builder.AddResilienceHandler("volvo-token-refresh", pipeline => pipeline.AddRetry(new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = 1,
            Delay = TimeSpan.Zero,
            ShouldRetryAfterHeader = false,
            ShouldHandle = args => ValueTask.FromResult(args.Outcome.Result?.StatusCode == HttpStatusCode.Unauthorized),
        }));
        return builder.AddHttpMessageHandler<VolvoAuthenticationHandler>();
    }
}
