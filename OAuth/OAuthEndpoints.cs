using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.OAuth;

/// <summary>
/// The OAuth 2.1 authorization server MCP clients sign in with. It brokers the sign-in to Volvo ID:
/// the user approves the client, signs in with Volvo ID, and the client gets tokens issued by this server.
/// </summary>
/// <remarks>
/// MCP clients never see Volvo tokens. Every client registers itself (RFC 7591), is public and must use PKCE.
/// Because every client shares this server's Volvo application, the user approves each client on a consent
/// page before being sent to Volvo ID (the MCP specification's confused deputy mitigation).
/// </remarks>
internal static class OAuthEndpoints
{
    public const string AuthorizePath = "/authorize";
    public const string TokenPath = "/token";
    public const string RegisterPath = "/register";
    public const string VolvoCallbackPath = "/oauth/volvo/callback";
    public const string DefaultScope = "volvo";
    public const string RateLimitPolicy = "oauth";

    internal const string SignInCookie = "volvo_signin";
    private static readonly TimeSpan ConsentLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan SignInLifetime = TimeSpan.FromMinutes(15);
    private static readonly string[] ForbiddenRedirectSchemes = ["javascript", "data", "file", "vbscript", "about", "blob"];

    private sealed record AuthorizeRequest(string ClientId, string RedirectUri, string? State, string CodeChallenge, string? Scope);

    private sealed record VolvoSignIn(AuthorizeRequest Request, string CodeVerifier, string Nonce);

    public static IEndpointRouteBuilder MapOAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/.well-known/oauth-authorization-server", Metadata);
        app.MapGet("/.well-known/oauth-authorization-server/{**path}", Metadata);
        app.MapGet("/.well-known/openid-configuration", Metadata);

        var limited = app.MapGroup(string.Empty).RequireRateLimiting(RateLimitPolicy);
        limited.MapPost(RegisterPath, RegisterAsync);
        limited.MapGet(AuthorizePath, AuthorizeAsync);
        limited.MapPost(AuthorizePath, ConsentAsync);
        limited.MapGet(VolvoCallbackPath, VolvoCallbackAsync);
        limited.MapPost(TokenPath, TokenAsync);
        return app;
    }

    // Metadata (RFC 8414)

    private static IResult Metadata(IOptions<VolvoHttpOptions> options)
    {
        var issuer = options.Value.Issuer;
        return Results.Json(new Dictionary<string, object>
        {
            ["issuer"] = issuer,
            ["authorization_endpoint"] = issuer + AuthorizePath,
            ["token_endpoint"] = issuer + TokenPath,
            ["registration_endpoint"] = issuer + RegisterPath,
            ["response_types_supported"] = new[] { "code" },
            ["response_modes_supported"] = new[] { "query" },
            ["grant_types_supported"] = new[] { "authorization_code", "refresh_token" },
            ["token_endpoint_auth_methods_supported"] = new[] { "none" },
            ["code_challenge_methods_supported"] = new[] { "S256" },
            ["scopes_supported"] = new[] { DefaultScope },
            ["authorization_response_iss_parameter_supported"] = true,
        });
    }

    // Dynamic client registration (RFC 7591)

    private static async Task<IResult> RegisterAsync(HttpContext context, OAuthStore store, ILoggerFactory loggers)
    {
        JsonDocument document;
        try
        {
            document = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
        }
        catch (JsonException)
        {
            return RegistrationError("invalid_client_metadata", "The request body must be a JSON object.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return RegistrationError("invalid_client_metadata", "The request body must be a JSON object.");

            if (!root.TryGetProperty("redirect_uris", out var urisElement) || urisElement.ValueKind != JsonValueKind.Array ||
                urisElement.GetArrayLength() is 0 or > 10)
                return RegistrationError("invalid_redirect_uri", "redirect_uris must list between 1 and 10 URIs.");

            var redirectUris = new List<string>();
            foreach (var element in urisElement.EnumerateArray())
            {
                var uri = element.ValueKind == JsonValueKind.String ? element.GetString() : null;
                if (!IsAcceptableRedirectUri(uri))
                    return RegistrationError("invalid_redirect_uri",
                        "Every redirect URI must be absolute and without a fragment; http is only allowed for localhost.");
                redirectUris.Add(uri!);
            }

            if (!OnlyContains(root, "grant_types", "authorization_code", "refresh_token"))
                return RegistrationError("invalid_client_metadata", "Only the authorization_code and refresh_token grant types are supported.");
            if (!OnlyContains(root, "response_types", "code"))
                return RegistrationError("invalid_client_metadata", "Only the code response type is supported.");

            var name = root.TryGetProperty("client_name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()?.Trim() : null;
            if (name is { Length: > 100 })
                name = name[..100];

            var client = await store.RegisterClientAsync(name, redirectUris, context.RequestAborted);
            loggers.CreateLogger(typeof(OAuthEndpoints)).LogInformation("Registered MCP client {ClientId} ({ClientName}).", client.ClientId, name);

            // Every client is public: it authenticates with PKCE, whatever authentication method it asked for.
            return Results.Json(new Dictionary<string, object?>
            {
                ["client_id"] = client.ClientId,
                ["client_id_issued_at"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ["client_name"] = name,
                ["redirect_uris"] = redirectUris,
                ["grant_types"] = new[] { "authorization_code", "refresh_token" },
                ["response_types"] = new[] { "code" },
                ["token_endpoint_auth_method"] = "none",
            }, statusCode: StatusCodes.Status201Created);
        }
    }

    internal static bool IsAcceptableRedirectUri(string? value)
    {
        if (value is null || value.Length > 2000 || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || value.Contains('#'))
            return false;
        if (ForbiddenRedirectSchemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase))
            return false;
        return uri.Scheme switch
        {
            "https" => true,
            "http" => uri.IsLoopback,
            _ => true, // Native apps may use their own scheme (RFC 8252, section 7.1).
        };
    }

    /// <summary>
    /// Whether a requested redirect URI is the registered one. They must match exactly, except for the port of an
    /// http loopback URI: native apps such as MCP clients listen on whatever port is free at the time of each sign-in
    /// (RFC 8252, section 7.3).
    /// </summary>
    internal static bool IsSameRedirectUri(string registered, string requested)
    {
        if (string.Equals(registered, requested, StringComparison.Ordinal))
            return true;
        if (!Uri.TryCreate(registered, UriKind.Absolute, out var a) || !Uri.TryCreate(requested, UriKind.Absolute, out var b))
            return false;
        if (a.Scheme != "http" || b.Scheme != "http" || !a.IsLoopback || !b.IsLoopback)
            return false;

        // Everything but the port, exactly as the client sent it.
        static string WithoutPort(Uri uri) => uri.GetComponents(UriComponents.Scheme | UriComponents.Host | UriComponents.PathAndQuery, UriFormat.UriEscaped);
        return string.Equals(WithoutPort(a), WithoutPort(b), StringComparison.Ordinal);
    }

    private static bool OnlyContains(JsonElement root, string property, params string[] allowed) =>
        !root.TryGetProperty(property, out var values) ||
        (values.ValueKind == JsonValueKind.Array &&
         values.EnumerateArray().All(v => v.ValueKind == JsonValueKind.String && allowed.Contains(v.GetString())));

    private static IResult RegistrationError(string error, string description) =>
        Results.Json(new { error, error_description = description }, statusCode: StatusCodes.Status400BadRequest);

    // Authorization: consent page

    private static async Task<IResult> AuthorizeAsync(
        HttpContext context, OAuthStore store, IAntiforgery antiforgery, IDataProtectionProvider dataProtection,
        IOptions<VolvoHttpOptions> options)
    {
        var query = context.Request.Query;
        var server = options.Value;

        // Without a known client and redirect URI, errors cannot be sent back to the client (RFC 6749, section 4.1.2.1).
        var client = await store.FindClientAsync(query["client_id"], context.RequestAborted);
        if (client is null)
            return HtmlPages.Error("Unknown client", "This MCP client is not registered with the server. Remove the server from the client and add it again.");

        string? redirectUri = query["redirect_uri"];
        if (string.IsNullOrEmpty(redirectUri) && client.RedirectUris.Count == 1)
            redirectUri = client.RedirectUris[0];
        if (redirectUri is null || !client.RedirectUris.Any(registered => IsSameRedirectUri(registered, redirectUri)))
            return HtmlPages.Error("Unknown redirect URI", "The client asked to be sent to an address it did not register.");

        string? state = query["state"];
        if (query["response_type"] != "code")
            return ErrorRedirect(redirectUri, state, server, "unsupported_response_type", "Only the code response type is supported.");
        string? challenge = query["code_challenge"];
        if (string.IsNullOrEmpty(challenge) || query["code_challenge_method"] != "S256")
            return ErrorRedirect(redirectUri, state, server, "invalid_request", "PKCE with code_challenge_method S256 is required.");
        if (!IsThisResource(query["resource"], server))
            return ErrorRedirect(redirectUri, state, server, "invalid_target", "The resource must be this server's MCP endpoint.");

        var request = new AuthorizeRequest(client.ClientId, redirectUri, state, challenge, NormalizeScope(query["scope"]));
        var protectedRequest = ConsentProtector(dataProtection).Protect(JsonSerializer.Serialize(request), ConsentLifetime);
        var tokens = antiforgery.GetAndStoreTokens(context);

        return HtmlPages.Consent(server.Issuer + AuthorizePath, client, redirectUri, protectedRequest, tokens.FormFieldName, tokens.RequestToken!);
    }

    // Authorization: the user's decision, then on to Volvo ID

    private static async Task<IResult> ConsentAsync(
        HttpContext context, IAntiforgery antiforgery, IDataProtectionProvider dataProtection,
        IOptions<VolvoHttpOptions> serverOptions, IOptions<VolvoOptions> volvoOptions)
    {
        if (!context.Request.HasFormContentType)
            return HtmlPages.Error("Invalid request", "The consent form was not submitted correctly.");

        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            return HtmlPages.Error("Invalid request", "The consent form expired or was not submitted from this server. Start the connection again.");
        }

        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        AuthorizeRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<AuthorizeRequest>(ConsentProtector(dataProtection).Unprotect(form["request"].ToString()));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            request = null;
        }

        if (request is null)
            return HtmlPages.Error("Request expired", "The connection request expired. Start the connection again from your MCP client.");

        var server = serverOptions.Value;
        if (form["decision"] != "approve")
            return ErrorRedirect(request.RedirectUri, request.State, server, "access_denied", "The user cancelled the connection.");

        var volvo = volvoOptions.Value;
        var signIn = new VolvoSignIn(request, ServerDatabase.NewSecret(), ServerDatabase.NewSecret());
        var state = SignInProtector(dataProtection).Protect(JsonSerializer.Serialize(signIn), SignInLifetime);

        context.Response.Cookies.Append(SignInCookie, signIn.Nonce, new CookieOptions
        {
            HttpOnly = true,
            Secure = server.UsesHttps,
            SameSite = SameSiteMode.Lax,
            Path = VolvoCallbackPath,
            MaxAge = SignInLifetime,
            IsEssential = true,
        });

        return Results.Redirect(QueryHelpers.AddQueryString(server.AuthorizationEndpoint, new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = volvo.ClientId,
            ["redirect_uri"] = server.VolvoCallbackUrl,
            ["scope"] = server.Scopes,
            ["state"] = state,
            ["code_challenge"] = CodeChallenge(signIn.CodeVerifier),
            ["code_challenge_method"] = "S256",
        }));
    }

    // Volvo ID callback

    private static async Task<IResult> VolvoCallbackAsync(
        HttpContext context, IDataProtectionProvider dataProtection, IOptions<VolvoHttpOptions> serverOptions,
        VolvoIdClient volvoId, VolvoUserStore users, UserVolvoTokenSource tokenSource, UserAccessPolicy policy,
        OAuthStore store, ILoggerFactory loggers)
    {
        var query = context.Request.Query;
        var server = serverOptions.Value;
        var logger = loggers.CreateLogger(typeof(OAuthEndpoints));

        VolvoSignIn? signIn;
        try
        {
            signIn = JsonSerializer.Deserialize<VolvoSignIn>(SignInProtector(dataProtection).Unprotect(query["state"].ToString()));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            signIn = null;
        }

        if (signIn is null)
            return HtmlPages.Error("Sign-in expired", "The sign-in took too long or did not start here. Start the connection again from your MCP client.");

        // The sign-in must finish in the browser that started it.
        var nonce = context.Request.Cookies[SignInCookie];
        context.Response.Cookies.Delete(SignInCookie, new CookieOptions { Path = VolvoCallbackPath, Secure = server.UsesHttps });
        if (nonce is null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(nonce), Encoding.UTF8.GetBytes(signIn.Nonce)))
            return HtmlPages.Error("Sign-in not recognised", "This sign-in was started in another browser or window, or has expired. Start the connection again.");

        var request = signIn.Request;
        if (!string.IsNullOrEmpty(query["error"]))
        {
            logger.LogInformation("Volvo ID sign-in ended with {Error}: {Description}", query["error"].ToString(), query["error_description"].ToString());
            return query["error"] == "access_denied"
                ? ErrorRedirect(request.RedirectUri, request.State, server, "access_denied", "The user did not sign in with Volvo ID.")
                : ErrorRedirect(request.RedirectUri, request.State, server, "server_error", "Volvo ID could not complete the sign-in.");
        }

        string? code = query["code"];
        if (string.IsNullOrEmpty(code))
            return HtmlPages.Error("Sign-in failed", "Volvo ID did not return an authorization code.");

        VolvoIdTokens tokens;
        try
        {
            tokens = await volvoId.ExchangeCodeAsync(code, server.VolvoCallbackUrl, signIn.CodeVerifier, context.RequestAborted);
        }
        catch (Exception ex) when (ex is VolvoIdException or VolvoAuthenticationException)
        {
            return HtmlPages.Error("Sign-in failed", "Volvo ID did not accept the sign-in. Start the connection again.", StatusCodes.Status502BadGateway);
        }

        if (VolvoIdClient.ReadIdentity(tokens.IdToken) is not var (userId, email))
            return HtmlPages.Error("Sign-in failed", "Volvo ID did not say who signed in. Check that the openid scope is enabled for the application.", StatusCodes.Status502BadGateway);
        if (string.IsNullOrEmpty(tokens.RefreshToken))
            return HtmlPages.Error("Sign-in failed", "Volvo ID did not return a refresh token, so the server could not stay signed in.", StatusCodes.Status502BadGateway);

        if (!policy.IsAllowed(userId, email))
        {
            logger.LogWarning("Volvo ID user {UserId} signed in but is not allowed.", userId);
            return HtmlPages.NotAllowed(userId, email);
        }

        await users.SaveAsync(userId, email, tokens.RefreshToken, context.RequestAborted);
        tokenSource.Remember(userId, tokens);

        var authorizationCode = await store.CreateAuthorizationCodeAsync(
            new AuthorizationGrant(request.ClientId, request.RedirectUri, request.CodeChallenge, userId, request.Scope), context.RequestAborted);
        logger.LogInformation("Volvo ID user {UserId} connected MCP client {ClientId}.", userId, request.ClientId);

        return Results.Redirect(QueryHelpers.AddQueryString(request.RedirectUri, Without(new Dictionary<string, string?>
        {
            ["code"] = authorizationCode,
            ["state"] = request.State,
            ["iss"] = server.Issuer,
        })));
    }

    // Token endpoint

    private static async Task<IResult> TokenAsync(HttpContext context, OAuthStore store, IOptions<VolvoHttpOptions> options)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.Pragma = "no-cache";

        if (!context.Request.HasFormContentType)
            return TokenError("invalid_request", "The request must be form encoded.");

        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        var clientId = form["client_id"].ToString() is { Length: > 0 } id ? id : BasicUserName(context.Request);
        if (string.IsNullOrEmpty(clientId) || await store.FindClientAsync(clientId, context.RequestAborted) is null)
            return TokenError("invalid_client", "Unknown client.", StatusCodes.Status401Unauthorized);
        if (!IsThisResource(form["resource"], options.Value))
            return TokenError("invalid_target", "The resource must be this server's MCP endpoint.");

        switch (form["grant_type"].ToString())
        {
            case "authorization_code":
            {
                string code = form["code"].ToString(), verifier = form["code_verifier"].ToString(), redirectUri = form["redirect_uri"].ToString();
                if (code.Length == 0 || verifier.Length == 0)
                    return TokenError("invalid_request", "code and code_verifier are required.");

                var grant = await store.RedeemAuthorizationCodeAsync(code, context.RequestAborted);
                if (grant is null || grant.ClientId != clientId ||
                    (redirectUri.Length > 0 && redirectUri != grant.RedirectUri) ||
                    !VerifierMatches(verifier, grant.CodeChallenge))
                    return TokenError("invalid_grant", "The authorization code is invalid, expired, already used or does not match the request.");

                return TokenResponse(await store.IssueTokensAsync(clientId, grant.UserId, grant.Scope, context.RequestAborted));
            }

            case "refresh_token":
            {
                var refreshToken = form["refresh_token"].ToString();
                if (refreshToken.Length == 0)
                    return TokenError("invalid_request", "refresh_token is required.");

                var rotated = await store.RotateRefreshTokenAsync(refreshToken, clientId, context.RequestAborted);
                return rotated is null
                    ? TokenError("invalid_grant", "The refresh token is invalid, expired or revoked.")
                    : TokenResponse(rotated.Value.Tokens);
            }

            default:
                return TokenError("unsupported_grant_type", "Use authorization_code or refresh_token.");
        }
    }

    private static IResult TokenResponse(IssuedTokens tokens) => Results.Json(new Dictionary<string, object?>
    {
        ["access_token"] = tokens.AccessToken,
        ["token_type"] = "Bearer",
        ["expires_in"] = tokens.ExpiresIn,
        ["refresh_token"] = tokens.RefreshToken,
        ["scope"] = tokens.Scope,
    });

    private static IResult TokenError(string error, string description, int statusCode = StatusCodes.Status400BadRequest) =>
        Results.Json(new { error, error_description = description }, statusCode: statusCode);

    // Helpers

    private static IResult ErrorRedirect(string redirectUri, string? state, VolvoHttpOptions server, string error, string description) =>
        Results.Redirect(QueryHelpers.AddQueryString(redirectUri, Without(new Dictionary<string, string?>
        {
            ["error"] = error,
            ["error_description"] = description,
            ["state"] = state,
            ["iss"] = server.Issuer,
        })));

    private static Dictionary<string, string?> Without(Dictionary<string, string?> values) =>
        values.Where(v => v.Value is not null).ToDictionary();

    private static bool IsThisResource(string? resource, VolvoHttpOptions server) =>
        string.IsNullOrEmpty(resource) || string.Equals(resource.TrimEnd('/'), server.ResourceUrl, StringComparison.OrdinalIgnoreCase);

    private static string NormalizeScope(string? scope) => string.IsNullOrWhiteSpace(scope) ? DefaultScope : scope.Trim();

    internal static string CodeChallenge(string verifier) => ServerDatabase.Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static bool VerifierMatches(string verifier, string challenge) =>
        verifier.Length is >= 43 and <= 128 &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(CodeChallenge(verifier)), Encoding.ASCII.GetBytes(challenge));

    private static string? BasicUserName(HttpRequest request)
    {
        string? header = request.Headers.Authorization;
        if (header is null || !header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header["Basic ".Length..].Trim()));
            var colon = decoded.IndexOf(':');
            return Uri.UnescapeDataString(colon < 0 ? decoded : decoded[..colon]);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static ITimeLimitedDataProtector ConsentProtector(IDataProtectionProvider provider) =>
        provider.CreateProtector("Volvo.MCP.Consent").ToTimeLimitedDataProtector();

    private static ITimeLimitedDataProtector SignInProtector(IDataProtectionProvider provider) =>
        provider.CreateProtector("Volvo.MCP.VolvoSignIn").ToTimeLimitedDataProtector();
}
