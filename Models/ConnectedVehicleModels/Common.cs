namespace Volvo.MCP.Models.ConnectedVehicleModels;

/// <summary>The <c>data</c> envelope that wraps every Connected Vehicle API response.</summary>
public sealed record DataResponse<T>(T? Data);

/// <summary>A value reported by the vehicle.</summary>
/// <param name="Value">The value, e.g. <c>LOCKED</c>, <c>CLOSED</c> or a number.</param>
/// <param name="Unit">Unit of the value, when it has one (e.g. <c>km</c>, <c>%</c>, <c>l</c>).</param>
/// <param name="Timestamp">When the value was last retrieved from the vehicle.</param>
public sealed record VehicleValue<T>(T Value, string? Unit, DateTimeOffset? Timestamp);
