using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;
using Volvo.MCP.Hosting;

// The single-user server: started by the MCP client, which talks to it over stdin/stdout, and configured in
// appsettings.json. With "login" it signs in with Volvo ID in the browser, once; the server then refreshes the tokens itself.
var isLogin = args is [StdioLogin.Command, ..];

// appsettings.json sits next to the executable; MCP clients start the server from any folder.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = isLogin ? args[1..] : args,
    ContentRootPath = AppContext.BaseDirectory,
});
var services = builder.Services;

// Configure all logs to go to stderr (stdout is used for the MCP protocol messages).
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

// What the server and the login share: the settings, the token store and Volvo ID.
services.AddVolvo(builder.Configuration);
services
    .AddOptions<VolvoStdioOptions>()
    .Bind(builder.Configuration.GetSection(VolvoStdioOptions.SectionName))
    .PostConfigure(VolvoStdioOptions.ApplyDefaults);
services.AddSingleton<IVolvoUserContext, ConfiguredVolvoUserContext>();
services.AddSingleton<ConfiguredRefreshTokenStore>();
services.AddSingleton<IVolvoTokenStore>(provider => provider.GetRequiredService<ConfiguredRefreshTokenStore>());
// Only refresh tokens pass through OpenIddict's client here: it has no sign-in state to store.
services.AddOpenIddict().AddClient(options => options.DisableTokenStorage());

if (isLogin)
{
    IHost login;
    try
    {
        builder.AddLogin();
        login = builder.Build();
    }
    catch (InvalidOperationException ex)
    {
        await Console.Error.WriteLineAsync(ex.Message);
        return 1;
    }

    using (login)
        return await StdioLogin.RunAsync(login, Console.Out);
}

// The version MCP clients see is the package version; the default leaves out a suffix such as -beta.
var assembly = Assembly.GetExecutingAssembly();
services
    .AddMcpServer(options => options.ServerInfo = new Implementation
    {
        Name = assembly.GetName().Name!,
        Version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion,
    })
    .WithStdioServerTransport()
    .WithVolvoTools();

var host = builder.Build();

// A configured access token is used until the API rejects it.
if (host.Services.GetRequiredService<IOptions<VolvoStdioOptions>>().Value.AccessToken is { } accessToken)
    host.Services.GetRequiredService<VolvoTokenSource>().Remember(ConfiguredVolvoUserContext.Id, new(accessToken, DateTimeOffset.MaxValue));

await host.RunAsync();
return 0;
