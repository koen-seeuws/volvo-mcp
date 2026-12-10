using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Volvo.MCP.Configuration;
using Volvo.MCP.Models.LocationModels;

namespace Volvo.MCP.Services;

/// <summary>
/// Client for the <a href="https://developer.volvocars.com/apis/location/v1/overview/">Location API v1</a>.
/// </summary>
internal class LocationService(IHttpClientFactory httpClientFactory, IOptions<VolvoOptions> options, DefaultVehicleResolver vehicles)
    : VolvoApiClient(httpClientFactory, VolvoApi.Location, options)
{
    /// <summary>Gets the raw last known location of a vehicle.</summary>
    public async Task<LocationResponse> GetLocationAsync(string? vin, CancellationToken cancellationToken = default) =>
        await GetAsync<LocationResponse>($"vehicles/{Segment(await vehicles.ResolveAsync(vin, cancellationToken).ConfigureAwait(false))}/location", cancellationToken).ConfigureAwait(false);

    /// <summary>Gets the last known location of a vehicle as latitude/longitude.</summary>
    public async Task<VehicleLocation> GetVehicleLocationAsync(string? vin, CancellationToken cancellationToken = default)
    {
        var response = await GetLocationAsync(vin, cancellationToken).ConfigureAwait(false);
        var feature = response.Data;
        var coordinates = feature?.Geometry?.Coordinates;

        if (coordinates is not { Count: >= 2 })
            throw new VolvoApiException(HttpStatusCode.NoContent, "The vehicle did not report a location.");

        double longitude = coordinates[0], latitude = coordinates[1];
        return new VehicleLocation(
            Latitude: latitude,
            Longitude: longitude,
            Altitude: coordinates.Count >= 3 ? coordinates[2] : null,
            Heading: Property(feature!, "heading"),
            Timestamp: Property(feature!, "timestamp"),
            MapUrl: string.Create(CultureInfo.InvariantCulture,
                $"https://www.openstreetmap.org/?mlat={latitude}&mlon={longitude}#map=17/{latitude}/{longitude}"));
    }

    private static string? Property(LocationFeature feature, string name) =>
        feature.Properties?.TryGetValue(name, out var value) == true
            ? value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                _ => value.GetRawText(),
            }
            : null;
}
