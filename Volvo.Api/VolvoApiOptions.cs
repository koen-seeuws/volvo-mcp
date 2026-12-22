namespace Volvo.Api;

/// <summary>What every Volvo API request needs besides the user's access token.</summary>
public sealed class VolvoApiOptions
{
    public const string DefaultBaseUrl = "https://api.volvocars.com/";

    /// <summary>Your application's VCC API key, sent as the <c>vcc-api-key</c> header.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Base URL of the Volvo Cars APIs.</summary>
    public string BaseUrl { get; set; } = DefaultBaseUrl;
}
