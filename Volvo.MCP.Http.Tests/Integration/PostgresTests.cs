namespace Volvo.MCP.Http.Tests.Integration;

/// <summary>Several servers on one PostgreSQL database, behind a load balancer that sends each request to the next one.</summary>
public sealed class PostgresTests(PostgresServer postgres) : IClassFixture<PostgresServer>
{
    [PostgresFact]
    public async Task A_sign_in_and_its_Volvo_token_work_on_every_server()
    {
        await using var servers = await HttpServerHarness.StartOnPostgresAsync(await postgres.CreateDatabaseAsync());
        servers.Volvo.SendsEmail = false; // As for most applications: only the user id is known.
        var accessToken = (await servers.GetTokensAsync()).GetProperty("access_token").GetString();

        for (var call = 0; call < 4; call++)
        {
            using var response = await servers.McpAsync(accessToken, "tools/call", new { name = "get_vehicle_location", arguments = new { vin = "VIN1" } });
            Assert.False(await HttpServerHarness.IsToolErrorAsync(response), await response.Content.ReadAsStringAsync());
        }

        Assert.DoesNotContain(servers.Volvo.TokenRequests, form => form["grant_type"] == "refresh_token");
        Assert.All(servers.Volvo.ApiRequests, request => Assert.Equal("volvo-access-user-1-1", request.Headers.Authorization!.Parameter));
    }
}
