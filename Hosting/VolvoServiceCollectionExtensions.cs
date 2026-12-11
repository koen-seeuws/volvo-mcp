using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using Volvo.Api;
using Volvo.Api.Authentication;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;
using Volvo.MCP.Tools;

namespace Volvo.MCP.Hosting;

/// <summary>Registers what both transports share: the options, the Volvo API clients and what the tools use.</summary>
internal static class VolvoServiceCollectionExtensions
{
    public static IServiceCollection AddVolvo(this IServiceCollection services, IConfiguration configuration)
    {
        // Configuration: the "Volvo" section of appsettings.json, overridable with e.g. Volvo__ApiKey or --Volvo:ApiKey.
        services
            .AddOptions<VolvoOptions>()
            .Bind(configuration.GetSection(VolvoOptions.SectionName))
            .PostConfigure(VolvoOptions.ApplyDefaults);

        // Only the stdio server binds Volvo:Stdio; over http these stay empty, as every user signs in themselves.
        services.AddOptions<VolvoStdioOptions>();

        // Volvo APIs: every request needs the VCC API key and a Volvo ID access token, refreshed through OpenIddict's
        // client. Where each user's refresh token is kept is up to the registered IVolvoRefreshTokenStore.
        services.AddVolvoApi();
        services.AddOptions<VolvoApiOptions>().Configure<IOptions<VolvoOptions>>((api, volvo) =>
        {
            api.ApiKey = volvo.Value.ApiKey;
            api.BaseUrl = volvo.Value.BaseUrl;
        });
        services.TryAddSingleton(TimeProvider.System);
        services.AddVolvoId();
        services.AddSingleton<VolvoTokenSource>();
        services.AddSingleton<IVolvoTokenSource>(provider => provider.GetRequiredService<VolvoTokenSource>());

        services.AddMemoryCache();
        services.AddScoped<DefaultVehicleResolver>();
        return services;
    }

    /// <summary>
    /// Passes the message of a failed Volvo API call on to the MCP client. The SDK only does that for
    /// <see cref="McpException"/>; for other exceptions the client just learns that the tool failed.
    /// </summary>
    public static IMcpServerBuilder WithVolvoErrors(this IMcpServerBuilder builder) =>
        builder.WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, cancellationToken) =>
        {
            try
            {
                return await next(context, cancellationToken);
            }
            catch (Exception ex) when (ex is VolvoApiException or VolvoAuthenticationException)
            {
                throw new McpException(ex.Message, ex);
            }
        }));
}
