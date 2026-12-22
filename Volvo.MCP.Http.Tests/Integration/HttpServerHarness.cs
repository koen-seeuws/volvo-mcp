using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;

namespace Volvo.MCP.Http.Tests.Integration;

/// <summary>
/// Runs the http server's Program.cs in memory against <see cref="FakeVolvo"/>, and walks through the sign-in like a browser would.
/// </summary>
internal sealed partial class HttpServerHarness : IAsyncDisposable
{
    public const string PublicUrl = "https://volvo.test";
    public const string ClientRedirectUri = "http://127.0.0.1:7777/callback";

    private readonly string _dataPath = Path.Combine(Path.GetTempPath(), "volvo-mcp-tests", Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string> _cookies = new();
    private Server[] _servers = [];

    public FakeVolvo Volvo { get; } = new();

    /// <summary>Where the browser's requests arrive: the public URL, or, behind a reverse proxy, an internal address.</summary>
    public string CallbackBase { get; set; } = PublicUrl;

    /// <summary>A client of the server; it does not follow redirects.</summary>
    public HttpClient Client { get; private set; } = null!;

    /// <summary>Starts one server in Development, with a SQLite database of its own.</summary>
    public static Task<HttpServerHarness> StartAsync(params string[] extraArgs)
    {
        var harness = new HttpServerHarness();
        return harness.StartAsync(1, Environments.Development, [$"--Volvo:DataPath={harness._dataPath}", .. extraArgs]);
    }

    /// <summary>
    /// Starts several servers at once on the same PostgreSQL database. <see cref="Client"/> sends each request to the next
    /// server, like a load balancer.
    /// </summary>
    public static Task<HttpServerHarness> StartOnPostgresAsync(string connectionString, int servers = 2) =>
        new HttpServerHarness().StartAsync(servers, Environments.Production, [$"--Volvo:ConnectionString={connectionString}"]);

    private async Task<HttpServerHarness> StartAsync(int servers, string environment, string[] extraArgs)
    {
        string[] args =
        [
            $"--Volvo:PublicUrl={PublicUrl}",
            "--Volvo:ApiKey=api-key",
            "--Volvo:ClientId=volvo-client",
            "--Volvo:ClientSecret=volvo-secret",
            $"--Volvo:VolvoIdIssuer={FakeVolvo.Issuer}",
            $"--Volvo:BaseUrl={FakeVolvo.ApiBaseUrl}",
            // Whatever the local appsettings.json says, only the users a test names may sign in.
            .. extraArgs.Any(a => a.Contains("AllowAllUsers")) ? Array.Empty<string>() : ["--Volvo:AllowAllUsers=false"],
            .. extraArgs.Any(a => a.Contains("AllowedUsers") || a.Contains("AllowAllUsers"))
                ? Array.Empty<string>()
                : ["--Volvo:AllowedUsers:0=user-1"],
            .. extraArgs,
        ];

        _servers = [.. Enumerable.Range(0, servers).Select(_ => new Server(environment, args, Volvo))];
        // Asking for its handler starts a server; they start at the same time.
        Client = new HttpClient(new LoadBalancer(await Task.WhenAll(_servers.Select(server => Task.Run(() => server.Server.CreateHandler())))))
        {
            BaseAddress = new Uri(PublicUrl),
        };
        return this;
    }

    /// <summary>Program.cs with these settings, without a network: requests come from the test, and those to Volvo go to the fake.</summary>
    private sealed class Server(string environment, string[] args, FakeVolvo volvo) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            foreach (var setting in args.Select(arg => arg.TrimStart('-').Split('=', 2)))
                builder.UseSetting(setting[0], setting[1]);

            // The developer's own settings and user secrets, which Development reads, stay out of the tests.
            builder.ConfigureAppConfiguration(configuration =>
            {
                foreach (var source in configuration.Sources.OfType<JsonConfigurationSource>().Where(s => s.Path != "appsettings.json").ToList())
                    configuration.Sources.Remove(source);
            });
            // After OpenIddict's own HTTP client setup, so its requests to Volvo ID reach the fake too.
            builder.ConfigureTestServices(services => services.PostConfigureAll<HttpClientFactoryOptions>(options =>
                options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = volvo)));
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        foreach (var server in _servers)
            await server.DisposeAsync();
        if (Directory.Exists(_dataPath))
            Directory.Delete(_dataPath, recursive: true);
    }

    // OAuth steps

    public async Task<string> RegisterClientAsync(string redirectUri = ClientRedirectUri)
    {
        using var response = await Client.PostAsync("/register", Json(new { redirect_uris = new[] { redirectUri }, client_name = "Test client" }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("client_id").GetString()!;
    }

    public static string NewVerifier() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string Challenge(string verifier) => Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    public static string AuthorizeUrl(string clientId, string verifier, string redirectUri = ClientRedirectUri, string state = "client-state") =>
        QueryHelpers.AddQueryString("/authorize", new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["code_challenge"] = Challenge(verifier),
            ["code_challenge_method"] = "S256",
            ["state"] = state,
            ["resource"] = PublicUrl + "/mcp",
        });

    /// <summary>Opens the consent page and returns its form fields.</summary>
    public async Task<Dictionary<string, string>> OpenConsentAsync(string authorizeUrl)
    {
        using var response = await SendAsync(HttpMethod.Get, authorizeUrl);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, html);
        Assert.Contains("default-src 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
        return HiddenInput().Matches(html).ToDictionary(m => WebUtility.HtmlDecode(m.Groups["name"].Value), m => WebUtility.HtmlDecode(m.Groups["value"].Value));
    }

    /// <summary>Submits the consent form; returns the response (a redirect to Volvo ID, or to the client when cancelled).</summary>
    public Task<HttpResponseMessage> SubmitConsentAsync(Dictionary<string, string> fields, string decision = "approve") =>
        SendAsync(HttpMethod.Post, "/authorize", new FormUrlEncodedContent(new Dictionary<string, string>(fields) { ["decision"] = decision }));

    /// <summary>Follows a redirect back to this server, as the browser would; returns the next response.</summary>
    public async Task<HttpResponseMessage> FollowAsync(HttpResponseMessage redirect)
    {
        Assert.True(redirect.StatusCode == HttpStatusCode.Redirect, await redirect.Content.ReadAsStringAsync());
        var location = redirect.Headers.Location!;
        Assert.StartsWith(PublicUrl + "/", location.ToString());
        return await SendAsync(HttpMethod.Get, location.PathAndQuery);
    }

    /// <summary>Plays Volvo ID: sends the browser back to the server's callback, signed in as <paramref name="userId"/>.</summary>
    public Task<HttpResponseMessage> ReturnFromVolvoAsync(Uri volvoAuthorizeUrl, string userId)
    {
        var query = QueryHelpers.ParseQuery(volvoAuthorizeUrl.Query);
        Assert.StartsWith(FakeVolvo.AuthorizationEndpoint + "?", volvoAuthorizeUrl.ToString());
        Assert.Equal("volvo-client", query["client_id"]);
        Assert.Equal(PublicUrl + "/oauth/volvo/callback", query["redirect_uri"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Subset(query["scope"].ToString().Split(' ').ToHashSet(), new HashSet<string> { "openid", "location:read" });
        return SendAsync(HttpMethod.Get, QueryHelpers.AddQueryString(CallbackBase + "/oauth/volvo/callback", new Dictionary<string, string?>
        {
            ["code"] = $"code-for:{userId}:{query["nonce"]}",
            ["state"] = query["state"],
            ["iss"] = FakeVolvo.Issuer,
        }));
    }

    /// <summary>Plays Volvo ID refusing the sign-in with <paramref name="error"/>.</summary>
    public Task<HttpResponseMessage> ReturnErrorFromVolvoAsync(Uri volvoAuthorizeUrl, string error) =>
        SendAsync(HttpMethod.Get, QueryHelpers.AddQueryString("/oauth/volvo/callback", new Dictionary<string, string?>
        {
            ["error"] = error,
            ["state"] = QueryHelpers.ParseQuery(volvoAuthorizeUrl.Query)["state"],
            ["iss"] = FakeVolvo.Issuer,
        }));

    /// <summary>The whole browser part of the sign-in; returns the URL the client is sent back to.</summary>
    public async Task<Uri> SignInAsync(string authorizeUrl, string userId = "user-1")
    {
        var fields = await OpenConsentAsync(authorizeUrl);
        using var toVolvo = await SubmitConsentAsync(fields);
        Assert.Equal(HttpStatusCode.Redirect, toVolvo.StatusCode);
        using var toAuthorize = await ReturnFromVolvoAsync(toVolvo.Headers.Location!, userId);
        using var back = await FollowAsync(toAuthorize);
        Assert.True(back.StatusCode == HttpStatusCode.Redirect, await back.Content.ReadAsStringAsync());
        return back.Headers.Location!;
    }

    /// <summary>Registers a client, signs in and redeems the code: returns the token response.</summary>
    public async Task<JsonElement> GetTokensAsync(string userId = "user-1")
    {
        var clientId = await RegisterClientAsync();
        var verifier = NewVerifier();
        var back = await SignInAsync(AuthorizeUrl(clientId, verifier), userId);
        using var response = await TokenAsync(new()
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = clientId,
            ["code"] = QueryHelpers.ParseQuery(back.Query)["code"]!,
            ["code_verifier"] = verifier,
            ["redirect_uri"] = ClientRedirectUri,
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tokens = await ReadJsonAsync(response);
        return tokens;
    }

    public Task<HttpResponseMessage> TokenAsync(Dictionary<string, string> form) =>
        Client.PostAsync("/token", new FormUrlEncodedContent(form));

    /// <summary>Sends a JSON-RPC request to the MCP endpoint.</summary>
    public async Task<HttpResponseMessage> McpAsync(string? accessToken, string method, object? parameters = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = Json(new { jsonrpc = "2.0", id = 1, method, @params = parameters ?? new { } }),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (accessToken is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await Client.SendAsync(request);
    }

    /// <summary>Reads a JSON-RPC result from a response that may be an event stream.</summary>
    public static async Task<JsonElement> ReadRpcAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        var json = text.TrimStart().StartsWith('{')
            ? text
            : text.Split('\n').Where(l => l.StartsWith("data:")).Select(l => l["data:".Length..].Trim()).Last();
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    /// <summary>Whether a tools/call response is a tool error (successful results leave isError out).</summary>
    public static async Task<bool> IsToolErrorAsync(HttpResponseMessage response) =>
        (await ReadRpcAsync(response)).GetProperty("result").TryGetProperty("isError", out var isError) && isError.GetBoolean();

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    /// <summary>Forgets the browser's cookies, as if another browser continued.</summary>
    public void ClearCookies() => _cookies.Clear();

    // A minimal cookie jar, since the test client keeps no cookies.

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        if (_cookies.Count > 0)
            request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));

        var response = await Client.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            foreach (var setCookie in setCookies)
            {
                var pair = setCookie.Split(';')[0].Split('=', 2);
                var expired = setCookie.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase) || pair[1].Length == 0;
                if (expired)
                    _cookies.Remove(pair[0]);
                else
                    _cookies[pair[0]] = pair[1];
            }
        }

        return response;
    }

    /// <summary>Sends each request to the next server.</summary>
    private sealed class LoadBalancer(HttpMessageHandler[] servers) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker[] _servers = [.. servers.Select(server => new HttpMessageInvoker(server))];
        private int _next = -1;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _servers[Interlocked.Increment(ref _next) % _servers.Length].SendAsync(request, cancellationToken);
    }

    private static StringContent Json(object value) => new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

    [GeneratedRegex("""<input type="hidden" name="(?<name>[^"]+)" value="(?<value>[^"]*)"\s*/?>""")]
    private static partial Regex HiddenInput();
}
