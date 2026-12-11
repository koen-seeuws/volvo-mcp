using System.Net;

namespace Volvo.MCP.Tests.Http;

public sealed class PerUserTests
{
    private static object Location(string? vin = null) =>
        new { name = "get_vehicle_location", arguments = vin is null ? new Dictionary<string, string>() : new() { ["vin"] = vin } };

    [Fact]
    public async Task Each_user_reaches_only_their_own_vehicle()
    {
        await using var server = await HttpServerHarness.StartAsync("--Volvo:Http:AllowedUsers:0=user-1", "--Volvo:Http:AllowedUsers:1=user-2");
        var user1 = (await server.GetTokensAsync("user-1")).GetProperty("access_token").GetString();
        var user2 = (await server.GetTokensAsync("user-2")).GetProperty("access_token").GetString();

        using var own = await server.McpAsync(user2, "tools/call", Location());
        using var other = await server.McpAsync(user2, "tools/call", Location("VIN1"));
        using var first = await server.McpAsync(user1, "tools/call", Location());

        Assert.False(await HttpServerHarness.IsToolErrorAsync(own));
        Assert.True(await HttpServerHarness.IsToolErrorAsync(other));
        Assert.False(await HttpServerHarness.IsToolErrorAsync(first));

        var locations = server.Volvo.ApiRequests.Where(r => r.RequestUri!.AbsolutePath.EndsWith("/location"))
            .Select(r => (r.RequestUri!.AbsolutePath, r.Headers.Authorization!.Parameter![..20])).ToList();
        Assert.Equal(
        [
            ("/location/v1/vehicles/VIN2/location", "volvo-access-user-2-"),
            ("/location/v1/vehicles/VIN1/location", "volvo-access-user-2-"),
            ("/location/v1/vehicles/VIN1/location", "volvo-access-user-1-"),
        ], locations);
    }

    [Fact]
    public async Task The_client_learns_why_a_Volvo_API_call_failed()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var token = (await server.GetTokensAsync()).GetProperty("access_token").GetString();

        using var call = await server.McpAsync(token, "tools/call", Location("VIN9"));

        var result = (await HttpServerHarness.ReadRpcAsync(call)).GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Contains("GET /location/v1/vehicles/VIN9/location failed: 404 Not Found. Check the identifier",
            result.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task With_several_vehicles_a_call_without_VIN_lists_them()
    {
        await using var server = await HttpServerHarness.StartAsync();
        server.Volvo.Vehicles["user-1"] = ["VIN1", "VIN3"];
        var token = (await server.GetTokensAsync()).GetProperty("access_token").GetString();

        using var call = await server.McpAsync(token, "tools/call", Location());

        var result = (await HttpServerHarness.ReadRpcAsync(call)).GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Contains("VIN1, VIN3", result.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task The_default_vehicle_is_looked_up_once_per_user()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var token = (await server.GetTokensAsync()).GetProperty("access_token").GetString();

        using var first = await server.McpAsync(token, "tools/call", Location());
        using var second = await server.McpAsync(token, "tools/call", Location());

        Assert.Single(server.Volvo.ApiRequests, r => r.RequestUri!.AbsolutePath == "/connected-vehicle/v2/vehicles");
    }

    [Fact]
    public async Task The_single_user_settings_do_not_apply_to_signed_in_users()
    {
        await using var server = await HttpServerHarness.StartAsync("--Volvo:Http:AllowedUsers:0=user-1", "--Volvo:Stdio:Vin=OWNERS-VIN");
        var token = (await server.GetTokensAsync()).GetProperty("access_token").GetString();

        using var call = await server.McpAsync(token, "tools/call", Location());

        Assert.False(await HttpServerHarness.IsToolErrorAsync(call));
        Assert.Contains(server.Volvo.ApiRequests, r => r.RequestUri!.AbsolutePath == "/location/v1/vehicles/VIN1/location");
    }

    [Fact]
    public async Task Requests_are_rate_limited_per_user()
    {
        await using var server = await HttpServerHarness.StartAsync("--Volvo:Http:AllowedUsers:0=user-1", "--Volvo:Http:RequestsPerMinute=2");
        var token = (await server.GetTokensAsync()).GetProperty("access_token").GetString();

        using var first = await server.McpAsync(token, "tools/list");
        using var second = await server.McpAsync(token, "tools/list");
        using var third = await server.McpAsync(token, "tools/list");

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    [Fact]
    public async Task Sign_in_requests_are_rate_limited_per_address_including_those_OpenIddict_answers()
    {
        await using var server = await HttpServerHarness.StartAsync();
        var form = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["client_id"] = "unknown", ["refresh_token"] = "invalid" };

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 31; i++)
        {
            using var response = await server.TokenAsync(form);
            statuses.Add(response.StatusCode);
        }

        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, statuses[..30]);
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[30]);
    }
}
