using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Volvo.Api;
using Volvo.Api.ConnectedVehicle;
using Volvo.Api.EnergyDevice;

namespace Volvo.MCP.Core.Tests;

/// <summary>The requests the Volvo API services send, and how they report failures.</summary>
public sealed class VolvoApiTests
{
    [Fact]
    public async Task Commands_without_input_send_an_empty_object()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json("""{"data":{"vin":"VIN1","invokeStatus":"COMPLETED"}}"""));

        var result = await Create<ConnectedVehicleService>(handler).LockAsync("VIN1", reducedGuard: false);

        Assert.Equal("COMPLETED", result.InvokeStatus);
        var sent = Assert.Single(handler.Requests);
        Assert.Equal("https://api.example.test/connected-vehicle/v2/vehicles/VIN1/commands/lock", sent.Uri!.ToString());
        Assert.Equal("{}", sent.Body);
        Assert.Equal("Bearer token", sent.Authorization?.ToString());
    }

    [Fact]
    public async Task Engine_start_sends_the_runtime()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json("""{"data":{}}"""));

        await Create<ConnectedVehicleService>(handler).StartEngineAsync("VIN1", 10);

        Assert.Equal("""{"runtimeMinutes":10}""", Assert.Single(handler.Requests).Body);
    }

    [Fact]
    public async Task Wallbox_queries_are_formatted_the_same_in_every_culture()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json("[]"));
        var service = Create<EnergyDeviceService>(handler);
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("nl-BE");
        try
        {
            await service.GetChargingSessionsAsync("EVSE 1", new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1)),
                new DateTimeOffset(2026, 12, 2, 8, 30, 15, TimeSpan.Zero), idToken: "tag");
            await service.SetChargingCurrentLimitAsync("EVSE 1", 16.5f);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }

        Assert.Collection(handler.Requests,
            sessions => Assert.Equal(
                "https://api.example.test/energy-device/v1/wallbox/EVSE%201/chargingsessions?start=2026-12-01T08%3A00%3A00Z&end=2026-12-02T08%3A30%3A15Z&idToken=tag",
                sessions.Uri!.AbsoluteUri),
            limit => Assert.Equal("https://api.example.test/energy-device/v1/wallbox/EVSE%201/setChargingAmpLimit?limit=16.5", limit.Uri!.AbsoluteUri));
    }

    [Fact]
    public async Task A_charging_schedule_names_the_unit_of_its_periods()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var schedule = new ApplyChargingScheduleRequest(
            new DateTimeOffset(2026, 12, 1, 22, 0, 0, TimeSpan.Zero), [new AmperePeriod(10, TimeSpan.FromHours(1))], null);

        await Create<EnergyDeviceService>(handler).ApplyChargingScheduleAsync("EVSE1", schedule);

        Assert.Equal(
            """{"start":"2026-12-01T22:00:00+00:00","periods":[{"$type":"AmperePeriod","ampere":10,"duration":"01:00:00"}],"scheduleId":null}""",
            Assert.Single(handler.Requests).Body);
    }

    [Fact]
    public async Task An_empty_response_reads_as_nothing()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent));

        Assert.Empty(await Create<EnergyDeviceService>(handler).GetIdTokensAsync());
    }

    [Fact]
    public async Task An_error_response_is_described_with_what_the_API_said()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json(
            """{"error":{"message":"Forbidden","description":"Missing scope conve:lock"}}""", HttpStatusCode.Forbidden));

        var ex = await Assert.ThrowsAsync<VolvoApiException>(() => Create<ConnectedVehicleService>(handler).LockAsync("VIN1", reducedGuard: false));

        Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
        Assert.Equal(
            "Volvo API request POST /connected-vehicle/v2/vehicles/VIN1/commands/lock failed: 403 Forbidden. Forbidden - Missing scope conve:lock. " +
            "Check the API key and that the user granted the scopes this endpoint needs.",
            ex.Message);
    }

    [Fact]
    public async Task An_unreadable_response_is_reported_as_such()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json("""{"data":"""));

        var ex = await Assert.ThrowsAsync<VolvoApiException>(() => Create<ConnectedVehicleService>(handler).GetDoorsAsync("VIN1"));

        Assert.StartsWith("GET /connected-vehicle/v2/vehicles/VIN1/doors returned a response that could not be read", ex.Message);
    }

    private static TService Create<TService>(StubHttpMessageHandler handler) where TService : class
    {
        var services = new ServiceCollection();
        services.AddVolvoApi();
        services.Configure<VolvoApiOptions>(options => (options.ApiKey, options.BaseUrl) = ("api-key", "https://api.example.test/"));
        services.ConfigureAll<HttpClientFactoryOptions>(options => options.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = handler));
        services.AddSingleton<IVolvoTokenSource>(new FakeTokenSource("token"));
        return services.BuildServiceProvider().GetRequiredService<TService>();
    }
}
