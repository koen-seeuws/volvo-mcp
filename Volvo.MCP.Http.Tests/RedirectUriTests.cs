using Volvo.MCP.OAuth;

namespace Volvo.MCP.Http.Tests;

public class RedirectUriTests
{
    [Theory]
    [InlineData("https://client.example/cb", "https://client.example/cb", true)]
    [InlineData("https://client.example/cb", "https://client.example:8443/cb", false)]
    // A loopback client listens on a new port for every sign-in (RFC 8252, section 7.3).
    [InlineData("http://localhost:63113/callback", "http://localhost:50001/callback", true)]
    [InlineData("http://127.0.0.1:1/callback", "http://127.0.0.1:2/callback", true)]
    [InlineData("http://[::1]:1/callback", "http://[::1]:2/callback", true)]
    [InlineData("http://localhost:63113/callback", "http://localhost:50001/other", false)]
    [InlineData("http://localhost:63113/callback", "http://127.0.0.1:63113/callback", false)]
    [InlineData("http://localhost:63113/callback?a=1", "http://localhost:50001/callback?a=2", false)]
    [InlineData("http://localhost:63113/callback", "https://localhost:50001/callback", false)]
    public void Only_the_port_of_a_loopback_uri_may_differ(string registered, string requested, bool same) =>
        Assert.Equal(same, OAuthEndpoints.IsSameRedirectUri(registered, requested));
}
