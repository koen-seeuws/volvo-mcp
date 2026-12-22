using Microsoft.EntityFrameworkCore;
using Volvo.MCP.OAuth;

namespace Volvo.MCP.Http.Tests;

public class MigrationTests
{
    /// <summary>SQLite and PostgreSQL have their own migrations: a change to the model needs one for both.</summary>
    [Fact]
    public void Both_databases_have_a_migration_for_every_change_to_the_model()
    {
        using var sqlite = new DesignTimeSqliteContextFactory().CreateDbContext([]);
        using var postgres = new DesignTimePostgresContextFactory().CreateDbContext([]);

        Assert.False(sqlite.Database.HasPendingModelChanges());
        Assert.False(postgres.Database.HasPendingModelChanges());
    }
}
