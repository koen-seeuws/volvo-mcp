using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using Volvo.MCP.Authentication;
using Volvo.MCP.OAuth;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Volvo.MCP.Http.Tests;

/// <summary>Where the http server keeps users' Volvo ID tokens, on SQLite.</summary>
public sealed class VolvoUserStoreTests : IAsyncLifetime
{
    private static readonly VolvoAccessToken Access = new("volvo-access", new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

    private readonly ServerServices _server = new();

    private VolvoUserStore Store => _server.Get<VolvoUserStore>();

    public Task InitializeAsync() => _server.MigrateAsync();

    public async Task DisposeAsync() => await _server.DisposeAsync();

    [Fact]
    public async Task Tokens_are_kept_encrypted()
    {
        await Store.SaveAsync("user-1", null, "volvo-refresh", Access, CancellationToken.None);

        var row = await UserAsync("user-1");
        Assert.DoesNotContain("volvo-refresh", row!.ProtectedRefreshToken);
        Assert.DoesNotContain("volvo-access", row.ProtectedAccessToken);

        await using var stored = await Store.LockAsync("user-1", CancellationToken.None);
        Assert.Equal("volvo-refresh", stored.RefreshToken);
        Assert.Equal(Access, stored.AccessToken);
    }

    [Fact]
    public async Task Users_only_get_their_own_tokens()
    {
        await Store.SaveAsync("user-1", null, "volvo-refresh", Access, CancellationToken.None);

        await using var stored = await Store.LockAsync("user-2", CancellationToken.None);

        Assert.Null(stored.RefreshToken);
        Assert.Null(stored.AccessToken);
    }

    [Fact]
    public async Task A_refresh_replaces_the_tokens()
    {
        await Store.SaveAsync("user-1", null, "volvo-refresh", Access, CancellationToken.None);
        var refreshed = new VolvoAccessToken("volvo-access-2", Access.ExpiresAt.AddHours(1));

        await using (var stored = await Store.LockAsync("user-1", CancellationToken.None))
            await stored.SaveAsync("volvo-refresh-2", refreshed, CancellationToken.None);

        await using var latest = await Store.LockAsync("user-1", CancellationToken.None);
        Assert.Equal("volvo-refresh-2", latest.RefreshToken);
        Assert.Equal(refreshed, latest.AccessToken);
    }

    [Fact]
    public async Task Signing_in_again_without_an_email_address_keeps_the_known_one()
    {
        await Store.SaveAsync("user-1", "you@example.test", "volvo-refresh", Access, CancellationToken.None);
        await Store.SaveAsync("user-1", null, "volvo-refresh-2", Access, CancellationToken.None);

        Assert.Equal("you@example.test", (await UserAsync("user-1"))!.Email);
    }

    [Fact]
    public async Task When_a_sign_in_ends_the_users_MCP_clients_have_to_sign_in_again()
    {
        await Store.SaveAsync("user-1", null, "volvo-refresh", Access, CancellationToken.None);
        var own = await CreateMcpTokenAsync("user-1");
        var other = await CreateMcpTokenAsync("user-2");

        await using (var stored = await Store.LockAsync("user-1", CancellationToken.None))
            Assert.Contains("sign in again", (await stored.SignInEndedAsync(CancellationToken.None)).Message);

        Assert.Null(await UserAsync("user-1"));
        Assert.Equal(Statuses.Revoked, await StatusAsync(own));
        Assert.Equal(Statuses.Valid, await StatusAsync(other));
    }

    private async Task<VolvoUser?> UserAsync(string userId)
    {
        await using var context = await _server.Get<IDbContextFactory<ServerDbContext>>().CreateDbContextAsync();
        return await context.VolvoUsers.SingleOrDefaultAsync(user => user.UserId == userId);
    }

    /// <summary>A token as OpenIddict keeps it for an MCP client; returns its id.</summary>
    private Task<string> CreateMcpTokenAsync(string userId) => _server.WithAsync(async (IOpenIddictTokenManager tokens) =>
        (await tokens.GetIdAsync(await tokens.CreateAsync(new OpenIddictTokenDescriptor
        {
            Subject = userId, Status = Statuses.Valid, Type = TokenTypeHints.AccessToken,
        })))!);

    private Task<string?> StatusAsync(string tokenId) => _server.WithAsync(async (IOpenIddictTokenManager tokens) =>
        await tokens.GetStatusAsync((await tokens.FindByIdAsync(tokenId))!));
}
