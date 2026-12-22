using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Volvo.Api.Authentication;
using Volvo.Api.ConnectedVehicle;
using Volvo.Api.Energy;
using Volvo.Api.EnergyDevice;
using Volvo.Api.Location;

namespace Volvo.Api;

public static class VolvoApiServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="ConnectedVehicleService"/>, <see cref="EnergyService"/>, <see cref="EnergyDeviceService"/> and
    /// <see cref="LocationService"/>. Their requests carry the API key from <see cref="VolvoApiOptions"/> and the access
    /// token from the registered <see cref="IVolvoTokenSource"/>.
    /// </summary>
    public static IServiceCollection AddVolvoApi(this IServiceCollection services)
    {
        services.AddOptions<VolvoApiOptions>();
        services.AddTransient<VolvoAuthenticationHandler>();

        Add<ConnectedVehicleService>("connected-vehicle/v2/");
        Add<EnergyService>("energy/v2/");
        Add<EnergyDeviceService>("energy-device/v1/");
        Add<LocationService>("location/v1/");
        return services;

        void Add<TService>(string path) where TService : class => services
            .AddHttpClient<TService>((provider, client) =>
            {
                var baseUrl = provider.GetRequiredService<IOptions<VolvoApiOptions>>().Value.BaseUrl;
                client.BaseAddress = new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), path);
                client.Timeout = TimeSpan.FromSeconds(60);
            })
            .AddVolvoAuthentication();
    }
}
