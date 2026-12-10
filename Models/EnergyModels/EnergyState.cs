namespace Volvo.MCP.Models.EnergyModels;

/// <summary>Response of <c>GET /energy/v2/vehicles/{vin}/state</c>: the vehicle's latest energy state.</summary>
/// <param name="BatteryChargeLevel">Battery state of charge, in percent.</param>
/// <param name="ElectricRange">Estimated electric range, in km or mi depending on the market.</param>
/// <param name="ChargerConnectionStatus">CONNECTED, DISCONNECTED or FAULT (connected, but the charger is faulty).</param>
/// <param name="ChargingStatus">CHARGING, IDLE, SCHEDULED, DISCHARGING, ERROR or DONE.</param>
/// <param name="ChargingType">AC, DC or NONE.</param>
/// <param name="ChargerPowerStatus">Status of the power the charger provides to the vehicle, e.g. NO_POWER_AVAILABLE.</param>
/// <param name="EstimatedChargingTimeToTargetBatteryChargeLevel">Minutes until the target charge level is reached.</param>
/// <param name="TargetBatteryChargeLevel">Target battery charge level, in percent.</param>
/// <param name="ChargingCurrentLimit">Charging current limit, in ampere. Not available for the EX30.</param>
/// <param name="ChargingPower">Current charging power, in watts.</param>
public sealed record EnergyState(
    EnergyValue<double?>? BatteryChargeLevel,
    EnergyValue<double?>? ElectricRange,
    EnergyValue<string>? ChargerConnectionStatus,
    EnergyValue<string>? ChargingStatus,
    EnergyValue<string>? ChargingType,
    EnergyValue<string>? ChargerPowerStatus,
    EnergyValue<double?>? EstimatedChargingTimeToTargetBatteryChargeLevel,
    EnergyValue<double?>? TargetBatteryChargeLevel,
    EnergyValue<double?>? ChargingCurrentLimit,
    EnergyValue<double?>? ChargingPower);
