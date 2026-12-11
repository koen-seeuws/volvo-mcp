namespace Volvo.MCP.Configuration;

/// <summary>
/// Settings both transports use to call the Volvo Cars APIs and Volvo ID.
/// </summary>
/// <remarks>
/// Bound from the <c>Volvo</c> section of <c>appsettings.json</c>. Environment variables (e.g. <c>Volvo__ApiKey</c>)
/// and command-line arguments (e.g. <c>--Volvo:ApiKey</c>) override the file. Settings for one transport only are in
/// <see cref="VolvoStdioOptions"/> (<c>Volvo:Stdio</c>) and <see cref="VolvoHttpOptions"/> (<c>Volvo:Http</c>).
/// </remarks>
public sealed class VolvoOptions
{
    public const string SectionName = "Volvo";

    public const string DefaultBaseUrl = "https://api.volvocars.com/";
    public const string DefaultVolvoIdIssuer = "https://auth.volvocars.com/realms/volvocars";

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
    public string BaseUrl { get; set; } = DefaultBaseUrl;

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
            options.BaseUrl = DefaultBaseUrl;
    }

    internal static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
