using Microsoft.Extensions.Configuration;

namespace Volvo.MCP.Hosting;

/// <summary>How MCP clients reach the server.</summary>
internal enum McpTransport
{
    /// <summary>The client starts the server and talks to it over stdin/stdout. One user, configured in <c>appsettings.json</c>.</summary>
    Stdio,

    /// <summary>The server listens for Streamable HTTP; every user signs in with their own Volvo ID.</summary>
    Http,
}

internal static class McpTransportSelector
{
    /// <summary>
    /// Reads the transport from <c>--transport</c> or <c>Volvo:Transport</c> (in <c>appsettings.json</c>, or overridden
    /// with <c>Volvo__Transport</c>); stdio when none is set.
    /// </summary>
    public static McpTransport Select(string[] args)
    {
        // The same sources, in the same order, as the hosts read their settings from.
        var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
                          ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
                          ?? "Production";
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables()
            .AddCommandLine(args)
            .Build();

        var value = configuration["transport"] ?? configuration["Volvo:Transport"];
        if (string.IsNullOrWhiteSpace(value))
            return McpTransport.Stdio;

        return Enum.TryParse<McpTransport>(value.Trim(), ignoreCase: true, out var transport) && Enum.IsDefined(transport)
            ? transport
            : throw new InvalidOperationException($"Unknown transport '{value}'. Use 'stdio' or 'http'.");
    }
}
