using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;
using Volvo.MCP.Hosting;
using Volvo.MCP.Http.Tests;

namespace Volvo.MCP.Stdio.Tests;

internal static class StdioServices
{
    /// <summary>Adds what gets the stdio server its Volvo access token, against <paramref name="volvo"/>.</summary>
    public static void AddStdioTokens(this IServiceCollection services, IConfiguration configuration, FakeVolvo volvo)
    {
        services.AddVolvo(configuration);
        services.AddOptions<VolvoStdioOptions>()
            .Bind(configuration.GetSection(VolvoStdioOptions.SectionName))
            .PostConfigure(VolvoStdioOptions.ApplyDefaults);
        services.AddSingleton<IVolvoUserContext, ConfiguredVolvoUserContext>();
        services.AddSingleton<ConfiguredRefreshTokenStore>();
        services.AddSingleton<IVolvoTokenStore>(provider => provider.GetRequiredService<ConfiguredRefreshTokenStore>());
        services.AddOpenIddict().AddClient(options => options.DisableTokenStorage());
        services.PostConfigureAll<HttpClientFactoryOptions>(options =>
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = volvo));
    }
}
