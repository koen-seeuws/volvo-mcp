using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Hosting;

/// <summary>The single-user server: started by the MCP client, configured in <c>appsettings.json</c>.</summary>
internal static class StdioServer
{
    /// <summary>Creates the builder with every service registered; tests adjust it before building.</summary>
    public static HostApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = CreateHostBuilder(args);
        builder.Services
            .AddMcpServer(options => options.ServerInfo = ServerInfo())
            .WithStdioServerTransport()
            .WithVolvoTools();
        return builder;
    }

    /// <summary>The server's name and package version; the default version leaves out a suffix such as <c>-beta</c>.</summary>
    private static Implementation ServerInfo()
    {
        var assembly = typeof(StdioServer).Assembly;
        return new Implementation
        {
            Name = assembly.GetName().Name!,
            Version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion,
        };
    }

    /// <summary>What the server and <see cref="StdioLogin"/> share: the settings, the token store and Volvo ID.</summary>
    internal static HostApplicationBuilder CreateHostBuilder(string[] args)
    {
        // appsettings.json sits next to the executable; MCP clients start the server from any folder.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });

        builder.Services.AddVolvo(builder.Configuration);
        builder.Services
            .AddOptions<VolvoStdioOptions>()
            .Bind(builder.Configuration.GetSection(VolvoStdioOptions.SectionName))
            .PostConfigure(VolvoStdioOptions.ApplyDefaults);
        builder.Services.AddSingleton<IVolvoUserContext, ConfiguredVolvoUserContext>();
        builder.Services.AddSingleton<ConfiguredRefreshTokenStore>();
        builder.Services.AddSingleton<IVolvoRefreshTokenStore>(provider => provider.GetRequiredService<ConfiguredRefreshTokenStore>());
        // Only refresh tokens pass through OpenIddict's client here: it has no sign-in state to store.
        builder.Services.AddOpenIddict().AddClient(options => options.DisableTokenStorage());

        // Configure all logs to go to stderr (stdout is used for the MCP protocol messages).
        builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        return builder;
    }

    public static IHost Build(HostApplicationBuilder builder)
    {
        var host = builder.Build();

        // A configured access token is used until the API rejects it.
        if (host.Services.GetRequiredService<IOptions<VolvoStdioOptions>>().Value.AccessToken is { } accessToken)
            host.Services.GetRequiredService<VolvoTokenSource>().Remember(ConfiguredVolvoUserContext.Id, accessToken, DateTimeOffset.MaxValue);

        return host;
    }
}
