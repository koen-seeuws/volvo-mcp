using Microsoft.Extensions.Options;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Authentication;

/// <summary>The stdio server's only user: the one configured in <c>appsettings.json</c>.</summary>
internal sealed class ConfiguredVolvoUserContext(IOptions<VolvoStdioOptions> options) : IVolvoUserContext
{
    public const string Id = "configured";

    public string UserId => Id;

    public string? DefaultVin => options.Value.Vin;

    public string? DefaultWallboxId => options.Value.WallboxId;
}
