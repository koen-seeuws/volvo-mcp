using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Volvo.Api.Authentication;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Authentication;

/// <summary>
/// The stdio server's refresh token: the configured one, or the latest one Volvo ID rotated it to.
/// </summary>
/// <remarks>
/// Volvo ID rotates refresh tokens: each refresh returns a new refresh token and invalidates the old one.
/// The latest refresh token is therefore kept in <see cref="VolvoStdioOptions.TokenCachePath"/>, so a restart
/// does not fall back to a configured refresh token that is no longer valid.
/// </remarks>
internal sealed class ConfiguredRefreshTokenStore(
    IOptions<VolvoOptions> volvo,
    IOptions<VolvoStdioOptions> options,
    ILogger<ConfiguredRefreshTokenStore> logger) : IVolvoRefreshTokenStore
{
    private readonly VolvoStdioOptions _settings = options.Value;
    private string? _latest;

    private bool CanRefresh => volvo.Value.HasClientCredentials && _settings.RefreshToken is not null;

    public Task<string?> GetAsync(string userId, CancellationToken cancellationToken)
    {
        if (CanRefresh)
            _latest ??= ReadCache() ?? _settings.RefreshToken;
        return Task.FromResult(CanRefresh ? _latest : null);
    }

    public Task SaveAsync(string userId, string refreshToken, CancellationToken cancellationToken)
    {
        _latest = refreshToken;
        WriteCache(refreshToken);
        return Task.CompletedTask;
    }

    public Task<VolvoAuthenticationException> SignInEndedAsync(string userId, CancellationToken cancellationToken) =>
        Task.FromResult(new VolvoAuthenticationException(
            CanRefresh ? "Volvo ID no longer accepts the refresh token. Sign in again and update Volvo:Stdio:RefreshToken." :
            _settings.AccessToken is null ? "No Volvo access token is configured. Set Volvo:Stdio:AccessToken, or Volvo:ClientId, Volvo:ClientSecret and Volvo:Stdio:RefreshToken, in appsettings.json." :
            "The Volvo access token was rejected and cannot be refreshed. Set Volvo:ClientId, Volvo:ClientSecret and Volvo:Stdio:RefreshToken, or provide a new Volvo:Stdio:AccessToken."));

    private string? ReadCache()
    {
        var path = _settings.TokenCachePath;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return null;

        try
        {
            // Only use the cached token when it descends from the configured one: a newly configured
            // refresh token (e.g. after signing in again) always wins over an older cached one.
            var cache = JsonSerializer.Deserialize<TokenCache>(File.ReadAllText(path));
            return cache?.SeedHash == Hash(_settings.RefreshToken!) && !string.IsNullOrEmpty(cache.RefreshToken) ? cache.RefreshToken : null;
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
            File.WriteAllText(path, JsonSerializer.Serialize(new TokenCache(Hash(_settings.RefreshToken!), refreshToken)));
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not write the token cache at {Path}; the rotated refresh token is kept in memory only.", path);
        }
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private sealed record TokenCache(string SeedHash, string RefreshToken);
}
