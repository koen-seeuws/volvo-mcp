using Microsoft.Extensions.Options;
using Volvo.MCP.Configuration;
using Volvo.MCP.Models.EnergyModels;

namespace Volvo.MCP.Services;

/// <summary>
/// Client for the <a href="https://developer.volvocars.com/apis/energy/v2/overview/">Energy API v2</a>.
/// </summary>
internal class EnergyService(IHttpClientFactory httpClientFactory, IOptions<VolvoOptions> options, DefaultVehicleResolver vehicles)
    : VolvoApiClient(httpClientFactory, VolvoApi.Energy, options)
{
    /// <summary>Gets the latest energy state (battery, range, charging) of a vehicle.</summary>
    public async Task<EnergyState> GetEnergyStateAsync(string? vin, CancellationToken cancellationToken = default) =>
        await GetAsync<EnergyState>($"vehicles/{Segment(await vehicles.ResolveAsync(vin, cancellationToken).ConfigureAwait(false))}/state", cancellationToken).ConfigureAwait(false);

    /// <summary>Gets which energy endpoints and data points the vehicle supports.</summary>
    public async Task<EnergyCapabilities> GetCapabilitiesAsync(string? vin, CancellationToken cancellationToken = default) =>
        await GetAsync<EnergyCapabilities>($"vehicles/{Segment(await vehicles.ResolveAsync(vin, cancellationToken).ConfigureAwait(false))}/capabilities", cancellationToken).ConfigureAwait(false);

    /// <summary>Gets the vehicle's Volvo On Call subscription status.</summary>
    public async Task<VocSubscriptionResponse> GetVocSubscriptionAsync(string? vin, CancellationToken cancellationToken = default) =>
        await GetAsync<VocSubscriptionResponse>($"vehicles/{Segment(await vehicles.ResolveAsync(vin, cancellationToken).ConfigureAwait(false))}/voc-subscription", cancellationToken).ConfigureAwait(false);
}
