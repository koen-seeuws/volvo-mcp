using ModelContextProtocol;

namespace Volvo.MCP.Authentication;

/// <summary>
/// Thrown when no valid Volvo access token can be obtained.
/// Derives from <see cref="McpException"/> so the message reaches the MCP client.
/// </summary>
public sealed class VolvoAuthenticationException(string message) : McpException(message);
