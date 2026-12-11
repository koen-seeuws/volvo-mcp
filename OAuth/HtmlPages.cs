using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Volvo.MCP.OAuth.Pages;

namespace Volvo.MCP.OAuth;

/// <summary>The few HTML pages of the sign-in flow: Razor components in <c>OAuth/Pages</c>, rendered on the server.</summary>
internal static class HtmlPages
{
    public static IResult Consent(string actionUrl, OAuthClient client, string redirectUri, string protectedRequest,
        string antiforgeryFieldName, string antiforgeryToken) =>
        Page<ConsentPage>(StatusCodes.Status200OK, new()
        {
            [nameof(ConsentPage.ClientName)] = client.ClientName,
            [nameof(ConsentPage.RedirectUri)] = redirectUri,
            [nameof(ConsentPage.ActionUrl)] = actionUrl,
            [nameof(ConsentPage.ProtectedRequest)] = protectedRequest,
            [nameof(ConsentPage.AntiforgeryFieldName)] = antiforgeryFieldName,
            [nameof(ConsentPage.AntiforgeryToken)] = antiforgeryToken,
        });

    public static IResult NotAllowed(string userId, string? email) =>
        Page<NotAllowedPage>(StatusCodes.Status403Forbidden, new()
        {
            [nameof(NotAllowedPage.UserId)] = userId,
            [nameof(NotAllowedPage.Email)] = email,
        });

    public static IResult Error(string title, string message, int statusCode = StatusCodes.Status400BadRequest) =>
        Page<ErrorPage>(statusCode, new()
        {
            [nameof(ErrorPage.Title)] = title,
            [nameof(ErrorPage.Message)] = message,
        });

    private static IResult Page<TPage>(int statusCode, Dictionary<string, object?> parameters) where TPage : IComponent =>
        new LockedDownPage(new RazorComponentResult<TPage>(parameters) { StatusCode = statusCode });

    /// <summary>Sends a page that is never cached, framed, or allowed to load anything but its own inline styles.</summary>
    private sealed class LockedDownPage(IResult page) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            var headers = httpContext.Response.Headers;
            headers.CacheControl = "no-store";
            headers.XFrameOptions = "DENY";
            headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'";
            headers["Referrer-Policy"] = "no-referrer";
            return page.ExecuteAsync(httpContext);
        }
    }
}
