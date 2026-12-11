using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Volvo.MCP.Configuration;

/// <summary>Warns about settings still set where earlier versions read them, before they moved to a transport's section or were replaced.</summary>
internal static class MovedSettings
{
    private static readonly (string From, string To)[] Moves =
    [
        ("Volvo:AccessToken", "Volvo:Stdio:AccessToken"),
        ("Volvo:RefreshToken", "Volvo:Stdio:RefreshToken"),
        ("Volvo:TokenCachePath", "Volvo:Stdio:TokenCachePath"),
        ("Volvo:Vin", "Volvo:Stdio:Vin"),
        ("Volvo:WallboxId", "Volvo:Stdio:WallboxId"),
        ("Volvo:AuthorizationEndpoint", "Volvo:VolvoIdIssuer"),
        ("Volvo:Http:AuthorizationEndpoint", "Volvo:VolvoIdIssuer"),
        ("Volvo:Http:VolvoIdIssuer", "Volvo:VolvoIdIssuer"),
        ("Volvo:TokenEndpoint", "Volvo:VolvoIdIssuer"),
        ("Volvo:Scopes", "Volvo:Http:Scopes"),
    ];

    /// <summary>The moved settings that are set, with where each one goes now.</summary>
    public static IEnumerable<(string From, string To)> Find(IConfiguration configuration) =>
        Moves.Where(m => configuration[m.From] is not null);

    public static void Report(IConfiguration configuration, ILogger logger)
    {
        foreach (var (from, to) in Find(configuration))
            logger.LogWarning("{From} is no longer read: set {To} instead.", from, to);
    }
}
