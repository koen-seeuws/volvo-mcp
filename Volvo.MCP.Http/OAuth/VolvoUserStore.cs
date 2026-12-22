using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Volvo.Api.Authentication;
using Volvo.MCP.Authentication;

namespace Volvo.MCP.OAuth;

/// <summary>Keeps the Volvo ID tokens of every user who signed in, encrypted with ASP.NET Core data protection.</summary>
internal sealed class VolvoUserStore(
    IDbContextFactory<ServerDbContext> contexts, IDataProtectionProvider dataProtection, McpClientSignIns mcpClients, TimeProvider time)
    : IVolvoTokenStore
{
    internal const string SignInAgainMessage =
        "Your Volvo ID sign-in has expired or was withdrawn. Reconnect this server in your MCP client to sign in again.";

    private readonly IDataProtector _refreshTokens = dataProtection.CreateProtector("Volvo.MCP.VolvoRefreshToken");
    private readonly IDataProtector _accessTokens = dataProtection.CreateProtector("Volvo.MCP.VolvoAccessToken");
    private readonly McpClientSignIns _mcpClients = mcpClients;

    private long Now => time.GetUtcNow().ToUnixTimeSeconds();

    /// <summary>Saves the tokens of a sign-in, keeping the user's email when <paramref name="email"/> is <see langword="null"/>.</summary>
    public async Task SaveAsync(
        string userId, string? email, string refreshToken, VolvoAccessToken accessToken, CancellationToken cancellationToken)
    {
        string refresh = _refreshTokens.Protect(refreshToken);
        string access = _accessTokens.Protect(accessToken.Token);
        long expiresAt = accessToken.ExpiresAt.ToUnixTimeSeconds();

        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO volvo_users (user_id, email, refresh_token, access_token, access_token_expires_at, updated_at)
                VALUES ({userId}, {email}, {refresh}, {access}, {expiresAt}, {Now})
                ON CONFLICT (user_id) DO UPDATE SET
                    email = COALESCE(excluded.email, volvo_users.email),
                    refresh_token = excluded.refresh_token,
                    access_token = excluded.access_token,
                    access_token_expires_at = excluded.access_token_expires_at,
                    updated_at = excluded.updated_at
                """, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IStoredVolvoTokens> LockAsync(string userId, CancellationToken cancellationToken)
    {
        var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return new StoredTokens(this, context, userId, await context.LockUserAsync(userId, cancellationToken).ConfigureAwait(false));
        }
        catch
        {
            await context.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>A user's tokens, with their row locked. <paramref name="user"/> is <see langword="null"/> when nobody signed in, or the sign-in ended.</summary>
    private sealed class StoredTokens(VolvoUserStore store, ServerDbContext context, string userId, VolvoUser? user) : IStoredVolvoTokens
    {
        public string? RefreshToken => user is null ? null : store._refreshTokens.Unprotect(user.ProtectedRefreshToken);

        public VolvoAccessToken? AccessToken => user is { ProtectedAccessToken: { } token, AccessTokenExpiresAt: { } expiresAt }
            ? new(store._accessTokens.Unprotect(token), DateTimeOffset.FromUnixTimeSeconds(expiresAt))
            : null;

        public async Task SaveAsync(string refreshToken, VolvoAccessToken accessToken, CancellationToken cancellationToken)
        {
            if (user is null)
                throw new InvalidOperationException("There is no sign-in to keep refreshed tokens for.");

            user.ProtectedRefreshToken = store._refreshTokens.Protect(refreshToken);
            user.ProtectedAccessToken = store._accessTokens.Protect(accessToken.Token);
            user.AccessTokenExpiresAt = accessToken.ExpiresAt.ToUnixTimeSeconds();
            user.UpdatedAt = store.Now;
            await context.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Forgets the user's tokens and revokes every token their MCP clients hold, so the clients' next request is
        /// refused and they start a new sign-in.
        /// </summary>
        public async Task<VolvoAuthenticationException> SignInEndedAsync(CancellationToken cancellationToken)
        {
            // Revoke while the row is locked: a new sign-in waits to save its tokens, so only the old ones are revoked.
            await store._mcpClients.RevokeAsync(userId, cancellationToken).ConfigureAwait(false);
            if (user is not null)
            {
                context.Remove(user);
                await context.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            return new VolvoAuthenticationException(SignInAgainMessage);
        }

        public ValueTask DisposeAsync() => context.DisposeAsync();
    }
}
