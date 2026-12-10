using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;
using Volvo.MCP.Models.ConnectedVehicleModels;

namespace Volvo.MCP.Services;

/// <summary>
/// Decides which vehicle a tool call is about when no VIN is passed: the configured <c>Volvo:Stdio:Vin</c>
/// (stdio only), or else the only vehicle connected to the user's Volvo ID.
/// </summary>
internal sealed class DefaultVehicleResolver(
    IHttpClientFactory httpClientFactory,
    IOptions<VolvoOptions> options,
    IOptions<VolvoStdioOptions> stdio,
    IVolvoUserContext user,
    IMemoryCache cache)
    : VolvoApiClient(httpClientFactory, VolvoApi.ConnectedVehicle, options)
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);

    /// <summary>Returns <paramref name="vin"/>, or the default vehicle when it is empty.</summary>
    public async ValueTask<string> ResolveAsync(string? vin, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(vin))
            return vin.Trim();
        if (!string.IsNullOrWhiteSpace(stdio.Value.Vin) && stdio.Value.Vin is var configured)
            return configured.Trim();

        var key = $"default-vin:{user.UserId}";
        if (cache.TryGetValue(key, out string? cached) && cached is not null)
            return cached;

        var response = await GetAsync<DataResponse<List<VehicleVin>>?>("vehicles", cancellationToken).ConfigureAwait(false);
        var vins = response?.Data?.Select(v => v.Vin).Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToList() ?? [];

        switch (vins.Count)
        {
            case 0:
                throw new McpException("No vehicles are connected to this Volvo ID.");
            case 1:
                cache.Set(key, vins[0], CacheDuration);
                return vins[0];
            default:
                throw new McpException(
                    $"No VIN was given and this Volvo ID has {vins.Count} vehicles: {string.Join(", ", vins)}. Pass the VIN of the vehicle you mean.");
        }
    }
}
