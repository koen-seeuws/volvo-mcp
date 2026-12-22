using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Volvo.MCP.Configuration;

/// <summary>Logs, at startup, what is missing from the configuration and who may sign in.</summary>
internal sealed class ConfigurationReport(
    IOptions<VolvoOptions> volvo, IOptionsMonitor<VolvoHttpOptions> server, IHostEnvironment environment,
    ILogger<ConfigurationReport> logger) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        var settings = server.CurrentValue;
        foreach (var problem in VolvoHttpOptions.Validate(settings, volvo.Value, environment.IsDevelopment()))
            logger.LogCritical("{Problem}", problem);

        if (settings.AllowAllUsers)
            logger.LogWarning("Volvo:AllowAllUsers is set: every Volvo ID user can sign in and use your API key.");
        else if (settings.AllowedUsers.Count == 0)
            logger.LogWarning("No Volvo ID user is allowed to sign in. Sign in once, then add the user id shown to Volvo:AllowedUsers.");

        logger.LogInformation("MCP endpoint: {ResourceUrl}. Register {CallbackUrl} as a redirect URI of your Volvo application.",
            settings.ResourceUrl, settings.VolvoCallbackUrl);
        return next;
    }
}
