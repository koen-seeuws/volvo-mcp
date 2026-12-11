namespace Volvo.MCP.Configuration;

/// <summary>
/// Settings of the http server, where every user signs in with their own Volvo ID.
/// </summary>
/// <remarks>
/// Bound from the <c>Volvo:Http</c> section of <c>appsettings.json</c>. Environment variables
/// (e.g. <c>Volvo__Http__PublicUrl</c>) and command-line arguments override the file.
/// </remarks>
public sealed class VolvoHttpOptions
{
    public const string SectionName = "Volvo:Http";

    public const string DefaultVolvoIdIssuer = "https://auth.volvocars.com/realms/volvocars";

    /// <summary>
    /// The scopes asked for when a user signs in: <c>openid</c> (to identify the user) and every scope the tools use.
    /// Not <c>email</c>, which Volvo ID only grants to applications that have it enabled: add it to
    /// <see cref="Scopes"/> to list email addresses in <see cref="AllowedUsers"/>.
    /// </summary>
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

    /// <summary>
    /// The URL users and MCP clients reach the server at, such as <c>https://volvo.example.com</c>.
    /// The MCP endpoint is <c>{PublicUrl}/mcp</c>; Volvo ID redirects to <c>{PublicUrl}/oauth/volvo/callback</c>.
    /// </summary>
    public string? PublicUrl { get; set; }

    /// <summary>Folder for the database and the data protection keys. Defaults to <c>~/.volvo-mcp</c>.</summary>
    public string? DataPath { get; set; }

    /// <summary>
    /// Volvo ID users who may sign in, by user id (the <c>sub</c> claim) or email address.
    /// When empty, nobody can sign in unless <see cref="AllowAllUsers"/> is set.
    /// </summary>
    public List<string> AllowedUsers { get; set; } = [];

    /// <summary>Lets every Volvo ID user sign in. Each still only reaches their own cars.</summary>
    public bool AllowAllUsers { get; set; }

    /// <summary>The Volvo ID issuer. Its endpoints and signing keys are read from its OpenID Connect discovery document.</summary>
    public string VolvoIdIssuer { get; set; } = DefaultVolvoIdIssuer;

    /// <summary>Space-separated scopes asked for when a user signs in.</summary>
    public string Scopes { get; set; } = DefaultScopes;

    /// <summary>Most MCP requests one user can make per minute.</summary>
    public int RequestsPerMinute { get; set; } = 60;

    /// <summary>How long an access token issued to an MCP client is valid.</summary>
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How long an unused refresh token issued to an MCP client is valid.</summary>
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(30);

    /// <summary>The OAuth issuer: <see cref="PublicUrl"/> without a trailing slash.</summary>
    public string Issuer => (PublicUrl ?? string.Empty).TrimEnd('/');

    /// <summary>The URL of the MCP endpoint, which is the resource MCP clients ask tokens for.</summary>
    public string ResourceUrl => Issuer + "/mcp";

    /// <summary>Where Volvo ID sends users back to after they sign in.</summary>
    public string VolvoCallbackUrl => Issuer + "/oauth/volvo/callback";

    /// <summary>Whether cookies must be marked secure.</summary>
    public bool UsesHttps => Issuer.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>The database file.</summary>
    public string DatabasePath => Path.Combine(DataPath!, "volvo-mcp.db");

    /// <summary>Fills in the defaults for settings that are left empty.</summary>
    internal static void ApplyDefaults(VolvoHttpOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.VolvoIdIssuer))
            options.VolvoIdIssuer = DefaultVolvoIdIssuer;
        if (string.IsNullOrWhiteSpace(options.Scopes))
            options.Scopes = DefaultScopes;
        options.PublicUrl = string.IsNullOrWhiteSpace(options.PublicUrl) ? null : options.PublicUrl.Trim();
        options.AllowedUsers = [.. options.AllowedUsers.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim())];

        if (string.IsNullOrWhiteSpace(options.DataPath))
            options.DataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".volvo-mcp");
    }

    /// <summary>Checks the settings the http server cannot run without.</summary>
    internal static IEnumerable<string> Validate(VolvoHttpOptions server, VolvoOptions volvo)
    {
        if (!Uri.TryCreate(server.PublicUrl, UriKind.Absolute, out var url) || url.Scheme is not ("https" or "http") ||
            !string.IsNullOrEmpty(url.Query) || !string.IsNullOrEmpty(url.Fragment))
            yield return "Set Volvo:Http:PublicUrl to the server's public URL, such as https://volvo.example.com.";
        if (!Uri.TryCreate(server.VolvoIdIssuer, UriKind.Absolute, out var volvoId) || volvoId.Scheme != "https")
            yield return "Volvo:Http:VolvoIdIssuer must be the https URL of Volvo ID, such as " + DefaultVolvoIdIssuer + ".";
        if (string.IsNullOrWhiteSpace(volvo.ApiKey))
            yield return "Set Volvo:ApiKey to your application's VCC API key.";
        if (!volvo.HasClientCredentials)
            yield return "Set Volvo:ClientId and Volvo:ClientSecret to your application's OAuth2 credentials.";
        if (!server.Scopes.Split(' ').Contains("openid"))
            yield return "Volvo:Http:Scopes must include openid, which identifies the user who signs in.";
        if (server.AllowedUsers.Any(u => u.Contains('@')) && !server.Scopes.Split(' ').Contains("email"))
            yield return "Volvo:Http:AllowedUsers lists an email address, but Volvo:Http:Scopes does not ask for email: " +
                "add email to Volvo:Http:Scopes (your Volvo application must have it enabled) or list user ids instead.";
        if (server.RequestsPerMinute <= 0)
            yield return "Volvo:Http:RequestsPerMinute must be a positive number.";
    }
}
