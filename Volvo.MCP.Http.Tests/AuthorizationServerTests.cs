using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using OpenIddict.Client;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation;
using Volvo.MCP.OAuth;

namespace Volvo.MCP.Http.Tests;

/// <summary>How OpenIddict is set up: it does the protocol itself, as strictly as these options say.</summary>
public class AuthorizationServerTests
{
    [Fact]
    public async Task Clients_must_use_PKCE_with_S256()
    {
        await using var server = new ServerServices();
        var options = server.Get<IOptions<OpenIddictServerOptions>>().Value;

        Assert.True(options.RequireProofKeyForCodeExchange);
        Assert.Equal(["S256"], options.CodeChallengeMethods);
        Assert.Equal(["authorization_code", "refresh_token"], options.GrantTypes.Order());
    }

    [Fact]
    public async Task Refresh_tokens_rotate_and_work_once()
    {
        await using var server = new ServerServices();
        var options = server.Get<IOptions<OpenIddictServerOptions>>().Value;

        Assert.False(options.DisableRollingRefreshTokens);
        Assert.Equal(TimeSpan.Zero, options.RefreshTokenReuseLeeway);
    }

    [Fact]
    public async Task Access_tokens_are_for_the_MCP_endpoint_and_checked_against_the_database()
    {
        await using var server = new ServerServices();

        Assert.Equal(new Uri("https://volvo.test"), server.Get<IOptions<OpenIddictServerOptions>>().Value.Issuer);
        var validation = server.Get<IOptions<OpenIddictValidationOptions>>().Value;
        Assert.Equal(["https://volvo.test/mcp", "https://volvo.test/mcp/"], validation.Audiences.Order());
        Assert.True(validation.EnableTokenEntryValidation);
    }

    [Fact]
    public async Task Users_sign_in_at_Volvo_ID_and_come_back_to_the_public_url()
    {
        await using var server = new ServerServices(settings: [("Scopes", "openid location:read")]);

        var volvoId = Assert.Single(server.Get<IOptions<OpenIddictClientOptions>>().Value.Registrations);

        Assert.Equal(new Uri(FakeVolvo.Issuer), volvoId.Issuer);
        Assert.Equal(new Uri("https://volvo.test/oauth/volvo/callback"), volvoId.RedirectUri);
        Assert.Equal(["location:read", "openid"], volvoId.Scopes.Order());
    }

    [Theory]
    [InlineData("https://volvo.test", false)]
    [InlineData("http://localhost:5050", true)]
    public async Task Only_a_server_with_an_http_public_url_does_without_https(string publicUrl, bool withoutHttps)
    {
        await using var server = new ServerServices(settings: [("PublicUrl", publicUrl)]);

        Assert.Equal(withoutHttps, server.Get<IOptionsMonitor<OpenIddictServerAspNetCoreOptions>>().CurrentValue.DisableTransportSecurityRequirement);
    }

    [Theory]
    [InlineData("user-1", true)]
    [InlineData("user-removed-from-the-list", false)]
    [InlineData(null, false)]
    public async Task The_MCP_endpoint_is_for_users_who_are_still_allowed(string? userId, bool allowed)
    {
        await using var server = new ServerServices();
        var user = new ClaimsPrincipal(new ClaimsIdentity(userId is null ? [] : [new Claim("sub", userId)], "test"));

        var result = await server.WithAsync((IAuthorizationService authorization) =>
            authorization.AuthorizeAsync(user, AuthorizationServer.McpUserPolicy));

        Assert.Equal(allowed, result.Succeeded);
    }
}
