using System.Net;

namespace Volvo.Api;

/// <summary>
/// Thrown when a Volvo API answers with an error status.
/// </summary>
public sealed class VolvoApiException(HttpStatusCode statusCode, string message) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}
