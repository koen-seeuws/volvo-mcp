using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Client;
using OpenIddict.Client.AspNetCore;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Core;
using OpenIddict.EntityFrameworkCore.Models;
using OpenIddict.Server;
using OpenIddict.Validation;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Volvo.MCP.OAuth;

/// <summary>
/// The OAuth 2.1 authorization server MCP clients sign in with, built on OpenIddict.
/// </summary>
/// <remarks>
/// OpenIddict handles the protocol: metadata, request validation, PKCE, authorization codes, the token endpoint,
/// refresh token rotation, resource indicators and access token validation. This server adds what OpenIddict does not
/// offer: dynamic client registration, the consent page and the sign-in with Volvo ID (see <see cref="OAuthEndpoints"/>).
/// </remarks>
internal static class AuthorizationServer
{
    /// <summary>The policy the MCP endpoint requires: a valid access token of a user who is still allowed.</summary>
    public const string McpUserPolicy = "mcp-user";

    public static void AddAuthorizationServer(this IServiceCollection services, IHostEnvironment environment)
    {
        services.AddServerDatabase(environment);

        services.AddOpenIddict()
            .AddCore(options =>
            {
                options.UseEntityFrameworkCore().UseDbContext<ServerDbContext>();
                options.ReplaceApplicationManager<OpenIddictEntityFrameworkCoreApplication, LoopbackAwareApplicationManager>();
            })
            .AddServer(options =>
            {
                options.SetAuthorizationEndpointUris(OAuthEndpoints.AuthorizePath)
                    .SetTokenEndpointUris(OAuthEndpoints.TokenPath)
                    .SetConfigurationEndpointUris(".well-known/oauth-authorization-server", ".well-known/openid-configuration");

                options.AllowAuthorizationCodeFlow()
                    .AllowRefreshTokenFlow()
                    .RequireProofKeyForCodeExchange();

                // Every client gets the volvo scope whatever it asks for (see OAuthEndpoints.CreatePrincipal),
                // so a client that asks for a scope this server does not know is not turned away.
                options.RegisterScopes(OAuthEndpoints.DefaultScope, Scopes.OfflineAccess)
                    .DisableScopeValidation()
                    .IgnoreScopePermissions();

                // A refresh token works once: a second use is refused at once (OAuth 2.1, section 4.3.1).
                options.SetRefreshTokenReuseLeeway(TimeSpan.Zero)
                    .SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(5));

                // Tokens and codes are protected with the server's data protection keys, kept with the database.
                // The keys below are only needed to start: the server issues no identity tokens.
                options.UseDataProtection();
                options.AddEphemeralEncryptionKey().AddEphemeralSigningKey();

                options.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableStatusCodePagesIntegration();

                options.AddEventHandler<OpenIddictServerEvents.HandleConfigurationRequestContext>(handler =>
                    handler.UseSingletonHandler<DescribeRegistration>().SetOrder(int.MaxValue));
                options.AddEventHandler<OpenIddictServerEvents.ApplyAuthorizationResponseContext>(handler =>
                    handler.UseSingletonHandler<IssuerAsConfigured>().SetOrder(OpenIddictServerHandlers.Authentication.AttachIssuer.Descriptor.Order + 1));
            })
            .AddClient(options =>
            {
                // On top of refreshing Volvo tokens (see VolvoId), signs users in with Volvo ID: state, nonce, PKCE,
                // the code exchange and the identity token's signature. Its state tokens are protected with data protection.
                options.AllowAuthorizationCodeFlow();
                options.SetRedirectionEndpointUris(OAuthEndpoints.VolvoCallbackPath);
                options.UseDataProtection();
                // Errors reach the callback too, so a user who declines at Volvo ID is sent back to their MCP client.
                options.UseAspNetCore()
                    .EnableRedirectionEndpointPassthrough()
                    .EnableErrorPassthrough();
            })
            .AddValidation(options =>
            {
                options.UseLocalServer();
                options.UseDataProtection();
                // Check every access token against the database, so revoking a user's tokens takes effect at once.
                options.EnableTokenEntryValidation();
                options.UseAspNetCore()
                    .DisableAccessTokenExtractionFromQueryString()
                    .DisableAccessTokenExtractionFromBodyForm();
            });

        services.AddOptions<OpenIddictServerOptions>().Configure<IOptions<VolvoHttpOptions>>((options, server) =>
        {
            var settings = server.Value;
            if (Uri.TryCreate(settings.Issuer, UriKind.Absolute, out var issuer))
                options.Issuer = issuer;
            options.AccessTokenLifetime = settings.AccessTokenLifetime;
            options.RefreshTokenLifetime = settings.RefreshTokenLifetime;
            foreach (var resource in Resources(settings))
                options.Resources.Add(new Uri(resource));
            options.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain);
        });
        services.AddOptions<OpenIddictClientOptions>().Configure<IOptions<VolvoHttpOptions>>((options, server) =>
        {
            // Missing settings are reported at startup (see VolvoHttpOptions.Validate).
            var registration = options.Registrations.SingleOrDefault(r => r.ProviderName == VolvoId.ProviderName);
            if (registration is null || !Uri.TryCreate(server.Value.VolvoCallbackUrl, UriKind.Absolute, out var callback))
                return;

            registration.RedirectUri = callback;
            registration.Scopes.UnionWith(server.Value.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        });
        // Requests arrive as the public URL (see HttpServer.Build): only a server whose public URL is http, such as one
        // on localhost, is let off the HTTPS requirement.
        services.AddOptions<OpenIddictServerAspNetCoreOptions>().Configure<IOptions<VolvoHttpOptions>>((options, server) =>
            options.DisableTransportSecurityRequirement = !server.Value.UsesHttps);
        services.AddOptions<OpenIddictClientAspNetCoreOptions>().Configure<IOptions<VolvoHttpOptions>>((options, server) =>
            options.DisableTransportSecurityRequirement = !server.Value.UsesHttps);
        services.AddOptions<OpenIddictValidationOptions>().Configure<IOptions<VolvoHttpOptions>>((options, server) =>
        {
            foreach (var resource in Resources(server.Value))
                options.Audiences.Add(resource);
        });

        // Carries a finished Volvo ID sign-in back to /authorize (see OAuthEndpoints).
        services.AddAuthentication().AddCookie(OAuthEndpoints.SignInScheme, options =>
        {
            options.Cookie.Name = "volvo_sign_in";
            options.Cookie.Path = OAuthEndpoints.AuthorizePath;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.IsEssential = true;
            options.ExpireTimeSpan = OAuthEndpoints.SignInLifetime;
            options.SlidingExpiration = false;
        });
        services.AddOptions<CookieAuthenticationOptions>(OAuthEndpoints.SignInScheme).Configure<IOptions<VolvoHttpOptions>>((options, server) =>
            options.Cookie.SecurePolicy = server.Value.UsesHttps ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest);

        services.AddSingleton<McpClientSignIns>();
        services.AddHostedService<Pruning>();
        services.AddSingleton<IAuthorizationHandler, AllowedUserHandler>();
        services.AddAuthorizationBuilder().AddPolicy(McpUserPolicy, policy => policy
            .RequireAuthenticatedUser()
            .AddRequirements(new AllowedUserRequirement()));
    }

    /// <summary>The MCP endpoint, as MCP clients name it in the resource parameter: with or without a trailing slash.</summary>
    public static string[] Resources(VolvoHttpOptions server) => [server.ResourceUrl, server.ResourceUrl + "/"];

    /// <summary>
    /// Writes the issuer as configured, without the trailing slash <see cref="Uri"/> adds to a URL without a path: it must
    /// match the authorization server named in the protected resource metadata exactly (RFC 8414, section 3.3).
    /// </summary>
    private sealed class IssuerAsConfigured(IOptions<VolvoHttpOptions> server)
        : IOpenIddictServerHandler<OpenIddictServerEvents.ApplyAuthorizationResponseContext>
    {
        public ValueTask HandleAsync(OpenIddictServerEvents.ApplyAuthorizationResponseContext context)
        {
            if (context.Response.Iss is not null)
                context.Response.Iss = server.Value.Issuer;
            return default;
        }
    }

    /// <summary>Adds the registration endpoint to the metadata, says that every client is public, and writes the issuer as configured.</summary>
    private sealed class DescribeRegistration(IOptions<VolvoHttpOptions> server)
        : IOpenIddictServerHandler<OpenIddictServerEvents.HandleConfigurationRequestContext>
    {
        public ValueTask HandleAsync(OpenIddictServerEvents.HandleConfigurationRequestContext context)
        {
            context.Metadata[Metadata.Issuer] = server.Value.Issuer;
            context.Metadata["registration_endpoint"] = server.Value.Issuer + OAuthEndpoints.RegisterPath;
            context.TokenEndpointAuthenticationMethods.Clear();
            context.TokenEndpointAuthenticationMethods.Add(ClientAuthenticationMethods.None);
            return default;
        }
    }

    /// <summary>
    /// Matches redirect URIs exactly, except for the port of an http loopback URI: MCP clients that run on the
    /// user's computer listen on whatever port is free at each sign-in (RFC 8252, section 7.3).
    /// </summary>
    private sealed class LoopbackAwareApplicationManager(
        IOpenIddictApplicationCache<OpenIddictEntityFrameworkCoreApplication> cache,
        ILogger<OpenIddictApplicationManager<OpenIddictEntityFrameworkCoreApplication>> logger,
        IOptionsMonitor<OpenIddictCoreOptions> options,
        IOpenIddictApplicationStore<OpenIddictEntityFrameworkCoreApplication> store)
        : OpenIddictApplicationManager<OpenIddictEntityFrameworkCoreApplication>(cache, logger, options, store)
    {
        public override async ValueTask<bool> ValidateRedirectUriAsync(
            OpenIddictEntityFrameworkCoreApplication application, string uri, CancellationToken cancellationToken = default)
        {
            foreach (var registered in await GetRedirectUrisAsync(application, cancellationToken).ConfigureAwait(false))
            {
                if (OAuthEndpoints.IsSameRedirectUri(registered, uri))
                    return true;
            }

            return false;
        }
    }

    private sealed class AllowedUserRequirement : IAuthorizationRequirement;

    /// <summary>Refuses the access tokens of users who were removed from <c>Volvo:AllowedUsers</c> after they signed in.</summary>
    private sealed class AllowedUserHandler(UserAccessPolicy policy) : AuthorizationHandler<AllowedUserRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AllowedUserRequirement requirement)
        {
            var userId = context.User.FindFirst(Claims.Subject)?.Value;
            if (userId is not null && policy.IsAllowed(userId, context.User.FindFirst(Claims.Email)?.Value))
                context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }

    /// <summary>Removes expired and revoked tokens and authorizations from the database now and then.</summary>
    private sealed class Pruning(IServiceScopeFactory scopes, TimeProvider time, ILogger<Pruning> logger) : BackgroundService
    {
        private static readonly TimeSpan Interval = TimeSpan.FromHours(6);

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(Interval, time);
            do
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var threshold = time.GetUtcNow().AddDays(-1);
                    await scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>().PruneAsync(threshold, stoppingToken);
                    await scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>().PruneAsync(threshold, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Removing expired tokens from the database failed.");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
    }
}

/// <summary>Ends what a user's MCP clients hold, so their next request is refused and they sign in again.</summary>
internal sealed class McpClientSignIns(IServiceScopeFactory scopes)
{
    public async Task RevokeAsync(string userId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>().RevokeBySubjectAsync(userId, cancellationToken);
        await scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>().RevokeBySubjectAsync(userId, cancellationToken);
    }
}
