using Microsoft.Extensions.Options;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Stdio.Tests;

public sealed class ConfiguredVolvoUserContextTests
{
    [Fact]
    public void The_configured_VIN_is_the_default_vehicle()
    {
        var user = new ConfiguredVolvoUserContext(Options.Create(new VolvoStdioOptions { Vin = "VIN1" }));

        Assert.Equal("VIN1", user.DefaultVin);
    }
}
