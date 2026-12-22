namespace Volvo.Api.Authentication;

/// <summary>Thrown when no API key is configured or no valid Volvo access token can be obtained.</summary>
public sealed class VolvoAuthenticationException(string message) : Exception(message);
