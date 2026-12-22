using Volvo.Api.Authentication;

namespace Volvo.MCP.Authentication;

/// <summary>A Volvo ID access token, and when it stops working.</summary>
internal sealed record VolvoAccessToken(string Token, DateTimeOffset ExpiresAt)
{
    /// <summary>Counts on five minutes when Volvo ID did not say how long the token works.</summary>
    public static VolvoAccessToken Create(string token, DateTimeOffset? expiresAt, TimeProvider time) =>
        new(token, expiresAt ?? time.GetUtcNow().AddMinutes(5));
}

/// <summary>Where the Volvo ID tokens of each user are kept: a file for stdio, the database for http.</summary>
internal interface IVolvoTokenStore
{
    /// <summary>
    /// Opens a user's tokens to refresh them. Other servers that share the store wait until the result is saved or
    /// disposed: Volvo ID accepts a refresh token only once, so two servers must not use the same one.
    /// </summary>
    Task<IStoredVolvoTokens> LockAsync(string userId, CancellationToken cancellationToken);
}

/// <summary>The tokens kept for one user, locked until they are saved or disposed.</summary>
internal interface IStoredVolvoTokens : IAsyncDisposable
{
    /// <summary>The user's refresh token, or <see langword="null"/> when there is none to refresh with.</summary>
    string? RefreshToken { get; }

    /// <summary>The access token of the latest refresh, by whichever server did it, when the store keeps it.</summary>
    VolvoAccessToken? AccessToken { get; }

    /// <summary>Keeps the tokens of a refresh; the previous refresh token no longer works.</summary>
    Task SaveAsync(string refreshToken, VolvoAccessToken accessToken, CancellationToken cancellationToken);

    /// <summary>
    /// The user has no access token left and no refresh token that Volvo ID accepts: cleans up, and returns the error
    /// that tells them how to sign in again.
    /// </summary>
    Task<VolvoAuthenticationException> SignInEndedAsync(CancellationToken cancellationToken);
}
