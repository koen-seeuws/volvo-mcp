using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Authentication;

/// <summary>
/// Provides Volvo ID access tokens: the configured access token, refreshed with the
/// configured client credentials and refresh token when it expires.
/// </summary>
/// <remarks>
/// Volvo ID rotates refresh tokens: each refresh returns a new refresh token and invalidates the old one.
/// The latest refresh token is therefore kept in <see cref="VolvoStdioOptions.TokenCachePath"/>, so a restart
/// does not fall back to a configured refresh token that is no longer valid.
/// </remarks>
internal sealed class ConfiguredVolvoTokenSource : IVolvoTokenSource
{
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(60);

    private readonly VolvoIdClient _volvoId;
    private readonly VolvoStdioOptions _options;
    private readonly bool _canRefresh;
    private readonly ILogger<ConfiguredVolvoTokenSource> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private string? _accessToken;
    private DateTimeOffset _expiresAt = DateTimeOffset.MaxValue;
    private string? _refreshToken;
    private bool _cacheLoaded;

    public ConfiguredVolvoTokenSource(
        VolvoIdClient volvoId,
        IOptions<VolvoOptions> volvo,
        IOptions<VolvoStdioOptions> options,
        ILogger<ConfiguredVolvoTokenSource> logger,
        TimeProvider? timeProvider = null)
    {
        _volvoId = volvoId;
        _options = options.Value;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _accessToken = string.IsNullOrWhiteSpace(_options.AccessToken) ? null : _options.AccessToken;
        _refreshToken = _options.RefreshToken;
        _canRefresh = volvo.Value.HasClientCredentials && !string.IsNullOrWhiteSpace(_options.RefreshToken);

        // A configured access token without refresh settings is used as-is; one with refresh
        // settings is used until the API rejects it, after which it is refreshed.
    }

    private bool CanRefresh => _canRefresh;

    /// <inheritdoc />
    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        if (_accessToken is not null && !IsExpired())
            return _accessToken;

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_accessToken is not null && !IsExpired())
                return _accessToken;

            if (!CanRefresh)
            {
                throw new VolvoAuthenticationException(_accessToken is null
                    ? "No Volvo access token is configured. Set Volvo:Stdio:AccessToken, or Volvo:ClientId, Volvo:ClientSecret and Volvo:Stdio:RefreshToken, in appsettings.json."
                    : "The Volvo access token has expired and cannot be refreshed. Set Volvo:ClientId, Volvo:ClientSecret and Volvo:Stdio:RefreshToken, or provide a new Volvo:Stdio:AccessToken.");
            }

            await RefreshAsync(cancellationToken).ConfigureAwait(false);
            return _accessToken!;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// With refresh settings, the next call to <see cref="GetAccessTokenAsync"/> refreshes the token
    /// (unless another request already did). Without them, a rejected token cannot be replaced.
    /// </remarks>
    public bool Invalidate(string rejectedToken)
    {
        if (!CanRefresh)
            return false;

        _lock.Wait();
        try
        {
            if (_accessToken == rejectedToken)
                _accessToken = null;
        }
        finally
        {
            _lock.Release();
        }

        return true;
    }

    private bool IsExpired() => _timeProvider.GetUtcNow() >= _expiresAt - ExpiryMargin;

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        LoadCachedRefreshToken();

        VolvoIdTokens token;
        try
        {
            token = await _volvoId.RefreshAsync(_refreshToken!, cancellationToken).ConfigureAwait(false);
        }
        catch (VolvoIdException ex)
        {
            throw new VolvoAuthenticationException(
                $"Refreshing the Volvo access token failed ({ex.StatusCode} {ex.ReasonPhrase}). " +
                "The refresh token may have expired: sign in again and update Volvo:Stdio:RefreshToken.");
        }

        _accessToken = token.AccessToken;
        _expiresAt = token.ExpiresIn is > 0
            ? _timeProvider.GetUtcNow().AddSeconds(token.ExpiresIn.Value)
            : DateTimeOffset.MaxValue;

        if (!string.IsNullOrEmpty(token.RefreshToken) && token.RefreshToken != _refreshToken)
        {
            _refreshToken = token.RefreshToken;
            SaveCachedRefreshToken();
        }

        _logger.LogInformation("Refreshed the Volvo access token; it expires at {ExpiresAt:O}.", _expiresAt);
    }

    private void LoadCachedRefreshToken()
    {
        if (_cacheLoaded)
            return;
        _cacheLoaded = true;

        if (string.IsNullOrEmpty(_options.TokenCachePath) || !File.Exists(_options.TokenCachePath))
            return;

        try
        {
            var cache = JsonSerializer.Deserialize<TokenCache>(File.ReadAllText(_options.TokenCachePath));

            // Only use the cached token when it descends from the configured one: a newly configured
            // refresh token (e.g. after signing in again) always wins over an older cached one.
            if (cache?.SeedHash == Hash(_options.RefreshToken!) && !string.IsNullOrEmpty(cache.RefreshToken))
                _refreshToken = cache.RefreshToken;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not read the token cache at {Path}.", _options.TokenCachePath);
        }
    }

    private void SaveCachedRefreshToken()
    {
        if (string.IsNullOrEmpty(_options.TokenCachePath))
            return;

        try
        {
            var directory = Path.GetDirectoryName(_options.TokenCachePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var json = JsonSerializer.Serialize(new TokenCache(Hash(_options.RefreshToken!), _refreshToken!));
            File.WriteAllText(_options.TokenCachePath, json);

            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(_options.TokenCachePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not write the token cache at {Path}; the rotated refresh token is kept in memory only.", _options.TokenCachePath);
        }
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private sealed record TokenCache(string SeedHash, string RefreshToken);
}
