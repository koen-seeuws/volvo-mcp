using System.Globalization;

namespace Volvo.Api.EnergyDevice;

/// <summary>
/// Client for the <a href="https://developer.volvocars.com/apis/energy-device-api/v1/overview/">Energy Device API v1</a>,
/// which controls Volvo wallboxes. Wallboxes are identified by their EVSE ID.
/// </summary>
public class EnergyDeviceService(HttpClient httpClient) : VolvoApiClient(httpClient)
{
    // User ID tokens (RFID tags)

    /// <summary>Lists the RFID tags registered for the wallbox paired with the user.</summary>
    public async Task<IReadOnlyList<IdToken>> GetIdTokensAsync(CancellationToken cancellationToken = default) =>
        await GetAsync<List<IdToken>?>("user/idTokens", cancellationToken).ConfigureAwait(false) ?? [];

    /// <summary>Registers an RFID tag for the wallbox paired with the user.</summary>
    public Task AddIdTokenAsync(string name, string token, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Post, "user/idTokens", new IdToken(name, token), cancellationToken);

    /// <summary>Changes the display name of a registered RFID tag.</summary>
    public Task RenameIdTokenAsync(string token, string name, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Patch, "user/idTokens", new IdToken(name, token), cancellationToken);

    /// <summary>Removes a registered RFID tag.</summary>
    public Task DeleteIdTokenAsync(string token, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Delete, $"user/idTokens/{Segment(token)}", null, cancellationToken);

    // Wallbox

    /// <summary>Gets information about a wallbox.</summary>
    public Task<WallboxResponse> GetWallboxAsync(string wallboxId, CancellationToken cancellationToken = default) =>
        GetAsync<WallboxResponse>($"wallbox/{Segment(wallboxId)}", cancellationToken);

    /// <summary>Puts the wallbox's RFID reader in read mode, so a tag can be scanned.</summary>
    public async Task<WallboxOperationResult> StartIdTokenReadAsync(string wallboxId, CancellationToken cancellationToken = default)
    {
        await SendAsync(HttpMethod.Post, $"wallbox/{Segment(wallboxId)}/readIdToken", null, cancellationToken).ConfigureAwait(false);
        return new WallboxOperationResult(wallboxId, "ACCEPTED", "The wallbox is waiting for an RFID tag to be held against its reader.");
    }

    /// <summary>Starts charging on a wallbox, optionally on behalf of an RFID tag.</summary>
    public Task<ChargingStateResponse> StartChargingAsync(string wallboxId, string? idToken, CancellationToken cancellationToken = default)
    {
        var path = $"wallbox/{Segment(wallboxId)}/start";
        if (!string.IsNullOrWhiteSpace(idToken))
            path += $"?idToken={Uri.EscapeDataString(idToken.Trim())}";
        return PostAsync<ChargingStateResponse>(path, null, cancellationToken);
    }

    /// <summary>Pauses charging on a wallbox.</summary>
    public Task<ChargingStateResponse> PauseChargingAsync(string wallboxId, CancellationToken cancellationToken = default) =>
        PostAsync<ChargingStateResponse>($"wallbox/{Segment(wallboxId)}/pause", null, cancellationToken);

    /// <summary>Lists the charging sessions of a wallbox between <paramref name="start"/> and <paramref name="end"/>.</summary>
    public async Task<IReadOnlyList<ChargingSession>> GetChargingSessionsAsync(
        string wallboxId, DateTimeOffset start, DateTimeOffset end, string? idToken, CancellationToken cancellationToken = default)
    {
        var path = $"wallbox/{Segment(wallboxId)}/chargingsessions?start={Timestamp(start)}&end={Timestamp(end)}";
        if (!string.IsNullOrWhiteSpace(idToken))
            path += $"&idToken={Uri.EscapeDataString(idToken.Trim())}";

        return await GetAsync<List<ChargingSession>?>(path, cancellationToken).ConfigureAwait(false) ?? [];
    }

    /// <summary>Applies a transactional charging schedule to a wallbox.</summary>
    public async Task<WallboxOperationResult> ApplyChargingScheduleAsync(
        string wallboxId, ApplyChargingScheduleRequest schedule, CancellationToken cancellationToken = default)
    {
        await SendAsync(HttpMethod.Post, $"wallbox/{Segment(wallboxId)}/chargingSchedule", schedule, cancellationToken).ConfigureAwait(false);
        return new WallboxOperationResult(wallboxId, "ACCEPTED", "The charging schedule was accepted by the wallbox.");
    }

    /// <summary>Sets the maximum charging current of a wallbox, in ampere.</summary>
    public Task<WallboxOperationResult> SetChargingCurrentLimitAsync(string wallboxId, float limit, CancellationToken cancellationToken = default) =>
        SetLimitAsync(wallboxId, "setChargingAmpLimit", limit, "charging", cancellationToken);

    /// <summary>Sets the maximum discharging current of a wallbox, in ampere.</summary>
    public Task<WallboxOperationResult> SetDischargingCurrentLimitAsync(string wallboxId, float limit, CancellationToken cancellationToken = default) =>
        SetLimitAsync(wallboxId, "setDischargingAmpLimit", limit, "discharging", cancellationToken);

    private async Task<WallboxOperationResult> SetLimitAsync(
        string wallboxId, string operation, float limit, string kind, CancellationToken cancellationToken)
    {
        var path = $"wallbox/{Segment(wallboxId)}/{operation}?limit={limit.ToString(CultureInfo.InvariantCulture)}";
        await SendAsync(HttpMethod.Post, path, null, cancellationToken).ConfigureAwait(false);
        return new WallboxOperationResult(wallboxId, "ACCEPTED",
            string.Create(CultureInfo.InvariantCulture, $"The {kind} current limit of {limit} A was accepted by the wallbox."));
    }

    private static string Timestamp(DateTimeOffset value) =>
        Uri.EscapeDataString(value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
}
