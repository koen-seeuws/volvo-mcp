using System.ComponentModel;
using ModelContextProtocol.Server;
using Volvo.Api.Location;

namespace Volvo.MCP.Tools;

/// <summary>Tools for the Volvo Location API.</summary>
[McpServerToolType]
internal class LocationTools(LocationService service, DefaultVehicleResolver vehicles)
{
    [McpServerTool(Name = "get_vehicle_location", Title = "Get vehicle location", ReadOnly = true, OpenWorld = true)]
    [Description("Gets the last known location of the vehicle (latitude, longitude, heading and when it was recorded), " +
                 "with a map link. Requires the location:read scope.")]
    public async Task<VehicleLocation> GetVehicleLocation(
        [Description("Vehicle identification number (VIN). Leave empty to use the default vehicle: the configured one, or the only vehicle on the account.")]
        string? vin = null,
        CancellationToken cancellationToken = default) =>
        await service.GetVehicleLocationAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);
}
