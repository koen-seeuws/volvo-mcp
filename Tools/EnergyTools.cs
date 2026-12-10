using System.ComponentModel;
using ModelContextProtocol.Server;
using Volvo.MCP.Models.EnergyModels;
using Volvo.MCP.Services;

namespace Volvo.MCP.Tools;

/// <summary>Tools for the Volvo Energy API.</summary>
[McpServerToolType]
internal class EnergyTools(EnergyService service)
{
    private const string VinDescription = "Vehicle identification number (VIN). Leave empty to use the default vehicle: the configured one, or the only vehicle on the account.";

    [McpServerTool(Name = "get_energy_state", Title = "Get battery and charging state", ReadOnly = true, OpenWorld = true)]
    [Description("Gets the vehicle's latest energy state: battery charge level (%), electric range, charger connection, " +
                 "charging status and type (AC/DC), estimated time to the target charge level, target charge level, " +
                 "charging current limit (not available for the EX30) and charging power (W). Each value has a status: when it is ERROR, the code and " +
                 "message say why the value is unavailable. Requires the energy:state:read scope.")]
    public Task<EnergyState> GetEnergyState(
        [Description(VinDescription)] string? vin = null,
        CancellationToken cancellationToken = default) =>
        service.GetEnergyStateAsync(vin, cancellationToken);

    [McpServerTool(Name = "get_energy_capabilities", Title = "Get energy capabilities", ReadOnly = true, OpenWorld = true)]
    [Description("Gets which energy data points the vehicle supports, e.g. whether it reports charging power or " +
                 "electric range. Requires the energy:state:read scope.")]
    public Task<EnergyCapabilities> GetEnergyCapabilities(
        [Description(VinDescription)] string? vin = null,
        CancellationToken cancellationToken = default) =>
        service.GetCapabilitiesAsync(vin, cancellationToken);

    [McpServerTool(Name = "get_voc_subscription", Title = "Get Volvo On Call subscription", ReadOnly = true, OpenWorld = true)]
    [Description("Gets whether the vehicle has a premium Volvo On Call subscription. Requires the energy:state:read scope.")]
    public Task<VocSubscriptionResponse> GetVocSubscription(
        [Description(VinDescription)] string? vin = null,
        CancellationToken cancellationToken = default) =>
        service.GetVocSubscriptionAsync(vin, cancellationToken);
}
