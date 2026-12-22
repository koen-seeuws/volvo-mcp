using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.OAuth;

/// <summary>
/// The http server's database: OpenIddict's registered MCP clients, authorizations and tokens, the Volvo ID tokens of
/// every user who signed in, and the data protection keys. SQLite in Development, PostgreSQL everywhere else.
/// </summary>
/// <remarks>
/// OpenIddict stores token payloads protected with data protection; Volvo tokens are encrypted too. Each database has its
/// own migrations: after changing the model, add one for both (see "The http server's database" in README.md).
/// </remarks>
internal abstract class ServerDbContext(DbContextOptions options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<VolvoUser> VolvoUsers => Set<VolvoUser>();

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>
    /// Reads a user's row and keeps other servers from changing it until the changes are saved with
    /// <see cref="CommitAsync"/>, or this context is disposed.
    /// </summary>
    public abstract Task<VolvoUser?> LockUserAsync(string userId, CancellationToken cancellationToken);

    /// <summary>Saves the changes and releases the lock.</summary>
    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (Database.CurrentTransaction is { } transaction)
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.UseOpenIddict();
        modelBuilder.Entity<VolvoUser>(user =>
        {
            user.ToTable("volvo_users");
            user.HasKey(u => u.UserId);
            user.Property(u => u.UserId).HasColumnName("user_id");
            user.Property(u => u.Email).HasColumnName("email");
            user.Property(u => u.ProtectedRefreshToken).HasColumnName("refresh_token");
            user.Property(u => u.ProtectedAccessToken).HasColumnName("access_token");
            user.Property(u => u.AccessTokenExpiresAt).HasColumnName("access_token_expires_at");
            user.Property(u => u.UpdatedAt).HasColumnName("updated_at");
        });
    }
}

/// <summary>The database in Development: a file, used by one server.</summary>
internal sealed class SqliteServerDbContext(DbContextOptions<SqliteServerDbContext> options) : ServerDbContext(options)
{
    /// <summary>Only reads the row: there is no other server to keep out, and <c>VolvoTokenSource</c> takes one request at a time.</summary>
    public override Task<VolvoUser?> LockUserAsync(string userId, CancellationToken cancellationToken) =>
        VolvoUsers.SingleOrDefaultAsync(u => u.UserId == userId, cancellationToken);
}

/// <summary>The database outside Development, which several servers can share.</summary>
internal sealed class PostgresServerDbContext(DbContextOptions<PostgresServerDbContext> options) : ServerDbContext(options)
{
    public override async Task<VolvoUser?> LockUserAsync(string userId, CancellationToken cancellationToken)
    {
        // PostgreSQL releases the row when the transaction ends, also when this server stops halfway.
        await Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var users = await VolvoUsers.FromSql($"SELECT * FROM volvo_users WHERE user_id = {userId} FOR UPDATE")
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return users.SingleOrDefault();
    }
}

/// <summary>A Volvo ID user who signed in, with their tokens encrypted.</summary>
internal sealed class VolvoUser
{
    public required string UserId { get; set; }
    public string? Email { get; set; }
    public required string ProtectedRefreshToken { get; set; }
    public string? ProtectedAccessToken { get; set; }
    public long? AccessTokenExpiresAt { get; set; }
    public long UpdatedAt { get; set; }
}

/// <summary>Lets <c>dotnet ef migrations add</c> build the SQLite model without starting the server.</summary>
internal sealed class DesignTimeSqliteContextFactory : IDesignTimeDbContextFactory<SqliteServerDbContext>
{
    public SqliteServerDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SqliteServerDbContext>().UseSqlite("Data Source=design-time.db").Options);
}

/// <summary>Lets <c>dotnet ef migrations add</c> build the PostgreSQL model without starting the server.</summary>
internal sealed class DesignTimePostgresContextFactory : IDesignTimeDbContextFactory<PostgresServerDbContext>
{
    public PostgresServerDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PostgresServerDbContext>().UseNpgsql("Host=design-time").Options);
}

internal static class ServerDatabase
{
    /// <summary>The database file of versions before OpenIddict, which this version no longer reads.</summary>
    private const string LegacyFileName = "server.db";

    public static void AddServerDatabase(this IServiceCollection services, IHostEnvironment environment)
    {
        if (environment.IsDevelopment())
        {
            services.AddServerDbContext<SqliteServerDbContext>((options, server) =>
                options.UseSqlite(new SqliteConnectionStringBuilder { DataSource = server.DatabasePath, Pooling = true }.ToString()));
            services.AddHostedService<SqliteMigrator>();
        }
        else
        {
            services.AddServerDbContext<PostgresServerDbContext>((options, server) => options.UseNpgsql(server.ConnectionString));
            services.AddHostedService<Migrator>();
        }
    }

    /// <summary>Registers <typeparamref name="TContext"/> as the <see cref="ServerDbContext"/> the rest of the server uses.</summary>
    private static void AddServerDbContext<TContext>(
        this IServiceCollection services, Action<DbContextOptionsBuilder, VolvoHttpOptions> configure) where TContext : ServerDbContext
    {
        services.AddDbContextFactory<TContext>((provider, options) =>
            configure(options, provider.GetRequiredService<IOptions<VolvoHttpOptions>>().Value));
        services.AddScoped<ServerDbContext>(provider => provider.GetRequiredService<TContext>());
        services.AddSingleton<IDbContextFactory<ServerDbContext>, ServerDbContextFactory<TContext>>();
    }

    private sealed class ServerDbContextFactory<TContext>(IDbContextFactory<TContext> contexts) : IDbContextFactory<ServerDbContext>
        where TContext : ServerDbContext
    {
        public ServerDbContext CreateDbContext() => contexts.CreateDbContext();
    }

    /// <summary>
    /// Creates or upgrades the database before anything else starts, such as data protection, which reads its keys from it.
    /// Servers that start together take turns: Entity Framework locks the database while it migrates.
    /// </summary>
    private class Migrator(IDbContextFactory<ServerDbContext> contexts) : IHostedLifecycleService
    {
        public virtual async Task StartingAsync(CancellationToken cancellationToken)
        {
            await using var context = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await MigrateAsync(context, cancellationToken).ConfigureAwait(false);
        }

        protected virtual Task MigrateAsync(ServerDbContext context, CancellationToken cancellationToken) =>
            context.Database.MigrateAsync(cancellationToken);

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>Also keeps the database file private.</summary>
    private sealed class SqliteMigrator(
        IDbContextFactory<ServerDbContext> contexts, IOptions<VolvoHttpOptions> options, ILogger<SqliteMigrator> logger) : Migrator(contexts)
    {
        protected override async Task MigrateAsync(ServerDbContext context, CancellationToken cancellationToken)
        {
            var path = options.Value.DatabasePath;

            // The folder holds encrypted tokens and the keys to decrypt them: keep it private.
            var directory = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!OperatingSystem.IsWindows())
                directory.UnixFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

            await base.MigrateAsync(context, cancellationToken).ConfigureAwait(false);
            await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode = WAL;", cancellationToken).ConfigureAwait(false);

            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);

            var legacy = Path.Combine(directory.FullName, LegacyFileName);
            if (File.Exists(legacy))
                logger.LogWarning("{Legacy} is from an earlier version and is no longer used: MCP clients connected before have to be " +
                    "added again. You can delete the file.", legacy);
        }
    }
}
