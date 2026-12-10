using Microsoft.Extensions.Options;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.OAuth;

/// <summary>Decides which Volvo ID users may use the server: those in <c>Volvo:Http:AllowedUsers</c>, or everyone with <c>Volvo:Http:AllowAllUsers</c>.</summary>
internal sealed class UserAccessPolicy(IOptionsMonitor<VolvoHttpOptions> options)
{
    public bool IsAllowed(string userId, string? email)
    {
        var settings = options.CurrentValue;
        if (settings.AllowAllUsers)
            return true;

        return settings.AllowedUsers.Any(allowed =>
            string.Equals(allowed, userId, StringComparison.Ordinal) ||
            (email is not null && string.Equals(allowed, email, StringComparison.OrdinalIgnoreCase)));
    }
}
