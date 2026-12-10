using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Authentication;

/// <summary>Calls the Volvo ID token endpoint with the application's client credentials.</summary>
internal sealed class VolvoIdClient(
    IHttpClientFactory httpClientFactory,
    IOptions<VolvoOptions> options,
    ILogger<VolvoIdClient> logger)
{
    /// <summary>Exchanges a refresh token for a new access token (and, as Volvo ID rotates them, a new refresh token).</summary>
    public Task<VolvoIdTokens> RefreshAsync(string refreshToken, CancellationToken cancellationToken) =>
        RequestTokensAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
        }, cancellationToken);

    /// <summary>Exchanges an authorization code from the Volvo ID sign-in for tokens.</summary>
    public Task<VolvoIdTokens> ExchangeCodeAsync(string code, string redirectUri, string codeVerifier, CancellationToken cancellationToken) =>
        RequestTokensAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
            ["code_verifier"] = codeVerifier,
        }, cancellationToken);

    private async Task<VolvoIdTokens> RequestTokensAsync(Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var request = new HttpRequestMessage(HttpMethod.Post, settings.TokenEndpoint);
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{settings.ClientId}:{settings.ClientSecret}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        request.Content = new FormUrlEncodedContent(form);

        var client = httpClientFactory.CreateClient(VolvoApi.Authentication);
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            logger.LogError("The Volvo ID {GrantType} request failed with {StatusCode}: {Body}", form["grant_type"], (int)response.StatusCode, body);
            throw new VolvoIdException((int)response.StatusCode, response.ReasonPhrase, ReadError(body));
        }

        var tokens = JsonSerializer.Deserialize<VolvoIdTokens>(body);
        if (tokens is null || string.IsNullOrEmpty(tokens.AccessToken))
            throw new VolvoAuthenticationException("The Volvo ID token endpoint returned no access token.");
        return tokens;
    }

    /// <summary>
    /// Reads the user's id (<c>sub</c>) and email from an ID token.
    /// </summary>
    /// <remarks>
    /// The token came straight from the token endpoint over TLS, in exchange for a code and the client
    /// credentials, so its signature need not be checked (OpenID Connect Core, section 3.1.3.7).
    /// </remarks>
    public static (string UserId, string? Email)? ReadIdentity(string? idToken)
    {
        var parts = idToken?.Split('.');
        if (parts is not { Length: 3 })
            return null;

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var document = JsonDocument.Parse(Convert.FromBase64String(payload));
            var root = document.RootElement;
            if (!root.TryGetProperty("sub", out var sub) || sub.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(sub.GetString()))
                return null;
            var email = root.TryGetProperty("email", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            return (sub.GetString()!, email);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }

    private static string? ReadError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("error", out var error) &&
                   error.ValueKind == JsonValueKind.String
                ? error.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>A Volvo ID token response.</summary>
internal sealed record VolvoIdTokens(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string? RefreshToken,
    [property: JsonPropertyName("expires_in")] int? ExpiresIn,
    [property: JsonPropertyName("id_token")] string? IdToken = null);

/// <summary>The Volvo ID token endpoint refused a request.</summary>
/// <param name="StatusCode">The HTTP status code.</param>
/// <param name="Error">The OAuth error code, such as <c>invalid_grant</c>, when the response had one.</param>
internal sealed class VolvoIdException(int statusCode, string? reasonPhrase, string? error)
    : Exception($"The Volvo ID token request failed ({statusCode} {reasonPhrase}){(error is null ? "" : $": {error}")}.")
{
    public int StatusCode { get; } = statusCode;
    public string? ReasonPhrase { get; } = reasonPhrase;
    public string? Error { get; } = error;

    /// <summary>Whether the grant (refresh token or code) is no longer valid, so the user has to sign in again.</summary>
    public bool IsInvalidGrant => Error == "invalid_grant" || StatusCode == 401;
}
