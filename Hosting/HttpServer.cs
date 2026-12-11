using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;
using Volvo.MCP.OAuth;
using Volvo.MCP.OAuth.Pages;

namespace Volvo.MCP.Hosting;

/// <summary>
/// The hosted server: MCP over Streamable HTTP at <c>/mcp</c>, where every user signs in with their own Volvo ID.
/// </summary>
internal static class HttpServer
{
    public const string McpPath = "/mcp";
    private const string McpRateLimitPolicy = "mcp";

    /// <summary>Creates the builder with every service registered; tests adjust it before building.</summary>
    public static WebApplicationBuilder CreateBuilder(string[] args)
    {
        // appsettings.json sits next to the executable, wherever the server is started from.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });
        var services = builder.Services;

        services.AddVolvo(builder.Configuration);

        services
            .AddOptions<VolvoHttpOptions>()
            .Bind(builder.Configuration.GetSection(VolvoHttpOptions.SectionName))
            .PostConfigure(VolvoHttpOptions.ApplyDefaults)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<VolvoHttpOptions>, ServerOptionsValidator>();
        services.AddSingleton<IStartupFilter, ConfigurationReport>();

        // Who is calling: the user behind the MCP access token, and their Volvo ID token.
        services.AddHttpContextAccessor();
        services.AddSingleton<IVolvoUserContext, HttpVolvoUserContext>();
        services.AddSingleton<VolvoUserStore>();
        services.AddSingleton<IVolvoRefreshTokenStore>(provider => provider.GetRequiredService<VolvoUserStore>());
        services.AddSingleton<UserAccessPolicy>();

        // Data protection encrypts the stored Volvo refresh tokens and the sign-in state; keep its keys with the database.
        services.AddDataProtection().SetApplicationName("Volvo.MCP");
        services.AddOptions<KeyManagementOptions>().Configure<IOptions<VolvoHttpOptions>>((keys, server) =>
            keys.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(Path.Combine(server.Value.DataPath!, "keys")), NullLoggerFactory.Instance));

        // The sign-in pages are Razor components, rendered on the server only.
        services.AddRazorComponents();

        services.AddAntiforgery(options =>
        {
            options.Cookie.Name = "volvo_mcp_antiforgery";
            options.FormFieldName = "antiforgery";
        });
        services.AddOptions<Microsoft.AspNetCore.Antiforgery.AntiforgeryOptions>().Configure<IOptions<VolvoHttpOptions>>((antiforgery, server) =>
            antiforgery.Cookie.SecurePolicy = server.Value.UsesHttps
                ? Microsoft.AspNetCore.Http.CookieSecurePolicy.Always
                : Microsoft.AspNetCore.Http.CookieSecurePolicy.SameAsRequest);

        // The OAuth authorization server MCP clients sign in with; it also validates their access tokens.
        services.AddAuthorizationServer();

        // Access tokens are validated by OpenIddict; challenges point MCP clients to the protected resource metadata.
        services
            .AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
                options.DefaultForbidScheme = McpAuthenticationDefaults.AuthenticationScheme;
            })
            .AddMcp();
        services.AddOptions<McpAuthenticationOptions>(McpAuthenticationDefaults.AuthenticationScheme)
            .Configure<IOptions<VolvoHttpOptions>>((mcp, server) => mcp.ResourceMetadata = new ProtectedResourceMetadata
            {
                Resource = server.Value.ResourceUrl,
                AuthorizationServers = [server.Value.Issuer],
                ScopesSupported = [OAuthEndpoints.DefaultScope],
                BearerMethodsSupported = ["header"],
                ResourceName = "Volvo MCP",
            });

        // MCP requests are limited per signed-in user; sign-in requests per client address (see Build).
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(McpRateLimitPolicy, context =>
            {
                var perMinute = context.RequestServices.GetRequiredService<IOptions<VolvoHttpOptions>>().Value.RequestsPerMinute;
                var user = context.User.FindFirst(OpenIddictConstants.Claims.Subject)?.Value ?? "anonymous";
                return RateLimitPartition.GetFixedWindowLimiter(user, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = perMinute,
                    Window = TimeSpan.FromMinutes(1),
                });
            });
        });

        // Stateless: every request stands alone, so the signed-in user is known on each one and
        // the server keeps no session state between requests.
        services
            .AddMcpServer()
            .WithHttpTransport(options => options.Stateless = true)
            .WithToolsFromAssembly()
            .WithVolvoErrors();

        return builder;
    }

    /// <summary>Builds the app and maps its endpoints.</summary>
    public static WebApplication Build(WebApplicationBuilder builder)
    {
        var app = builder.Build();

        // Behind a reverse proxy the server sees an internal address, often over plain http. It always answers as its
        // public URL: OpenIddict builds its metadata from the request, and checks that Volvo ID's callback arrives at
        // exactly the redirect URI it sent.
        if (Uri.TryCreate(app.Services.GetRequiredService<IOptions<VolvoHttpOptions>>().Value.Issuer, UriKind.Absolute, out var publicUrl))
        {
            var host = HostString.FromUriComponent(publicUrl);
            app.Use((context, next) =>
            {
                context.Request.Scheme = publicUrl.Scheme;
                context.Request.Host = host;
                return next(context);
            });
        }

        // The sign-in pages are never cached or framed, and load nothing but their own inline styles.
        app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                if (context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
                {
                    var headers = context.Response.Headers;
                    headers.CacheControl = "no-store";
                    headers.XFrameOptions = "DENY";
                    headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'";
                    headers["Referrer-Policy"] = "no-referrer";
                }
                return Task.CompletedTask;
            });
            return next(context);
        });

        // Errors OpenIddict cannot send back to the client, such as an unknown client or redirect URI, get a page.
        app.UseStatusCodePages(async (StatusCodeContext context) =>
        {
            if (context.HttpContext.GetOpenIddictServerResponse() is { Error: not null } response)
                await new RazorComponentResult<ErrorPage>(new
                {
                    Title = "This connection cannot continue",
                    Message = $"{response.ErrorDescription ?? response.Error} Remove the server from your MCP client and add it again if this keeps happening.",
                }) { StatusCode = context.HttpContext.Response.StatusCode }.ExecuteAsync(context.HttpContext);
        });

        // An issuer with a path has its metadata at /.well-known/oauth-authorization-server/{path} (RFC 8414, section 3.1).
        app.Use((context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/.well-known/oauth-authorization-server", out var rest) && rest.HasValue)
                context.Request.Path = "/.well-known/oauth-authorization-server";
            return next(context);
        });

        // Sign-in requests per client address. Before authentication, where OpenIddict answers /token itself.
        app.UseWhen(context => OAuthEndpoints.IsSignInPath(context.Request.Path), branch => branch.UseRateLimiter(new RateLimiterOptions
        {
            RejectionStatusCode = StatusCodes.Status429TooManyRequests,
            GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 30,
                    Window = TimeSpan.FromMinutes(1),
                })),
        }));

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();

        app.MapGet("/healthz", () => Results.Text("ok"));
        app.MapOAuthEndpoints();
        app.MapMcp(McpPath).RequireAuthorization(AuthorizationServer.McpUserPolicy).RequireRateLimiting(McpRateLimitPolicy);

        return app;
    }

    /// <summary>Stops the server at startup, naming every setting that is missing or wrong.</summary>
    private sealed class ServerOptionsValidator(IOptions<VolvoOptions> volvo, IHostEnvironment environment) : IValidateOptions<VolvoHttpOptions>
    {
        public ValidateOptionsResult Validate(string? name, VolvoHttpOptions options)
        {
            var problems = VolvoHttpOptions.Validate(options, volvo.Value).ToList();
            return problems.Count == 0
                ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail([Summary(), .. problems]);
        }

        private string Summary() => environment.IsDevelopment()
            ? "The http server is not fully configured (see appsettings.json and your user secrets)."
            : $"The http server is not fully configured (see appsettings.json). The environment is {environment.EnvironmentName}: " +
              "user secrets and appsettings.Development.json are only read when DOTNET_ENVIRONMENT is Development.";
    }

    /// <summary>Logs, at startup, what is missing from the configuration and who may sign in.</summary>
    private sealed class ConfigurationReport(
        IOptions<VolvoOptions> volvo, IOptionsMonitor<VolvoHttpOptions> server, IConfiguration configuration,
        ILogger<ConfigurationReport> logger) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            var settings = server.CurrentValue;
            foreach (var problem in VolvoHttpOptions.Validate(settings, volvo.Value))
                logger.LogCritical("{Problem}", problem);

            if (settings.AllowAllUsers)
                logger.LogWarning("Volvo:Http:AllowAllUsers is set: every Volvo ID user can sign in and use your API key.");
            else if (settings.AllowedUsers.Count == 0)
                logger.LogWarning("No Volvo ID user is allowed to sign in. Sign in once, then add the user id shown to Volvo:Http:AllowedUsers.");

            // Every user signs in themselves: the single-user settings are never bound here.
            if (configuration.GetSection(VolvoStdioOptions.SectionName).AsEnumerable().Any(s => !string.IsNullOrWhiteSpace(s.Value)))
                logger.LogWarning("{Section} is ignored by the http server: every user signs in with their own Volvo ID.", VolvoStdioOptions.SectionName);
            MovedSettings.Report(configuration, logger);

            logger.LogInformation("MCP endpoint: {ResourceUrl}. Register {CallbackUrl} as a redirect URI of your Volvo application.",
                settings.ResourceUrl, settings.VolvoCallbackUrl);
            return next;
        }
    }
}
