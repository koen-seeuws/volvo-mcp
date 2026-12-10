namespace Volvo.MCP.Models.ConnectedVehicleModels;

/// <summary>Door, hood, tailgate, tank lid and central lock status. Doors are UNSPECIFIED, OPEN, CLOSED or AJAR; the lock is UNSPECIFIED, UNLOCKED or LOCKED.</summary>
public sealed record Doors(
    VehicleValue<string?>? CentralLock,
    VehicleValue<string?>? FrontLeftDoor,
    VehicleValue<string?>? FrontRightDoor,
    VehicleValue<string?>? RearLeftDoor,
    VehicleValue<string?>? RearRightDoor,
    VehicleValue<string?>? Hood,
    VehicleValue<string?>? Tailgate,
    VehicleValue<string?>? TankLid);

/// <summary>Window and sunroof status: UNSPECIFIED, OPEN, CLOSED or AJAR.</summary>
public sealed record Windows(
    VehicleValue<string?>? FrontLeftWindow,
    VehicleValue<string?>? FrontRightWindow,
    VehicleValue<string?>? RearLeftWindow,
    VehicleValue<string?>? RearRightWindow,
    VehicleValue<string?>? Sunroof);

/// <summary>Tyre pressure warnings: UNSPECIFIED, NO_WARNING, VERY_LOW_PRESSURE, LOW_PRESSURE or HIGH_PRESSURE.</summary>
public sealed record Tyres(
    VehicleValue<string?>? FrontLeft,
    VehicleValue<string?>? FrontRight,
    VehicleValue<string?>? RearLeft,
    VehicleValue<string?>? RearRight);

/// <summary>Exterior light warnings, per bulb: UNSPECIFIED, NO_WARNING or FAILURE.</summary>
public sealed record ExteriorWarnings(
    VehicleValue<string?>? BrakeLightLeftWarning,
    VehicleValue<string?>? BrakeLightCenterWarning,
    VehicleValue<string?>? BrakeLightRightWarning,
    VehicleValue<string?>? FogLightFrontWarning,
    VehicleValue<string?>? FogLightRearWarning,
    VehicleValue<string?>? PositionLightFrontLeftWarning,
    VehicleValue<string?>? PositionLightFrontRightWarning,
    VehicleValue<string?>? PositionLightRearLeftWarning,
    VehicleValue<string?>? PositionLightRearRightWarning,
    VehicleValue<string?>? HighBeamLeftWarning,
    VehicleValue<string?>? HighBeamRightWarning,
    VehicleValue<string?>? LowBeamLeftWarning,
    VehicleValue<string?>? LowBeamRightWarning,
    VehicleValue<string?>? DaytimeRunningLightLeftWarning,
    VehicleValue<string?>? DaytimeRunningLightRightWarning,
    VehicleValue<string?>? TurnIndicationFrontLeftWarning,
    VehicleValue<string?>? TurnIndicationFrontRightWarning,
    VehicleValue<string?>? TurnIndicationRearLeftWarning,
    VehicleValue<string?>? TurnIndicationRearRightWarning,
    VehicleValue<string?>? RegistrationPlateLightWarning,
    VehicleValue<string?>? SideMarkLightsWarning,
    VehicleValue<string?>? HazardLightsWarning,
    VehicleValue<string?>? ReverseLightsWarning);

/// <summary>Service and washer fluid status, and how long until the next service. Warnings are e.g. NO_WARNING, TOO_LOW or SERVICE_REQUIRED.</summary>
public sealed record Diagnostics(
    VehicleValue<string?>? ServiceWarning,
    VehicleValue<string?>? ServiceTrigger,
    VehicleValue<double?>? EngineHoursToService,
    VehicleValue<double?>? DistanceToService,
    VehicleValue<string?>? WasherFluidLevelWarning,
    VehicleValue<double?>? TimeToService);

/// <summary>Engine oil and coolant level warnings.</summary>
public sealed record EngineDiagnostics(
    VehicleValue<string?>? OilLevelWarning,
    VehicleValue<string?>? EngineCoolantLevelWarning);

/// <summary>Whether the engine is running.</summary>
public sealed record EngineStatusResponse(VehicleValue<string?>? EngineStatus);

/// <summary>Brake fluid level warning.</summary>
public sealed record BrakeStatus(VehicleValue<string?>? BrakeFluidLevelWarning);

/// <summary>Remaining fuel (litres) and/or battery charge level (%), depending on the powertrain.</summary>
public sealed record FuelAndBattery(
    VehicleValue<double?>? FuelAmount,
    VehicleValue<double?>? BatteryChargeLevel);

/// <summary>Odometer reading.</summary>
public sealed record OdometerReading(VehicleValue<double?>? Odometer);

/// <summary>Trip statistics calculated by the vehicle. Which values are present depends on the powertrain.</summary>
public sealed record Statistics(
    VehicleValue<double?>? AverageFuelConsumption,
    VehicleValue<double?>? AverageEnergyConsumption,
    VehicleValue<double?>? AverageFuelConsumptionAutomatic,
    VehicleValue<double?>? AverageEnergyConsumptionAutomatic,
    VehicleValue<double?>? AverageEnergyConsumptionSinceCharge,
    VehicleValue<double?>? DistanceToEmptyTank,
    VehicleValue<double?>? DistanceToEmptyBattery,
    VehicleValue<double?>? AverageSpeed,
    VehicleValue<double?>? AverageSpeedAutomatic,
    VehicleValue<double?>? TripMeterManual,
    VehicleValue<double?>? TripMeterAutomatic);
