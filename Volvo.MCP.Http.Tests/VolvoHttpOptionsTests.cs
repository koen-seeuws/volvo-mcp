using Volvo.MCP.Configuration;

namespace Volvo.MCP.Http.Tests;

public class VolvoHttpOptionsTests
{
    private static readonly VolvoOptions Volvo = new() { ApiKey = "key", ClientId = "client", ClientSecret = "secret" };

    [Fact]
    public void The_default_scopes_do_not_ask_for_email()
    {
        Assert.DoesNotContain("email", VolvoHttpOptions.DefaultScopes.Split(' '));
        Assert.Contains("openid", VolvoHttpOptions.DefaultScopes.Split(' '));
    }

    [Fact]
    public void Allowing_an_email_address_needs_the_email_scope()
    {
        var server = new VolvoHttpOptions { PublicUrl = "https://volvo.example.com", AllowedUsers = ["you@example.com"] };

        Assert.Contains(VolvoHttpOptions.Validate(server, Volvo), p => p.Contains("email"));

        server.Scopes = "openid email location:read";
        Assert.Empty(VolvoHttpOptions.Validate(server, Volvo));
    }

    [Fact]
    public void User_ids_work_without_the_email_scope()
    {
        var server = new VolvoHttpOptions { PublicUrl = "https://volvo.example.com", AllowedUsers = ["user-1"] };

        Assert.Empty(VolvoHttpOptions.Validate(server, Volvo));
    }
}
