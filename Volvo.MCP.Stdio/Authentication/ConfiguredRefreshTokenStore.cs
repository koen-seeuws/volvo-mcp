using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Volvo.Api.Authentication;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Authentication;

/// <summary>
/// The stdio server's refresh token: the one from <c>login</c> or the configured one, or the latest one Volvo ID rotated it to.
/// </summary>
/// <remarks>
/// Volvo ID rotates refresh tokens: each refresh returns a new refresh token and invalidates the old one.
/// The latest refresh token is therefore kept in <see cref="VolvoStdioOptions.TokenCachePath"/>, so a restart
/// does not fall back to a configured refresh token that is no longer valid.
/// </remarks>
internal sealed class ConfiguredRefreshTokenStore(
    IOptions<VolvoOptions> volvo,
    IOptions<VolvoStdioOptions> options,
    ILogger<ConfiguredRefreshTokenStore> logger) : IVolvoTokenStore
{
    private readonly VolvoStdioOptions _settings = options.Value;
    private string? _latest;

    private bool CanRefresh => volvo.Value.HasClientCredentials && RefreshToken is not null;

    private string? RefreshToken => _latest ??= ReadCache() ?? _settings.RefreshToken;

    public Task<IStoredVolvoTokens> LockAsync(string userId, CancellationToken cancellationToken) =>
        Task.FromResult<IStoredVolvoTokens>(new StoredTokens(this));

    /// <summary>Keeps the refresh token of a sign-in, or the one Volvo ID rotated it to.</summary>
    public void Save(string refreshToken)
    {
        if (refreshToken == _latest)
            return;
        _latest = refreshToken;
        WriteCache(refreshToken);
    }

    private VolvoAuthenticationException SignInEnded()
    {
        var message =
            CanRefresh ? $"Volvo ID no longer accepts the refresh token. Sign in again: run '{LoginCommand}' (or update Volvo:RefreshToken)." :
            _settings.AccessToken is null ? $"Nobody is signed in to Volvo ID. Set Volvo:ClientId and Volvo:ClientSecret and run '{LoginCommand}', or set Volvo:AccessToken." :
            $"The Volvo access token was rejected and cannot be refreshed. Set Volvo:ClientId and Volvo:ClientSecret and run '{LoginCommand}', or provide a new Volvo:AccessToken.";

        // Read the token cache again next time: a login in another terminal may have replaced the refresh token.
        _latest = null;
        return new VolvoAuthenticationException(message);
    }

    /// <summary>How to sign in, for the messages that ask for it.</summary>
    public const string LoginCommand = "Volvo.MCP.Stdio login";

    /// <summary>Where <see cref="Save"/> keeps the refresh token, or <see langword="null"/> when only in memory.</summary>
    public string? CachePath => string.IsNullOrEmpty(_settings.TokenCachePath) ? null : _settings.TokenCachePath;

    private string? ReadCache()
    {
        var path = _settings.TokenCachePath;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return null;

        try
        {
            // The cached token wins, unless a different refresh token was configured since it was written:
            // a newly configured refresh token (e.g. after signing in again by hand) wins over an older cached one.
            var cache = JsonSerializer.Deserialize<TokenCache>(File.ReadAllText(path));
            var stillConfigured = _settings.RefreshToken is null || cache?.SeedHash == Hash(_settings.RefreshToken);
            return stillConfigured && !string.IsNullOrEmpty(cache?.RefreshToken) ? cache.RefreshToken : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not read the token cache at {Path}.", path);
            return null;
        }
    }

    private void WriteCache(string refreshToken)
    {
        var path = _settings.TokenCachePath;
        if (string.IsNullOrEmpty(path))
            return;

        try
        {
            if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
                Directory.CreateDirectory(directory);
            File.WriteAllText(path, JsonSerializer.Serialize(new TokenCache(_settings.RefreshToken is null ? null : Hash(_settings.RefreshToken), refreshToken)));
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not write the token cache at {Path}; the rotated refresh token is kept in memory only.", path);
        }
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>The one user's tokens. The access token stays in <see cref="VolvoTokenSource"/>: no other server uses it.</summary>
    private sealed class StoredTokens(ConfiguredRefreshTokenStore store) : IStoredVolvoTokens
    {
        public string? RefreshToken => store.CanRefresh ? store.RefreshToken : null;

        public VolvoAccessToken? AccessToken => null;

        public Task SaveAsync(string refreshToken, VolvoAccessToken accessToken, CancellationToken cancellationToken)
        {
            store.Save(refreshToken);
            return Task.CompletedTask;
        }

        public Task<VolvoAuthenticationException> SignInEndedAsync(CancellationToken cancellationToken) => Task.FromResult(store.SignInEnded());

        public ValueTask DisposeAsync() => default;
    }

    /// <param name="SeedHash">Hash of the refresh token configured when this one was kept, if any.</param>
    private sealed record TokenCache(string? SeedHash, string RefreshToken);
}
