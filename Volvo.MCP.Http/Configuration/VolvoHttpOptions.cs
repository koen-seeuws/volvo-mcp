using Npgsql;

namespace Volvo.MCP.Configuration;

/// <summary>
/// Settings of the http server, where every user signs in with their own Volvo ID.
/// </summary>
/// <remarks>
/// Bound from the <c>Volvo</c> section of <c>appsettings.json</c>. Environment variables
/// (e.g. <c>Volvo__PublicUrl</c>) and command-line arguments override the file.
/// </remarks>
public sealed class VolvoHttpOptions
{
    public const string SectionName = "Volvo";

    /// <summary>
    /// The scopes asked for when a user signs in: <c>openid</c> (to identify the user) and every scope the tools use.
    /// Not <c>email</c>, which Volvo ID only grants to applications that have it enabled: add it to
    /// <see cref="Scopes"/> to list email addresses in <see cref="AllowedUsers"/>.
    /// </summary>
    public const string DefaultScopes = VolvoOptions.DefaultScopes;

    /// <summary>
    /// The URL users and MCP clients reach the server at, such as <c>https://volvo.example.com</c>.
    /// The MCP endpoint is <c>{PublicUrl}/mcp</c>; Volvo ID redirects to <c>{PublicUrl}/oauth/volvo/callback</c>.
    /// </summary>
    public string? PublicUrl { get; set; }

    /// <summary>
    /// The PostgreSQL database, such as <c>Host=db.example.com;Database=volvo_mcp;Username=volvo_mcp;Password=…</c>.
    /// Not used in Development, where the database is a SQLite file in <see cref="DataPath"/>.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>Folder for the SQLite database used in Development. Defaults to <c>~/.volvo-mcp</c>.</summary>
    public string? DataPath { get; set; }

    /// <summary>
    /// Volvo ID users who may sign in, by user id (the <c>sub</c> claim) or email address.
    /// When empty, nobody can sign in unless <see cref="AllowAllUsers"/> is set.
    /// </summary>
    public List<string> AllowedUsers { get; set; } = [];

    /// <summary>Lets every Volvo ID user sign in. Each still only reaches their own cars.</summary>
    public bool AllowAllUsers { get; set; }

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

    /// <summary>The SQLite database file used in Development.</summary>
    public string DatabasePath => Path.Combine(DataPath!, "volvo-mcp.db");

    /// <summary>Fills in the defaults for settings that are left empty.</summary>
    internal static void ApplyDefaults(VolvoHttpOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Scopes))
            options.Scopes = DefaultScopes;
        options.PublicUrl = string.IsNullOrWhiteSpace(options.PublicUrl) ? null : options.PublicUrl.Trim();
        options.AllowedUsers = [.. options.AllowedUsers.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim())];

        if (string.IsNullOrWhiteSpace(options.DataPath))
            options.DataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".volvo-mcp");
    }

    /// <summary>Checks the settings the http server cannot run without.</summary>
    internal static IEnumerable<string> Validate(VolvoHttpOptions server, VolvoOptions volvo, bool isDevelopment)
    {
        if (!isDevelopment && !IsPostgresConnectionString(server.ConnectionString))
            yield return "Set Volvo:ConnectionString to a PostgreSQL database, such as " +
                "Host=db.example.com;Database=volvo_mcp;Username=volvo_mcp;Password=... (not a postgres:// URL). " +
                "Only the Development environment uses SQLite.";
        if (!Uri.TryCreate(server.PublicUrl, UriKind.Absolute, out var url) || url.Scheme is not ("https" or "http") ||
            !string.IsNullOrEmpty(url.Query) || !string.IsNullOrEmpty(url.Fragment))
            yield return "Set Volvo:PublicUrl to the server's public URL, such as https://volvo.example.com.";
        if (!Uri.TryCreate(volvo.VolvoIdIssuer, UriKind.Absolute, out var volvoId) || volvoId.Scheme != "https")
            yield return "Volvo:VolvoIdIssuer must be the https URL of Volvo ID, such as " + VolvoOptions.DefaultVolvoIdIssuer + ".";
        if (string.IsNullOrWhiteSpace(volvo.ApiKey))
            yield return "Set Volvo:ApiKey to your application's VCC API key.";
        if (!volvo.HasClientCredentials)
            yield return "Set Volvo:ClientId and Volvo:ClientSecret to your application's OAuth2 credentials.";
        if (!server.Scopes.Split(' ').Contains("openid"))
            yield return "Volvo:Scopes must include openid, which identifies the user who signs in.";
        if (server.AllowedUsers.Any(u => u.Contains('@')) && !server.Scopes.Split(' ').Contains("email"))
            yield return "Volvo:AllowedUsers lists an email address, but Volvo:Scopes does not ask for email: " +
                "add email to Volvo:Scopes (your Volvo application must have it enabled) or list user ids instead.";
        if (server.RequestsPerMinute <= 0)
            yield return "Volvo:RequestsPerMinute must be a positive number.";
    }

    private static bool IsPostgresConnectionString(string? value)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(new NpgsqlConnectionStringBuilder(value).Host);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
