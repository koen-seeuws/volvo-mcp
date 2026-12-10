namespace Volvo.MCP;

/// <summary>
/// Names and relative base paths of the Volvo Cars APIs used by this server.
/// </summary>
/// <remarks>
/// The names are used as named <see cref="System.Net.Http.HttpClient"/> registrations.
/// The paths are relative to <see cref="Configuration.VolvoOptions.BaseUrl"/> and end with a slash,
/// so that endpoint paths can be combined with them without a leading slash.
/// </remarks>
internal static class VolvoApi
{
    public const string ConnectedVehicle = nameof(ConnectedVehicle);
    public const string EnergyDevice = nameof(EnergyDevice);
    public const string Energy = nameof(Energy);
    public const string Location = nameof(Location);

    /// <summary>Named client used to call the Volvo ID token endpoint.</summary>
    public const string Authentication = nameof(Authentication);

    public const string ConnectedVehiclePath = "connected-vehicle/v2/";
    public const string EnergyDevicePath = "energy-device/v1/";
    public const string EnergyPath = "energy/v2/";
    public const string LocationPath = "location/v1/";
}
