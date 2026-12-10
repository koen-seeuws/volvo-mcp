namespace Volvo.MCP.Models.ConnectedVehicleModels;

/// <summary>A command the vehicle supports, e.g. LOCK, UNLOCK or CLIMATIZATION_START.</summary>
public sealed record AvailableCommand(string Command, string? Href);

/// <summary>Whether the vehicle can currently receive commands.</summary>
public sealed record CommandAccessibility(AvailabilityStatus? AvailabilityStatus);

/// <param name="Value">UNSPECIFIED, AVAILABLE or UNAVAILABLE.</param>
/// <param name="UnavailableReason">Why the vehicle is unavailable: UNSPECIFIED, NO_INTERNET, POWER_SAVING_MODE or CAR_IN_USE.</param>
public sealed record AvailabilityStatus(string? Value, string? UnavailableReason, DateTimeOffset? Timestamp);

/// <summary>Result of a command sent to the vehicle.</summary>
/// <param name="InvokeStatus">E.g. COMPLETED, DELIVERED, RUNNING, WAITING, REJECTED, TIMEOUT, CONNECTION_FAILURE, VEHICLE_IN_SLEEP, CAR_ERROR, NOT_ALLOWED_PRIVACY_ENABLED or NOT_ALLOWED_WRONG_USAGE_MODE.</param>
/// <param name="Message">Extra information about the result.</param>
/// <param name="ReadyToUnlock">Unlock only: whether the doors are ready to be opened.</param>
/// <param name="ReadyToUnlockUntil">Unlock only: seconds left to open the doors before the vehicle locks again.</param>
public sealed record CommandResult(
    string? Vin,
    string? InvokeStatus,
    string? Message,
    bool? ReadyToUnlock,
    long? ReadyToUnlockUntil);

/// <summary>Request body of the engine start command.</summary>
public sealed record EngineStartRequest(int RuntimeMinutes);
