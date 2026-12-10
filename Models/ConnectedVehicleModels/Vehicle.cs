namespace Volvo.MCP.Models.ConnectedVehicleModels;

/// <summary>A vehicle connected to the user's Volvo ID.</summary>
public sealed record VehicleVin(string Vin);

/// <summary>Generic properties of a vehicle, from <c>GET /vehicles/{vin}</c>.</summary>
/// <param name="Gearbox">AUTOMATIC or MANUAL.</param>
/// <param name="FuelType">DIESEL, PETROL, PETROL/ELECTRIC, DIESEL/ELECTRIC, ELECTRIC or NONE.</param>
/// <param name="BatteryCapacityKWH">Battery capacity in kWh, for electric and hybrid vehicles.</param>
public sealed record VehicleDetails(
    string Vin,
    int? ModelYear,
    string? Gearbox,
    string? FuelType,
    string? ExternalColour,
    double? BatteryCapacityKWH,
    VehicleSpecifications? Specifications,
    VehicleImages? Images,
    VehicleDescriptions? Descriptions);

/// <summary>Technical specifications of a vehicle. Fields may be missing, e.g. the licence plate in some markets.</summary>
public sealed record VehicleSpecifications(
    int? EngineCapacityCc,
    double? EnginePowerKw,
    string? FirstRegistrationDate,
    double? CurbWeightKg,
    double? GrossWeightKg,
    int? NumberOfSeats,
    string? DriveType,
    string? LicensePlate);

/// <summary>Generic images of the vehicle. The URLs expire and should not be cached.</summary>
public sealed record VehicleImages(string? ExteriorImageUrl, string? InternalImageUrl);

public sealed record VehicleDescriptions(string? Model, string? Upholstery, string? Steering);
