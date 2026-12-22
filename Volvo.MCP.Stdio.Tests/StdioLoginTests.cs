using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using OpenIddict.Client.SystemIntegration;
using Volvo.MCP.Hosting;
using Volvo.MCP.Http.Tests;
using static OpenIddict.Client.OpenIddictClientEvents;

namespace Volvo.MCP.Stdio.Tests;

/// <summary><c>Volvo.MCP.Stdio login</c>: signing in with Volvo ID in the browser, against <see cref="FakeVolvo"/>.</summary>
public sealed class StdioLoginTests : IDisposable
{
    private readonly string _cacheDirectory = Path.Combine(Path.GetTempPath(), "volvo-mcp-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeVolvo _volvo = new();
    private readonly string _redirectUri = $"http://localhost:{FreePort()}/callback";

    public StdioLoginTests() => _volvo.RedirectUris.Add(_redirectUri);

    private string CachePath => Path.Combine(_cacheDirectory, "tokens.json");

    public void Dispose()
    {
        if (Directory.Exists(_cacheDirectory))
            Directory.Delete(_cacheDirectory, recursive: true);
    }

    [Fact]
    public async Task The_sign_in_is_kept_for_the_server()
    {
        var browser = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var host = CreateLogin(browser).Build();
        var output = new StringWriter();

        var login = StdioLogin.RunAsync(host, output);

        // The browser opens Volvo ID's sign-in page for this application, coming back to the local redirect URI.
        if (await Task.WhenAny(browser.Task, login, Task.Delay(TimeSpan.FromSeconds(10))) != browser.Task)
            Assert.Fail($"No browser: {(login.IsCompleted ? $"login ended with {await login}: {output}" : "the login is still waiting")}");
        var signInPage = await browser.Task;
        var query = QueryHelpers.ParseQuery(signInPage.Query);
        Assert.StartsWith(FakeVolvo.AuthorizationEndpoint + "?", signInPage.ToString());
        Assert.Equal("volvo-client", query["client_id"]);
        Assert.Equal(_redirectUri, query["redirect_uri"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Contains("location:read", query["scope"].ToString().Split(' '));

        // The user signs in; Volvo ID sends the browser back to the login, which listens on the redirect URI.
        using var back = await new HttpClient().GetAsync(QueryHelpers.AddQueryString(_redirectUri, new Dictionary<string, string?>
        {
            ["code"] = $"code-for:user-1:{query["nonce"]}",
            ["state"] = query["state"],
            ["iss"] = FakeVolvo.Issuer,
        }));

        Assert.True(await login.WaitAsync(TimeSpan.FromSeconds(10)) == 0, $"The login failed: {output}");
        Assert.Contains("Signed in as user-1@example.test", output.ToString());

        // The server, without a configured refresh token, refreshes with the one from the sign-in.
        var server = StdioServer.Build(Configure(StdioServer.CreateBuilder(Args())));
        using (server)
            Assert.StartsWith("volvo-access-user-1-", await server.Services.GetRequiredService<Api.Authentication.IVolvoTokenSource>().GetAccessTokenAsync());
        Assert.Equal("volvo-refresh-user-1-1", _volvo.TokenRequests.Last()["refresh_token"]);
    }

    [Fact]
    public async Task Without_client_credentials_it_says_what_to_set()
    {
        using var host = Configure(StdioLogin.CreateBuilder([.. Args(), "--Volvo:ClientSecret="])).Build();
        var output = new StringWriter();

        Assert.Equal(1, await StdioLogin.RunAsync(host, output));
        Assert.Contains("Set Volvo:ClientId and Volvo:ClientSecret", output.ToString());
    }

    [Fact]
    public void Only_a_local_http_redirect_uri_is_accepted() =>
        Assert.Throws<InvalidOperationException>(() => StdioLogin.CreateBuilder([.. Args(), "--Volvo:LoginRedirectUri=https://example.com/callback"]));

    /// <summary>The login, with the browser replaced by <paramref name="browser"/>, which receives the page it would open.</summary>
    private HostApplicationBuilder CreateLogin(TaskCompletionSource<Uri> browser)
    {
        var builder = Configure(StdioLogin.CreateBuilder(Args()));
        builder.Services.AddOpenIddict().AddClient(options =>
        {
            var launch = OpenIddictClientSystemIntegrationHandlers.Authentication.LaunchSystemBrowser.Descriptor;
            options.RemoveEventHandler(launch);
            options.AddEventHandler<ApplyAuthorizationRequestContext>(handler => handler
                .UseInlineHandler(context =>
                {
                    browser.SetResult(new Uri(QueryHelpers.AddQueryString(context.AuthorizationEndpoint,
                        context.Request.GetParameters().Select(p => KeyValuePair.Create(p.Key, (string?)p.Value)))));
                    context.HandleRequest();
                    return default;
                })
                .SetOrder(launch.Order));
        });
        return builder;
    }

    private HostApplicationBuilder Configure(HostApplicationBuilder builder)
    {
        builder.Services.PostConfigureAll<HttpClientFactoryOptions>(options =>
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = _volvo));
        return builder;
    }

    private string[] Args() =>
    [
        $"--Volvo:VolvoIdIssuer={FakeVolvo.Issuer}",
        "--Volvo:ApiKey=api-key", "--Volvo:ClientId=volvo-client", "--Volvo:ClientSecret=volvo-secret",
        "--Volvo:AccessToken=", "--Volvo:RefreshToken=",
        $"--Volvo:TokenCachePath={CachePath}",
        $"--Volvo:LoginRedirectUri={_redirectUri}",
    ];

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
