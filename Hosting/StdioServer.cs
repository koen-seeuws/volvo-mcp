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
    public static IHost Build(string[] args)
    {
        // appsettings.json sits next to the executable; MCP clients start the server from any folder.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });

        builder.Services.AddVolvoApis(builder.Configuration);
        builder.Services
            .AddOptions<VolvoStdioOptions>()
            .Bind(builder.Configuration.GetSection(VolvoStdioOptions.SectionName))
            .PostConfigure(VolvoStdioOptions.ApplyDefaults);
        builder.Services.AddSingleton<IVolvoTokenSource, ConfiguredVolvoTokenSource>();
        builder.Services.AddSingleton<IVolvoUserContext, ConfiguredVolvoUserContext>();

        // Configure all logs to go to stderr (stdout is used for the MCP protocol messages).
        builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

        builder.Services
            .AddMcpServer()
            .WithStdioServerTransport()
            .WithToolsFromAssembly();

        var host = builder.Build();
        MovedSettings.Report(builder.Configuration, host.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(StdioServer)));
        return host;
    }
}
