using Microsoft.Extensions.Hosting;
using Volvo.MCP.Hosting;

// "login": sign in with Volvo ID in the browser, once; the server then refreshes the tokens itself.
if (args is [StdioLogin.Command, .. var loginArgs])
{
    IHost host;
    try
    {
        host = StdioLogin.CreateBuilder(loginArgs).Build();
    }
    catch (InvalidOperationException ex)
    {
        await Console.Error.WriteLineAsync(ex.Message);
        return 1;
    }

    using (host)
        return await StdioLogin.RunAsync(host, Console.Out);
}

// One user, configured in appsettings.json; the MCP client starts the server and talks to it over stdin/stdout.
await StdioServer.Build(StdioServer.CreateBuilder(args)).RunAsync();
return 0;
