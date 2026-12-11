using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Client.AspNetCore;
using OpenIddict.Server.AspNetCore;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;
using Volvo.MCP.OAuth.Pages;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Volvo.MCP.OAuth;

/// <summary>
/// The parts of the sign-in OpenIddict leaves to the application: client registration, the consent page and the
/// sign-in with Volvo ID. MCP clients never see Volvo tokens: they get tokens issued by this server.
/// </summary>
/// <remarks>
/// <para>
/// Every client registers itself (RFC 7591), is public and must use PKCE. Because every client shares this server's
/// Volvo application, the user approves each client on a consent page before being sent to Volvo ID (the MCP
/// specification's confused deputy mitigation).
/// </para>
/// <para>
/// The sign-in: OpenIddict validates <c>/authorize</c>, which shows the consent page. The user's decision, and after
/// Volvo ID who signed in, come back to <c>/authorize</c> with the same request in an encrypted cookie bound to that
/// request; OpenIddict then sends the client its code or error.
/// </para>
/// </remarks>
internal static class OAuthEndpoints
{
    public const string AuthorizePath = "/authorize";
    public const string ConsentPath = "/authorize/consent";
    public const string TokenPath = "/token";
    public const string RegisterPath = "/register";
    public const string VolvoCallbackPath = "/oauth/volvo/callback";
    public const string DefaultScope = "volvo";
    public const string RateLimitPolicy = "oauth";

    internal const string OutcomeCookie = "volvo_outcome";
    private static readonly TimeSpan ConsentLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan OutcomeLifetime = TimeSpan.FromMinutes(5);
    private static readonly string[] ForbiddenRedirectSchemes = ["javascript", "data", "file", "vbscript", "about", "blob"];

    /// <summary>How the authorization request with this query string hash ended: signed in as a user, or an error.</summary>
    private sealed record SignInOutcome(string RequestHash, string? UserId, string? Email, string? Error, string? ErrorDescription);

    public static IEndpointRouteBuilder MapOAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var limited = app.MapGroup(string.Empty).RequireRateLimiting(RateLimitPolicy);
        limited.MapPost(RegisterPath, RegisterAsync);
        limited.MapGet(AuthorizePath, AuthorizeAsync);
        limited.MapPost(ConsentPath, ConsentAsync);
        limited.MapGet(VolvoCallbackPath, VolvoCallbackAsync);
        limited.MapPost(TokenPath, TokenAsync);
        return app;
    }

    // Dynamic client registration (RFC 7591)

    private static async Task<IResult> RegisterAsync(
        HttpContext context, IOpenIddictApplicationManager applications, IOptions<VolvoHttpOptions> options, ILoggerFactory loggers)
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

            if (!OnlyContains(root, "grant_types", GrantTypes.AuthorizationCode, GrantTypes.RefreshToken))
                return RegistrationError("invalid_client_metadata", "Only the authorization_code and refresh_token grant types are supported.");
            if (!OnlyContains(root, "response_types", ResponseTypes.Code))
                return RegistrationError("invalid_client_metadata", "Only the code response type is supported.");

            var name = root.TryGetProperty("client_name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()?.Trim() : null;
            if (name is { Length: > 100 })
                name = name[..100];

            // Every client is public: it authenticates with PKCE, whatever authentication method it asked for.
            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = RandomNumberGenerator.GetHexString(64, lowercase: true),
                ClientType = ClientTypes.Public,
                ConsentType = ConsentTypes.Explicit,
                DisplayName = string.IsNullOrEmpty(name) ? null : name,
                Permissions =
                {
                    Permissions.Endpoints.Authorization,
                    Permissions.Endpoints.Token,
                    Permissions.GrantTypes.AuthorizationCode,
                    Permissions.GrantTypes.RefreshToken,
                    Permissions.ResponseTypes.Code,
                },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange },
            };
            foreach (var resource in AuthorizationServer.Resources(options.Value))
                descriptor.Permissions.Add(Permissions.Prefixes.Resource + resource);
            foreach (var uri in redirectUris)
                descriptor.RedirectUris.Add(new Uri(uri));

            await applications.CreateAsync(descriptor, context.RequestAborted);
            loggers.CreateLogger(typeof(OAuthEndpoints)).LogInformation("Registered MCP client {ClientId} ({ClientName}).", descriptor.ClientId, name);

            return Results.Json(new Dictionary<string, object?>
            {
                ["client_id"] = descriptor.ClientId,
                ["client_id_issued_at"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ["client_name"] = name,
                ["redirect_uris"] = redirectUris,
                ["grant_types"] = new[] { GrantTypes.AuthorizationCode, GrantTypes.RefreshToken },
                ["response_types"] = new[] { ResponseTypes.Code },
                ["token_endpoint_auth_method"] = ClientAuthenticationMethods.None,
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

    // Authorization: a request OpenIddict validated

    private static async Task<IResult> AuthorizeAsync(
        HttpContext context, IOpenIddictApplicationManager applications, IAntiforgery antiforgery,
        IDataProtectionProvider dataProtection, IOptions<VolvoHttpOptions> options)
    {
        var request = context.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The authorization request did not pass through OpenIddict.");
        var server = options.Value;
        var query = context.Request.QueryString.Value ?? string.Empty;

        // Back from the consent page or from Volvo ID: finish this request the way it ended.
        if (ReadOutcome(context, dataProtection) is { } outcome && outcome.RequestHash == RequestHash(query))
        {
            context.Response.Cookies.Delete(OutcomeCookie, OutcomeCookieOptions(server));
            if (outcome.Error is not null)
                return Results.Forbid(OpenIddictError(outcome.Error, outcome.ErrorDescription), [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);

            return Results.SignIn(CreatePrincipal(outcome.UserId!, outcome.Email, request.GetResources(), server),
                authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        var client = await applications.FindByClientIdAsync(request.ClientId!, context.RequestAborted)
            ?? throw new InvalidOperationException("OpenIddict accepted a request from an unknown client.");
        var clientName = await applications.GetDisplayNameAsync(client, context.RequestAborted);
        var redirectUri = request.RedirectUri ?? (await applications.GetRedirectUrisAsync(client, context.RequestAborted)).First();

        var protectedRequest = ConsentProtector(dataProtection).Protect(query, ConsentLifetime);
        var tokens = antiforgery.GetAndStoreTokens(context);
        return new RazorComponentResult<ConsentPage>(new
        {
            ClientName = clientName,
            RedirectUri = redirectUri,
            ActionUrl = server.Issuer + ConsentPath,
            ProtectedRequest = protectedRequest,
            AntiforgeryFieldName = tokens.FormFieldName,
            AntiforgeryToken = tokens.RequestToken!,
        });
    }

    /// <summary>
    /// What the client's tokens say: who signed in, the volvo scope (and offline_access, so the client gets a refresh
    /// token) and, as their audience, the MCP endpoint.
    /// </summary>
    private static ClaimsPrincipal CreatePrincipal(string userId, string? email, IEnumerable<string> requestedResources, VolvoHttpOptions server)
    {
        var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Subject, Claims.Role);
        identity.SetClaim(Claims.Subject, userId);
        identity.SetClaim(Claims.Email, email);
        identity.SetScopes(DefaultScope, Scopes.OfflineAccess);

        // OpenIddict already checked that every requested resource is this server's MCP endpoint.
        var resources = requestedResources.ToList();
        identity.SetResources(resources.Count > 0 ? resources : [server.ResourceUrl]);

        identity.SetDestinations(_ => [Destinations.AccessToken]);
        return new ClaimsPrincipal(identity);
    }

    // Authorization: the user's decision, then on to Volvo ID

    private static async Task<IResult> ConsentAsync(
        HttpContext context, IAntiforgery antiforgery, IDataProtectionProvider dataProtection,
        IOptions<VolvoHttpOptions> serverOptions)
    {
        if (!context.Request.HasFormContentType)
            return ErrorPage("Invalid request", "The consent form was not submitted correctly.");

        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            return ErrorPage("Invalid request", "The consent form expired or was not submitted from this server. Start the connection again.");
        }

        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        string query;
        try
        {
            query = ConsentProtector(dataProtection).Unprotect(form["request"].ToString());
        }
        catch (CryptographicException)
        {
            return ErrorPage("Request expired", "The connection request expired. Start the connection again from your MCP client.");
        }

        var server = serverOptions.Value;
        if (form["decision"] != "approve")
            return FinishAuthorization(context, dataProtection, server, query,
                new SignInOutcome(RequestHash(query), null, null, Errors.AccessDenied, "The user cancelled the connection."));

        // OpenIddict's client signs the user in with Volvo ID, then comes back to the callback below,
        // which returns to /authorize with this request.
        var properties = new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictClientAspNetCoreConstants.Properties.ProviderName] = AuthorizationServer.VolvoIdProvider,
        })
        {
            RedirectUri = server.Issuer + AuthorizePath + query,
        };
        return Results.Challenge(properties, [OpenIddictClientAspNetCoreDefaults.AuthenticationScheme]);
    }

    // Volvo ID callback

    private static async Task<IResult> VolvoCallbackAsync(
        HttpContext context, IDataProtectionProvider dataProtection, IOptions<VolvoHttpOptions> serverOptions,
        VolvoUserStore users, UserVolvoTokenSource tokenSource, UserAccessPolicy policy, TimeProvider time, ILoggerFactory loggers)
    {
        var server = serverOptions.Value;
        var logger = loggers.CreateLogger(typeof(OAuthEndpoints));

        // OpenIddict checked the state, that the sign-in finishes in the browser that started it, the code exchange and
        // the identity token. What is left: the authorization request the sign-in was for.
        var result = await context.AuthenticateAsync(OpenIddictClientAspNetCoreDefaults.AuthenticationScheme);
        var authorizeUrl = server.Issuer + AuthorizePath;
        if (result.Properties?.RedirectUri is not { } target || !target.StartsWith(authorizeUrl + "?", StringComparison.Ordinal))
            return ErrorPage("Sign-in expired", "The sign-in took too long or did not start here. Start the connection again from your MCP client.");

        var authorizeQuery = target[authorizeUrl.Length..];
        var requestHash = RequestHash(authorizeQuery);
        if (!result.Succeeded && string.IsNullOrEmpty(context.Request.Query["error"]))
        {
            // OpenIddict refused the callback itself, typically because it came back to another browser.
            logger.LogInformation("Refused a Volvo ID callback: {Description}",
                result.Properties.GetString(OpenIddictClientAspNetCoreConstants.Properties.ErrorDescription));
            return ErrorPage("Sign-in not recognised", "This sign-in was started in another browser or window, or has expired. Start the connection again.");
        }

        if (!result.Succeeded)
        {
            // Volvo ID ended the sign-in, for instance because the user declined: tell the MCP client.
            var error = result.Properties.GetString(OpenIddictClientAspNetCoreConstants.Properties.Error);
            logger.LogInformation("Volvo ID sign-in ended with {Error}: {Description}", error,
                result.Properties.GetString(OpenIddictClientAspNetCoreConstants.Properties.ErrorDescription));
            return FinishAuthorization(context, dataProtection, server, authorizeQuery, error == Errors.AccessDenied
                ? new SignInOutcome(requestHash, null, null, Errors.AccessDenied, "The user did not sign in with Volvo ID.")
                : new SignInOutcome(requestHash, null, null, Errors.ServerError, "Volvo ID could not complete the sign-in."));
        }

        var userId = result.Principal!.FindFirst(Claims.Subject)?.Value;
        var email = result.Principal.FindFirst(Claims.Email)?.Value;
        var accessToken = result.Properties.GetTokenValue(OpenIddictClientAspNetCoreConstants.Tokens.BackchannelAccessToken);
        var refreshToken = result.Properties.GetTokenValue(OpenIddictClientAspNetCoreConstants.Tokens.RefreshToken);
        if (string.IsNullOrEmpty(userId))
            return ErrorPage("Sign-in failed", "Volvo ID did not say who signed in. Check that the openid scope is enabled for the application.", StatusCodes.Status502BadGateway);
        if (string.IsNullOrEmpty(accessToken) || string.IsNullOrEmpty(refreshToken))
            return ErrorPage("Sign-in failed", "Volvo ID did not return a refresh token, so the server could not stay signed in.", StatusCodes.Status502BadGateway);

        if (!policy.IsAllowed(userId, email))
        {
            logger.LogWarning("Volvo ID user {UserId} signed in but is not allowed.", userId);
            return new RazorComponentResult<NotAllowedPage>(new { UserId = userId, Email = email }) { StatusCode = StatusCodes.Status403Forbidden };
        }

        await users.SaveAsync(userId, email, refreshToken, context.RequestAborted);
        var expiresAt = DateTimeOffset.TryParse(
            result.Properties.GetTokenValue(OpenIddictClientAspNetCoreConstants.Tokens.BackchannelAccessTokenExpirationDate),
            CultureInfo.InvariantCulture, out var expiry) ? expiry : (DateTimeOffset?)null;
        tokenSource.Remember(userId, new VolvoIdTokens(accessToken, refreshToken,
            expiresAt is { } at ? (int)(at - time.GetUtcNow()).TotalSeconds : null));
        logger.LogInformation("Volvo ID user {UserId} signed in to connect an MCP client.", userId);

        return FinishAuthorization(context, dataProtection, server, authorizeQuery, new SignInOutcome(requestHash, userId, email, null, null));
    }

    /// <summary>Sends the browser back to <c>/authorize</c> with the original request, where OpenIddict answers the client.</summary>
    private static IResult FinishAuthorization(
        HttpContext context, IDataProtectionProvider dataProtection, VolvoHttpOptions server, string authorizeQuery, SignInOutcome outcome)
    {
        context.Response.Cookies.Append(OutcomeCookie,
            OutcomeProtector(dataProtection).Protect(JsonSerializer.Serialize(outcome), OutcomeLifetime),
            OutcomeCookieOptions(server));
        return Results.Redirect(server.Issuer + AuthorizePath + authorizeQuery);
    }

    private static SignInOutcome? ReadOutcome(HttpContext context, IDataProtectionProvider dataProtection)
    {
        if (context.Request.Cookies[OutcomeCookie] is not { Length: > 0 } value)
            return null;
        try
        {
            return JsonSerializer.Deserialize<SignInOutcome>(OutcomeProtector(dataProtection).Unprotect(value));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return null;
        }
    }

    private static CookieOptions OutcomeCookieOptions(VolvoHttpOptions server) => new()
    {
        HttpOnly = true,
        Secure = server.UsesHttps,
        SameSite = SameSiteMode.Lax,
        Path = AuthorizePath,
        MaxAge = OutcomeLifetime,
        IsEssential = true,
    };

    // Token endpoint: OpenIddict validated the code or refresh token; check the user may still connect

    private static async Task<IResult> TokenAsync(HttpContext context, VolvoUserStore users, UserAccessPolicy policy)
    {
        var request = context.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The token request did not pass through OpenIddict.");
        if (!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
            return Results.Forbid(OpenIddictError(Errors.UnsupportedGrantType, "Use authorization_code or refresh_token."),
                [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);

        var result = await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        var userId = result.Principal?.GetClaim(Claims.Subject);
        if (userId is null)
            return Results.Forbid(OpenIddictError(Errors.InvalidGrant, "The authorization code or refresh token is no longer valid."),
                [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);

        // A user whose Volvo ID sign-in ended, or who is no longer allowed, signs in again.
        var (email, signedIn) = await users.FindAsync(userId, context.RequestAborted);
        if (!signedIn || !policy.IsAllowed(userId, email))
            return Results.Forbid(OpenIddictError(Errors.InvalidGrant, "Sign in again."),
                [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);

        var identity = new ClaimsIdentity(result.Principal!.Claims, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Subject, Claims.Role);
        identity.SetClaim(Claims.Email, email);
        identity.SetDestinations(_ => [Destinations.AccessToken]);
        return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    // Helpers

    private static AuthenticationProperties OpenIddictError(string error, string? description) => new(new Dictionary<string, string?>
    {
        [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
        [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
    });

    /// <summary>Identifies an authorization request by its query string, without keeping the query string in the cookie.</summary>
    private static string RequestHash(string query) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(query)));

    private static RazorComponentResult<ErrorPage> ErrorPage(string title, string message, int statusCode = StatusCodes.Status400BadRequest) =>
        new(new { Title = title, Message = message }) { StatusCode = statusCode };

    private static ITimeLimitedDataProtector ConsentProtector(IDataProtectionProvider provider) =>
        provider.CreateProtector("Volvo.MCP.Consent").ToTimeLimitedDataProtector();


    private static ITimeLimitedDataProtector OutcomeProtector(IDataProtectionProvider provider) =>
        provider.CreateProtector("Volvo.MCP.SignInOutcome").ToTimeLimitedDataProtector();
}
