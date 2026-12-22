using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Volvo.MCP.Hosting;

namespace Volvo.MCP.Stdio.Tests;

/// <summary>What NuGet.org and the MCP Registry are told about the stdio server agrees.</summary>
public sealed class PackageMetadataTests
{
    private static readonly string PackageVersion =
        typeof(StdioLogin).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    [Fact]
    public void Registry_metadata_and_readme_name_the_same_package_and_version()
    {
        using var metadata = JsonDocument.Parse(File.ReadAllText(RepositoryFile("Volvo.MCP.Stdio", ".mcp", "server.json")));
        var server = metadata.RootElement;
        var package = Assert.Single(server.GetProperty("packages").EnumerateArray());
        var readme = File.ReadAllText(RepositoryFile("README.md"));

        Assert.Equal("Volvo.MCP", package.GetProperty("identifier").GetString());
        Assert.Equal(PackageVersion, server.GetProperty("version").GetString());
        Assert.Equal(PackageVersion, package.GetProperty("version").GetString());
        // The registry looks for this comment to see that the package belongs to the server.
        Assert.Contains($"<!-- mcp-name: {server.GetProperty("name").GetString()} -->", readme);

        var examples = Regex.Matches(readme, """Volvo\.MCP"?,? "?--version"?,? "?([^\s",]+)""").Select(match => match.Groups[1].Value).ToList();
        Assert.NotEmpty(examples);
        Assert.All(examples, version => Assert.Equal(PackageVersion, version));
    }

    private static string RepositoryFile(params string[] path) => Path.Combine([RepositoryRoot(), .. path]);

    private static string RepositoryRoot([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, ".."));
}
