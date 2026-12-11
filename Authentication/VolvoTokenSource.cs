using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Client;
using Volvo.Api.Authentication;
using Volvo.MCP.Configuration;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Abstractions.OpenIddictExceptions;

namespace Volvo.MCP.Authentication;

/// <summary>Where the Volvo ID refresh token of each user is kept: a file for stdio, the database for http.</summary>
internal interface IVolvoRefreshTokenStore
{
    /// <summary>The user's refresh token, or <see langword="null"/> when there is none to refresh with.</summary>
    Task<string?> GetAsync(string userId, CancellationToken cancellationToken);

    /// <summary>Keeps the refresh token Volvo ID rotated to; the previous one no longer works.</summary>
    Task SaveAsync(string userId, string refreshToken, CancellationToken cancellationToken);

    /// <summary>
    /// The user has no access token left and no refresh token that Volvo ID accepts: cleans up, and returns the error
    /// that tells them how to sign in again.
    /// </summary>
    Task<VolvoAuthenticationException> SignInEndedAsync(string userId, CancellationToken cancellationToken);
}

/// <summary>
/// Supplies the Volvo ID access token of the current user, refreshing it through OpenIddict's client with the
/// refresh token from <see cref="IVolvoRefreshTokenStore"/>.
/// </summary>
internal sealed class VolvoTokenSource : IVolvoTokenSource
{
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(60);

    private readonly IVolvoUserContext _user;
    private readonly IVolvoRefreshTokenStore _store;
    private readonly OpenIddictClientService _volvoId;
    private readonly TimeProvider _time;
    private readonly ILogger<VolvoTokenSource> _logger;
    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset ExpiresAt)> _accessTokens = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

    public VolvoTokenSource(
        IVolvoUserContext user, IVolvoRefreshTokenStore store, OpenIddictClientService volvoId, TimeProvider time,
        IOptions<VolvoStdioOptions> stdio, ILogger<VolvoTokenSource> logger)
    {
        (_user, _store, _volvoId, _time, _logger) = (user, store, volvoId, time, logger);

        // A configured access token (stdio only) is used until the API rejects it.
        if (stdio.Value.AccessToken is { } configured)
            Remember(ConfiguredVolvoUserContext.Id, configured, DateTimeOffset.MaxValue);
    }

    /// <summary>Keeps an access token, such as the one from a sign-in, so the next call does not need a refresh.</summary>
    public void Remember(string userId, string accessToken, DateTimeOffset? expiresAt) =>
        _accessTokens[userId] = (accessToken, expiresAt ?? _time.GetUtcNow().AddMinutes(5));

    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        var userId = _user.UserId ?? throw new VolvoAuthenticationException("Sign in with your Volvo ID to use this server.");
        if (TryGetCached(userId) is { } cached)
            return cached;

        var gate = _locks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (TryGetCached(userId) is { } refreshedMeanwhile)
                return refreshedMeanwhile;

            var refreshToken = await _store.GetAsync(userId, cancellationToken).ConfigureAwait(false)
                ?? throw await _store.SignInEndedAsync(userId, cancellationToken).ConfigureAwait(false);

            OpenIddictClientModels.RefreshTokenAuthenticationResult result;
            try
            {
                result = await _volvoId.AuthenticateWithRefreshTokenAsync(new()
                {
                    ProviderName = VolvoId.ProviderName,
                    RefreshToken = refreshToken,
                    DisableUserInfo = true,
                    CancellationToken = cancellationToken,
                }).ConfigureAwait(false);
            }
            catch (ProtocolException ex) when (ex.Error == Errors.InvalidGrant)
            {
                _logger.LogWarning("Volvo ID no longer accepts the refresh token of user {UserId}.", userId);
                throw await _store.SignInEndedAsync(userId, CancellationToken.None).ConfigureAwait(false);
            }
            catch (ProtocolException ex)
            {
                _logger.LogError("Refreshing the Volvo access token of user {UserId} failed: {Error} {Description}", userId, ex.Error, ex.ErrorDescription);
                throw new VolvoAuthenticationException($"Refreshing your Volvo access token failed ({ex.Error}). Try again later.");
            }

            // Volvo ID rotates refresh tokens: keep the new one before using the access token.
            if (!string.IsNullOrEmpty(result.RefreshToken) && result.RefreshToken != refreshToken)
                await _store.SaveAsync(userId, result.RefreshToken, CancellationToken.None).ConfigureAwait(false);

            var expiresIn = result.TokenResponse.ExpiresIn;
            Remember(userId, result.AccessToken, expiresIn is > 0 ? _time.GetUtcNow().AddSeconds(expiresIn.Value) : null);
            return result.AccessToken;
        }
        finally
        {
            gate.Release();
        }
    }

    public void Invalidate(string rejectedToken)
    {
        if (_user.UserId is { } userId && _accessTokens.TryGetValue(userId, out var cached) && cached.Token == rejectedToken)
            _accessTokens.TryRemove(new KeyValuePair<string, (string, DateTimeOffset)>(userId, cached));
    }

    private string? TryGetCached(string userId) =>
        _accessTokens.TryGetValue(userId, out var cached) && _time.GetUtcNow() < cached.ExpiresAt - ExpiryMargin
            ? cached.Token
            : null;
}
