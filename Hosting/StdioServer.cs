using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Hosting;

/// <summary>The single-user server: started by the MCP client, configured in <c>appsettings.json</c>.</summary>
internal static class StdioServer
{
    /// <summary>Creates the builder with every service registered; tests adjust it before building.</summary>
    public static HostApplicationBuilder CreateBuilder(string[] args)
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
        builder.Services.AddSingleton<IVolvoRefreshTokenStore, ConfiguredRefreshTokenStore>();
        // Only refresh tokens pass through OpenIddict's client here: it has no sign-in state to store.
        builder.Services.AddOpenIddict().AddClient(options => options.DisableTokenStorage());

        // Configure all logs to go to stderr (stdout is used for the MCP protocol messages).
        builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

        builder.Services
            .AddMcpServer()
            .WithStdioServerTransport()
            .WithToolsFromAssembly()
            .WithVolvoErrors();

        return builder;
    }

    public static IHost Build(HostApplicationBuilder builder)
    {
        var host = builder.Build();
        MovedSettings.Report(builder.Configuration, host.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(StdioServer)));
        return host;
    }
}
