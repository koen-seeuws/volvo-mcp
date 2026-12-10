using System.ComponentModel;

namespace Volvo.MCP.Models.LocationModels;

/// <summary>The vehicle's last known location, flattened from the API's GeoJSON response.</summary>
public sealed record VehicleLocation(
    [property: Description("Latitude in decimal degrees (WGS 84).")] double Latitude,
    [property: Description("Longitude in decimal degrees (WGS 84).")] double Longitude,
    [property: Description("Altitude in metres, when reported.")] double? Altitude,
    [property: Description("Heading of the vehicle in degrees, when reported.")] string? Heading,
    [property: Description("When the position was recorded, as reported by the vehicle.")] string? Timestamp,
    [property: Description("Link to the position on OpenStreetMap.")] string MapUrl);
