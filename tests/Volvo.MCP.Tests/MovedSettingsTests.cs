using Microsoft.Extensions.Configuration;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Tests;

public class MovedSettingsTests
{
    [Fact]
    public void Settings_from_before_the_split_are_found_with_their_new_place()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Volvo:ApiKey"] = "key",
            ["Volvo:RefreshToken"] = "seed",
            ["Volvo:Scopes"] = "openid",
            ["Volvo:Stdio:Vin"] = "VIN1",
        }).Build();

        Assert.Equal(
            [("Volvo:RefreshToken", "Volvo:Stdio:RefreshToken"), ("Volvo:Scopes", "Volvo:Http:Scopes")],
            MovedSettings.Find(configuration));
    }
}
