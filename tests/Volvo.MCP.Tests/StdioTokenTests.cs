using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Time.Testing;
using Volvo.MCP.Authentication;
using Volvo.MCP.Hosting;
using Volvo.MCP.Tests.Http;

namespace Volvo.MCP.Tests;

/// <summary>The stdio server's Volvo access token: configured, or refreshed through Volvo ID with the configured refresh token.</summary>
public sealed class StdioTokenTests : IDisposable
{
    private const string Seed = "volvo-refresh-me-0";

    private readonly string _cacheDirectory = Path.Combine(Path.GetTempPath(), "volvo-mcp-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeVolvo _volvo = new();
    private readonly List<IHost> _hosts = [];

    private string CachePath => Path.Combine(_cacheDirectory, "tokens.json");

    private IEnumerable<string> RefreshTokensSent => _volvo.TokenRequests.Select(form =>
    {
        Assert.Equal("refresh_token", form["grant_type"]);
        return form["refresh_token"];
    });

    public void Dispose()
    {
        foreach (var host in _hosts)
            host.Dispose();
        if (Directory.Exists(_cacheDirectory))
            Directory.Delete(_cacheDirectory, recursive: true);
    }

    [Fact]
    public async Task Returns_the_configured_access_token_without_refreshing()
    {
        var source = Start("--Volvo:Stdio:AccessToken=configured");

        Assert.Equal("configured", await source.GetAccessTokenAsync());
        Assert.Empty(_volvo.Requests);
    }

    [Fact]
    public async Task Throws_when_no_token_or_refresh_settings_are_configured()
    {
        var source = Start();

        var ex = await Assert.ThrowsAsync<VolvoAuthenticationException>(() => source.GetAccessTokenAsync());
        Assert.Contains("Volvo:Stdio:AccessToken", ex.Message);
    }

    [Fact]
    public async Task Refreshes_with_the_client_credentials_and_refresh_token()
    {
        // FakeVolvo only answers requests with the client credentials, which it reads from discovery.
        var source = Start(Refresh());

        Assert.Equal("volvo-access-me-1", await source.GetAccessTokenAsync());
        Assert.Equal([Seed], RefreshTokensSent);
    }

    [Fact]
    public async Task Reuses_the_token_until_shortly_before_it_expires()
    {
        var source = Start(Refresh());

        await source.GetAccessTokenAsync();
        _time.Advance(TimeSpan.FromSeconds(1800 - 61));
        Assert.Equal("volvo-access-me-1", await source.GetAccessTokenAsync());

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("volvo-access-me-2", await source.GetAccessTokenAsync());
        Assert.Equal([Seed, "volvo-refresh-me-1"], RefreshTokensSent);
    }

    [Fact]
    public async Task Keeps_the_rotated_refresh_token_across_restarts()
    {
        await Start(Refresh(CachePath)).GetAccessTokenAsync();
        await Start(Refresh(CachePath)).GetAccessTokenAsync();

        Assert.Equal([Seed, "volvo-refresh-me-1"], RefreshTokensSent);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(CachePath));
    }

    [Fact]
    public async Task A_newly_configured_refresh_token_wins_over_the_cached_one()
    {
        await Start(Refresh(CachePath)).GetAccessTokenAsync();
        await Start(Refresh(CachePath, seed: "volvo-refresh-me-new")).GetAccessTokenAsync();

        Assert.Equal([Seed, "volvo-refresh-me-new"], RefreshTokensSent);
    }

    [Fact]
    public async Task A_rejected_token_without_refresh_settings_says_how_to_fix_it()
    {
        var source = Start("--Volvo:Stdio:AccessToken=configured");

        source.Invalidate("configured");

        var ex = await Assert.ThrowsAsync<VolvoAuthenticationException>(() => source.GetAccessTokenAsync());
        Assert.Contains("cannot be refreshed", ex.Message);
    }

    [Fact]
    public async Task A_rejected_configured_token_is_refreshed()
    {
        var source = Start([.. Refresh(), "--Volvo:Stdio:AccessToken=configured"]);
        Assert.Equal("configured", await source.GetAccessTokenAsync());

        source.Invalidate("configured");

        Assert.Equal("volvo-access-me-1", await source.GetAccessTokenAsync());
        Assert.Single(RefreshTokensSent);
    }

    [Fact]
    public async Task Invalidating_an_already_replaced_token_keeps_the_current_one()
    {
        var source = Start(Refresh());
        await source.GetAccessTokenAsync();

        source.Invalidate("stale");

        Assert.Equal("volvo-access-me-1", await source.GetAccessTokenAsync());
        Assert.Single(RefreshTokensSent);
    }

    [Fact]
    public async Task A_refused_refresh_token_asks_for_a_new_one()
    {
        _volvo.RejectRefreshTokens = true;
        var source = Start(Refresh());

        var ex = await Assert.ThrowsAsync<VolvoAuthenticationException>(() => source.GetAccessTokenAsync());
        Assert.Contains("update Volvo:Stdio:RefreshToken", ex.Message);
    }

    private static string[] Refresh(string cachePath = "", string seed = Seed) =>
    [
        "--Volvo:ClientId=volvo-client",
        "--Volvo:ClientSecret=volvo-secret",
        $"--Volvo:Stdio:RefreshToken={seed}",
        $"--Volvo:Stdio:TokenCachePath={cachePath}",
    ];

    /// <summary>Builds the stdio server against <see cref="FakeVolvo"/>, as if it had just started; returns its token source.</summary>
    private IVolvoTokenSource Start(params string[] args)
    {
        var builder = StdioServer.CreateBuilder(
        [
            $"--Volvo:VolvoIdIssuer={FakeVolvo.Issuer}",
            // Whatever the local appsettings.json says: no tokens, and none kept on disk, unless a test sets them.
            "--Volvo:ClientId=", "--Volvo:ClientSecret=",
            "--Volvo:Stdio:AccessToken=", "--Volvo:Stdio:RefreshToken=", "--Volvo:Stdio:TokenCachePath=",
            .. args,
        ]);
        builder.Services.AddSingleton<TimeProvider>(_time);
        builder.Services.PostConfigureAll<HttpClientFactoryOptions>(options =>
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = _volvo));

        var host = StdioServer.Build(builder);
        _hosts.Add(host);
        return host.Services.GetRequiredService<IVolvoTokenSource>();
    }
}
