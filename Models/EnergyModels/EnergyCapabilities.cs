namespace Volvo.MCP.Models.EnergyModels;

/// <summary>Response of <c>GET /energy/v2/vehicles/{vin}/capabilities</c>.</summary>
public sealed record EnergyCapabilities(EnergyStateCapability? GetEnergyState);

/// <summary>Whether an endpoint or data point is supported by the vehicle.</summary>
public sealed record Capability(bool IsSupported);

/// <summary>Support for the energy state endpoint and each of its data points.</summary>
public sealed record EnergyStateCapability(
    bool IsSupported,
    Capability? BatteryChargeLevel,
    Capability? ElectricRange,
    Capability? ChargerConnectionStatus,
    Capability? ChargingSystemStatus,
    Capability? ChargingType,
    Capability? ChargerPowerStatus,
    Capability? EstimatedChargingTimeToTargetBatteryChargeLevel,
    Capability? TargetBatteryChargeLevel,
    Capability? ChargingCurrentLimit,
    Capability? ChargingPower);
