using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Volvo.MCP.OAuth;

namespace Volvo.MCP.Http.Tests;

public class HttpVolvoUserContextTests
{
    [Fact]
    public void A_tool_call_acts_for_the_user_of_its_own_request()
    {
        var requests = new HttpContextAccessor();
        var user = new HttpVolvoUserContext(requests);

        requests.HttpContext = RequestOf("user-1");
        Assert.Equal("user-1", user.UserId);

        requests.HttpContext = RequestOf("user-2");
        Assert.Equal("user-2", user.UserId);
    }

    [Fact]
    public void Nobody_is_signed_in_without_a_request_or_a_user()
    {
        Assert.Null(new HttpVolvoUserContext(new HttpContextAccessor()).UserId);
        Assert.Null(new HttpVolvoUserContext(new HttpContextAccessor { HttpContext = new DefaultHttpContext() }).UserId);
    }

    private static DefaultHttpContext RequestOf(string userId) =>
        new() { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", userId)], "test")) };
}
