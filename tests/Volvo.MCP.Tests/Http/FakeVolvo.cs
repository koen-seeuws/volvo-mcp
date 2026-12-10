using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace Volvo.MCP.Tests.Http;

/// <summary>
/// Stands in for Volvo ID (token endpoint) and the Volvo APIs. A sign-in code <c>code-for:{userId}</c>
/// signs in that user; access tokens look like <c>volvo-access-{userId}-{n}</c>.
/// </summary>
internal sealed class FakeVolvo : HttpMessageHandler
{
    public const string TokenEndpoint = "https://volvoid.test/token";
    public const string AuthorizationEndpoint = "https://volvoid.test/auth";
    public const string ApiBaseUrl = "https://api.volvo.test/";

    private int _issued;

    /// <summary>Every request, with the form or body it carried.</summary>
    public ConcurrentQueue<(HttpRequestMessage Request, string? Body)> Requests { get; } = new();

    /// <summary>Vehicles per user.</summary>
    public Dictionary<string, string[]> Vehicles { get; } = new() { ["user-1"] = ["VIN1"], ["user-2"] = ["VIN2"] };

    /// <summary>Lifetime Volvo ID gives access tokens.</summary>
    public int AccessTokenLifetimeSeconds { get; set; } = 1800;

    /// <summary>When set, Volvo ID refuses refresh tokens with invalid_grant.</summary>
    public bool RejectRefreshTokens { get; set; }

    public IEnumerable<HttpRequestMessage> ApiRequests => Requests.Select(r => r.Request).Where(r => r.RequestUri!.Host == "api.volvo.test");

    public IEnumerable<IDictionary<string, string>> TokenRequests => Requests
        .Where(r => r.Request.RequestUri!.ToString() == TokenEndpoint)
        .Select(r => (IDictionary<string, string>)QueryHelpers.ParseQuery(r.Body).ToDictionary(p => p.Key, p => p.Value.ToString()));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue((request, body));

        if (request.RequestUri!.ToString() == TokenEndpoint)
            return Token(request, QueryHelpers.ParseQuery(body));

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
        switch (form["grant_type"].ToString())
        {
            case "authorization_code":
                var code = form["code"].ToString();
                if (!code.StartsWith("code-for:") || form["redirect_uri"] != "https://volvo.test/oauth/volvo/callback" ||
                    string.IsNullOrEmpty(form["code_verifier"]))
                    return Json(new { error = "invalid_grant" }, HttpStatusCode.BadRequest);
                user = code["code-for:".Length..];
                break;

            case "refresh_token":
                var refresh = form["refresh_token"].ToString();
                if (RejectRefreshTokens || !refresh.StartsWith("volvo-refresh-"))
                    return Json(new { error = "invalid_grant" }, HttpStatusCode.BadRequest);
                user = refresh["volvo-refresh-".Length..refresh.LastIndexOf('-')];
                break;

            default:
                return Json(new { error = "unsupported_grant_type" }, HttpStatusCode.BadRequest);
        }

        var n = Interlocked.Increment(ref _issued);
        return Json(new
        {
            access_token = $"volvo-access-{user}-{n}",
            refresh_token = $"volvo-refresh-{user}-{n}",
            expires_in = AccessTokenLifetimeSeconds,
            id_token = IdToken(user),
        });
    }

    private static string? UserOf(HttpRequestMessage request)
    {
        var token = request.Headers.Authorization?.Parameter;
        if (token is null || !token.StartsWith("volvo-access-") || !request.Headers.TryGetValues("vcc-api-key", out var keys) || keys.Single() != "api-key")
            return null;
        return token["volvo-access-".Length..token.LastIndexOf('-')];
    }

    private static string IdToken(string user)
    {
        static string Part(object value) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{Part(new { alg = "RS256" })}.{Part(new { sub = user, email = $"{user}@example.test" })}.signature";
    }

    private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
}
