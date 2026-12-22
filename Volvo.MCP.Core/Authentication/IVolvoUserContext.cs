namespace Volvo.MCP.Authentication;

/// <summary>Identifies the Volvo ID user the current tool call acts for.</summary>
internal interface IVolvoUserContext
{
    /// <summary>A stable identifier of the current user, or <see langword="null"/> when nobody is signed in.</summary>
    string? UserId { get; }

    /// <summary>The VIN tools use when none is passed; <see langword="null"/> means the user's only vehicle.</summary>
    string? DefaultVin => null;

    /// <summary>The wallbox EVSE ID tools use when none is passed; <see langword="null"/> means none.</summary>
    string? DefaultWallboxId => null;
}
