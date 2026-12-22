using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Volvo.MCP.Http.Tests;

/// <summary>
/// Stands in for Volvo ID (discovery, keys and token endpoint) and the Volvo APIs. A sign-in code
/// <c>code-for:{userId}:{nonce}</c> signs in that user; access tokens look like <c>volvo-access-{userId}-{n}</c>.
/// </summary>
internal sealed class FakeVolvo : HttpMessageHandler
{
    public const string Issuer = "https://volvoid.test";
    public const string TokenEndpoint = Issuer + "/token";
    public const string AuthorizationEndpoint = Issuer + "/auth";
    private const string KeysEndpoint = Issuer + "/certs";

    // One key for every test: creating an RSA key takes a while. Its public half is exported once: exporting it while
    // tests running in parallel sign with it sometimes yields a wrong key, and then a valid identity token is refused.
    private static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "fake-volvo-id" };
    private static readonly RSAParameters PublicKey = SigningKey.Rsa.ExportParameters(includePrivateParameters: false);
    public const string ApiBaseUrl = "https://api.volvo.test/";

    private int _issued;

    /// <summary>Every request, with the form or body it carried.</summary>
    public ConcurrentQueue<(HttpRequestMessage Request, string? Body)> Requests { get; } = new();

    /// <summary>The redirect URIs registered for the application: the http server's, and any a test adds.</summary>
    public HashSet<string> RedirectUris { get; } = ["https://volvo.test/oauth/volvo/callback"];

    /// <summary>Vehicles per user.</summary>
    public Dictionary<string, string[]> Vehicles { get; } = new() { ["user-1"] = ["VIN1"], ["user-2"] = ["VIN2"] };

    /// <summary>Lifetime Volvo ID gives access tokens.</summary>
    public int AccessTokenLifetimeSeconds { get; set; } = 1800;

    /// <summary>When set, Volvo ID refuses refresh tokens with invalid_grant.</summary>
    public bool RejectRefreshTokens { get; set; }

    /// <summary>How long Volvo ID takes to answer a token request.</summary>
    public TimeSpan TokenDelay { get; set; }

    /// <summary>Whether identity tokens name the user's email address, which they only do for applications that have it enabled.</summary>
    public bool SendsEmail { get; set; } = true;

    /// <summary>Access tokens the Volvo APIs no longer accept, although they have not expired.</summary>
    public ConcurrentDictionary<string, bool> WithdrawnAccessTokens { get; } = new();

    /// <summary>Refresh tokens that were used: Volvo ID rotates them, so each works once.</summary>
    private readonly ConcurrentDictionary<string, bool> _usedRefreshTokens = new();

    public IEnumerable<HttpRequestMessage> ApiRequests => Requests.Select(r => r.Request).Where(r => r.RequestUri!.Host == "api.volvo.test");

    public IEnumerable<IDictionary<string, string>> TokenRequests => Requests
        .Where(r => r.Request.RequestUri!.ToString() == TokenEndpoint)
        .Select(r => (IDictionary<string, string>)QueryHelpers.ParseQuery(r.Body).ToDictionary(p => p.Key, p => p.Value.ToString()));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue((request, body));
        if (request.RequestUri!.ToString() == TokenEndpoint)
            await Task.Delay(TokenDelay, cancellationToken);

        var response = Answer(request, body);
        response.RequestMessage = request; // as a real handler does
        return response;
    }

    private HttpResponseMessage Answer(HttpRequestMessage request, string? body)
    {
        switch (request.RequestUri!.ToString())
        {
            case Issuer + "/.well-known/openid-configuration":
                return Json(new Dictionary<string, object>
                {
                    ["issuer"] = Issuer,
                    ["authorization_endpoint"] = AuthorizationEndpoint,
                    ["token_endpoint"] = TokenEndpoint,
                    ["jwks_uri"] = KeysEndpoint,
                    ["response_types_supported"] = new[] { "code" },
                    ["grant_types_supported"] = new[] { "authorization_code", "refresh_token" },
                    ["code_challenge_methods_supported"] = new[] { "plain", "S256" },
                    ["token_endpoint_auth_methods_supported"] = new[] { "client_secret_basic", "client_secret_post" },
                    ["id_token_signing_alg_values_supported"] = new[] { "RS256" },
                    ["subject_types_supported"] = new[] { "public" },
                    ["authorization_response_iss_parameter_supported"] = true,
                });

            case KeysEndpoint:
                var key = PublicKey;
                return Json(new
                {
                    keys = new[]
                    {
                        new { kty = "RSA", use = "sig", alg = "RS256", kid = SigningKey.KeyId, n = Base64Url.EncodeToString(key.Modulus), e = Base64Url.EncodeToString(key.Exponent) },
                    },
                });

            case TokenEndpoint:
                return Token(request, QueryHelpers.ParseQuery(body));
        }

        var user = UserOf(request);
        if (user is null)
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);

        var path = request.RequestUri.AbsolutePath;
        var vins = Vehicles.GetValueOrDefault(user, []);
        if (path == "/connected-vehicle/v2/vehicles")
            return Json(new { data = vins.Select(vin => new { vin }) });

        if (path.StartsWith("/location/v1/vehicles/") && path.EndsWith("/location"))
        {
            var vin = path.Split('/')[4];
            return vins.Contains(vin)
                ? Json(new
                {
                    data = new
                    {
                        type = "Feature",
                        properties = new { timestamp = "2026-12-10T11:00:00Z", heading = "90" },
                        geometry = new { type = "Point", coordinates = new[] { 11.97, 57.71, 0.0 } },
                    },
                })
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private HttpResponseMessage Token(HttpRequestMessage request, Dictionary<string, Microsoft.Extensions.Primitives.StringValues> form)
    {
        if (request.Headers.Authorization?.Parameter != Convert.ToBase64String(Encoding.UTF8.GetBytes("volvo-client:volvo-secret")))
            return Json(new { error = "invalid_client" }, HttpStatusCode.Unauthorized);

        string user;
        string? idToken = null;
        switch (form["grant_type"].ToString())
        {
            case "authorization_code":
                var code = form["code"].ToString().Split(':');
                if (code is not ["code-for", _, _] || !RedirectUris.Contains(form["redirect_uri"].ToString()) ||
                    string.IsNullOrEmpty(form["code_verifier"]))
                    return Json(new { error = "invalid_grant" }, HttpStatusCode.BadRequest);
                user = code[1];
                idToken = IdToken(user, nonce: code[2]);
                break;

            case "refresh_token":
                var refresh = form["refresh_token"].ToString();
                if (RejectRefreshTokens || !refresh.StartsWith("volvo-refresh-") || !_usedRefreshTokens.TryAdd(refresh, true))
                    return Json(new { error = "invalid_grant" }, HttpStatusCode.BadRequest);
                user = refresh["volvo-refresh-".Length..refresh.LastIndexOf('-')];
                // Like Keycloak, a refresh also renews the identity token, which keeps the nonce of the sign-in.
                idToken = IdToken(user, nonce: "from-sign-in");
                break;

            default:
                return Json(new { error = "unsupported_grant_type" }, HttpStatusCode.BadRequest);
        }

        var n = Interlocked.Increment(ref _issued);
        return Json(new
        {
            access_token = $"volvo-access-{user}-{n}",
            token_type = "Bearer",
            refresh_token = $"volvo-refresh-{user}-{n}",
            expires_in = AccessTokenLifetimeSeconds,
            id_token = idToken,
        });
    }

    private string? UserOf(HttpRequestMessage request)
    {
        var token = request.Headers.Authorization?.Parameter;
        if (token is null || !token.StartsWith("volvo-access-") || WithdrawnAccessTokens.ContainsKey(token) || !request.Headers.TryGetValues("vcc-api-key", out var keys) || keys.Single() != "api-key")
            return null;
        return token["volvo-access-".Length..token.LastIndexOf('-')];
    }

    private string IdToken(string user, string nonce) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = Issuer,
        Audience = "volvo-client",
        IssuedAt = DateTime.UtcNow,
        Expires = DateTime.UtcNow.AddMinutes(5),
        Claims = SendsEmail
            ? new Dictionary<string, object> { ["sub"] = user, ["email"] = $"{user}@example.test", ["nonce"] = nonce }
            : new Dictionary<string, object> { ["sub"] = user, ["nonce"] = nonce },
        SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256),
    });

    private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
}
