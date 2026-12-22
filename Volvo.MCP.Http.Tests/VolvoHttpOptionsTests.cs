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

        Assert.Contains(VolvoHttpOptions.Validate(server, Volvo, isDevelopment: true), p => p.Contains("email"));

        server.Scopes = "openid email location:read";
        Assert.Empty(VolvoHttpOptions.Validate(server, Volvo, isDevelopment: true));
    }

    [Fact]
    public void User_ids_work_without_the_email_scope()
    {
        var server = new VolvoHttpOptions { PublicUrl = "https://volvo.example.com", AllowedUsers = ["user-1"] };

        Assert.Empty(VolvoHttpOptions.Validate(server, Volvo, isDevelopment: true));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("postgres://volvo:secret@db.example.com/volvo", false)]
    [InlineData("Host=db.example.com;Database=volvo;Username=volvo;Password=secret", true)]
    public void Only_Development_runs_without_a_PostgreSQL_database(string? connectionString, bool valid)
    {
        var server = new VolvoHttpOptions { PublicUrl = "https://volvo.example.com", ConnectionString = connectionString };

        Assert.Equal(valid, !VolvoHttpOptions.Validate(server, Volvo, isDevelopment: false).Any(p => p.Contains("Volvo:ConnectionString")));
        Assert.Empty(VolvoHttpOptions.Validate(server, Volvo, isDevelopment: true));
    }
}
