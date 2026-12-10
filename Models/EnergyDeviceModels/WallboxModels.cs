namespace Volvo.MCP.Models.EnergyDeviceModels;

/// <summary>Response of <c>GET /energy-device/v1/wallbox/{id}</c>.</summary>
public sealed record WallboxResponse(string? Value, string? State);

/// <summary>Response of the start and pause charging endpoints: the wallbox's charging state.</summary>
public sealed record ChargingStateResponse(string? Value);

/// <summary>A charging session recorded by a wallbox.</summary>
/// <param name="ChargedEnergy">Energy charged during the session.</param>
/// <param name="End">When the session ended; empty while it is still running.</param>
public sealed record ChargingSession(
    string WallboxId,
    string TransactionId,
    string? IdToken,
    DateTimeOffset Start,
    DateTimeOffset? End,
    double ChargedEnergy,
    int? ConnectorId);

/// <summary>Result of a wallbox operation the API accepts without returning a body.</summary>
public sealed record WallboxOperationResult(string WallboxId, string Status, string Message);
