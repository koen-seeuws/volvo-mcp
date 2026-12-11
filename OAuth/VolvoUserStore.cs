using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Volvo.MCP.Authentication;

namespace Volvo.MCP.OAuth;

/// <summary>Keeps the Volvo ID refresh token of every user who signed in, encrypted with ASP.NET Core data protection.</summary>
internal sealed class VolvoUserStore(
    IDbContextFactory<ServerDbContext> contexts, IDataProtectionProvider dataProtection, McpClientSignIns mcpClients, TimeProvider time)
    : IVolvoRefreshTokenStore
{
    internal const string SignInAgainMessage =
        "Your Volvo ID sign-in has expired or was withdrawn. Reconnect this server in your MCP client to sign in again.";

    private readonly IDataProtector _protector = dataProtection.CreateProtector("Volvo.MCP.VolvoRefreshToken");

    /// <summary>Saves a user's refresh token, keeping their email when <paramref name="email"/> is <see langword="null"/>.</summary>
    public async Task SaveAsync(string userId, string? email, string refreshToken, CancellationToken cancellationToken)
    {
        string token = _protector.Protect(refreshToken);
        long now = time.GetUtcNow().ToUnixTimeSeconds();

        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO volvo_users (user_id, email, refresh_token, updated_at) VALUES ({userId}, {email}, {token}, {now})
                ON CONFLICT (user_id) DO UPDATE SET
                    email = COALESCE(excluded.email, volvo_users.email),
                    refresh_token = excluded.refresh_token,
                    updated_at = excluded.updated_at
                """, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The user's email, or <see langword="null"/> in <c>Email</c>; <see langword="null"/> when the user is not signed in.</summary>
    public async Task<(string? Email, bool SignedIn)> FindAsync(string userId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var user = await context.VolvoUsers.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == userId, cancellationToken).ConfigureAwait(false);
        return (user?.Email, user is not null);
    }

    public async Task<string?> GetAsync(string userId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var token = await context.VolvoUsers.Where(u => u.UserId == userId).Select(u => u.ProtectedRefreshToken)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return token is null ? null : _protector.Unprotect(token);
    }

    public Task SaveAsync(string userId, string refreshToken, CancellationToken cancellationToken) =>
        SaveAsync(userId, null, refreshToken, cancellationToken);

    /// <summary>
    /// Forgets the user's refresh token and revokes every token their MCP clients hold, so the clients' next request
    /// is refused and they start a new sign-in.
    /// </summary>
    public async Task<VolvoAuthenticationException> SignInEndedAsync(string userId, CancellationToken cancellationToken)
    {
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
            await context.VolvoUsers.Where(u => u.UserId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await mcpClients.RevokeAsync(userId, cancellationToken).ConfigureAwait(false);
        return new VolvoAuthenticationException(SignInAgainMessage);
    }
}
