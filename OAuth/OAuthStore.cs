using System.Text.Json;
using Microsoft.Extensions.Options;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.OAuth;

/// <summary>A client registered through dynamic client registration. All clients are public (PKCE, no secret).</summary>
internal sealed record OAuthClient(string ClientId, string? ClientName, IReadOnlyList<string> RedirectUris);

/// <summary>What an authorization code stands for.</summary>
internal sealed record AuthorizationGrant(string ClientId, string RedirectUri, string CodeChallenge, string UserId, string? Scope);

/// <summary>The user and client an access token was issued to.</summary>
internal sealed record TokenOwner(string ClientId, string UserId, string? Scope, string? Email);

/// <summary>Tokens issued to an MCP client.</summary>
internal sealed record IssuedTokens(string AccessToken, string RefreshToken, int ExpiresIn, string? Scope);

/// <summary>Stores registered clients, authorization codes and the tokens issued to MCP clients.</summary>
internal sealed class OAuthStore(ServerDatabase database, IOptions<VolvoHttpOptions> options, TimeProvider time)
{
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);
    private const string Access = "access";
    private const string Refresh = "refresh";

    private long Now => time.GetUtcNow().ToUnixTimeSeconds();

    public async Task<OAuthClient> RegisterClientAsync(string? clientName, IReadOnlyList<string> redirectUris, CancellationToken cancellationToken)
    {
        var client = new OAuthClient(ServerDatabase.NewSecret(), clientName, redirectUris);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await connection.Command("INSERT INTO clients (client_id, client_name, redirect_uris, created_at) VALUES ($id, $name, $uris, $now)")
            .With("$id", client.ClientId).With("$name", clientName).With("$uris", JsonSerializer.Serialize(redirectUris)).With("$now", Now)
            .ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return client;
    }

    public async Task<OAuthClient?> FindClientAsync(string? clientId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(clientId))
            return null;

        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var reader = await connection.Command("SELECT client_name, redirect_uris FROM clients WHERE client_id = $id")
            .With("$id", clientId).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return null;

        return new OAuthClient(clientId, reader.IsDBNull(0) ? null : reader.GetString(0),
            JsonSerializer.Deserialize<List<string>>(reader.GetString(1)) ?? []);
    }

    public async Task<string> CreateAuthorizationCodeAsync(AuthorizationGrant grant, CancellationToken cancellationToken)
    {
        var code = ServerDatabase.NewSecret();
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await connection.Command("""
                DELETE FROM authorization_codes WHERE expires_at <= $now;
                INSERT INTO authorization_codes (code_hash, client_id, redirect_uri, code_challenge, user_id, scope, expires_at)
                VALUES ($hash, $client, $redirect, $challenge, $user, $scope, $expires);
                """)
            .With("$now", Now).With("$hash", ServerDatabase.Hash(code)).With("$client", grant.ClientId)
            .With("$redirect", grant.RedirectUri).With("$challenge", grant.CodeChallenge).With("$user", grant.UserId)
            .With("$scope", grant.Scope).With("$expires", Now + (long)CodeLifetime.TotalSeconds)
            .ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return code;
    }

    /// <summary>Takes a code out of the store, so it can be used only once. <see langword="null"/> when unknown or expired.</summary>
    public async Task<AuthorizationGrant?> RedeemAuthorizationCodeAsync(string code, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var reader = await connection.Command("""
                DELETE FROM authorization_codes WHERE code_hash = $hash
                RETURNING client_id, redirect_uri, code_challenge, user_id, scope, expires_at
                """)
            .With("$hash", ServerDatabase.Hash(code)).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false) || reader.GetInt64(5) <= Now)
            return null;

        return new AuthorizationGrant(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4));
    }

    public async Task<IssuedTokens> IssueTokensAsync(string clientId, string userId, string? scope, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var accessToken = ServerDatabase.NewSecret();
        var refreshToken = ServerDatabase.NewSecret();

        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await connection.Command("""
                DELETE FROM tokens WHERE expires_at <= $now;
                INSERT INTO tokens (token_hash, kind, client_id, user_id, scope, expires_at)
                VALUES ($access, 'access', $client, $user, $scope, $accessExpires),
                       ($refresh, 'refresh', $client, $user, $scope, $refreshExpires);
                """)
            .With("$now", Now).With("$access", ServerDatabase.Hash(accessToken)).With("$refresh", ServerDatabase.Hash(refreshToken))
            .With("$client", clientId).With("$user", userId).With("$scope", scope)
            .With("$accessExpires", Now + (long)settings.AccessTokenLifetime.TotalSeconds)
            .With("$refreshExpires", Now + (long)settings.RefreshTokenLifetime.TotalSeconds)
            .ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        return new IssuedTokens(accessToken, refreshToken, (int)settings.AccessTokenLifetime.TotalSeconds, scope);
    }

    /// <summary>Looks up who an access token belongs to. <see langword="null"/> when unknown, expired or revoked.</summary>
    public async Task<TokenOwner?> FindAccessTokenAsync(string accessToken, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var reader = await connection.Command("""
                SELECT t.client_id, t.user_id, t.scope, u.email FROM tokens t
                LEFT JOIN volvo_users u ON u.user_id = t.user_id
                WHERE t.token_hash = $hash AND t.kind = 'access' AND t.expires_at > $now
                """)
            .With("$hash", ServerDatabase.Hash(accessToken)).With("$now", Now)
            .ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return null;

        return new TokenOwner(reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3));
    }

    /// <summary>
    /// Exchanges a refresh token for new tokens. The old refresh token stops working (rotation).
    /// <see langword="null"/> when the token is unknown, expired, revoked or was issued to another client.
    /// </summary>
    public async Task<(IssuedTokens Tokens, string UserId)?> RotateRefreshTokenAsync(string refreshToken, string clientId, CancellationToken cancellationToken)
    {
        string userId;
        string? scope;
        await using (var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false))
        await using (var reader = await connection.Command("""
                         DELETE FROM tokens WHERE token_hash = $hash AND kind = 'refresh' AND client_id = $client
                         RETURNING user_id, scope, expires_at
                         """)
                         .With("$hash", ServerDatabase.Hash(refreshToken)).With("$client", clientId)
                         .ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false) || reader.GetInt64(2) <= Now)
                return null;
            userId = reader.GetString(0);
            scope = reader.IsDBNull(1) ? null : reader.GetString(1);
        }

        return (await IssueTokensAsync(clientId, userId, scope, cancellationToken).ConfigureAwait(false), userId);
    }

    /// <summary>Revokes every token and code issued for a user, so their MCP clients have to sign in again.</summary>
    public async Task RevokeUserAsync(string userId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await connection.Command("""
                DELETE FROM tokens WHERE user_id = $user;
                DELETE FROM authorization_codes WHERE user_id = $user;
                """)
            .With("$user", userId).ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
