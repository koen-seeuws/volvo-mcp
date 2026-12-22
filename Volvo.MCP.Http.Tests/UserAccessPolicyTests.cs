using Volvo.MCP.OAuth;

namespace Volvo.MCP.Http.Tests;

public class UserAccessPolicyTests
{
    [Theory]
    [InlineData("user-1", null, true)]
    [InlineData("USER-1", null, false)]
    [InlineData("user-2", null, false)]
    [InlineData("user-2", "you@example.test", true)]
    [InlineData("user-2", "someone@example.test", false)]
    public async Task Users_are_allowed_by_user_id_or_email(string userId, string? email, bool allowed)
    {
        await using var server = new ServerServices(settings: [("AllowedUsers:0", "user-1"), ("AllowedUsers:1", "YOU@example.test")]);

        Assert.Equal(allowed, server.Get<UserAccessPolicy>().IsAllowed(userId, email));
    }

    [Theory]
    [InlineData("false", false)]
    [InlineData("true", true)]
    public async Task Without_a_list_only_AllowAllUsers_lets_anyone_in(string allowAllUsers, bool allowed)
    {
        await using var server = new ServerServices(settings: [("AllowedUsers:0", ""), ("AllowAllUsers", allowAllUsers)]);

        Assert.Equal(allowed, server.Get<UserAccessPolicy>().IsAllowed("user-1", "you@example.test"));
    }
}
