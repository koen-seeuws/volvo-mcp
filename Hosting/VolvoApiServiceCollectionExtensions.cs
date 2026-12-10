using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;
using Volvo.MCP.Services;

namespace Volvo.MCP.Hosting;

/// <summary>Registers what both transports share: the options, the Volvo API clients and the services the tools use.</summary>
internal static class VolvoApiServiceCollectionExtensions
{
    public static IServiceCollection AddVolvoApis(this IServiceCollection services, IConfiguration configuration)
    {
        // Configuration: the "Volvo" section of appsettings.json, overridable with e.g. Volvo__ApiKey or --Volvo:ApiKey.
        services
            .AddOptions<VolvoOptions>()
            .Bind(configuration.GetSection(VolvoOptions.SectionName))
            .PostConfigure(VolvoOptions.ApplyDefaults);

        // Only the stdio server binds Volvo:Stdio; over http these stay empty, as every user signs in themselves.
        services.AddOptions<VolvoStdioOptions>();

        // Authentication: every Volvo API needs the VCC API key and a Volvo ID access token.
        // Which token is used is up to the registered IVolvoTokenSource.
        services.AddTransient<VolvoAuthenticationHandler>();
        services.AddHttpClient(VolvoApi.Authentication);
        services.AddSingleton<VolvoIdClient>();

        // Volvo APIs
        AddVolvoApiClient(services, VolvoApi.ConnectedVehicle, VolvoApi.ConnectedVehiclePath);
        AddVolvoApiClient(services, VolvoApi.EnergyDevice, VolvoApi.EnergyDevicePath);
        AddVolvoApiClient(services, VolvoApi.Energy, VolvoApi.EnergyPath);
        AddVolvoApiClient(services, VolvoApi.Location, VolvoApi.LocationPath);

        services.AddMemoryCache();
        services.AddScoped<DefaultVehicleResolver>();
        services.AddScoped<ConnectedVehicleService>();
        services.AddScoped<EnergyDeviceService>();
        services.AddScoped<EnergyService>();
        services.AddScoped<LocationService>();

        return services;
    }

    private static void AddVolvoApiClient(IServiceCollection services, string name, string relativePath) =>
        services
            .AddHttpClient(name, (provider, client) =>
            {
                var baseUrl = provider.GetRequiredService<IOptions<VolvoOptions>>().Value.BaseUrl;
                client.BaseAddress = new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), relativePath);
                client.Timeout = TimeSpan.FromSeconds(60);
            })
            .AddHttpMessageHandler<VolvoAuthenticationHandler>();
}
