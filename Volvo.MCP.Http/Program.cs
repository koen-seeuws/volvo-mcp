using Volvo.MCP.Hosting;

// A hosted server where every user signs in with their own Volvo ID.
await HttpServer.Build(HttpServer.CreateBuilder(args)).RunAsync();
