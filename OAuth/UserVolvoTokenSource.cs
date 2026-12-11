using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Volvo.MCP.Authentication;

namespace Volvo.MCP.OAuth;

/// <summary>
/// Supplies the Volvo ID access token of the signed-in user, refreshing it with their stored refresh token.
/// </summary>
/// <remarks>
/// When Volvo ID no longer accepts a user's refresh token, their stored token and every token their MCP
/// clients hold are revoked, so the clients' next request is refused and they start a new sign-in.
/// </remarks>
internal sealed class UserVolvoTokenSource(
    IVolvoUserContext user,
    VolvoUserStore users,
    McpClientSignIns mcpClients,
    VolvoIdClient volvoId,
    TimeProvider time,
    ILogger<UserVolvoTokenSource> logger) : IVolvoTokenSource
{
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(60);

    internal const string SignInAgainMessage =
        "Your Volvo ID sign-in has expired or was withdrawn. Reconnect this server in your MCP client to sign in again.";

    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset ExpiresAt)> _accessTokens = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

    /// <summary>Keeps the access token from a sign-in, so the first tool call does not need a refresh.</summary>
    public void Remember(string userId, VolvoIdTokens tokens) => _accessTokens[userId] = (tokens.AccessToken, ExpiresAt(tokens));

    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        var userId = user.UserId ?? throw new VolvoAuthenticationException("Sign in with your Volvo ID to use this server.");
        if (TryGetCached(userId) is { } cached)
            return cached;

        var gate = _locks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (TryGetCached(userId) is { } refreshedMeanwhile)
                return refreshedMeanwhile;

            var refreshToken = await users.GetRefreshTokenAsync(userId, cancellationToken).ConfigureAwait(false);
            if (refreshToken is null)
            {
                await mcpClients.RevokeAsync(userId, cancellationToken).ConfigureAwait(false);
                throw new VolvoAuthenticationException(SignInAgainMessage);
            }

            VolvoIdTokens tokens;
            try
            {
                tokens = await volvoId.RefreshAsync(refreshToken, cancellationToken).ConfigureAwait(false);
            }
            catch (VolvoIdException ex) when (ex.IsInvalidGrant)
            {
                logger.LogWarning("Volvo ID no longer accepts the refresh token of user {UserId}; revoking their sign-in.", userId);
                _accessTokens.TryRemove(userId, out _);
                await users.DeleteAsync(userId, CancellationToken.None).ConfigureAwait(false);
                await mcpClients.RevokeAsync(userId, CancellationToken.None).ConfigureAwait(false);
                throw new VolvoAuthenticationException(SignInAgainMessage);
            }
            catch (VolvoIdException ex)
            {
                throw new VolvoAuthenticationException($"Refreshing your Volvo access token failed ({ex.StatusCode} {ex.ReasonPhrase}). Try again later.");
            }

            // Volvo ID rotates refresh tokens: store the new one before using the access token.
            if (!string.IsNullOrEmpty(tokens.RefreshToken) && tokens.RefreshToken != refreshToken)
                await users.SaveAsync(userId, null, tokens.RefreshToken, CancellationToken.None).ConfigureAwait(false);

            Remember(userId, tokens);
            return tokens.AccessToken;
        }
        finally
        {
            gate.Release();
        }
    }

    public bool Invalidate(string rejectedToken)
    {
        if (user.UserId is not { } userId)
            return false;

        if (_accessTokens.TryGetValue(userId, out var cached) && cached.Token == rejectedToken)
            _accessTokens.TryRemove(new KeyValuePair<string, (string, DateTimeOffset)>(userId, cached));
        return true;
    }

    private string? TryGetCached(string userId) =>
        _accessTokens.TryGetValue(userId, out var cached) && time.GetUtcNow() < cached.ExpiresAt - ExpiryMargin
            ? cached.Token
            : null;

    private DateTimeOffset ExpiresAt(VolvoIdTokens tokens) =>
        tokens.ExpiresIn is > 0 ? time.GetUtcNow().AddSeconds(tokens.ExpiresIn.Value) : time.GetUtcNow().AddMinutes(5);
}
