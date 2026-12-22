using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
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
/// The sign-in: OpenIddict validates <c>/authorize</c>, which shows the consent page. The page posts the request back
/// to <c>/authorize</c>, where OpenIddict validates it again: a cancel goes straight back to the client, an approval on
/// to Volvo ID. After Volvo ID, the browser returns to <c>/authorize</c> with the same request, carrying how the sign-in
/// ended in a cookie bound to that request; OpenIddict then sends the client its code or error.
/// </para>
/// </remarks>
internal static class OAuthEndpoints
{
    public const string AuthorizePath = "/authorize";
    public const string TokenPath = "/token";
    public const string RegisterPath = "/register";
    public const string VolvoCallbackPath = "/oauth/volvo/callback";
    public const string DefaultScope = "volvo";

    /// <summary>
    /// The cookie scheme that carries how a sign-in at Volvo ID ended (who signed in, or an error) back to
    /// <c>/authorize</c>, bound to the authorization request it was for.
    /// </summary>
    public const string SignInScheme = "VolvoSignIn";
    public static readonly TimeSpan SignInLifetime = TimeSpan.FromMinutes(5);
    private const string RequestClaim = "authorization_request";
    private const string DecisionField = "decision";

    private static readonly string[] ForbiddenRedirectSchemes = ["javascript", "data", "file", "vbscript", "about", "blob"];

    public static IEndpointRouteBuilder MapOAuthEndpoints(this IEndpointRouteBuilder app)
    {
        // OpenIddict answers /token itself.
        app.MapPost(RegisterPath, RegisterAsync);
        app.MapMethods(AuthorizePath, [HttpMethods.Get, HttpMethods.Post], AuthorizeAsync);
        app.MapGet(VolvoCallbackPath, VolvoCallbackAsync);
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
        IOptions<AntiforgeryOptions> antiforgeryOptions, IOptions<VolvoHttpOptions> options)
    {
        var request = context.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The authorization request did not pass through OpenIddict.");
        var server = options.Value;

        if (HttpMethods.IsPost(context.Request.Method))
            return await DecideAsync(context, antiforgery, antiforgeryOptions.Value, server);

        // Back from Volvo ID: finish this request the way the sign-in ended.
        var signIn = await context.AuthenticateAsync(SignInScheme);
        if (signIn.Principal is { } outcome && outcome.GetClaim(RequestClaim) == RequestHash(context.Request.QueryString.Value))
        {
            await context.SignOutAsync(SignInScheme);
            return outcome.GetClaim(Claims.Subject) is { } userId
                ? Results.SignIn(CreatePrincipal(userId, outcome.GetClaim(Claims.Email), request.GetResources(), server),
                    authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme)
                : Forbid(outcome.GetClaim(Parameters.Error)!, outcome.GetClaim(Parameters.ErrorDescription));
        }

        var client = await applications.FindByClientIdAsync(request.ClientId!, context.RequestAborted)
            ?? throw new InvalidOperationException("OpenIddict accepted a request from an unknown client.");
        var tokens = antiforgery.GetAndStoreTokens(context);
        return new RazorComponentResult<ConsentPage>(new
        {
            ClientName = await applications.GetDisplayNameAsync(client, context.RequestAborted),
            RedirectUri = request.RedirectUri ?? (await applications.GetRedirectUrisAsync(client, context.RequestAborted)).First(),
            ActionUrl = server.Issuer + AuthorizePath,
            // The form posts the request back as it came, for OpenIddict to validate again.
            Fields = context.Request.Query
                .SelectMany(p => p.Value, (p, value) => KeyValuePair.Create(p.Key, value ?? string.Empty))
                .Append(KeyValuePair.Create(tokens.FormFieldName, tokens.RequestToken!))
                .ToList(),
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

    private static async Task<IResult> DecideAsync(
        HttpContext context, IAntiforgery antiforgery, AntiforgeryOptions antiforgeryOptions, VolvoHttpOptions server)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            return ErrorPage("Invalid request", "The consent form expired or was not submitted from this server. Start the connection again.");
        }

        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (form[DecisionField] != "approve")
            return Forbid(Errors.AccessDenied, "The user cancelled the connection.");

        // OpenIddict's client signs the user in with Volvo ID, then comes back to the callback below, which
        // returns to /authorize with this request.
        var query = QueryString.Create(form.Where(f => f.Key != DecisionField && f.Key != antiforgeryOptions.FormFieldName));
        var properties = new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictClientAspNetCoreConstants.Properties.ProviderName] = VolvoId.ProviderName,
        })
        {
            RedirectUri = server.Issuer + AuthorizePath + query,
        };
        return Results.Challenge(properties, [OpenIddictClientAspNetCoreDefaults.AuthenticationScheme]);
    }

    // Volvo ID callback

    private static async Task<IResult> VolvoCallbackAsync(
        HttpContext context, IOptions<VolvoHttpOptions> serverOptions, VolvoUserStore users, VolvoTokenSource tokenSource,
        UserAccessPolicy policy, TimeProvider time, ILoggerFactory loggers)
    {
        var server = serverOptions.Value;
        var logger = loggers.CreateLogger(typeof(OAuthEndpoints));

        // OpenIddict checked the state, that the sign-in finishes in the browser that started it, the code exchange and
        // the identity token. What is left: the authorization request the sign-in was for.
        var result = await context.AuthenticateAsync(OpenIddictClientAspNetCoreDefaults.AuthenticationScheme);
        var authorizeUrl = server.Issuer + AuthorizePath;
        if (result.Properties?.RedirectUri is not { } target || !target.StartsWith(authorizeUrl + "?", StringComparison.Ordinal))
            return ErrorPage("Sign-in expired", "The sign-in took too long or did not start here. Start the connection again from your MCP client.");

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
            return await FinishAuthorizationAsync(context, target, error == Errors.AccessDenied
                ? [new(Parameters.Error, Errors.AccessDenied), new(Parameters.ErrorDescription, "The user did not sign in with Volvo ID.")]
                : [new(Parameters.Error, Errors.ServerError), new(Parameters.ErrorDescription, "Volvo ID could not complete the sign-in.")]);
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

        var expiresAt = DateTimeOffset.TryParse(
            result.Properties.GetTokenValue(OpenIddictClientAspNetCoreConstants.Tokens.BackchannelAccessTokenExpirationDate),
            CultureInfo.InvariantCulture, out var expiry) ? expiry : (DateTimeOffset?)null;
        var volvoToken = VolvoAccessToken.Create(accessToken, expiresAt, time);
        await users.SaveAsync(userId, email, refreshToken, volvoToken, context.RequestAborted);
        tokenSource.Remember(userId, volvoToken);
        logger.LogInformation("Volvo ID user {UserId} signed in to connect an MCP client.", userId);

        return await FinishAuthorizationAsync(context, target, [new(Claims.Subject, userId), new(Claims.Email, email ?? string.Empty)]);
    }

    /// <summary>
    /// Sends the browser back to <c>/authorize</c> with the original request, where OpenIddict answers the client,
    /// with how the sign-in ended in a short-lived cookie bound to that request.
    /// </summary>
    private static async Task<IResult> FinishAuthorizationAsync(HttpContext context, string authorizeUrl, Claim[] outcome)
    {
        var identity = new ClaimsIdentity(outcome.Where(c => c.Value.Length > 0), SignInScheme);
        identity.SetClaim(RequestClaim, RequestHash(authorizeUrl[authorizeUrl.IndexOf('?')..]));
        await context.SignInAsync(SignInScheme, new ClaimsPrincipal(identity));
        return Results.Redirect(authorizeUrl);
    }

    // Helpers

    /// <summary>Whether a request is part of a sign-in: registration, authorization, the Volvo ID callback or the token endpoint.</summary>
    public static bool IsSignInPath(PathString path) =>
        path == RegisterPath || path == AuthorizePath || path == VolvoCallbackPath || path == TokenPath;

    /// <summary>Has OpenIddict send the client an error: to its redirect URI from /authorize, in the response from /token.</summary>
    private static IResult Forbid(string error, string? description) => Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
    {
        [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
        [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
    }), [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);

    /// <summary>Identifies an authorization request by its query string, without keeping the query string in the cookie.</summary>
    private static string RequestHash(string? query) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(query ?? string.Empty)));

    private static RazorComponentResult<ErrorPage> ErrorPage(string title, string message, int statusCode = StatusCodes.Status400BadRequest) =>
        new(new { Title = title, Message = message }) { StatusCode = statusCode };
}
