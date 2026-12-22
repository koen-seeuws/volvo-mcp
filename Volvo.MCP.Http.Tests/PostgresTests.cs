using System.Net;

namespace Volvo.MCP.Http.Tests;

/// <summary>Several servers on one PostgreSQL database, behind a load balancer that sends each request to the next one.</summary>
public sealed class PostgresTests(PostgresServer postgres) : IClassFixture<PostgresServer>, IAsyncLifetime
{
    private static readonly object Location = new { name = "get_vehicle_location", arguments = new { vin = "VIN1" } };

    private HttpServerHarness _servers = null!;

    private IEnumerable<string> RefreshTokensSent =>
        _servers.Volvo.TokenRequests.Where(f => f["grant_type"] == "refresh_token").Select(f => f["refresh_token"]);

    public async Task InitializeAsync()
    {
        if (PostgresServer.IsAvailable)
            _servers = await HttpServerHarness.StartOnPostgresAsync(await postgres.CreateDatabaseAsync());
    }

    public async Task DisposeAsync()
    {
        if (_servers is not null)
            await _servers.DisposeAsync();
    }

    [PostgresFact]
    public async Task A_sign_in_and_its_Volvo_token_work_on_every_server()
    {
        _servers.Volvo.SendsEmail = false; // As for most applications: only the user id is known.
        var accessToken = await SignInAsync();

        await AssertCallsSucceedAsync(accessToken, calls: 4);

        Assert.Empty(RefreshTokensSent);
        Assert.Equal(["volvo-access-user-1-1"], AccessTokensUsed());
    }

    [PostgresFact]
    public async Task Servers_refresh_a_users_token_once_between_them()
    {
        _servers.Volvo.AccessTokenLifetimeSeconds = 30; // Inside the refresh margin: the next call refreshes.
        var accessToken = await SignInAsync();
        _servers.Volvo.AccessTokenLifetimeSeconds = 1800;
        _servers.Volvo.TokenDelay = TimeSpan.FromMilliseconds(500); // Long enough for every server to want a refresh.

        await AssertCallsSucceedAsync(accessToken, calls: 10);

        Assert.Equal(["volvo-refresh-user-1-1"], RefreshTokensSent);
        Assert.Equal(["volvo-access-user-1-2"], AccessTokensUsed());
    }

    [PostgresFact]
    public async Task A_token_the_API_rejects_is_replaced_once_for_every_server()
    {
        var accessToken = await SignInAsync();
        await AssertCallsSucceedAsync(accessToken, calls: 2);
        _servers.Volvo.WithdrawnAccessTokens["volvo-access-user-1-1"] = true;

        await AssertCallsSucceedAsync(accessToken, calls: 2);
        await AssertCallsSucceedAsync(accessToken, calls: 2);

        Assert.Equal(["volvo-refresh-user-1-1"], RefreshTokensSent);
    }

    [PostgresFact]
    public async Task When_Volvo_ID_withdraws_the_sign_in_every_server_asks_to_sign_in_again()
    {
        _servers.Volvo.AccessTokenLifetimeSeconds = 30;
        var accessToken = await SignInAsync();
        _servers.Volvo.RejectRefreshTokens = true;

        using var call = await _servers.McpAsync(accessToken, "tools/call", Location);
        var result = (await HttpServerHarness.ReadRpcAsync(call)).GetProperty("result");
        Assert.Contains("sign in again", result.GetProperty("content")[0].GetProperty("text").GetString());

        for (var server = 0; server < 2; server++)
        {
            using var next = await _servers.McpAsync(accessToken, "tools/list");
            Assert.Equal(HttpStatusCode.Unauthorized, next.StatusCode);
        }

        // Signing in again works, also where the previous sign-in ended.
        _servers.Volvo.RejectRefreshTokens = false;
        _servers.Volvo.AccessTokenLifetimeSeconds = 1800;
        await AssertCallsSucceedAsync(await SignInAsync(), calls: 2);
    }

    private async Task<string> SignInAsync() => (await _servers.GetTokensAsync()).GetProperty("access_token").GetString()!;

    private IEnumerable<string> AccessTokensUsed() => _servers.Volvo.ApiRequests.Select(r => r.Headers.Authorization!.Parameter!).Distinct();

    /// <summary>Sends the calls at the same time, spread over the servers.</summary>
    private async Task AssertCallsSucceedAsync(string accessToken, int calls)
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, calls).Select(_ => _servers.McpAsync(accessToken, "tools/call", Location)));
        foreach (var response in responses)
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.False(await HttpServerHarness.IsToolErrorAsync(response), await response.Content.ReadAsStringAsync());
            }
        }
    }
}
