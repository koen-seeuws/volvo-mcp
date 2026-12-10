using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Tests;

public sealed class ConfiguredVolvoTokenSourceTests : IDisposable
{
    private const string TokenEndpoint = "https://auth.example.test/token";

    private readonly string _cacheDirectory = Path.Combine(Path.GetTempPath(), "volvo-mcp-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
    private int _issued;

    private string CachePath => Path.Combine(_cacheDirectory, "tokens.json");

    public void Dispose()
    {
        if (Directory.Exists(_cacheDirectory))
            Directory.Delete(_cacheDirectory, recursive: true);
    }

    [Fact]
    public async Task Returns_the_configured_access_token_without_refreshing()
    {
        var (source, handler) = Create(new VolvoStdioOptions { AccessToken = "configured" });

        Assert.Equal("configured", await source.GetAccessTokenAsync());
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Throws_when_no_token_or_refresh_settings_are_configured()
    {
        var (source, _) = Create(new VolvoStdioOptions());

        var ex = await Assert.ThrowsAsync<VolvoAuthenticationException>(() => source.GetAccessTokenAsync());
        Assert.Contains("Volvo:Stdio:AccessToken", ex.Message);
    }

    [Fact]
    public async Task Refreshes_with_the_client_credentials_and_refresh_token()
    {
        var (source, handler) = Create(RefreshOptions());

        Assert.Equal("access-1", await source.GetAccessTokenAsync());

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(TokenEndpoint, request.Uri?.ToString());
        Assert.Equal("Basic", request.Authorization?.Scheme);
        Assert.Equal("client:secret", Encoding.UTF8.GetString(Convert.FromBase64String(request.Authorization!.Parameter!)));
        Assert.Equal("grant_type=refresh_token&refresh_token=seed", request.Body);
    }

    [Fact]
    public async Task Reuses_the_token_until_shortly_before_it_expires()
    {
        var (source, handler) = Create(RefreshOptions());

        await source.GetAccessTokenAsync();
        _time.Advance(TimeSpan.FromSeconds(1800 - 61));
        Assert.Equal("access-1", await source.GetAccessTokenAsync());

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("access-2", await source.GetAccessTokenAsync());
        Assert.Equal(2, handler.Requests.Count);
        Assert.EndsWith("refresh_token=refresh-1", handler.Requests[1].Body);
    }

    [Fact]
    public async Task Keeps_the_rotated_refresh_token_across_restarts()
    {
        var (first, _) = Create(RefreshOptions(CachePath));
        await first.GetAccessTokenAsync();

        var (second, handler) = Create(RefreshOptions(CachePath));
        await second.GetAccessTokenAsync();

        Assert.EndsWith("refresh_token=refresh-1", Assert.Single(handler.Requests).Body);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(CachePath));
    }

    [Fact]
    public async Task A_newly_configured_refresh_token_wins_over_the_cached_one()
    {
        var (first, _) = Create(RefreshOptions(CachePath));
        await first.GetAccessTokenAsync();

        var options = RefreshOptions(CachePath);
        options.RefreshToken = "new-seed";
        var (second, handler) = Create(options);
        await second.GetAccessTokenAsync();

        Assert.EndsWith("refresh_token=new-seed", Assert.Single(handler.Requests).Body);
    }

    [Fact]
    public async Task Invalidate_without_refresh_settings_reports_that_retrying_is_pointless()
    {
        var (source, _) = Create(new VolvoStdioOptions { AccessToken = "configured" });

        Assert.False(source.Invalidate("configured"));
        Assert.Equal("configured", await source.GetAccessTokenAsync());
    }

    [Fact]
    public async Task Invalidate_with_refresh_settings_makes_the_next_call_refresh()
    {
        var options = RefreshOptions();
        options.AccessToken = "configured";
        var (source, handler) = Create(options);
        Assert.Equal("configured", await source.GetAccessTokenAsync());

        Assert.True(source.Invalidate("configured"));

        Assert.Equal("access-1", await source.GetAccessTokenAsync());
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Invalidating_an_already_replaced_token_keeps_the_current_one()
    {
        var (source, handler) = Create(RefreshOptions());
        await source.GetAccessTokenAsync();

        Assert.True(source.Invalidate("stale"));

        Assert.Equal("access-1", await source.GetAccessTokenAsync());
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task A_failed_refresh_throws_an_authentication_error()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json("""{"error":"invalid_grant"}""", HttpStatusCode.BadRequest));
        var source = Create(RefreshOptions(), handler);

        var ex = await Assert.ThrowsAsync<VolvoAuthenticationException>(() => source.GetAccessTokenAsync());
        Assert.Contains("400", ex.Message);
    }

    // The application's client credentials, which the refresh tests need.
    private static readonly VolvoOptions Volvo = new()
    {
        ClientId = "client",
        ClientSecret = "secret",
        TokenEndpoint = TokenEndpoint,
    };

    private static VolvoStdioOptions RefreshOptions(string? cachePath = null) => new()
    {
        RefreshToken = "seed",
        TokenCachePath = cachePath,
    };

    private (ConfiguredVolvoTokenSource Source, StubHttpMessageHandler Handler) Create(VolvoStdioOptions options)
    {
        // Each refresh issues the next access token and rotates the refresh token.
        var handler = new StubHttpMessageHandler(_ =>
        {
            var n = Interlocked.Increment(ref _issued);
            return StubHttpMessageHandler.Json($$"""{"access_token":"access-{{n}}","refresh_token":"refresh-{{n}}","expires_in":1800}""");
        });
        return (Create(options, handler), handler);
    }

    private ConfiguredVolvoTokenSource Create(VolvoStdioOptions options, StubHttpMessageHandler handler) =>
        new(new VolvoIdClient(new StubHttpClientFactory(handler), Options.Create(Volvo), NullLogger<VolvoIdClient>.Instance),
            Options.Create(Volvo), Options.Create(options), NullLogger<ConfiguredVolvoTokenSource>.Instance, _time);
}
