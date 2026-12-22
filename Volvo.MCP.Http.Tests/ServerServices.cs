using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Http;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;
using Volvo.MCP.Hosting;
using Volvo.MCP.OAuth;

namespace Volvo.MCP.Http.Tests;

/// <summary>
/// The parts of the http server that keep users and their tokens, for user-1 and against <see cref="FakeVolvo"/>.
/// Nothing listens for requests.
/// </summary>
internal sealed class ServerServices : IAsyncDisposable
{
    public const string UserId = "user-1";

    private readonly string _dataPath = Path.Combine(Path.GetTempPath(), "volvo-mcp-tests", Guid.NewGuid().ToString("N"));
    private readonly ServiceProvider _provider;

    /// <param name="volvo">Answers the requests to Volvo ID.</param>
    /// <param name="connectionString">A PostgreSQL database; without one, a SQLite file as in Development.</param>
    /// <param name="keys">The encryption keys, which servers that share a database share too.</param>
    /// <param name="settings">Other settings, such as <c>("PublicUrl", "http://localhost")</c>.</param>
    public ServerServices(
        FakeVolvo? volvo = null, string? connectionString = null, IDataProtectionProvider? keys = null, params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Volvo:PublicUrl"] = "https://volvo.test",
            ["Volvo:ApiKey"] = "api-key",
            ["Volvo:ClientId"] = "volvo-client",
            ["Volvo:ClientSecret"] = "volvo-secret",
            ["Volvo:VolvoIdIssuer"] = FakeVolvo.Issuer,
            ["Volvo:AllowedUsers:0"] = UserId,
            ["Volvo:DataPath"] = _dataPath,
            ["Volvo:ConnectionString"] = connectionString,
        }).AddInMemoryCollection(settings.Select(s => KeyValuePair.Create($"Volvo:{s.Key}", (string?)s.Value))).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddVolvo(configuration);
        services.AddOptions<VolvoHttpOptions>()
            .Bind(configuration.GetSection(VolvoHttpOptions.SectionName))
            .PostConfigure(VolvoHttpOptions.ApplyDefaults);
        services.AddSingleton<IVolvoUserContext>(new SignedInUser());
        services.AddSingleton<VolvoUserStore>();
        services.AddSingleton<IVolvoTokenStore>(provider => provider.GetRequiredService<VolvoUserStore>());
        services.AddSingleton<UserAccessPolicy>();
        services.AddAuthorizationServer(new HostingEnvironment
        {
            EnvironmentName = connectionString is null ? Environments.Development : Environments.Production,
        });
        services.AddSingleton(keys ?? new EphemeralDataProtectionProvider());
        services.PostConfigureAll<HttpClientFactoryOptions>(options =>
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = volvo ?? new FakeVolvo()));
        _provider = services.BuildServiceProvider();
    }

    public T Get<T>() where T : notnull => _provider.GetRequiredService<T>();

    /// <summary>Creates or upgrades the database, as the server does when it starts.</summary>
    public async Task MigrateAsync()
    {
        foreach (var migrator in _provider.GetServices<IHostedService>().OfType<IHostedLifecycleService>())
            await migrator.StartingAsync(CancellationToken.None);
    }

    /// <summary>Runs <paramref name="action"/> with a scoped service, such as OpenIddict's managers.</summary>
    public async Task<TResult> WithAsync<T, TResult>(Func<T, Task<TResult>> action) where T : notnull
    {
        await using var scope = _provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<T>());
    }

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();
        if (Directory.Exists(_dataPath))
            Directory.Delete(_dataPath, recursive: true);
    }

    private sealed class SignedInUser : IVolvoUserContext
    {
        public string UserId => ServerServices.UserId;
    }
}
