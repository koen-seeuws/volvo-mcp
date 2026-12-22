using DotNet.Testcontainers.Configurations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Volvo.MCP.Http.Tests;

/// <summary>A PostgreSQL server in Docker, started by the first test that needs it.</summary>
public sealed class PostgresServer : IAsyncLifetime
{
    private readonly Lazy<Task<PostgreSqlContainer>> _container = new(async () =>
    {
        var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await container.StartAsync();
        return container;
    });

    /// <summary>Whether Docker is running.</summary>
    public static bool IsAvailable { get; } = TestcontainersSettings.OS.DockerEndpointAuthConfig is not null;

    /// <summary>Creates an empty database; returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync()
    {
        var server = (await _container.Value).GetConnectionString();
        var name = "test_" + Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(server);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE {name}", connection);
        await command.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(server) { Database = name }.ToString();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_container.IsValueCreated)
            await (await _container.Value).DisposeAsync();
    }
}

/// <summary>A test that needs PostgreSQL: skipped when Docker is not running.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (!PostgresServer.IsAvailable)
            Skip = "Start Docker to run the PostgreSQL tests.";
    }
}
