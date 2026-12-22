using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Volvo.Api;
using Volvo.MCP.Hosting;

namespace Volvo.MCP.Core.Tests;

/// <summary>What an MCP client is told when a tool fails.</summary>
public sealed class ToolErrorTests
{
    [Fact]
    public async Task The_client_learns_why_a_Volvo_API_call_or_sign_in_failed()
    {
        await AssertPassedOnAsync(new VolvoApiException(HttpStatusCode.NotFound, "404 Not Found"));
        await AssertPassedOnAsync(new VolvoAuthenticationException("Sign in again"));
    }

    [Fact]
    public async Task Other_errors_are_not_passed_on() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => CallToolThatThrowsAsync(new InvalidOperationException("internal detail")));

    private static async Task AssertPassedOnAsync(Exception exception)
    {
        var passedOn = await Assert.ThrowsAsync<McpException>(() => CallToolThatThrowsAsync(exception));
        Assert.Equal(exception.Message, passedOn.Message);
    }

    private static async Task CallToolThatThrowsAsync(Exception exception)
    {
        var services = new ServiceCollection();
        services.AddMcpServer().WithVolvoTools();
        using var provider = services.BuildServiceProvider();
        var filter = Assert.Single(provider.GetRequiredService<IOptions<McpServerOptions>>().Value.Filters.Request.CallToolFilters);

        await filter((_, _) => ValueTask.FromException<CallToolResult>(exception))(null!, CancellationToken.None);
    }
}
