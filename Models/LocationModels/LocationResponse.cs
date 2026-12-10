using System.Text.Json;

namespace Volvo.MCP.Models.LocationModels;

/// <summary>Response of <c>GET /v1/vehicles/{vin}/location</c>.</summary>
public sealed record LocationResponse(int? Status, string? OperationId, LocationFeature? Data);

/// <summary>A GeoJSON feature with the vehicle's last known position.</summary>
/// <param name="Properties">Extra information about the position, such as <c>timestamp</c> and <c>heading</c>.</param>
public sealed record LocationFeature(string? Type, Dictionary<string, JsonElement>? Properties, LocationPoint? Geometry);

/// <summary>A GeoJSON point. Coordinates are <c>[longitude, latitude]</c>, optionally followed by altitude.</summary>
public sealed record LocationPoint(string? Type, IReadOnlyList<double> Coordinates);
