using System.Net;
using ModelContextProtocol;

namespace Volvo.MCP.Services;

/// <summary>
/// Thrown when a Volvo API answers with an error status.
/// Derives from <see cref="McpException"/> so the message reaches the MCP client.
/// </summary>
public sealed class VolvoApiException(HttpStatusCode statusCode, string message) : McpException(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}
