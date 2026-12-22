using Microsoft.AspNetCore.Http;
using OpenIddict.Abstractions;
using Volvo.MCP.Authentication;

namespace Volvo.MCP.OAuth;

/// <summary>The user who made the current HTTP request, identified by their Volvo ID user id.</summary>
internal sealed class HttpVolvoUserContext(IHttpContextAccessor httpContextAccessor) : IVolvoUserContext
{
    public string? UserId => httpContextAccessor.HttpContext?.User.FindFirst(OpenIddictConstants.Claims.Subject)?.Value;
}
