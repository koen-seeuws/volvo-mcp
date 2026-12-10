using System.Globalization;
using System.Net;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using Volvo.MCP.Configuration;
using Volvo.MCP.Models.EnergyDeviceModels;

namespace Volvo.MCP.Services;

/// <summary>
/// Client for the <a href="https://developer.volvocars.com/apis/energy-device-api/v1/overview/">Energy Device API v1</a>,
/// which controls Volvo wallboxes. Wallboxes are identified by their EVSE ID.
/// </summary>
internal class EnergyDeviceService(IHttpClientFactory httpClientFactory, IOptions<VolvoOptions> options, IOptions<VolvoStdioOptions> stdio)
    : VolvoApiClient(httpClientFactory, VolvoApi.EnergyDevice, options)
{
    private readonly string? _defaultWallboxId = stdio.Value.WallboxId;

    // User ID tokens (RFID tags)

    /// <summary>Lists the RFID tags registered for the wallbox paired with the user.</summary>
    public async Task<IReadOnlyList<IdToken>> GetIdTokensAsync(CancellationToken cancellationToken = default) =>
        await GetAsync<List<IdToken>?>("user/idTokens", cancellationToken).ConfigureAwait(false) ?? [];

    /// <summary>Registers an RFID tag for the wallbox paired with the user.</summary>
    public Task AddIdTokenAsync(string name, string token, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Post, "user/idTokens", new IdToken(Required(name, nameof(name)), Required(token, nameof(token))), cancellationToken);

    /// <summary>Changes the display name of a registered RFID tag.</summary>
    public Task RenameIdTokenAsync(string token, string name, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Patch, "user/idTokens", new IdToken(Required(name, nameof(name)), Required(token, nameof(token))), cancellationToken);

    /// <summary>Removes a registered RFID tag.</summary>
    public Task DeleteIdTokenAsync(string token, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Delete, $"user/idTokens/{Segment(Required(token, nameof(token)))}", null, cancellationToken);

    // Wallbox

    /// <summary>Gets information about a wallbox.</summary>
    public Task<WallboxResponse> GetWallboxAsync(string? wallboxId, CancellationToken cancellationToken = default) =>
        GetAsync<WallboxResponse>($"wallbox/{Segment(ResolveWallboxId(wallboxId))}", cancellationToken);

    /// <summary>Puts the wallbox's RFID reader in read mode, so a tag can be scanned.</summary>
    public async Task<WallboxOperationResult> StartIdTokenReadAsync(string? wallboxId, CancellationToken cancellationToken = default)
    {
        var id = ResolveWallboxId(wallboxId);
        await SendAsync(HttpMethod.Post, $"wallbox/{Segment(id)}/readIdToken", null, cancellationToken).ConfigureAwait(false);
        return new WallboxOperationResult(id, "ACCEPTED", "The wallbox is waiting for an RFID tag to be held against its reader.");
    }

    /// <summary>Starts charging on a wallbox, optionally on behalf of an RFID tag.</summary>
    public Task<ChargingStateResponse> StartChargingAsync(string? wallboxId, string? idToken, CancellationToken cancellationToken = default)
    {
        var path = $"wallbox/{Segment(ResolveWallboxId(wallboxId))}/start";
        if (!string.IsNullOrWhiteSpace(idToken))
            path += $"?idToken={Uri.EscapeDataString(idToken.Trim())}";
        return PostAsync<ChargingStateResponse>(path, null, cancellationToken);
    }

    /// <summary>Pauses charging on a wallbox.</summary>
    public Task<ChargingStateResponse> PauseChargingAsync(string? wallboxId, CancellationToken cancellationToken = default) =>
        PostAsync<ChargingStateResponse>($"wallbox/{Segment(ResolveWallboxId(wallboxId))}/pause", null, cancellationToken);

    /// <summary>Lists the charging sessions of a wallbox between <paramref name="start"/> and <paramref name="end"/>.</summary>
    public async Task<IReadOnlyList<ChargingSession>> GetChargingSessionsAsync(
        string? wallboxId, DateTimeOffset start, DateTimeOffset end, string? idToken, CancellationToken cancellationToken = default)
    {
        if (end < start)
            throw new McpException("The end of the period must not be before its start.");

        var path = $"wallbox/{Segment(ResolveWallboxId(wallboxId))}/chargingsessions?start={Timestamp(start)}&end={Timestamp(end)}";
        if (!string.IsNullOrWhiteSpace(idToken))
            path += $"&idToken={Uri.EscapeDataString(idToken.Trim())}";

        return await GetAsync<List<ChargingSession>?>(path, cancellationToken).ConfigureAwait(false) ?? [];
    }

    /// <summary>Applies a transactional charging schedule to a wallbox.</summary>
    public async Task<WallboxOperationResult> ApplyChargingScheduleAsync(
        string? wallboxId, ApplyChargingScheduleRequest schedule, CancellationToken cancellationToken = default)
    {
        if (schedule.Periods.Count == 0)
            throw new McpException("A charging schedule needs at least one period.");
        if (schedule.Periods.Select(p => p.GetType()).Distinct().Count() > 1)
            throw new McpException("All periods of a charging schedule must use the same unit (ampere or watt).");
        if (schedule.Periods.Any(p => p.Duration <= TimeSpan.Zero))
            throw new McpException("Every period of a charging schedule needs a positive duration.");

        var id = ResolveWallboxId(wallboxId);
        await SendAsync(HttpMethod.Post, $"wallbox/{Segment(id)}/chargingSchedule", schedule, cancellationToken).ConfigureAwait(false);
        return new WallboxOperationResult(id, "ACCEPTED", "The charging schedule was accepted by the wallbox.");
    }

    /// <summary>Sets the maximum charging current of a wallbox, in ampere.</summary>
    public Task<WallboxOperationResult> SetChargingCurrentLimitAsync(string? wallboxId, float limit, CancellationToken cancellationToken = default) =>
        SetLimitAsync(wallboxId, "setChargingAmpLimit", limit, "charging", cancellationToken);

    /// <summary>Sets the maximum discharging current of a wallbox, in ampere.</summary>
    public Task<WallboxOperationResult> SetDischargingCurrentLimitAsync(string? wallboxId, float limit, CancellationToken cancellationToken = default) =>
        SetLimitAsync(wallboxId, "setDischargingAmpLimit", limit, "discharging", cancellationToken);

    private async Task<WallboxOperationResult> SetLimitAsync(
        string? wallboxId, string operation, float limit, string kind, CancellationToken cancellationToken)
    {
        if (limit < 0 || float.IsNaN(limit) || float.IsInfinity(limit))
            throw new McpException($"The {kind} current limit must be a positive number of ampere.");

        var id = ResolveWallboxId(wallboxId);
        var path = $"wallbox/{Segment(id)}/{operation}?limit={limit.ToString(CultureInfo.InvariantCulture)}";
        await SendAsync(HttpMethod.Post, path, null, cancellationToken).ConfigureAwait(false);
        return new WallboxOperationResult(id, "ACCEPTED",
            string.Create(CultureInfo.InvariantCulture, $"The {kind} current limit of {limit} A was accepted by the wallbox."));
    }

    private string ResolveWallboxId(string? wallboxId)
    {
        var resolved = string.IsNullOrWhiteSpace(wallboxId) ? _defaultWallboxId : wallboxId.Trim();
        if (string.IsNullOrWhiteSpace(resolved))
            throw new McpException("No wallbox ID was given. Pass the wallbox's EVSE ID, which is on the documents that came with the wallbox " +
                                    "(when you run the server for yourself, you can also set Volvo:Stdio:WallboxId).");
        return resolved;
    }

    private static string Required(string value, string name) =>
        string.IsNullOrWhiteSpace(value) ? throw new McpException($"The {name} must not be empty.") : value.Trim();

    private static string Timestamp(DateTimeOffset value) =>
        Uri.EscapeDataString(value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
}
