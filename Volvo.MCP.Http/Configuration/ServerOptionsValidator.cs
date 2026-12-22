using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Volvo.MCP.Configuration;

/// <summary>Stops the server at startup, naming every setting that is missing or wrong.</summary>
internal sealed class ServerOptionsValidator(IOptions<VolvoOptions> volvo, IHostEnvironment environment) : IValidateOptions<VolvoHttpOptions>
{
    public ValidateOptionsResult Validate(string? name, VolvoHttpOptions options)
    {
        var problems = VolvoHttpOptions.Validate(options, volvo.Value, environment.IsDevelopment()).ToList();
        return problems.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail([Summary(), .. problems]);
    }

    private string Summary() => environment.IsDevelopment()
        ? "The http server is not fully configured (see appsettings.json and your user secrets)."
        : $"The http server is not fully configured (see appsettings.json). The environment is {environment.EnvironmentName}: " +
          "user secrets and appsettings.Development.json are only read when DOTNET_ENVIRONMENT is Development.";
}
