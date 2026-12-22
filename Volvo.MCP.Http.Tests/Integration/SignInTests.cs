using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Volvo.MCP.Http.Tests.Integration;

public sealed class SignInTests
{
    [Fact]
    public async Task An_unauthenticated_request_is_pointed_to_the_resource_metadata()
    {
        await using var server = await HttpServerHarness.StartAsync();

        using var response = await server.McpAsync(null, "tools/list");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var challenge = response.Headers.WwwAuthenticate.ToString();
        var metadataUrl = System.Text.RegularExpressions.Regex.Match(challenge, "resource_metadata=\"([^\"]+)\"").Groups[1].Value;
        Assert.StartsWith(HttpServerHarness.PublicUrl, metadataUrl);

        var metadata = await HttpServerHarness.ReadJsonAsync(await server.Client.GetAsync(metadataUrl));
        Assert.Equal("https://volvo.test/mcp", metadata.GetProperty("resource").GetString());
        Assert.Equal("https://volvo.test", metadata.GetProperty("authorization_servers")[0].GetString());
    }

    [Fact]
    public async Task The_authorization_server_metadata_describes_a_PKCE_only_public_client_flow()
    {
        await using var server = await HttpServerHarness.StartAsync();

        var metadata = await HttpServerHarness.ReadJsonAsync(await server.Client.GetAsync("/.well-known/oauth-authorization-server"));

        Assert.Equal("https://volvo.test", metadata.GetProperty("issuer").GetString());
        Assert.Equal("https://volvo.test/authorize", metadata.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("https://volvo.test/token", metadata.GetProperty("token_endpoint").GetString());
        Assert.Equal("https://volvo.test/register", metadata.GetProperty("registration_endpoint").GetString());
        Assert.Equal(["S256"], metadata.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["none"], metadata.GetProperty("token_endpoint_auth_methods_supported").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task The_metadata_names_the_public_url_behind_a_reverse_proxy()
    {
        await using var server = await HttpServerHarness.StartAsync();

        // The proxy terminates TLS and forwards to the server's internal address.
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://volvo-mcp.internal:8080/.well-known/oauth-authorization-server");
        var metadata = await HttpServerHarness.ReadJsonAsync(await server.Client.SendAsync(request));

        Assert.Equal("https://volvo.test", metadata.GetProperty("issuer").GetString());
        Assert.Equal("https://volvo.test/authorize", metadata.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("https://volvo.test/token", metadata.GetProperty("token_endpoint").GetString());
        Assert.Equal("https://volvo.test/register", metadata.GetProperty("registration_endpoint").GetString());
    }

    [Fact]
    public async Task The_Volvo_callback_works_behind_a_reverse_proxy()
    {
        await using var server = await HttpServerHarness.StartAsync();
        server.CallbackBase = "http://volvo-mcp.internal:8080";

        var tokens = await server.GetTokensAsync();

        Assert.False(string.IsNullOrEmpty(tokens.GetProperty("access_token").GetString()));
    }

    [Fact]
    public async Task An_MCP_client_signs_in_and_its_tool_calls_use_the_users_own_Volvo_token()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(HttpServerHarness.PublicUrl + "/mcp"),
            OAuth = new ClientOAuthOptions
            {
                RedirectUri = new Uri(HttpServerHarness.ClientRedirectUri),
                DynamicClientRegistration = new DynamicClientRegistrationOptions { ClientName = "SDK test client" },
                AuthorizationCallbackHandler = async (context, _) =>
                {
                    var back = QueryHelpers.ParseQuery((await server.SignInAsync(context.AuthorizationUri.PathAndQuery, "user-1")).Query);
                    return new AuthorizationResult { Code = back["code"], State = back["state"], Iss = back["iss"] };
                },
            },
        }, server.Client, NullLoggerFactory.Instance, ownsHttpClient: false);

        await using var client = await McpClient.CreateAsync(transport);
        var tools = await client.ListToolsAsync();
        Assert.Contains(tools, tool => tool.Name == "get_vehicle_location");

        // No VIN: the server uses the only vehicle on user-1's account.
        var result = await client.CallToolAsync("get_vehicle_location");

        Assert.NotEqual(true, result.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("57.71", text);

        // The location call used user-1's own Volvo access token from the sign-in.
        var locationCall = Assert.Single(server.Volvo.ApiRequests, r => r.RequestUri!.AbsolutePath.EndsWith("/location"));
        Assert.Equal("/location/v1/vehicles/VIN1/location", locationCall.RequestUri!.AbsolutePath);
        Assert.StartsWith("volvo-access-user-1-", locationCall.Headers.Authorization!.Parameter);
    }

    [Fact]
    public async Task Cancelling_on_the_consent_page_sends_access_denied_back_to_the_client()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var clientId = await server.RegisterClientAsync();
        var fields = await server.OpenConsentAsync(HttpServerHarness.AuthorizeUrl(clientId, HttpServerHarness.NewVerifier()));

        using var response = await server.SubmitConsentAsync(fields, "deny");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.StartsWith(HttpServerHarness.ClientRedirectUri, location.ToString());
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal("access_denied", query["error"]);
        Assert.Equal("client-state", query["state"]);
        Assert.Empty(server.Volvo.TokenRequests);
    }

    [Fact]
    public async Task Declining_at_Volvo_ID_sends_access_denied_back_to_the_client()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var clientId = await server.RegisterClientAsync();
        var fields = await server.OpenConsentAsync(HttpServerHarness.AuthorizeUrl(clientId, HttpServerHarness.NewVerifier()));
        using var toVolvo = await server.SubmitConsentAsync(fields);

        using var declined = await server.ReturnErrorFromVolvoAsync(toVolvo.Headers.Location!, "access_denied");
        using var response = await server.FollowAsync(declined);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var query = QueryHelpers.ParseQuery(response.Headers.Location!.Query);
        Assert.StartsWith(HttpServerHarness.ClientRedirectUri, response.Headers.Location!.ToString());
        Assert.Equal("access_denied", query["error"]);
        Assert.Equal("client-state", query["state"]);
    }

    [Fact]
    public async Task A_changed_consent_form_is_validated_again()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var clientId = await server.RegisterClientAsync();
        var fields = await server.OpenConsentAsync(HttpServerHarness.AuthorizeUrl(clientId, HttpServerHarness.NewVerifier()));
        fields["redirect_uri"] = "https://attacker.example/callback";

        using var response = await server.SubmitConsentAsync(fields);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task A_sign_in_only_finishes_the_request_it_was_for()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var clientId = await server.RegisterClientAsync();
        var fields = await server.OpenConsentAsync(HttpServerHarness.AuthorizeUrl(clientId, HttpServerHarness.NewVerifier()));
        using var toVolvo = await server.SubmitConsentAsync(fields);
        using var signedIn = await server.ReturnFromVolvoAsync(toVolvo.Headers.Location!, "user-1");
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);

        // With the sign-in cookie, another request, even from the same client, gets the consent page instead of a code.
        var other = HttpServerHarness.AuthorizeUrl(clientId, HttpServerHarness.NewVerifier(), state: "other-state");
        Assert.NotEmpty(await server.OpenConsentAsync(other));
    }

    [Fact]
    public async Task The_consent_form_cannot_be_submitted_from_another_browser()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var clientId = await server.RegisterClientAsync();
        var fields = await server.OpenConsentAsync(HttpServerHarness.AuthorizeUrl(clientId, HttpServerHarness.NewVerifier()));
        server.ClearCookies();

        using var response = await server.SubmitConsentAsync(fields);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_Volvo_callback_must_return_to_the_browser_that_started_the_sign_in()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var clientId = await server.RegisterClientAsync();
        var fields = await server.OpenConsentAsync(HttpServerHarness.AuthorizeUrl(clientId, HttpServerHarness.NewVerifier()));
        using var toVolvo = await server.SubmitConsentAsync(fields);
        server.ClearCookies();

        using var response = await server.ReturnFromVolvoAsync(toVolvo.Headers.Location!, "user-1");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(server.Volvo.TokenRequests);
    }

    [Fact]
    public async Task A_user_who_is_not_allowed_is_shown_their_user_id_and_gets_no_code()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var clientId = await server.RegisterClientAsync();
        var fields = await server.OpenConsentAsync(HttpServerHarness.AuthorizeUrl(clientId, HttpServerHarness.NewVerifier()));
        using var toVolvo = await server.SubmitConsentAsync(fields);

        using var response = await server.ReturnFromVolvoAsync(toVolvo.Headers.Location!, "user-2");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("user-2", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Users_can_be_allowed_by_email()
    {
        await using var server = await HttpServerHarness.StartAsync(
            "--Volvo:AllowedUsers:0=USER-2@example.test", "--Volvo:Scopes=openid email location:read");

        var tokens = await server.GetTokensAsync("user-2");

        using var response = await server.McpAsync(tokens.GetProperty("access_token").GetString(), "tools/list");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task An_authorization_code_needs_the_matching_verifier_and_works_once()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var clientId = await server.RegisterClientAsync();
        var verifier = HttpServerHarness.NewVerifier();
        var code = QueryHelpers.ParseQuery((await server.SignInAsync(HttpServerHarness.AuthorizeUrl(clientId, verifier))).Query)["code"].ToString();
        Dictionary<string, string> Form(string v) => new()
        {
            ["grant_type"] = "authorization_code", ["client_id"] = clientId, ["code"] = code, ["code_verifier"] = v,
            ["redirect_uri"] = HttpServerHarness.ClientRedirectUri,
        };

        using var wrongVerifier = await server.TokenAsync(Form(HttpServerHarness.NewVerifier()));
        Assert.Equal(HttpStatusCode.BadRequest, wrongVerifier.StatusCode);
        Assert.Equal("invalid_grant", (await HttpServerHarness.ReadJsonAsync(wrongVerifier)).GetProperty("error").GetString());

        // Without the verifier the code is worthless; with it, it works once.
        using var redeemed = await server.TokenAsync(Form(verifier));
        Assert.Equal(HttpStatusCode.OK, redeemed.StatusCode);
        using var again = await server.TokenAsync(Form(verifier));
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Fact]
    public async Task A_code_cannot_be_redeemed_twice()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var clientId = await server.RegisterClientAsync();
        var verifier = HttpServerHarness.NewVerifier();
        var code = QueryHelpers.ParseQuery((await server.SignInAsync(HttpServerHarness.AuthorizeUrl(clientId, verifier))).Query)["code"].ToString();
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["client_id"] = clientId, ["code"] = code, ["code_verifier"] = verifier,
            ["redirect_uri"] = HttpServerHarness.ClientRedirectUri,
        };

        using var first = await server.TokenAsync(form);
        using var second = await server.TokenAsync(form);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
    }

    [Fact]
    public async Task Refresh_tokens_rotate()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var clientId = await server.RegisterClientAsync();
        var verifier = HttpServerHarness.NewVerifier();
        var code = QueryHelpers.ParseQuery((await server.SignInAsync(HttpServerHarness.AuthorizeUrl(clientId, verifier))).Query)["code"].ToString();
        var tokens = await HttpServerHarness.ReadJsonAsync(await server.TokenAsync(new()
        {
            ["grant_type"] = "authorization_code", ["client_id"] = clientId, ["code"] = code, ["code_verifier"] = verifier,
            ["redirect_uri"] = HttpServerHarness.ClientRedirectUri,
        }));
        var refreshToken = tokens.GetProperty("refresh_token").GetString()!;
        Dictionary<string, string> Refresh(string token) => new()
        {
            ["grant_type"] = "refresh_token", ["client_id"] = clientId, ["refresh_token"] = token,
        };

        using var refreshed = await server.TokenAsync(Refresh(refreshToken));
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var newTokens = await HttpServerHarness.ReadJsonAsync(refreshed);
        using var tools = await server.McpAsync(newTokens.GetProperty("access_token").GetString(), "tools/list");
        Assert.Equal(HttpStatusCode.OK, tools.StatusCode);

        using var reused = await server.TokenAsync(Refresh(refreshToken));
        Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);
    }

    [Fact]
    public async Task A_refresh_token_only_works_for_the_client_it_was_issued_to()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var tokens = await server.GetTokensAsync();
        var otherClient = await server.RegisterClientAsync();

        using var response = await server.TokenAsync(new()
        {
            ["grant_type"] = "refresh_token", ["client_id"] = otherClient, ["refresh_token"] = tokens.GetProperty("refresh_token").GetString()!,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("http://evil.example/callback", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https://client.example/callback#fragment", false)]
    [InlineData("relative/callback", false)]
    [InlineData("https://claude.ai/api/mcp/auth_callback", true)]
    [InlineData("http://localhost:33418/callback", true)]
    [InlineData("http://[::1]:33418/callback", true)]
    [InlineData("cursor://anysphere.cursor-retrieval/oauth/callback", true)]
    public async Task Registration_only_accepts_safe_redirect_uris(string redirectUri, bool accepted)
    {
        await using var server = await HttpServerHarness.StartAsync();

        using var response = await server.Client.PostAsync("/register",
            new StringContent(JsonSerializer.Serialize(new { redirect_uris = new[] { redirectUri } }), Encoding.UTF8, "application/json"));

        Assert.Equal(accepted ? HttpStatusCode.Created : HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_unregistered_redirect_uri_gets_an_error_page_instead_of_a_redirect()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var clientId = await server.RegisterClientAsync();

        using var response = await server.Client.GetAsync(
            HttpServerHarness.AuthorizeUrl(clientId, HttpServerHarness.NewVerifier(), "https://attacker.example/callback"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
    }

    [Theory]
    [InlineData("code_challenge_method=plain")]
    [InlineData("code_challenge=")]
    public async Task Authorization_without_S256_PKCE_is_refused(string replacement)
    {
        await using var server = await HttpServerHarness.StartAsync();
        var clientId = await server.RegisterClientAsync();
        var url = HttpServerHarness.AuthorizeUrl(clientId, HttpServerHarness.NewVerifier());
        url = replacement.StartsWith("code_challenge=")
            ? System.Text.RegularExpressions.Regex.Replace(url, "code_challenge=[^&]*", replacement)
            : url.Replace("code_challenge_method=S256", replacement);

        using var response = await server.Client.GetAsync(url);

        // Refused before a consent page is shown: either sent back to the client or shown as an error page.
        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Redirect, response.StatusCode.ToString());
        if (response.StatusCode == HttpStatusCode.Redirect)
            Assert.Equal("invalid_request", QueryHelpers.ParseQuery(response.Headers.Location!.Query)["error"]);
        Assert.DoesNotContain("Continue to Volvo ID", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task When_Volvo_ID_withdraws_the_sign_in_the_users_tokens_are_revoked()
    {
        await using var server = await HttpServerHarness.StartAsync();
        server.Volvo.AccessTokenLifetimeSeconds = 30; // Inside the refresh margin: the next call refreshes.
        var accessToken = (await server.GetTokensAsync()).GetProperty("access_token").GetString();
        server.Volvo.RejectRefreshTokens = true;

        using var call = await server.McpAsync(accessToken, "tools/call", new { name = "get_vehicle_location", arguments = new { vin = "VIN1" } });

        var result = (await HttpServerHarness.ReadRpcAsync(call)).GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Contains("sign in again", result.GetProperty("content")[0].GetProperty("text").GetString());

        using var next = await server.McpAsync(accessToken, "tools/list");
        Assert.Equal(HttpStatusCode.Unauthorized, next.StatusCode);
    }

    [Fact]
    public async Task The_Volvo_refresh_token_is_rotated_and_stored()
    {
        await using var server = await HttpServerHarness.StartAsync();
        server.Volvo.AccessTokenLifetimeSeconds = 30;
        var accessToken = (await server.GetTokensAsync()).GetProperty("access_token").GetString();

        using var first = await server.McpAsync(accessToken, "tools/call", new { name = "get_vehicle_location", arguments = new { vin = "VIN1" } });
        using var second = await server.McpAsync(accessToken, "tools/call", new { name = "get_vehicle_location", arguments = new { vin = "VIN1" } });

        var refreshes = server.Volvo.TokenRequests.Where(f => f["grant_type"] == "refresh_token").Select(f => f["refresh_token"]).ToList();
        Assert.Equal(["volvo-refresh-user-1-1", "volvo-refresh-user-1-2"], refreshes);
    }
}
