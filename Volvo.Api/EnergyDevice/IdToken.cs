namespace Volvo.Api.EnergyDevice;

/// <summary>An RFID tag registered for the wallbox paired with the user.</summary>
/// <param name="Name">Display name of the RFID tag.</param>
/// <param name="Token">RFID tag identifier.</param>
public sealed record IdToken(string Name, string Token);
