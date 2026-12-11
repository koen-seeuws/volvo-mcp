using System.Net;

namespace Volvo.Api.ConnectedVehicle;

/// <summary>
/// Client for the <a href="https://developer.volvocars.com/apis/connected-vehicle/v2/overview/">Connected Vehicle API v2</a>.
/// Responses are wrapped in a <c>data</c> node, which this service unwraps.
/// </summary>
public class ConnectedVehicleService(HttpClient httpClient) : VolvoApiClient(httpClient)
{
    /// <summary>The command endpoints take no input, but expect a JSON request.</summary>
    private static readonly object EmptyBody = new { };

    /// <summary>Most a remote engine start can run, per the API documentation.</summary>
    public const int MaxEngineRuntimeMinutes = 15;

    // Vehicle

    public async Task<IReadOnlyList<VehicleVin>> ListVehiclesAsync(CancellationToken cancellationToken = default) =>
        await GetDataAsync<List<VehicleVin>>("vehicles", cancellationToken).ConfigureAwait(false) ?? [];

    public Task<VehicleDetails> GetVehicleDetailsAsync(string vin, CancellationToken cancellationToken = default) =>
        GetVehicleDataAsync<VehicleDetails>(vin, string.Empty, cancellationToken);

    // Status

    public Task<Doors> GetDoorsAsync(string vin, CancellationToken cancellationToken = default) =>
        GetVehicleDataAsync<Doors>(vin, "doors", cancellationToken);

    public Task<Windows> GetWindowsAsync(string vin, CancellationToken cancellationToken = default) =>
        GetVehicleDataAsync<Windows>(vin, "windows", cancellationToken);

    public Task<Tyres> GetTyresAsync(string vin, CancellationToken cancellationToken = default) =>
        GetVehicleDataAsync<Tyres>(vin, "tyres", cancellationToken);

    public Task<ExteriorWarnings> GetWarningsAsync(string vin, CancellationToken cancellationToken = default) =>
        GetVehicleDataAsync<ExteriorWarnings>(vin, "warnings", cancellationToken);

    public Task<Diagnostics> GetDiagnosticsAsync(string vin, CancellationToken cancellationToken = default) =>
        GetVehicleDataAsync<Diagnostics>(vin, "diagnostics", cancellationToken);

    public Task<EngineDiagnostics> GetEngineDiagnosticsAsync(string vin, CancellationToken cancellationToken = default) =>
        GetVehicleDataAsync<EngineDiagnostics>(vin, "engine", cancellationToken);

    public Task<EngineStatusResponse> GetEngineStatusAsync(string vin, CancellationToken cancellationToken = default) =>
        GetVehicleDataAsync<EngineStatusResponse>(vin, "engine-status", cancellationToken);

    public Task<BrakeStatus> GetBrakeStatusAsync(string vin, CancellationToken cancellationToken = default) =>
        GetVehicleDataAsync<BrakeStatus>(vin, "brakes", cancellationToken);

    public Task<FuelAndBattery> GetFuelAmountAsync(string vin, CancellationToken cancellationToken = default) =>
        GetVehicleDataAsync<FuelAndBattery>(vin, "fuel", cancellationToken);

    public Task<OdometerReading> GetOdometerAsync(string vin, CancellationToken cancellationToken = default) =>
        GetVehicleDataAsync<OdometerReading>(vin, "odometer", cancellationToken);

    public Task<Statistics> GetStatisticsAsync(string vin, CancellationToken cancellationToken = default) =>
        GetVehicleDataAsync<Statistics>(vin, "statistics", cancellationToken);

    // Commands

    public async Task<IReadOnlyList<AvailableCommand>> ListCommandsAsync(string vin, CancellationToken cancellationToken = default) =>
        await GetDataAsync<List<AvailableCommand>>(VehiclePath(vin, "commands"), cancellationToken).ConfigureAwait(false) ?? [];

    public Task<CommandAccessibility> GetCommandAccessibilityAsync(string vin, CancellationToken cancellationToken = default) =>
        GetVehicleDataAsync<CommandAccessibility>(vin, "command-accessibility", cancellationToken);

    public Task<CommandResult> LockAsync(string vin, bool reducedGuard, CancellationToken cancellationToken = default) =>
        InvokeAsync(vin, reducedGuard ? "lock-reduced-guard" : "lock", EmptyBody, cancellationToken);

    public Task<CommandResult> UnlockAsync(string vin, CancellationToken cancellationToken = default) =>
        InvokeAsync(vin, "unlock", EmptyBody, cancellationToken);

    public Task<CommandResult> HonkAsync(string vin, CancellationToken cancellationToken = default) =>
        InvokeAsync(vin, "honk", EmptyBody, cancellationToken);

    public Task<CommandResult> FlashAsync(string vin, CancellationToken cancellationToken = default) =>
        InvokeAsync(vin, "flash", EmptyBody, cancellationToken);

    public Task<CommandResult> HonkAndFlashAsync(string vin, CancellationToken cancellationToken = default) =>
        InvokeAsync(vin, "honk-flash", EmptyBody, cancellationToken);

    public Task<CommandResult> StartClimatisationAsync(string vin, CancellationToken cancellationToken = default) =>
        InvokeAsync(vin, "climatization-start", EmptyBody, cancellationToken);

    public Task<CommandResult> StopClimatisationAsync(string vin, CancellationToken cancellationToken = default) =>
        InvokeAsync(vin, "climatization-stop", EmptyBody, cancellationToken);

    public Task<CommandResult> StartEngineAsync(string vin, int runtimeMinutes, CancellationToken cancellationToken = default) =>
        InvokeAsync(vin, "engine-start", new EngineStartRequest(runtimeMinutes), cancellationToken);

    public Task<CommandResult> StopEngineAsync(string vin, CancellationToken cancellationToken = default) =>
        InvokeAsync(vin, "engine-stop", EmptyBody, cancellationToken);

    // Helpers

    private static string VehiclePath(string vin, string resource) =>
        resource.Length == 0 ? $"vehicles/{Segment(vin)}" : $"vehicles/{Segment(vin)}/{resource}";

    private async Task<T> GetVehicleDataAsync<T>(string vin, string resource, CancellationToken cancellationToken) =>
        await GetDataAsync<T>(VehiclePath(vin, resource), cancellationToken).ConfigureAwait(false)
        ?? throw new VolvoApiException(HttpStatusCode.NoContent, $"The vehicle did not return any {(resource.Length == 0 ? "details" : resource)} data.");

    private async Task<T?> GetDataAsync<T>(string path, CancellationToken cancellationToken)
    {
        var response = await GetAsync<DataResponse<T>?>(path, cancellationToken).ConfigureAwait(false);
        return response is null ? default : response.Data;
    }

    private async Task<CommandResult> InvokeAsync(string vin, string command, object body, CancellationToken cancellationToken)
    {
        var response = await PostAsync<DataResponse<CommandResult>?>(VehiclePath(vin, $"commands/{command}"), body, cancellationToken)
            .ConfigureAwait(false);
        return response?.Data ?? throw new VolvoApiException(HttpStatusCode.NoContent, $"The {command} command returned no result.");
    }
}
