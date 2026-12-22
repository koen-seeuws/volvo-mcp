using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;
using Volvo.MCP.Hosting;
using Volvo.MCP.OAuth;
using Volvo.MCP.OAuth.Pages;

// A hosted server where every user signs in with their own Volvo ID: MCP over Streamable HTTP at /mcp.

const string mcpRateLimitPolicy = "mcp";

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
services.AddSingleton<IVolvoTokenStore>(provider => provider.GetRequiredService<VolvoUserStore>());
services.AddSingleton<UserAccessPolicy>();

// Data protection encrypts the stored Volvo tokens and the sign-in state; its keys are in the database, where
// every server that shares it finds them.
services.AddDataProtection().SetApplicationName("Volvo.MCP").PersistKeysToDbContext<ServerDbContext>();

// The sign-in pages are Razor components, rendered on the server only.
services.AddRazorComponents();

services.AddAntiforgery(options =>
{
    options.Cookie.Name = "volvo_mcp_antiforgery";
    options.FormFieldName = "antiforgery";
});
services.AddOptions<AntiforgeryOptions>().Configure<IOptions<VolvoHttpOptions>>((antiforgery, server) =>
    antiforgery.Cookie.SecurePolicy = server.Value.UsesHttps
        ? CookieSecurePolicy.Always
        : CookieSecurePolicy.SameAsRequest);

// The OAuth authorization server MCP clients sign in with; it also validates their access tokens.
services.AddAuthorizationServer(builder.Environment);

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

// MCP requests are limited per signed-in user; sign-in requests per client address (see below).
services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(mcpRateLimitPolicy, context =>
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
    .WithVolvoTools();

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
app.MapMcp("/mcp").RequireAuthorization(AuthorizationServer.McpUserPolicy).RequireRateLimiting(mcpRateLimitPolicy);

await app.RunAsync();
