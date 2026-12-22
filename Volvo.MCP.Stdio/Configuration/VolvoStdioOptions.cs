namespace Volvo.MCP.Configuration;

/// <summary>
/// Settings of the stdio server, which acts for one Volvo ID user: you.
/// </summary>
/// <remarks>
/// Bound from the <c>Volvo</c> section of <c>appsettings.json</c>. Environment variables
/// (e.g. <c>Volvo__RefreshToken</c>) and command-line arguments override the file.
/// The http server has none of these: every user signs in with their own Volvo ID.
/// </remarks>
public sealed class VolvoStdioOptions
{
    public const string SectionName = "Volvo";
    public const string DefaultLoginRedirectUri = "http://localhost:5051/callback";

    /// <summary>
    /// A Volvo ID access token. Enough on its own for a short session (e.g. a test access token
    /// from the developer portal); set <see cref="RefreshToken"/> for long-running use.
    /// </summary>
    public string? AccessToken { get; set; }

    /// <summary>
    /// A Volvo ID refresh token, used with <c>Volvo:ClientId</c> and <c>Volvo:ClientSecret</c> to obtain new access tokens.
    /// Not needed after <c>login</c>, which keeps the refresh token in <see cref="TokenCachePath"/>.
    /// </summary>
    public string? RefreshToken { get; set; }

    /// <summary>
    /// File in which rotated refresh tokens are kept, so the server keeps working after a restart.
    /// Defaults to <c>~/.volvo-mcp/tokens.json</c>. Set to an empty string to keep tokens in memory only.
    /// </summary>
    public string? TokenCachePath { get; set; }

    /// <summary>VIN used by tools when no VIN is passed explicitly.</summary>
    public string? Vin { get; set; }

    /// <summary>Wallbox EVSE ID used by tools when no wallbox ID is passed explicitly.</summary>
    public string? WallboxId { get; set; }

    /// <summary>
    /// Where Volvo ID sends the browser back to after <c>login</c>: a <c>http://localhost</c> address, registered as a
    /// redirect URI of your Volvo application. The login listens on its port while you sign in.
    /// </summary>
    public string LoginRedirectUri { get; set; } = DefaultLoginRedirectUri;

    /// <summary>Space-separated scopes <c>login</c> asks for. Must include <c>openid</c>.</summary>
    public string Scopes { get; set; } = VolvoOptions.DefaultScopes;

    /// <summary>Fills in the defaults for settings that are left empty.</summary>
    internal static void ApplyDefaults(VolvoStdioOptions options)
    {
        options.AccessToken = VolvoOptions.NullIfEmpty(options.AccessToken);
        options.RefreshToken = VolvoOptions.NullIfEmpty(options.RefreshToken);
        options.Vin = VolvoOptions.NullIfEmpty(options.Vin);
        options.WallboxId = VolvoOptions.NullIfEmpty(options.WallboxId);
        options.LoginRedirectUri = VolvoOptions.NullIfEmpty(options.LoginRedirectUri) ?? DefaultLoginRedirectUri;
        options.Scopes = VolvoOptions.NullIfEmpty(options.Scopes) ?? VolvoOptions.DefaultScopes;

        // Null (not set) means the default file; an empty string means memory only.
        options.TokenCachePath ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".volvo-mcp", "tokens.json");
    }
}
