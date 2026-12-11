namespace Volvo.Api.Energy;

/// <summary>
/// Client for the <a href="https://developer.volvocars.com/apis/energy/v2/overview/">Energy API v2</a>.
/// </summary>
public class EnergyService(HttpClient httpClient) : VolvoApiClient(httpClient)
{
    /// <summary>Gets the latest energy state (battery, range, charging) of a vehicle.</summary>
    public Task<EnergyState> GetEnergyStateAsync(string vin, CancellationToken cancellationToken = default) =>
        GetAsync<EnergyState>($"vehicles/{Segment(vin)}/state", cancellationToken);

    /// <summary>Gets which energy endpoints and data points the vehicle supports.</summary>
    public Task<EnergyCapabilities> GetCapabilitiesAsync(string vin, CancellationToken cancellationToken = default) =>
        GetAsync<EnergyCapabilities>($"vehicles/{Segment(vin)}/capabilities", cancellationToken);

    /// <summary>Gets the vehicle's Volvo On Call subscription status.</summary>
    public Task<VocSubscriptionResponse> GetVocSubscriptionAsync(string vin, CancellationToken cancellationToken = default) =>
        GetAsync<VocSubscriptionResponse>($"vehicles/{Segment(vin)}/voc-subscription", cancellationToken);
}
