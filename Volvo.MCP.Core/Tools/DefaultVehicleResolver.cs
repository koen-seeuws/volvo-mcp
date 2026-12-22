using Microsoft.Extensions.Caching.Memory;
using ModelContextProtocol;
using Volvo.MCP.Authentication;
using Volvo.Api.ConnectedVehicle;

namespace Volvo.MCP.Tools;

/// <summary>
/// Decides which vehicle a tool call is about when no VIN is passed: the user's default VIN (the configured
/// <c>Volvo:Vin</c> for stdio), or else the only vehicle connected to the user's Volvo ID.
/// </summary>
internal sealed class DefaultVehicleResolver(
    ConnectedVehicleService service,
    IVolvoUserContext user,
    IMemoryCache cache)
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);

    /// <summary>Returns <paramref name="vin"/>, or the default vehicle when it is empty.</summary>
    public async ValueTask<string> ResolveAsync(string? vin, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(vin))
            return vin.Trim();
        if (!string.IsNullOrWhiteSpace(user.DefaultVin) && user.DefaultVin is var configured)
            return configured.Trim();

        var key = $"default-vin:{user.UserId}";
        if (cache.TryGetValue(key, out string? cached) && cached is not null)
            return cached;

        var vehicles = await service.ListVehiclesAsync(cancellationToken).ConfigureAwait(false);
        var vins = vehicles.Select(v => v.Vin).Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToList() ?? [];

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
