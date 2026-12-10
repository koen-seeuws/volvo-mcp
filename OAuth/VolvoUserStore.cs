using Microsoft.AspNetCore.DataProtection;

namespace Volvo.MCP.OAuth;

/// <summary>Keeps the Volvo ID refresh token of every user who signed in, encrypted with ASP.NET Core data protection.</summary>
internal sealed class VolvoUserStore(ServerDatabase database, IDataProtectionProvider dataProtection, TimeProvider time)
{
    private readonly IDataProtector _protector = dataProtection.CreateProtector("Volvo.MCP.VolvoRefreshToken");

    /// <summary>Saves a user's refresh token, keeping their email when <paramref name="email"/> is <see langword="null"/>.</summary>
    public async Task SaveAsync(string userId, string? email, string refreshToken, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await connection.Command("""
                INSERT INTO volvo_users (user_id, email, refresh_token, updated_at) VALUES ($user, $email, $token, $now)
                ON CONFLICT (user_id) DO UPDATE SET
                    email = COALESCE(excluded.email, volvo_users.email),
                    refresh_token = excluded.refresh_token,
                    updated_at = excluded.updated_at
                """)
            .With("$user", userId).With("$email", email).With("$token", _protector.Protect(refreshToken))
            .With("$now", time.GetUtcNow().ToUnixTimeSeconds())
            .ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<string?> GetRefreshTokenAsync(string userId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        var value = await connection.Command("SELECT refresh_token FROM volvo_users WHERE user_id = $user")
            .With("$user", userId).ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is string protectedToken ? _protector.Unprotect(protectedToken) : null;
    }

    public async Task DeleteAsync(string userId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await connection.Command("DELETE FROM volvo_users WHERE user_id = $user")
            .With("$user", userId).ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
