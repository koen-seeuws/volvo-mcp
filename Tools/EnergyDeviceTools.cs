using System.ComponentModel;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Volvo.Api.EnergyDevice;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Tools;

/// <summary>Tools for the Volvo Energy Device API: Volvo wallboxes and their RFID tags.</summary>
[McpServerToolType]
internal class EnergyDeviceTools(EnergyDeviceService service, IOptions<VolvoStdioOptions> stdio)
{
    private const string WallboxIdDescription =
        "EVSE ID of the wallbox, as shown on the document Volvo provides to the wallbox owner. " +
        "Leave empty to use the configured default wallbox, if the server has one.";

    // RFID tags

    [McpServerTool(Name = "list_wallbox_rfid_tags", Title = "List wallbox RFID tags", ReadOnly = true, OpenWorld = true)]
    [Description("Lists the RFID tags (ID tokens) registered for the wallbox paired with the user, with their display names. " +
                 "Requires the energy_device:user_id_token:readwrite scope.")]
    public Task<IReadOnlyList<IdToken>> ListRfidTags(CancellationToken cancellationToken = default) =>
        service.GetIdTokensAsync(cancellationToken);

    [McpServerTool(Name = "add_wallbox_rfid_tag", Title = "Add wallbox RFID tag", OpenWorld = true)]
    [Description("Registers an RFID tag (ID token) for the wallbox paired with the user. " +
                 "Requires the energy_device:user_id_token:readwrite scope.")]
    public async Task<string> AddRfidTag(
        [Description("Display name for the RFID tag.")] string name,
        [Description("RFID tag identifier.")] string token,
        CancellationToken cancellationToken = default)
    {
        await service.AddIdTokenAsync(Required(name, nameof(name)), Required(token, nameof(token)), cancellationToken);
        return $"RFID tag '{token}' was registered as '{name}'.";
    }

    [McpServerTool(Name = "rename_wallbox_rfid_tag", Title = "Rename wallbox RFID tag", Idempotent = true, OpenWorld = true)]
    [Description("Changes the display name of an RFID tag registered for the wallbox paired with the user. " +
                 "Requires the energy_device:user_id_token:readwrite scope.")]
    public async Task<string> RenameRfidTag(
        [Description("RFID tag identifier of the registered tag.")] string token,
        [Description("New display name for the RFID tag.")] string name,
        CancellationToken cancellationToken = default)
    {
        await service.RenameIdTokenAsync(Required(token, nameof(token)), Required(name, nameof(name)), cancellationToken);
        return $"RFID tag '{token}' was renamed to '{name}'.";
    }

    [McpServerTool(Name = "delete_wallbox_rfid_tag", Title = "Delete wallbox RFID tag", Destructive = true, Idempotent = true, OpenWorld = true)]
    [Description("Removes an RFID tag from the wallbox paired with the user; the tag can no longer be used to start charging. " +
                 "Requires the energy_device:user_id_token:readwrite scope.")]
    public async Task<string> DeleteRfidTag(
        [Description("RFID tag identifier of the tag to remove.")] string token,
        CancellationToken cancellationToken = default)
    {
        await service.DeleteIdTokenAsync(Required(token, nameof(token)), cancellationToken);
        return $"RFID tag '{token}' was removed.";
    }

    [McpServerTool(Name = "start_wallbox_rfid_read", Title = "Read RFID tag on wallbox", OpenWorld = true)]
    [Description("Puts the wallbox's RFID reader in read mode, so a new tag can be scanned by holding it against the wallbox. " +
                 "Requires the energy_device:wallbox:control scope.")]
    public Task<WallboxOperationResult> StartRfidRead(
        [Description(WallboxIdDescription)] string? wallboxId = null,
        CancellationToken cancellationToken = default) =>
        service.StartIdTokenReadAsync(ResolveWallboxId(wallboxId), cancellationToken);

    // Wallbox

    [McpServerTool(Name = "get_wallbox", Title = "Get wallbox information", ReadOnly = true, OpenWorld = true)]
    [Description("Gets information about a Volvo wallbox, including its state. Requires the energy_device:wallbox:read scope.")]
    public Task<WallboxResponse> GetWallbox(
        [Description(WallboxIdDescription)] string? wallboxId = null,
        CancellationToken cancellationToken = default) =>
        service.GetWallboxAsync(ResolveWallboxId(wallboxId), cancellationToken);

    [McpServerTool(Name = "start_wallbox_charging", Title = "Start wallbox charging", OpenWorld = true)]
    [Description("Starts charging on a Volvo wallbox and returns its charging state. " +
                 "Requires the energy_device:wallbox:control scope.")]
    public Task<ChargingStateResponse> StartCharging(
        [Description(WallboxIdDescription)] string? wallboxId = null,
        [Description("RFID tag identifier to associate with this charging session (optional).")] string? idToken = null,
        CancellationToken cancellationToken = default) =>
        service.StartChargingAsync(ResolveWallboxId(wallboxId), Optional(idToken), cancellationToken);

    [McpServerTool(Name = "pause_wallbox_charging", Title = "Pause wallbox charging", OpenWorld = true)]
    [Description("Pauses charging on a Volvo wallbox and returns its charging state. " +
                 "Requires the energy_device:wallbox:control scope.")]
    public Task<ChargingStateResponse> PauseCharging(
        [Description(WallboxIdDescription)] string? wallboxId = null,
        CancellationToken cancellationToken = default) =>
        service.PauseChargingAsync(ResolveWallboxId(wallboxId), cancellationToken);

    [McpServerTool(Name = "get_wallbox_charging_sessions", Title = "Get wallbox charging sessions", ReadOnly = true, OpenWorld = true)]
    [Description("Lists the charging sessions of a Volvo wallbox in a period, with the energy charged per session. " +
                 "Defaults to the last 30 days. Requires the energy_device:wallbox:read scope.")]
    public Task<IReadOnlyList<ChargingSession>> GetChargingSessions(
        [Description("Start of the period (ISO-8601). Defaults to 30 days before the end.")] DateTimeOffset? start = null,
        [Description("End of the period (ISO-8601). Defaults to now.")] DateTimeOffset? end = null,
        [Description(WallboxIdDescription)] string? wallboxId = null,
        [Description("Only return sessions started with this RFID tag identifier (optional).")] string? idToken = null,
        CancellationToken cancellationToken = default)
    {
        var to = end ?? DateTimeOffset.UtcNow;
        var from = start ?? to.AddDays(-30);
        if (to < from)
            throw new McpException("The end of the period must not be before its start.");

        return service.GetChargingSessionsAsync(ResolveWallboxId(wallboxId), from, to, Optional(idToken), cancellationToken);
    }

    [McpServerTool(Name = "apply_wallbox_charging_schedule", Title = "Apply wallbox charging schedule", OpenWorld = true)]
    [Description("Applies a charging schedule to a Volvo wallbox: a sequence of periods, each with a charging limit " +
                 "(all in ampere or all in watt) and a duration, starting at the given time. " +
                 "Requires the energy_device:wallbox:write scope.")]
    public Task<WallboxOperationResult> ApplyChargingSchedule(
        [Description("Unit of the period limits: Ampere or Watt.")] ChargingLimitUnit unit,
        [Description("Ordered periods; they apply one after the other from the start time.")] IReadOnlyList<ChargingSchedulePeriodInput> periods,
        [Description("When the schedule starts (ISO-8601). Defaults to now.")] DateTimeOffset? start = null,
        [Description(WallboxIdDescription)] string? wallboxId = null,
        [Description("Identifier for the schedule (optional); the API generates one when empty.")] string? scheduleId = null,
        CancellationToken cancellationToken = default)
    {
        if (periods.Count == 0)
            throw new McpException("A charging schedule needs at least one period.");
        if (periods.Any(p => p.DurationMinutes <= 0))
            throw new McpException("Every period of a charging schedule needs a positive duration.");

        var chargingPeriods = periods
            .Select(p => (ChargingPeriod)(unit == ChargingLimitUnit.Ampere
                ? new AmperePeriod(p.Limit, TimeSpan.FromMinutes(p.DurationMinutes))
                : new WattPeriod(p.Limit, TimeSpan.FromMinutes(p.DurationMinutes))))
            .ToList();

        var request = new ApplyChargingScheduleRequest(
            start ?? DateTimeOffset.UtcNow,
            chargingPeriods,
            string.IsNullOrWhiteSpace(scheduleId) ? null : new ChargingScheduleId(scheduleId.Trim()));

        return service.ApplyChargingScheduleAsync(ResolveWallboxId(wallboxId), request, cancellationToken);
    }

    [McpServerTool(Name = "set_wallbox_charging_current_limit", Title = "Set wallbox charging current limit", Idempotent = true, OpenWorld = true)]
    [Description("Sets the maximum charging current of a Volvo wallbox, in ampere. Requires the energy_device:wallbox:write scope.")]
    public Task<WallboxOperationResult> SetChargingCurrentLimit(
        [Description("Maximum charging current, in ampere.")] float limit,
        [Description(WallboxIdDescription)] string? wallboxId = null,
        CancellationToken cancellationToken = default) =>
        service.SetChargingCurrentLimitAsync(ResolveWallboxId(wallboxId), Limit(limit, "charging"), cancellationToken);

    [McpServerTool(Name = "set_wallbox_discharging_current_limit", Title = "Set wallbox discharging current limit", Idempotent = true, OpenWorld = true)]
    [Description("Sets the maximum discharging current of a Volvo wallbox (bidirectional charging), in ampere. " +
                 "Requires the energy_device:wallbox:write scope.")]
    public Task<WallboxOperationResult> SetDischargingCurrentLimit(
        [Description("Maximum discharging current, in ampere.")] float limit,
        [Description(WallboxIdDescription)] string? wallboxId = null,
        CancellationToken cancellationToken = default) =>
        service.SetDischargingCurrentLimitAsync(ResolveWallboxId(wallboxId), Limit(limit, "discharging"), cancellationToken);

    // Validation of the tool input

    private string ResolveWallboxId(string? wallboxId) =>
        Optional(wallboxId) ?? Optional(stdio.Value.WallboxId)
        ?? throw new McpException("No wallbox ID was given. Pass the wallbox's EVSE ID, which is on the documents that came with the wallbox " +
                                  "(when you run the server for yourself, you can also set Volvo:Stdio:WallboxId).");

    private static float Limit(float limit, string kind) =>
        limit >= 0 && float.IsFinite(limit) ? limit : throw new McpException($"The {kind} current limit must be a positive number of ampere.");

    private static string Required(string value, string name) =>
        Optional(value) ?? throw new McpException($"The {name} must not be empty.");

    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
