using Volvo.Api;

namespace Volvo.MCP.Configuration;

/// <summary>
/// Settings both transports use to call the Volvo Cars APIs and Volvo ID.
/// </summary>
/// <remarks>
/// Bound from the <c>Volvo</c> section of <c>appsettings.json</c>. Environment variables (e.g. <c>Volvo__ApiKey</c>)
/// and command-line arguments (e.g. <c>--Volvo:ApiKey</c>) override the file. Each server binds its own settings from the same section.
/// </remarks>
public sealed class VolvoOptions
{
    public const string SectionName = "Volvo";

    public const string DefaultVolvoIdIssuer = "https://auth.volvocars.com/realms/volvocars";

    /// <summary>The scopes asked for at sign-in: <c>openid</c> (to identify the user) and every scope the tools use.</summary>
    public const string DefaultScopes =
        "openid " +
        "conve:brake_status conve:climatization_start_stop conve:command_accessibility conve:commands " +
        "conve:diagnostics_engine_status conve:diagnostics_workshop conve:doors_status conve:engine_start_stop " +
        "conve:engine_status conve:fuel_status conve:battery_charge_level conve:honk_flash conve:lock " +
        "conve:lock_status conve:odometer_status conve:trip_statistics conve:tyre_status conve:unlock " +
        "conve:vehicle_relation conve:warnings conve:windows_status " +
        "energy:state:read " +
        "energy_device:user_id_token:readwrite energy_device:wallbox:control energy_device:wallbox:read energy_device:wallbox:write " +
        "location:read";

    /// <summary>Your application's VCC API key (<c>vcc-api-key</c> header).</summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// OAuth2 client id of your application: used to refresh access tokens (stdio) and to sign users in (http).
    /// </summary>
    public string? ClientId { get; set; }

    /// <summary>OAuth2 client secret of your application.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>The Volvo ID issuer. Its endpoints and signing keys are read from its OpenID Connect discovery document.</summary>
    public string VolvoIdIssuer { get; set; } = DefaultVolvoIdIssuer;

    /// <summary>Base URL of the Volvo Cars APIs.</summary>
    public string BaseUrl { get; set; } = VolvoApiOptions.DefaultBaseUrl;

    /// <summary>Whether both client credentials are set.</summary>
    public bool HasClientCredentials => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    /// <summary>Fills in the defaults for settings that are left empty.</summary>
    internal static void ApplyDefaults(VolvoOptions options)
    {
        options.ApiKey = NullIfEmpty(options.ApiKey);
        options.ClientId = NullIfEmpty(options.ClientId);
        options.ClientSecret = NullIfEmpty(options.ClientSecret);

        if (string.IsNullOrWhiteSpace(options.VolvoIdIssuer))
            options.VolvoIdIssuer = DefaultVolvoIdIssuer;
        if (string.IsNullOrWhiteSpace(options.BaseUrl))
            options.BaseUrl = VolvoApiOptions.DefaultBaseUrl;
    }

    internal static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
