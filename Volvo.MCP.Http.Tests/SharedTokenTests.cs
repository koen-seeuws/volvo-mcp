using Microsoft.AspNetCore.DataProtection;
using Volvo.Api.Authentication;
using Volvo.MCP.Authentication;
using Volvo.MCP.OAuth;

namespace Volvo.MCP.Http.Tests;

/// <summary>
/// The Volvo ID tokens of a user when several servers share a PostgreSQL database: Volvo ID accepts a refresh token
/// only once, so the servers take turns.
/// </summary>
public sealed class SharedTokenTests(PostgresServer postgres) : IClassFixture<PostgresServer>, IAsyncLifetime
{
    private readonly FakeVolvo _volvo = new();
    private ServerServices[] _servers = [];

    private IEnumerable<string> RefreshTokensSent => _volvo.TokenRequests.Select(form => form["refresh_token"]);

    public async Task InitializeAsync()
    {
        if (!PostgresServer.IsAvailable)
            return;
        var database = await postgres.CreateDatabaseAsync();
        var keys = new EphemeralDataProtectionProvider();
        _servers = [new(_volvo, database, keys), new(_volvo, database, keys)];
        // Both at once: servers that start together take turns to create the database.
        await Task.WhenAll(_servers.Select(server => server.MigrateAsync()));
    }

    public async Task DisposeAsync()
    {
        foreach (var server in _servers)
            await server.DisposeAsync();
    }

    [PostgresFact]
    public async Task The_token_of_a_sign_in_works_on_every_server()
    {
        await SignInAsync(expiresIn: TimeSpan.FromMinutes(30));

        Assert.All(await GetAccessTokensAsync(calls: 4), token => Assert.Equal("volvo-access-user-1-0", token));
        Assert.Empty(RefreshTokensSent);
    }

    [PostgresFact]
    public async Task Servers_refresh_a_token_once_between_them()
    {
        await SignInAsync(expiresIn: TimeSpan.FromSeconds(30)); // Inside the refresh margin.
        _volvo.TokenDelay = TimeSpan.FromMilliseconds(500); // Long enough for every server to want a refresh.

        Assert.All(await GetAccessTokensAsync(calls: 10), token => Assert.Equal("volvo-access-user-1-1", token));
        Assert.Equal(["volvo-refresh-user-1-0"], RefreshTokensSent);
    }

    [PostgresFact]
    public async Task A_token_the_API_rejects_is_replaced_once_for_every_server()
    {
        await SignInAsync(expiresIn: TimeSpan.FromMinutes(30));
        var rejected = (await GetAccessTokensAsync(calls: 2))[0];

        foreach (var server in _servers)
            server.Get<IVolvoTokenSource>().Invalidate(rejected);

        Assert.All(await GetAccessTokensAsync(calls: 4), token => Assert.Equal("volvo-access-user-1-1", token));
        Assert.Equal(["volvo-refresh-user-1-0"], RefreshTokensSent);
    }

    [PostgresFact]
    public async Task When_Volvo_ID_withdraws_the_sign_in_every_server_asks_to_sign_in_again()
    {
        await SignInAsync(expiresIn: TimeSpan.FromSeconds(30));
        _volvo.RejectRefreshTokens = true;

        foreach (var server in _servers)
        {
            var ex = await Assert.ThrowsAsync<VolvoAuthenticationException>(() => server.Get<IVolvoTokenSource>().GetAccessTokenAsync());
            Assert.Contains("sign in again", ex.Message);
        }

        // Only the first server asked Volvo ID; signing in again works on both.
        Assert.Single(RefreshTokensSent);
        await SignInAsync(expiresIn: TimeSpan.FromMinutes(30));
        Assert.All(await GetAccessTokensAsync(calls: 2), token => Assert.Equal("volvo-access-user-1-0", token));
    }

    /// <summary>Saves the tokens of a sign-in, on the first server.</summary>
    private Task SignInAsync(TimeSpan expiresIn) => _servers[0].Get<VolvoUserStore>().SaveAsync(
        ServerServices.UserId, null, "volvo-refresh-user-1-0", new VolvoAccessToken("volvo-access-user-1-0", DateTimeOffset.UtcNow + expiresIn), CancellationToken.None);

    /// <summary>Asks for the access token at the same time, spread over the servers.</summary>
    private Task<string[]> GetAccessTokensAsync(int calls) => Task.WhenAll(
        Enumerable.Range(0, calls).Select(i => _servers[i % _servers.Length].Get<IVolvoTokenSource>().GetAccessTokenAsync()));
}
