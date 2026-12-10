using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Volvo.MCP.OAuth;

/// <summary>Authenticates MCP requests with the access tokens this server issued.</summary>
/// <remarks>Challenges are left to the MCP SDK's scheme, which points clients to the protected resource metadata.</remarks>
internal sealed class McpTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    OAuthStore store,
    UserAccessPolicy policy)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "McpToken";
    public const string UserIdClaim = "sub";
    public const string ClientIdClaim = "client_id";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? header = Request.Headers.Authorization;
        if (header is null || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var token = header["Bearer ".Length..].Trim();
        if (token.Length == 0)
            return AuthenticateResult.Fail("The access token is empty.");

        var owner = await store.FindAccessTokenAsync(token, Context.RequestAborted).ConfigureAwait(false);
        if (owner is null)
            return AuthenticateResult.Fail("The access token is unknown, expired or revoked.");
        if (!policy.IsAllowed(owner.UserId, owner.Email))
            return AuthenticateResult.Fail("This Volvo ID user is not allowed to use this server.");

        var identity = new ClaimsIdentity(
            [new Claim(UserIdClaim, owner.UserId), new Claim(ClientIdClaim, owner.ClientId)],
            SchemeName, UserIdClaim, null);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}
