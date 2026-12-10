using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Http;

namespace Volvo.MCP.OAuth;

/// <summary>The few HTML pages of the sign-in flow.</summary>
internal static class HtmlPages
{
    private const string Style = """
        body{font-family:system-ui,sans-serif;max-width:34rem;margin:3rem auto;padding:0 1rem;line-height:1.5;color:#1b1b1b}
        h1{font-size:1.4rem}code{background:#f2f2f2;padding:.1rem .3rem;border-radius:.2rem;word-break:break-all}
        .actions{display:flex;gap:.75rem;margin-top:1.5rem}
        button{font:inherit;padding:.55rem 1.1rem;border-radius:.4rem;border:1px solid #888;background:#fff;cursor:pointer}
        button.primary{background:#1c3d5a;border-color:#1c3d5a;color:#fff}
        .muted{color:#555;font-size:.9rem}
        """;

    public static IResult Consent(string actionUrl, OAuthClient client, string redirectUri, string protectedRequest,
        string antiforgeryFieldName, string antiforgeryToken)
    {
        var name = string.IsNullOrWhiteSpace(client.ClientName) ? "An MCP client" : client.ClientName.Trim();
        var body = $"""
            <h1>Connect {E(name)} to your Volvo?</h1>
            <p><strong>{E(name)}</strong> wants to use this server to read your car's status and location, and to send it
            commands such as lock, unlock, climatisation and charging.</p>
            <p class="muted">The name is chosen by the client itself and is not verified. After you continue, you will be sent to
            <code>{E(redirectUri)}</code>. Only continue if you started this connection yourself.</p>
            <form method="post" action="{E(actionUrl)}">
              <input type="hidden" name="request" value="{E(protectedRequest)}">
              <input type="hidden" name="{E(antiforgeryFieldName)}" value="{E(antiforgeryToken)}">
              <div class="actions">
                <button class="primary" type="submit" name="decision" value="approve">Continue to Volvo ID</button>
                <button type="submit" name="decision" value="deny">Cancel</button>
              </div>
            </form>
            """;
        return Page("Connect to your Volvo", body, StatusCodes.Status200OK);
    }

    public static IResult NotAllowed(string userId, string? email)
    {
        var body = $"""
            <h1>This server is not open to your Volvo ID</h1>
            <p>You signed in, but the operator of this server has not allowed your account. To get access, send them this user id:</p>
            <p><code>{E(userId)}</code></p>
            {(email is null ? "" : $"<p class=\"muted\">Email on your Volvo ID: <code>{E(email)}</code></p>")}
            <p class="muted">The operator adds it to <code>Volvo:Http:AllowedUsers</code>. You can close this window.</p>
            """;
        return Page("Not allowed", body, StatusCodes.Status403Forbidden);
    }

    public static IResult Error(string title, string message, int statusCode = StatusCodes.Status400BadRequest) =>
        Page(title, $"<h1>{E(title)}</h1><p>{E(message)}</p><p class=\"muted\">You can close this window.</p>", statusCode);

    private static IResult Page(string title, string body, int statusCode) =>
        new HtmlResult($"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>{E(title)}</title><style>{Style}</style></head><body>{body}</body></html>
            """, statusCode);

    private static string E(string value) => HtmlEncoder.Default.Encode(value);

    private sealed class HtmlResult(string html, int statusCode) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            var headers = httpContext.Response.Headers;
            headers.CacheControl = "no-store";
            headers.XFrameOptions = "DENY";
            headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'";
            headers["Referrer-Policy"] = "no-referrer";
            httpContext.Response.StatusCode = statusCode;
            httpContext.Response.ContentType = "text/html; charset=utf-8";
            return httpContext.Response.WriteAsync(html, Encoding.UTF8);
        }
    }
}
