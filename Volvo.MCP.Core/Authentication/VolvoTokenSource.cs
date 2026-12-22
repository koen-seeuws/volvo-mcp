using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using OpenIddict.Client;
using Volvo.Api.Authentication;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Abstractions.OpenIddictExceptions;

namespace Volvo.MCP.Authentication;

/// <summary>
/// Supplies the Volvo ID access token of the current user, refreshing it through OpenIddict's client with the
/// refresh token from <see cref="IVolvoTokenStore"/>.
/// </summary>
internal sealed class VolvoTokenSource : IVolvoTokenSource
{
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(60);

    private readonly IVolvoUserContext _user;
    private readonly IVolvoTokenStore _store;
    private readonly OpenIddictClientService _volvoId;
    private readonly TimeProvider _time;
    private readonly ILogger<VolvoTokenSource> _logger;
    private readonly ConcurrentDictionary<string, VolvoAccessToken> _accessTokens = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

    public VolvoTokenSource(
        IVolvoUserContext user, IVolvoTokenStore store, OpenIddictClientService volvoId, TimeProvider time,
        ILogger<VolvoTokenSource> logger) =>
        (_user, _store, _volvoId, _time, _logger) = (user, store, volvoId, time, logger);

    /// <summary>Keeps an access token, such as the one from a sign-in, so the next call does not need a refresh.</summary>
    public void Remember(string userId, VolvoAccessToken accessToken) => _accessTokens[userId] = accessToken;

    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        var userId = _user.UserId ?? throw new VolvoAuthenticationException("Sign in with your Volvo ID to use this server.");
        if (TryGetCached(userId) is { } cached)
            return cached;

        // One request at a time in this server; the store's lock keeps other servers out.
        var gate = _locks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (TryGetCached(userId) is { } refreshedMeanwhile)
                return refreshedMeanwhile;

            await using var stored = await _store.LockAsync(userId, cancellationToken).ConfigureAwait(false);

            // Another server may have refreshed already, unless it is the very token this server can no longer use.
            if (stored.AccessToken is { } shared && IsUsable(shared) && shared.Token != _accessTokens.GetValueOrDefault(userId)?.Token)
            {
                Remember(userId, shared);
                return shared.Token;
            }

            var refreshToken = stored.RefreshToken
                ?? throw await stored.SignInEndedAsync(cancellationToken).ConfigureAwait(false);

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
                throw await stored.SignInEndedAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (ProtocolException ex)
            {
                _logger.LogError("Refreshing the Volvo access token of user {UserId} failed: {Error} {Description}", userId, ex.Error, ex.ErrorDescription);
                throw new VolvoAuthenticationException($"Refreshing your Volvo access token failed ({ex.Error}). Try again later.");
            }

            var expiresIn = result.TokenResponse.ExpiresIn;
            var accessToken = VolvoAccessToken.Create(
                result.AccessToken, expiresIn is > 0 ? _time.GetUtcNow().AddSeconds(expiresIn.Value) : null, _time);

            // Volvo ID rotates refresh tokens: keep the new one before using the access token.
            await stored.SaveAsync(
                string.IsNullOrEmpty(result.RefreshToken) ? refreshToken : result.RefreshToken, accessToken, CancellationToken.None).ConfigureAwait(false);
            Remember(userId, accessToken);
            return accessToken.Token;
        }
        finally
        {
            gate.Release();
        }
    }

    public void Invalidate(string rejectedToken)
    {
        // Kept as expired rather than removed, so the same token is not taken from the store again.
        if (_user.UserId is { } userId && _accessTokens.TryGetValue(userId, out var cached) && cached.Token == rejectedToken)
            _accessTokens.TryUpdate(userId, cached with { ExpiresAt = DateTimeOffset.MinValue }, cached);
    }

    private string? TryGetCached(string userId) =>
        _accessTokens.TryGetValue(userId, out var cached) && IsUsable(cached) ? cached.Token : null;

    private bool IsUsable(VolvoAccessToken token) => _time.GetUtcNow() + ExpiryMargin < token.ExpiresAt;
}
