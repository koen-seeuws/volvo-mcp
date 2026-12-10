using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Options;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Tests;

public sealed class VolvoAuthenticationHandlerTests
{
    private const string Url = "https://api.example.test/energy/v2/vehicles/VIN/state";

    [Fact]
    public async Task Adds_the_api_key_bearer_token_and_accept_headers()
    {
        var inner = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = Create(new FakeTokenSource(canReplace: false, "token-1"), inner);

        using var response = await client.GetAsync(Url);

        var request = Assert.Single(inner.Requests);
        Assert.Equal("Bearer token-1", request.Authorization?.ToString());
        Assert.Equal("api-key", Assert.Single(request.Headers.GetValues("vcc-api-key")));
        Assert.Equal("application/json", Assert.Single(request.Headers.Accept).MediaType);
    }

    [Fact]
    public async Task Keeps_an_accept_header_the_caller_set()
    {
        var inner = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = Create(new FakeTokenSource(canReplace: false, "token-1"), inner);
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.volvocars.api.energy.vehicledata.v2+json"));

        using var response = await client.SendAsync(request);

        Assert.Equal("application/vnd.volvocars.api.energy.vehicledata.v2+json", Assert.Single(inner.Requests[0].Headers.Accept).MediaType);
    }

    [Fact]
    public async Task Throws_when_no_api_key_is_configured()
    {
        var inner = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = Create(new FakeTokenSource(canReplace: false, "token-1"), inner, apiKey: null);

        await Assert.ThrowsAsync<VolvoAuthenticationException>(() => client.GetAsync(Url));
        Assert.Empty(inner.Requests);
    }

    [Fact]
    public async Task Retries_once_with_a_new_token_when_the_api_answers_401()
    {
        var inner = new StubHttpMessageHandler(sent => new HttpResponseMessage(
            sent.Authorization?.Parameter == "token-1" ? HttpStatusCode.Unauthorized : HttpStatusCode.OK));
        var tokens = new FakeTokenSource(canReplace: true, "token-1", "token-2");
        using var client = Create(tokens, inner);

        using var response = await client.PostAsync(Url, new StringContent("""{"command":"lock"}"""));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["token-1"], tokens.Invalidated);
        Assert.Collection(inner.Requests,
            first => Assert.Equal("token-1", first.Authorization?.Parameter),
            retry =>
            {
                Assert.Equal("token-2", retry.Authorization?.Parameter);
                Assert.Equal("""{"command":"lock"}""", retry.Body);
                Assert.Equal("api-key", Assert.Single(retry.Headers.GetValues("vcc-api-key")));
            });
    }

    [Fact]
    public async Task Does_not_retry_when_the_token_cannot_be_replaced()
    {
        var inner = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var tokens = new FakeTokenSource(canReplace: false, "token-1");
        using var client = Create(tokens, inner);

        using var response = await client.GetAsync(Url);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Single(inner.Requests);
        Assert.Equal(["token-1"], tokens.Invalidated);
    }

    [Fact]
    public async Task Does_not_retry_more_than_once()
    {
        var inner = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        using var client = Create(new FakeTokenSource(canReplace: true, "token-1", "token-2", "token-3"), inner);

        using var response = await client.GetAsync(Url);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(2, inner.Requests.Count);
    }

    private static HttpClient Create(IVolvoTokenSource tokens, HttpMessageHandler inner, string? apiKey = "api-key") =>
        new(new VolvoAuthenticationHandler(tokens, Options.Create(new VolvoOptions { ApiKey = apiKey })) { InnerHandler = inner });
}
