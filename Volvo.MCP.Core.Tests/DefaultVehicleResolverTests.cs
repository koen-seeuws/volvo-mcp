using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Volvo.Api;
using Volvo.MCP.Authentication;
using Volvo.MCP.Tools;

namespace Volvo.MCP.Core.Tests;

public sealed class DefaultVehicleResolverTests
{
    [Theory]
    [InlineData(" VIN9 ", "CONFIGURED", "VIN9")]
    [InlineData(null, " CONFIGURED ", "CONFIGURED")]
    public async Task An_explicit_or_configured_VIN_needs_no_lookup(string? vin, string configured, string expected)
    {
        var handler = new StubHttpMessageHandler(_ => throw new InvalidOperationException("No lookup expected."));

        var resolved = await Create(handler, configured).ResolveAsync(vin, CancellationToken.None);

        Assert.Equal(expected, resolved);
    }

    [Fact]
    public async Task Without_a_configured_VIN_the_only_vehicle_is_used()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json("""{"data":[{"vin":"VIN1"}]}"""));

        Assert.Equal("VIN1", await Create(handler, vin: null).ResolveAsync(null, CancellationToken.None));
        Assert.Equal("https://api.example.test/connected-vehicle/v2/vehicles", handler.Requests.Single().Uri!.ToString());
    }

    [Fact]
    public async Task An_account_without_vehicles_gets_a_clear_error()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json("""{"data":[]}"""));

        var ex = await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => Create(handler, vin: null).ResolveAsync(null, CancellationToken.None).AsTask());
        Assert.Contains("No vehicles", ex.Message);
    }

    [Fact]
    public async Task With_several_vehicles_the_error_lists_them()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json("""{"data":[{"vin":"VIN1"},{"vin":"VIN3"}]}"""));

        var ex = await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => Create(handler, vin: null).ResolveAsync(null, CancellationToken.None).AsTask());
        Assert.Contains("VIN1, VIN3", ex.Message);
    }

    [Fact]
    public async Task The_only_vehicle_is_looked_up_once()
    {
        var handler = new StubHttpMessageHandler(_ => StubHttpMessageHandler.Json("""{"data":[{"vin":"VIN1"}]}"""));
        var resolver = Create(handler, vin: null);

        await resolver.ResolveAsync(null, CancellationToken.None);
        await resolver.ResolveAsync(null, CancellationToken.None);

        Assert.Single(handler.Requests);
    }

    private static DefaultVehicleResolver Create(StubHttpMessageHandler handler, string? vin)
    {
        var services = new ServiceCollection();
        services.AddVolvoApi();
        services.Configure<VolvoApiOptions>(options => (options.ApiKey, options.BaseUrl) = ("api-key", "https://api.example.test"));
        services.ConfigureAll<HttpClientFactoryOptions>(options => options.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = handler));
        services.AddSingleton<IVolvoTokenSource>(new FakeTokenSource("token"));
        services.AddSingleton<IVolvoUserContext>(new FakeUserContext(vin));
        services.AddMemoryCache();
        services.AddScoped<DefaultVehicleResolver>();
        return services.BuildServiceProvider().GetRequiredService<DefaultVehicleResolver>();
    }
}
