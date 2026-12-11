using Microsoft.Extensions.Hosting;
using Volvo.MCP.Hosting;

// stdio (default): one user, configured in appsettings.json.
// http: a hosted server where every user signs in with their own Volvo ID.
if (McpTransportSelector.Select(args) == McpTransport.Http)
    await HttpServer.Build(HttpServer.CreateBuilder(args)).RunAsync();
else
    await StdioServer.Build(StdioServer.CreateBuilder(args)).RunAsync();
