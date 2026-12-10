using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;
using Volvo.MCP.Services;

namespace Volvo.MCP.Tests;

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

    private static DefaultVehicleResolver Create(StubHttpMessageHandler handler, string? vin) =>
        new(new BaseAddressClientFactory(handler), Options.Create(new VolvoOptions()), Options.Create(new VolvoStdioOptions { Vin = vin }),
            new ConfiguredVolvoUserContext(), new MemoryCache(new MemoryCacheOptions()));

    private sealed class BaseAddressClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = new Uri("https://api.example.test/connected-vehicle/v2/") };
    }
}
